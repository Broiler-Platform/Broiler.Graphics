using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Loops without an end.
internal sealed partial class Guards
{
    /// <summary>
    /// Ends a loop after 2^64 rounds. No GPU gets that far, so this changes nothing for anybody. But no compiler can take it for granted any more that the loop ends in the way
    /// that the shader says.
    /// </summary>
    /// <param name="isEndReached">Whether the shader has something behind the loop. Otherwise, the only way out of it is to return.</param>
    private void Guard(IrLoop loop, bool isEndReached)
    {
        // A number with 32 bits begins again after some seconds. So another one counts how often it does.
        IrLocal rounds = AddLocal(Number(0), "rounds"), overflows = AddLocal(Number(0), "overflows");
        IrInstruction[] body = [.. loop.Body.Instructions];
        Fill(loop.Body, () =>
        {
            CountIn(rounds, () => CountIn(overflows, () => Add<IrInstruction>(isEndReached ? new IrBreak() : new IrReturn([.. GetResults().Select(IrConstant.MakeZero)]))));
            _code.AddRange(body);
        });
    }

    /// <summary>Adds 1 to a number.</summary>
    /// <param name="restarted">Writes what happens when it begins again at 0.</param>
    private void CountIn(IrLocal number, Action restarted)
    {
        IrValue next = Apply(IrOperator.Add, Add(new IrLoad(IrScalarType.U32, number)), Number(1));
        Add(new IrStore(number, next));
        AddIf(Apply(IrOperator.Equal, next, Number(0)), restarted);
    }

    /// <summary>The types of what the function here has to return.</summary>
    private IEnumerable<IrType> GetResults() =>
        _function == _module.EntryPoint ? _module.Outputs.Select(IrModule.FindType) : _function.Result == IrType.None ? [] : [_function.Result];

    /// <summary>
    /// Whether a loop ends in any case. Nearly all of them do, because they count up or down to some number. A guard would only cost time there.
    /// </summary>
    internal static bool EndsByItself(IrLoop loop)
    {
        foreach (IrInstruction instruction in loop.Body.Instructions)
        {
            if (instruction is IrIf choice && Counts(loop, choice))
                return true;

            // From here on, there can be rounds that do not get any further.
            if (HasContinue(instruction))
                return false;
        }

        return false;
    }

    /// <summary>Whether a choice in the body of a loop ends it when a variable has counted to some number.</summary>
    private static bool Counts(IrLoop loop, IrIf choice)
    {
        // The result of the condition with which the loop goes on.
        bool goesOn = Leaves(choice.Else);
        if (!goesOn && !Leaves(choice.Then))
            return false;
        IrValue condition = choice.Condition;
        while (condition is IrUnary { Operator: IrOperator.Not, Operand: var opposite })
            (condition, goesOn) = (opposite, !goesOn);
        if (condition is not IrBinary { Operator: >= IrOperator.Less } comparison)
            return false;
        IrOperator sign = goesOn ? comparison.Operator : comparison.Operator switch
        {
            IrOperator.Less => IrOperator.GreaterOrEqual,
            IrOperator.LessOrEqual => IrOperator.Greater,
            IrOperator.Greater => IrOperator.LessOrEqual,
            _ => IrOperator.Less,
        };
        return Counts(loop, comparison.Left, sign, comparison.Right) || Counts(loop, comparison.Right, sign switch
        {
            IrOperator.Less => IrOperator.Greater,
            IrOperator.LessOrEqual => IrOperator.GreaterOrEqual,
            IrOperator.Greater => IrOperator.Less,
            _ => IrOperator.LessOrEqual,
        }, comparison.Left);
    }

    /// <summary>Whether a loop changes a number in each round so that a comparison with another one is false sooner or later.</summary>
    /// <param name="number">What the shader compares in each round.</param>
    /// <param name="sign">How it does that. The loop goes on as long as this is true.</param>
    /// <param name="limit">Unless it is a constant, this can be another number in each round.</param>
    private static bool Counts(IrLoop loop, IrValue number, IrOperator sign, IrValue limit)
    {
        if (number is not IrLoad { Pointer: IrLocal counter, Type: IrScalarType { Kind: var kind and (ShaderScalar.I32 or ShaderScalar.U32) } } load || !loop.Body.Instructions.Contains(load)
            || FindStep(loop, counter) is not { } step)
            return false;
        (long least, long most) = kind == ShaderScalar.I32 ? (int.MinValue, int.MaxValue) : (0L, uint.MaxValue);
        long? known = (limit as IrScalarConstant)?.Whole;

        // The last number with which the loop can go on. The next step must not lead past the end of the type, because then it would all begin again.
        return sign switch
        {
            IrOperator.Less => step > 0 && (known ?? most) - 1 + step <= most,
            IrOperator.LessOrEqual => step > 0 && (known ?? most) + step <= most,
            IrOperator.Greater => step < 0 && (known ?? least) + 1 + step >= least,
            _ => step < 0 && (known ?? least) + step >= least,
        };
    }

    /// <summary>Finds out by how much a loop changes a variable in each round.</summary>
    /// <returns>That, or null if it is not the same in each round.</returns>
    private static long? FindStep(IrLoop loop, IrLocal counter)
    {
        IrStore? change = null;
        var open = new Stack<IrBlock>(loop.Blocks);
        while (open.TryPop(out IrBlock? block))
        {
            foreach (IrInstruction instruction in block.Instructions)
            {
                foreach (IrBlock inner in instruction.Blocks)
                    open.Push(inner);

                // If the variable is a new one in each round, or a function gets a pointer to it, everything is possible.
                if (instruction == counter)
                    return null;
                if (instruction is IrLoad || !instruction.Operands.Contains(counter))
                    continue;
                if (instruction is not IrStore store || change is not null)
                    return null;
                change = store;
            }
        }

        bool isInEachRound = change is not null && (IsAtTop(loop.Continuing, change) || (IsAtTop(loop.Body, change) && !loop.Body.Instructions.Any(HasContinue)));
        if (!isInEachRound || change!.Value is not IrBinary { Left: IrLoad { Pointer: var source } old, Right: IrScalarConstant step } sum || source != counter
            || !(IsAtTop(loop.Body, old) || IsAtTop(loop.Continuing, old)))
            return null;
        return sum.Operator == IrOperator.Add ? step.Whole : sum.Operator == IrOperator.Subtract ? -step.Whole : null;

        static bool IsAtTop(IrBlock block, IrInstruction instruction) => block.Instructions.Contains(instruction);
    }

    /// <summary>Whether a block of a choice always ends the loop around it.</summary>
    private static bool Leaves(IrBlock block) => block.Instructions is [.., IrBreak or IrReturn] && !block.Instructions.Any(HasContinue);

    /// <summary>Whether an instruction can lead to the next round of the loop around it.</summary>
    private static bool HasContinue(IrInstruction instruction) =>
        instruction is IrContinue || (instruction is not IrLoop && instruction.Blocks.Any(block => block.Instructions.Any(HasContinue)));
}
