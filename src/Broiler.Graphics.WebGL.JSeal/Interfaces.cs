using Broiler.JSeal;
using System;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>Converts the arguments of an operation, calls the core and converts its answer.</summary>
/// <param name="it">The object that has the operation.</param>
/// <param name="a">The arguments.</param>
internal delegate JsValue Operation<in T>(T it, in WebGLArguments a);

/// <summary>An operation that answers nothing, or the setter of an attribute.</summary>
internal delegate void Command<in T>(T it, in WebGLArguments a);

/// <summary>Reads an attribute.</summary>
internal delegate JsValue Getter<in T>(T it, WebGLBinding binding);

/// <summary>Puts members on an interface object and its prototype.</summary>
internal delegate void DefineMembers(WebGLBinding binding, JsValue constructor, JsValue prototype);

/// <summary>An interface as the definition has it. A realm gets it when somebody asks for it.</summary>
/// <param name="Name">What scripts call it.</param>
/// <param name="Parent">The interface that it inherits from, or null.</param>
/// <param name="Type">What it stands for in the core. The objects of extensions all have the same type, and null here.</param>
/// <param name="HasObject">Whether scripts find it on the global object.</param>
/// <param name="Define">Puts the members there, or null if it has none.</param>
internal sealed record InterfaceDefinition(string Name, string? Parent, Type? Type, bool HasObject, DefineMembers? Define);

/// <summary>Puts the members of an interface where Web IDL wants them.</summary>
/// <typeparam name="T">The type of the core behind it.</typeparam>
internal readonly struct InterfaceBuilder<T>(WebGLBinding binding, string name, JsValue constructor, JsValue prototype) where T : class
{
    public void Constants((string Name, long Value)[] constants)
    {
        binding.DefineConstants(constructor, constants);
        binding.DefineConstants(prototype, constants);
    }

    public void Attribute(string attribute, Getter<T> read, Command<T>? write = null) => binding.DefineAttribute(prototype, name, attribute, read, write);

    public void Operation(string operation, int required, Operation<T> body) => binding.DefineOperation(prototype, name, operation, required, body);

    public void Command(string operation, int required, Command<T> body) => Operation(operation, required, (it, in a) =>
    {
        body(it, a);
        return JsValue.Undefined;
    });
}

/// <summary>
/// The same for the object of an extension. Its operations are those of the context. If the context was lost since the
/// page has asked for the extension, they do nothing any more, because the page can have asked for another object.
/// </summary>
internal readonly struct ExtensionBuilder(WebGLBinding binding, string name, JsValue prototype)
{
    private readonly string _name = name;

    public void Constants((string Name, long Value)[] constants) => binding.DefineConstants(prototype, constants);

    /// <param name="otherwise">The answer after the context was lost.</param>
    public void Operation(string operation, int required, JsValue otherwise, Operation<WebGLContext> body)
    {
        string own = _name;
        binding.DefineOperation<WebGLExtension>(prototype, _name, operation, required, (it, in a) => IsOwn(it, own, a) && it.IsLost ? otherwise : body(it.Context, a));
    }

    public void Command(string operation, int required, Command<WebGLContext> body) => Operation(operation, required, JsValue.Undefined, (gl, in a) =>
    {
        body(gl, a);
        return JsValue.Undefined;
    });

    /// <summary>
    /// What always answers with an object, also after the context was lost: something that is of no use then, or an empty list.
    /// </summary>
    public void Creation(string operation, int required, Operation<WebGLContext> body)
    {
        string own = _name;
        binding.DefineOperation<WebGLExtension>(prototype, _name, operation, required, (it, in a) =>
        {
            IsOwn(it, own, a);
            return body(it.Context, a);
        });
    }

    /// <summary>The core has one type for all extensions. But a page cannot use an operation of one with another.</summary>
    private static bool IsOwn(WebGLExtension extension, string name, in WebGLArguments a) => extension.Name == name ? true : throw a.IllegalInvocation();
}
