using System;

namespace Broiler.Graphics.WebGL;

// What the context uses of the graphics card's memory. The numbers go by what the page has asked for.
public partial class WebGLContext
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
    private protected bool TryCharge(WebGLObject value, long bytes, string operation)
    {
        if (!TryTakeOrCleanUp(bytes - value.Charge))
        {
            if (!IsContextLost)
                Fail(Broiler.Native.OpenGLES.GlesConstants.GL_OUT_OF_MEMORY, operation, "The page has used up its memory.");
            return false;
        }

        value.Charge = bytes;
        return true;
    }

    /// <summary>Gives back what an object does not have after all.</summary>
    private protected void Refund(WebGLObject value, long bytes)
    {
        Return(bytes);
        value.Charge -= bytes;
    }

    private protected void Refund(WebGLObject value) => Refund(value, value.Charge);

    /// <summary>
    /// What the page has forgotten keeps its memory until the garbage collector finds it. This looks for it if
    /// there is not enough memory left otherwise.
    /// </summary>
    private bool TryTakeOrCleanUp(long bytes)
    {
        if (TryTake(bytes))
            return true;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        DeleteAbandoned();
        DisposeOfLeftOver();

        // A context that goes may need this thread for a moment. The operation that wants the memory is not done yet.
        return TryGoOn() && TryTake(bytes);
    }

    /// <summary>Takes memory out of both budgets. Less than nothing gives some back, which always works.</summary>
    private bool TryTake(long bytes)
    {
        if (bytes <= 0)
        {
            Return(-bytes);
            return true;
        }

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
