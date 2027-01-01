using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Writes a syntax tree as a shader of the same version. Every operator gets its own parentheses, so the text shows how
/// the parser understood the shader: <c>a + b * c</c> comes out as <c>(a + (b * c))</c>.
/// </summary>
internal static class SyntaxText
{
    public static string Of(GlslShaderSyntax shader)
    {
        var text = new StringBuilder(shader.Version == GlslVersion.Es300 ? "#version 300 es\n" : "");
        foreach (string name in new GlslExtensionSet(GlslExtensions.All).AvailableNames)
        {
            GlslExtensionBehavior behavior = shader.Extensions[ExtensionOf(name)];
            if (behavior != GlslExtensionBehavior.Disable)
                text.Append($"#extension {name} : {behavior.ToString().ToLowerInvariant()}\n");
        }

        if (shader.InvariantPragma is not null)
            text.Append("#pragma STDGL invariant(all)\n");
        foreach (GlslDeclaration declaration in shader.Declarations)
            text.Append(Of(declaration)).Append('\n');
        return text.ToString();
    }

    public static string Of(GlslDeclaration declaration) => declaration switch
    {
        GlslPrecisionDeclaration precision => $"precision {Of(precision.Type)};",
        GlslInvariantDeclaration invariant => $"invariant {string.Join(", ", invariant.Names.Select(Of))};",
        GlslLayoutDeclaration layout => Of(layout.Qualifiers).TrimEnd() + ";",
        GlslBlockDeclaration block =>
            $"{Of(block.Qualifiers)}{block.Name} {{ {string.Join(" ", block.Fields.Select(Of))} }}{(block.Instance is null ? "" : " " + block.Instance.Name)}{Of(block.Array)};",
        GlslVariableDeclaration variables => VariablesWithoutEnd(variables) + ";",
        GlslFunctionDeclaration function =>
            $"{Of(function.ReturnType)} {function.Name}({string.Join(", ", function.Parameters.Select(Of))}){(function.Body is null ? ";" : " " + Of(function.Body))}",
        _ => throw new ArgumentException($"Unknown declaration {declaration.GetType().Name}."),
    };

    public static string Of(GlslStatement statement) => statement switch
    {
        GlslBlock { Statements.Count: 0 } => "{ }",
        GlslBlock block => "{ " + string.Join(" ", block.Statements.Select(Of)) + " }",
        GlslExpressionStatement { EmptyBrackets: not null, Declaration: { } declaration } => Of(declaration),
        GlslExpressionStatement expression => (expression.Expression is null ? "" : Of(expression.Expression)) + ";",
        GlslDeclarationStatement declaration => Of(declaration.Declaration),
        GlslIfStatement choice =>
            $"if ({Of(choice.Condition)}) {Of(choice.Then)}{(choice.Otherwise is null ? "" : " else " + Of(choice.Otherwise))}",
        GlslSwitchStatement choice => $"switch ({Of(choice.Value)}) {Of(choice.Body)}",
        GlslLabel label => label.Value is null ? "default:" : $"case {Of(label.Value)}:",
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
        GlslCallExpression call => $"{call.Name}{Of(call.Array)}({string.Join(", ", call.Arguments.Select(Of))})",
        GlslLengthExpression length => $"{Of(length.Operand)}.length()",
        GlslIndexExpression index => $"{Of(index.Operand)}[{Of(index.Index)}]",
        // Without parentheses, a number would swallow the point after it.
        GlslFieldExpression { Operand: GlslLiteral literal } field => $"({literal.Text}).{field.Field}",
        GlslFieldExpression field => $"{Of(field.Operand)}.{field.Field}",
        GlslUnaryExpression { IsPostfix: true } unary => $"({Of(unary.Operand)}{GlslWords.SignOf(unary.Sign)})",
        GlslUnaryExpression unary => $"({GlslWords.SignOf(unary.Sign)}{Of(unary.Operand)})",
        GlslBinaryExpression binary => $"({Of(binary.Left)} {GlslWords.SignOf(binary.Sign)} {Of(binary.Right)})",
        GlslConditionalExpression choice => $"({Of(choice.Condition)} ? {Of(choice.WhenTrue)} : {Of(choice.WhenFalse)})",
        GlslSequenceExpression sequence => $"({string.Join(", ", sequence.Items.Select(Of))})",
        _ => throw new ArgumentException($"Unknown expression {expression.GetType().Name}."),
    };

    private static string Of(GlslCondition condition) =>
        condition.Expression is not null ? Of(condition.Expression) : VariablesWithoutEnd(condition.Variable!);

    private static string VariablesWithoutEnd(GlslVariableDeclaration declaration)
    {
        IEnumerable<string> variables = declaration.Variables.Select(variable =>
            variable.Name + Of(variable.Array) + (variable.Initializer is null ? "" : " = " + Of(variable.Initializer)));
        return $"{Of(declaration.Qualifiers)}{Of(declaration.Type)}{(declaration.StartsEmpty ? "," : "")} {string.Join(", ", variables)}".TrimEnd();
    }

    /// <summary>Everything before the type, with a space after each word.</summary>
    private static string Of(GlslQualifiers qualifiers)
    {
        string layout = string.Join(", ", qualifiers.Layout.Select(item => item.Name + (item.Value is null ? "" : " = " + item.Value)));
        string?[] words =
        [
            layout.Length > 0 ? $"layout({layout})" : null,
            qualifiers.IsInvariant ? "invariant" : null,
            qualifiers.Interpolation == GlslInterpolation.None ? null : qualifiers.Interpolation.ToString().ToLowerInvariant(),
            qualifiers.IsCentroid ? "centroid" : null,
            qualifiers.Storage == GlslStorage.None ? null : qualifiers.Storage.ToString().ToLowerInvariant(),
        ];
        return string.Concat(words.OfType<string>().Select(word => word + " "));
    }

    private static string Of(GlslParameterSyntax parameter) =>
        $"{(parameter.IsConst ? "const " : "")}{parameter.Direction.ToString().ToLowerInvariant()} {Of(parameter.Type)}"
        + (parameter.Name is null ? "" : " " + parameter.Name) + Of(parameter.Array);

    private static string Of(GlslTypeSyntax type)
    {
        string precision = type.Precision switch
        {
            GlslPrecision.Low => "lowp ",
            GlslPrecision.Medium => "mediump ",
            GlslPrecision.High => "highp ",
            _ => "",
        };
        string name = type.Fields is null ? type.Name : $"struct{(type.Name.Length == 0 ? "" : " " + type.Name)} {{ {string.Join(" ", type.Fields.Select(Of))} }}";
        return precision + name + Of(type.Array);
    }

    private static string Of(GlslFieldSyntax field) => $"{Of(field.Qualifiers)}{Of(field.Type)} {field.Name}{Of(field.Array)};";

    private static string Of(GlslArraySyntax? array) => array is null ? "" : $"[{(array.Size is null ? "" : Of(array.Size))}]";

    private static GlslExtensions ExtensionOf(string name) => name switch
    {
        "GL_OES_standard_derivatives" => GlslExtensions.StandardDerivatives,
        "GL_EXT_frag_depth" => GlslExtensions.FragmentDepth,
        "GL_EXT_shader_texture_lod" => GlslExtensions.ShaderTextureLod,
        "GL_EXT_draw_buffers" => GlslExtensions.DrawBuffers,
        "GL_ANGLE_multi_draw" => GlslExtensions.MultiDraw,
        _ => throw new ArgumentException($"Unknown extension {name}."),
    };
}
