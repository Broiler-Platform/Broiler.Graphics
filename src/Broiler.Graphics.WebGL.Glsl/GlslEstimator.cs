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
    private const long OpenIndex = 24;
    private const long TextureRead = 384;
    private const long Call = 32;
    private const long Branch = 16;
    private const long Jump = 256;
    private const long Loop = 320;
    private const long ArrayElement = 12;

    /// <summary>
    /// Up to this much for all rounds together, a driver may repeat the body of a loop. This is more than
    /// Mesa ever repeats of an ordinary shader.
    /// </summary>
    private const long LongestRepetition = 1 << 15;

    /// <summary>A few nested calls can ask for more than any number type holds, so nothing here grows any further.</summary>
    private const long Most = long.MaxValue / 4;

    private readonly GlslShader _shader;
    private readonly GlslResources _resources;
    private readonly GlslDiagnostics _diagnostics;
    private readonly long _limit;

    /// <summary>The work of each function together with all that it calls.</summary>
    private readonly Dictionary<GlslFunction, long> _functions = [];

    /// <summary>The sum for what is being looked at.</summary>
    private long _work;

    /// <summary>The last statement of the function. A return at this place is no jump.</summary>
    private GlslStatement? _last;

    private GlslEstimator(GlslShader shader, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        _shader = shader;
        _resources = resources;
        _diagnostics = diagnostics;
        _limit = limits.DriverWork;
    }

    /// <summary>
    /// Looks at a shader that has no error so far, and adds one if it is too much for a driver. Answers how much
    /// it is, or 0 if it is too much.
    /// </summary>
    public static long Check(GlslShader shader, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var estimator = new GlslEstimator(shader, resources, limits, diagnostics);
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
            case GlslForStatement loop:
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

    private void AddLoop(GlslForStatement loop)
    {
        long before = _work;
        _work = 0;
        AddExpression(loop.Condition!.Value.Expression!);
        AddExpression(loop.Step!);
        AddStatement(loop.Body);

        long one = _work, all = Product(one, RoundsOf(loop));
        if (all > LongestRepetition)
        {
            loop.HidesEnd = true;
            _shader.HidesEnds = true;
            all = one;
        }

        _work = before;
        Add(Loop);
        Add(Math.Max(all, one));
    }

    /// <summary>
    /// How often a loop repeats its body, if nothing ends it before. It counts from one constant to another by
    /// a third (GLSL ES 1.00, Appendix A, 4). What never gets there takes more rounds than any number says.
    /// </summary>
    private static long RoundsOf(GlslForStatement loop)
    {
        static double Number(GlslExpression expression) => expression.Type.Basic == GlslBasicType.Int ? expression.Value!.Int(0) : expression.Value!.Float(0);

        var condition = (GlslBinaryExpression)loop.Condition!.Value.Expression!;
        double start = Number(((GlslVariableDeclaration)((GlslDeclarationStatement)loop.Initializer).Declaration).Variables[0].Initializer!);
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
            return;
        }

        Add(Product(Operation, WorkOfCopy(expression.Type)));
        switch (expression)
        {
            case GlslIndexExpression or GlslFieldExpression:
                AddPath(expression);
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
    /// not constant, some drivers make a branch for each element, unless it is a uniform.
    /// </summary>
    private void AddPath(GlslExpression expression)
    {
        long branches = 0, open = 0;
        while (true)
        {
            switch (expression)
            {
                case GlslIndexExpression index:
                    AddExpression(index.Index);
                    if (index.Index.Value is null)
                        (branches, open) = (branches + index.Operand.Type.IndexCount, open + OpenIndex);
                    expression = GlslPruner.ActivePart(index.Operand);
                    break;
                case GlslFieldExpression field:
                    expression = GlslPruner.ActivePart(field.Operand);
                    break;
                case GlslNameExpression name:
                    Add(open + (name.Variable!.Kind == GlslVariableKind.Uniform ? 1 : branches));
                    return;
                default:
                    Add(open + branches);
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
    }

    /// <summary>What a function of the language takes for each number that it calculates with.</summary>
    private static long WorkOfBuiltIn(string name) => name switch
    {
        "pow" => 192,
        "tan" or "atan" => 144,
        "sin" or "cos" or "asin" or "acos" or "exp" or "log" or "exp2" or "log2" => 96,
        "mix" => 48,
        "min" or "max" or "clamp" or "refract" => 32,
        _ => 16,
    };

    /// <summary>What products with a matrix and divisions of whole numbers take more than other operations.</summary>
    private static long WorkOfOperator(GlslBinaryExpression binary)
    {
        GlslType left = binary.Left.Type, right = binary.Right.Type;
        if (binary.Sign is GlslTokenKind.Slash or GlslTokenKind.DivideAssign && left.Basic == GlslBasicType.Int)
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

    private void Add(long work) => _work = Sum(_work, work);

    private static long Sum(long first, long second) => Math.Min(first + second, Most);

    private static long Product(long first, long second) => first == 0 || second <= Most / first ? first * second : Most;
}
