using Broiler.JSeal;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.JSeal;

// The objects that getExtension gives to a page. Their interfaces have no name on the global object.
public sealed partial class WebGLBinding
{
    /// <summary>The prototype for each extension that a page has asked for, by its name.</summary>
    private readonly Dictionary<string, JsValue> _extensionPrototypes = [];

    /// <summary>What the interface of array objects inherits from.</summary>
    private readonly (JsValue Constructor, JsValue Prototype) _vertexArrayParent;

    private JsValue PrototypeOf(WebGLExtension extension)
    {
        if (_extensionPrototypes.TryGetValue(extension.Name, out JsValue known))
            return known;

        JsValue prototype = _realm.NewObject();
        SetTag(prototype, extension.Name);
        _extensionPrototypes.Add(extension.Name, prototype);
        switch (extension.Name)
        {
            case "ANGLE_instanced_arrays":
                Constant("VERTEX_ATTRIB_ARRAY_DIVISOR_ANGLE", 0x88FE);
                Define("drawArraysInstancedANGLE", 4, static (gl, in a) => gl.DrawArraysInstanced(a.UInt32(0), a.Int32(1), a.Int32(2), a.Int32(3)));
                Define("drawElementsInstancedANGLE", 5, static (gl, in a) =>
                    gl.DrawElementsInstanced(a.UInt32(0), a.Int32(1), a.UInt32(2), a.Int64(3), a.Int32(4)));
                Define("vertexAttribDivisorANGLE", 2, static (gl, in a) => gl.VertexAttribDivisor(a.UInt32(0), a.UInt32(1)));
                break;
            case "EXT_blend_minmax":
                Constant("MIN_EXT", 0x8007);
                Constant("MAX_EXT", 0x8008);
                break;
            case "EXT_texture_filter_anisotropic":
                Constant("TEXTURE_MAX_ANISOTROPY_EXT", 0x84FE);
                Constant("MAX_TEXTURE_MAX_ANISOTROPY_EXT", 0x84FF);
                break;
            case "OES_standard_derivatives":
                Constant("FRAGMENT_SHADER_DERIVATIVE_HINT_OES", 0x8B8B);
                break;
            case "OES_texture_half_float":
                Constant("HALF_FLOAT_OES", 0x8D61);
                break;
            case "OES_vertex_array_object":
                if (!_prototypes.ContainsKey(typeof(WebGLVertexArray)))
                    _prototypes.Add(typeof(WebGLVertexArray), NewVertexArrayPrototype());
                Constant("VERTEX_ARRAY_BINDING_OES", 0x85B5);
                Create("createVertexArrayOES", (gl, in a) => ToJs(gl.CreateVertexArray()));
                Define("deleteVertexArrayOES", 1, static (gl, in a) => gl.DeleteVertexArray(a.ObjectOrNull<WebGLVertexArray>(0)));
                Ask("isVertexArrayOES", 1, static (gl, in a) => JsValue.Boolean(gl.IsVertexArray(a.ObjectOrNull<WebGLVertexArray>(0))), JsValue.False);
                Define("bindVertexArrayOES", 1, static (gl, in a) => gl.BindVertexArray(a.ObjectOrNull<WebGLVertexArray>(0)));
                break;
            case "WEBGL_compressed_texture_s3tc":
                Constant("COMPRESSED_RGB_S3TC_DXT1_EXT", 0x83F0);
                Constant("COMPRESSED_RGBA_S3TC_DXT1_EXT", 0x83F1);
                Constant("COMPRESSED_RGBA_S3TC_DXT3_EXT", 0x83F2);
                Constant("COMPRESSED_RGBA_S3TC_DXT5_EXT", 0x83F3);
                break;
            case "WEBGL_debug_shaders":
                Ask("getTranslatedShaderSource", 1, static (gl, in a) => JsValue.String(gl.GetTranslatedShaderSource(a.Object<WebGLShader>(0))), JsValue.String(""));
                break;
            case "WEBGL_depth_texture":
                Constant("UNSIGNED_INT_24_8_WEBGL", 0x84FA);
                break;
            case "WEBGL_draw_buffers":
                for (uint i = 0; i < 16; i++)
                    Constant($"COLOR_ATTACHMENT{i}_WEBGL", 0x8CE0 + i);
                for (uint i = 0; i < 16; i++)
                    Constant($"DRAW_BUFFER{i}_WEBGL", 0x8825 + i);
                Constant("MAX_COLOR_ATTACHMENTS_WEBGL", 0x8CDF);
                Constant("MAX_DRAW_BUFFERS_WEBGL", 0x8824);
                Define("drawBuffersWEBGL", 1, static (gl, in a) => gl.DrawBuffers(a.Enums(0)));
                break;
            case "WEBGL_lose_context":
                Define("loseContext", 0, static (gl, in a) => gl.LoseContext());
                Define("restoreContext", 0, static (gl, in a) => gl.RestoreContext());
                break;
        }

        return prototype;

        void Constant(string name, uint value) => _realm.DefineValue(prototype, name, JsValue.Number(value), JsPropertyFlags.Enumerable);

        void Define(string name, int required, Command body) => Ask(name, required, (gl, in a) =>
        {
            body(gl, a);
            return JsValue.Undefined;
        }, JsValue.Undefined);

        // What creates something always answers with an object. It is of no use if the context is lost.
        void Create(string name, Operation body) => DefineMethod<WebGLExtension>(prototype, extension.Name, name, 0, (it, in a) =>
            it.Name != extension.Name ? throw a.NoOverload("Illegal invocation") : body(it.Context, a));

        // An object from before the context was lost does nothing any more. A page can have asked for another one.
        void Ask(string name, int required, Operation body, JsValue otherwise) => DefineMethod<WebGLExtension>(prototype, extension.Name, name, required, (it, in a) =>
            it.Name != extension.Name ? throw a.NoOverload("Illegal invocation") : it.IsLost ? otherwise : body(it.Context, a));
    }

    private JsValue NewVertexArrayPrototype()
    {
        JsValue prototype = _realm.NewObject();
        _realm.SetPrototype(prototype, _vertexArrayParent.Prototype);
        SetTag(prototype, "WebGLVertexArrayObjectOES");
        return prototype;
    }
}
