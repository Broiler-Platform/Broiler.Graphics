using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Takes out instructions that only give a value which nobody uses.</summary>
internal static class UnusedValues
{
    /// <param name="used">Gets every value that the instructions use which are left.</param>
    public static void Remove(IrFunction function, HashSet<IrValue> used) => Visit(function.Body, used);

    /// <summary>Goes through a block from its end. So each value comes after everybody who could use it.</summary>
    private static void Visit(IrBlock block, HashSet<IrValue> used)
    {
        var left = new List<IrInstruction>();
        foreach (IrInstruction instruction in block.Instructions.Reverse())
        {
            if (!HasEffect(instruction) && !used.Contains(instruction))
                continue;
            foreach (IrBlock inner in instruction.Blocks.Reverse())
                Visit(inner, used);
            used.UnionWith(instruction.Operands);
            left.Add(instruction);
        }

        if (left.Count < block.Instructions.Count)
            block.Replace(left.AsEnumerable().Reverse());
    }

    /// <summary>Whether an instruction does something else than to give a value.</summary>
    private static bool HasEffect(IrInstruction instruction) => instruction is IrCall || instruction.Type == IrType.None || (instruction is IrBuiltInCall call && HasEffect(call.Function));

    /// <summary>Whether a call of a function does something, even if nobody uses what it returns.</summary>
    public static bool HasEffect(BuiltInFunction function) => function is BuiltInFunction.AtomicLoad or BuiltInFunction.AtomicStore or BuiltInFunction.AtomicAdd or BuiltInFunction.AtomicSub
        or BuiltInFunction.AtomicMax or BuiltInFunction.AtomicMin or BuiltInFunction.AtomicAnd or BuiltInFunction.AtomicOr or BuiltInFunction.AtomicXor or BuiltInFunction.AtomicExchange
        or BuiltInFunction.AtomicCompareExchangeWeak or BuiltInFunction.AtomicStoreMin or BuiltInFunction.AtomicStoreMax or BuiltInFunction.TextureStore
        or BuiltInFunction.StorageBarrier or BuiltInFunction.TextureBarrier or BuiltInFunction.WorkgroupBarrier;
}
