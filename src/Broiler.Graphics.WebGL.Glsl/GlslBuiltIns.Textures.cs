using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

internal static partial class GlslBuiltIns
{
    /// <summary>
    /// Functions of GLSL ES 1.00 that read a texture (8.7, and EXT_shader_texture_lod). A fragment shader can shift the
    /// level of detail, a vertex shader can name it, and with the extension a fragment shader can too.
    /// </summary>
    private static void AddTextureFunctionsOfEs100(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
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

    /// <summary>What the functions for a kind of texture take and give, apart from the type of its numbers.</summary>
    /// <param name="Coordinates">Numbers that it takes to find a place. For a shadow, one of them is the depth to compare with.</param>
    /// <param name="Plane">Numbers that gradients and offsets have. The layer of an array is none of them.</param>
    /// <param name="Size">Numbers that the size of the texture has.</param>
    /// <param name="Projections">Coordinates that the functions which divide by the last one take.</param>
    private readonly record struct TextureShape(int Coordinates, int Plane, int Size, params int[] Projections);

    private static TextureShape ShapeOf(GlslBasicType sampler) => sampler switch
    {
        GlslBasicType.Sampler2D or GlslBasicType.ISampler2D or GlslBasicType.USampler2D => new TextureShape(2, 2, 2, 3, 4),
        GlslBasicType.SamplerCube or GlslBasicType.ISamplerCube or GlslBasicType.USamplerCube => new TextureShape(3, 3, 2),
        GlslBasicType.Sampler3D or GlslBasicType.ISampler3D or GlslBasicType.USampler3D => new TextureShape(3, 3, 3, 4),
        GlslBasicType.Sampler2DShadow => new TextureShape(3, 2, 2, 4),
        GlslBasicType.SamplerCubeShadow => new TextureShape(4, 3, 2),
        GlslBasicType.Sampler2DArrayShadow => new TextureShape(4, 2, 3),
        _ => new TextureShape(3, 2, 3),
    };

    /// <summary>
    /// Functions of GLSL ES 3.00 that read a texture (8.8). Not every kind of texture has all of them: a cube has no
    /// offsets, and there are some gaps for shadows.
    /// </summary>
    private static void AddTextureFunctionsOfEs300(Dictionary<GlslSignature, GlslBuiltInFunction> functions)
    {
        for (GlslBasicType basic = GlslBasicType.Sampler2D; basic <= GlslBasicType.USampler2DArray; basic++)
        {
            var sampler = new GlslType(basic);
            TextureShape shape = ShapeOf(basic);
            bool isShadow = sampler.IsShadowSampler;
            bool isCube = basic is GlslBasicType.SamplerCube or GlslBasicType.SamplerCubeShadow or GlslBasicType.ISamplerCube or GlslBasicType.USamplerCube;
            bool isShadowOfArray = basic == GlslBasicType.Sampler2DArrayShadow;
            GlslType result = isShadow ? GlslType.Float : GlslType.Vector(sampler.SampledType, 4);
            GlslType place = GlslType.Vector(GlslBasicType.Float, shape.Coordinates);
            GlslType texel = GlslType.Vector(GlslBasicType.Int, shape.Coordinates);
            GlslType gradient = GlslType.Vector(GlslBasicType.Float, shape.Plane);
            GlslType offset = GlslType.Vector(GlslBasicType.Int, shape.Plane);
            (GlslType number, GlslType whole) = (GlslType.Float, GlslType.Int);

            Add("textureSize", GlslType.Vector(GlslBasicType.Int, shape.Size), [sampler, whole]);
            AddWithBias("texture", [sampler, place], !isShadowOfArray);
            Add("textureGrad", result, [sampler, place, gradient, gradient]);
            if (!(isShadow && isCube) && !isShadowOfArray)
                Add("textureLod", result, [sampler, place, number]);
            if (!isShadow && !isCube)
                Add("texelFetch", result, [sampler, texel, whole]);
            if (!isCube)
            {
                Add("textureGradOffset", result, [sampler, place, gradient, gradient, offset], 4);
                if (!isShadowOfArray)
                {
                    AddWithBias("textureOffset", [sampler, place, offset], true, 2);
                    Add("textureLodOffset", result, [sampler, place, number, offset], 3);
                }

                if (!isShadow)
                    Add("texelFetchOffset", result, [sampler, texel, whole, offset], 3);
            }

            foreach (int size in shape.Projections)
            {
                GlslType divided = GlslType.Vector(GlslBasicType.Float, size);
                AddWithBias("textureProj", [sampler, divided], true);
                AddWithBias("textureProjOffset", [sampler, divided, offset], true, 2);
                Add("textureProjLod", result, [sampler, divided, number]);
                Add("textureProjLodOffset", result, [sampler, divided, number, offset], 3);
                Add("textureProjGrad", result, [sampler, divided, gradient, gradient]);
                Add("textureProjGradOffset", result, [sampler, divided, gradient, gradient, offset], 4);
            }

            // Only a fragment shader has a level of detail that could be shifted.
            void AddWithBias(string name, GlslType[] parameters, bool canHaveBias, int offsetArgument = -1)
            {
                Add(name, result, parameters, offsetArgument);
                if (canHaveBias)
                    Add(name, result, [.. parameters, number], offsetArgument, GlslStage.Fragment);
            }
        }

        void Add(string name, GlslType result, GlslType[] parameters, int offsetArgument = -1, GlslStage? stage = null) =>
            functions.Add(new GlslSignature(name, parameters), new GlslBuiltInFunction(result, stage, GlslExtensions.None, null) { OffsetArgument = offsetArgument });
    }
}
