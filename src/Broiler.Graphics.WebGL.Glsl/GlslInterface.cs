using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// What a shader shares with the page and with the other shader of a program (roadmap M4-6). This is all
/// that is needed of it once it has been written for the driver, so its tree can be forgotten.
/// </summary>
/// <param name="Attributes">As declared, whether they are used or not, and so are the next two.</param>
/// <param name="BuiltIns">The variables of the language.</param>
/// <param name="ColorOutputs">The number of buffers that a fragment shader draws to.</param>
internal sealed record GlslInterface(
    IReadOnlyList<GlslVariable> Attributes,
    IReadOnlyList<GlslVariable> Uniforms,
    IReadOnlyList<GlslVariable> Varyings,
    IReadOnlyList<GlslVariable> BuiltIns,
    int ColorOutputs)
{
    /// <summary>Describes a shader that has no error.</summary>
    public static GlslInterface Of(GlslShader shader, GlslResources resources)
    {
        GlslVariable[] Declared(GlslVariableKind kind) => [.. shader.Globals.Where(variable => variable.Kind == kind)];
        bool hasColor = shader.BuiltIns.Any(variable => variable is { IsActive: true, Name: "gl_FragColor" or "gl_FragData" });
        return new GlslInterface(
            Declared(GlslVariableKind.Attribute), Declared(GlslVariableKind.Uniform), Declared(GlslVariableKind.Varying), shader.BuiltIns,
            hasColor ? shader.DrawBuffers(resources) : 0);
    }

    /// <summary>The active uniforms. <c>gl_DepthRange</c> is one as well (GLSL ES 1.00, 7.5).</summary>
    public IEnumerable<GlslVariable> ActiveUniforms => Uniforms.Append(BuiltIn("gl_DepthRange")).Where(variable => variable.IsActive);

    public GlslVariable BuiltIn(string name) => BuiltIns.First(variable => variable.Name == name);

    /// <summary>
    /// Takes a variable apart the way OpenGL does: a structure into its fields, and an array of structures
    /// into its elements (OpenGL ES 2.0, 2.10.4). This is only for variables that have been found to fit
    /// into a program, because others could have billions of parts.
    /// </summary>
    public static IEnumerable<GlslActiveVariable> PartsOf(GlslVariable variable) =>
        PartsOf(variable.Name, variable.IsBuiltIn ? variable.Name : GlslNames.ForDriver(variable), variable.Type, variable.IsBuiltIn);

    private static IEnumerable<GlslActiveVariable> PartsOf(string name, string driverName, GlslType type, bool isBuiltIn)
    {
        if (type.Structure is null)
        {
            string first = type.IsArray ? "[0]" : "";
            return [new GlslActiveVariable(name + first, driverName + first, NumberOf(type), Math.Max(type.ArraySize, 1))];
        }

        if (type.IsArray)
        {
            return Enumerable.Range(0, type.ArraySize).SelectMany(i =>
            {
                string element = string.Create(CultureInfo.InvariantCulture, $"[{i}]");
                return PartsOf(name + element, driverName + element, type.Element, isBuiltIn);
            });
        }

        return type.Structure.Fields.SelectMany(field =>
            PartsOf($"{name}.{field.Name}", $"{driverName}.{(isBuiltIn ? field.Name : GlslNames.ForDriver(field.Name))}", field.Type, isBuiltIn));
    }

    /// <summary>OpenGL's number for a type, or for the type of an array's elements.</summary>
    private static uint NumberOf(GlslType type) => (type.Basic, type.Columns, type.Rows) switch
    {
        (GlslBasicType.Float, 1, 1) => 0x1406,
        (GlslBasicType.Float, 1, var rows) => 0x8B50 + (uint)rows - 2,
        (GlslBasicType.Float, var columns, _) => 0x8B5A + (uint)columns - 2,
        (GlslBasicType.Int, _, 1) => 0x1404,
        (GlslBasicType.Int, _, var rows) => 0x8B53 + (uint)rows - 2,
        (GlslBasicType.Bool, _, 1) => 0x8B56,
        (GlslBasicType.Bool, _, var rows) => 0x8B57 + (uint)rows - 2,
        (GlslBasicType.Sampler2D, _, _) => 0x8B5E,
        (GlslBasicType.SamplerCube, _, _) => 0x8B60,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Neither an attribute nor a uniform can be of this type."),
    };
}
