using Broiler.JSeal;

namespace Broiler.Graphics.WebGL.JSeal;

// The attributes and operations of WebGLRenderingContext.
public sealed partial class WebGLBinding
{
    /// <summary>Converts the arguments, calls the core and converts its answer.</summary>
    private delegate JsValue Operation(WebGLContext gl, in WebGLArguments a);

    /// <summary>An operation that answers nothing.</summary>
    private delegate void Command(WebGLContext gl, in WebGLArguments a);

    private void DefineOperations()
    {
        DefineAttribute("drawingBufferWidth", static gl => JsValue.Number(gl.DrawingBufferWidth));
        DefineAttribute("drawingBufferHeight", static gl => JsValue.Number(gl.DrawingBufferHeight));

        Define("getError", 0, static (gl, in a) => JsValue.Number(gl.GetError()));

        Define("createShader", 1, (gl, in a) => gl.CreateShader(a.UInt32(0)) is { } shader ? Wrap(shader, _shaderPrototype) : JsValue.Null);
        Define("shaderSource", 2, static (gl, in a) => gl.ShaderSource(a.Object<WebGLShader>(0), a.String(1)));
        Define("compileShader", 1, static (gl, in a) => gl.CompileShader(a.Object<WebGLShader>(0)));
        Define("getShaderParameter", 2, static (gl, in a) => ToJs(gl.GetShaderParameter(a.Object<WebGLShader>(0), a.UInt32(1))));
        Define("getShaderInfoLog", 1, static (gl, in a) => JsValue.String(gl.GetShaderInfoLog(a.Object<WebGLShader>(0))));

        Define("createProgram", 0, (gl, in a) => Wrap(gl.CreateProgram(), _programPrototype));
        Define("attachShader", 2, static (gl, in a) => gl.AttachShader(a.Object<WebGLProgram>(0), a.Object<WebGLShader>(1)));
        Define("linkProgram", 1, static (gl, in a) => gl.LinkProgram(a.Object<WebGLProgram>(0)));
        Define("getProgramParameter", 2, static (gl, in a) => ToJs(gl.GetProgramParameter(a.Object<WebGLProgram>(0), a.UInt32(1))));
        Define("getProgramInfoLog", 1, static (gl, in a) => JsValue.String(gl.GetProgramInfoLog(a.Object<WebGLProgram>(0))));
        Define("useProgram", 1, static (gl, in a) => gl.UseProgram(a.ObjectOrNull<WebGLProgram>(0)));

        Define("getAttribLocation", 2, static (gl, in a) => JsValue.Number(gl.GetAttribLocation(a.Object<WebGLProgram>(0), a.String(1))));
        Define("getUniformLocation", 2, (gl, in a) =>
            gl.GetUniformLocation(a.Object<WebGLProgram>(0), a.String(1)) is { } location ? Wrap(location, _locationPrototype) : JsValue.Null);
        Define("uniform4f", 5, static (gl, in a) =>
            gl.Uniform4f(a.ObjectOrNull<WebGLUniformLocation>(0), a.Single(1), a.Single(2), a.Single(3), a.Single(4)));

        Define("createBuffer", 0, (gl, in a) => Wrap(gl.CreateBuffer(), _bufferPrototype));
        Define("bindBuffer", 2, static (gl, in a) => gl.BindBuffer(a.UInt32(0), a.ObjectOrNull<WebGLBuffer>(1)));
        Define("bufferData", 3, BufferData);

        Define("enableVertexAttribArray", 1, static (gl, in a) => gl.EnableVertexAttribArray(a.UInt32(0)));
        Define("vertexAttribPointer", 6, static (gl, in a) =>
            gl.VertexAttribPointer(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Boolean(3), a.Int32(4), a.Int64(5)));

        Define("viewport", 4, static (gl, in a) => gl.Viewport(a.Int32(0), a.Int32(1), a.Int32(2), a.Int32(3)));
        Define("clearColor", 4, static (gl, in a) => gl.ClearColor(a.Single(0), a.Single(1), a.Single(2), a.Single(3)));
        Define("clear", 1, static (gl, in a) => gl.Clear(a.UInt32(0)));
        Define("drawArrays", 3, static (gl, in a) => gl.DrawArrays(a.UInt32(0), a.Int32(1), a.Int32(2)));
        Define("readPixels", 7, static (gl, in a) =>
            gl.ReadPixels(a.Int32(0), a.Int32(1), a.Int32(2), a.Int32(3), a.UInt32(4), a.UInt32(5), a.ViewOrNull(6)));
    }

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

    private void Define(string name, int required, Command body) => Define(name, required, (gl, in a) =>
    {
        body(gl, a);
        return JsValue.Undefined;
    });

    private void Define(string name, int required, Operation body)
    {
        JsValue method = _realm.NewMethod(name, (in call) =>
        {
            WebGLContext gl = Receiver(call);
            if (call.Length < required)
            {
                throw call.Realm.Error(JsErrorKind.TypeError,
                    $"Failed to execute '{name}' on 'WebGLRenderingContext': {required} argument{(required == 1 ? "" : "s")} required, but only {call.Length} present.");
            }

            using WebGLTurn turn = WebGLTurn.Enter();
            return body(gl, new WebGLArguments(this, call, name));
        }, required);
        _realm.DefineValue(_contextPrototype, name, method);
    }

    private void DefineAttribute(string name, System.Func<WebGLContext, JsValue> read) =>
        _realm.DefineAccessor(_contextPrototype, name, (in call) => read(Receiver(call)), null, ReadOnly);

    /// <summary>
    /// A page can take a method and call it on anything. Only a context will do, and not even an object that
    /// inherits from one.
    /// </summary>
    private WebGLContext Receiver(in JsCall call) =>
        TryGet(call.This, out WebGLContext? gl) ? gl : throw call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");

    private static JsValue ToJs(WebGLValue value) => value.Kind switch
    {
        WebGLValueKind.Boolean => JsValue.Boolean(value.AsBoolean),
        WebGLValueKind.Number => JsValue.Number(value.AsNumber),
        _ => JsValue.Null,
    };
}
