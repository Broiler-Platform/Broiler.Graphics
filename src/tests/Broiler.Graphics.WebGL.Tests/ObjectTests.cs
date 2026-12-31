using Broiler.Graphics.Tests.Shared;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>What becomes of objects that a page forgets or deletes (roadmap M3-1).</summary>
internal static class ObjectTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "object: what a page forgets is deleted in a later turn", Forgotten);
        WebGLDevices.Add(tests, "object: what the context uses is not forgotten", InUse);
        WebGLDevices.Add(tests, "object: many that are created and forgotten in one turn", OneTurn);
        WebGLDevices.Add(tests, "object: a program that is no longer used is gone from the driver", Programs);
        WebGLDevices.Add(tests, "object: a deleted texture is gone from its unit, whoever still has it", GoneFromUnit);
        WebGLDevices.Add(tests, "object: nothing is left of one from before a loss", FromBefore);
    }

    private static void Forgotten(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        long before;
        (string Kind, Func<uint, bool> IsAlive, uint Name)[] objects;
        using (WebGLTurn.Enter())
        {
            gl.Finish();
            before = gl.BytesInUse;
            objects = CreateAndForget(gl, device.Functions);
            Check.That(gl.BytesInUse > before, "memory for the objects");
            foreach ((string kind, Func<uint, bool> isAlive, uint name) in objects)
                Check.That(isAlive(name), $"a {kind} while the page has it");
        }

        CollectGarbage();
        using (WebGLTurn.Enter())
        {
            // The first call of a turn brings the context to the thread, and cleans up.
            gl.Finish();
            foreach ((string kind, Func<uint, bool> isAlive, uint name) in objects)
                Check.That(!isAlive(name), $"no {kind} any more");
            Check.Equal(before, gl.BytesInUse, "memory");
            Check.Errors(gl);
        }
    }

    /// <summary>In Chromium, draws go on with the texture until the page binds something. So no recorded case can show this.</summary>
    private static void GoneFromUnit(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        Prepare(gl, fragment: "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.5)); }");
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, [255, 0, 0, 255]);
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("255,0,0,255", Pixel(gl, 1, 1), "pixel with the texture");

        gl.DeleteTexture(texture);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,255", Pixel(gl, 1, 1), "pixel without a texture");

        // The framebuffer has it for as long as it wants.
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        Check.Equal("255,0,0,255", Pixel(gl, 0, 0), "texel in the framebuffer");
        Check.Errors(gl);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string Kind, Func<uint, bool> IsAlive, uint Name)[] CreateAndForget(WebGLContext gl, GlesFunctions driver)
    {
        // A name becomes an object when it is bound.
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.BufferData(GL_ARRAY_BUFFER, 1000, GL_STATIC_DRAW);
        gl.BindBuffer(GL_ARRAY_BUFFER, null);
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 16, 16, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        gl.BindTexture(GL_TEXTURE_2D, null);
        WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
        gl.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT16, 16, 16);
        gl.BindRenderbuffer(GL_RENDERBUFFER, null);
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, renderbuffer);
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.GetExtension("OES_vertex_array_object");
        WebGLVertexArray vertexArray = gl.CreateVertexArray();
        gl.BindVertexArray(vertexArray);
        gl.BindVertexArray(null);
        WebGLProgram program = Link(gl);
        return
        [
            ("buffer", driver.IsBuffer, buffer.Name), ("texture", driver.IsTexture, texture.Name), ("renderbuffer", driver.IsRenderbuffer, renderbuffer.Name),
            ("framebuffer", driver.IsFramebuffer, framebuffer.Name), ("array object", driver.IsVertexArray, vertexArray.Name), ("program", driver.IsProgram, program.Linked!.Name),
        ];
    }

    private static void InUse(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using (WebGLTurn.Enter())
            PrepareAndForget(gl);
        for (int i = 0; i < 3; i++)
        {
            CollectGarbage();
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,255,0,255", Pixel(gl, 4, 4), $"pixel in turn {i}");
            Check.That(gl.GetParameter(GL_CURRENT_PROGRAM).AsObject is WebGLProgram, "the program");
            Check.That(gl.GetVertexAttrib(0, GL_VERTEX_ATTRIB_ARRAY_BUFFER_BINDING).AsObject is WebGLBuffer, "the buffer of the attribute");
            Check.Errors(gl);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrepareAndForget(WebGLContext gl)
    {
        WebGLProgram program = Prepare(gl, Vertex, "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.5)); }");
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, [0, 255, 0, 255]);

        // Only the vertex attribute has the buffer now, and only the program has the shaders.
        gl.BindBuffer(GL_ARRAY_BUFFER, null);
        foreach (WebGLShader shader in gl.GetAttachedShaders(program)!)
            gl.DeleteShader(shader);
    }

    /// <summary>A script can run for a long time. What it forgets must not have to wait for the end of that.</summary>
    private static void OneTurn(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        long before = gl.BytesInUse;
        for (int i = 0; i < 200; i++)
        {
            CreateOne(gl);
            if (i % 50 == 49)
                CollectGarbage();
        }

        CollectGarbage();
        gl.CreateBuffer();
        Check.Equal(before, gl.BytesInUse, "memory");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateOne(WebGLContext gl)
    {
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 64, 64, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        gl.BindTexture(GL_TEXTURE_2D, null);
    }

    private static void Programs(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram first = Link(gl), second = Link(gl);
        uint name = first.Linked!.Name;
        gl.UseProgram(first);
        gl.LinkProgram(first);
        uint next = first.Linked!.Name;
        Check.That(!device.Functions.IsProgram(name) && device.Functions.IsProgram(next), "only the new link");
        gl.DeleteProgram(first);
        Check.That(device.Functions.IsProgram(next), "a program that is deleted and in use");
        gl.UseProgram(second);
        Check.That(!device.Functions.IsProgram(next), "no program that is deleted and not in use");
        gl.DeleteProgram(second);
        gl.UseProgram(null);
        gl.DeleteProgram(second);
        Check.Errors(gl);
    }

    private static void FromBefore(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using (WebGLTurn.Enter())
        {
            gl.GetExtension("WEBGL_lose_context");
            CreateAndForget(gl, device.Functions);
            gl.LoseContext();
        }

        Check.That(gl.TryRestore(out string diagnostic), diagnostic);
        WebGLBuffer[] own;
        using (WebGLTurn.Enter())
        {
            // The new life counts its names from the beginning, so the old ones mean something else now.
            own = [.. Enumerable.Range(0, 50).Select(_ => gl.CreateBuffer())];
            foreach (WebGLBuffer buffer in own)
                gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        }

        CollectGarbage();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        Check.That(own.All(buffer => device.Functions.IsBuffer(buffer.Name)), "all buffers of the new life");
        Check.Errors(gl);
    }

    internal static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}
