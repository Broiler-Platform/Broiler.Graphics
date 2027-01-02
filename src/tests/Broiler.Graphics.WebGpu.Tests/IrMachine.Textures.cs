using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A texture for an <see cref="IrMachine"/>. Until a shader writes a texel, this has its own place in it.</summary>
/// <param name="size">How many texels the first level has in each dimension.</param>
/// <param name="layers">How many of these there are. Each has all levels.</param>
internal sealed class MachineTexture(uint[] size, uint layers = 1, uint levels = 1, uint samples = 1)
{
    public uint Layers { get; } = layers;

    public uint Levels { get; } = levels;

    public uint Samples { get; } = samples;

    /// <summary>What shaders have written, in this order: the place with the layer behind it, and the texel.</summary>
    public List<(string Place, string Texel)> Written { get; } = [];

    public uint[] GetSize(uint level) => Array.ConvertAll(size, length => Math.Max(length >> (int)level, 1));
}

// Functions for textures that need no sampler.
internal sealed partial class IrMachine
{
    /// <summary>Calls a function for a texture. If a shader asks for something that is not there, it gets the last one that is there, and it writes nothing.</summary>
    private object CallTexture(IrBuiltInCall call, MachineTexture texture, object[] operands)
    {
        bool isStore = call.Function == BuiltInFunction.TextureStore;
        switch (call.Function)
        {
            case BuiltInFunction.TextureNumLayers:
                return texture.Layers;
            case BuiltInFunction.TextureNumLevels:
                return texture.Levels;
            case BuiltInFunction.TextureNumSamples:
                return texture.Samples;
            case BuiltInFunction.TextureDimensions:
                return Box(texture.GetSize(Limit(IrRisks.MipLevels, operands.Length > 1 ? (uint)operands[1] : 0, texture.Levels, "level")));
            case not (BuiltInFunction.TextureLoad or BuiltInFunction.TextureStore):
                return CallOther?.Invoke(call, operands) ?? throw new NotSupportedException($"This machine cannot call '{call.Function}'.");
        }

        // A texel has a place. Then there can be a layer, and a sample or a level. What a shader writes is the last one.
        IrType type = call.Operands[0].Type;
        bool hasLayers = type is IrTextureType { Dimension: TextureDimension.D2Array } or IrStorageTextureType { Dimension: TextureDimension.D2Array };
        bool hasSamples = type is IrTextureType { IsMultisampled: true };
        uint[] place = operands[1] is object[] parts ? [.. parts.Cast<uint>()] : [(uint)operands[1]];
        uint layer = hasLayers ? (uint)operands[2] : 0, last = type is IrTextureType ? (uint)operands[^1] : 0;
        last = hasSamples ? Limit(IrRisks.Texels, last, texture.Samples, "sample") : Limit(IrRisks.MipLevels, last, texture.Levels, "level");
        uint[] size = texture.GetSize(hasSamples ? 0 : last), near = [.. place.Zip(size, (number, count) => Limit(IrRisks.Texels, number, count, "texel"))];
        uint nearLayer = Limit(IrRisks.Texels, layer, texture.Layers, "layer");
        if (isStore)
        {
            if (place.SequenceEqual(near) && layer == nearLayer)
                texture.Written.Add((string.Join(' ', [.. place, layer]), string.Join(' ', (object[])operands[^1])));
            return null!;
        }

        // Each channel of a texel says something about its place. If there is only one channel, this has all of it.
        ShaderScalar kind = (call.Type is IrVectorType vector ? vector.Kind : call.Type.Scalar)!.Value;
        uint row = near.ElementAtOrDefault(1) + 100 * near.ElementAtOrDefault(2);
        uint[] texel = [near[0], row, nearLayer, last];
        return call.Type is IrVectorType ? Box(Array.ConvertAll(texel, number => GetBits(kind, number))) : GetBits(kind, near[0] + 100 * row + 10_000 * nearLayer + 100_000 * last);

        uint Limit(IrRisks risk, uint number, uint count, string what)
        {
            Watch(risk, number < count, $"A shader asks for {what} {number}, and there are {count}.");
            return Math.Min(number, count - 1);
        }

        static object Box(uint[] numbers) => numbers is [var only] ? only : Array.ConvertAll(numbers, number => (object)number);
    }
}
