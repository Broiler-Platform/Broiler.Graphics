using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Writes a syntax tree as GLSL ES 1.00. Every operator gets its own parentheses, so the text shows how
/// the parser understood the shader: <c>a + b * c</c> comes out as <c>(a + (b * c))</c>.
/// </summary>
internal static class SyntaxText
{
    public static string Of(GlslShaderSyntax shader)
    {
        var text = new StringBuilder();
        foreach (string name in new GlslExtensionSet(GlslExtensions.All).AvailableNames)
        {
            GlslExtensionBehavior behavior = shader.Extensions[ExtensionOf(name)];
            if (behavior != GlslExtensionBehavior.Disable)
                text.Append($"#extension {name} : {behavior.ToString().ToLowerInvariant()}\n");
        }

        if (shader.InvariantVaryings)
            text.Append("#pragma STDGL invariant(all)\n");
        foreach (GlslDeclaration declaration in shader.Declarations)
            text.Append(Of(declaration)).Append('\n');
        return text.ToString();
    }

    public static string Of(GlslDeclaration declaration) => declaration switch
    {
        GlslPrecisionDeclaration precision => $"precision {Of(precision.Type)};",
        GlslInvariantDeclaration invariant => $"invariant {invariant.Name};",
        GlslVariableDeclaration variables => VariablesWithoutEnd(variables) + ";",
        GlslFunctionDeclaration function =>
            $"{Of(function.ReturnType)} {function.Name}({string.Join(", ", function.Parameters.Select(Of))}){(function.Body is null ? ";" : " " + Of(function.Body))}",
        _ => throw new ArgumentException($"Unknown declaration {declaration.GetType().Name}."),
    };

    public static string Of(GlslStatement statement) => statement switch
    {
        GlslBlock { Statements.Count: 0 } => "{ }",
        GlslBlock block => "{ " + string.Join(" ", block.Statements.Select(Of)) + " }",
        GlslExpressionStatement expression => (expression.Expression is null ? "" : Of(expression.Expression)) + ";",
        GlslDeclarationStatement declaration => Of(declaration.Declaration),
        GlslIfStatement choice =>
            $"if ({Of(choice.Condition)}) {Of(choice.Then)}{(choice.Otherwise is null ? "" : " else " + Of(choice.Otherwise))}",
        GlslForStatement loop =>
            $"for ({Of(loop.Initializer)} {(loop.Condition is { } condition ? Of(condition) : "")}; {(loop.Step is null ? "" : Of(loop.Step))}) {Of(loop.Body)}",
        GlslWhileStatement loop => $"while ({Of(loop.Condition)}) {Of(loop.Body)}",
        GlslDoStatement loop => $"do {Of(loop.Body)} while ({Of(loop.Condition)});",
        GlslJumpStatement jump => jump.Kind.ToString().ToLowerInvariant() + (jump.Value is null ? "" : " " + Of(jump.Value)) + ";",
        _ => throw new ArgumentException($"Unknown statement {statement.GetType().Name}."),
    };

    public static string Of(GlslExpression expression) => expression switch
    {
        GlslLiteral literal => literal.Text,
        GlslNameExpression name => name.Name,
        GlslCallExpression call => $"{call.Name}({string.Join(", ", call.Arguments.Select(Of))})",
        GlslIndexExpression index => $"{Of(index.Operand)}[{Of(index.Index)}]",
        // Without parentheses, a number would swallow the point after it.
        GlslFieldExpression { Operand: GlslLiteral literal } field => $"({literal.Text}).{field.Field}",
        GlslFieldExpression field => $"{Of(field.Operand)}.{field.Field}",
        GlslUnaryExpression { IsPostfix: true } unary => $"({Of(unary.Operand)}{SignOf(unary.Sign)})",
        GlslUnaryExpression unary => $"({SignOf(unary.Sign)}{Of(unary.Operand)})",
        GlslBinaryExpression binary => $"({Of(binary.Left)} {SignOf(binary.Sign)} {Of(binary.Right)})",
        GlslConditionalExpression choice => $"({Of(choice.Condition)} ? {Of(choice.WhenTrue)} : {Of(choice.WhenFalse)})",
        GlslSequenceExpression sequence => $"({string.Join(", ", sequence.Items.Select(Of))})",
        _ => throw new ArgumentException($"Unknown expression {expression.GetType().Name}."),
    };

    private static string Of(GlslCondition condition) =>
        condition.Expression is not null ? Of(condition.Expression) : VariablesWithoutEnd(condition.Variable!);

    private static string VariablesWithoutEnd(GlslVariableDeclaration declaration)
    {
        string storage = declaration.Storage == GlslStorage.None ? "" : declaration.Storage.ToString().ToLowerInvariant() + " ";
        IEnumerable<string> variables = declaration.Variables.Select(variable =>
            variable.Name + ArrayPart(variable.ArraySize) + (variable.Initializer is null ? "" : " = " + Of(variable.Initializer)));
        return $"{(declaration.IsInvariant ? "invariant " : "")}{storage}{Of(declaration.Type)} {string.Join(", ", variables)}".TrimEnd();
    }

    private static string Of(GlslParameterSyntax parameter) =>
        $"{(parameter.IsConst ? "const " : "")}{parameter.Direction.ToString().ToLowerInvariant()} {Of(parameter.Type)}"
        + (parameter.Name is null ? "" : " " + parameter.Name) + ArrayPart(parameter.ArraySize);

    private static string Of(GlslTypeSyntax type)
    {
        string precision = type.Precision switch
        {
            GlslPrecision.Low => "lowp ",
            GlslPrecision.Medium => "mediump ",
            GlslPrecision.High => "highp ",
            _ => "",
        };
        if (type.Fields is null)
            return precision + type.Name;
        IEnumerable<string> fields = type.Fields.Select(field => $"{Of(field.Type)} {field.Name}{ArrayPart(field.ArraySize)};");
        return $"{precision}struct{(type.Name.Length == 0 ? "" : " " + type.Name)} {{ {string.Join(" ", fields)} }}";
    }

    private static string ArrayPart(GlslExpression? size) => size is null ? "" : $"[{Of(size)}]";

    private static GlslExtensions ExtensionOf(string name) => name switch
    {
        "GL_OES_standard_derivatives" => GlslExtensions.StandardDerivatives,
        "GL_EXT_frag_depth" => GlslExtensions.FragmentDepth,
        "GL_EXT_shader_texture_lod" => GlslExtensions.ShaderTextureLod,
        "GL_EXT_draw_buffers" => GlslExtensions.DrawBuffers,
        _ => throw new ArgumentException($"Unknown extension {name}."),
    };

    private static string SignOf(GlslTokenKind kind) => kind switch
    {
        GlslTokenKind.Plus => "+",
        GlslTokenKind.Minus => "-",
        GlslTokenKind.Star => "*",
        GlslTokenKind.Slash => "/",
        GlslTokenKind.Percent => "%",
        GlslTokenKind.Not => "!",
        GlslTokenKind.Tilde => "~",
        GlslTokenKind.Less => "<",
        GlslTokenKind.Greater => ">",
        GlslTokenKind.And => "&",
        GlslTokenKind.Or => "|",
        GlslTokenKind.Xor => "^",
        GlslTokenKind.Increment => "++",
        GlslTokenKind.Decrement => "--",
        GlslTokenKind.ShiftLeft => "<<",
        GlslTokenKind.ShiftRight => ">>",
        GlslTokenKind.LessOrEqual => "<=",
        GlslTokenKind.GreaterOrEqual => ">=",
        GlslTokenKind.EqualTo => "==",
        GlslTokenKind.NotEqualTo => "!=",
        GlslTokenKind.LogicalAnd => "&&",
        GlslTokenKind.LogicalOr => "||",
        GlslTokenKind.LogicalXor => "^^",
        GlslTokenKind.Assign => "=",
        GlslTokenKind.AddAssign => "+=",
        GlslTokenKind.SubtractAssign => "-=",
        GlslTokenKind.MultiplyAssign => "*=",
        GlslTokenKind.DivideAssign => "/=",
        GlslTokenKind.RemainderAssign => "%=",
        GlslTokenKind.ShiftLeftAssign => "<<=",
        GlslTokenKind.ShiftRightAssign => ">>=",
        GlslTokenKind.AndAssign => "&=",
        GlslTokenKind.OrAssign => "|=",
        GlslTokenKind.XorAssign => "^=",
        _ => throw new ArgumentException($"{kind} is not the sign of an operator."),
    };
}
