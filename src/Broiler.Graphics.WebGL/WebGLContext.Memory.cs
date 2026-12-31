using System;

namespace Broiler.Graphics.WebGL;

// What the context uses of the graphics card's memory. The numbers go by what the page has asked for.
public sealed partial class WebGLContext
{
    private readonly WebGLBudget _budget;
    private long _bytesInUse;
    private long _drawingBufferCharge;

    /// <summary>
    /// How much memory of the graphics card the context uses, going by what the page has asked for.
    /// </summary>
    public long BytesInUse => _bytesInUse;

    /// <summary>
    /// Counts the memory that an object is about to have, unless that is too much. Then the page gets an error.
    /// </summary>
    private bool TryCharge(WebGLObject value, long bytes, string operation)
    {
        long more = bytes - value.Charge;
        if (more <= 0)
        {
            Return(-more);
            value.Charge = bytes;
            return true;
        }

        if (!TryTake(more))
        {
            // What the page has forgotten keeps its memory until the garbage collector finds it.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            DeleteAbandoned();
            if (!TryTake(more))
            {
                Fail(Broiler.Native.OpenGLES.GlesConstants.GL_OUT_OF_MEMORY, operation, "The page has used up its memory.");
                return false;
            }
        }

        value.Charge = bytes;
        return true;
    }

    /// <summary>Gives back what an object does not have after all.</summary>
    private void Refund(WebGLObject value, long bytes)
    {
        Return(bytes);
        value.Charge -= bytes;
    }

    private void Refund(WebGLObject value) => Refund(value, value.Charge);

    private bool TryTake(long bytes)
    {
        if (bytes > _device.MaxBytesPerContext - _bytesInUse || !_budget.TryTake(bytes))
            return false;

        _bytesInUse += bytes;
        return true;
    }

    private void Return(long bytes)
    {
        _budget.Return(bytes);
        _bytesInUse -= bytes;
    }
}
