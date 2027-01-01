using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Transform feedback: what the vertex shader makes of the vertices goes into buffers.
public sealed partial class WebGL2Context
{
    private const string TwoRoles = "A buffer is bound for transform feedback and for something else (6.3).";

    /// <summary><c>createTransformFeedback</c></summary>
    public WebGLTransformFeedback CreateTransformFeedback()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenTransformFeedbacks(name);
        return new WebGLTransformFeedback(this, name[0], _limits.CaptureBuffers);
    }

    /// <summary><c>deleteTransformFeedback</c>. One that is active cannot be deleted.</summary>
    public void DeleteTransformFeedback(WebGLTransformFeedback? transformFeedback)
    {
        const string Operation = "deleteTransformFeedback";
        if (!CanDelete(transformFeedback, Operation))
            return;
        if (transformFeedback.Capture.IsActive)
        {
            Fail(GL_INVALID_OPERATION, Operation, "It is active.");
            return;
        }

        if (_state.TransformFeedback == transformFeedback)
            Use(null);
        Delete(transformFeedback);
    }

    /// <summary><c>isTransformFeedback</c>. It is none before it was bound for the first time.</summary>
    public bool IsTransformFeedback(WebGLTransformFeedback? transformFeedback) => Exists(transformFeedback) && transformFeedback.WasBound;

    /// <summary><c>bindTransformFeedback</c>. Null means the context's own.</summary>
    public void BindTransformFeedback(uint target, WebGLTransformFeedback? transformFeedback)
    {
        const string Operation = "bindTransformFeedback";
        if (!Begin() || !CanBind(transformFeedback, Operation))
            return;
        if (target != GL_TRANSFORM_FEEDBACK)
            Fail(GL_INVALID_ENUM, Operation, "The target is not TRANSFORM_FEEDBACK.");
        else if (_state.Capture is { IsActive: true, IsPaused: false })
            Fail(GL_INVALID_OPERATION, Operation, "Transform feedback is active and not paused.");
        else
        {
            if (transformFeedback is not null)
                transformFeedback.WasBound = true;
            Use(transformFeedback);
        }
    }

    /// <summary><c>beginTransformFeedback</c>. From now on, all draws have to be of this kind.</summary>
    /// <param name="primitiveMode"><c>POINTS</c>, <c>LINES</c> or <c>TRIANGLES</c></param>
    public void BeginTransformFeedback(uint primitiveMode)
    {
        const string Operation = "beginTransformFeedback";
        if (!Begin())
            return;

        Capture capture = _state.Capture;
        if (primitiveMode is not (GL_POINTS or GL_LINES or GL_TRIANGLES))
            Fail(GL_INVALID_ENUM, Operation, "The mode is none of POINTS, LINES and TRIANGLES.");
        else if (_state.Program is not { Linked: { } linked } program)
            Fail(GL_INVALID_OPERATION, Operation, "No linked program is in use.");
        else if (capture.IsActive)
            Fail(GL_INVALID_OPERATION, Operation, "Transform feedback is active already.");
        else if (linked.CapturedComponents.Count == 0)
            Fail(GL_INVALID_OPERATION, Operation, "The program has nothing to capture. transformFeedbackVaryings has to come before linkProgram.");
        else if (HasBufferTwice(capture))
            Fail(GL_INVALID_OPERATION, Operation, "A buffer is bound to two places for transform feedback (6.3).");
        else
        {
            // Each buffer has room for some vertices, and the smallest one counts.
            long room = long.MaxValue;
            for (int i = 0; i < linked.CapturedComponents.Count; i++)
            {
                BufferRange range = capture.Buffers[i];
                if (range.Buffer is null)
                {
                    Fail(GL_INVALID_OPERATION, Operation, "Not enough buffers are bound to TRANSFORM_FEEDBACK_BUFFER.");
                    return;
                }

                room = Math.Min(room, range.Available / (linked.CapturedComponents[i] * sizeof(float)));
            }

            capture.Begin(primitiveMode, program, room);
            _gl.BeginTransformFeedback(primitiveMode);
        }
    }

    /// <summary><c>endTransformFeedback</c></summary>
    public void EndTransformFeedback()
    {
        if (!Begin())
            return;
        if (!_state.Capture.IsActive)
        {
            Fail(GL_INVALID_OPERATION, "endTransformFeedback", "Transform feedback is not active.");
            return;
        }

        if (_state.Capture.IsPaused)
            _gl.ResumeTransformFeedback();
        _gl.EndTransformFeedback();
        _state.Capture.End();
    }

    /// <summary><c>pauseTransformFeedback</c>. Until it goes on, everything can be drawn, and with any program.</summary>
    public void PauseTransformFeedback()
    {
        if (!Begin())
            return;
        if (_state.Capture is not { IsActive: true, IsPaused: false })
        {
            Fail(GL_INVALID_OPERATION, "pauseTransformFeedback", "Transform feedback is not active, or it is paused already.");
            return;
        }

        _state.Capture.IsPaused = true;
        _gl.PauseTransformFeedback();
    }

    /// <summary><c>resumeTransformFeedback</c></summary>
    public void ResumeTransformFeedback()
    {
        const string Operation = "resumeTransformFeedback";
        if (!Begin())
            return;
        if (_state.Capture is not { IsActive: true, IsPaused: true })
            Fail(GL_INVALID_OPERATION, Operation, "Transform feedback is not paused.");
        else if (_state.Program != _state.Capture.Program)
            Fail(GL_INVALID_OPERATION, Operation, "Another program is in use than at the beginning.");
        else
        {
            _state.Capture.IsPaused = false;
            _gl.ResumeTransformFeedback();
        }
    }

    /// <summary>
    /// A buffer that transform feedback can write into cannot be used by anything else, whether transform feedback runs or not
    /// (6.3).
    /// </summary>
    private protected override bool CanUse(WebGLBuffer buffer, string operation)
    {
        if (!Has(_state.Capture.Buffers, buffer) || !IsBoundElsewhere(buffer))
            return true;

        Fail(GL_INVALID_OPERATION, operation, TwoRoles);
        return false;
    }

    /// <summary>
    /// Whether transform feedback has all of its buffers for itself (6.3). Like Chromium, this also looks at them during a
    /// pause.
    /// </summary>
    private bool HasOwnBuffers(string operation)
    {
        if (_state.Capture is not { IsActive: true } capture)
            return true;

        foreach (BufferRange range in capture.Buffers)
        {
            if (range.Buffer is { } buffer && IsBoundElsewhere(buffer))
            {
                Fail(GL_INVALID_OPERATION, operation, TwoRoles);
                return false;
            }
        }

        return true;
    }

    private static bool HasBufferTwice(Capture capture)
    {
        for (int i = 1; i < capture.Buffers.Length; i++)
        {
            if (capture.Buffers[i].Buffer is { } buffer && Has(capture.Buffers.AsSpan(0, i), buffer))
                return true;
        }

        return false;
    }

    private bool IsBoundElsewhere(WebGLBuffer buffer)
    {
        if (_state.ArrayBuffer == buffer || _state.CopyReadBuffer == buffer || _state.CopyWriteBuffer == buffer || _state.PixelPackBuffer == buffer ||
            _state.PixelUnpackBuffer == buffer || _state.UniformBuffer == buffer || Has(_state.UniformRanges, buffer))
        {
            return true;
        }

        foreach (VertexAttribute attribute in _state.VertexArray.Attributes)
        {
            if (attribute.Buffer == buffer)
                return true;
        }

        return false;
    }

    private static bool Has(ReadOnlySpan<BufferRange> ranges, WebGLBuffer buffer)
    {
        foreach (BufferRange range in ranges)
        {
            if (range.Buffer == buffer)
                return true;
        }

        return false;
    }

    private void Use(WebGLTransformFeedback? transformFeedback)
    {
        _state.TransformFeedback = transformFeedback;
        _state.Capture = transformFeedback?.Capture ?? _state.DefaultCapture;
        _gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, _state.Capture.Name);
    }
}
