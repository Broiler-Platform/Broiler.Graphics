using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>A step in a function. If it gives a value, it is this value itself. Otherwise, its type is <see cref="IrType.None"/>.</summary>
/// <remarks>
/// What an instruction does is what WGSL says about it. This includes the cases for which WGSL has no answer, such as an index that is too large. Whoever turns an
/// instruction into something for a GPU has to see to it that these do no harm.
/// </remarks>
public abstract class IrInstruction : IrValue
{
    private readonly IrValue[] _operands;

    private protected IrInstruction(IrType type, params IrValue[] operands)
        : base(type, name: null) => _operands = operands;

    /// <summary>The values that it needs when control gets to it.</summary>
    public IReadOnlyList<IrValue> Operands => _operands;

    /// <summary>The blocks that are in it, in the order in which control can get to them.</summary>
    public virtual IReadOnlyList<IrBlock> Blocks => [];

    internal void ReplaceOperand(int index, IrValue value) => _operands[index] = value;
}

/// <summary>What a sign does with one value or with two.</summary>
public enum IrOperator
{
    /// <summary><c>-a</c></summary>
    Negate,

    /// <summary><c>!a</c>, for truth values.</summary>
    Not,

    /// <summary><c>~a</c>, for the bits of whole numbers.</summary>
    Complement,

    Add,
    Subtract,
    Multiply,
    Divide,

    /// <summary>It has the sign of the left number.</summary>
    Remainder,

    /// <summary>For the bits of whole numbers, and for truth values.</summary>
    And,

    /// <inheritdoc cref="And"/>
    Or,
    Xor,
    ShiftLeft,

    /// <summary>What comes in on the left are copies of the sign for i32, and zeros for u32.</summary>
    ShiftRight,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

/// <summary>Works with each component of a scalar or a vector.</summary>
public sealed class IrUnary : IrInstruction
{
    internal IrUnary(IrType type, IrOperator sign, IrValue operand)
        : base(type, operand) => Operator = sign;

    public IrOperator Operator { get; }

    public IrValue Operand => Operands[0];
}

/// <summary>
/// Works with the components of two scalars or of two vectors that belong together. Both have the same type. For a shift, only their sizes are the same, and the right
/// one has u32. A product can also have a matrix on the left, with a scalar, a vector or a matrix on the right, or a vector on the left and a matrix on the right. And
/// there are sums and differences of two matrices.
/// </summary>
public sealed class IrBinary : IrInstruction
{
    internal IrBinary(IrType type, IrOperator sign, IrValue left, IrValue right)
        : base(type, left, right) => Operator = sign;

    public IrOperator Operator { get; }

    public IrValue Left => Operands[0];

    public IrValue Right => Operands[1];
}

/// <summary>
/// Gives a scalar, or the components of a vector, another type: whole numbers become numbers with a point, or the other way round, or the count of bits of the latter
/// changes. All other conversions are made of other instructions.
/// </summary>
public sealed class IrConvert : IrInstruction
{
    internal IrConvert(IrType type, IrValue operand)
        : base(type, operand)
    {
    }

    public IrValue Operand => Operands[0];
}

/// <summary>Takes the bits of a scalar or a vector for those of another type. The first component has the lowest bits.</summary>
public sealed class IrBitcast : IrInstruction
{
    internal IrBitcast(IrType type, IrValue operand)
        : base(type, operand)
    {
    }

    public IrValue Operand => Operands[0];
}

/// <summary>Makes a vector out of its components, a matrix out of its columns, an array out of its elements, or a structure out of its members.</summary>
public sealed class IrConstruct : IrInstruction
{
    internal IrConstruct(IrType type, params IrValue[] parts)
        : base(type, parts)
    {
    }
}

/// <summary>Takes a part out of a value: a component, a column, an element or a member. Its number is known. If a number is not, the value is put into memory first.</summary>
public sealed class IrExtract : IrInstruction
{
    internal IrExtract(IrType type, IrValue container, uint index)
        : base(type, container) => Index = index;

    public IrValue Container => Operands[0];

    public uint Index { get; }
}

/// <summary>Makes a vector out of components of another one, in any order. Some can be there more than once.</summary>
public sealed class IrSwizzle : IrInstruction
{
    internal IrSwizzle(IrType type, IrValue vector, IReadOnlyList<int> components)
        : base(type, vector) => Components = components;

    public IrValue Vector => Operands[0];

    /// <summary>The numbers of the components. That of the first one is 0.</summary>
    public IReadOnlyList<int> Components { get; }
}

/// <summary>A variable of a function. Each time control gets here, this is a new one.</summary>
public sealed class IrLocal : IrInstruction
{
    internal IrLocal(IrType type, IrValue initial)
        : base(type, initial)
    {
    }

    /// <summary>What is there at first. No variable is without that.</summary>
    public IrValue Initial => Operands[0];
}

/// <summary>Goes from a pointer to one to a part of what is there: a component, a column, an element or a member.</summary>
/// <remarks>
/// This is the only instruction with an index that can be a wrong one. What comes of it then is open as long as nobody loads or stores there. An index that is known fits,
/// unless only a buffer knows how many elements there are.
/// </remarks>
public sealed class IrAccess : IrInstruction
{
    internal IrAccess(IrType type, IrValue pointer, IrValue index)
        : base(type, pointer, index)
    {
    }

    public IrValue Pointer => Operands[0];

    /// <summary>Which part it is, as an i32 or a u32. That of a structure is a constant.</summary>
    public IrValue Index => Operands[1];
}

/// <summary>Reads what is behind a pointer.</summary>
public sealed class IrLoad : IrInstruction
{
    internal IrLoad(IrType type, IrValue pointer)
        : base(type, pointer)
    {
    }

    public IrValue Pointer => Operands[0];
}

/// <summary>Writes a value to the place behind a pointer.</summary>
public sealed class IrStore : IrInstruction
{
    internal IrStore(IrValue pointer, IrValue value)
        : base(IrType.None, pointer, value)
    {
    }

    public IrValue Pointer => Operands[0];

    public IrValue Value => Operands[1];
}

/// <summary>Calls a function of the module.</summary>
/// <remarks>
/// The arguments have the types of the parameters, with one exception: a pointer to a buffer can lead to one that is larger than the function needs, or whose size it
/// leaves open. If it leaves it open, then <see cref="BuiltInFunction.BufferLength"/> gives it the size that the argument has.
/// </remarks>
public sealed class IrCall : IrInstruction
{
    internal IrCall(IrType type, IrFunction function, params IrValue[] arguments)
        : base(type, arguments) => Function = function;

    /// <summary>It is in front of the function that this is in.</summary>
    public IrFunction Function { get; }
}

/// <summary>Calls a function that WGSL brings along.</summary>
public sealed class IrBuiltInCall : IrInstruction
{
    internal IrBuiltInCall(IrType type, BuiltInFunction function, params IrValue[] arguments)
        : base(type, arguments) => Function = function;

    public BuiltInFunction Function { get; }
}

/// <summary>Goes through one of two blocks.</summary>
public sealed class IrIf : IrInstruction
{
    internal IrIf(IrValue condition, IrBlock then, IrBlock otherwise)
        : base(IrType.None, condition)
    {
        Then = then;
        Else = otherwise;
        Blocks = [then, otherwise];
    }

    public IrValue Condition => Operands[0];

    public IrBlock Then { get; }

    public IrBlock Else { get; }

    public override IReadOnlyList<IrBlock> Blocks { get; }
}

/// <param name="Values">For which numbers it is. There is at least one.</param>
public sealed record IrCase(IReadOnlyList<long> Values, IrBlock Body);

/// <summary>Goes through the block that is for a number. None leads to the next one.</summary>
public sealed class IrSwitch : IrInstruction
{
    internal IrSwitch(IrValue selector, IReadOnlyList<IrCase> cases, IrBlock otherwise)
        : base(IrType.None, selector)
    {
        Cases = cases;
        Default = otherwise;
        Blocks = [.. cases.Select(part => part.Body), otherwise];
    }

    /// <summary>An i32 or a u32.</summary>
    public IrValue Selector => Operands[0];

    public IReadOnlyList<IrCase> Cases { get; }

    /// <summary>What is for all other numbers.</summary>
    public IrBlock Default { get; }

    public override IReadOnlyList<IrBlock> Blocks { get; }
}

/// <summary>Goes through a block again and again. Only an <see cref="IrBreak"/>, an <see cref="IrBreakIf"/> or an <see cref="IrReturn"/> ends this.</summary>
public sealed class IrLoop : IrInstruction
{
    internal IrLoop(IrBlock body, IrBlock continuing)
        : base(IrType.None)
    {
        Body = body;
        Continuing = continuing;
        Blocks = [body, continuing];
    }

    public IrBlock Body { get; }

    /// <summary>
    /// What comes at the end of each round, also behind an <see cref="IrContinue"/>. It can use the values of <see cref="Body"/> that are there in any case when control gets
    /// here.
    /// </summary>
    public IrBlock Continuing { get; }

    public override IReadOnlyList<IrBlock> Blocks { get; }
}

/// <summary>Turns a fragment into one whose outputs nobody gets, and which writes nothing any more. The shader goes on behind this, because others can need its derivatives.</summary>
public sealed class IrDiscard : IrInstruction
{
    internal IrDiscard()
        : base(IrType.None)
    {
    }
}

/// <summary>Ends the loop if a condition is true. This is only at the end of <see cref="IrLoop.Continuing"/>.</summary>
public sealed class IrBreakIf : IrInstruction
{
    internal IrBreakIf(IrValue condition)
        : base(IrType.None, condition)
    {
    }

    public IrValue Condition => Operands[0];
}

/// <summary>The end of a block from which control goes somewhere else. If a block has none, then control goes on behind the instruction that the block is in.</summary>
public abstract class IrTerminator : IrInstruction
{
    private protected IrTerminator(params IrValue[] operands)
        : base(IrType.None, operands)
    {
    }
}

/// <summary>Ends the innermost loop or switch.</summary>
public sealed class IrBreak : IrTerminator
{
    internal IrBreak()
    {
    }
}

/// <summary>Goes to <see cref="IrLoop.Continuing"/> of the innermost loop.</summary>
public sealed class IrContinue : IrTerminator
{
    internal IrContinue()
    {
    }
}

/// <summary>Ends the function.</summary>
public sealed class IrReturn : IrTerminator
{
    /// <param name="values">What it returns. The entry point has one for each output here. Every other function has one, or none if it returns nothing.</param>
    internal IrReturn(params IrValue[] values)
        : base(values)
    {
    }
}

/// <summary>No way leads here, because all of them end before, such as in both blocks of an <see cref="IrIf"/>. So nobody has to find this out.</summary>
public sealed class IrUnreachable : IrTerminator
{
    internal IrUnreachable()
    {
    }
}
