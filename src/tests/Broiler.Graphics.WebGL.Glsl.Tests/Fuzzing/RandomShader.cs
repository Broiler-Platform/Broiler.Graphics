using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Writes random WebGL 1 shaders that are valid and have exactly one right result (roadmap M4-11). All
/// numbers in them stay small and have few digits, so no driver has to round. In the end, everything that
/// the shader has worked out goes into one number, and that becomes a colour. If a shader and what the
/// front end makes of it draw different colours, something is wrong.
/// <para>
/// The language does not say in which order the parts of an expression are worked out: <c>a + a++</c> can come
/// to two things. So nothing is changed and used in the same expression, unless the order is certain, as it is
/// for <c>,</c> and <c>?:</c> and <c>&amp;&amp;</c> and <c>||</c>.
/// </para>
/// <para>
/// There are wild ones, too. They are short, and full of numbers that are infinite, or no numbers at all. Nobody
/// can say what comes out of them. But whatever a page calculates, the driver must stay within its memory.
/// </para>
/// </summary>
internal sealed class RandomShader
{
    private static readonly string[] Numbers = ["float", "vec2", "vec3", "vec4", "int", "ivec2", "ivec3", "ivec4"];
    private static readonly string[] Types = [.. Numbers, "bool", "bvec2", "bvec3", "bvec4", "mat2", "mat3", "mat4", "S", "T"];

    /// <summary>Some of these mean something to newer versions of the language, or look like the names that the front end gives.</summary>
    private static readonly string[] Names = ["a", "b", "c", "d", "x", "y", "texture", "sample", "uint_", "a_b", "f", "g", "S1", "_q", "out_", "layout", "smooth", "uvec2", "zero", "color0", "result"];

    /// <summary>What every shader has. All values go through these functions, so that none of them grows.</summary>
    private const string Head = """
        struct S { float p; vec3 v; int i; mat2 m; }; struct T { S s; bvec2 b; };
        uniform float u; uniform vec3 w; uniform int k; uniform bool on; uniform vec2 list[3]; uniform sampler2D image; uniform sampler2D images[2];
        float acc = 0.0;
        void add(float x) { acc = mod(abs(acc * 3.0 + clamp(floor(x * 4.0), -999.0, 999.0)), 251.0); }
        int small(int x) { return x > 99 ? 99 : x < -99 ? -99 : x; }
        mat2 small(mat2 m) { return mat2(clamp(m[0], -99.0, 99.0), clamp(m[1], -99.0, 99.0)); }
        mat3 small(mat3 m) { for (int i = 0; i < 3; i++) m[i] = clamp(m[i], -99.0, 99.0); return m; }
        mat4 small(mat4 m) { for (int i = 0; i < 4; i++) m[i] = clamp(m[i], -99.0, 99.0); return m; }

        """;

    /// <summary>The values that the uniforms get for the drawings. The three samplers read one texel each: red, green and blue.</summary>
    public static IReadOnlyList<(string Name, object Value)[]> Uniforms { get; } =
    [
        Set(1.5f, [1, -2, 3], 2, 1), Set(-2.25f, [0, 4, 0.5f], 5, 0), Set(3, [-1, 1, 2], -3, 1),
    ];

    // How strong an expression holds together. A weaker one needs parentheses to be part of a stronger one.
    private const int Comma = 0, Assigning = 1, Choosing = 2, Or = 3, Xor = 4, And = 5, Equal = 6, Less = 7, Plus = 8, Times = 9, Unary = 10, Postfix = 11;

    private readonly record struct Code(string Text, int Strength = Postfix);

    private sealed record Variable(string Name, string Type, int ArraySize = 0, bool IsReadOnly = false);

    /// <param name="IsAlone">It uses variables that others use too, or can change them.</param>
    private sealed record Function(string Name, string Result, (string Direction, string Type, string Name)[] Parameters, bool IsAlone);

    /// <summary>The name that stands for all variables outside of functions.</summary>
    private const string Shared = "";

    private readonly Random _random;
    private readonly GlslStage _stage;
    private readonly bool _isAllSet;
    private readonly bool _isWild;
    private readonly bool _writesZeros;
    private readonly List<List<Variable>> _scopes = [[]];
    private readonly List<Function> _functions = [];
    private readonly List<(Variable Variable, int Largest)> _counters = [];

    /// <summary>The type that the function gives which is being written, or null in <c>main</c>.</summary>
    private string? _result;
    private int _loops;

    /// <summary>Variables that the current expression uses, and those of them that it has changed.</summary>
    private HashSet<string> _used = [];
    private HashSet<string> _changed = [];

    /// <summary>The function that is being written uses variables that others use too.</summary>
    private bool _isAlone;

    /// <summary>How many more parts the current statement can have.</summary>
    private int _left;
    private int _madeUpNames;
    private bool _isConstant;

    private RandomShader(Random random, GlslStage stage, bool isAllSet, bool isWild, bool writesZeros)
    {
        _random = random;
        _stage = stage;
        _isAllSet = isAllSet;
        _isWild = isWild;
        _writesZeros = writesZeros;
    }

    /// <summary>Makes a program that draws one point.</summary>
    /// <param name="isAllSet">No variable is read before it has been set. Only WebGL promises that they are zero until then.</param>
    /// <param name="writesZeros">If not all are set, the others get a zero. With the same random numbers, this gives
    /// the same shader apart from that, so both have to draw the same.</param>
    public static (string Vertex, string Fragment) Make(Random random, bool isAllSet, bool isWild = false, bool writesZeros = false)
    {
        const string point = "gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0;";
        const string color = "gl_FragColor = vec4(floor(acc + 0.5) / 255.0, 1.0, 0.0, 1.0);";
        const string precision = "precision highp float; precision highp int;\n";
        if (random.Next(3) > 0)
            return ($"void main() {{ {point} }}", precision + new RandomShader(random, GlslStage.Fragment, isAllSet, isWild, writesZeros).Write(color));
        return ("varying float outcome;\n" + new RandomShader(random, GlslStage.Vertex, isAllSet, isWild, writesZeros).Write($"{point} outcome = acc;"), $"{precision}varying float outcome;\nvoid main() {{ float acc = outcome; {color} }}");
    }

    private static (string Name, object Value)[] Set(float u, float[] w, int k, int on) =>
    [
        ("u", u), ("w", w), ("k", k), ("on", on), ("list[0]", new[] { u, 1 }), ("list[1]", new[] { -1, u }), ("list[2]", new[] { 0.5f, 7 }), ("image", 0), ("images[0]", 1), ("images[1]", 2),
    ];

    // ---- chance --------------------------------------------------------------------------------------

    private bool Maybe(double chance) => _random.NextDouble() < chance;

    private T Pick<T>(params T[] items) => items[_random.Next(items.Length)];

    /// <summary>Picks one of several ways, and only that one is taken.</summary>
    private Code PickWay(params Func<Code>[] ways) => Pick(ways)();

    // ---- types ---------------------------------------------------------------------------------------

    private static bool IsMatrix(string type) => type.StartsWith("mat", StringComparison.Ordinal);

    private static bool IsStructure(string type) => type is "S" or "T";

    private static int SizeOf(string type) => char.IsDigit(type[^1]) ? type[^1] - '0' : 1;

    private static string BaseOf(string type) => type switch { "void" => "", "bool" or "bvec2" or "bvec3" or "bvec4" => "bool", "int" or "ivec2" or "ivec3" or "ivec4" => "int", _ => "float" };

    private static string VectorOf(string basic, int size) => size == 1 ? basic : basic switch { "float" => "", "int" => "i", _ => "b" } + $"vec{size}";

    private static bool IsNumber(string type) => BaseOf(type) != "bool" && !IsMatrix(type) && !IsStructure(type);

    // ---- the shader ----------------------------------------------------------------------------------

    private string Write(string end)
    {
        _scopes[0].AddRange([new("u", "float", IsReadOnly: true), new("w", "vec3", IsReadOnly: true), new("k", "int", IsReadOnly: true), new("on", "bool", IsReadOnly: true), new("list", "vec2", 3, IsReadOnly: true)]);
        var text = new StringBuilder(Head);
        for (int i = _random.Next(3); i > 0; i--)
        {
            var variable = new Variable("global" + i, Pick(Numbers));
            text.Append($"{variable.Type} {variable.Name} = {Constant(variable.Type)};\n");
            _scopes[0].Add(variable);
        }

        List<Variable> globals = [.. _scopes[0].Where(variable => !variable.IsReadOnly)];
        for (int i = _isWild ? 0 : _random.Next(4); i > 0; i--)
            text.Append(WriteFunction());

        _scopes.Add([]);
        text.Append("void main() {\n");
        for (int i = _isWild ? 2 + _random.Next(4) : 6 + _random.Next(8); i > 0; i--)
            text.Append(Statement(3)).Append('\n');
        foreach (Variable variable in _scopes[^1].Concat(globals))
            text.Append(AddAll(variable));
        return text.Append($"\n{end} }}\n").ToString();
    }

    private string WriteFunction()
    {
        string name = Pick([.. Names.Where(name => _functions.All(function => function.Name != name))]);
        string result = Pick("float", "void", "int", "vec2", "vec3", "S", "bool", "mat2");
        (string Direction, string Type, string Name)[] parameters = [.. Enumerable.Range(0, _random.Next(4)).Select(i => (Pick("", "in ", "out ", "inout "), Pick(Types), "p" + i))];
        string list = string.Join(", ", parameters.Select(parameter => $"{parameter.Direction}{parameter.Type} {parameter.Name}"));

        _scopes.Add([.. parameters.Select(parameter => new Variable(parameter.Name, parameter.Type))]);
        (_result, _isAlone) = (result, false);
        var text = new StringBuilder($"{result} {name}({list}) {{\n");
        foreach ((_, string type, string parameter) in parameters.Where(parameter => parameter.Direction == "out "))
            text.Append(_isAllSet ? $"{parameter} = {Literal(type)};\n" : _writesZeros ? $"{parameter} = {Zero(type)};\n" : "");
        text.Append(Statements(2));
        text.Append(result == "void" ? "}\n" : $"\nreturn {In(Small(result, Whole(result, 2)), Comma)}; }}\n");
        _scopes.RemoveAt(_scopes.Count - 1);
        _result = null;
        _functions.Add(new Function(name, result, parameters, _isAlone));
        return text.ToString();
    }

    /// <summary>Puts everything that a variable holds into the result.</summary>
    private string AddAll(Variable variable)
    {
        IEnumerable<string> Parts(string type, string name) => type switch
        {
            "S" => [.. Parts("float", name + ".p"), .. Parts("vec3", name + ".v"), .. Parts("int", name + ".i"), .. Parts("mat2", name + ".m")],
            "T" => [.. Parts("S", name + ".s"), .. Parts("bvec2", name + ".b")],
            _ when IsMatrix(type) => Enumerable.Range(0, SizeOf(type)).SelectMany(i => Parts($"vec{SizeOf(type)}", $"{name}[{i}]")),
            _ when SizeOf(type) > 1 => Enumerable.Range(0, SizeOf(type)).Select(i => $"{name}.{"xyzw"[i]}"),
            _ => [name],
        };
        IEnumerable<string> parts = variable.ArraySize == 0 ? Parts(variable.Type, variable.Name) : Enumerable.Range(0, variable.ArraySize).SelectMany(i => Parts(variable.Type, $"{variable.Name}[{i}]"));
        return string.Concat(parts.Select(part => $"add(float({part})); "));
    }

    // ---- statements ----------------------------------------------------------------------------------

    /// <summary>An expression that is part of no other one.</summary>
    private Code Whole(string type, int depth)
    {
        (_used, _changed) = ([], []);
        return Expression(type, depth);
    }

    /// <summary>Puts a number into the result.</summary>
    private string Add(int depth)
    {
        _isAlone = true;
        return $"add({In(Whole("float", depth), Assigning)});";
    }

    private string Statements(int depth) => string.Join('\n', Enumerable.Range(0, 1 + _random.Next(5)).Select(_ => Statement(depth)));

    private string Block(int depth)
    {
        _scopes.Add([]);
        string text = $"{{ {Statements(depth - 1)} }}";
        _scopes.RemoveAt(_scopes.Count - 1);
        return text;
    }

    private string Statement(int depth)
    {
        if (_isWild && Maybe(0.06))
            return FarLoop();
        _left = 40;
        switch (_random.Next(16))
        {
            case < 5:
                return Declaration();
            case < 10:
                return Assignment();
            case < 12 when depth > 0:
                string condition = In(Whole("bool", 2), Comma);
                return _random.Next(4) switch
                {
                    0 => $"if ({condition}) {Block(depth)}",
                    1 => $"if ({condition}) {Block(depth)} else {Block(depth)}",
                    2 => $"if ({condition}) {Block(depth)} else if ({In(Whole("bool", 1), Comma)}) {Block(depth)} else {Block(depth)}",
                    _ => $"if ({condition}) if ({In(Whole("bool", 1), Comma)}) {Block(depth)} else {Block(depth)}",
                };
            case 12 when depth > 0:
                return Loop(depth);
            case 13 when _loops > 0:
                return $"if ({In(Whole("bool", 1), Comma)}) {Pick("break", "continue")};";
            case 14 when _functions.Count > 0:
                (_used, _changed) = ([], []);
                return $"{Call(Pick([.. _functions]), 1).Text};";
            case 15 when depth > 0:
                return Block(depth);
            case 13 or 14 or 15 when _result is not null:
                string ending = $"if ({In(Whole("bool", 1), Comma)}) return";
                return _result == "void" ? ending + ";" : $"{ending} {In(Small(_result, Whole(_result, 1)), Comma)};";
            default:
                return Add(3);
        }
    }

    private string Declaration()
    {
        string type = Pick(Types), name = NewName();
        if (type != "T" && Maybe(0.12))
        {
            // An array cannot have an initial value. Until it is set, it only hides others of its name.
            int size = 1 + _random.Next(Maybe(0.1) ? 12 : 4);
            _scopes[^1].Add(new Variable(name, "void"));
            string values = string.Concat(Enumerable.Range(0, size).Select(i =>
                _isAllSet || Maybe(0.7) ? $" {name}[{i}] = {In(Whole(type, 1), Assigning)};" : _writesZeros ? $" {name}[{i}] = {Zero(type)};" : ""));
            _scopes[^1][^1] = new Variable(name, type, size);
            return $"{type} {name}[{size}];{values}";
        }

        if (Maybe(0.1))
        {
            string constant = $"const {type} {name} = {Constant(type)};";
            _scopes[^1].Add(new Variable(name, type, IsReadOnly: true));
            return constant;
        }

        string Value() => _isAllSet || Maybe(0.7) ? $" = {In(Small(type, Whole(type, 3)), Assigning)}" : _writesZeros ? $" = {Zero(type)}" : "";
        string text = $"{type} {name}{Value()}";
        _scopes[^1].Add(new Variable(name, type));
        if (Maybe(0.2))
        {
            string second = NewName();
            text += $", {second}{Value()}";
            _scopes[^1].Add(new Variable(second, type));
        }

        return text + ";";
    }

    private string Assignment()
    {
        string type = Pick(Types);
        (_used, _changed) = ([], []);
        if (Place(type, isWritten: true) is not { } target)
            return Add(2);

        // The new value can depend on the old one, but it cannot change it on the way.
        _changed = [];
        if (IsNumber(type) && Maybe(0.4))
            return $"{target} {Pick("+=", "-=", "*=")} {In(Small(type, Expression(type, 2)), Assigning)}; {target} = {In(Small(type, new Code(target)), Assigning)};";
        return $"{target} = {In(Small(type, Expression(type, 3)), Assigning)};";
    }

    private string Loop(int depth)
    {
        // Now and then, a loop takes so many rounds that the front end hides its end from the driver.
        string name = NewName(), type = Maybe(0.15) ? "float" : "int", point = type == "float" ? ".0" : "";
        int rounds = 1 + _random.Next(Maybe(0.1) ? 60 : 4);
        var counter = new Variable(name, type, IsReadOnly: true);
        _scopes.Add([counter]);
        if (type == "int")
            _counters.Add((counter, rounds));
        _loops++;
        string body = $"{{ {Statements(depth - 1)} }}";
        _loops--;
        if (type == "int")
            _counters.RemoveAt(_counters.Count - 1);
        _scopes.RemoveAt(_scopes.Count - 1);
        return Maybe(0.6)
            ? $"for ({type} {name} = 0{point}; {name} {Pick("<", "!=", "<")} {rounds}{point}; {Pick($"{name}++", $"++{name}", $"{name} += 1{point}")}) {body}"
            : $"for ({type} {name} = {rounds}{point}; {name} {Pick(">=", ">")} 0{point}; {Pick($"{name}--", $"--{name}", $"{name} -= 1{point}")}) {body}";
    }

    /// <summary>
    /// A loop that a comparison could end, but only with a number that is as far away as possible. The difference
    /// to the first number is the smallest whole number, and the loop counts by -1. Around it there can be something
    /// from which a driver learns more about what it compares.
    /// </summary>
    private string FarLoop()
    {
        string number = $"v{_madeUpNames++}", other = $"v{_madeUpNames++}";
        int first = _random.Next(-1, 5);
        string constant = first < 0 ? "2147483647" : $"(-2147483647 - 1 + {first})", far = Maybe(0.2) ? "k" : constant;
        string never = first < 0
            ? Pick($"{number} > {far}", $"{number} == {far}", $"{far} <= {number}", $"{number} >= {far}")
            : Pick($"{number} < {far}", $"{number} <= {far}", $"{number} == {far}", $"{far} > {number}", $"!({number} >= {far})", $"equal(ivec2({number}), ivec2({far})).y");
        string exit = Pick(
            $"if ({never}) break;", $"if ({never}) {{ add(1.0); break; }}", $"if (!({never})) add(1.0); else break;", $"if (!({never})) continue; break;",
            $"bool {other} = {never}; if ({other}) break;", $"float {other} = float({never}); if ({other} == 1.0) break;", $"if (bool(float({never}))) break;", $"if (on && {never}) break;");
        string step = Pick($"{number}--", $"--{number}", $"{number} -= 1", $"{number} += -1");
        string loop = Maybe(0.5)
            ? $"for (int {number} = {first}; {number} > {first - 3}; {step}) {{ add(1.0); {exit} }}"
            : $"int {number} = {first}; for (int {other}i = 0; {other}i < 3; {other}i++) {{ {(Maybe(0.5) ? $"{step}; {exit}" : $"{exit} {step};")} }}";
        if (far == "k")
            return $"if (k == {constant}) {{ {loop} }}";
        string known = Pick("if (false_) continue;", "if (false_) break;", "if (!false_) add(1.0); else continue;", "if (false_ || false_) { add(1.0); continue; }");
        return _random.Next(4) switch
        {
            0 => $"for (int {other}o = 0; {other}o < 2; {other}o++) {{ bool false_ = false; {known} {loop} }}",
            1 => $"for (int {other}o = 5; {other}o == 5; {other}o += 0) {{ {loop} if (acc >= 0.0) break; }}",
            _ => loop,
        };
    }

    private string NewName()
    {
        string name = Pick(Names);
        bool isTaken = _scopes[^1].Any(variable => variable.Name == name) || _functions.Any(function => function.Name == name);
        return isTaken ? $"v{_madeUpNames++}" : name;
    }

    // ---- places --------------------------------------------------------------------------------------

    /// <summary>
    /// Picks a variable of a type that can be used here, or a part of one that has this type. Answers null if
    /// there is none.
    /// </summary>
    private string? Place(string type, bool isWritten = false)
    {
        var places = new List<string>();
        var ends = new List<(int Count, string Name)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach ((Variable variable, bool isShared) in Enumerable.Reverse(_scopes).SelectMany((scope, i) => Enumerable.Reverse(scope).Select(variable => (variable, i == _scopes.Count - 1))))
        {
            // An inner variable hides an outer one with the same name.
            if (!seen.Add(variable.Name) || (isWritten && variable.IsReadOnly))
                continue;
            string name = variable.IsReadOnly ? "read only" : isShared ? Shared : variable.Name;
            if (_changed.Contains(name) || (isWritten && _used.Contains(name)))
                continue;
            if (variable.ArraySize > 0)
                AddPlaces($"{variable.Name}[{Index(variable.ArraySize)}]", variable.Type);
            else
                AddPlaces(variable.Name, variable.Type);
            ends.Add((places.Count, name));
        }

        if (places.Count == 0)
            return null;
        int chosen = _random.Next(places.Count);
        string used = ends.First(end => chosen < end.Count).Name;
        _isAlone |= used == Shared;
        _used.Add(used);
        if (isWritten)
            _changed.Add(used);
        return places[chosen];

        void AddPlaces(string name, string has)
        {
            if (has == type)
                places.Add(name);
            if (has == "S")
            {
                (string field, string isOf) = Pick(("p", "float"), ("v", "vec3"), ("i", "int"), ("m", "mat2"));
                AddPlaces($"{name}.{field}", isOf);
            }
            else if (has == "T")
            {
                (string field, string isOf) = Pick(("s", "S"), ("b", "bvec2"));
                AddPlaces($"{name}.{field}", isOf);
            }
            else if (IsMatrix(has) && BaseOf(type) == "float" && !IsMatrix(type) && !IsStructure(type))
                AddPlaces($"{name}[{Index(SizeOf(has))}]", $"vec{SizeOf(has)}");
            else if (!IsMatrix(has) && SizeOf(has) > 1 && !IsMatrix(type) && !IsStructure(type) && BaseOf(has) == BaseOf(type) && SizeOf(type) <= SizeOf(has))
                places.Add(SizeOf(type) == 1 && Maybe(0.3) ? $"{name}[{Index(SizeOf(has))}]" : $"{name}.{Components(SizeOf(has), SizeOf(type), isWritten)}");
        }
    }

    private string Components(int available, int count, bool isWritten)
    {
        List<char> letters = [.. Pick("xyzw", "rgba", "stpq")[..available]];
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            int at = _random.Next(letters.Count);
            text.Append(letters[at]);
            if (isWritten)
                letters.RemoveAt(at); // Nothing can be written to twice.
        }

        return text.ToString();
    }

    /// <summary>A number below the given one: a constant, or a counter that does not get that far.</summary>
    private string Index(int size)
    {
        // A variable of the same name may have hidden the counter.
        string[] counters = [.. _counters.Where(counter => counter.Largest < size && ReferenceEquals(FindVariable(counter.Variable.Name), counter.Variable)).Select(counter => counter.Variable.Name)];
        return !_isConstant && counters.Length > 0 && Maybe(0.6) ? Pick(counters) : _random.Next(size).ToString();
    }

    private Variable? FindVariable(string name) => Enumerable.Reverse(_scopes).SelectMany(scope => Enumerable.Reverse(scope)).FirstOrDefault(variable => variable.Name == name);

    // ---- expressions ---------------------------------------------------------------------------------

    /// <summary>
    /// Makes parts of an expression that are worked out one after the other. What one part has changed, the
    /// next one can use, but nothing outside of them can.
    /// </summary>
    private string[] InOrder(params Func<string>[] parts)
    {
        (HashSet<string> used, HashSet<string> changed) = (_used, _changed);
        var texts = new List<string>();
        (HashSet<string> allUsed, HashSet<string> allChanged) = ([.. used], [.. changed]);
        foreach (Func<string> part in parts)
        {
            (_used, _changed) = ([.. used], [.. changed]);
            texts.Add(part());
            allUsed.UnionWith(_used);
            allChanged.UnionWith(_changed);
        }

        (_used, _changed) = (allUsed, allChanged);
        return [.. texts];
    }

    /// <summary>The text of an expression as a part of another one, with parentheses if it needs them or by chance.</summary>
    private string In(Code code, int weakest) => code.Strength < weakest || Maybe(0.1) ? $"({code.Text})" : code.Text;

    private string Constant(string type)
    {
        // Nothing that the shader has so far is constant.
        List<Variable>[] scopes = [.. _scopes];
        Function[] functions = [.. _functions];
        _scopes.Clear();
        _scopes.Add([]);
        _functions.Clear();
        (_isConstant, _left) = (true, 20);
        string text = In(Expression(type, 2), Assigning);
        _isConstant = false;
        _scopes.Clear();
        _scopes.AddRange(scopes);
        _functions.AddRange(functions);
        return text;
    }

    private string Literal(string type) => type switch
    {
        "float" when _isWild && Maybe(0.4) => Pick("(0. / 0.)", "(1. / 0.)", "(-1. / 0.)", "1e38", "-1e38", "1e10", "-3e9", "2147483648.", "1e-38", "-0.", "16777217."),
        "int" when _isWild && Maybe(0.4) => Pick("2147483647", "(-2147483647 - 1)", "(-2147483647 - 1)", "-1000000", "65536", "int(0. / 0.)", "int(1e38)"),
        "float" => Pick("0.", "1.", "2.", ".5", "3.", "1.5", "-1.", "-.25", "4e0", "2.50", "7.", "1e1", ".125E1"),
        "int" => Pick("0", "1", "2", "3", "-1", "7", "010", "0x1F", "5"),
        "bool" => Pick("true", "false"),
        "S" => $"S({Literal("float")}, {Literal("vec3")}, {Literal("int")}, {Literal("mat2")})",
        "T" => $"T({Literal("S")}, {Literal("bvec2")})",
        _ when IsMatrix(type) => Maybe(0.5) ? $"{type}({Literal("float")})" : $"{type}({string.Join(", ", Enumerable.Range(0, SizeOf(type)).Select(_ => Literal($"vec{SizeOf(type)}")))})",
        _ => Maybe(0.4) ? $"{type}({Literal(BaseOf(type))})" : $"{type}({string.Join(", ", Enumerable.Range(0, SizeOf(type)).Select(_ => Literal(BaseOf(type))))})",
    };

    private static string Zero(string type) => type switch
    {
        "S" => $"S({Zero("float")}, {Zero("vec3")}, {Zero("int")}, {Zero("mat2")})",
        "T" => $"T({Zero("S")}, {Zero("bvec2")})",
        "float" => "0.0",
        "int" => "0",
        "bool" => "false",
        _ => $"{type}({Zero(BaseOf(type))})",
    };

    private Code LiteralCode(string type)
    {
        string text = Literal(type);
        return new Code(text, text[0] == '-' ? Unary : Postfix);
    }

    private Code Expression(string type, int depth)
    {
        _left--;
        if (depth <= 0 || _left < 0)
            return Maybe(0.75) && Place(type) is { } any ? new Code(any) : LiteralCode(type);

        Code Part(string other) => Expression(other, depth - 1);
        switch (_random.Next(20))
        {
            case < 3 when Place(type) is { } place:
                return new Code(place);
            case 3 when !_isConstant:
                string[] list = InOrder(() => In(Expression(Pick("float", "int", "bool", "vec2"), 1), Assigning), () => In(Part(type), Assigning));
                return new Code($"{list[0]}, {list[1]}", Comma);
            case 4 when !IsStructure(type): // Only WebGL 2 chooses between structures.
                string[] choice = InOrder(() => In(Part("bool"), Choosing + 1), () => $"{In(Part(type), Assigning)} : {In(Part(type), Assigning)}");
                return new Code($"{choice[0]} ? {choice[1]}", Choosing);
            case 5 when _functions.Where(function => function.Result == type).ToArray() is { Length: > 0 } functions:
                return Call(Pick(functions), depth - 1);
            case 6 when Place(type, isWritten: true) is { } target:
                // In a loop, a product could grow until only the last digits decide, and the language leaves those open.
                if (IsNumber(type) && Maybe(0.2))
                    return new Code($"{target} *= {(BaseOf(type) == "int" ? Pick("-1", "1") : Pick("-1.", "1."))}", Assigning);
                return new Code($"{target} {(IsNumber(type) ? Pick("=", "+=", "-=") : "=")} {In(Small(type, Part(type)), Assigning)}", Assigning);
            case 7 when IsNumber(type) && Place(type, isWritten: true) is { } counted:
                return Maybe(0.5) ? new Code($"{counted}{Pick("++", "--")}") : new Code($"{Pick("++", "--")}{counted}", Unary);
        }

        if (IsStructure(type))
            return Construct(type, depth);
        if (type == "bool")
            return TruthValue(depth);
        if (BaseOf(type) == "bool")
            return TruthValues(type, depth);
        return IsMatrix(type) ? Matrix(type, depth) : Number(type, depth);
    }

    private Code TruthValue(int depth)
    {
        Code Part(string type) => Expression(type, depth - 1);
        Code Compare(string type, (string Sign, int Strength) by) => new($"{In(Part(type), by.Strength)} {by.Sign} {In(Part(type), by.Strength + 1)}", by.Strength);
        return PickWay(
            () => Compare(Pick("float", "int"), (Pick("<", ">", "<=", ">="), Less)),
            () => Compare(Pick("int", "vec2", "ivec3", "bool", "bvec4", "vec4", "S"), (Pick("==", "!="), Equal)),
            () => Compare("bool", ("^^", Xor)),
            () =>
            {
                (string sign, int strength) = Pick(("&&", And), ("||", Or));
                string[] both = InOrder(() => In(Part("bool"), strength), () => In(Part("bool"), strength + 1));
                return new Code($"{both[0]} {sign} {both[1]}", strength);
            },
            () => new Code($"!{In(Part("bool"), Unary)}", Unary),
            () => new Code($"{Pick("any", "all")}({In(Part(Pick("bvec2", "bvec3", "bvec4")), Assigning)})"),
            () => new Code($"bool({In(Part(Pick("int", "float")), Assigning)})"));
    }

    private Code TruthValues(string type, int depth)
    {
        string numbers = VectorOf(Pick("float", "int"), SizeOf(type));
        string Part(string part) => In(Expression(part, depth - 1), Assigning);
        return PickWay(
            () => new Code($"{Pick("lessThan", "greaterThan", "lessThanEqual", "greaterThanEqual", "equal", "notEqual")}({Part(numbers)}, {Part(numbers)})"),
            () => new Code($"{Pick("equal", "notEqual")}({Part(type)}, {Part(type)})"),
            () => new Code($"not({Part(type)})"),
            () => Construct(type, depth));
    }

    private Code Matrix(string type, int depth)
    {
        Code Part(string part) => Expression(part, depth - 1);
        return PickWay(
            () => Construct(type, depth),
            () => new Code($"{In(Part(type), Plus)} {Pick("+", "-")} {In(Part(type), Plus + 1)}", Plus),
            () => Small(type, new Code($"{In(Part(type), Times)} * {In(Part(Pick(type, "float")), Times + 1)}", Times)),
            () => new Code($"-{In(Part(type), Postfix)}", Unary),
            () => Small(type, new Code($"matrixCompMult({In(Part(type), Assigning)}, {In(Part(type), Assigning)})")));
    }

    private Code Number(string type, int depth)
    {
        int size = SizeOf(type);
        string basic = BaseOf(type);
        Code Part(string part) => Expression(part, depth - 1);
        string Argument(string part) => In(Part(part), Assigning);
        Code Calculate()
        {
            string sign = Pick("+", "-", "*", "+", "-", "/");
            string left = size > 1 && Maybe(0.2) ? basic : type;
            if (sign == "/")
                return new Code($"{In(Part(type), Times)} / {Divisor(size > 1 && Maybe(0.3) ? basic : type)}", Times);
            int strength = sign == "*" ? Times : Plus;
            var result = new Code($"{In(Part(left), strength)} {sign} {In(Part(type), strength + 1)}", strength);
            return sign == "*" ? Small(type, result) : result;
        }

        var ways = new List<Func<Code>> { Calculate, Calculate, Calculate, Calculate, () => new Code($"-{In(Part(type), Postfix)}", Unary), () => Construct(type, depth) };
        if (basic == "float")
        {
            ways.Add(() => new Code($"{Pick("abs", "floor", "ceil", "sign")}({Argument(type)})"));
            ways.Add(() => new Code($"{Pick("min", "max")}({Argument(type)}, {Argument(size > 1 && Maybe(0.5) ? "float" : type)})"));
            ways.Add(() => new Code($"clamp({Argument(type)}, -8., 8.)"));
            ways.Add(() => new Code($"mod({Argument(type)}, 4.)"));
            ways.Add(() => new Code($"step({Argument(type)}, {Argument(type)})"));
        }

        if (basic == "float" && size > 1)
            ways.Add(() => Small(type, new Code(Maybe(0.5) ? $"{In(Part($"mat{size}"), Times)} * {In(Part(type), Times + 1)}" : $"{In(Part(type), Times)} * {In(Part($"mat{size}"), Times + 1)}", Times)));
        if (type == "float")
        {
            string vector = Pick("vec2", "vec3", "vec4");
            ways.Add(() => Small(type, new Code($"dot({In(Small(vector, Part(vector)), Assigning)}, {In(Small(vector, Part(vector)), Assigning)})")));
        }

        if (type == "vec3")
            ways.Add(() => Small(type, new Code($"cross({In(Small(type, Part(type)), Assigning)}, {In(Small(type, Part(type)), Assigning)})")));
        if (type == "vec4" && !_isConstant)
        {
            string from = Maybe(0.5) ? "image" : $"images[{Index(2)}]";
            ways.Add(() => new Code($"texture2D({from}, {Argument("vec2")})"));
            if (_isWild)
            {
                string place = Pick("vec3", "vec4");
                ways.Add(() => new Code($"texture2DProj({from}, {Argument(place)})"));
                ways.Add(() => new Code($"texture2D({from}, {Argument("vec2")})"));
            }
        }

        if (_isWild && basic == "float" && !_isConstant)
            ways.Add(() => new Code($"{Pick("sqrt", "log", "exp2", "sin", "acos", "inversesqrt", "fract", "tan")}({Argument(type)})"));

        // Only a uniform of a vertex shader can have an index that is no counter.
        if (type == "vec2" && !_isConstant && _stage == GlslStage.Vertex)
            ways.Add(() => new Code(_isWild ? $"list[k + {In(Part("int"), Plus + 1)}]" : $"list[int(mod(float({Argument("int")}), 3.))]"));
        return Pick([.. ways])();
    }

    /// <summary>Something that divides without a rest worth mentioning, or anything at all in a wild shader.</summary>
    private string Divisor(string type) => type switch
    {
        "int" when _isWild && Maybe(0.7) => _isConstant ? Pick("-1", "0", $"({Literal(type)})") : Pick("-1", "0", "(k - k)", "(-k / k)", $"({Literal(type)})"),
        _ when _isWild && Maybe(0.5) => $"({Literal(type)})",
        "float" => Pick("2.", "4.", ".5"),
        "int" when !_isConstant && Maybe(0.4) => "(k * 2 + 1)", // The uniform is never 0 or -1.
        "int" => Pick("2", "3", "4"),
        _ => $"{type}({Divisor(BaseOf(type))})",
    };

    private Code Construct(string type, int depth)
    {
        int size = SizeOf(type);
        string Part(string part) => In(Expression(part, depth - 1), Assigning);
        string List(IEnumerable<string> parts) => $"{type}({string.Join(", ", parts)})";
        if (type == "S")
            return new Code(List([Part("float"), Part("vec3"), Part("int"), Part("mat2")]));
        if (type == "T")
            return new Code(List([Part("S"), Part("bvec2")]));
        if (IsMatrix(type))
        {
            return PickWay(
                () => new Code(List([Part("float")])),
                () => new Code(List(Enumerable.Range(0, size).Select(_ => Part($"vec{size}")))),
                () => new Code(List([Part(Pick("mat2", "mat3", "mat4"))])),
                () => new Code(List(Enumerable.Range(0, size * size).Select(_ => Literal("float")))));
        }

        if (size == 1)
            return new Code(List([Part(Pick("float", "int", "bool", "vec3", "ivec2", "bvec2"))]));
        if (Maybe(0.15))
            return new Code(List([Part(Pick("float", "int", "bool"))]));
        var parts = new List<string>();
        for (int left = size; left > 0;)
        {
            int count = 1 + _random.Next(left);
            parts.Add(Part(VectorOf(Pick("float", "int", "bool"), count)));
            left -= count;
        }

        return new Code(List(parts));
    }

    private Code Call(Function function, int depth)
    {
        Code otherwise = function.Result == "void" ? new Code("vec2(1.)") : LiteralCode(function.Result);
        if (function.IsAlone)
        {
            // It may change what the rest of the expression uses, and the other way round.
            if (_used.Contains(Shared))
                return otherwise;
            _isAlone = true;
            _used.Add(Shared);
            _changed.Add(Shared);
        }

        var arguments = new List<string>();
        foreach ((string direction, string type, _) in function.Parameters)
        {
            if (direction is "" or "in ")
                arguments.Add(In(Expression(type, Math.Min(depth, 1)), Assigning));
            else if (Place(type, isWritten: true) is { } place)
                arguments.Add(place);
            else
                return otherwise;
        }

        return new Code($"{function.Name}({string.Join(", ", arguments)})");
    }

    /// <summary>Keeps a value between -99 and 99, so that no driver has to round.</summary>
    private Code Small(string type, Code code)
    {
        if (BaseOf(type) == "bool" || IsStructure(type) || _isWild)
            return code;
        if (IsMatrix(type) || type == "int")
            return _isConstant ? code : new Code($"small({In(code, Assigning)})");
        return BaseOf(type) == "int" ? new Code($"{type}(clamp(vec{SizeOf(type)}({In(code, Assigning)}), -99., 99.))") : new Code($"clamp({In(code, Assigning)}, -99., 99.)");
    }
}
