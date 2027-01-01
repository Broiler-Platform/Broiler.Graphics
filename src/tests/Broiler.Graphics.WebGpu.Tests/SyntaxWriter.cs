using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// Writes a tree as WGSL again, with parentheses around each sign and its values. So the text shows what the parser has seen, and the parser can read it again.
/// </summary>
internal static class SyntaxWriter
{
    /// <summary>Writes a module, with each declaration in a line of its own. Of what a module requires, nothing is left in the tree.</summary>
    public static string Write(Module module)
    {
        IEnumerable<string> extensions = ExtensionTable.All.Where(extension => (module.Extensions & extension.Extension) != 0).Select(extension => $"enable {extension.Name};");
        IEnumerable<string> severities = module.Severities.Select(pair => $"diagnostic({WriteWord(pair.Value)}, {pair.Key});");
        IEnumerable<string> declarations = module.Declarations.Concat<SyntaxNode>(module.Assertions).OrderBy(node => node.Start)
            .Select(node => node is VariableDeclaration or AliasDeclaration ? $"{Write(node)};" : Write(node));
        return string.Join("\n", [.. extensions, .. severities, .. declarations]);
    }

    /// <summary>Writes one part. Statements have their semicolon, and declarations have none.</summary>
    public static string Write(SyntaxNode node) => node switch
    {
        LiteralExpression literal => WriteLiteral(literal.Token),
        NameExpression name => $"{name.Name.Text}{WriteTemplateList(name.TemplateArguments)}",
        CallExpression call => $"{Write(call.Callee)}({WriteList(call.Arguments)})",
        UnaryExpression unary => $"({Vocabulary.GetText(unary.Sign)}{Write(unary.Operand)})",
        BinaryExpression binary => $"({Write(binary.Left)} {Vocabulary.GetText(binary.Sign)} {Write(binary.Right)})",
        IndexExpression index => $"{Write(index.Container)}[{Write(index.Index)}]",
        MemberExpression member => $"{Write(member.Container)}.{member.Member.Text}",

        Statement statement => WriteAttributes(statement.Attributes) + WriteStatement(statement),
        SwitchClause { Selectors: [{ Value: null }] } clause => $"default {Write(clause.Body)}",
        SwitchClause clause => $"case {WriteList(clause.Selectors)} {Write(clause.Body)}",
        SwitchSelector selector => selector.Value is null ? "default" : Write(selector.Value),
        ContinuingClause clause => $"continuing {WriteAttributes(clause.Body.Attributes)}{WriteBlock(clause.Body.Statements,
            clause.BreakCondition is null ? "" : $"break if {Write(clause.BreakCondition)}; ")}",

        FunctionDeclaration function => $"{WriteAttributes(function.Attributes)}fn {function.Name.Text}({WriteList(function.Parameters)}) "
            + (function.ReturnType is null ? "" : $"-> {WriteAttributes(function.ReturnAttributes)}{Write(function.ReturnType)} ") + Write(function.Body),
        Parameter parameter => $"{WriteAttributes(parameter.Attributes)}{parameter.Name.Text} : {Write(parameter.Type)}",
        StructDeclaration structure => $"struct {structure.Name.Text} {{ {WriteList(structure.Members)} }}",
        StructMember member => $"{WriteAttributes(member.Attributes)}{member.Name.Text} : {Write(member.Type)}",
        AliasDeclaration alias => $"alias {alias.Name.Text} = {Write(alias.Type)}",
        VariableDeclaration variable => $"{WriteAttributes(variable.Attributes)}{WriteWord(variable.Kind)}{WriteTemplateList(variable.TemplateArguments)} {variable.Name.Text}"
            + (variable.Type is null ? "" : $" : {Write(variable.Type)}") + (variable.Initializer is null ? "" : $" = {Write(variable.Initializer)}"),

        SyntaxAttribute { Filter: { } filter } => $"@diagnostic{Write(filter)}",
        SyntaxAttribute attribute => $"@{AttributeRule.Find(attribute.Kind)?.Name ?? "unknown"}{(attribute.Arguments.Length == 0 ? "" : $"({WriteList(attribute.Arguments)})")}",
        DiagnosticFilter filter => $"({WriteWord(filter.Severity)}, {filter.Rule})",
        _ => throw new ArgumentException($"There is no text for a {node.GetType().Name}."),
    };

    private static string WriteStatement(Statement statement) => statement switch
    {
        BlockStatement block => WriteBlock(block.Statements),
        DeclarationStatement declaration => $"{Write(declaration.Declaration)};",
        AssignmentStatement { Target: null } assignment => $"_ = {Write(assignment.Value)};",
        AssignmentStatement assignment => $"{Write(assignment.Target)} {(assignment.Sign is { } sign ? Vocabulary.GetText(sign) : "")}= {Write(assignment.Value)};",
        IncrementStatement increment => $"{Write(increment.Target)}{(increment.IsDecrement ? "--" : "++")};",
        CallStatement call => $"{Write(call.Call)};",
        IfStatement condition => string.Join(" else ", condition.Clauses.Select(clause => $"if {Write(clause.Condition)} {Write(clause.Body)}"))
            + (condition.Otherwise is null ? "" : $" else {Write(condition.Otherwise)}"),
        SwitchStatement choice => $"switch {Write(choice.Selector)} {WriteAttributes(choice.BodyAttributes)}{WriteBlock(choice.Clauses)}",
        LoopStatement loop => $"loop {WriteAttributes(loop.Body.Attributes)}{WriteBlock(loop.Body.Statements, loop.Continuing is null ? "" : $"{Write(loop.Continuing)} ")}",
        ForStatement loop => $"for ({WriteInHead(loop.Initializer)}; {(loop.Condition is null ? "" : Write(loop.Condition))}; {WriteInHead(loop.Update)}) {Write(loop.Body)}",
        WhileStatement loop => $"while {Write(loop.Condition)} {Write(loop.Body)}",
        BreakStatement => "break;",
        ContinueStatement => "continue;",
        DiscardStatement => "discard;",
        ReturnStatement result => result.Value is null ? "return;" : $"return {Write(result.Value)};",
        ConstAssertStatement assertion => $"const_assert {Write(assertion.Condition)};",
        _ => throw new ArgumentException($"There is no text for a {statement.GetType().Name}."),
    };

    private static string WriteLiteral(Token literal) => literal.Kind switch
    {
        TokenKind.AbstractIntLiteral => string.Create(CultureInfo.InvariantCulture, $"{literal.Integer}"),
        TokenKind.I32Literal => string.Create(CultureInfo.InvariantCulture, $"{literal.Integer}i"),
        TokenKind.U32Literal => string.Create(CultureInfo.InvariantCulture, $"{literal.Integer}u"),
        // With an exponent, it is not taken for an integer.
        TokenKind.AbstractFloatLiteral => string.Create(CultureInfo.InvariantCulture, $"{literal.Float:R}{(double.IsInteger(literal.Float) && Math.Abs(literal.Float) < 1e15 ? "e0" : "")}"),
        TokenKind.F32Literal => string.Create(CultureInfo.InvariantCulture, $"{literal.Float:R}f"),
        TokenKind.F16Literal => string.Create(CultureInfo.InvariantCulture, $"{literal.Float:R}h"),
        _ => Vocabulary.GetText(literal.Kind),
    };

    private static string WriteWord(Enum value) => value.ToString().ToLowerInvariant();

    private static string WriteAttributes(SyntaxAttribute[] attributes) => string.Concat(attributes.Select(attribute => $"{Write(attribute)} "));

    private static string WriteList(SyntaxNode[] parts) => string.Join(", ", parts.Select(Write));

    private static string WriteTemplateList(Expression[] arguments) => arguments.Length == 0 ? "" : $"<{WriteList(arguments)}>";

    private static string WriteInHead(Statement? statement) => statement is null ? "" : Write(statement).TrimEnd(';');

    private static string WriteBlock(SyntaxNode[] parts, string end = "") => $"{{ {string.Concat(parts.Select(part => $"{Write(part)} "))}{end}}}";
}
