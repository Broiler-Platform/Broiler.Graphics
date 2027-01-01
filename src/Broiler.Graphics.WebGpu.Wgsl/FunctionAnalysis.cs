using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Something that a built-in function needs.</summary>
/// <param name="Severity">How bad it is if it does not get it.</param>
/// <param name="Argument">The argument that has to be the same for all invocations. It is null if all of them have to get to the call together.</param>
internal sealed record UniformityNeed(TriggeringRule Rule, Severity Severity, CallExpression Call, Expression? Argument)
{
    /// <summary>Whether only the invocations of a subgroup have to be together. Otherwise, these are all of a workgroup or of a draw.</summary>
    public bool IsForSubgroups => Rule == TriggeringRule.SubgroupUniformity;
}

/// <summary>A call for which something has to be the same for all invocations. It can be one of a built-in function, or of a function that gets to one.</summary>
/// <param name="Way">How invocations get to the call.</param>
/// <param name="Argument">The argument that has to be the same. It is null if this is only about the way.</param>
/// <param name="Value">What this argument depends on, or what is behind it if it is a pointer.</param>
internal sealed record UniformityRequirement(UniformityNeed Need, UniformityNode? Way, Expression? Argument = null, UniformityNode? Value = null)
{
    /// <summary>What has to be the same.</summary>
    public UniformityNode? Node => Argument is null ? Way : Value;
}

/// <summary>What the value depends on that a function gives back.</summary>
/// <param name="Uniformity">Which invocations get the same from it if they give it the same.</param>
/// <param name="Inputs">The numbers of the inputs that matter.</param>
internal sealed record UniformityResult(Uniformity Uniformity, int[] Inputs);

/// <summary>What those that call a function have to know about it. Its inputs are its arguments, and behind them what the arguments lead to that are pointers to variables of functions.</summary>
/// <param name="Needs">What all invocations need to have in common. The input is null if they have to get to the call together.</param>
/// <param name="Contents">What it leaves behind each of those pointers.</param>
internal sealed record FunctionUniformity((int? Input, UniformityNeed Need)[] Needs, UniformityResult Result, UniformityResult[] Contents);

/// <summary>Goes through a function, and finds out what everything in it depends on.</summary>
/// <remarks>
/// This follows the rules that the specification has for uniformity. Where its tables leave something open, such as the order in which the parts of an expression change a
/// variable, this takes the side on which no mistake can stay unseen.
/// </remarks>
internal sealed class FunctionAnalysis
{
    private readonly Dictionary<FunctionDeclaration, FunctionUniformity> _functions;
    private readonly VariableHistory _variables;
    private readonly List<UniformityRequirement> _requirements = [];

    // Values that have a name, and the places of pointers that have one.
    private readonly Dictionary<Declaration, UniformityNode?> _values = [];
    private readonly Dictionary<Declaration, Place> _places = [];

    // The number of each variable, and of the one that a pointer leads to. Those behind the pointers that the function gets come first.
    private readonly Dictionary<Declaration, int> _numbers = [];
    private int _count;

    // The variables that each loop can change. The list is only for finding them.
    private readonly Dictionary<Statement, int[]> _loops = [];
    private readonly List<int> _changed = [];

    // Where a return, a break and a continue lead to.
    private readonly Junction _end;
    private Junction? _breaks, _continues;

    // How bad the findings of each rule are at the place where this is.
    private Severity[] _severities;

    // How invocations get to this place.
    private UniformityNode? _way;

    /// <param name="functions">All functions that this one calls.</param>
    /// <param name="inputs">For an entry point, which invocations get the same for each of its parameters. For other functions, this is null, because those that call it decide.</param>
    /// <param name="severities">How bad the findings of each rule are in the module.</param>
    public FunctionAnalysis(FunctionDeclaration function, Dictionary<FunctionDeclaration, FunctionUniformity> functions, Uniformity[]? inputs, Severity[] severities)
    {
        _functions = functions;
        _severities = severities;
        Parameter[] pointers = [.. function.Parameters.Where(parameter => parameter.ResolvedType is PointerType { Space: AddressSpace.Function })];
        foreach (Parameter pointer in pointers)
            _numbers.Add(pointer, _count++);
        FindVariables(function.Body);
        _variables = new VariableHistory(_count);

        int number = 0;
        foreach (Parameter parameter in function.Parameters)
        {
            UniformityNode? node = inputs is null ? UniformityNode.MakeInput(number) : UniformityNode.MakeSource(inputs[number], parameter);
            if (parameter.ResolvedType is PointerType)
                _places.Add(parameter, new Place(_numbers.GetValueOrDefault(parameter, -1), node, IsWhole: true));
            else
                _values.Add(parameter, node);
            number++;
        }

        InputCount = inputs is null ? number + pointers.Length : 0;
        for (int i = 0; i < pointers.Length; i++)
            _variables.Declare(i, UniformityNode.MakeInput(number + i));

        _end = _variables.Open();
        Use(function.Attributes);
        Visit(function.Body);
        _variables.Close(CanGoOn(function.Body));
        Contents = [.. Enumerable.Range(0, pointers.Length).Select(i => _variables[i])];
    }

    /// <summary>How many inputs the function has whose uniformity nobody knows here.</summary>
    public int InputCount { get; }

    public IReadOnlyList<UniformityRequirement> Requirements => _requirements;

    /// <summary>What the value depends on that the function returns.</summary>
    public UniformityNode? Result { get; private set; }

    /// <summary>What that depends on which is behind its pointers to variables of other functions when it ends.</summary>
    public UniformityNode?[] Contents { get; }

    private static bool CanGoOn(Statement statement) => (statement.Behavior & Behavior.Next) != 0;

    /// <summary>Gives a number to each variable, and finds out which ones change in each loop.</summary>
    private void FindVariables(Statement statement)
    {
        int start = _changed.Count;
        switch (statement)
        {
            case DeclarationStatement { Declaration: { Kind: VariableKind.Var } variable }:
                _numbers.Add(variable, _count++);
                break;
            case DeclarationStatement { Declaration: { ResolvedType: PointerType, Initializer: { } pointer } constant }:
                _numbers.Add(constant, FindVariable(pointer));
                break;
            case AssignmentStatement { Target: { } target }:
                _changed.Add(FindVariable(target));
                break;
            case IncrementStatement { Target: var target }:
                _changed.Add(FindVariable(target));
                break;
        }

        foreach (SyntaxNode? part in statement.GetParts())
        {
            if (part is Statement inside)
                FindVariables(inside);
            else if (part is Expression expression)
                FindCalls(expression);
        }

        if (statement is LoopStatement or ForStatement or WhileStatement)
        {
            int[] changed = [.. _changed.Skip(start).Where(variable => variable >= 0).Distinct()];
            _loops.Add(statement, changed);
            _changed.RemoveRange(start, _changed.Count - start);
            _changed.AddRange(changed);
        }
    }

    /// <summary>Finds the variables that functions get a pointer to in an expression. They can change them.</summary>
    private void FindCalls(Expression expression)
    {
        var open = new Stack<Expression>([expression]);
        while (open.TryPop(out Expression? next))
        {
            if (next is CallExpression { Callee.Declaration: FunctionDeclaration } call)
                _changed.AddRange(call.Arguments.Where(IsPointerToVariable).Select(FindVariable));
            foreach (Expression part in next.GetParts())
                open.Push(part);
        }
    }

    private static bool IsPointerToVariable(Expression expression) => expression.TargetType is PointerType { Space: AddressSpace.Function };

    /// <summary>Finds the variable of this function to which a place or a pointer belongs.</summary>
    /// <returns>Its number, or -1 if this is somewhere else.</returns>
    private int FindVariable(Expression expression)
    {
        while (expression is not NameExpression)
            expression = expression.GetParts()[0];
        return _numbers.GetValueOrDefault(((NameExpression)expression).Declaration!, -1);
    }

    /// <summary>
    /// Goes through a statement, and through those that are in it. They can be in each other 127 times, and expressions even more often. So the methods for these are
    /// kept small.
    /// </summary>
    private void Visit(Statement statement)
    {
        Severity[] severities = _severities;
        Use(statement.Attributes);
        switch (statement)
        {
            case BlockStatement block:
                VisitAll(block.Statements);
                break;
            case IfStatement condition:
                Visit(condition);
                break;
            case SwitchStatement choice:
                Visit(choice);
                break;
            case LoopStatement loop:
                // The part behind 'continuing' is in the same braces. So filters in front of these are for it as well.
                Use(loop.Body.Attributes);
                VisitRounds(loop, null, loop.Body, loop.Continuing?.Body, loop.Continuing?.BreakCondition);
                break;
            case ForStatement loop:
                if (loop.Initializer is not null)
                    Visit(loop.Initializer);
                VisitRounds(loop, loop.Condition, loop.Body, loop.Update, null);
                break;
            case WhileStatement loop:
                VisitRounds(loop, loop.Condition, loop.Body, null, null);
                break;
            default:
                VisitStep(statement);
                break;
        }

        _severities = severities;
    }

    private void VisitAll(Statement[] statements)
    {
        // No way leads to what is behind a return, for example. So that does not count.
        foreach (Statement statement in statements)
        {
            Visit(statement);
            if (!CanGoOn(statement))
                break;
        }
    }

    /// <summary>Goes through a statement that has no others in it.</summary>
    private void VisitStep(Statement statement)
    {
        switch (statement)
        {
            case DeclarationStatement { Declaration: var variable }:
                Visit(variable);
                break;
            case AssignmentStatement assignment:
                Visit(assignment);
                break;
            case IncrementStatement { Target: var target }:
                Place place = FindPlace(target);
                Store(place, Load(target, place));
                break;
            case CallStatement { Call: var call }:
                Visit(call);
                break;
            case BreakStatement:
                _variables.GoTo(_breaks!);
                break;
            case ContinueStatement:
                _variables.GoTo(_continues!);
                break;
            case ReturnStatement result:
                if (result.Value is not null)
                    Result = UniformityNode.Join(Result, Visit(result.Value));
                _variables.GoTo(_end);
                break;
        }
    }

    /// <summary>Changes how bad findings are from here on. Filters for rules that nobody knows change nothing.</summary>
    private void Use(SyntaxAttribute[] attributes)
    {
        foreach (SyntaxAttribute attribute in attributes)
        {
            if (attribute.Filter is { } filter)
                _severities = Change(_severities, filter.Rule, filter.Severity);
        }
    }

    public static Severity[] Change(Severity[] severities, string rule, Severity severity)
    {
        severities = [.. severities];
        severities[(int)Array.Find(TriggeringRuleTable.All, known => known.Name == rule).Rule] = severity;
        return severities;
    }

    private void Visit(VariableDeclaration variable)
    {
        if (variable.Kind == VariableKind.Var)
            _variables.Declare(_numbers[variable], variable.Initializer is null ? _way : Visit(variable.Initializer));
        else if (variable.ResolvedType is PointerType)
            _places.Add(variable, FindPlace(variable.Initializer!));
        else
            _values.Add(variable, Visit(variable.Initializer!));
    }

    private void Visit(AssignmentStatement assignment)
    {
        if (assignment.Target is not { } target)
        {
            Visit(assignment.Value);
            return;
        }

        // The left side comes first, also with what is there before.
        Place place = FindPlace(target);
        UniformityNode? before = assignment.Sign is null ? null : Load(target, place);
        Store(place, UniformityNode.Join(before, Visit(assignment.Value)));
    }

    private void Visit(IfStatement condition)
    {
        // If there is a condition behind an else, it is in this else with everything that follows. So the ways come together from the inside to the outside.
        var levels = new Stack<(UniformityNode? Before, UniformityNode? End, Behavior? Behavior)>();
        Junction end = _variables.Open();
        foreach (IfClause clause in condition.Clauses)
        {
            UniformityNode? before = _way, way = Decide(clause.Condition);
            VisitWay(way, clause.Body, end);
            levels.Push((before, _way, clause.Body.Behavior));
            _way = way;
        }

        if (condition.Otherwise is not null)
            Visit(condition.Otherwise);
        Behavior? behavior = condition.Otherwise is null ? Behavior.Next : condition.Otherwise.Behavior;
        _variables.Close((behavior & Behavior.Next) != 0);
        while (levels.TryPop(out (UniformityNode? Before, UniformityNode? End, Behavior? Behavior) level))
        {
            behavior |= level.Behavior;
            _way = behavior == Behavior.Next ? level.Before : UniformityNode.Join(level.End, _way);
        }
    }

    private void Visit(SwitchStatement choice)
    {
        (UniformityNode? before, Junction? breaks) = (_way, _breaks);
        UniformityNode? way = Decide(choice.Selector), end = null;
        Use(choice.BodyAttributes);
        _breaks = _variables.Open();
        foreach (SwitchClause clause in choice.Clauses)
        {
            VisitWay(way, clause.Body, _breaks);
            end = UniformityNode.Join(end, _way);
        }

        _variables.Close(isReached: false);
        _breaks = breaks;
        _way = choice.Behavior == Behavior.Next ? before : end;
    }

    /// <summary>Goes through a loop.</summary>
    /// <param name="condition">With what each round begins. If it is false, this is the end of the loop.</param>
    /// <param name="end">What runs between two rounds.</param>
    /// <param name="breakCondition">What ends the loop behind this.</param>
    private void VisitRounds(Statement loop, Expression? condition, BlockStatement body, Statement? end, Expression? breakCondition)
    {
        (UniformityNode? before, Junction? breaks, Junction? continues) = (_way, _breaks, _continues);
        bool isRepeated = (body.Behavior & (Behavior.Next | Behavior.Continue)) != 0;

        // Each round begins with what was there before the loop, or with what the round before has left.
        int[] changed = isRepeated ? _loops[loop] : [];
        var starts = new UniformityNode[changed.Length];
        UniformityNode? start = isRepeated ? _way = UniformityNode.BeginRounds(_way) : null;
        for (int i = 0; i < changed.Length; i++)
            _variables[changed[i]] = starts[i] = UniformityNode.BeginRounds(_variables[changed[i]]);

        _breaks = _variables.Open();
        _continues = _variables.Open();
        if (condition is not null)
        {
            _way = Decide(condition);
            _variables.GoTo(_breaks);
        }

        Visit(body);
        _variables.Close(CanGoOn(body));
        if (isRepeated)
        {
            if (end is not null)
                Visit(end);
            if (breakCondition is not null)
            {
                Use(end!.Attributes);
                _way = Decide(breakCondition);
            }

            start!.EndRound(_way);
            for (int i = 0; i < changed.Length; i++)
                starts[i].EndRound(_variables[changed[i]]);
        }

        _variables.Close(isRepeated && breakCondition is not null);
        (_breaks, _continues) = (breaks, continues);

        // Behind a loop, all are together again, unless some of them may have left the function.
        if ((body.Behavior & Behavior.Return) == 0)
            _way = before;
    }

    /// <summary>Goes one of several ways to a junction.</summary>
    /// <param name="way">How invocations get to it.</param>
    private void VisitWay(UniformityNode? way, BlockStatement body, Junction end)
    {
        int start = _variables.Here;
        _way = way;
        Visit(body);
        if (CanGoOn(body))
            _variables.GoTo(end);
        _variables.GoBack(start);
    }

    /// <summary>Goes through a value that decides about the way of invocations.</summary>
    /// <returns>How they get to what is behind it.</returns>
    private UniformityNode? Decide(Expression value) => UniformityNode.Decide(_way, Visit(value), value);

    /// <summary>Goes through an expression whose value is needed.</summary>
    /// <returns>What this value depends on. The way to here is always a part of this.</returns>
    private UniformityNode? Visit(Expression expression)
    {
        // Whatever is known before the shader runs is the same for all.
        if (expression.Phase != Phase.Run)
            return _way;
        return expression switch
        {
            // A pointer is only about the place, and not about what is there.
            { Type: PointerType } => FindPlace(expression).Node,
            { Type: ReferenceType or SwizzleType } => Load(expression, FindPlace(expression)),
            NameExpression name => UniformityNode.Join(_way, _values[name.Declaration!]),
            CallExpression call => call.Callee.Declaration is FunctionDeclaration function ? VisitCall(call, _functions[function]) : VisitCall(call),
            BinaryExpression { Sign: TokenKind.AndAnd or TokenKind.OrOr } binary => VisitDecision(binary),
            BinaryExpression binary => UniformityNode.Join(Visit(binary.Left), Visit(binary.Right)),
            IndexExpression index => UniformityNode.Join(Visit(index.Container), Visit(index.Index)),
            MemberExpression member => Visit(member.Container),
            UnaryExpression unary => Visit(unary.Operand),
            _ => _way,
        };
    }

    /// <summary>Goes through <c>a &amp;&amp; b</c> or <c>a || b</c>. Only some invocations may get to the right side.</summary>
    private UniformityNode? VisitDecision(BinaryExpression binary)
    {
        UniformityNode? before = _way;
        _way = Decide(binary.Left);
        Junction end = _variables.Open();
        _variables.GoTo(end);
        UniformityNode? value = Visit(binary.Right);
        _variables.Close(isReached: true);
        _way = before;
        return value;
    }

    /// <summary>Goes through a call of a built-in function, or of a type that makes a value.</summary>
    private UniformityNode? VisitCall(CallExpression call)
    {
        UniformityNode? node = _way;
        var arguments = new UniformityNode?[call.Arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
            node = UniformityNode.Join(node, arguments[i] = Visit(call.Arguments[i]));
        if (call.Signature is not { } signature)
            return node;

        if (signature.Rule != TriggeringRule.None)
        {
            var need = new UniformityNeed(signature.Rule, _severities[(int)signature.Rule], call, null);
            Require(need);
            if (signature.SameArgument is { } same)
                Require(need with { Argument = call.Arguments[same] }, call.Arguments[same], arguments[same]);
        }

        // Others can change what is in memory at any time.
        bool isFromMemory = call.Arguments switch
        {
            [{ TargetType: PointerType { Store: AtomicType } }, ..] => signature.Rule == TriggeringRule.None,
            [{ TargetType: TextureType { Access: Access.ReadWrite } }, ..] => call.Callee.Name.Text == "textureLoad",
            _ => false,
        };
        return UniformityNode.Join(node, UniformityNode.MakeSource(isFromMemory ? Uniformity.None : signature.Uniformity, call));
    }

    /// <summary>Goes through a call of a function of the module.</summary>
    private UniformityNode? VisitCall(CallExpression call, FunctionUniformity function)
    {
        int count = call.Arguments.Length;
        var places = new List<(Place Place, Expression Argument)>();
        var inputs = new UniformityNode?[count + function.Contents.Length];
        for (int i = 0; i < count; i++)
        {
            Expression argument = call.Arguments[i];
            if (IsPointerToVariable(argument))
            {
                places.Add((FindPlace(argument), argument));
                inputs[i] = places[^1].Place.Node;
            }
            else
            {
                inputs[i] = Visit(argument);
            }
        }

        for (int i = 0; i < places.Count; i++)
            inputs[count + i] = _variables[places[i].Place.Variable];
        foreach ((int? input, UniformityNeed need) in function.Needs)
        {
            if (input is { } number)
                Require(need, number < count ? call.Arguments[number] : places[number - count].Argument, inputs[number]);
            else
                Require(need);
        }

        // All this comes from what was there before the call.
        UniformityNode?[] contents = [.. function.Contents.Select(MakeResult)];
        for (int i = 0; i < contents.Length; i++)
            Store(places[i].Place, contents[i]);
        return MakeResult(function.Result);

        UniformityNode? MakeResult(UniformityResult result) =>
            UniformityNode.MakeResult(UniformityNode.Join(_way, UniformityNode.MakeSource(result.Uniformity, call)), inputs, result.Inputs);
    }

    private void Require(UniformityNeed need, Expression? argument = null, UniformityNode? value = null)
    {
        if (need.Severity != Severity.Off)
            _requirements.Add(new UniformityRequirement(need, _way, argument, value));
    }

    /// <summary>Finds the place that an expression stands for, or to which it leads if it is a pointer.</summary>
    private Place FindPlace(Expression expression)
    {
        Place place;
        switch (expression)
        {
            case NameExpression { Declaration: { } declaration }:
                return _places.TryGetValue(declaration, out place)
                    ? place with { Node = UniformityNode.Join(_way, place.Node) }
                    : new Place(_numbers.GetValueOrDefault(declaration, -1), _way, IsWhole: true);
            case UnaryExpression { Operand: var operand }:
                return FindPlace(operand);
            case IndexExpression index:
                place = FindPlace(index.Container);
                return new Place(place.Variable, UniformityNode.Join(place.Node, Visit(index.Index)), IsWhole: false);
            case MemberExpression { Container: var container } member:
                place = FindPlace(container);
                return place with { IsWhole = place.IsWhole && member.Type is SwizzleType view && view.Components.Length == view.Vector.Size };
            default:
                // Only a view of a buffer is a pointer.
                var call = (CallExpression)expression;
                place = FindPlace(call.Arguments[0]);
                UniformityNode? node = place.Node;
                foreach (Expression argument in call.Arguments[1..])
                    node = UniformityNode.Join(node, Visit(argument));
                return new Place(place.Variable, node, IsWhole: false);
        }
    }

    /// <summary>Finds what a value from memory depends on.</summary>
    private UniformityNode? Load(Expression expression, Place place)
    {
        if (place.Variable >= 0)
            return UniformityNode.Join(place.Node, _variables[place.Variable]);

        // Each invocation has its own private variables. And if several can write to the same place, one of them can do that while another one reads it.
        return expression.Type is ReferenceType { Access: Access.Read } ? place.Node : UniformityNode.MakeSource(Uniformity.None, expression);
    }

    private void Store(Place place, UniformityNode? value)
    {
        if (place.Variable < 0)
            return;

        // If this is only a part of the variable, the others keep what they have. And which part it is can be different in each invocation.
        if (!place.IsWhole)
            value = UniformityNode.Join(UniformityNode.Join(_variables[place.Variable], place.Node), value);
        _variables[place.Variable] = value;
    }

    /// <summary>A place in memory, or a pointer to it.</summary>
    /// <param name="Variable">The number of the variable of this function in which it is, or -1 if it is somewhere else.</param>
    /// <param name="Node">What decides which place it is.</param>
    /// <param name="IsWhole">Whether it is a whole variable.</param>
    private readonly record struct Place(int Variable, UniformityNode? Node, bool IsWhole);
}
