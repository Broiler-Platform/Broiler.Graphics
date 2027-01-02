using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// What a shader shares with the page and with the other shader of a program (roadmap M4-6). This is all
/// that is needed of it once it has been written for the driver, so its tree can be forgotten.
/// </summary>
/// <param name="Attributes">As declared, whether they are used or not, and so are all others.</param>
/// <param name="Uniforms">Those that are not in a block.</param>
/// <param name="Outputs">What a fragment shader in GLSL ES 3.00 gives to the buffers, if it is used.</param>
/// <param name="BuiltIns">The variables of the language.</param>
/// <param name="ColorOutputs">The number of buffers that a fragment shader draws to, or one more than the last of them.</param>
internal sealed record GlslInterface(
    GlslVersion Version,
    IReadOnlyList<GlslVariable> Attributes,
    IReadOnlyList<GlslVariable> Uniforms,
    IReadOnlyList<GlslUniformBlock> Blocks,
    IReadOnlyList<GlslVariable> Varyings,
    IReadOnlyList<GlslVariable> Outputs,
    IReadOnlyList<GlslVariable> BuiltIns,
    int ColorOutputs)
{
    /// <summary>Describes a shader that has no error.</summary>
    public static GlslInterface Of(GlslShader shader, GlslResources resources)
    {
        GlslVariable[] Declared(GlslVariableKind kind) => [.. shader.Globals.Where(variable => variable.Kind == kind && variable.Block is null)];
        bool hasColor = shader.BuiltIns.Any(variable => variable is { IsActive: true, Name: "gl_FragColor" or "gl_FragData" });
        GlslVariable[] outputs = [.. Declared(GlslVariableKind.Output).Where(variable => variable.IsActive)];
        return new GlslInterface(
            shader.Syntax.Version, Declared(GlslVariableKind.Attribute), Declared(GlslVariableKind.Uniform), shader.Blocks, Declared(GlslVariableKind.Varying), outputs, shader.BuiltIns,
            hasColor ? shader.DrawBuffers(resources) : outputs.Select(output => (output.Location ?? 0) + Math.Max(output.Type.ArraySize, 1)).DefaultIfEmpty(0).Max());
    }

    /// <summary>
    /// The attributes that the shader uses. The two that OpenGL ES 3.0 fills in by itself count as well, if they are used.
    /// </summary>
    public IEnumerable<GlslVariable> ActiveAttributes =>
        Attributes.Concat(BuiltIns.Where(variable => variable.Name is "gl_VertexID" or "gl_InstanceID")).Where(variable => variable.IsActive);

    /// <summary>The active uniforms. <c>gl_DepthRange</c> is one as well (GLSL ES 1.00, 7.5).</summary>
    public IEnumerable<GlslVariable> ActiveUniforms => Uniforms.Append(BuiltIn("gl_DepthRange")).Where(variable => variable.IsActive);

    public GlslVariable BuiltIn(string name) => BuiltIns.First(variable => variable.Name == name);

    /// <summary>
    /// Takes a variable apart the way OpenGL does: a structure into its fields, and an array of structures
    /// into its elements (OpenGL ES 2.0, 2.10.4). This is only for variables that have been found to fit
    /// into a program, because others could have billions of parts.
    /// </summary>
    public static IEnumerable<GlslActiveVariable> PartsOf(GlslVariable variable) =>
        PartsOf(new Part(variable.Name, variable.IsBuiltIn ? variable.Name : GlslNames.ForDriver(variable), variable.Type, null), variable.IsBuiltIn)
            .Select(part => part with { Location = variable.Location });

    /// <summary>
    /// Does the same with a block of uniforms, and says where each stands in the buffer. All elements of an array of blocks
    /// are alike, so a page finds the uniforms only once.
    /// </summary>
    /// <param name="index">The number of the block in the program.</param>
    public static IEnumerable<GlslActiveVariable> PartsOf(GlslUniformBlock block, int index)
    {
        (string start, string driverStart) = block.HasInstanceName ? (block.Name + ".", GlslNames.ForDriver(block) + ".") : ("", "");
        return GlslBlockLayout.PlacesOf(block.Fields, isRowMajor: false).SelectMany(item => PartsOf(
            new Part(start + item.Field.Name, driverStart + GlslNames.ForDriver(item.Field.Name), item.Field.Type, new GlslBlockPlace(index, item.Offset, 0, 0, item.Field.IsRowMajor)),
            isBuiltIn: false));
    }

    private static IEnumerable<GlslActiveVariable> PartsOf(Part part, bool isBuiltIn)
    {
        GlslType type = part.Type;
        bool isRowMajor = part.Place?.IsRowMajor ?? false;
        if (type.Structure is null)
        {
            string first = type.IsArray ? "[0]" : "";
            return
            [
                new GlslActiveVariable(part.Name + first, part.DriverName + first, NumberOf(type), Math.Max(type.ArraySize, 1))
                {
                    Place = part.Place is not { } place ? null : place with
                    {
                        ArrayStride = type.IsArray ? GlslBlockLayout.StrideOf(type, isRowMajor) : 0,
                        MatrixStride = GlslBlockLayout.StrideOfMatrix(type),
                        IsRowMajor = isRowMajor && type.Columns > 1,
                    },
                },
            ];
        }

        if (type.IsArray)
        {
            int stride = part.Place is null ? 0 : GlslBlockLayout.StrideOf(type, isRowMajor);
            return Enumerable.Range(0, type.ArraySize).SelectMany(i =>
            {
                string element = string.Create(CultureInfo.InvariantCulture, $"[{i}]");
                return PartsOf(new Part(part.Name + element, part.DriverName + element, type.Element, part.MovedBy(i * stride)), isBuiltIn);
            });
        }

        return GlslBlockLayout.PlacesOf(type.Structure, isRowMajor).SelectMany(item => PartsOf(
            new Part($"{part.Name}.{item.Field.Name}", $"{part.DriverName}.{(isBuiltIn ? item.Field.Name : GlslNames.ForDriver(item.Field.Name))}", item.Field.Type, part.MovedBy(item.Offset)),
            isBuiltIn));
    }

    /// <param name="Place">Where it starts, if it is in a block.</param>
    private readonly record struct Part(string Name, string DriverName, GlslType Type, GlslBlockPlace? Place)
    {
        public GlslBlockPlace? MovedBy(int bytes) => Place is { } place ? place with { Offset = place.Offset + bytes } : null;
    }

    /// <summary>Whether one of OpenGL's numbers for types is that of a sampler.</summary>
    public static bool IsSampler(uint number) => number is 0x8B5E or 0x8B5F or 0x8B60 or 0x8B62 or 0x8DC1 or 0x8DC4 or 0x8DC5 or (>= 0x8DCA and <= 0x8DD7);

    /// <summary>OpenGL's number for a type, or for the type of an array's elements.</summary>
    public static uint NumberOf(GlslType type) => (type.Basic, type.Columns, type.Rows) switch
    {
        (GlslBasicType.Float, 1, 1) => 0x1406,
        (GlslBasicType.Float, 1, var rows) => 0x8B50 + (uint)rows - 2,
        (GlslBasicType.Float, var columns, var rows) when columns == rows => 0x8B5A + (uint)columns - 2,

        // mat2x3, mat2x4, mat3x2, mat3x4, mat4x2, mat4x3.
        (GlslBasicType.Float, var columns, var rows) => 0x8B65 + (2 * ((uint)columns - 2)) + (uint)rows - (rows > columns ? 3u : 2u),
        (GlslBasicType.Int, _, 1) => 0x1404,
        (GlslBasicType.Int, _, var rows) => 0x8B53 + (uint)rows - 2,
        (GlslBasicType.UInt, _, 1) => 0x1405,
        (GlslBasicType.UInt, _, var rows) => 0x8DC6 + (uint)rows - 2,
        (GlslBasicType.Bool, _, 1) => 0x8B56,
        (GlslBasicType.Bool, _, var rows) => 0x8B57 + (uint)rows - 2,
        (GlslBasicType.Sampler2D, _, _) => 0x8B5E,
        (GlslBasicType.SamplerCube, _, _) => 0x8B60,
        (GlslBasicType.Sampler3D, _, _) => 0x8B5F,
        (GlslBasicType.Sampler2DArray, _, _) => 0x8DC1,
        (GlslBasicType.Sampler2DShadow, _, _) => 0x8B62,
        (GlslBasicType.SamplerCubeShadow, _, _) => 0x8DC5,
        (GlslBasicType.Sampler2DArrayShadow, _, _) => 0x8DC4,
        (GlslBasicType.ISampler2D, _, _) => 0x8DCA,
        (GlslBasicType.ISamplerCube, _, _) => 0x8DCC,
        (GlslBasicType.ISampler3D, _, _) => 0x8DCB,
        (GlslBasicType.ISampler2DArray, _, _) => 0x8DCF,
        (GlslBasicType.USampler2D, _, _) => 0x8DD2,
        (GlslBasicType.USamplerCube, _, _) => 0x8DD4,
        (GlslBasicType.USampler3D, _, _) => 0x8DD3,
        (GlslBasicType.USampler2DArray, _, _) => 0x8DD7,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No variable of a program can be of this type."),
    };
}
