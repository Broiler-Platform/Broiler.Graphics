using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Broiler.Graphics.WebGL.JSeal.Generator;

// The tests use this file, too, and there is a namespace Broiler.Regex.
using Regex = System.Text.RegularExpressions.Regex;

/// <summary>A type of Web IDL.</summary>
/// <param name="Name">
/// For example <c>unsigned long</c> or <c>WebGLBuffer</c>. A name that stands for a union is not resolved.
/// </param>
/// <param name="IsNullable">Whether <c>null</c> is a value of it.</param>
/// <param name="Element">The type of the elements, if it is a <c>sequence</c>.</param>
internal sealed record IdlType(string Name, bool IsNullable = false, IdlType? Element = null)
{
    public override string ToString() => $"{Name}{(Element is null ? "" : $"<{Element}>")}{(IsNullable ? "?" : "")}";
}

/// <param name="Default">What counts if the page leaves it out, or null if it has to be there.</param>
internal sealed record IdlArgument(IdlType Type, string Name, string? Default)
{
    public bool IsOptional => Default is not null;
}

/// <summary>What an interface has: constants, attributes, operations and sometimes a constructor.</summary>
internal abstract record IdlMember(string Name);

internal sealed record IdlConstant(string Name, long Value) : IdlMember(Name);

internal sealed record IdlAttribute(string Name, IdlType Type, bool IsReadOnly) : IdlMember(Name);

internal sealed record IdlOperation(string Name, IdlType Result, IReadOnlyList<IdlArgument> Arguments) : IdlMember(Name)
{
    /// <summary>How many arguments there have to be.</summary>
    public int Required => Arguments.Count(argument => !argument.IsOptional);
}

internal sealed record IdlConstructor(IReadOnlyList<IdlArgument> Arguments) : IdlMember("constructor");

/// <summary>Members that belong together. An interface can have several such parts, and several interfaces the same one.</summary>
internal sealed record IdlPart(string Name, IReadOnlyList<IdlMember> Members)
{
    public IEnumerable<IdlConstant> Constants => Members.OfType<IdlConstant>();

    public IEnumerable<IdlAttribute> Attributes => Members.OfType<IdlAttribute>();

    /// <summary>The operations. Those with the same name belong together.</summary>
    public IEnumerable<IGrouping<string, IdlOperation>> Operations => Members.OfType<IdlOperation>().GroupBy(operation => operation.Name);
}

/// <param name="Parent">The interface that it inherits from, or null.</param>
/// <param name="HasObject">Whether the global object has a name for it. The interfaces of extensions have none.</param>
/// <param name="Own">The members that only this interface has.</param>
/// <param name="Mixins">The parts that it includes.</param>
internal sealed record IdlInterface(string Name, string? Parent, bool HasObject, IdlPart Own, IReadOnlyList<IdlPart> Mixins)
{
    public bool HasMembers => Own.Members.Count > 0 || Mixins.Count > 0;

    /// <summary>All members together.</summary>
    public IdlPart Everything => new(Name, [.. Own.Members, .. Mixins.SelectMany(mixin => mixin.Members)]);
}

/// <param name="Default">The default in C#, such as <c>true</c>, or a text in quotation marks.</param>
internal sealed record IdlDictionaryMember(IdlType Type, string Name, string Default);

internal sealed record IdlDictionary(string Name, string? Parent, IReadOnlyList<IdlDictionaryMember> Members);

internal sealed record IdlEnumeration(string Name, IReadOnlyList<string> Values);

/// <summary>
/// Reads the part of Web IDL that the definitions of WebGL use. Whatever else it finds is an error, so nothing gets
/// lost without a word.
/// </summary>
internal sealed partial class WebIdl
{
    private readonly Dictionary<string, IdlType> _typedefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IdlPart> _mixins = new(StringComparer.Ordinal);
    private readonly List<IdlInterface> _interfaces = [];
    private string[] _tokens = [];
    private int _next;

    public IReadOnlyList<IdlInterface> Interfaces => _interfaces;

    public List<IdlDictionary> Dictionaries { get; } = [];

    public List<IdlEnumeration> Enumerations { get; } = [];

    /// <param name="files">The texts of the files. What is in one of them is known in those behind it.</param>
    public static WebIdl Read(params ReadOnlySpan<string> files)
    {
        var idl = new WebIdl();
        foreach (string file in files)
            idl.ReadFile(file);
        return idl;
    }

    private void ReadFile(string text)
    {
        _tokens = [.. Token().Matches(text).Select(match => match.Value).Where(token => !char.IsWhiteSpace(token[0]) && !token.StartsWith("//", StringComparison.Ordinal) && !token.StartsWith("/*", StringComparison.Ordinal))];
        _next = 0;
        while (_next < _tokens.Length)
            ReadDefinition();
    }

    [GeneratedRegex("""//[^\n]*|/\*.*?\*/|\s+|0[xX][0-9A-Fa-f]+|-?[0-9]+|"[^"]*"|[A-Za-z_][A-Za-z0-9_]*|.""", RegexOptions.Singleline)]
    private static partial Regex Token();

    private void ReadDefinition()
    {
        IReadOnlyList<string> attributes = ReadExtendedAttributes();
        switch (Take())
        {
            case "typedef":
                IdlType type = ReadType();
                _typedefs.Add(Take(), type);
                break;
            case "enum":
                string enumeration = Take();
                Expect("{");
                var values = new List<string>();
                do
                    values.Add(Take().Trim('"'));
                while (Skip(","));
                Expect("}");
                Enumerations.Add(new IdlEnumeration(enumeration, values));
                break;
            case "dictionary":
                Dictionaries.Add(ReadDictionary());
                break;
            case "interface" when Skip("mixin"):
                string mixin = Take();
                _mixins.Add(mixin, new IdlPart(mixin, ReadMembers()));
                break;
            case "interface":
                string name = Take();
                string? parent = Skip(":") ? Take() : null;
                _interfaces.Add(new IdlInterface(name, parent, !attributes.Contains("LegacyNoInterfaceObject"), new IdlPart(name, ReadMembers()), new List<IdlPart>()));
                break;
            case var target when Skip("includes"):
                ((List<IdlPart>)_interfaces.Single(it => it.Name == target).Mixins).Add(_mixins[Take()]);
                break;
            case var other:
                throw Unexpected(other);
        }

        Expect(";");
    }

    private IdlDictionary ReadDictionary()
    {
        string name = Take();
        string? parent = Skip(":") ? Take() : null;
        var members = new List<IdlDictionaryMember>();
        Expect("{");
        while (!Skip("}"))
        {
            IdlType type = ReadType();
            string member = Take();
            Expect("=");
            members.Add(new IdlDictionaryMember(type, member, Take()));
            Expect(";");
        }

        return new IdlDictionary(name, parent, members);
    }

    private List<IdlMember> ReadMembers()
    {
        var members = new List<IdlMember>();
        Expect("{");
        while (!Skip("}"))
        {
            ReadExtendedAttributes();
            members.Add(ReadMember());
            Expect(";");
        }

        return members;
    }

    private IdlMember ReadMember()
    {
        if (Skip("const"))
        {
            ReadType();
            string constant = Take();
            Expect("=");
            string value = Take();
            bool isHexadecimal = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            return new IdlConstant(constant, isHexadecimal
                ? uint.Parse(value.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
                : long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        }

        if (Skip("constructor"))
            return new IdlConstructor(ReadArguments());

        bool isReadOnly = Skip("readonly");
        if (Skip("attribute"))
        {
            IdlType attribute = ReadType();
            return new IdlAttribute(Take(), attribute, isReadOnly);
        }

        IdlType result = ReadType();
        return new IdlOperation(Take(), result, ReadArguments());
    }

    private List<IdlArgument> ReadArguments()
    {
        var arguments = new List<IdlArgument>();
        Expect("(");
        if (Skip(")"))
            return arguments;

        do
        {
            bool isOptional = Skip("optional");
            IdlType type = ReadType();
            string name = Take();
            string text = "";
            if (Skip("="))
            {
                while (_tokens[_next] is not ("," or ")"))
                    text += Take();
            }

            arguments.Add(new IdlArgument(type, name, isOptional ? text : null));
        }
        while (Skip(","));
        Expect(")");
        return arguments;
    }

    private IdlType ReadType()
    {
        ReadExtendedAttributes();
        string name = Take();
        IdlType? element = null;
        if (name == "(")
        {
            var parts = new List<string>();
            do
                parts.Add(ReadType().ToString());
            while (Skip("or"));
            Expect(")");
            name = string.Join(" or ", parts);
        }
        else if (name == "sequence")
        {
            Expect("<");
            element = ReadType();
            Expect(">");
        }
        else
        {
            if (name is "unsigned" or "unrestricted")
                name = $"{name} {Take()}";
            if (name.EndsWith("long", StringComparison.Ordinal) && Skip("long"))
                name += " long";
        }

        bool isNullable = Skip("?");

        // The name of a union says more than its parts.
        return _typedefs.TryGetValue(name, out IdlType? known) && !known.Name.Contains(" or ", StringComparison.Ordinal)
            ? known with { IsNullable = known.IsNullable || isNullable }
            : new IdlType(name, isNullable, element);
    }

    /// <summary>The names of the attributes in square brackets, without what they are set to.</summary>
    private List<string> ReadExtendedAttributes()
    {
        var names = new List<string>();
        if (!Skip("["))
            return names;

        int depth = 0;
        bool isName = true;
        while (true)
        {
            string token = Take();
            if (token == "]")
                return names;
            if (isName)
                names.Add(token);
            depth += token switch { "(" => 1, ")" => -1, _ => 0 };
            isName = depth == 0 && token == ",";
        }
    }

    private string Take() => _next < _tokens.Length ? _tokens[_next++] : throw new GeneratorException("The definition ends too early.");

    private bool Skip(string token)
    {
        if (_next >= _tokens.Length || _tokens[_next] != token)
            return false;

        _next++;
        return true;
    }

    private void Expect(string token)
    {
        string found = Take();
        if (found != token)
            throw Unexpected(found);
    }

    private GeneratorException Unexpected(string token) =>
        new($"'{token}' is unexpected after '{string.Join(' ', _tokens[Math.Max(_next - 9, 0)..Math.Max(_next - 1, 0)])}'.");
}

/// <summary>The definitions have something that the generator cannot turn into C#.</summary>
internal sealed class GeneratorException(string message) : Exception(message);
