using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;

namespace Broiler.Graphics.Linux.OpenGL;

public sealed record LinuxOpenGlNativeReplayInspection(
    bool IsSupported,
    string Diagnostic,
    int NativeOperationCount);

public static class LinuxOpenGlNativeReplay
{
    public static LinuxOpenGlNativeReplayInspection Inspect(
        BRenderList renderList,
        BSurfaceDescriptor descriptor,
        BFrameContext frameContext)
    {
        ArgumentNullException.ThrowIfNull(renderList);

        return TryCreatePlan(renderList, descriptor, frameContext, out LinuxOpenGlNativeReplayPlan? plan, out string diagnostic)
            ? new LinuxOpenGlNativeReplayInspection(true, diagnostic, plan.NativeOperationCount)
            : new LinuxOpenGlNativeReplayInspection(false, diagnostic, 0);
    }

    internal static bool TryCreatePlan(
        BRenderList renderList,
        BSurfaceDescriptor descriptor,
        BFrameContext frameContext,
        [NotNullWhen(true)] out LinuxOpenGlNativeReplayPlan? plan,
        out string diagnostic)
    {
        ArgumentNullException.ThrowIfNull(renderList);
        renderList.Validate();

        double dpiScale = IsPositiveFinite(descriptor.DpiScale) ? descriptor.DpiScale : 1.0;
        int pixelWidth = ToPixelDimension(descriptor.Size.Width, dpiScale, nameof(descriptor));
        int pixelHeight = ToPixelDimension(descriptor.Size.Height, dpiScale, nameof(descriptor));

        // What else a frame holds decides whether the GPU replays it or the CPU draws it, so every pixel
        // has to come out the same. The geometry is therefore the CPU renderer's own.
        BMatrix3x2 toDevice = BMatrix3x2.Scale(dpiScale, dpiScale);
        var target = new BPixelBox(0, 0, pixelWidth - 1, pixelHeight - 1);
        var clip = new BClipStack();
        var operations = new List<LinuxOpenGlNativeReplayOperation>();
        Span<RectangleF> outline = stackalloc RectangleF[4];

        foreach (BRenderCommand command in renderList.Commands)
        {
            if (WhyUnsupported(command) is { } reason)
            {
                plan = null;
                diagnostic = reason;
                return false;
            }

            switch (command)
            {
                case BRenderCommand.FillRect fill when fill.Color.A != 0:
                    RectangleF area = BRenderGeometry.ToDeviceRectangle(toDevice, fill.Rect);
                    if (BRenderGeometry.IsDrawable(area))
                        Fill(area, fill.Color);
                    break;

                case BRenderCommand.StrokeRect stroke when stroke.Color.A != 0 && stroke.Thickness > 0:
                    RectangleF rect = BRenderGeometry.ToDeviceRectangle(toDevice, stroke.Rect);
                    if (!BRenderGeometry.IsDrawable(rect))
                        break;

                    BRenderGeometry.GetOutline(rect, BRenderGeometry.ToDeviceStroke(toDevice, stroke.Thickness), outline);
                    foreach (RectangleF band in outline)
                        Fill(band, stroke.Color);
                    break;

                case BRenderCommand.PushClip push:
                    clip.Push(new ClipOperation(BRenderGeometry.ToDeviceRectangle(toDevice, push.Rect), IsExclude: false));
                    break;

                case BRenderCommand.PopClip:
                    clip.PopTo(clip.Count - 1);
                    break;
            }
        }

        plan = new LinuxOpenGlNativeReplayPlan(pixelWidth, pixelHeight, frameContext.ClearColor, operations);
        diagnostic = $"OpenGL native replay supports this render list with {plan.NativeOperationCount} GPU clear operation(s).";
        return true;

        void Fill(RectangleF area, BColor color)
        {
            BPixelBox box = BPixelBox.Touching(area).Intersect(target).Intersect(clip.Box);
            if (!box.IsEmpty)
                operations.Add(new LinuxOpenGlNativeReplayOperation(box, color));
        }
    }

    /// <summary>What keeps the GPU from replaying a command, or null if nothing does.</summary>
    private static string? WhyUnsupported(BRenderCommand command) => command switch
    {
        BRenderCommand.FillRect { Color.A: 0 or 255 } or BRenderCommand.FillRect { Rect.IsEmpty: true } => null,
        BRenderCommand.StrokeRect { Color.A: 0 or 255 } or BRenderCommand.StrokeRect { Rect.IsEmpty: true } or BRenderCommand.StrokeRect { Thickness: <= 0 } => null,
        BRenderCommand.PushClip or BRenderCommand.PopClip => null,
        BRenderCommand.FillRect => "OpenGL native replay only supports transparent or opaque fill rectangles; using CPU-present fallback.",
        BRenderCommand.StrokeRect => "OpenGL native replay only supports transparent or opaque rectangle strokes; using CPU-present fallback.",
        BRenderCommand.FillRoundedRect => "OpenGL native replay does not yet support rounded rectangles; using CPU-present fallback.",
        BRenderCommand.StrokeRoundedRect => "OpenGL native replay does not yet support rounded rectangle strokes; using CPU-present fallback.",
        BRenderCommand.DrawImage => "OpenGL native replay does not yet support image draw commands; using CPU-present fallback.",
        BRenderCommand.FillTriangle => "OpenGL native replay does not yet support triangle commands; using CPU-present fallback.",
        BRenderCommand.DrawText => "OpenGL native replay does not yet support text commands; using CPU-present fallback.",
        BRenderCommand.PushTransform or BRenderCommand.PopTransform => "OpenGL native replay does not yet support render-list transforms; using CPU-present fallback.",
        _ => "OpenGL native replay encountered an unknown render command; using CPU-present fallback.",
    };

    private static int ToPixelDimension(double dip, double dpiScale, string name)
    {
        double effectiveScale = IsPositiveFinite(dpiScale) ? dpiScale : 1.0;
        double pixels = Math.Ceiling(dip * effectiveScale);
        if (pixels <= 0 || pixels > int.MaxValue)
            throw new ArgumentOutOfRangeException(name, "Surface pixel dimensions are outside the supported range.");

        return (int)pixels;
    }

    private static bool IsPositiveFinite(double value) =>
        value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);
}

/// <summary>A render list as the GPU replays it: a cleared target, then one more clear per operation.</summary>
internal sealed record LinuxOpenGlNativeReplayPlan(
    int PixelWidth,
    int PixelHeight,
    BColor ClearColor,
    List<LinuxOpenGlNativeReplayOperation> Operations)
{
    public int NativeOperationCount => 1 + Operations.Count;
}

internal readonly record struct LinuxOpenGlNativeReplayOperation(BPixelBox Box, BColor Color);
