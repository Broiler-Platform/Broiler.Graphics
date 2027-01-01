using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <content>
/// Views of buffers, which are pointers that look at a part of a buffer as a type. If a function gets a buffer without its size, only the calls of the function show
/// whether a view fits. The <see cref="PointerChecker"/> looks at these.
/// </content>
internal sealed partial class TypeChecker
{
    /// <summary>Checks the type as which a module wants to look at a buffer.</summary>
    private bool CheckView(NameExpression callee, WgslType type)
    {
        string? reason = type switch
        {
            { IsHostShareable: false } or BufferType => "It is not host-shareable, or has no parts",
            _ when (type.Contents & Contents.Atomics) != 0 => "It has atomics",
            _ when callee.Name.Text == "bufferArrayView" && type.Footprint != Phase.Run => "It has a fixed size. That is what 'bufferView' is for",
            _ => null,
        };
        if (reason is not null)
            _problems.Add(callee.TemplateArguments[0], $"No buffer can be seen as {Quote(type)}. {reason}.");
        return reason is null;
    }

    /// <summary>Checks where a view begins and ends, as far as that is known.</summary>
    private bool CheckBounds(CallExpression call, PointerType view)
    {
        WgslType type = view.Store;
        if (view.Space != AddressSpace.Storage && CheckLength(call.Callee.TemplateArguments[0], type) is null)
            return false;

        // About a number below 0, there will be a problem anyway.
        long? offset = GetNumber(call, 1), size = GetNumber(call, 2);
        if (offset < 0 || size < 0)
            return true;

        // Some types end with an array. Then the view has to end with one of its elements.
        (long first, long stride) = type switch
        {
            StructType { Members: [.., { Type: ArrayType last, Offset: var before }] } => (before, last.Stride),
            ArrayType array => (0, array.Stride),
            _ => (0, 1),
        };
        long end = FindEnd(call, type);
        long? all = (call.Arguments[0].Type as PointerType)?.Store.ByteSize;
        (Expression Place, string Message)? problem = null;
        if (offset % type.Alignment > 0)
            problem = (call.Arguments[1], $"A view of {Quote(type)} can only begin at a multiple of {type.Alignment}, and not at {offset}.");
        else if (size < type.LeastByteSize)
            problem = (call.Arguments[2], $"{Quote(type)} needs at least {type.LeastByteSize} bytes, and not {size}.");
        else if ((size - first) % stride > 0)
            problem = (call.Arguments[2], $"Each element of the array has {stride} bytes here{(first > 0 ? $", and the first one begins at {first}" : "")}. So the view cannot end at {size}.");
        else if (end > WgslType.MostBytes)
            problem = (call, $"This view would end at {end}, and no buffer can have more than {WgslType.MostBytes} bytes.");
        else if (end > all)
            problem = (call, $"This view needs {end} bytes, and the buffer has {all}.");
        if (problem is var (place, message))
            _problems.Add(place, message);
        return problem is null;
    }

    /// <summary>How many bytes a buffer needs for a view, as far as it is known. For what is not known, this takes the least that is possible.</summary>
    /// <param name="type">What the view is to show.</param>
    internal static long FindEnd(CallExpression call, WgslType type) => (GetNumber(call, 1) ?? 0) + (GetNumber(call, 2) ?? type.LeastByteSize);

    private static long? GetNumber(CallExpression call, int argument) => argument < call.Arguments.Length && call.Arguments[argument].Value is ScalarConstant number ? number.Integer : null;
}
