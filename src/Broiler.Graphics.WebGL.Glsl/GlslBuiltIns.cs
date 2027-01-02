using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>A function of the language, for one combination of arguments.</summary>
/// <param name="Stage">The only kind of shader that has it, or null.</param>
/// <param name="Extension">The extension that brings it.</param>
/// <param name="Evaluate">Works out the result for known arguments. Null if that cannot be done without
/// running the shader.</param>
internal sealed record GlslBuiltInFunction(
    GlslType ReturnType, GlslStage? Stage, GlslExtensions Extension, Func<GlslConstant[], GlslConstant>? Evaluate)
{
    /// <summary>The argument that the function writes to, or -1. Only <c>modf</c> has one.</summary>
    public int OutputArgument { get; init; } = -1;

    /// <summary>The argument that moves the place in a texture by a few pixels, and has to be constant. -1 without one.</summary>
    public int OffsetArgument { get; init; } = -1;
}

/// <summary>
/// The variables and functions of both versions of the language (specifications, chapters 7 and 8) and of the WebGL extensions.
/// </summary>
internal static partial class GlslBuiltIns
{
    public const string PointSizeName = "gl_PointSize";

    /// <summary><c>gl_DrawID</c> of <c>GL_ANGLE_multi_draw</c></summary>
    public const string DrawNumberName = "gl_DrawID";

    private static readonly GlslType Vec2 = GlslType.Vector(GlslBasicType.Float, 2);
    private static readonly GlslType Vec3 = GlslType.Vector(GlslBasicType.Float, 3);
    private static readonly GlslType Vec4 = GlslType.Vector(GlslBasicType.Float, 4);

    /// <summary>
    /// In GLSL ES 3.00, a shader cannot define functions of its own under a name that the language uses (4.2.3). Browsers
    /// forget to check it for these, so there can be pages that do it.
    /// </summary>
    private static readonly FrozenSet<string> FreeNames =
        FrozenSet.ToFrozenSet(["mix", "textureSize", "texture", "textureLod", "texelFetch", "textureGrad"], StringComparer.Ordinal);

    private static readonly FrozenDictionary<GlslSignature, GlslBuiltInFunction> Es100 = BuildEs100();
    private static readonly FrozenDictionary<GlslSignature, GlslBuiltInFunction> Es300 = BuildEs300();
    private static readonly FrozenSet<string> TakenNames = Es300.Where(function => function.Value.Stage is null).Select(function => function.Key.Name)
        .Except(FreeNames).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The function of the language with this signature, if a shader of this kind has one. It counts as
    /// existing when the page has enabled its extension, even if the shader has not.
    /// </summary>
    public static GlslBuiltInFunction? Find(GlslSignature signature, GlslStage stage, GlslVersion version, GlslExtensions available)
    {
        return (version == GlslVersion.Es300 ? Es300 : Es100).TryGetValue(signature, out GlslBuiltInFunction? function)
            && (function.Stage ?? stage) == stage && available.HasFlag(function.Extension)
            ? function
            : null;
    }

    /// <summary>
    /// Whether the language keeps a shader from defining a function. In GLSL ES 1.00, other types of parameters are enough
    /// to make it another function (6.1). In GLSL ES 3.00, only the name counts.
    /// </summary>
    public static bool IsTaken(GlslSignature signature, GlslStage stage, GlslVersion version, GlslExtensions available) => version == GlslVersion.Es100
        ? Find(signature, stage, version, available) is not null
        : TakenNames.Contains(signature.Name) || (stage == GlslStage.Fragment && signature.Name is "dFdx" or "dFdy" or "fwidth");

    /// <summary>The variables of the language that exist for a shader.</summary>
    /// <param name="available">The extensions that the page has enabled.</param>
    public static IEnumerable<GlslVariable> Variables(GlslStage stage, GlslVersion version, GlslExtensions available, GlslResources resources) =>
        (version == GlslVersion.Es300 ? VariablesOfEs300(stage, resources) : VariablesOfEs100(stage, available, resources)).Append(DepthRange())
            .Concat(stage == GlslStage.Vertex && available.HasFlag(GlslExtensions.MultiDraw) ? [DrawNumber()] : []);

    private static IEnumerable<GlslVariable> VariablesOfEs100(GlslStage stage, GlslExtensions available, GlslResources resources)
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

        yield return Constant("gl_MaxVertexAttribs", resources.VertexAttribs);
        yield return Constant("gl_MaxVertexUniformVectors", resources.VertexUniformVectors);
        yield return Constant("gl_MaxVaryingVectors", resources.VaryingVectors);
        yield return Constant("gl_MaxVertexTextureImageUnits", resources.VertexTextureImageUnits);
        yield return Constant("gl_MaxCombinedTextureImageUnits", resources.CombinedTextureImageUnits);
        yield return Constant("gl_MaxTextureImageUnits", resources.TextureImageUnits);
        yield return Constant("gl_MaxFragmentUniformVectors", resources.FragmentUniformVectors);

        // In WebGL 2, this is the number of the context, although a shader in the old language has only one output.
        yield return Constant("gl_MaxDrawBuffers", resources.IsWebGL2 ? resources.DrawBuffers : drawBuffers);
    }

    private static IEnumerable<GlslVariable> VariablesOfEs300(GlslStage stage, GlslResources resources)
    {
        if (stage == GlslStage.Vertex)
        {
            yield return new GlslVariable("gl_VertexID", GlslType.Int, GlslPrecision.High, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_InstanceID", GlslType.Int, GlslPrecision.High, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_Position", Vec4, GlslPrecision.High, GlslVariableKind.BuiltInOutput);
            yield return new GlslVariable("gl_PointSize", GlslType.Float, GlslPrecision.High, GlslVariableKind.BuiltInOutput);
        }
        else
        {
            yield return new GlslVariable("gl_FragCoord", Vec4, GlslPrecision.High, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_FrontFacing", GlslType.Bool, GlslPrecision.None, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_PointCoord", Vec2, GlslPrecision.Medium, GlslVariableKind.BuiltInInput);
            yield return new GlslVariable("gl_FragDepth", GlslType.Float, GlslPrecision.High, GlslVariableKind.BuiltInOutput);
        }

        yield return Constant("gl_MaxVertexAttribs", resources.VertexAttribs);
        yield return Constant("gl_MaxVertexUniformVectors", resources.VertexUniformVectors);
        yield return Constant("gl_MaxVertexOutputVectors", resources.VertexOutputVectors);
        yield return Constant("gl_MaxFragmentInputVectors", resources.FragmentInputVectors);
        yield return Constant("gl_MaxVertexTextureImageUnits", resources.VertexTextureImageUnits);
        yield return Constant("gl_MaxCombinedTextureImageUnits", resources.CombinedTextureImageUnits);
        yield return Constant("gl_MaxTextureImageUnits", resources.TextureImageUnits);
        yield return Constant("gl_MaxFragmentUniformVectors", resources.FragmentUniformVectors);
        yield return Constant("gl_MaxDrawBuffers", resources.DrawBuffers);
        yield return Constant("gl_MinProgramTexelOffset", resources.MinTexelOffset);
        yield return Constant("gl_MaxProgramTexelOffset", resources.MaxTexelOffset);
    }

    /// <summary>Which of many draws in one call this is. The layer sets it, because OpenGL ES 3.0 has no such thing.</summary>
    private static GlslVariable DrawNumber() =>
        new(DrawNumberName, GlslType.Int, GlslPrecision.High, GlslVariableKind.BuiltInInput) { Extension = GlslExtensions.MultiDraw };

    private static GlslVariable DepthRange()
    {
        var parameters = new GlslStructure("gl_DepthRangeParameters");
        foreach (string field in (string[])["near", "far", "diff"])
            parameters.TryAdd(field, GlslType.Float, GlslPrecision.High);
        return new GlslVariable("gl_DepthRange", new GlslType(GlslBasicType.Structure, Structure: parameters), GlslPrecision.None, GlslVariableKind.BuiltInInput);
    }

    private static GlslVariable Constant(string name, int value) =>
        new(name, GlslType.Int, GlslPrecision.Medium, GlslVariableKind.Constant) { Value = GlslConstant.From(value) };
}
