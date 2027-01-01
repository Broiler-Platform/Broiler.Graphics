using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Finds the arrays whose elements a driver must not follow (roadmap M8-9). When Mesa 25 sees that one array gets all
/// elements of another, it makes that a copy of the whole array. But it can miss that the other one has changed since
/// the elements were read. After <c>t = a; a = b; b = t;</c> with matrices or arrays, <c>b</c> then has the wrong
/// numbers, or Mesa never finishes the shader.
/// <para>
/// It only looks at arrays that have to be in memory, because the shader reads them with an index that is not
/// constant. So this looks for values that go from one such array to another, or back to the same one, as they are. They
/// can take a way through other variables and through functions. Wherever something reads an array on that way, the
/// writer hides the index (<see cref="GlslExpression.HidesIndex"/>), and the driver sees no such copy. Hardly any shader
/// needs this.
/// </para>
/// </summary>
internal sealed class GlslArrayCopies
{
    private readonly GlslShader _shader;
    private readonly GlslDiagnostics _diagnostics;
    private readonly HashSet<GlslVariable> _inMemory = [];

    /// <summary>For a variable or the result of a function, where its value or a part of it can come from without any change.</summary>
    private readonly Dictionary<object, HashSet<object>> _sources = [];

    /// <summary>The places where that value is read, each with its variable.</summary>
    private readonly List<(GlslVariable Variable, GlslExpression Expression)> _reads = [];

    /// <summary>The first look only finds out what is in memory.</summary>
    private bool _isSecondLook;

    /// <summary>The function that is being looked at.</summary>
    private GlslFunction? _function;

    private GlslArrayCopies(GlslShader shader, GlslDiagnostics diagnostics)
    {
        _shader = shader;
        _diagnostics = diagnostics;
    }

    /// <summary>Marks the places where a pruned shader reads such arrays.</summary>
    public static void Mark(GlslShader shader, GlslDiagnostics diagnostics)
    {
        var copies = new GlslArrayCopies(shader, diagnostics);
        try
        {
            copies.LookAtShader();
            if (copies._inMemory.Count == 0)
                return;
            copies._isSecondLook = true;
            copies.LookAtShader();
            copies.Mark();
        }
        catch (GlslStopException)
        {
            // The message says why.
        }
    }

    private void Mark()
    {
        // While a shader sorts an array, its numbers leave it and come back. They go to other places, so that is no copy of
        // the whole array. Only elements or fields that are arrays themselves could be copied like that.
        foreach ((object target, HashSet<object> sources) in _sources)
        {
            if (target is GlslVariable { Type: { HasElements: true, Structure: not { HasElements: true } } type } && !type.Element.HasElements)
                sources.RemoveWhere(source => source == target || (!HasElements(source) && _sources.TryGetValue(source, out HashSet<object>? own) && own.Count == 1 && own.Contains(target)));
        }

        var targets = new Dictionary<object, HashSet<object>>();
        foreach ((object target, HashSet<object> sources) in _sources)
        {
            foreach (object source in sources)
                Add(targets, source, target);
        }

        HashSet<object> after = Reach(targets), before = Reach(_sources);
        foreach ((GlslVariable variable, GlslExpression expression) in _reads)
        {
            // In an output of a fragment shader, an index has to be constant (GLSL ES 3.00, 4.3.6).
            expression.HidesIndex = variable.Type.HasElements && before.Contains(variable) && (after.Contains(variable) || _inMemory.Contains(variable))
                && !(variable.Kind == GlslVariableKind.Output && HasIndex(expression));
        }
    }

    /// <summary>Everything that is one step or more away from the arrays in memory.</summary>
    private HashSet<object> Reach(Dictionary<object, HashSet<object>> steps)
    {
        var reached = new HashSet<object>();
        var waiting = new Queue<object>(_inMemory);
        while (waiting.TryDequeue(out object? item))
        {
            foreach (object next in steps.TryGetValue(item, out HashSet<object>? all) ? all : [])
            {
                if (reached.Add(next))
                    waiting.Enqueue(next);
            }
        }

        return reached;
    }

    private static bool HasElements(object source) => (source is GlslVariable variable ? variable.Type : ((GlslFunction)source).ReturnType).HasElements;

    private static void Add(Dictionary<object, HashSet<object>> steps, object from, object to)
    {
        if (!steps.TryGetValue(from, out HashSet<object>? all))
            steps.Add(from, all = []);
        all.Add(to);
    }

    /// <summary>Nothing can go wrong with what never changes.</summary>
    private bool CanChange(GlslVariable variable) =>
        variable.Kind is GlslVariableKind.Ordinary or GlslVariableKind.ConstantParameter or GlslVariableKind.Output or GlslVariableKind.BuiltInOutput
            || (variable.Kind == GlslVariableKind.Varying && _shader.Stage == GlslStage.Vertex);

    // ---- statements --------------------------------------------------------------------------------

    private void LookAtShader()
    {
        foreach (GlslVariable variable in _shader.Globals.Where(variable => variable.IsActive && CanChange(variable)))
            LookAtVariable(variable, variable.InitialValue);
        foreach (GlslFunctionDeclaration declaration in _shader.Syntax.Declarations.OfType<GlslFunctionDeclaration>())
        {
            if (declaration is not { Body: not null, Function: { ActiveBody: { } body } function })
                continue;
            _function = function;
            foreach (GlslParameterSyntax parameter in declaration.Parameters.Where(parameter => parameter.Direction == GlslDirection.Out))
                LookAtVariable(parameter.Variable!, null);
            Look(body);
        }
    }

    private void LookAtVariable(GlslVariable variable, GlslExpression? initialValue)
    {
        if (initialValue is not null)
        {
            Look(initialValue);
            AddSources(variable, initialValue);
        }
        else if (GlslWriter.LoopsForZeros(variable.Type) > 0)
        {
            // The index in such a loop is not constant either.
            _inMemory.Add(variable);
        }
    }

    private void LookAtVariables(GlslVariableDeclaration? declaration)
    {
        foreach (GlslVariableSyntax variable in declaration?.Variables ?? [])
            LookAtVariable(variable.Variable!, variable.Initializer);
    }

    private void Look(GlslCondition? condition)
    {
        LookAtVariables(condition?.Variable);
        if (condition?.Expression is { } expression)
            Look(expression);
    }

    private void Look(GlslStatement? statement)
    {
        if (statement is null)
            return;
        _diagnostics.EnsureStack(statement);
        LookAtVariables(GlslPruner.VariablesIn(statement));
        switch (statement)
        {
            case GlslBlock block:
                foreach (GlslStatement next in block.Statements)
                    Look(next);
                break;
            case GlslExpressionStatement { IsDeclaration: false, Expression: { } expression }:
                Look(expression);
                break;
            case GlslIfStatement choice:
                Look(choice.Condition);
                Look(choice.Then);
                Look(choice.Otherwise);
                break;
            case GlslSwitchStatement choice:
                Look(choice.Value);
                Look(choice.Body);
                break;
            case GlslForStatement loop:
                Look(loop.Initializer);
                Look(loop.Condition);
                if (loop.Step is not null)
                    Look(loop.Step);
                Look(loop.Body);
                break;
            case GlslWhileStatement loop:
                Look(loop.Condition);
                Look(loop.Body);
                break;
            case GlslDoStatement loop:
                Look(loop.Condition);
                Look(loop.Body);
                break;
            case GlslJumpStatement { Value: { } value }:
                Look(value);
                AddSources(_function!, value);
                break;
        }
    }

    // ---- expressions -------------------------------------------------------------------------------

    private void Look(GlslExpression expression)
    {
        _diagnostics.EnsureStack(expression);
        expression = GlslPruner.ActivePart(expression);
        switch (expression)
        {
            case GlslIndexExpression index:
                if (index.Index.Value is null && RootOf(index) is { Type.HasElements: true } root && CanChange(root))
                    _inMemory.Add(root);
                Look(index.Operand);
                Look(index.Index);
                break;
            case GlslFieldExpression field:
                Look(field.Operand);
                break;
            case GlslLengthExpression length:
                Look(length.Operand);
                break;
            case GlslUnaryExpression unary:
                Look(unary.Operand);
                break;
            case GlslBinaryExpression binary:
                Look(binary.Left);
                Look(binary.Right);
                if (binary.Sign == GlslTokenKind.Assign && RootOf(binary.Left) is { } changed)
                    AddSources(changed, binary.Right);
                break;
            case GlslConditionalExpression choice:
                Look(choice.Condition);
                Look(choice.WhenTrue);
                Look(choice.WhenFalse);
                break;
            case GlslSequenceExpression sequence:
                foreach (GlslExpression item in GlslPruner.ActiveItems(sequence))
                    Look(item);
                break;
            case GlslCallExpression call:
                foreach (GlslExpression argument in call.Arguments)
                    Look(argument);
                if (call.Function is { } function)
                    AddParameters(function, call.Arguments);
                break;
        }
    }

    private void AddParameters(GlslFunction function, IReadOnlyList<GlslExpression> arguments)
    {
        for (int i = 0; i < arguments.Count; i++)
        {
            GlslVariable parameter = function.Definition!.Parameters[i].Variable!;
            GlslDirection direction = function.Parameters[i].Direction;
            if (direction != GlslDirection.Out)
                AddSources(parameter, arguments[i]);
            if (direction != GlslDirection.In && RootOf(arguments[i]) is { } changed)
                AddSource(changed, parameter);
        }
    }

    /// <summary>Whether a part of a variable is an element of something, or a part of one.</summary>
    public static bool HasIndex(GlslExpression part)
    {
        while (GlslPruner.ActivePart(part) is GlslFieldExpression field)
            part = field.Operand;
        return GlslPruner.ActivePart(part) is GlslIndexExpression;
    }

    /// <summary>The variable that an expression is a part of, or null if it is none.</summary>
    private static GlslVariable? RootOf(GlslExpression expression)
    {
        while (true)
        {
            switch (GlslPruner.ActivePart(expression))
            {
                case GlslIndexExpression index:
                    expression = index.Operand;
                    break;
                case GlslFieldExpression field:
                    expression = field.Operand;
                    break;
                case GlslNameExpression name:
                    return name.Variable;
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// Finds what an expression hands on as it is. That includes calculations that change nothing, because the driver sees
    /// through these as well.
    /// </summary>
    private void AddSources(object target, GlslExpression expression)
    {
        if (!_isSecondLook)
            return;
        _diagnostics.EnsureStack(expression);
        expression = GlslPruner.ActivePart(expression);
        switch (expression)
        {
            case GlslNameExpression or GlslIndexExpression or GlslFieldExpression:
                if (RootOf(expression) is { } root)
                {
                    AddSource(target, root);
                    _reads.Add((root, expression));
                }

                break;
            case GlslCallExpression { IsConstructor: true } call:
                foreach (GlslExpression argument in call.Arguments)
                {
                    // Otherwise it becomes another kind of number.
                    if (argument.Type.Basic == call.Type.Basic || call.Type.Basic == GlslBasicType.Structure)
                        AddSources(target, argument);
                }

                break;
            case GlslCallExpression { Function: { } function }:
                AddSource(target, function);
                break;
            case GlslConditionalExpression choice:
                AddSources(target, choice.WhenTrue);
                AddSources(target, choice.WhenFalse);
                break;
            case GlslSequenceExpression sequence:
                AddSources(target, sequence.Items[^1]);
                break;
            case GlslBinaryExpression { Sign: GlslTokenKind.Assign } assignment:
                // What is on its right has been looked at already.
                if (RootOf(assignment.Left) is { } changed)
                    AddSource(target, changed);
                break;
            case GlslUnaryExpression unary:
                AddSources(target, unary.Operand);
                break;
            case GlslBinaryExpression { Right.Value: { } value } binary when IsNeutral(value):
                AddSources(target, binary.Left);
                break;
            case GlslBinaryExpression { Left.Value: { } value } binary when IsNeutral(value):
                AddSources(target, binary.Right);
                break;
            case GlslCallExpression { Name: "transpose" } call:
                AddSources(target, call.Arguments[0]);
                break;
            case GlslCallExpression { Name: "mix", Arguments: [var first, var second, { Value: { } value }] } when IsNeutral(value):
                AddSources(target, first);
                AddSources(target, second);
                break;
        }
    }

    /// <summary>Whether a constant consists of 0, 1 and -1. Each of them leaves a number as it is for some operators.</summary>
    private static bool IsNeutral(GlslConstant value)
    {
        for (int i = 0; i < value.Count; i++)
        {
            if (value.Type.Basic switch
            {
                GlslBasicType.Float => value.Float(i) is not (0 or 1 or -1),
                GlslBasicType.Int => value.Int(i) is not (0 or 1 or -1),
                GlslBasicType.UInt => value.UInt(i) is not (0 or 1 or uint.MaxValue),
                _ => false,
            })
            {
                return false;
            }
        }

        return true;
    }

    private void AddSource(object target, object source)
    {
        if (!_isSecondLook || (source is GlslVariable variable && !CanChange(variable)))
            return;
        Add(_sources, target, source);
    }
}
