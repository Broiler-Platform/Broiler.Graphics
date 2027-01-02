using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Writes a checked shader for a driver (roadmap M4-7 and M8-9), as GLSL ES 3.00. Drivers for OpenGL ES 3
/// and those for desktop OpenGL 4.3 take that language alike. The driver never sees what the page wrote,
/// and nothing that has been pruned.
/// <para>
/// The new shader does the same as the old one, with five additions. Nothing outside of an array can be
/// reached, because every index that is not constant is clamped (WebGL 1.0, 4.5). No variable has a value
/// that nobody gave it, because all of them start at zero (6.32, 6.39). What the language leaves open
/// in constant expressions has been decided here, because the check has relied on it. A driver cannot see
/// where a long loop ends, so it does not repeat the body until the shader is too large. And it does not get
/// the few numbers that end its process.
/// </para>
/// </summary>
internal sealed partial class GlslWriter
{
    // Up to this many numbers, a variable gets its zeros where it is declared. More would make the shader
    // long, so loops write them. Arrays get a loop from four elements on, as browsers do it. Drivers know that,
    // and the other way has traps: Mesa needs thirty times as long for 64 arrays of 64 numbers if all their zeros
    // stand in the shader, and Chromium then reads wrong numbers from some short arrays.
    private const int LargestConstructor = 64;
    private const int LongArray = 4;

    /// <summary>The uniform in place of <c>gl_DrawID</c>.</summary>
    public const string DrawNumber = "draw";

    /// <summary>The uniform for <see cref="GlslProgram.PointShrink"/>.</summary>
    public const string PointShrink = "shrink";

    // Deeper blocks are not indented any further. A thousand lines two hundred levels deep would otherwise
    // be mostly spaces.
    private const int DeepestIndent = 8;

    private readonly GlslShader _shader;
    private readonly GlslResources _resources;
    private readonly GlslLimits _limits;
    private readonly GlslDiagnostics _diagnostics;
    private readonly bool _samplersAreHigh;
    private readonly Dictionary<GlslStructure, string> _structures = [];
    private readonly HashSet<string> _structuresWritten = new(StringComparer.Ordinal);
    private readonly HashSet<string> _builtInsInUse;
    private readonly HashSet<string> _ownUniforms = new(StringComparer.Ordinal);

    /// <summary>The loops around what is being written, the outermost one first.</summary>
    private readonly List<GlslLoopStatement> _loops = [];

    /// <summary>The whole shader, except for the function that is being written.</summary>
    private readonly StringBuilder _shaderText = new();

    /// <summary>What <c>main</c> does before the shader's own code.</summary>
    private readonly StringBuilder _start = new();

    /// <summary>The one of these texts, or that of a function, that lines are being added to.</summary>
    private StringBuilder _text;
    private int _indent;
    private int _madeUpNames;
    private int _hiddenOnes;

    private GlslWriter(GlslShader shader, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics, bool samplersAreHigh)
    {
        _text = _shaderText;
        _shader = shader;
        _resources = resources;
        _limits = limits;
        _diagnostics = diagnostics;
        _samplersAreHigh = samplersAreHigh;
        _builtInsInUse = [.. shader.BuiltIns.Where(variable => variable.IsActive).Select(variable => variable.Name)];
    }

    /// <summary>
    /// Writes a shader that has no error. Answers null, with a message, if it would become too long.
    /// </summary>
    /// <param name="samplersAreHigh">Every sampler becomes <c>highp</c>, whatever the page wrote. Drivers do
    /// not link two shaders that give one sampler different precisions, but browsers do. This only makes a
    /// difference with <see cref="GlslResources.KeepsPrecision"/>.</param>
    public static string? Write(GlslShader shader, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics, bool samplersAreHigh = false)
    {
        var writer = new GlslWriter(shader, resources, limits, diagnostics, samplersAreHigh);
        try
        {
            writer.WriteHead();
            int blocks = 0;
            foreach (GlslDeclaration declaration in shader.Syntax.Declarations)
            {
                if (declaration is GlslBlockDeclaration)
                    writer.WriteUniformBlock(shader.Blocks[blocks++]);
                else
                    writer.WriteGlobalDeclaration(declaration);
            }

            writer.WriteMain();
            return writer._shaderText.ToString();
        }
        catch (GlslStopException)
        {
            return null;
        }
    }

    // ---- the frame ---------------------------------------------------------------------------------

    private bool IsEs300 => _shader.Syntax.Version == GlslVersion.Es300;

    private int DrawBuffers => _shader.DrawBuffers(_resources);

    /// <summary>The depth of a pixel, if the shader uses it. It has another name as an extension of GLSL ES 1.00.</summary>
    private GlslVariable? Depth => _shader.BuiltIns.FirstOrDefault(variable => variable is { IsActive: true, Name: "gl_FragDepth" or "gl_FragDepthEXT" });

    /// <summary>
    /// <c>gl_FragColor</c> goes to every buffer (EXT_draw_buffers), so it is a variable that is copied at the end.
    /// </summary>
    private bool IsColorCopied => DrawBuffers > 1 && _builtInsInUse.Contains("gl_FragColor");

    private void WriteHead()
    {
        WriteLine("#version 300 es");

        // Every declaration says its own precision. This is for constants, which have none.
        WriteLine("precision highp float;");
        WriteLine("precision highp int;");

        if (_shader.Stage == GlslStage.Vertex)
        {
            // Only what leaves a vertex shader can be invariant here (GLSL ES 3.00, 4.6.1).
            foreach (GlslVariable variable in _shader.BuiltIns.Where(variable => variable.IsInvariant))
                WriteLine($"invariant {variable.Name};");
            WriteStart("gl_Position = vec4(0.0);");
            if (_builtInsInUse.Contains(GlslBuiltIns.PointSizeName))
                WriteStart("gl_PointSize = 1.0;");
            return;
        }

        bool hasData = _builtInsInUse.Contains("gl_FragData");
        if (hasData || _builtInsInUse.Contains("gl_FragColor"))
        {
            for (int i = 0; i < DrawBuffers; i++)
                WriteLine(Invariant($"layout(location = {i}) out highp vec4 color{i};"));
        }

        if (hasData)
        {
            // An output can only be indexed with a constant (GLSL ES 3.00, 4.3.6), and WebGL 1 allows more.
            int size = _shader.Syntax.Extensions.Available.HasFlag(GlslExtensions.DrawBuffers) ? _resources.DrawBuffers : 1;
            WriteLine(Invariant($"highp vec4 colors[{size}] = {ZeroOf(GlslType.Vector(GlslBasicType.Float, 4).ArrayOf(size))};"));
        }
        else if (IsColorCopied)
        {
            WriteLine("highp vec4 color = vec4(0.0);");
        }
        else if (_builtInsInUse.Contains("gl_FragColor"))
        {
            WriteStart("color0 = vec4(0.0);");
        }

        // A driver takes the usual depth only as long as nothing writes to this variable. So if the shader just reads it,
        // it reads another one. Otherwise it starts with what would be there (EXT_frag_depth), or at zero (WebGL 2.0, 6.33).
        if (Depth is { IsWritten: true } depth)
            WriteStart($"gl_FragDepth = {(depth.Name == "gl_FragDepth" ? "0.0" : "gl_FragCoord.z")};");
        else if (Depth is not null)
            WriteLine("highp float depth = 0.0;");
        if (Depth is { IsInvariant: true, IsWritten: true })
            WriteLine("invariant gl_FragDepth;");
    }

    /// <summary>
    /// The page's <c>main</c> is an ordinary function by now, because it can return anywhere, and there
    /// is something to do before and after it.
    /// </summary>
    private void WriteMain()
    {
        string? shrink = _shader.Stage == GlslStage.Vertex && _resources.DropsPoints && _builtInsInUse.Contains(GlslBuiltIns.PointSizeName) ? OwnUniform(PointShrink, "vec2") : null;
        WriteLine("void main() {");
        _text.Append(_start);
        _indent++;
        WriteLine($"{GlslNames.ForDriver("main")}();");
        if (shrink is not null)
            WriteLine($"gl_Position.xy -= gl_Position.xy * {shrink};");
        if (_builtInsInUse.Contains("gl_FragData") || IsColorCopied)
        {
            for (int i = 0; i < DrawBuffers; i++)
                WriteLine(Invariant($"color{i} = {(IsColorCopied ? "color" : Invariant($"colors[{i}]"))};"));
        }

        _indent--;
        WriteLine("}");
    }

    // ---- declarations ------------------------------------------------------------------------------

    private void WriteGlobalDeclaration(GlslDeclaration declaration)
    {
        switch (declaration)
        {
            // Precisions stand at every variable, and what is invariant is known by now.
            case GlslVariableDeclaration variables:
                foreach (GlslVariableSyntax variable in variables.Variables)
                    WriteGlobalVariable(variable);
                break;
            case GlslFunctionDeclaration function:
                WriteFunction(function);
                break;
        }
    }

    private void WriteGlobalVariable(GlslVariableSyntax syntax)
    {
        GlslVariable variable = syntax.Variable!;

        // The other shader may read a varying that this one never sets.
        if (!variable.IsActive && !(variable.Kind == GlslVariableKind.Varying && _shader.Stage == GlslStage.Vertex))
            return;
        string name = GlslNames.ForDriver(variable);
        switch (variable.Kind)
        {
            case GlslVariableKind.Attribute:
                WriteLine($"{(variable.Location is { } place ? Invariant($"layout(location = {place}) ") : "")}in {Declare(variable, name)};");
                break;
            case GlslVariableKind.Uniform:
                WriteLine($"uniform {Declare(variable, name)};");
                break;
            case GlslVariableKind.Varying when _shader.Stage == GlslStage.Fragment:
                WriteLine($"{InterpolationOf(variable)}in {Declare(variable, name)};");
                break;
            case GlslVariableKind.Varying:
                WriteLine($"{(variable.IsInvariant ? "invariant " : "")}{InterpolationOf(variable)}out {Declare(variable, name)};");
                WriteAtStart(() => WriteZero(name, variable.Type));
                break;
            case GlslVariableKind.Output:
                WriteLine(Invariant($"layout(location = {variable.Location ?? 0}) out {Declare(variable, name)};"));
                if (variable.IsInvariant)
                    WriteLine($"invariant {name};");

                // The buffer gets zeros if nothing else happens (WebGL 2.0, 6.4). An array of outputs can only be reached
                // with constant numbers, so no loop can do this.
                for (int i = 0; i < variable.Type.ArraySize; i++)
                    WriteStart(Invariant($"{name}[{i}] = {ZeroOf(variable.Type.Element)};"));
                if (!variable.Type.IsArray)
                    WriteStart($"{name} = {ZeroOf(variable.Type)};");
                break;
            case GlslVariableKind.Constant:
                WriteLine($"const {Declare(variable, name)} = {Written(syntax.Initializer!)};");
                break;
            default:
                // Here, too, an initial value has to be constant (GLSL ES 3.00, 4.3). WebGL 1 allows more
                // (6.33), so other values are set when the shader starts.
                if (syntax.Initializer is { Value: not null } constant)
                {
                    WriteLine($"{Declare(variable, name)} = {Written(constant)};");
                }
                else if (syntax.Initializer is null && LoopsForZeros(variable.Type) == 0 && variable.Type.Size <= LargestConstructor)
                {
                    WriteLine($"{Declare(variable, name)} = {ZeroOf(variable.Type)};");
                }
                else
                {
                    WriteLine($"{Declare(variable, name)};");
                    WriteAtStart(() =>
                    {
                        if (syntax.Initializer is null)
                            WriteZero(name, variable.Type);
                        else
                            WriteLine($"{name} = {Written(syntax.Initializer)};");
                    });
                }

                break;
        }
    }

    private static string InterpolationOf(GlslVariable variable) => variable.Interpolation switch
    {
        GlslInterpolation.Flat => "flat ",
        GlslInterpolation.Smooth => "smooth ",
        _ => "",
    } + (variable.IsCentroid ? "centroid " : "");

    /// <summary>
    /// Writes a block of uniforms, if the shader uses anything in it. It has all its uniforms then, because the place
    /// of each depends on those before it.
    /// </summary>
    private void WriteUniformBlock(GlslUniformBlock block)
    {
        if (!block.IsActive)
            return;
        string[] fields =
        [
            .. block.Fields.Fields.Select(field => $"{(field.IsRowMajor ? "layout(row_major) " : "")}{Declare(field.Precision, field.Type, GlslNames.ForDriver(field.Name))};"),
        ];
        WriteLine($"layout(std140) uniform {GlslNames.ForDriver(block)} {{");
        _indent++;
        foreach (string field in fields)
            WriteLine(field);
        _indent--;
        WriteLine(block.HasInstanceName ? $"}} {GlslNames.ForDriver(block.Variables[0])}{SizeOf(block.Variables[0].Type)};" : "};");
    }

    /// <summary>
    /// Writes a structure and answers its new name. That is such that nothing can hide it, because
    /// initial values need it in places where the page did not.
    /// </summary>
    private string WriteStructure(GlslStructure structure)
    {
        // If there are other structures in it, this writes those before.
        string[] fields = [.. structure.Fields.Select(field => Declare(field.Precision, field.Type, GlslNames.ForDriver(field.Name)) + ";")];
        string name = NameFor(structure, fields);
        _structures.Add(structure, name);
        if (!_structuresWritten.Add(name))
            return name;

        (StringBuilder text, int indent) = (_text, _indent);
        (_text, _indent) = (_shaderText, 0);
        WriteLine($"struct {name} {{");
        _indent++;
        foreach (string field in fields)
            WriteLine(field);
        _indent--;
        WriteLine("};");
        (_text, _indent) = (text, indent);
        return name;
    }

    private string NameFor(GlslStructure structure, string[] fields)
    {
        string name = structure.Name.Length > 0 ? GlslNames.ForDriver(structure.Name) : "";
        if (structure.IsLocal)
            return $"struct{MakeUpNumber()}{name}";
        if (name.Length > 0)
            return "struct" + name;

        // Drivers compare the types of a uniform in both shaders by name, so a structure without one is
        // called after its fields. If there are two that are alike, they become one.
        byte[] text = Encoding.UTF8.GetBytes(string.Concat(fields));
        return "structOf" + Convert.ToHexString(SHA256.HashData(text));
    }

    private void WriteFunction(GlslFunctionDeclaration syntax)
    {
        GlslFunction function = syntax.Function!;
        if (function.ActiveBody is null)
            return;
        GlslType type = function.ReturnType;
        IEnumerable<string> parameters = syntax.Parameters.Select((parameter, i) =>
            DirectionOf(parameter.Direction) + Declare(function.Precisions[i + 1], parameter.Variable!.Type, ParameterName(parameter, i)));
        string head = $"{PrecisionOf(function.Precisions[0], type)}{NameOf(type)}{SizeOf(type)} {GlslNames.ForDriver(function.Name)}({string.Join(", ", parameters)})";
        if (syntax.Body is null)
        {
            WriteLine(head + ";");
            return;
        }

        // Helpers that turn out to be needed for this function have to stand before it.
        _text = new StringBuilder();
        WriteLine(head + " {");
        _indent++;
        for (int i = 0; i < syntax.Parameters.Count; i++)
        {
            if (syntax.Parameters[i].Direction == GlslDirection.Out)
                WriteZero(ParameterName(syntax.Parameters[i], i), syntax.Parameters[i].Variable!.Type);
        }

        WriteStatements(function.ActiveBody);
        if (!type.IsVoid && function.ActiveBody.Statements is not [.., GlslJumpStatement { Kind: GlslTokenKind.Return }])
            WriteLine($"return {ZeroOf(type)};");
        _indent--;
        WriteLine("}");
        _shaderText.Append(_text);
        _text = _shaderText;
    }

    private static string ParameterName(GlslParameterSyntax parameter, int index) =>
        parameter.Name is null ? Invariant($"unnamed{index}") : GlslNames.ForDriver(parameter.Name);

    // ---- types and zeros ---------------------------------------------------------------------------

    private string Declare(GlslVariable variable, string name) => Declare(variable.Precision, variable.Type, name);

    /// <summary>Precision, type and name of a variable, and its size if it is an array.</summary>
    private string Declare(GlslPrecision precision, GlslType type, string name) => $"{PrecisionOf(precision, type)}{NameOf(type)} {name}{SizeOf(type)}";

    private string PrecisionOf(GlslPrecision precision, GlslType type)
    {
        bool isHigh = precision != GlslPrecision.None && (!_resources.KeepsPrecision || type.IsSampler && _samplersAreHigh);
        string word = GlslWords.TextOf(isHigh ? GlslPrecision.High : precision);
        return word.Length > 0 ? word + " " : "";
    }

    private static string DirectionOf(GlslDirection direction) => direction switch
    {
        GlslDirection.Out => "out ",
        GlslDirection.InOut => "inout ",
        _ => "",
    };

    /// <summary>
    /// The name of a type, without the size of an array. The first time that a structure is needed, this writes
    /// it before whatever is being written. So the driver does not get to see those that nothing uses.
    /// </summary>
    private string NameOf(GlslType type) => type.Structure is null
        ? type.ArrayOf(0).ToString()
        : _structures.GetValueOrDefault(type.Structure) ?? WriteStructure(type.Structure);

    private static string SizeOf(GlslType type) => type.IsArray ? Invariant($"[{type.ArraySize}]") : "";

    /// <summary>A value of a type with zeros everywhere.</summary>
    private string ZeroOf(GlslType type)
    {
        if (type.IsArray)
            return $"{NameOf(type)}{SizeOf(type)}({string.Join(", ", Enumerable.Repeat(ZeroOf(type.Element), type.ArraySize))})";
        if (type.IsStructure)
            return $"{NameOf(type)}({string.Join(", ", type.Structure!.Fields.Select(field => ZeroOf(field.Type)))})";
        string zero = type.Basic switch
        {
            GlslBasicType.Float => "0.0",
            GlslBasicType.Int => "0",
            GlslBasicType.UInt => "0u",
            _ => "false",
        };
        return type.IsScalar ? zero : $"{NameOf(type)}({zero})";
    }

    /// <summary>How many loops it takes to set a variable to zero.</summary>
    public static long LoopsForZeros(GlslType type)
    {
        if (type.IsArray)
        {
            long inside = LoopsForZeros(type.Element);
            return inside > 0 || type.ArraySize >= LongArray || type.Size > LargestConstructor ? inside + 1 : 0;
        }

        return type.IsStructure ? type.Structure!.Fields.Sum(field => LoopsForZeros(field.Type)) : 0;
    }

    /// <summary>Sets a variable to zero, with loops for what is large.</summary>
    private void WriteZero(string target, GlslType type)
    {
        if (LoopsForZeros(type) == 0 && type.Size <= LargestConstructor)
        {
            WriteLine($"{target} = {ZeroOf(type)};");
        }
        else if (type.IsArray)
        {
            string index = $"i{MakeUpNumber()}";
            WriteLine(Invariant($"for (int {index} = 0; {index} < {type.ArraySize}; {index}++) {{"));
            _indent++;
            WriteZero($"{target}[{index}]", type.Element);
            _indent--;
            WriteLine("}");
        }
        else
        {
            foreach (GlslField field in type.Structure!.Fields)
                WriteZero($"{target}.{GlslNames.ForDriver(field.Name)}", field.Type);
        }
    }

    // ---- text --------------------------------------------------------------------------------------

    private void WriteLine(string line)
    {
        _text.Append(' ', 2 * Math.Min(_indent, DeepestIndent)).Append(line).Append('\n');
        if (_text.Length > _limits.OutputLength)
        {
            _diagnostics.Error(_shader.Syntax.End, "", "shader becomes too long for a driver");
            throw new GlslStopException();
        }
    }

    private void WriteStart(string line) => WriteAtStart(() => WriteLine(line));

    /// <summary>
    /// A comparison that is always false, which the driver does not know. It compares a uniform that nobody sets, so
    /// that is zero. A number that comes from the place of the pixel would do, too. But with it, the loops of two
    /// pixels could end at different times. That is harder to translate, and LLVM 20 makes mistakes with it.
    /// <para>
    /// Each one is different. Behind <c>if (zero > 1) continue;</c> a driver knows how this comparison ends, and
    /// would otherwise know it for all others.
    /// </para>
    /// </summary>
    private string HiddenFalse() => Invariant($"{Zero()} > {++_hiddenOnes}");

    /// <summary>A uniform that nobody sets, so it is always zero. The driver does not know that.</summary>
    private string Zero() => OwnUniform("zero");

    /// <summary>A uniform that the page does not know of. It is declared when something needs it for the first time.</summary>
    private string OwnUniform(string name, string type = "int")
    {
        if (_ownUniforms.Add(name))
        {
            (StringBuilder text, int indent) = (_text, _indent);
            (_text, _indent) = (_shaderText, 0);
            WriteLine($"uniform highp {type} {name};");
            (_text, _indent) = (text, indent);
        }

        return name;
    }

    /// <summary>Writes something to the start of <c>main</c>.</summary>
    private void WriteAtStart(Action write)
    {
        (StringBuilder text, int indent) = (_text, _indent);
        (_text, _indent) = (_start, 1);
        write();
        (_text, _indent) = (text, indent);
    }

    /// <summary>For names that have to be different from all others. They never start with an underscore, so they cannot be a page's.</summary>
    private string MakeUpNumber() => (++_madeUpNames).ToString(CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
