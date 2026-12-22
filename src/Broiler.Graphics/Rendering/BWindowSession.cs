using System;
using System.Diagnostics.CodeAnalysis;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// Shows frames in a window through a session with the GPU. Nothing else can show anything there, and
/// a session that has failed may never work again, so a window needs a way to get another one.
/// </summary>
internal static class BWindowSession
{
    /// <summary>
    /// Shows a frame. If the session fails, or there is none, the frame is shown through a new one. If
    /// that fails too, the window keeps its last picture and is left without a session, for which the
    /// next frame asks again.
    /// </summary>
    /// <param name="session">The window's session, or null while it has none.</param>
    /// <param name="create">Starts a session for the window.</param>
    /// <param name="present">Shows the frame through a session.</param>
    /// <param name="failure">Why the frame is not shown.</param>
    /// <returns>Whether the frame is shown.</returns>
    /// <exception cref="BDeviceLostException">
    /// A session said that its device is lost. That is for the host to act on, so nothing is replaced.
    /// </exception>
    internal static bool TryPresent<TSession>(
        [NotNullWhen(true)] ref TSession? session,
        Func<TSession> create,
        Action<TSession> present,
        [NotNullWhen(false)] out Exception? failure)
        where TSession : class, IDisposable
    {
        while (true)
        {
            bool isNew = session is null;
            try
            {
                session ??= create();
                present(session);
                failure = null;
                return true;
            }
            catch (Exception exception) when (exception is not BDeviceLostException)
            {
                session?.Dispose();
                session = null;
                if (isNew)
                {
                    failure = exception;
                    return false;
                }
            }
        }
    }
}
