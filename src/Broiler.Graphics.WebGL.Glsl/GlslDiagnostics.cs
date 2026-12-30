using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// A place in a shader: the line, counted from 1, and the number of the source string. Both follow
/// the text until a <c>#line</c> directive says otherwise.
/// </summary>
/// <param name="Offset">Characters before it, without joined line ends. This tells which of two places
/// comes first, whatever <c>#line</c> has done to the numbers.</param>
internal readonly record struct GlslPosition(int Source, int Line, int Offset = 0);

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
    // Enough for every message about names of ordinary length. The types of a call with a thousand
    // arguments would help nobody.
    private const int MessageLength = 1000;

    private List<GlslDiagnostic> _items = [];

    public IReadOnlyList<GlslDiagnostic> Items => _items;

    public bool HasErrors { get; private set; }

    public void Error(GlslPosition position, string subject, string message)
    {
        HasErrors = true;
        Add(GlslSeverity.Error, position, subject, message);
    }

    public void Warning(GlslPosition position, string subject, string message) =>
        Add(GlslSeverity.Warning, position, subject, message);

    /// <summary>
    /// Ends the work with a message if there is hardly any stack left. The parser has made sure that the
    /// tree is not too deep for a normal thread. This is for a host that calls with little left of it,
    /// because running out of stack would end the whole process.
    /// </summary>
    public void EnsureStack(GlslNode place)
    {
        if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return;
        Error(place.Position, "", "shader is nested too deeply");
        throw new GlslStopException();
    }

    /// <summary>
    /// Puts the messages in the order of the text. Grammar and meaning are checked one after the other,
    /// but whoever reads the messages wants to start at the top.
    /// </summary>
    public void Sort() => _items = [.. _items.OrderBy(item => item.Position.Offset)];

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
        if (_items.Count < limits.Diagnostics)
            _items.Add(new GlslDiagnostic(severity, position, Shorten(subject, limits.TokenLength), Shorten(message, MessageLength)));
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : string.Concat(text.AsSpan(0, length), "…");
}
