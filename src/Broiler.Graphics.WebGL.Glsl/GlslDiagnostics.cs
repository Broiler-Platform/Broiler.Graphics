using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// A place in a shader: the line, counted from 1, and the number of the source string. Both follow
/// the text until a <c>#line</c> directive says otherwise.
/// </summary>
internal readonly record struct GlslPosition(int Source, int Line);

internal enum GlslSeverity : byte
{
    Warning,
    Error,
}

/// <summary>One message about a shader.</summary>
/// <param name="Subject">The piece of text the message is about. May be empty.</param>
internal readonly record struct GlslDiagnostic(GlslSeverity Severity, GlslPosition Position, string Subject, string Message)
{
    /// <summary>
    /// The form that browsers use, such as <c>ERROR: 0:7: 'foo' : syntax error</c>. Pages take the
    /// line number out of it to show the place, so the form matters more than the wording.
    /// </summary>
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{(Severity == GlslSeverity.Error ? "ERROR" : "WARNING")}: {Position.Source}:{Position.Line}: '{Subject}' : {Message}");
}

/// <summary>
/// Collects the messages about one shader. A shader can be written so that nearly every token is
/// wrong, so the number of messages kept has a limit. Errors beyond it still count.
/// </summary>
internal sealed class GlslDiagnostics(GlslLimits limits)
{
    private readonly List<GlslDiagnostic> _items = [];

    public IReadOnlyList<GlslDiagnostic> Items => _items;

    public bool HasErrors { get; private set; }

    public void Error(GlslPosition position, string subject, string message)
    {
        HasErrors = true;
        Add(GlslSeverity.Error, position, subject, message);
    }

    public void Warning(GlslPosition position, string subject, string message) =>
        Add(GlslSeverity.Warning, position, subject, message);

    /// <summary>All messages, one per line, as a shader's info log shows them.</summary>
    public string ToLog()
    {
        var log = new StringBuilder();
        foreach (GlslDiagnostic item in _items)
            log.Append(item.ToString()).Append('\n');
        return log.ToString();
    }

    private void Add(GlslSeverity severity, GlslPosition position, string subject, string message)
    {
        if (_items.Count >= limits.Diagnostics)
            return;
        if (subject.Length > limits.TokenLength)
            subject = string.Concat(subject.AsSpan(0, limits.TokenLength), "…");
        _items.Add(new GlslDiagnostic(severity, position, subject, message));
    }
}
