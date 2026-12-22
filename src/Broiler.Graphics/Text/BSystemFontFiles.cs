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
/// </remarks>
public static class BSystemFontFiles
{
    private static volatile Registration? _current;

    /// <summary>Whether a resolver has been registered.</summary>
    public static bool HasResolver => _current is not null;

    /// <summary>
    /// Registers the process-wide resolver. Last call wins; a composition root that wants a
    /// different font source can replace one already installed.
    /// </summary>
    public static void Use(BFontFileResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        if (_current?.Resolver != resolver)
            _current = new Registration(resolver);
    }

    /// <summary>Removes the registered resolver, restoring the single-fallback-face behaviour.</summary>
    public static void Clear() => _current = null;

    /// <summary>The registered resolver, or null.</summary>
    internal static Registration? Current => _current;

    /// <summary>
    /// A resolver and the faces loaded on its word. They are kept together because the next resolver
    /// may answer differently: kept by family alone, the faces of the first one used to stay for the
    /// life of the process.
    /// </summary>
    internal sealed class Registration(BFontFileResolver resolver)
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
        private readonly Dictionary<(string Path, int Index), FallbackSystemFont?> _faces = [];

        public BFontFileResolver Resolver { get; } = resolver;

        /// <summary>The face to draw a family in, or null when there is none for it.</summary>
        public FallbackSystemFont? GetFace(string family, bool bold, bool italic) =>
            _styles.GetOrAdd((family, bold, italic), static (style, self) => self.FindFace(style.Family, style.Bold, style.Italic), this);

        private FallbackSystemFont? FindFace(string family, bool bold, bool italic) =>
            TryResolve(family, bold, italic, out string path)
                ? LoadFace(path, InstalledFontScan.FindFace(path, family, bold, italic))
                : null;

        private FallbackSystemFont? LoadFace(string path, int index)
        {
            // Two threads that want the same file must not both read it.
            lock (_faces)
            {
                if (!_faces.TryGetValue((path, index), out FallbackSystemFont? face))
                {
                    FallbackSystemFont? sameFile = _faces.Values.FirstOrDefault(loaded => loaded?.FilePath == path);
                    face = FallbackSystemFont.Load(path, index, sameFile);
                    _faces.Add((path, index), face);
                }

                return face;
            }
        }

        private bool TryResolve(string family, bool bold, bool italic, out string path)
        {
            try
            {
                return Resolver(family, bold, italic, out path) && !string.IsNullOrEmpty(path);
            }
            catch (Exception)
            {
                // A resolver that throws must not take a frame down with it: the caller's fallback
                // face still renders the run, which is strictly better than no page at all.
                path = string.Empty;
                return false;
            }
        }
    }
}
