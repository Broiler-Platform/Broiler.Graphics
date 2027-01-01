using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// What the graphics driver can take. Shaders read these numbers as <c>gl_MaxVertexAttribs</c> and so on,
/// and pages as <c>MAX_VERTEX_ATTRIBS</c>. The defaults are what every implementation of OpenGL ES 2.0 has
/// at least.
/// <para>
/// What the front end writes can have a uniform of its own. So the numbers of vectors for uniforms have to be one
/// less than the driver has.
/// </para>
/// </summary>
public sealed record GlslResources
{
    /// <summary>Attributes of a vertex shader. A matrix counts once for each column.</summary>
    public int VertexAttribs { get; init; } = 8;

    /// <summary>Vectors of four numbers for the uniforms of a vertex shader.</summary>
    public int VertexUniformVectors { get; init; } = 128;

    /// <summary>Vectors of four numbers that go from the vertex shader to the fragment shader.</summary>
    public int VaryingVectors { get; init; } = 8;

    /// <summary>Samplers of a vertex shader.</summary>
    public int VertexTextureImageUnits { get; init; }

    /// <summary>Samplers of both shaders together. One that both use counts twice.</summary>
    public int CombinedTextureImageUnits { get; init; } = 8;

    /// <summary>Samplers of a fragment shader.</summary>
    public int TextureImageUnits { get; init; } = 8;

    /// <summary>Vectors of four numbers for the uniforms of a fragment shader.</summary>
    public int FragmentUniformVectors { get; init; } = 16;

    /// <summary>
    /// Buffers that a fragment shader can draw to. This counts only while the page has
    /// <c>WEBGL_draw_buffers</c> enabled. Otherwise there is one.
    /// </summary>
    public int DrawBuffers { get; init; } = 1;

    /// <summary>
    /// Whether the driver must not get coordinates for a texture that are not a number, such as <c>0.0 / 0.0</c>.
    /// Mesa's software driver then reads from an accidental address if it knows the coordinates when it
    /// translates the shader. That ends the process, or shows the page what is there. If this is set, the
    /// front end writes a <c>clamp</c> around them.
    /// </summary>
    public bool ClampsCoordinates { get; init; }
}

/// <summary>A function of the language, for one combination of arguments.</summary>
/// <param name="Stage">The only kind of shader that has it, or null.</param>
/// <param name="Extension">The extension that brings it.</param>
/// <param name="Evaluate">Works out the result for known arguments. Null if that cannot be done without
/// running the shader.</param>
internal sealed record GlslBuiltInFunction(
    GlslType ReturnType, GlslStage? Stage, GlslExtensions Extension, Func<GlslConstant[], GlslConstant>? Evaluate);

/// <summary>The variables and functions of GLSL ES 1.00 (specification, chapters 7 and 8) and of the WebGL extensions.</summary>
internal static class GlslBuiltIns
{
    private const float RadiansPerDegree = (float)(Math.PI / 180);
    private const float DegreesPerRadian = (float)(180 / Math.PI);

    private static readonly GlslType Vec2 = GlslType.Vector(GlslBasicType.Float, 2);
    private static readonly GlslType Vec3 = GlslType.Vector(GlslBasicType.Float, 3);
    private static readonly GlslType Vec4 = GlslType.Vector(GlslBasicType.Float, 4);

    private static readonly FrozenDictionary<GlslSignature, GlslBuiltInFunction> Functions = BuildFunctions();

    /// <summary>
    /// The function of the language with this signature, if a shader of this kind has one. It counts as
    /// existing when the page has enabled its extension, even if the shader has not.
    /// </summary>
    public static GlslBuiltInFunction? Find(GlslSignature signature, GlslStage stage, GlslExtensions available)
    {
        return Functions.TryGetValue(signature, out GlslBuiltInFunction? function)
            && (function.Stage ?? stage) == stage && available.HasFlag(function.Extension)
            ? function
            : null;
    }

    /// <summary>The variables of the language that exist for a shader.</summary>
    /// <param name="available">The extensions that the page has enabled.</param>
    public static IEnumerable<GlslVariable> Variables(GlslStage stage, GlslExtensions available, GlslResources resources)
    {
        int drawBuffers = available.HasFlag(GlslExtensions.DrawBuffers) ? resources.DrawBuffers : 1;
        if (stage == GlslStage.Vertex)
        {
            yield return new GlslVariable("gl_Position", Vec4, GlslPrecision.High, GlslVariableKind.BuiltInOutput);
            yield return new GlslVariable("gl_PointSize", GlslType.Float, GlslPrecision.Medium, GlslVariableKind.BuiltInOutput);
        }
        else
        {
            yield return new GlslVariable("gl_FragCoord", Vec4, GlslPrecision.Medium, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_FrontFacing", GlslType.Bool, GlslPrecision.None, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_PointCoord", Vec2, GlslPrecision.Medium, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_FragColor", Vec4, GlslPrecision.Medium, GlslVariableKind.BuiltInOutput);
            yield return new GlslVariable("gl_FragData", Vec4.ArrayOf(drawBuffers), GlslPrecision.Medium, GlslVariableKind.BuiltInOutput);
            if (available.HasFlag(GlslExtensions.FragmentDepth))
            {
                yield return new GlslVariable("gl_FragDepthEXT", GlslType.Float, GlslPrecision.High, GlslVariableKind.BuiltInOutput)
                {
                    Extension = GlslExtensions.FragmentDepth,
                };
            }
        }

        var depthRange = new GlslStructure("gl_DepthRangeParameters");
        foreach (string field in (string[])["near", "far", "diff"])
            depthRange.TryAdd(field, GlslType.Float, GlslPrecision.High);
        yield return new GlslVariable("gl_DepthRange", new GlslType(GlslBasicType.Structure, Structure: depthRange), GlslPrecision.None, GlslVariableKind.BuiltInInput);

        yield return Constant("gl_MaxVertexAttribs", resources.VertexAttribs);
        yield return Constant("gl_MaxVertexUniformVectors", resources.VertexUniformVectors);
        yield return Constant("gl_MaxVaryingVectors", resources.VaryingVectors);
        yield return Constant("gl_MaxVertexTextureImageUnits", resources.VertexTextureImageUnits);
        yield return Constant("gl_MaxCombinedTextureImageUnits", resources.CombinedTextureImageUnits);
        yield return Constant("gl_MaxTextureImageUnits", resources.TextureImageUnits);
        yield return Constant("gl_MaxFragmentUniformVectors", resources.FragmentUniformVectors);
        yield return Constant("gl_MaxDrawBuffers", drawBuffers);
    }

    private static GlslVariable Constant(string name, int value) =>
        new(name, GlslType.Int, GlslPrecision.Medium, GlslVariableKind.Constant) { Value = GlslConstant.From(value) };

    private static FrozenDictionary<GlslSignature, GlslBuiltInFunction> BuildFunctions()
    {
        var functions = new Dictionary<GlslSignature, GlslBuiltInFunction>();
        AddNumberFunctions(functions);
        AddVectorFunctions(functions);
        AddTextureFunctions(functions);
        return functions.ToFrozenDictionary();
    }

    /// <summary>
    /// Functions that treat each component by itself (8.1 to 8.3). Where the specification calls a
    /// result undefined, browsers fold it to zero.
    /// </summary>
    private static void AddNumberFunctions(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);

            One("radians", x => x * RadiansPerDegree);
            One("degrees", x => x * DegreesPerRadian);
            One("sin", MathF.Sin);
            One("cos", MathF.Cos);
            One("tan", MathF.Tan);
            One("asin", x => MathF.Abs(x) > 1 ? 0 : MathF.Asin(x));
            One("acos", x => MathF.Abs(x) > 1 ? 0 : MathF.Acos(x));
            One("atan", MathF.Atan);
            Two("atan", (y, x) => y == 0 && x == 0 ? 0 : MathF.Atan2(y, x));

            Two("pow", (x, y) => x < 0 || (x == 0 && y <= 0) ? 0 : MathF.Pow(x, y));
            One("exp", MathF.Exp);
            One("log", x => x <= 0 ? 0 : MathF.Log(x));
            One("exp2", x => MathF.Pow(2, x));
            One("log2", x => x <= 0 ? 0 : MathF.Log2(x));
            One("sqrt", x => x < 0 ? 0 : MathF.Sqrt(x));
            One("inversesqrt", x => x <= 0 ? 0 : 1 / MathF.Sqrt(x));

            One("abs", MathF.Abs);
            One("sign", x => x > 0 ? 1 : x < 0 ? -1 : 0);
            One("floor", MathF.Floor);
            One("ceil", MathF.Ceiling);
            One("fract", x => x - MathF.Floor(x));
            Two("mod", (x, y) => x - (y * MathF.Floor(x / y)));
            Two("min", (x, y) => y < x ? y : x);
            Two("max", (x, y) => x < y ? y : x);
            Two("step", (edge, x) => x < edge ? 0 : 1);
            Three("clamp", type, type, type, Clamp);
            Three("mix", type, type, type, Mix);
            Three("smoothstep", type, type, type, SmoothStep);
            foreach (string name in (string[])["dFdx", "dFdy", "fwidth"])
                functions.Add(new GlslSignature(name, [type]), new GlslBuiltInFunction(type, GlslStage.Fragment, GlslExtensions.StandardDerivatives, null));

            // Some of them also take one number that goes with every component.
            if (size > 1)
            {
                GlslType one = GlslType.Float;
                TwoOf("mod", type, one, (x, y) => x - (y * MathF.Floor(x / y)));
                TwoOf("min", type, one, (x, y) => y < x ? y : x);
                TwoOf("max", type, one, (x, y) => x < y ? y : x);
                TwoOf("step", one, type, (edge, x) => x < edge ? 0 : 1);
                Three("clamp", type, one, one, Clamp);
                Three("mix", type, type, one, Mix);
                Three("smoothstep", one, one, type, SmoothStep);
            }

            void One(string name, Func<float, float> calculate) => Add(name, [type], (x, _, _) => calculate(x));
            void Two(string name, Func<float, float, float> calculate) => TwoOf(name, type, type, calculate);
            void TwoOf(string name, GlslType first, GlslType second, Func<float, float, float> calculate) => Add(name, [first, second], (x, y, _) => calculate(x, y));
            void Three(string name, GlslType first, GlslType second, GlslType third, Func<float, float, float, float> calculate) => Add(name, [first, second, third], calculate);
            void Add(string name, GlslType[] parameters, Func<float, float, float, float> calculate) =>
                functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(type, null, GlslExtensions.None, arguments => ForEachComponent(type, arguments, calculate)));
        }
    }

    private static float Clamp(float x, float low, float high) => low > high ? 0 : MathF.Min(MathF.Max(x, low), high);

    private static float Mix(float x, float y, float a) => (x * (1 - a)) + (y * a);

    private static float SmoothStep(float low, float high, float x)
    {
        if (low >= high)
            return 0;
        float t = Clamp((x - low) / (high - low), 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>Functions that look at all components together (8.4 to 8.6).</summary>
    private static void AddVectorFunctions(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (int size = 1; size <= 4; size++)
        {
            GlslType type = GlslType.Vector(GlslBasicType.Float, size);
            Add("length", GlslType.Float, [type], a => GlslConstant.From(Length(a[0])));
            Add("distance", GlslType.Float, [type, type], a => GlslConstant.From(Length(GlslArithmetic.Apply(GlslTokenKind.Minus, type, a[0], a[1]))));
            Add("dot", GlslType.Float, [type, type], a => GlslConstant.From(Dot(a[0], a[1])));
            Add("normalize", type, [type], a =>
            {
                float length = Length(a[0]);
                return Make(type, i => length > 0 ? a[0].Float(i) / length : 0);
            });
            Add("faceforward", type, [type, type, type], a =>
            {
                float side = Dot(a[2], a[1]) < 0 ? 1 : -1;
                return Make(type, i => side * a[0].Float(i));
            });
            Add("reflect", type, [type, type], a =>
            {
                float twice = 2 * Dot(a[1], a[0]);
                return Make(type, i => a[0].Float(i) - (twice * a[1].Float(i)));
            });
            Add("refract", type, [type, type, GlslType.Float], a =>
            {
                float eta = a[2].Float(0);
                float dot = Dot(a[1], a[0]);
                float k = 1 - (eta * eta * (1 - (dot * dot)));
                return Make(type, i => k < 0 ? 0 : (eta * a[0].Float(i)) - (((eta * dot) + MathF.Sqrt(k)) * a[1].Float(i)));
            });
        }

        Add("cross", Vec3, [Vec3, Vec3], a => Make(Vec3, i =>
        {
            int next = (i + 1) % 3;
            int last = (i + 2) % 3;
            return (a[0].Float(next) * a[1].Float(last)) - (a[1].Float(next) * a[0].Float(last));
        }));

        for (int size = 2; size <= 4; size++)
        {
            GlslType matrix = GlslType.Matrix(size);
            Add("matrixCompMult", matrix, [matrix, matrix], a => Make(matrix, i => a[0].Float(i) * a[1].Float(i)));

            GlslType truth = GlslType.Vector(GlslBasicType.Bool, size);
            foreach (GlslBasicType basic in (GlslBasicType[])[GlslBasicType.Float, GlslBasicType.Int])
            {
                Compare("lessThan", basic, (a, b, i) => GlslArithmetic.IsLess(a, b, i));
                Compare("lessThanEqual", basic, (a, b, i) => !GlslArithmetic.IsLess(b, a, i));
                Compare("greaterThan", basic, (a, b, i) => GlslArithmetic.IsLess(b, a, i));
                Compare("greaterThanEqual", basic, (a, b, i) => !GlslArithmetic.IsLess(a, b, i));
            }

            foreach (GlslBasicType basic in (GlslBasicType[])[GlslBasicType.Float, GlslBasicType.Int, GlslBasicType.Bool])
            {
                Compare("equal", basic, (a, b, i) => GlslArithmetic.IsEqual(a, b, i, basic));
                Compare("notEqual", basic, (a, b, i) => !GlslArithmetic.IsEqual(a, b, i, basic));
            }

            Add("any", GlslType.Bool, [truth], a => GlslConstant.From(a[0].Bits.Contains(1)));
            Add("all", GlslType.Bool, [truth], a => GlslConstant.From(!a[0].Bits.Contains(0)));
            Add("not", truth, [truth], a => GlslArithmetic.Apply(GlslTokenKind.Not, a[0]));

            void Compare(string name, GlslBasicType basic, Func<GlslConstant, GlslConstant, int, bool> holds)
            {
                GlslType type = GlslType.Vector(basic, truth.Rows);
                Add(name, truth, [type, type], a =>
                {
                    var bits = new int[truth.Rows];
                    for (int i = 0; i < bits.Length; i++)
                        bits[i] = holds(a[0], a[1], i) ? 1 : 0;
                    return new GlslConstant(truth, bits);
                });
            }
        }

        void Add(string name, GlslType result, GlslType[] parameters, Func<GlslConstant[], GlslConstant> evaluate) =>
            functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(result, null, GlslExtensions.None, evaluate));
    }

    /// <summary>
    /// Functions that read a texture (8.7, and EXT_shader_texture_lod). A fragment shader can shift the
    /// level of detail, a vertex shader can name it, and with the extension a fragment shader can too.
    /// </summary>
    private static void AddTextureFunctions(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        var flat = new GlslType(GlslBasicType.Sampler2D);
        var cube = new GlslType(GlslBasicType.SamplerCube);
        foreach ((string name, GlslType sampler, GlslType coordinates, GlslType gradient) in
                 ((string, GlslType, GlslType, GlslType)[])[("texture2D", flat, Vec2, Vec2), ("texture2DProj", flat, Vec3, Vec2), ("texture2DProj", flat, Vec4, Vec2), ("textureCube", cube, Vec3, Vec3)])
        {
            Add(name, [sampler, coordinates]);
            Add(name, [sampler, coordinates, GlslType.Float], GlslStage.Fragment);
            Add(name + "Lod", [sampler, coordinates, GlslType.Float], GlslStage.Vertex);
            Add(name + "LodEXT", [sampler, coordinates, GlslType.Float], GlslStage.Fragment, GlslExtensions.ShaderTextureLod);
            Add(name + "GradEXT", [sampler, coordinates, gradient, gradient], null, GlslExtensions.ShaderTextureLod);
        }

        void Add(string name, GlslType[] parameters, GlslStage? stage = null, GlslExtensions extension = GlslExtensions.None) =>
            functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(Vec4, stage, extension, null));
    }

    // ---- calculating -------------------------------------------------------------------------------

    private static GlslConstant ForEachComponent(GlslType type, GlslConstant[] arguments, Func<float, float, float, float> calculate)
    {
        return Make(type, i => calculate(Component(0, i), Component(1, i), Component(2, i)));

        float Component(int argument, int i) =>
            argument >= arguments.Length ? 0 : arguments[argument].Float(arguments[argument].Count == 1 ? 0 : i);
    }

    private static GlslConstant Make(GlslType type, Func<int, float> component)
    {
        var bits = new int[(int)type.Size];
        for (int i = 0; i < bits.Length; i++)
            bits[i] = BitConverter.SingleToInt32Bits(component(i));
        return new GlslConstant(type, bits);
    }

    private static float Dot(GlslConstant left, GlslConstant right)
    {
        float sum = 0;
        for (int i = 0; i < left.Count; i++)
            sum += left.Float(i) * right.Float(i);
        return sum;
    }

    private static float Length(GlslConstant vector) => MathF.Sqrt(Dot(vector, vector));
}
