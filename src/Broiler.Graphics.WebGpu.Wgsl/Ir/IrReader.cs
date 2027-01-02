using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Reads what <see cref="IrWriter"/> has written. People can write such a text as well. Each instruction has a line of its own.</summary>
internal sealed class IrReader
{
    // Blocks and types can be in each other a little more often than in a right module. So the verifier can say what is wrong. But there has to be room on the stack.
    private const int MostDepth = IrModule.MostDepth + 8;

    private static readonly Dictionary<string, TextureDimension> Dimensions = Enum.GetValues<TextureDimension>().ToDictionary(IrTextureType.GetName);

    // The longer signs come first, so that none of them is taken for the beginning of another one.
    private static readonly IrOperator[] Binary = [.. Enum.GetValues<IrOperator>().Where(sign => sign >= IrOperator.Add).OrderByDescending(sign => IrWriter.GetSign(sign).Length)];

    private static readonly Dictionary<string, BuiltInFunction> Functions = Enum.GetValues<BuiltInFunction>().ToDictionary(IrWriter.GetName);

    private static readonly Dictionary<string, IrRisks> Risks = IrWriter.AllRisks.ToDictionary(IrWriter.GetName);

    private readonly string _text;
    private int _position;
    private int _depth;

    private readonly Dictionary<string, IrStructType> _structures = [];

    // Everything that has a name. Those of values are only for one function.
    private readonly Dictionary<string, IrValue> _globals = [];
    private readonly Dictionary<string, IrFunction> _functions = [];
    private readonly Dictionary<string, IrValue> _locals = [];

    // Where an instruction uses a value that comes only later. That is a mistake, but it is not for the reader to find it.
    private readonly List<(IrInstruction Instruction, int Operand, Later Value)> _open = [];

    private IrReader(string text) => _text = text;

    /// <summary>A value that the reader has not come to yet.</summary>
    private sealed class Later(string name, int position) : IrValue(IrType.None, name)
    {
        public int Position { get; } = position;
    }

    public static IrModule Read(string text) => new IrReader(text).Read();

    private IrModule Read()
    {
        SkipLines();
        ShaderStages stage = ReadWord() switch
        {
            "vertex" => ShaderStages.Vertex,
            "fragment" => ShaderStages.Fragment,
            "compute" => ShaderStages.Compute,
            _ => throw Fail("The text has to begin with a stage."),
        };
        string entry = ReadName('@');
        (uint, uint, uint) workgroup = default;
        if (TakeWord("workgroup"))
        {
            uint[] size = ReadList(ReadNumber);
            workgroup = size.Length == 3 ? (size[0], size[1], size[2]) : throw Fail("A workgroup has three dimensions.");
        }

        uint? subgroup = TakeWord("subgroup") ? ReadNumber() : null;
        IrRisks risks = IrRisks.All;
        List<ShaderValue> inputs = [], outputs = [];
        List<IrVariable> variables = [];
        for (SkipLines(); _position < _text.Length; SkipLines())
        {
            switch (ReadWord())
            {
                case "safe":
                    risks = ReadRisks();
                    break;
                case "input":
                    inputs.Add(ReadLink());
                    break;
                case "output":
                    outputs.Add(ReadLink());
                    break;
                case "struct":
                    ReadStruct();
                    break;
                case "const":
                    ReadConstant();
                    break;
                case "var":
                    variables.Add(ReadVariable());
                    break;
                case "fn":
                    ReadFunction();
                    break;
                case var word:
                    throw Fail($"Nothing begins with '{word}' here.");
            }
        }

        if (_functions.Count == 0 || _functions.Last().Key != entry)
            throw Fail($"The last function has to be {entry}.");
        return new IrModule(stage, inputs, outputs, variables, [.. _functions.Values]) { WorkgroupSize = workgroup, SubgroupSize = subgroup, Risks = risks };
    }

    /// <summary>Reads what can still go wrong in the module.</summary>
    private IrRisks ReadRisks()
    {
        if (!TakeWord("except"))
            return IrRisks.None;
        ExpectWord("for");
        return ReadList(() =>
        {
            string name = ReadWord();
            for (SkipBlanks(); _position < _text.Length && char.IsAsciiLetter(_text[_position]); SkipBlanks())
                name += $" {ReadWord()}";
            return Risks.TryGetValue(name, out IrRisks risk) ? risk : throw Fail($"Nothing that can go wrong is called '{name}'.");
        }).Aggregate((all, risk) => all | risk);
    }

    private ShaderValue ReadLink()
    {
        string? name = Take("\"") ? ReadUntil('"') : null;
        Expect(":");
        IrType type = ReadType();
        string? builtIn = TakeWord("builtin") ? ReadWord() : null;
        uint? location = null;
        if (builtIn is null)
        {
            ExpectWord("location");
            location = ReadNumber();
        }

        uint? source = TakeWord("blend_src") ? ReadNumber() : null;
        (Interpolation interpolation, Sampling sampling) = (TakeEnum<Interpolation>() ?? default, TakeEnum<Sampling>() ?? default);
        var value = new ShaderValue
        {
            Name = name,
            Scalar = (type is IrArrayType { Element: var element } ? element : type).Scalar ?? default,
            Count = type is IrScalarType ? 1 : (int)(type.PartCount ?? 0),
            BuiltIn = builtIn,
            Location = location,
            BlendSource = source,
            Interpolation = interpolation,
            Sampling = sampling,
            DepthMode = TakeEnum<DepthMode>() ?? default,
            IsInvariant = TakeWord("invariant"),
        };

        // There are only scalars, vectors, and one array.
        return IrModule.FindType(value) == type ? value : throw Fail($"A stage cannot give '{type}' to another.");
    }

    private void ReadStruct()
    {
        string name = ReadName('$')[1..];
        ExpectWord("align");
        uint alignment = ReadNumber();
        uint? size = TakeWord("size") ? ReadNumber() : null;
        Expect("{");
        var members = new List<IrMember>();
        for (SkipLines(); !Take("}"); SkipLines())
        {
            string member = ReadWord();
            Expect(":");
            IrType type = ReadType();
            ExpectWord("at");
            members.Add(new IrMember(member, type, ReadNumber()));
        }

        Add(_structures, name, new IrStructType(name, members, alignment, size));
    }

    /// <summary>Gives something a name that nothing else of its kind has.</summary>
    private void Add<T>(Dictionary<string, T> named, string name, T value)
    {
        if (!named.TryAdd(name, value))
            throw Fail($"There is another '{name}' already.");
    }

    private void ReadConstant()
    {
        string name = ReadName('#');
        Expect(":");
        IrType type = ReadType();
        Expect("=");
        Add(_globals, name, new IrCompositeConstant(type, ReadList(ReadConstantValue)));
    }

    private IrConstant ReadConstantValue() => ReadOperand() as IrConstant ?? throw Fail("This is no constant.");

    private IrVariable ReadVariable()
    {
        string name = ReadName('@');
        Expect(":");
        IrPointerType type = ReadType() as IrPointerType ?? throw Fail("The type of a variable is a pointer.");
        (uint, uint)? place = TakeWord("at") ? ReadList(ReadNumber) is [var group, var binding] ? (group, binding) : throw Fail("There has to be a group and a number in it.") : null;
        var variable = new IrVariable(type, GetHint(name), place, Take("=") ? ReadConstantValue() : null);
        Add(_globals, name, variable);
        return variable;
    }

    /// <summary>The name that a value has in the module. It has none if this is a number.</summary>
    private static string? GetHint(string name) => char.IsAsciiDigit(name[1]) ? null : name[1..];

    private void ReadFunction()
    {
        _locals.Clear();
        _open.Clear();
        string name = ReadName('@');
        Expect("(");
        IrParameter[] parameters = Take(")") ? [] : ReadList(ReadParameter);
        if (parameters.Length > 0)
            Expect(")");
        var function = new IrFunction(name[1..], parameters, Take("->") ? ReadType() : IrType.None);
        Expect("{");
        ReadBlock(function.Body);
        foreach ((IrInstruction instruction, int operand, Later later) in _open)
            instruction.ReplaceOperand(operand, _locals.GetValueOrDefault(later.Name!) ?? throw Fail($"There is no {later.Name}.", later.Position));

        Add(_functions, name, function);
    }

    private IrParameter ReadParameter()
    {
        string name = ReadName('%');
        Expect(":");
        var parameter = new IrParameter(ReadType(), GetHint(name));
        Add(_locals, name, parameter);
        return parameter;
    }

    /// <summary>Reads the instructions up to the brace at the end of a block.</summary>
    private void ReadBlock(IrBlock block)
    {
        Enter();
        for (SkipLines(); !Take("}"); SkipLines())
        {
            IrInstruction instruction;
            if (_position < _text.Length && _text[_position] == '%')
            {
                int start = _position;
                string name = ReadName('%');
                Expect(":");
                IrType type = ReadType();
                Expect("=");
                instruction = ReadInstruction(type);
                if (instruction.Type != type)
                    throw Fail($"This gives no value for {name}.", start);
                instruction.Name = GetHint(name);
                Add(_locals, name, instruction);
            }
            else
            {
                instruction = ReadInstruction(IrType.None);
            }

            for (int i = 0; i < instruction.Operands.Count; i++)
            {
                if (instruction.Operands[i] is Later later)
                    _open.Add((instruction, i, later));
            }

            block.Add(instruction);
            SkipBlanks();
            if (_position < _text.Length && _text[_position] is not ('\n' or '\r' or '}' or '/'))
                throw Fail("There has to be a new line here.");
        }

        _depth--;
    }

    private void Enter()
    {
        if (++_depth > MostDepth)
            throw Fail($"More than {MostDepth} of these are in each other.");
    }

    private IrBlock ReadBlock()
    {
        var block = new IrBlock();
        Expect("{");
        ReadBlock(block);
        return block;
    }

    /// <summary>Reads an instruction. Those with blocks can be in each other, and so this method does not have more on the stack than they need.</summary>
    private IrInstruction ReadInstruction(IrType type)
    {
        if (TakeWord("if"))
            return new IrIf(ReadOperand(), ReadBlock(), TakeWord("else") ? ReadBlock() : new IrBlock());
        if (TakeWord("loop"))
            return new IrLoop(ReadBlock(), TakeWord("continuing") ? ReadBlock() : new IrBlock());
        return TakeWord("switch") ? ReadSwitch() : ReadSimpleInstruction(type);
    }

    private IrInstruction ReadSimpleInstruction(IrType type)
    {
        if (IsAtOperand())
        {
            IrValue left = ReadOperand();
            IrOperator sign = Binary.Cast<IrOperator?>().FirstOrDefault(sign => Take(IrWriter.GetSign(sign!.Value))) ?? throw Fail("There has to be a sign here.");
            return new IrBinary(type, sign, left, ReadOperand());
        }

        switch (ReadWord())
        {
            case "negate":
                return new IrUnary(type, IrOperator.Negate, ReadOperand());
            case "not":
                return new IrUnary(type, IrOperator.Not, ReadOperand());
            case "complement":
                return new IrUnary(type, IrOperator.Complement, ReadOperand());
            case "convert":
                return new IrConvert(type, ReadOperand());
            case "bitcast":
                return new IrBitcast(type, ReadOperand());
            case "construct":
                return new IrConstruct(type, ReadOperands());
            case "extract":
                return new IrExtract(type, ReadOperand(), ReadNext(ReadNumber));
            case "swizzle":
                return new IrSwizzle(type, ReadOperand(), ReadNext(() => ReadList(() => (int)ReadNumber())));
            case "var":
                return new IrLocal(type, ReadOperand());
            case "access":
                return new IrAccess(type, ReadOperand(), ReadNext(ReadOperand));
            case "load":
                return new IrLoad(type, ReadPointer());
            case "store":
                return new IrStore(ReadPointer(), ReadNext(ReadOperand));
            case "call":
                string name = ReadName('@');
                return new IrCall(type, _functions.GetValueOrDefault(name) ?? throw Fail($"There is no {name} before this."), ReadArguments());
            case "discard":
                return new IrDiscard();
            case "break":
                return TakeWord("if") ? new IrBreakIf(ReadOperand()) : new IrBreak();
            case "continue":
                return new IrContinue();
            case "return":
                return new IrReturn(IsAtOperand() ? ReadOperands() : []);
            case "unreachable":
                return new IrUnreachable();
            case var word:
                return Functions.TryGetValue(word, out BuiltInFunction function) ? new IrBuiltInCall(type, function, ReadArguments()) : throw Fail($"There is no instruction '{word}'.");
        }
    }

    /// <summary>Reads a value with the address space in front of it to which it leads. The type of the value says this as well.</summary>
    private IrValue ReadPointer()
    {
        string space = ReadWord();
        IrValue pointer = ReadOperand();
        return pointer is Later || IrWriter.GetSpace(pointer) == space ? pointer : throw Fail($"This does not lead to '{space}'.");
    }

    private IrSwitch ReadSwitch()
    {
        IrValue selector = ReadOperand();
        var cases = new List<IrCase>();
        Expect("{");
        for (SkipLines(); TakeWord("case"); SkipLines())
            cases.Add(new IrCase(ReadList(() => Take("-") ? -(long)ReadNumber() : ReadNumber()), ReadBlock()));
        ExpectWord("default");
        IrBlock otherwise = ReadBlock();
        SkipLines();
        Expect("}");
        return new IrSwitch(selector, cases, otherwise);
    }

    private IrValue[] ReadOperands() => ReadList(ReadOperand);

    private IrValue[] ReadArguments()
    {
        Expect("(");
        if (Take(")"))
            return [];
        IrValue[] arguments = ReadOperands();
        Expect(")");
        return arguments;
    }

    private T ReadNext<T>(Func<T> read)
    {
        Expect(",");
        return read();
    }

    private T[] ReadList<T>(Func<T> read)
    {
        var items = new List<T> { read() };
        while (Take(","))
            items.Add(read());
        return [.. items];
    }

    /// <summary>Whether a value comes next, and nothing else.</summary>
    private bool IsAtOperand()
    {
        SkipBlanks();
        ReadOnlySpan<char> rest = _text.AsSpan(_position);
        if (rest.IsEmpty)
            return false;
        if (rest[0] is '%' or '@' or '#' || char.IsAsciiDigit(rest[0]) || (rest[0] == '-' && rest.Length > 1 && (char.IsAsciiDigit(rest[1]) || rest[1] == 'i')))
            return true;
        int length = 0;
        while (length < rest.Length && char.IsAsciiLetterOrDigit(rest[length]))
            length++;
        return rest[..length] is "true" or "false" or "zero" or "vec2" or "vec3" or "vec4" or "nanf" or "nanh" or "infinityf" or "infinityh";
    }

    private IrValue ReadOperand()
    {
        if (!IsAtOperand())
            throw Fail("There has to be a value here.");
        int start = _position;
        char first = _text[_position];
        if (first is '%' or '@' or '#')
        {
            string name = ReadName(first);
            return first == '%' ? _locals.GetValueOrDefault(name) ?? new Later(name, start) : _globals.GetValueOrDefault(name) ?? throw Fail($"There is no {name} before this.");
        }

        if (TakeWord("zero"))
        {
            Expect("<");
            IrType type = ReadType();
            Expect(">");
            return new IrZeroConstant(type);
        }

        if (first == 'v')
        {
            IrType type = ReadType();
            Expect("(");
            var vector = new IrCompositeConstant(type, ReadList(ReadConstantValue));
            Expect(")");
            return vector;
        }

        // A sign is in front of the number, or of its exponent.
        do
            _position++;
        while (_position < _text.Length && (char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '.' || (_text[_position] is '-' or '+' && _text[_position - 1] == 'e')));
        return ReadScalar(_text[start.._position]);
    }

    private IrScalarConstant ReadScalar(string text)
    {
        if (text is "true" or "false")
            return new IrScalarConstant(ShaderScalar.Bool, text == "true" ? 1u : 0);
        string number = text[..^1];
        switch (text[^1])
        {
            case 'i' when int.TryParse(number, CultureInfo.InvariantCulture, out int value):
                return new IrScalarConstant(ShaderScalar.I32, (uint)value);
            case 'u' when uint.TryParse(number, CultureInfo.InvariantCulture, out uint value):
                return new IrScalarConstant(ShaderScalar.U32, value);
            case 'f' when float.TryParse(number, CultureInfo.InvariantCulture, out float value):
                return new IrScalarConstant(ShaderScalar.F32, BitConverter.SingleToUInt32Bits(value));
            case 'h' when float.TryParse(number, CultureInfo.InvariantCulture, out float value):
                return new IrScalarConstant(ShaderScalar.F16, BitConverter.HalfToUInt16Bits((Half)value));
            default:
                throw Fail($"'{text}' is no number with a letter for its type.");
        }
    }

    private IrType ReadType()
    {
        Enter();
        IrType type = ReadTypeHere();
        _depth--;
        return type;
    }

    private IrType ReadTypeHere()
    {
        SkipBlanks();
        if (_position < _text.Length && _text[_position] == '$')
        {
            string name = ReadName('$')[1..];
            return _structures.GetValueOrDefault(name) ?? throw Fail($"There is no ${name} before this.");
        }

        string word = ReadWord();
        switch (word)
        {
            case "array":
                Expect("<");
                IrType element = ReadType();
                uint? count = Take(",") ? ReadNumber() : null;
                Expect(">");
                return new IrArrayType(element, count);
            case "atomic":
                return new IrAtomicType(ReadTemplate(ReadType));
            case "buffer":
                return new IrBufferType(Take("<") ? ReadLast(ReadNumber) : null);
            case "ptr":
                return ReadTemplate(() => new IrPointerType(ReadEnum<AddressSpace>(), ReadNext(ReadType), ReadNext(ReadAccess)));
            case "sampler" or "sampler_comparison":
                return new IrSamplerType(word != "sampler");
            case ['v', 'e', 'c', var size]:
                return new IrVectorType(size - '0', ReadTemplate(ReadEnum<ShaderScalar>));
            case ['m', 'a', 't', var columns, 'x', var rows]:
                return new IrMatrixType(columns - '0', rows - '0', ReadTemplate(ReadEnum<ShaderScalar>));
        }

        if (word.StartsWith("texture_", StringComparison.Ordinal))
            return ReadTexture(word["texture_".Length..]);
        return new IrScalarType(FindEnum<ShaderScalar>(word) ?? throw Fail($"There is no type '{word}'."));
    }

    private IrType ReadTexture(string name)
    {
        bool isStorage = Cut("storage_"), isDepth = Cut("depth_"), isMultisampled = Cut("multisampled_");
        if (!Dimensions.TryGetValue(name, out TextureDimension dimension))
            throw Fail("There is no such texture.");
        if (isStorage)
            return ReadTemplate(() => new IrStorageTextureType(dimension, ReadWord(), ReadNext(ReadAccess)));
        return new IrTextureType(dimension, isDepth ? ShaderScalar.F32 : ReadTemplate(ReadEnum<ShaderScalar>), isDepth, isMultisampled);

        bool Cut(string start)
        {
            if (!name.StartsWith(start, StringComparison.Ordinal))
                return false;
            name = name[start.Length..];
            return true;
        }
    }

    private T ReadTemplate<T>(Func<T> read)
    {
        Expect("<");
        return ReadLast(read);
    }

    private T ReadLast<T>(Func<T> read)
    {
        T item = read();
        Expect(">");
        return item;
    }

    private Access ReadAccess() => ReadWord() switch
    {
        "read" => Access.Read,
        "write" => Access.Write,
        "read_write" => Access.ReadWrite,
        var word => throw Fail($"There is no access mode '{word}'."),
    };

    private T ReadEnum<T>()
        where T : struct, Enum => ReadWord() is var word && FindEnum<T>(word) is { } value ? value : throw Fail($"'{word}' is not known here.");

    /// <summary>Takes the next word if it is the name of one of these.</summary>
    private T? TakeEnum<T>()
        where T : struct, Enum
    {
        int start = _position;
        SkipBlanks();
        if (_position < _text.Length && char.IsAsciiLetter(_text[_position]) && FindEnum<T>(ReadWord()) is { } value)
            return value;
        _position = start;
        return null;
    }

    private static T? FindEnum<T>(string word)
        where T : struct, Enum => Enum.TryParse(word, ignoreCase: true, out T value) && $"{value}".Equals(word, StringComparison.OrdinalIgnoreCase) ? value : null;

    private uint ReadNumber() => uint.TryParse(ReadWord(), CultureInfo.InvariantCulture, out uint number) ? number : throw Fail("There has to be a whole number here.");

    /// <summary>Reads a name with the sign in front of it.</summary>
    private string ReadName(char sign)
    {
        Expect($"{sign}");
        return sign + ReadWord();
    }

    /// <summary>Reads letters, digits and underlines. Names can have any letters in them that WGSL allows.</summary>
    private string ReadWord()
    {
        SkipBlanks();
        int start = _position;
        while (_position < _text.Length && (_text[_position] >= 0x80 || char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '_'))
            _position++;
        return _position > start ? _text[start.._position] : throw Fail("There has to be a word here.");
    }

    private string ReadUntil(char end)
    {
        int start = _position, length = _text.AsSpan(start).IndexOf(end);
        if (length < 0)
            throw Fail($"There is no {end} at the end of this.");
        _position += length + 1;
        return _text.Substring(start, length);
    }

    private bool TakeWord(string word)
    {
        int start = _position;
        SkipBlanks();
        if (_position < _text.Length && char.IsAsciiLetter(_text[_position]) && ReadWord() == word)
            return true;
        _position = start;
        return false;
    }

    private void ExpectWord(string word)
    {
        if (!TakeWord(word))
            throw Fail($"There has to be '{word}' here.");
    }

    private bool Take(string sign)
    {
        SkipBlanks();
        if (!_text.AsSpan(_position).StartsWith(sign, StringComparison.Ordinal))
            return false;
        _position += sign.Length;
        return true;
    }

    private void Expect(string sign)
    {
        if (!Take(sign))
            throw Fail($"There has to be '{sign}' here.");
    }

    private void SkipBlanks()
    {
        while (_position < _text.Length && _text[_position] is ' ' or '\t')
            _position++;
    }

    /// <summary>Goes to the next line that has something in it. What is behind two slashes does not count.</summary>
    private void SkipLines()
    {
        while (_position < _text.Length)
        {
            if (_text[_position] is ' ' or '\t' or '\r' or '\n')
                _position++;
            else if (_text.AsSpan(_position).StartsWith("//", StringComparison.Ordinal))
                _position = _text.IndexOf('\n', _position) is >= 0 and var end ? end : _text.Length;
            else
                return;
        }
    }

    /// <param name="position">Where the mistake is. Without this, it is where the reader is now.</param>
    private FormatException Fail(string message, int? position = null) => new($"Line {_text.AsSpan(0, position ?? _position).Count('\n') + 1}: {message}");
}
