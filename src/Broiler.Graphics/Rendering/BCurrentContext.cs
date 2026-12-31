using System;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// Knows whose graphics context is current on this thread. EGL and WGL keep one for each thread. Whoever
/// makes another one current takes the thread from the one before, which does not notice: its next commands
/// go to the wrong context, or nowhere. So everyone in Broiler who calls <c>eglMakeCurrent</c> or
/// <c>wglMakeCurrent</c> says so here.
/// </summary>
internal static class BCurrentContext
{
    [ThreadStatic]
    private static IBCurrentContextOwner? s_owner;

    /// <summary>Who keeps a context current on this thread, or null.</summary>
    public static IBCurrentContextOwner? Owner => s_owner;

    /// <summary>
    /// To be called after every call that changed the current context of this thread. If the call failed,
    /// nothing has changed, and there is nothing to say.
    /// </summary>
    /// <param name="owner">
    /// Who keeps the context current and wants to hear when that ends. Null if there is no current context
    /// now, and also from someone who releases it again before anybody else can run.
    /// </param>
    public static void Changed(IBCurrentContextOwner? owner)
    {
        IBCurrentContextOwner? before = s_owner;
        if (ReferenceEquals(before, owner))
            return;

        s_owner = owner;
        before?.CurrentContextLost();
    }
}

/// <summary>Someone who leaves a context current on a thread while others run there.</summary>
internal interface IBCurrentContextOwner
{
    /// <summary>
    /// Says that the owner's context is no longer current. The call comes on the thread on which it was.
    /// </summary>
    void CurrentContextLost();
}
