using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Resources;
using Broiler.Graphics.Text;

namespace Broiler.Graphics.RenderList;

/// <summary>
/// Base type for all recorded draw commands. The hierarchy is closed: the private constructor means
/// only the nested command records can derive from it, so backends can exhaustively switch over them.
/// </summary>
public abstract record BRenderCommand
{
    // Private ctor: only nested types (which have access to private members of the enclosing type)
    // may derive. This keeps the command set closed and switch-exhaustive.
    private protected BRenderCommand() { }

    /// <summary>Fills a rectangle with a solid color.</summary>
    public sealed record FillRect(BRect Rect, BColor Color) : BRenderCommand;

    /// <summary>Strokes a rectangle outline with a solid color and the given thickness.</summary>
    public sealed record StrokeRect(BRect Rect, BColor Color, double Thickness) : BRenderCommand;

    /// <summary>Fills a rounded rectangle with a solid color.</summary>
    public sealed record FillRoundedRect(BRect Rect, BColor Color, double RadiusX, double RadiusY) : BRenderCommand;

    /// <summary>Strokes a rounded rectangle outline with a solid color and the given thickness.</summary>
    public sealed record StrokeRoundedRect(BRect Rect, BColor Color, double RadiusX, double RadiusY, double Thickness) : BRenderCommand;

    /// <summary>
    /// Fills the triangle with the given corners with a solid color. Its slanted edges are smooth.
    /// </summary>
    /// <remarks>
    /// The one primitive in the set that is not axis-aligned, and the reason it exists: a rectangle
    /// rotated into a diagonal does not look the same everywhere. Direct2D applies a true affine
    /// transform to every shape. The CPU rasterizer, which also draws for the Linux and Android
    /// backends, fills a rotated rectangle's own corners, but with stepped edges, and reduces a
    /// rotated outline, rounded rectangle or image to its bounding box; the browser backend
    /// deliberately matches it. A triangle carries its corners in the command, so every backend
    /// draws the same shape.
    /// </remarks>
    public sealed record FillTriangle(BPoint A, BPoint B, BPoint C, BColor Color) : BRenderCommand;

    /// <summary>Draws a text run with its top-left origin at <paramref name="Origin"/>.</summary>
    public sealed record DrawText(BTextRun Text, BPoint Origin) : BRenderCommand;

    /// <summary>Draws (a region of) an image into a destination rectangle, sampled as <paramref name="Sampling"/> says.</summary>
    public sealed record DrawImage(BImageHandle Image, BRect Source, BRect Destination, double Opacity,
        BImageSampling Sampling) : BRenderCommand
    {
        /// <summary>A linearly sampled image, as every image was before <see cref="BImageSampling"/>.</summary>
        /// <remarks>Kept for callers built against the four-parameter constructor.</remarks>
        public DrawImage(BImageHandle Image, BRect Source, BRect Destination, double Opacity)
            : this(Image, Source, Destination, Opacity, BImageSampling.Linear)
        {
        }

        /// <summary>The four parts a command had before <see cref="BImageSampling"/>, for callers built against them.</summary>
        public void Deconstruct(out BImageHandle Image, out BRect Source, out BRect Destination, out double Opacity)
        {
            Image = this.Image;
            Source = this.Source;
            Destination = this.Destination;
            Opacity = this.Opacity;
        }
    }

    /// <summary>Pushes a rectangular clip onto the clip stack.</summary>
    public sealed record PushClip(BRect Rect) : BRenderCommand;

    /// <summary>Pops the most recent clip.</summary>
    public sealed record PopClip : BRenderCommand;

    /// <summary>Pushes a transform onto the transform stack, concatenated before the current one.</summary>
    /// <remarks>
    /// The transform maps the coordinates of what is drawn until the matching
    /// <see cref="PopTransform"/> into the space of the transforms already pushed, so it applies
    /// first: inside <c>Translation(0, 72)</c>, a scale about (134, 134) scales about that point of
    /// the content and the result is moved down 72, as a canvas's <c>transform()</c> nests.
    /// </remarks>
    public sealed record PushTransform(BMatrix3x2 Transform) : BRenderCommand;

    /// <summary>Pops the most recent transform.</summary>
    public sealed record PopTransform : BRenderCommand;
}
