using Broiler.Graphics.Rendering;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Tests;

/// <summary>How a window gets another session when its own fails, whichever backend it belongs to.</summary>
internal static class WindowSessionTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Window session: a frame that fails is shown through a new one", FailedSessionIsReplaced));
        tests.Add(("Window session: while none can be had every frame asks for one", EveryFrameAsksForSession));
        tests.Add(("Window session: a lost device is left to the host", LostDeviceIsReported));
    }

    private static void FailedSessionIsReplaced()
    {
        var window = new Window();
        AssertEx.IsTrue(window.Show("first"));
        Session broken = window.Session!;
        broken.Failure = new InvalidOperationException("broken");

        AssertEx.IsTrue(window.Show("second"), "The new session should have shown the frame.");
        AssertEx.IsTrue(broken.IsDisposed, "The broken session should be gone.");
        AssertEx.IsTrue(window.Show("third"));
        AssertEx.AreEqual(2, window.Created.Count, "One new session is enough.");
        AssertEx.AreEqual("first", string.Join(", ", broken.Shown));
        AssertEx.AreEqual("second, third", string.Join(", ", window.Session!.Shown));
    }

    private static void EveryFrameAsksForSession()
    {
        // The driver is gone: first no session starts, then one starts and shows nothing.
        var window = new Window { CreateFailure = new InvalidOperationException("no driver") };
        AssertEx.IsFalse(window.Show("first"));
        AssertEx.AreEqual("no driver", window.LastFailure!.Message);
        AssertEx.IsTrue(window.Session is null);

        window.CreateFailure = null;
        window.PresentFailure = new InvalidOperationException("no picture");
        AssertEx.IsFalse(window.Show("second"));
        AssertEx.AreEqual("no picture", window.LastFailure!.Message);
        AssertEx.IsTrue(window.Session is null);
        AssertEx.AreEqual(1, window.Created.Count, "A frame should not ask twice.");
        AssertEx.IsTrue(window.Created[0].IsDisposed, "What a new session took should be given back.");

        window.PresentFailure = null;
        AssertEx.IsTrue(window.Show("third"), "The window should come back with the driver.");
        AssertEx.IsTrue(window.LastFailure is null);
    }

    private static void LostDeviceIsReported()
    {
        var window = new Window();
        AssertEx.IsTrue(window.Show("first"));
        window.Session!.Failure = new BDeviceLostException("lost");
        AssertEx.Throws<BDeviceLostException>(() => window.Show("second"));
        AssertEx.AreEqual(1, window.Created.Count, "The host decides whether there is another session.");
        AssertEx.IsFalse(window.Session!.IsDisposed);
    }

    private sealed class Window
    {
        private Session? _session;

        public Session? Session => _session;

        public List<Session> Created { get; } = [];

        public Exception? CreateFailure { get; set; }

        /// <summary>What every new session fails with.</summary>
        public Exception? PresentFailure { get; set; }

        public Exception? LastFailure { get; private set; }

        public bool Show(string frame)
        {
            bool shown = BWindowSession.TryPresent(ref _session, Create, session => session.Present(frame), out Exception? failure);
            LastFailure = failure;
            return shown;
        }

        private Session Create()
        {
            if (CreateFailure is not null)
                throw CreateFailure;

            Created.Add(new Session { Failure = PresentFailure });
            return Created[^1];
        }
    }

    private sealed class Session : IDisposable
    {
        public List<string> Shown { get; } = [];

        public Exception? Failure { get; set; }

        public bool IsDisposed { get; private set; }

        public void Present(string frame)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (Failure is not null)
                throw Failure;

            Shown.Add(frame);
        }

        public void Dispose() => IsDisposed = true;
    }
}
