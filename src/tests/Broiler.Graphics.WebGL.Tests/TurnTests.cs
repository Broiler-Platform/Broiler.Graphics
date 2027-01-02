using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// A context belongs to a turn and not to a thread (roadmap M2-3). How it gets along with a presenter on the
/// same thread is tested with the Linux presenters.
/// </summary>
internal static class TurnTests
{
    private const uint ContextLost = 0x9242;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "turn: calls outside of one are refused", NeedsTurn);
        WebGLDevices.Add(tests, "turn: takes the thread once, and gives it back at the end", TakesThreadOnce);
        WebGLDevices.Add(tests, "turn: one inside another", Nested);
        WebGLDevices.Add(tests, "turn: a context goes from thread to thread", MovesBetweenThreads);
        WebGLDevices.Add(tests, "turn: a context is on one thread at a time", OneThreadAtATime);
        WebGLDevices.Add(tests, "turn: two contexts take turns", TwoContexts);
        WebGLDevices.Add(tests, "turn: a context that is gone does nothing", LostContext);
        WebGLDevices.Add(tests, "turn: a driver that takes the context away", DriverTakesContext);
        WebGLDevices.Add(tests, "turn: contexts that nobody has any more go at the end of one", LeftOver);
    }

    private static void NeedsTurn(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        Check.That(!WebGLTurn.IsOpen, "no open turn after creating a context");
        Check.Contains("WebGLTurn.Enter()", Check.Throws<InvalidOperationException>(() => gl.ClearColor(1, 0, 0, 1)).Message);

        // What a host does between the turns of its scripts brings a turn of its own.
        gl.Resize(5, 4);
        using (Imaging.BBitmap picture = gl.CopyDrawingBuffer())
            Check.Equal((5, 4), (picture.Width, picture.Height), "size");
        Check.That(!WebGLTurn.IsOpen, "no open turn");
    }

    private static void TakesThreadOnce(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            int before = driver.Switches;
            using (WebGLTurn.Enter())
                Check.Equal(before, driver.Switches, "switches of a turn without calls");
            using (WebGLTurn.Enter())
            {
                Check.That(!driver.IsCurrent, "no current context before the first call");
                for (int i = 0; i < 100; i++)
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                Check.Equal(before + 1, driver.Switches, "switches of a turn with 100 calls");
                Check.That(driver.IsCurrent, "a current context during the turn");
            }

            Check.That(!driver.IsCurrent, "no current context after the turn");
        }
    }

    private static void Nested(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            WebGLTurn outer = WebGLTurn.Enter();
            WebGLTurn inner = WebGLTurn.Enter();
            gl.Clear(0);
            inner.Dispose();
            inner.Dispose();
            Check.That(WebGLTurn.IsOpen && driver.IsCurrent, "an open turn after the end of the inner one");
            outer.Dispose();
            Check.That(!WebGLTurn.IsOpen && !driver.IsCurrent, "no open turn after the end of the outer one");

            // Somebody forgets to end the inner one.
            outer = WebGLTurn.Enter();
            inner = WebGLTurn.Enter();
            gl.Clear(0);
            outer.Dispose();
            Check.That(!WebGLTurn.IsOpen && !driver.IsCurrent, "that the outer turn ends the inner one");
            inner.Dispose();
            default(WebGLTurn).Dispose();
            Check.That(!WebGLTurn.IsOpen, "no open turn");

            // A host that has one method for the beginning and another one for the end.
            int first = WebGLTurn.Begin(), second = WebGLTurn.Begin();
            gl.Clear(0);
            WebGLTurn.End(second);
            Check.That(WebGLTurn.IsOpen && driver.IsCurrent, "an open turn after the end of the second one");
            WebGLTurn.End(first);
            WebGLTurn.End(first);
            WebGLTurn.End(0);
            Check.That(!WebGLTurn.IsOpen && !driver.IsCurrent, "no open turn after the end of the first one");
        }
    }

    /// <summary>The JavaScript profile of Broiler.VM runs every turn on a new thread.</summary>
    private static void MovesBetweenThreads(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        WebGLProgram? program = null;
        for (int i = 0; i < 60; i++)
        {
            int shade = i % 3;
            OnNewThread(() =>
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                program ??= Prepare(gl);
                Fill(gl, program, 0, 0, 8, 8, shade == 0 ? 1 : 0, shade == 1 ? 1 : 0, shade == 2 ? 1 : 0);
            });
            string pixel = "";
            OnNewThread(() =>
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                pixel = Pixel(gl, 4, 4);
            });
            Check.Equal($"{(shade == 0 ? 255 : 0)},{(shade == 1 ? 255 : 0)},{(shade == 2 ? 255 : 0)},255", pixel, $"pixel in round {i}");
        }
    }

    private static void OneThreadAtATime(WebGLDevice device)
    {
        WebGLContext gl = device.CreateContext();
        using (WebGLTurn.Enter())
        {
            gl.ClearColor(1, 0, 0, 1);
            OnNewThread(() =>
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                Check.Contains("another thread", Check.Throws<InvalidOperationException>(() => gl.Clear(GL_COLOR_BUFFER_BIT)).Message);
                Check.Contains("another thread", Check.Throws<InvalidOperationException>(gl.Dispose).Message);
            });

            // The other thread has done no harm.
            gl.Clear(GL_COLOR_BUFFER_BIT);
            Check.Equal("255,0,0,255", Pixel(gl, 0, 0), "pixel");
        }

        OnNewThread(gl.Dispose);
        Check.That(gl.IsContextLost, "a lost context");
    }

    private static void TwoContexts(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext first = device.CreateContext())
        using (WebGLContext second = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            WebGLProgram red = Prepare(first);
            WebGLProgram blue = Prepare(second);
            int before = driver.Switches;
            for (int i = 0; i < 10; i++)
            {
                Fill(first, red, i % 8, 0, 1, 1, 1, 0, 0);
                Fill(second, blue, 0, i % 8, 1, 1, 0, 0, 1);
            }

            Check.Equal(before + 20, driver.Switches, "switches");
            Check.Equal("255,0,0,255 0,0,0,0", $"{Pixel(first, 5, 0)} {Pixel(first, 0, 5)}", "pixels of the first context");
            Check.Equal("0,0,0,0 0,0,255,255", $"{Pixel(second, 5, 0)} {Pixel(second, 0, 5)}", "pixels of the second context");

            // What belongs to one of them is a stranger to the other.
            first.UseProgram(blue);
            Check.Errors(first, GL_INVALID_OPERATION);
            Check.Errors(second);
        }

        Check.Equal(0, driver.Contexts, "contexts left");
    }

    private static void LostContext(WebGLDevice device)
    {
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLContext gl = device.CreateContext();
        WebGLProgram program = Prepare(gl);
        WebGLShader shader = Compile(gl, GL_VERTEX_SHADER, Vertex);
        WebGLUniformLocation location = gl.GetUniformLocation(program, "colour")!;
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.Clear(1);
        gl.ErrorRecorded += static message => throw new InvalidOperationException($"Nobody wants to hear \"{message}\" from a context that the host has disposed of.");
        gl.Dispose();
        Check.That(gl.IsContextLost, "a lost context");
        Check.Equal((0, 0), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");

        // None of the operations does anything. The scripts in Broiler.Graphics.WebGL.JSeal.Tests go through all.
        Check.That(!gl.IsShader(gl.CreateShader(GL_VERTEX_SHADER)), "a shader that is of no use");
        gl.ShaderSource(shader, "");
        gl.CompileShader(shader);
        Check.Equal(WebGLValue.Null, gl.GetShaderParameter(shader, GL_COMPILE_STATUS), "shader parameter");
        Check.That(gl.GetShaderInfoLog(shader) is null, "no log");
        gl.AttachShader(gl.CreateProgram(), shader);
        gl.LinkProgram(program);
        Check.Equal(WebGLValue.Null, gl.GetProgramParameter(program, GL_LINK_STATUS), "program parameter");
        Check.That(gl.GetProgramInfoLog(program) is null, "no log");
        gl.UseProgram(program);
        Check.Equal(-1, gl.GetAttribLocation(program, "position"), "location");
        Check.That(gl.GetUniformLocation(program, "colour") is null, "no location");
        gl.Uniform4f(location, 1, 1, 1, 1);
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, 8, GL_STATIC_DRAW);
        gl.BufferData(GL_ARRAY_BUFFER, [1, 2, 3], GL_STATIC_DRAW);
        gl.BufferData(GL_ARRAY_BUFFER, (IWebGLClientMemory?)null, GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, 0);
        gl.Viewport(0, 0, 1, 1);
        gl.ClearColor(1, 1, 1, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Span<byte> pixel = [7, 7, 7, 7];
        gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, pixel);
        gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, (IWebGLClientMemory?)null);
        Check.Equal(7, pixel[0], "pixel");
        gl.Resize(3, 3);
        Check.Errors(gl, ContextLost);
        Check.Throws<ObjectDisposedException>(() => gl.CopyDrawingBuffer());
    }

    private static void DriverTakesContext(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            var messages = new List<string>();
            gl.ErrorRecorded += messages.Add;
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.Clear(1);
            driver.RefusesThread = true;
            turn.Dispose();

            // Without a current context, not a single command may reach the driver.
            using WebGLTurn next = WebGLTurn.Enter();
            driver.Commands.Clear();
            gl.ColorMask(false, false, false, false);
            Check.Equal("", string.Join(", ", driver.Commands), "commands");
            Check.That(gl.IsContextLost, "a lost context");
            Check.Equal("CONTEXT_LOST_WEBGL: WebGL: Not current.", messages[^1], "message");
            Check.Errors(gl, ContextLost);
            Check.Contains("lost", Check.Throws<InvalidOperationException>(() => gl.CopyDrawingBuffer()).Message);
        }

        Check.Equal(0, driver.Contexts, "contexts left");
    }

    /// <summary>
    /// A host can forget to dispose of a context, and a page drops canvases all the time. What is bound in a context leads
    /// back to it, and the device knows it, but none of that keeps it. A script that is at work does.
    /// </summary>
    private static void LeftOver(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext kept = device.CreateContext())
        {
            Forget(device);
            Collect();
            Check.Equal(2, driver.Contexts, "contexts before a turn");
            using (WebGLTurn.Enter())
            {
                using (WebGLTurn.Enter())
                    kept.Flush();
                Check.Equal(2, driver.Contexts, "contexts inside a turn");
            }

            Check.Equal((1, false), (driver.Contexts, kept.IsContextLost), "contexts after a turn");

            using (WebGLTurn.Enter())
            {
                Forget(device);
                Collect();
                OnNewThread(() => WebGLTurn.Enter().Dispose());
                Check.Equal(2, driver.Contexts, "contexts while one of them is current");
            }

            Collect();
            WebGLTurn.Enter().Dispose();
            Check.Equal((1, 1), (driver.Contexts, device.ContextCount), "contexts after the turn");
        }

        // A device takes all others with it, whether the garbage collector has found them or not.
        foreach (bool isFound in new[] { false, true })
        {
            driver = StandInDriver.Before(real, out device);
            Forget(device);
            if (isFound)
                Collect();
            device.Dispose();
            Check.Equal((0, 0), (driver.Contexts, device.ContextCount), "contexts after the device has gone");
            WebGLTurn.Enter().Dispose();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Forget(WebGLDevice device)
    {
        WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.Lost += () => gl.Flush();
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private static void OnNewThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException($"On another thread: {failure.Message}", failure);
    }
}
