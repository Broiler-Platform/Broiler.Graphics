using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.Text;

/// <summary>
/// Resolves a font family to a file on this machine. Returns false when the host has no face for
/// that family, which leaves the caller on its own fallback.
/// </summary>
/// <remarks>
/// The file may be a collection (<c>.ttc</c>) holding other families too: the face is looked up in
/// it by the family and style that were asked for.
/// </remarks>
public delegate bool BFontFileResolver(string? family, bool bold, bool italic, out string path);

/// <summary>
/// The host's installed fonts, as seen by the software rasterizer.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="BImageRenderer"/> and <see cref="BTextMeasurer"/>'s built-in provider used to draw and
/// measure every run with one discovered sans face, whatever family was asked for. That is fine as
/// a last resort on a font-less box, but it is not fine when the requested family <i>is</i>
/// installed: text laid out against one face and drawn in another does not fit the space reserved
/// for it, and the words in a line visibly drift apart.
/// </para>
/// <para>
/// Enumerating families means reading each file's <c>name</c> table, and something already does
/// that — <c>Broiler.Layout.Text.SystemFontIndex</c>, which owns the question "which file is this
/// family" for the whole engine. Graphics cannot reference Layout (the dependency runs the other
/// way), so the index registers itself here, the same way image codecs arrive through
/// <see cref="BImageCodecs"/>. Nothing registered means the previous single-face behaviour, so a
/// host that never wires one up is unaffected.
/// </para>
/// <para>
/// No font has every character. One that the chosen face lacks is drawn in another installed font,
/// with a resolver or without: see <see cref="ReplaceMissingCharacters"/>.
/// </para>
/// </remarks>
public static class BSystemFontFiles
{
    private static volatile Registration _current = new(resolver: null, InstalledFontCoverage.Shared);

    /// <summary>Whether a resolver has been registered.</summary>
    public static bool HasResolver => _current.Resolver is not null;

    /// <summary>
    /// Whether a character that the font of a run does not have is drawn in another installed font that has
    /// it, and measured in that one. True, unless a host says otherwise.
    /// </summary>
    /// <remarks>
    /// Which font that is depends on what the machine has. A host whose output must be the same on every
    /// machine turns this off, and gets a question mark for the character.
    /// </remarks>
    public static bool ReplaceMissingCharacters { get; set; } = true;

    /// <summary>
    /// Registers the process-wide resolver. Last call wins; a composition root that wants a
    /// different font source can replace one already installed.
    /// </summary>
    public static void Use(BFontFileResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        if (_current.Resolver != resolver)
            _current = new Registration(resolver, InstalledFontCoverage.Shared);
    }

    /// <summary>Removes the registered resolver, restoring the single-fallback-face behaviour.</summary>
    public static void Clear() => _current = new Registration(resolver: null, InstalledFontCoverage.Shared);

    /// <summary>Registers a resolver together with the fonts that missing characters are looked for in.</summary>
    internal static void Use(BFontFileResolver resolver, InstalledFontCoverage installed) => _current = new Registration(resolver, installed);

    /// <summary>The face to draw a family in, or null when there is none for it.</summary>
    internal static FallbackSystemFont? GetFace(string family, bool bold, bool italic) => _current.GetFace(family, bold, italic);

    /// <summary>The font to draw a character in that the font of a run does not have, or null when no other has it either.</summary>
    internal static TrueTypeFont? GetReplacement(int codepoint, bool bold, bool italic) =>
        ReplaceMissingCharacters ? _current.GetReplacement(codepoint, bold, italic) : null;

    /// <summary>
    /// A resolver and the faces loaded on its word. They are kept together because the next resolver
    /// may answer differently: kept by family alone, the faces of the first one used to stay for the
    /// life of the process.
    /// </summary>
    private sealed class Registration(BFontFileResolver? resolver, InstalledFontCoverage installed)
    {
        // Concurrent because painting is not confined to one thread, and this is populated on the
        // read path. Null for a family the resolver has no face for.
        private readonly ConcurrentDictionary<(string Family, bool Bold, bool Italic), FallbackSystemFont?> _styles = new();

        /// <summary>
        /// Every face loaded so far, by where it is. Null for one that cannot be drawn.
        /// </summary>
        /// <remarks>
        /// Styles are not files. A family without a bold face is drawn in its regular one, and a
        /// collection holds all styles of several families: loaded for each style, a Chinese font
        /// of 16 MB used to take 190 MB.
        /// </remarks>
        private readonly Dictionary<InstalledFontScan.FaceLocation, FallbackSystemFont?> _faces = [];

        private readonly ConcurrentDictionary<(int Codepoint, bool Bold, bool Italic), TrueTypeFont?> _replacements = new();

        private readonly InstalledFontCoverage _installed = installed;

        public BFontFileResolver? Resolver { get; } = resolver;

        public FallbackSystemFont? GetFace(string family, bool bold, bool italic) =>
            _styles.GetOrAdd((family, bold, italic), static (style, self) => self.FindFace(style.Family, style.Bold, style.Italic), this);

        public TrueTypeFont? GetReplacement(int codepoint, bool bold, bool italic) =>
            _replacements.GetOrAdd((codepoint, bold, italic), static (key, self) => self._installed.Find(key.Codepoint, key.Bold, key.Italic, self.LoadFace), this);

        private FallbackSystemFont? FindFace(string family, bool bold, bool italic) =>
            TryResolve(family, bold, italic, out string path)
                ? LoadFace(new InstalledFontScan.FaceLocation(path, InstalledFontScan.FindFace(path, family, bold, italic)))
                : null;

        private FallbackSystemFont? LoadFace(InstalledFontScan.FaceLocation location)
        {
            // Two threads that want the same file must not both read it.
            lock (_faces)
            {
                if (!_faces.TryGetValue(location, out FallbackSystemFont? face))
                {
                    FallbackSystemFont? sameFile = _faces.Values.FirstOrDefault(loaded => loaded?.FilePath == location.Path);
                    face = FallbackSystemFont.Load(location.Path, location.Index, sameFile);
                    _faces.Add(location, face);
                }

                return face;
            }
        }

        private bool TryResolve(string family, bool bold, bool italic, out string path)
        {
            path = string.Empty;
            try
            {
                return Resolver is not null && Resolver(family, bold, italic, out path) && !string.IsNullOrEmpty(path);
            }
            catch (Exception)
            {
                // A resolver that throws must not take a frame down with it: the caller's fallback
                // face still renders the run, which is strictly better than no page at all.
                return false;
            }
        }
    }
}
