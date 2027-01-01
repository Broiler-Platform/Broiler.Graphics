using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <content>
/// Attributes and directives. The grammar takes any name there. That it means something is another matter, and a mistake there does not keep the parser from
/// going on.
/// </content>
internal sealed partial class Parser
{
    /// <summary>Reads the attributes in front of braces.</summary>
    private SyntaxAttribute[] ReadBlockAttributes()
    {
        SyntaxAttribute[] attributes = ReadAttributes();
        // Without any braces, these were meant for something else.
        if (Kind == TokenKind.BraceLeft)
            CheckPlace(attributes, AttributePlaces.Statement);
        return attributes;
    }

    private SyntaxAttribute[] ReadAttributes()
    {
        if (Kind != TokenKind.Attr)
            return [];

        var attributes = new List<SyntaxAttribute>();
        var kinds = new HashSet<AttributeKind>();
        var rules = new HashSet<string>();
        while (Kind == TokenKind.Attr)
        {
            SyntaxAttribute attribute = ReadAttribute();
            attributes.Add(attribute);
            if (_isLost || attribute.Kind == AttributeKind.Unknown)
                continue;
            if (attribute.Filter is { } filter ? !rules.Add(filter.Rule) : !kinds.Add(attribute.Kind))
            {
                _problems.Add(attribute, attribute.Filter is null
                    ? $"There is another '@{AttributeRule.Find(attribute.Kind)?.Name}' here already."
                    : $"There is another filter for {ProblemList.Quote(attribute.Filter.Rule)} here already.");
            }
        }

        return [.. attributes];
    }

    private SyntaxAttribute ReadAttribute()
    {
        int start = Take().Start;
        Token token = Current;
        switch (token.Kind)
        {
            // These two are keywords, so the grammar has rules for them alone.
            case TokenKind.Const:
                Take();
                return new SyntaxAttribute(AttributeKind.Const, [], null, start, _end);
            case TokenKind.Diagnostic:
                Take();
                return new SyntaxAttribute(AttributeKind.Diagnostic, [], ReadFilter(), start, _end);
            case TokenKind.Identifier:
                break;
            default:
                Miss("the name of an attribute");
                return new SyntaxAttribute(AttributeKind.Unknown, [], null, start, _end);
        }

        Name name = TakeName();
        bool hasBrackets = TryTake(TokenKind.ParenLeft);
        Expression[] arguments = hasBrackets ? ReadList(TokenKind.ParenRight, ReadExpression) : [];
        AttributeRule? rule = AttributeRule.Find(name.Text);
        var attribute = new SyntaxAttribute(rule?.Kind ?? AttributeKind.Unknown, arguments, null, start, _end);
        string? fault = rule is null ? $"There is no attribute {ProblemList.Quote($"@{name.Text}")}." : FindFault(rule, attribute, hasBrackets);
        if (!_isLost && fault is not null)
            _problems.Add(attribute, fault);
        return attribute;
    }

    private static string? FindFault(AttributeRule rule, SyntaxAttribute attribute, bool hasBrackets)
    {
        int count = attribute.Arguments.Length;
        if (rule.Most == 0)
            return hasBrackets ? $"'@{rule.Name}' takes no arguments, and so it has no brackets." : null;
        if (count < rule.Least || count > rule.Most)
        {
            string expected = (rule.Most - rule.Least) switch { 0 => $"{rule.Most}", 1 => $"{rule.Least} or {rule.Most}", _ => $"{rule.Least} to {rule.Most}" };
            return $"'@{rule.Name}' takes {expected} {(rule.Most == 1 ? "argument" : "arguments")}, and here {(count == 1 ? "is 1" : $"are {count}")}.";
        }

        bool takesNames = rule.Kind is AttributeKind.Builtin or AttributeKind.Interpolate;
        return takesNames && Array.Exists(attribute.Arguments, argument => argument is not NameExpression { TemplateArguments.Length: 0 })
            ? $"'@{rule.Name}' takes only names."
            : null;
    }

    /// <summary>Reports attributes that cannot stand on what they are in front of.</summary>
    private void CheckPlace(SyntaxAttribute[] attributes, AttributePlaces place)
    {
        foreach (SyntaxAttribute attribute in attributes)
        {
            AttributeRule? rule = AttributeRule.Find(attribute.Kind);
            if (!_isLost && rule is not null && (rule.Places & place) == 0)
                _problems.Add(attribute, $"'@{rule.Name}' cannot be here. It is for {rule.DescribePlaces()}.");
        }
    }

    private void ReadDirective(ref Extensions extensions, Dictionary<string, Severity> severities)
    {
        switch (Take().Kind)
        {
            case TokenKind.Enable:
                do
                    extensions |= ReadExtension();
                while (TryTake(TokenKind.Comma) && Kind != TokenKind.Semicolon);
                break;

            case TokenKind.Requires:
                do
                {
                    Name name = TakeName();
                    if (!_isLost && Array.IndexOf(ExtensionTable.LanguageExtensions, name.Text) < 0)
                        _problems.Add(name, $"There is no language extension {ProblemList.Quote(name.Text)}.");
                }
                while (TryTake(TokenKind.Comma) && Kind != TokenKind.Semicolon);
                break;

            default:
                DiagnosticFilter filter = ReadFilter();
                if (!_isLost && !severities.TryAdd(filter.Rule, filter.Severity) && severities[filter.Rule] != filter.Severity)
                    _problems.Add(filter, $"Another directive has {ProblemList.Quote(filter.Rule)} with '{severities[filter.Rule].ToString().ToLowerInvariant()}'.");
                break;
        }

        Expect(TokenKind.Semicolon);
    }

    private Extensions ReadExtension()
    {
        Name name = TakeName();
        (Extensions extension, _, string feature) = Array.Find(ExtensionTable.All, extension => extension.Name == name.Text);
        if (_isLost)
            return Extensions.None;
        if (extension == Extensions.None)
            _problems.Add(name, $"There is no extension {ProblemList.Quote(name.Text)}.");
        else if ((extension & _available) == 0)
            _problems.Add(name, $"The extension '{name.Text}' needs a device with the feature '{feature}'.");
        // The specification has this one bring another.
        return extension == Extensions.SubgroupSizeControl ? extension | Extensions.Subgroups : extension;
    }

    /// <summary>Reads what is behind <c>diagnostic</c>, as an attribute or as a directive.</summary>
    private DiagnosticFilter ReadFilter()
    {
        int start = Current.Start;
        Expect(TokenKind.ParenLeft);
        Name name = TakeName();
        Expect(TokenKind.Comma);
        Name rule = TakeName();
        string? part = TryTake(TokenKind.Period) ? TakeName().Text : null;
        TryTake(TokenKind.Comma);
        Expect(TokenKind.ParenRight);
        Severity? severity = name.Text switch { "off" => Severity.Off, "info" => Severity.Info, "warning" => Severity.Warning, "error" => Severity.Error, _ => null };
        if (!_isLost && severity is null)
            _problems.Add(name, $"{ProblemList.Quote(name.Text)} is no severity. These are 'error', 'warning', 'info' and 'off'.");

        // This is no error, because a later version of the language can have more rules. Names with a point are for rules of other tools, which nobody here knows.
        if (!_isLost && part is null && !Array.Exists(TriggeringRuleTable.All, known => known.Name == rule.Text))
            _problems.Add(rule, $"There is no rule {ProblemList.Quote(rule.Text)}. These are {string.Join(" and ", TriggeringRuleTable.All.Select(known => $"'{known.Name}'"))}.", Severity.Warning);
        return new DiagnosticFilter(severity ?? Severity.Error, part is null ? rule.Text : $"{rule.Text}.{part}", start, _end);
    }
}
