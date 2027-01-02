namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Texels, layers, samples and mip levels. Samplers see to this themselves, so it is only about functions that take a texel by its number.
internal sealed partial class Guards
{
    /// <summary>Has a shader read a texel that is there, or the size of a level that is there.</summary>
    private void GuardTexel(IrBuiltInCall call)
    {
        IrValue texture = call.Operands[0];
        bool isLoad = call.Function == BuiltInFunction.TextureLoad, hasLayers = isLoad && HasLayers(texture.Type);

        // The texel comes first, then the layer, and at last the level or the sample. Each texture has the latter two only if there are some.
        int last = (isLoad ? 2 : 1) + (hasLayers ? 1 : 0);
        bool hasSamples = texture.Type is IrTextureType { IsMultisampled: true };
        if (last < call.Operands.Count && IsGuarded(hasSamples ? IrRisks.Texels : IrRisks.MipLevels))
            call.ReplaceOperand(last, LimitNumber(call.Operands[last], texture, hasSamples ? BuiltInFunction.TextureNumSamples : BuiltInFunction.TextureNumLevels));
        if (!isLoad || !IsGuarded(IrRisks.Texels))
            return;
        if (hasLayers)
            call.ReplaceOperand(2, LimitNumber(call.Operands[2], texture, BuiltInFunction.TextureNumLayers));
        if (IsKnown(call.Operands[1], number => number == 0))
            return;

        // The size of the first level needs no mention of it.
        IrValue place = Unsigned(call.Operands[1]);
        IrValue[] level = hasSamples || last == call.Operands.Count || call.Operands[last] is IrScalarConstant { Bits: 0 } ? [] : [call.Operands[last]];
        IrValue size = Call(place.Type, BuiltInFunction.TextureDimensions, [texture, .. level]);
        call.ReplaceOperand(1, Least(place, Apply(IrOperator.Subtract, size, IrConstant.Repeat(place.Type, 1))));
    }

    /// <summary>Limits the number of a layer, a level or a sample. The first one is always there.</summary>
    /// <param name="count">What finds out how many there are.</param>
    private IrValue LimitNumber(IrValue number, IrValue texture, BuiltInFunction count) => number is IrScalarConstant { Bits: 0 } ? number
        : Least(Unsigned(number), Apply(IrOperator.Subtract, Call(IrScalarType.U32, count, texture), Number(1)));

    /// <summary>Has a shader write a texel only if it is there. Nothing else may change instead.</summary>
    private void GuardStore(IrBuiltInCall store)
    {
        IrValue texture = store.Operands[0], place = Unsigned(store.Operands[1]);
        IrValue isThere = Apply(IrOperator.Less, place, Call(place.Type, BuiltInFunction.TextureDimensions, texture));
        if (place.Type is IrVectorType)
            isThere = Call(IrScalarType.Bool, BuiltInFunction.All, isThere);
        if (HasLayers(texture.Type))
            isThere = Apply(IrOperator.And, isThere, Apply(IrOperator.Less, Unsigned(store.Operands[2]), Call(IrScalarType.U32, BuiltInFunction.TextureNumLayers, texture)));
        AddIf(isThere, () => Add(store));
    }

    private static bool HasLayers(IrType texture) => texture is IrTextureType { Dimension: TextureDimension.D2Array } or IrStorageTextureType { Dimension: TextureDimension.D2Array };
}
