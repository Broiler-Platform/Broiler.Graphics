using Broiler.JSeal;
using System.Linq;

namespace Broiler.Graphics.WebGL.JSeal;

// The attributes and operations of WebGLRenderingContext, in the order of the specification.
public sealed partial class WebGLBinding
{
    /// <summary>Converts the arguments, calls the core and converts its answer.</summary>
    private delegate JsValue Operation(WebGLContext gl, in WebGLArguments a);

    /// <summary>An operation that answers nothing.</summary>
    private delegate void Command(WebGLContext gl, in WebGLArguments a);

    private void DefineOperations()
    {
        JsValue prototype = PrototypeOf(typeof(WebGLContext));
        DefineAttribute<WebGLContext>(prototype, "drawingBufferWidth", static gl => JsValue.Number(gl.DrawingBufferWidth));
        DefineAttribute<WebGLContext>(prototype, "drawingBufferHeight", static gl => JsValue.Number(gl.DrawingBufferHeight));
        DefineAttribute<WebGLContext>(prototype, "drawingBufferFormat", static gl => JsValue.Number(gl.DrawingBufferFormat));

        // The context
        Define("getContextAttributes", 0, (gl, in a) => ToJs(gl.GetContextAttributes()));
        Define("isContextLost", 0, static (gl, in a) => JsValue.Boolean(gl.IsContextLost));
        Define("drawingBufferStorage", 3, static (gl, in a) => gl.DrawingBufferStorage(a.UInt32(0), a.UInt32(1), a.UInt32(2)));
        Define("getSupportedExtensions", 0, (gl, in a) =>
            gl.GetSupportedExtensions() is { } names ? _realm.NewArray([.. names.Select(JsValue.String)]) : JsValue.Null);
        Define("getExtension", 1, (gl, in a) => ToJs(gl.GetExtension(a.String(0))));

        // State
        Define("activeTexture", 1, static (gl, in a) => gl.ActiveTexture(a.UInt32(0)));
        Define("blendColor", 4, static (gl, in a) => gl.BlendColor(a.Single(0), a.Single(1), a.Single(2), a.Single(3)));
        Define("blendEquation", 1, static (gl, in a) => gl.BlendEquation(a.UInt32(0)));
        Define("blendEquationSeparate", 2, static (gl, in a) => gl.BlendEquationSeparate(a.UInt32(0), a.UInt32(1)));
        Define("blendFunc", 2, static (gl, in a) => gl.BlendFunc(a.UInt32(0), a.UInt32(1)));
        Define("blendFuncSeparate", 4, static (gl, in a) => gl.BlendFuncSeparate(a.UInt32(0), a.UInt32(1), a.UInt32(2), a.UInt32(3)));
        Define("clearColor", 4, static (gl, in a) => gl.ClearColor(a.Single(0), a.Single(1), a.Single(2), a.Single(3)));
        Define("clearDepth", 1, static (gl, in a) => gl.ClearDepth(a.Single(0)));
        Define("clearStencil", 1, static (gl, in a) => gl.ClearStencil(a.Int32(0)));
        Define("colorMask", 4, static (gl, in a) => gl.ColorMask(a.Boolean(0), a.Boolean(1), a.Boolean(2), a.Boolean(3)));
        Define("cullFace", 1, static (gl, in a) => gl.CullFace(a.UInt32(0)));
        Define("depthFunc", 1, static (gl, in a) => gl.DepthFunc(a.UInt32(0)));
        Define("depthMask", 1, static (gl, in a) => gl.DepthMask(a.Boolean(0)));
        Define("depthRange", 2, static (gl, in a) => gl.DepthRange(a.Single(0), a.Single(1)));
        Define("disable", 1, static (gl, in a) => gl.Disable(a.UInt32(0)));
        Define("enable", 1, static (gl, in a) => gl.Enable(a.UInt32(0)));
        Define("frontFace", 1, static (gl, in a) => gl.FrontFace(a.UInt32(0)));
        Define("getParameter", 1, (gl, in a) => ToJs(gl.GetParameter(a.UInt32(0))));
        Define("getError", 0, static (gl, in a) => JsValue.Number(gl.GetError()));
        Define("hint", 2, static (gl, in a) => gl.Hint(a.UInt32(0), a.UInt32(1)));
        Define("isEnabled", 1, static (gl, in a) => JsValue.Boolean(gl.IsEnabled(a.UInt32(0))));
        Define("lineWidth", 1, static (gl, in a) => gl.LineWidth(a.Single(0)));
        Define("pixelStorei", 2, static (gl, in a) => gl.PixelStorei(a.UInt32(0), a.Int32(1)));
        Define("polygonOffset", 2, static (gl, in a) => gl.PolygonOffset(a.Single(0), a.Single(1)));
        Define("sampleCoverage", 2, static (gl, in a) => gl.SampleCoverage(a.Single(0), a.Boolean(1)));
        Define("stencilFunc", 3, static (gl, in a) => gl.StencilFunc(a.UInt32(0), a.Int32(1), a.UInt32(2)));
        Define("stencilFuncSeparate", 4, static (gl, in a) => gl.StencilFuncSeparate(a.UInt32(0), a.UInt32(1), a.Int32(2), a.UInt32(3)));
        Define("stencilMask", 1, static (gl, in a) => gl.StencilMask(a.UInt32(0)));
        Define("stencilMaskSeparate", 2, static (gl, in a) => gl.StencilMaskSeparate(a.UInt32(0), a.UInt32(1)));
        Define("stencilOp", 3, static (gl, in a) => gl.StencilOp(a.UInt32(0), a.UInt32(1), a.UInt32(2)));
        Define("stencilOpSeparate", 4, static (gl, in a) => gl.StencilOpSeparate(a.UInt32(0), a.UInt32(1), a.UInt32(2), a.UInt32(3)));

        // Viewing and clipping
        Define("scissor", 4, static (gl, in a) => gl.Scissor(a.Int32(0), a.Int32(1), a.Int32(2), a.Int32(3)));
        Define("viewport", 4, static (gl, in a) => gl.Viewport(a.Int32(0), a.Int32(1), a.Int32(2), a.Int32(3)));

        // Buffers
        Define("bindBuffer", 2, static (gl, in a) => gl.BindBuffer(a.UInt32(0), a.ObjectOrNull<WebGLBuffer>(1)));
        Define("bufferData", 3, BufferData);
        Define("bufferSubData", 3, static (gl, in a) => gl.BufferSubData(a.UInt32(0), a.Int64(1), a.Memory(2)));
        Define("createBuffer", 0, (gl, in a) => ToJs(gl.CreateBuffer()));
        Define("deleteBuffer", 1, static (gl, in a) => gl.DeleteBuffer(a.ObjectOrNull<WebGLBuffer>(0)));
        Define("getBufferParameter", 2, (gl, in a) => ToJs(gl.GetBufferParameter(a.UInt32(0), a.UInt32(1))));
        Define("isBuffer", 1, static (gl, in a) => JsValue.Boolean(gl.IsBuffer(a.ObjectOrNull<WebGLBuffer>(0))));

        // Framebuffers
        Define("bindFramebuffer", 2, static (gl, in a) => gl.BindFramebuffer(a.UInt32(0), a.ObjectOrNull<WebGLFramebuffer>(1)));
        Define("checkFramebufferStatus", 1, static (gl, in a) => JsValue.Number(gl.CheckFramebufferStatus(a.UInt32(0))));
        Define("createFramebuffer", 0, (gl, in a) => ToJs(gl.CreateFramebuffer()));
        Define("deleteFramebuffer", 1, static (gl, in a) => gl.DeleteFramebuffer(a.ObjectOrNull<WebGLFramebuffer>(0)));
        Define("framebufferRenderbuffer", 4, static (gl, in a) =>
            gl.FramebufferRenderbuffer(a.UInt32(0), a.UInt32(1), a.UInt32(2), a.ObjectOrNull<WebGLRenderbuffer>(3)));
        Define("framebufferTexture2D", 5, static (gl, in a) =>
            gl.FramebufferTexture2D(a.UInt32(0), a.UInt32(1), a.UInt32(2), a.ObjectOrNull<WebGLTexture>(3), a.Int32(4)));
        Define("getFramebufferAttachmentParameter", 3, (gl, in a) => ToJs(gl.GetFramebufferAttachmentParameter(a.UInt32(0), a.UInt32(1), a.UInt32(2))));
        Define("isFramebuffer", 1, static (gl, in a) => JsValue.Boolean(gl.IsFramebuffer(a.ObjectOrNull<WebGLFramebuffer>(0))));

        // Renderbuffers
        Define("bindRenderbuffer", 2, static (gl, in a) => gl.BindRenderbuffer(a.UInt32(0), a.ObjectOrNull<WebGLRenderbuffer>(1)));
        Define("createRenderbuffer", 0, (gl, in a) => ToJs(gl.CreateRenderbuffer()));
        Define("deleteRenderbuffer", 1, static (gl, in a) => gl.DeleteRenderbuffer(a.ObjectOrNull<WebGLRenderbuffer>(0)));
        Define("getRenderbufferParameter", 2, (gl, in a) => ToJs(gl.GetRenderbufferParameter(a.UInt32(0), a.UInt32(1))));
        Define("isRenderbuffer", 1, static (gl, in a) => JsValue.Boolean(gl.IsRenderbuffer(a.ObjectOrNull<WebGLRenderbuffer>(0))));
        Define("renderbufferStorage", 4, static (gl, in a) => gl.RenderbufferStorage(a.UInt32(0), a.UInt32(1), a.Int32(2), a.Int32(3)));

        // Textures
        Define("bindTexture", 2, static (gl, in a) => gl.BindTexture(a.UInt32(0), a.ObjectOrNull<WebGLTexture>(1)));
        Define("compressedTexImage2D", 7, static (gl, in a) =>
            gl.CompressedTexImage2D(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.View(6)));
        Define("compressedTexSubImage2D", 8, static (gl, in a) =>
            gl.CompressedTexSubImage2D(a.UInt32(0), a.Int32(1), a.Int32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.UInt32(6), a.View(7)));
        Define("copyTexImage2D", 8, static (gl, in a) =>
            gl.CopyTexImage2D(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.Int32(6), a.Int32(7)));
        Define("copyTexSubImage2D", 8, static (gl, in a) =>
            gl.CopyTexSubImage2D(a.UInt32(0), a.Int32(1), a.Int32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.Int32(6), a.Int32(7)));
        Define("createTexture", 0, (gl, in a) => ToJs(gl.CreateTexture()));
        Define("deleteTexture", 1, static (gl, in a) => gl.DeleteTexture(a.ObjectOrNull<WebGLTexture>(0)));
        Define("generateMipmap", 1, static (gl, in a) => gl.GenerateMipmap(a.UInt32(0)));
        Define("getTexParameter", 2, (gl, in a) => ToJs(gl.GetTexParameter(a.UInt32(0), a.UInt32(1))));
        Define("isTexture", 1, static (gl, in a) => JsValue.Boolean(gl.IsTexture(a.ObjectOrNull<WebGLTexture>(0))));
        Define("texImage2D", 6, static (gl, in a) =>
        {
            CheckSource(a, 6);
            gl.TexImage2D(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.UInt32(6), a.UInt32(7), a.ViewOrNull(8));
        });
        Define("texParameterf", 3, static (gl, in a) => gl.TexParameterf(a.UInt32(0), a.UInt32(1), a.Single(2)));
        Define("texParameteri", 3, static (gl, in a) => gl.TexParameteri(a.UInt32(0), a.UInt32(1), a.Int32(2)));
        Define("texSubImage2D", 7, static (gl, in a) =>
        {
            CheckSource(a, 7);
            gl.TexSubImage2D(a.UInt32(0), a.Int32(1), a.Int32(2), a.Int32(3), a.Int32(4), a.Int32(5), a.UInt32(6), a.UInt32(7), a.ViewOrNull(8));
        });

        // Programs and shaders
        Define("attachShader", 2, static (gl, in a) => gl.AttachShader(a.Object<WebGLProgram>(0), a.Object<WebGLShader>(1)));
        Define("bindAttribLocation", 3, static (gl, in a) => gl.BindAttribLocation(a.Object<WebGLProgram>(0), a.UInt32(1), a.String(2)));
        Define("compileShader", 1, static (gl, in a) => gl.CompileShader(a.Object<WebGLShader>(0)));
        Define("createProgram", 0, (gl, in a) => ToJs(gl.CreateProgram()));
        Define("createShader", 1, (gl, in a) => ToJs(gl.CreateShader(a.UInt32(0))));
        Define("deleteProgram", 1, static (gl, in a) => gl.DeleteProgram(a.ObjectOrNull<WebGLProgram>(0)));
        Define("deleteShader", 1, static (gl, in a) => gl.DeleteShader(a.ObjectOrNull<WebGLShader>(0)));
        Define("detachShader", 2, static (gl, in a) => gl.DetachShader(a.Object<WebGLProgram>(0), a.Object<WebGLShader>(1)));
        Define("getAttachedShaders", 1, (gl, in a) =>
            gl.GetAttachedShaders(a.Object<WebGLProgram>(0)) is { } shaders ? _realm.NewArray([.. shaders.Select(ToJs)]) : JsValue.Null);
        Define("getProgramInfoLog", 1, static (gl, in a) => JsValue.String(gl.GetProgramInfoLog(a.Object<WebGLProgram>(0))));
        Define("getProgramParameter", 2, (gl, in a) => ToJs(gl.GetProgramParameter(a.Object<WebGLProgram>(0), a.UInt32(1))));
        Define("getShaderInfoLog", 1, static (gl, in a) => JsValue.String(gl.GetShaderInfoLog(a.Object<WebGLShader>(0))));
        Define("getShaderParameter", 2, (gl, in a) => ToJs(gl.GetShaderParameter(a.Object<WebGLShader>(0), a.UInt32(1))));
        Define("getShaderPrecisionFormat", 2, (gl, in a) => ToJs(gl.GetShaderPrecisionFormat(a.UInt32(0), a.UInt32(1))));
        Define("getShaderSource", 1, static (gl, in a) => JsValue.String(gl.GetShaderSource(a.Object<WebGLShader>(0))));
        Define("isProgram", 1, static (gl, in a) => JsValue.Boolean(gl.IsProgram(a.ObjectOrNull<WebGLProgram>(0))));
        Define("isShader", 1, static (gl, in a) => JsValue.Boolean(gl.IsShader(a.ObjectOrNull<WebGLShader>(0))));
        Define("linkProgram", 1, static (gl, in a) => gl.LinkProgram(a.Object<WebGLProgram>(0)));
        Define("shaderSource", 2, static (gl, in a) => gl.ShaderSource(a.Object<WebGLShader>(0), a.String(1)));
        Define("useProgram", 1, static (gl, in a) => gl.UseProgram(a.ObjectOrNull<WebGLProgram>(0)));
        Define("validateProgram", 1, static (gl, in a) => gl.ValidateProgram(a.Object<WebGLProgram>(0)));

        // Uniforms and attributes
        Define("disableVertexAttribArray", 1, static (gl, in a) => gl.DisableVertexAttribArray(a.UInt32(0)));
        Define("enableVertexAttribArray", 1, static (gl, in a) => gl.EnableVertexAttribArray(a.UInt32(0)));
        Define("getActiveAttrib", 2, (gl, in a) => ToJs(gl.GetActiveAttrib(a.Object<WebGLProgram>(0), a.UInt32(1))));
        Define("getActiveUniform", 2, (gl, in a) => ToJs(gl.GetActiveUniform(a.Object<WebGLProgram>(0), a.UInt32(1))));
        Define("getAttribLocation", 2, static (gl, in a) => JsValue.Number(gl.GetAttribLocation(a.Object<WebGLProgram>(0), a.String(1))));
        Define("getUniform", 2, (gl, in a) => ToJs(gl.GetUniform(a.Object<WebGLProgram>(0), a.Object<WebGLUniformLocation>(1))));
        Define("getUniformLocation", 2, (gl, in a) => ToJs(gl.GetUniformLocation(a.Object<WebGLProgram>(0), a.String(1))));
        Define("getVertexAttrib", 2, (gl, in a) => ToJs(gl.GetVertexAttrib(a.UInt32(0), a.UInt32(1))));
        Define("getVertexAttribOffset", 2, static (gl, in a) => JsValue.Number(gl.GetVertexAttribOffset(a.UInt32(0), a.UInt32(1))));
        Define("uniform1f", 2, static (gl, in a) => gl.Uniform1f(a.ObjectOrNull<WebGLUniformLocation>(0), a.Single(1)));
        Define("uniform2f", 3, static (gl, in a) => gl.Uniform2f(a.ObjectOrNull<WebGLUniformLocation>(0), a.Single(1), a.Single(2)));
        Define("uniform3f", 4, static (gl, in a) => gl.Uniform3f(a.ObjectOrNull<WebGLUniformLocation>(0), a.Single(1), a.Single(2), a.Single(3)));
        Define("uniform4f", 5, static (gl, in a) =>
            gl.Uniform4f(a.ObjectOrNull<WebGLUniformLocation>(0), a.Single(1), a.Single(2), a.Single(3), a.Single(4)));
        Define("uniform1i", 2, static (gl, in a) => gl.Uniform1i(a.ObjectOrNull<WebGLUniformLocation>(0), a.Int32(1)));
        Define("uniform2i", 3, static (gl, in a) => gl.Uniform2i(a.ObjectOrNull<WebGLUniformLocation>(0), a.Int32(1), a.Int32(2)));
        Define("uniform3i", 4, static (gl, in a) => gl.Uniform3i(a.ObjectOrNull<WebGLUniformLocation>(0), a.Int32(1), a.Int32(2), a.Int32(3)));
        Define("uniform4i", 5, static (gl, in a) =>
            gl.Uniform4i(a.ObjectOrNull<WebGLUniformLocation>(0), a.Int32(1), a.Int32(2), a.Int32(3), a.Int32(4)));
        Define("uniform1fv", 2, static (gl, in a) => gl.Uniform1fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Floats(1)));
        Define("uniform2fv", 2, static (gl, in a) => gl.Uniform2fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Floats(1)));
        Define("uniform3fv", 2, static (gl, in a) => gl.Uniform3fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Floats(1)));
        Define("uniform4fv", 2, static (gl, in a) => gl.Uniform4fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Floats(1)));
        Define("uniform1iv", 2, static (gl, in a) => gl.Uniform1iv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Integers(1)));
        Define("uniform2iv", 2, static (gl, in a) => gl.Uniform2iv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Integers(1)));
        Define("uniform3iv", 2, static (gl, in a) => gl.Uniform3iv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Integers(1)));
        Define("uniform4iv", 2, static (gl, in a) => gl.Uniform4iv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Integers(1)));
        Define("uniformMatrix2fv", 3, static (gl, in a) => gl.UniformMatrix2fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Boolean(1), a.Floats(2)));
        Define("uniformMatrix3fv", 3, static (gl, in a) => gl.UniformMatrix3fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Boolean(1), a.Floats(2)));
        Define("uniformMatrix4fv", 3, static (gl, in a) => gl.UniformMatrix4fv(a.ObjectOrNull<WebGLUniformLocation>(0), a.Boolean(1), a.Floats(2)));
        Define("vertexAttrib1f", 2, static (gl, in a) => gl.VertexAttrib1f(a.UInt32(0), a.Single(1)));
        Define("vertexAttrib2f", 3, static (gl, in a) => gl.VertexAttrib2f(a.UInt32(0), a.Single(1), a.Single(2)));
        Define("vertexAttrib3f", 4, static (gl, in a) => gl.VertexAttrib3f(a.UInt32(0), a.Single(1), a.Single(2), a.Single(3)));
        Define("vertexAttrib4f", 5, static (gl, in a) => gl.VertexAttrib4f(a.UInt32(0), a.Single(1), a.Single(2), a.Single(3), a.Single(4)));
        Define("vertexAttrib1fv", 2, static (gl, in a) => gl.VertexAttrib1fv(a.UInt32(0), a.Floats(1)));
        Define("vertexAttrib2fv", 2, static (gl, in a) => gl.VertexAttrib2fv(a.UInt32(0), a.Floats(1)));
        Define("vertexAttrib3fv", 2, static (gl, in a) => gl.VertexAttrib3fv(a.UInt32(0), a.Floats(1)));
        Define("vertexAttrib4fv", 2, static (gl, in a) => gl.VertexAttrib4fv(a.UInt32(0), a.Floats(1)));
        Define("vertexAttribPointer", 6, static (gl, in a) =>
            gl.VertexAttribPointer(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Boolean(3), a.Int32(4), a.Int64(5)));

        // Drawing and reading
        Define("clear", 1, static (gl, in a) => gl.Clear(a.UInt32(0)));
        Define("drawArrays", 3, static (gl, in a) => gl.DrawArrays(a.UInt32(0), a.Int32(1), a.Int32(2)));
        Define("drawElements", 4, static (gl, in a) => gl.DrawElements(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Int64(3)));
        Define("finish", 0, static (gl, in a) => gl.Finish());
        Define("flush", 0, static (gl, in a) => gl.Flush());
        Define("readPixels", 7, static (gl, in a) =>
            gl.ReadPixels(a.Int32(0), a.Int32(1), a.Int32(2), a.Int32(3), a.UInt32(4), a.UInt32(5), a.ViewOrNull(6)));
    }

    private void Define(string name, int required, Command body) => Define(name, required, (gl, in a) =>
    {
        body(gl, a);
        return JsValue.Undefined;
    });

    private void Define(string name, int required, Operation body) =>
        DefineMethod<WebGLContext>(PrototypeOf(typeof(WebGLContext)), "WebGLRenderingContext", name, required, (gl, in a) => body(gl, a));

    /// <summary>
    /// There are two operations with this name. The second argument decides: <c>null</c> and buffers belong
    /// to the one with data, and everything else is a size.
    /// </summary>
    private static void BufferData(WebGLContext gl, in WebGLArguments a)
    {
        uint target = a.UInt32(0);
        if (!a.IsNull(1) && !a.IsMemory(1))
        {
            gl.BufferData(target, a.Int64(1), a.UInt32(2));
            return;
        }

        uint usage = a.UInt32(2);
        gl.BufferData(target, a.IsNull(1) ? null : a.Memory(1), usage);
    }

    /// <summary>
    /// Two operations have a second version, whose texels come from an image, a video or a canvas. The number of
    /// arguments decides.
    /// </summary>
    /// <param name="withImage">How many arguments that version has.</param>
    private static void CheckSource(in WebGLArguments a, int withImage)
    {
        if (a.Count == withImage)
            throw a.NoOverload("Images, videos and canvases cannot become textures yet.");
        if (a.Count < 9)
            throw a.NoOverload("Overload resolution failed.");
    }

    /// <summary>What a method does, for one kind of receiver.</summary>
    private delegate JsValue Method<in T>(T it, in WebGLArguments a);

    /// <param name="owner">The name of the interface, for messages.</param>
    private void DefineMethod<T>(JsValue prototype, string owner, string name, int required, Method<T> body) where T : class
    {
        JsValue method = _realm.NewMethod(name, (in call) =>
        {
            T it = Receiver<T>(call);
            if (call.Length < required)
            {
                throw call.Realm.Error(JsErrorKind.TypeError,
                    $"Failed to execute '{name}' on '{owner}': {required} argument{(required == 1 ? "" : "s")} required, but only {call.Length} present.");
            }

            using WebGLTurn turn = WebGLTurn.Enter();
            return body(it, new WebGLArguments(this, call, name, owner));
        }, required);
        _realm.DefineValue(prototype, name, method);
    }
}
