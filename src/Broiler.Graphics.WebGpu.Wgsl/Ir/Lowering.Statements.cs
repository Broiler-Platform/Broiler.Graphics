using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Statements. What no way leads to is left out.
internal sealed partial class Lowering
{
    /// <summary>
    /// Each <c>else if</c> is a block in the one before it. There can be any number of them, but blocks can only be in each other for a while. From this depth on, a
    /// variable takes over: it says that none of the conditions so far was true, and then it goes on further outside.
    /// </summary>
    internal const int MostChained = 64;

    // What a break and a continue lead out of.
    private Jump? _break, _continue;

    private sealed class Jump
    {
        public bool HasBreak { get; set; }

        public bool HasContinue { get; set; }
    }

    private void Visit(Statement? statement)
    {
        if (_block.IsClosed)
            return;
        switch (statement)
        {
            case BlockStatement block:
                foreach (Statement part in block.Statements)
                    Visit(part);
                break;
            case DeclarationStatement { Declaration: var declaration }:
                Visit(declaration);
                break;
            case AssignmentStatement assignment:
                Visit(assignment);
                break;
            case IncrementStatement { Target: var target, IsDecrement: var isDecrement }:
                IrValue place = Locate(target);
                IrLoad old = Load(place);
                Store(place, Add(new IrBinary(old.Type, isDecrement ? IrOperator.Subtract : IrOperator.Add, old, IrScalarConstant.From(old.Type.Scalar!.Value, 1))));
                break;
            case CallStatement { Call: var call }:
                Call(call);
                break;
            case IfStatement choice:
                Visit(choice);
                break;
            case SwitchStatement choice:
                Visit(choice);
                break;
            case LoopStatement { Body: var body, Continuing: var continuing }:
                WriteLoop(null, body, continuing?.Body, continuing?.BreakCondition);
                break;
            case ForStatement loop:
                Visit(loop.Initializer);
                WriteLoop(loop.Condition, loop.Body, loop.Update, null);
                break;
            case WhileStatement loop:
                WriteLoop(loop.Condition, loop.Body, null, null);
                break;
            case BreakStatement:
                _break!.HasBreak = true;
                Add(new IrBreak());
                break;
            case ContinueStatement:
                _continue!.HasContinue = true;
                Add(new IrContinue());
                break;
            case DiscardStatement:
                Add(new IrDiscard());
                break;
            case ReturnStatement { Value: var value }:
                Add(new IrReturn(value is null ? [] : Split(Evaluate(value))));
                break;
        }
    }

    private void Visit(VariableDeclaration declaration)
    {
        // Wherever somebody uses a constant, its value is there already.
        if (declaration.Kind == VariableKind.Const)
            return;
        string name = declaration.Name.Text;
        IrValue value = declaration.Initializer is null ? IrConstant.MakeZero(_types.Get(((ReferenceType)declaration.ResolvedType!).Store)) : Evaluate(declaration.Initializer);
        if (declaration.Kind == VariableKind.Var)
            value = AddLocal(value, name);
        else if (value is IrInstruction)
            value.Name ??= name;
        _values.Add(declaration, value);
    }

    private void Visit(AssignmentStatement assignment)
    {
        if (assignment.Target is null)
        {
            Evaluate(assignment.Value);
            return;
        }

        // The place comes first, and it is found only once. Where a sign joins both, the old value is read before the other one is found.
        var view = assignment.Target.Type as SwizzleType;
        IrValue place = view is null ? Locate(assignment.Target) : LocateVector(assignment.Target);
        IrValue? old = assignment.Sign is null ? null : view is null ? Load(place) : Swizzle(Load(place), view.Components);
        IrValue value = Evaluate(assignment.Value);
        if (old is not null)
            value = Apply(old.Type, assignment.Sign!.Value, old, value);

        // Of a vector, the other components stay as they are now.
        if (view is not null)
            value = Merge(Load(place), view.Components, value);
        Store(place, value);
    }

    /// <summary>Gives some components of a vector new values.</summary>
    private IrValue Merge(IrValue vector, int[] components, IrValue update) => Construct(
        vector.Type, [.. Enumerable.Range(0, (int)vector.Type.PartCount!.Value).Select(i => Array.IndexOf(components, i) is >= 0 and var at ? Extract(update, (uint)at) : Extract(vector, (uint)i))]);

    private void Visit(IfStatement choice)
    {
        (IrBlock outer, int depth) = (_block, _depth);

        // If the chain does not have to be cut, nobody uses this, and it is left out in the end.
        IrLocal isOpen = AddLocal(IrScalarConstant.From(ShaderScalar.Bool, 0));
        var written = new Stack<(IrBlock Around, IrIf Choice)>();
        foreach ((int i, IfClause clause) in choice.Clauses.Index())
        {
            if (i > 0 && _depth >= MostChained)
            {
                Store(isOpen, IrScalarConstant.From(ShaderScalar.Bool, 1));
                Leave();
                Enter(Add(new IrIf(Load(isOpen), new IrBlock(), new IrBlock())).Then);
                Store(isOpen, IrScalarConstant.From(ShaderScalar.Bool, 0));
            }

            IrIf next = Add(new IrIf(Evaluate(clause.Condition), new IrBlock(), new IrBlock()));
            written.Push((_block, next));
            Write(next.Then, clause.Body);
            Enter(next.Else);
        }

        Visit(choice.Otherwise);
        Leave();

        void Leave()
        {
            while (written.TryPop(out (IrBlock Around, IrIf Choice) last))
            {
                if (last.Choice.Then.IsClosed && last.Choice.Else.IsClosed)
                    last.Around.Add(new IrUnreachable());
            }

            (_block, _depth) = (outer, depth);
        }
    }

    private void Enter(IrBlock block)
    {
        _block = block;
        _depth++;
    }

    /// <summary>Writes a statement into a block of its own.</summary>
    private void Write(IrBlock block, Statement statement)
    {
        (IrBlock outer, int depth) = (_block, _depth);
        Enter(block);
        Visit(statement);
        (_block, _depth) = (outer, depth);
    }

    private void Visit(SwitchStatement choice)
    {
        IrValue selector = Evaluate(choice.Selector);
        Jump? outer = _break;
        var own = _break = new Jump();
        var cases = new List<IrCase>();
        var otherwise = new IrBlock();
        foreach (SwitchClause clause in choice.Clauses)
        {
            // Numbers next to 'default' make no difference.
            bool isDefault = Array.Exists(clause.Selectors, part => part.Value is null);
            IrBlock block = isDefault ? otherwise : new IrBlock();
            if (!isDefault)
                cases.Add(new IrCase([.. clause.Selectors.Select(part => ((ScalarConstant)part.Value!.Value!).Integer)], block));
            Write(block, clause.Body);
        }

        _break = outer;
        Add(new IrSwitch(selector, cases, otherwise));
        if (!own.HasBreak && otherwise.IsClosed && cases.All(part => part.Body.IsClosed))
            Add(new IrUnreachable());
    }

    /// <param name="condition">With what each round begins. If it is false, this is the end of the loop.</param>
    /// <param name="end">What comes at the end of each round.</param>
    /// <param name="breakCondition">What ends the loop behind that, if it is true.</param>
    private void WriteLoop(Expression? condition, BlockStatement body, Statement? end, Expression? breakCondition)
    {
        IrLoop loop = Add(new IrLoop(new IrBlock(), new IrBlock()));
        (IrBlock outer, int depth, Jump? outerBreak, Jump? outerContinue) = (_block, _depth, _break, _continue);
        var own = _break = _continue = new Jump();
        Enter(loop.Body);
        if (condition is not null)
        {
            Add(new IrIf(Evaluate(condition), new IrBlock(), new IrBlock())).Else.Add(new IrBreak());
            own.HasBreak = true;
        }

        Visit(body);
        bool isReached = !_block.IsClosed || own.HasContinue;
        _block = loop.Continuing;
        if (!isReached)
        {
            Add(new IrUnreachable());
        }
        else
        {
            Visit(end);
            if (breakCondition is not null)
            {
                Add(new IrBreakIf(Evaluate(breakCondition)));
                own.HasBreak = true;
            }
        }

        (_block, _depth, _break, _continue) = (outer, depth, outerBreak, outerContinue);
        if (!own.HasBreak)
            Add(new IrUnreachable());
    }
}
