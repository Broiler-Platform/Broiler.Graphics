using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Estimates how much work it is for a driver to translate a pruned shader. Drivers put the body of a
/// function in the place of every call. So thirty short functions that each call the one before twice
/// describe a billion copies, and the driver would go on until all memory is used up. It works inside the
/// application, and nobody could stop it.
/// <para>
/// Drivers also repeat the body of a loop if that does not become too long, and each one has rules of its own
/// for that. This class does not rely on them. It counts every round of a short loop. For all other loops, it
/// has the writer hide from the driver how many rounds there are (<see cref="GlslForStatement.HidesEnd"/>).
/// </para>
/// <para>
/// The unit is a quarter of a simple operation. What takes a driver longer counts for more. The weights come
/// from Mesa's software driver, which got ever larger shaders of every kind. With most kinds, its time grows
/// with the square of the size. The weights are such that all kinds take about the same time at the limit, and
/// none takes much more than a gigabyte.
/// </para>
/// </summary>
internal sealed class GlslEstimator
{
    private const long Operation = 4;
    private const long MatrixOperation = 6;
    private const long WholeDivision = 32;
    private const long Conversion = 40;
    private const long OpenIndex = 24;
    private const long OpenBlockRead = 60;
    private const long TextureRead = 384;
    private const long Call = 32;
    private const long Branch = 16;
    private const long Jump = 256;
    private const long Loop = 320;
    private const long ArrayElement = 12;

    /// <summary>More rounds than drivers put one after the other.</summary>
    private const int LongestShortLoop = 32;

    /// <summary>A few nested calls can ask for more than any number type holds, so nothing here grows any further.</summary>
    private const long Most = long.MaxValue / 4;

    private readonly GlslResources _resources;
    private readonly GlslDiagnostics _diagnostics;
    private readonly long _limit;
    private readonly long _longestRepetition;

    /// <summary>The work of each function together with all that it calls.</summary>
    private readonly Dictionary<GlslFunction, long> _functions = [];

    /// <summary>The sum for what is being looked at.</summary>
    private long _work;

    /// <summary>The last statement of the function. A return at this place is no jump.</summary>
    private GlslStatement? _last;

    private GlslEstimator(GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        _resources = resources;
        _diagnostics = diagnostics;
        _limit = limits.DriverWork;
        _longestRepetition = limits.Repetition;
    }

    /// <summary>
    /// Looks at a shader that has no error so far, and adds one if it is too much for a driver. Answers how much
    /// it is, or 0 if it is too much.
    /// </summary>
    public static long Check(GlslShader shader, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var estimator = new GlslEstimator(resources, limits, diagnostics);
        try
        {
            // Variables get their initial values when the shader starts.
            foreach (GlslVariable variable in shader.Globals.Where(variable => variable.IsActive && variable.Kind == GlslVariableKind.Ordinary))
                estimator.AddVariable(variable.Type, variable.InitialValue);
            return estimator.WorkOf(shader.Main!, estimator._work);
        }
        catch (GlslStopException)
        {
            // The message says why.
            return 0;
        }
    }

    /// <summary>
    /// The work of a function together with all that it calls. Those come first, so that never more than one
    /// body is being looked at. The check has seen to it that calls are not nested too deeply for this.
    /// </summary>
    /// <param name="before">What there is to do before the function starts.</param>
    private long WorkOf(GlslFunction function, long before = 0)
    {
        if (_functions.TryGetValue(function, out long known))
            return known;

        // Without a body, only something calls it that can never happen.
        foreach ((GlslFunction called, _) in function.Calls)
        {
            if (called.ActiveBody is not null)
                WorkOf(called);
        }

        _work = before;
        _last = function.ActiveBody!.Statements.LastOrDefault();
        foreach (GlslParameter parameter in function.Parameters)
            Add(parameter.Direction == GlslDirection.Out ? WorkOfZeros(parameter.Type) : 0);
        AddStatement(function.ActiveBody);
        if (_work > _limit)
        {
            _diagnostics.Error(function.Definition!.Position, function.Name, "too much work for a driver, together with the functions that this one calls");
            throw new GlslStopException();
        }

        _functions.Add(function, _work);
        return _work;
    }

    // ---- statements --------------------------------------------------------------------------------

    private void AddStatement(GlslStatement? statement)
    {
        if (statement is null)
            return;
        _diagnostics.EnsureStack(statement);
        switch (statement)
        {
            case GlslBlock block:
                foreach (GlslStatement next in block.Statements)
                    AddStatement(next);
                break;
            case GlslExpressionStatement { Expression: { } expression }:
                AddExpression(expression);
                break;
            case GlslDeclarationStatement { Declaration: GlslVariableDeclaration declaration }:
                foreach (GlslVariableSyntax variable in declaration.Variables)
                    AddVariable(variable.Variable!.Type, variable.Initializer);
                break;
            case GlslIfStatement choice:
                Add(Branch);
                AddExpression(choice.Condition);
                AddStatement(choice.Then);
                AddStatement(choice.Otherwise);
                break;
            case GlslSwitchStatement choice:
                AddExpression(choice.Value);
                AddStatement(choice.Body);
                break;
            case GlslLabel:
                Add(Branch);
                break;
            case GlslLoopStatement loop:
                AddLoop(loop);
                break;
            case GlslJumpStatement jump:
                Add(jump == _last ? 0 : Jump);
                if (jump.Value is not null)
                    AddExpression(jump.Value);
                break;
        }
    }

    private void AddVariable(GlslType type, GlslExpression? initialValue)
    {
        if (initialValue is null)
            Add(WorkOfZeros(type));
        else
            AddExpression(initialValue);
    }

    private static long WorkOfZeros(GlslType type) =>
        Sum(Product(type.ContainsArray ? ArrayElement : 1, type.Size), Product(Loop, GlslWriter.LoopsForZeros(type)));

    private void AddLoop(GlslLoopStatement loop)
    {
        long before = _work;
        _work = 0;
        AddCondition(loop switch
        {
            GlslForStatement counting => counting.Condition,
            GlslWhileStatement again => again.Condition,
            _ => new GlslCondition(((GlslDoStatement)loop).Condition, null),
        });
        if (loop is GlslForStatement { Step: { } step })
            AddExpression(step);
        AddStatement(loop.Body);

        long one = _work, all = Product(one, RoundsOf(loop));
        if (all > _longestRepetition)
        {
            loop.HidesEnd = true;
            all = one;
        }

        _work = before;
        Add(Loop);
        Add(Math.Max(all, one));
    }

    private void AddCondition(GlslCondition? condition)
    {
        if (condition?.Expression is { } expression)
            AddExpression(expression);
        foreach (GlslVariableSyntax variable in condition?.Variable?.Variables ?? [])
            AddVariable(variable.Variable!.Type, variable.Initializer);
    }

    /// <summary>
    /// How often a loop repeats its body, if nothing ends it before. It counts from one constant to another by
    /// a third (GLSL ES 1.00, Appendix A, 4). What never gets there takes more rounds than any number says, and so does a
    /// loop of GLSL ES 3.00 that counts in another way or not at all.
    /// </summary>
    private static long RoundsOf(GlslLoopStatement anyLoop)
    {
        static double Number(GlslExpression expression) => expression.Type.Basic switch
        {
            GlslBasicType.Int => expression.Value!.Int(0),
            GlslBasicType.UInt => expression.Value!.UInt(0),
            _ => expression.Value!.Float(0),
        };

        if (anyLoop is not GlslForStatement { Counter: { } counter } loop)
            return Most;
        var condition = (GlslBinaryExpression)loop.Condition!.Value.Expression!;
        double start = Number(counter.Initializer!);
        double end = Number(condition.Right);
        double step = loop.Step switch
        {
            GlslBinaryExpression { Sign: GlslTokenKind.AddAssign } change => Number(change.Right),
            GlslBinaryExpression change => -Number(change.Right),
            GlslUnaryExpression { Sign: GlslTokenKind.Increment } => 1,
            _ => -1,
        };
        bool starts = condition.Sign switch
        {
            GlslTokenKind.Less => start < end,
            GlslTokenKind.LessOrEqual => start <= end,
            GlslTokenKind.Greater => start > end,
            GlslTokenKind.GreaterOrEqual => start >= end,
            GlslTokenKind.EqualTo => start == end,
            _ => start != end,
        };
        if (!starts)
            return 0;
        if (condition.Sign == GlslTokenKind.EqualTo && step != 0)
            return 1;
        double rounds = (end - start) / step;
        return rounds is >= 0 and < int.MaxValue ? (long)rounds + 1 : Most;
    }

    // ---- expressions -------------------------------------------------------------------------------

    private void AddExpression(GlslExpression expression)
    {
        _diagnostics.EnsureStack(expression);
        expression = GlslPruner.ActivePart(expression);
        if (expression is GlslNameExpression || expression.Value is { Type.IsPlain: true })
        {
            Add(WorkOfCopy(expression.Type));
            Add(expression.HidesIndex ? WorkOfHiddenCopy(expression.Type) : 0);
            return;
        }

        Add(Product(Operation, WorkOfCopy(expression.Type)));
        switch (expression)
        {
            case GlslIndexExpression or GlslFieldExpression:
                AddPath(expression);
                break;
            case GlslLengthExpression length:
                AddExpression(length.Operand);
                break;
            case GlslCallExpression call:
                foreach (GlslExpression argument in call.Arguments)
                    AddExpression(argument);
                AddCall(call);
                break;
            case GlslUnaryExpression unary:
                AddExpression(unary.Operand);
                break;
            case GlslBinaryExpression binary:
                Add(WorkOfOperator(binary));
                AddExpression(binary.Left);
                AddExpression(binary.Right);
                break;
            case GlslConditionalExpression choice:
                AddExpression(choice.Condition);
                AddExpression(choice.WhenTrue);
                AddExpression(choice.WhenFalse);
                break;
            case GlslSequenceExpression sequence:
                foreach (GlslExpression item in GlslPruner.ActiveItems(sequence))
                    AddExpression(item);
                break;
        }
    }

    /// <summary>
    /// The way to a part of something larger, of which nothing but that part is copied. For an index that is
    /// not constant, some drivers make a branch for each element, unless it is a uniform. In a block, they compare the
    /// place of each number with the size of the buffer. And what has no name has to be put somewhere first.
    /// </summary>
    private void AddPath(GlslExpression expression)
    {
        long branches = 0, open = 0, numbers = expression.Type.Size;
        bool isHidden = expression.HidesIndex;
        Add(isHidden ? WorkOfHiddenCopy(expression.Type) : 0);
        while (true)
        {
            switch (expression)
            {
                case GlslIndexExpression index:
                    AddExpression(index.Index);
                    if (index.Index.Value is null || (isHidden && !index.Operand.Type.IsVector))
                        (branches, open) = (branches + index.Operand.Type.IndexCount, open + OpenIndex);
                    expression = GlslPruner.ActivePart(index.Operand);
                    break;
                case GlslFieldExpression field:
                    expression = GlslPruner.ActivePart(field.Operand);
                    break;
                case GlslNameExpression name:
                    Add(open + (name.Variable!.Kind == GlslVariableKind.Uniform ? 1 : branches));
                    Add(open > 0 && name.Variable.Block is not null ? Product(OpenBlockRead, numbers) : 0);
                    return;
                default:
                    Add(open + branches);
                    Add(open > 0 ? Product(ArrayElement, expression.Type.Size) : 0);
                    AddExpression(expression);
                    return;
            }
        }
    }

    private void AddCall(GlslCallExpression call)
    {
        // With an index that is not constant into an array of samplers, there is a branch with a call for each element.
        long times = 1;
        foreach (GlslExpression argument in call.Arguments.Where(argument => argument.Type.ContainsSampler))
            times = Product(times, GlslWriter.BranchesFor(argument, _resources));
        Add(times == 1 ? 0 : Product(times, Branch));

        if (call.Function is { } function)
            Add(Product(times, Sum(Call, _functions[function])));
        else if (call.Arguments.Any(argument => argument.Type.IsSampler))
            Add(Product(times, TextureRead));
        else if (!call.IsConstructor)
            Add(Product(WorkOfBuiltIn(call.Name), call.Arguments.Max(argument => argument.Type.Size)));
        else if (call.Type.Basic is GlslBasicType.Int or GlslBasicType.UInt or GlslBasicType.Bool)
            Add(Conversion * call.Arguments.Where(argument => argument.Type.Basic == GlslBasicType.Float).Sum(argument => (long)argument.Type.Size));
    }

    /// <summary>What a function of the language takes for each number that it calculates with.</summary>
    private static long WorkOfBuiltIn(string name) => name switch
    {
        "packHalf2x16" => 200,
        "pow" or "sinh" or "cosh" or "tanh" or "asinh" or "acosh" or "atanh" => 192,
        "tan" or "atan" => 144,
        "sin" or "cos" or "asin" or "acos" or "exp" or "log" or "exp2" or "log2" or "unpackHalf2x16" => 96,
        "inverse" => 64,
        "mix" or "determinant" => 48,
        "packSnorm2x16" or "packUnorm2x16" => 40,
        "min" or "max" or "clamp" or "refract" or "fwidth" => 32,
        _ => 16,
    };

    /// <summary>What products with a matrix and divisions of whole numbers take more than other operations.</summary>
    private static long WorkOfOperator(GlslBinaryExpression binary)
    {
        GlslType left = binary.Left.Type, right = binary.Right.Type;
        if (binary.Sign is GlslTokenKind.Slash or GlslTokenKind.DivideAssign or GlslTokenKind.Percent or GlslTokenKind.RemainderAssign && left.IsWhole)
            return WholeDivision * binary.Type.Size;
        if (binary.Sign is not (GlslTokenKind.Star or GlslTokenKind.MultiplyAssign) || left.IsScalar || right.IsScalar)
            return 0;
        return MatrixOperation * (left.IsMatrix && right.IsMatrix ? left.Size * right.Columns : left.IsMatrix ? left.Size : right.IsMatrix ? right.Size : 0);
    }

    // ---- numbers -----------------------------------------------------------------------------------

    /// <summary>
    /// What it takes to hand on a value. A vector is one thing for a driver. It takes everything else apart, and
    /// for large arrays and structures the time grows with the square of the size.
    /// </summary>
    private static long WorkOfCopy(GlslType type) =>
        type.IsScalar || type.IsVector ? 1 : Math.Max(Sum(type.Size, Product(type.Size, type.Size) / 256), 1);

    /// <summary>
    /// What it takes more if the driver cannot see that this is a copy (<see cref="GlslArrayCopies"/>). Every element is
    /// read with an index of its own then, in a loop that drivers repeat if it is short.
    /// </summary>
    private static long WorkOfHiddenCopy(GlslType type)
    {
        if (!type.HasElements)
            return 0;
        long inside = type.IsArray ? WorkOfHiddenCopy(type.Element) : 0;
        return type.Structure is { } structure && !type.IsArray
            ? structure.Fields.Aggregate(0L, (sum, field) => Sum(sum, WorkOfHiddenCopy(field.Type)))
            : Sum(Loop, Product(Math.Min(type.IndexCount, LongestShortLoop), Sum(OpenIndex + type.IndexCount, inside)));
    }

    private void Add(long work) => _work = Sum(_work, work);

    private static long Sum(long first, long second) => Math.Min(first + second, Most);

    private static long Product(long first, long second) => first == 0 || second <= Most / first ? first * second : Most;
}
