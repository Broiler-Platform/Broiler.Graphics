using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>
/// Checks that a module is as <see cref="IrModule"/> and the instructions promise it. Whoever turns it into something else can rely on that then. This part is about the
/// module, its functions, and which values an instruction can use in its place.
/// </summary>
internal sealed partial class IrVerifier
{
    private readonly IrModule _module;
    private readonly List<string> _problems = [];

    // Everything that has been found in its place so far. Nothing can be in two.
    private readonly HashSet<object> _placed = new(ReferenceEqualityComparer.Instance);

    // The values that an instruction can use here, and the functions that it can call.
    private readonly HashSet<IrValue> _visible = [];
    private readonly HashSet<IrFunction> _functions = [];

    // Where this is now.
    private IrFunction? _function;
    private Jump? _break, _continue;
    private bool _isInContinuing;

    private IrWriter? _writer;

    private IrVerifier(IrModule module) => _module = module;

    /// <summary>What a break or a continue leads out of.</summary>
    private sealed class Jump
    {
        /// <summary>Whether a break leads out of it.</summary>
        public bool HasBreak { get; set; }

        /// <summary>If this is a loop, the values in its body so far. Those in inner blocks are not among them.</summary>
        public List<IrValue> Values { get; } = [];

        /// <summary>How many of these there are in any case when a continue leads to the end of the round. It is null if none does.</summary>
        public int? CountAtContinue { get; set; }
    }

    public static IReadOnlyList<string> Check(IrModule module)
    {
        var verifier = new IrVerifier(module);
        verifier.Check();
        return verifier._problems;
    }

    private void Report(string message) => _problems.Add(_function is null ? message : $"In {Writer.GetName(_function)}: {message}");

    private void Report(IrInstruction instruction, string message) => Report($"'{Writer.Describe(instruction)}'. {message}");

    // Only messages need the names.
    private IrWriter Writer => _writer ??= new IrWriter(_module);

    private void Check()
    {
        CheckHead();
        foreach (IrVariable variable in _module.Variables)
            Check(variable);
        if (_module.Variables.Where(variable => variable.Place is not null).GroupBy(variable => variable.Place).FirstOrDefault(group => group.Count() > 1) is { Key: var (group, binding) })
            Report($"There are two variables with the number {binding} in group {group}.");
        if (_module.Variables.Count(variable => variable.Type is IrPointerType { Space: AddressSpace.Immediate }) > 1)
            Report("There can be only one variable for immediate data.");

        if (_module.Functions.GroupBy(function => function.Name).FirstOrDefault(functions => functions.Count() > 1) is { Key: var name })
            Report($"There are two functions with the name '{name}'.");
        if (!_module.EntryPoint.Parameters.Select(parameter => parameter.Type).SequenceEqual(_module.Inputs.Select(IrModule.FindType)))
            Report("The entry point needs a parameter for each input.");
        foreach (IrFunction function in _module.Functions)
        {
            Check(function);
            _functions.Add(function);
        }
    }

    private void CheckHead()
    {
        bool isCompute = _module.Stage == ShaderStages.Compute;
        if (_module.Stage is not (ShaderStages.Vertex or ShaderStages.Fragment or ShaderStages.Compute))
            Report("A module is for one stage.");
        else if (isCompute ? _module.WorkgroupSize is { X: 0 } or { Y: 0 } or { Z: 0 } : _module.WorkgroupSize != default)
            Report("A compute shader has workgroups with at least one invocation in each dimension, and no other shader has them.");
        if (_module.SubgroupSize is { } size && (!isCompute || !BitOperations.IsPow2(size)))
            Report("Only a compute shader can tell how large a subgroup has to be. That is a power of 2.");
        CheckLinks("input", _module.Inputs, isOutput: false);
        CheckLinks("output", _module.Outputs, isOutput: true);
    }

    private void Check(IrFunction function)
    {
        _function = function;
        bool isEntryPoint = function == _module.EntryPoint;
        foreach (IrParameter parameter in function.Parameters)
        {
            _visible.Add(parameter);
            if (!_placed.Add(parameter))
                Report("A parameter is there twice.");
            else if (Check(parameter.Type) && !parameter.Type.IsConstructible && !IsHandle(parameter.Type) && parameter.Type is not IrPointerType { Space: not AddressSpace.Handle })
                Report($"There are no parameters of the type '{parameter.Type}'.");
        }

        if (function.Result != IrType.None && Check(function.Result) && (isEntryPoint || !function.Result.IsConstructible))
            Report($"It cannot return the type '{function.Result}' by itself.");
        if (Visit(function.Body, 1) && GetResults().Any())
            Report("It can end without a result.");
        _visible.ExceptWith(function.Parameters);
        _function = null;
    }

    /// <summary>The types of what this function has to return.</summary>
    private IEnumerable<IrType> GetResults() =>
        _function == _module.EntryPoint ? _module.Outputs.Select(IrModule.FindType) : _function!.Result == IrType.None ? [] : [_function.Result];

    /// <summary>Goes through a block. What is behind it does not see its values.</summary>
    /// <param name="depth">In how many blocks this is, with itself.</param>
    /// <param name="values">Gets the values of this block. Without it, nobody needs them any more at the end.</param>
    /// <param name="isContinuing">Whether this is what comes at the end of each round of a loop.</param>
    /// <param name="isReached">Whether control can get to the beginning of it.</param>
    /// <returns>Whether control can get to the end of it.</returns>
    private bool Visit(IrBlock block, int depth, List<IrValue>? values = null, bool isContinuing = false, bool isReached = true)
    {
        if (!_placed.Add(block))
        {
            Report("A block is in two places.");
            return !block.IsClosed;
        }

        // Nobody has to go into a block without instructions.
        if (depth > IrModule.MostDepth && block.Instructions.Count > 0)
        {
            Report($"There can be {IrModule.MostDepth} blocks in each other, and here is one more.");
            return !block.IsClosed;
        }

        List<IrValue> own = values ?? [];
        bool isClosed = false;
        foreach (IrInstruction instruction in block.Instructions)
        {
            bool isLast = instruction == block.Instructions[^1];
            if (!_placed.Add(instruction))
            {
                Report(instruction, "It is in two places.");
                continue;
            }

            if (isReached == instruction is IrUnreachable)
                Report(instruction, isReached ? "A way leads here." : "No way leads here. So there has to be 'unreachable', and nothing else.");
            else
                Check(instruction, isLast && isContinuing);
            isReached = VisitBlocks(instruction, depth);
            isClosed = instruction is IrTerminator;
            if (isClosed && !isLast)
            {
                Report(instruction, "Control always goes somewhere else from here, and there is more behind it.");
                break;
            }

            if (instruction.Type == IrType.None)
                continue;
            own.Add(instruction);
            _visible.Add(instruction);
        }

        if (!isReached && !isClosed)
            Report("No way leads to the end of a block, and there is no 'unreachable'.");
        if (values is null)
            _visible.ExceptWith(own);
        return isReached;
    }

    /// <summary>Checks an instruction with its operands.</summary>
    /// <param name="isEndOfRound">Whether it is the last thing that a loop does in each round.</param>
    private void Check(IrInstruction instruction, bool isEndOfRound)
    {
        bool isRight = true;
        foreach (IrValue operand in instruction.Operands)
        {
            bool isThere = operand is IrConstant || _visible.Contains(operand);
            if (!isThere)
                Report(instruction, "It uses a value that is not there.");
            isRight &= isThere && (operand is IrConstant constant ? Check(constant) : Check(operand.Type));
        }

        // If something is wrong with these, that has been told already. Then nobody needs to hear what follows from it.
        isRight &= Check(instruction.Type);
        if (isRight && FindProblem(instruction, isEndOfRound) is { } problem)
            Report(instruction, problem);
    }

    /// <summary>Goes through the blocks of an instruction.</summary>
    /// <returns>Whether control can get to what is behind it.</returns>
    private bool VisitBlocks(IrInstruction instruction, int depth)
    {
        switch (instruction)
        {
            case IrIf choice:
                return Visit(choice.Then, depth + 1) | Visit(choice.Else, depth + 1);
            case IrSwitch choice:
                Jump? outer = _break;
                var own = _break = new Jump();
                bool isReached = false;
                foreach (IrBlock block in choice.Blocks)
                    isReached |= Visit(block, depth + 1);
                _break = outer;
                return isReached || own.HasBreak;
            case IrLoop loop:
                return Visit(loop, depth);
            case IrBreak when _break is not null:
                _break.HasBreak = true;
                break;
            case IrContinue when _continue is not null:
                _continue.CountAtContinue ??= _continue.Values.Count;
                break;
        }

        return instruction is not IrTerminator;
    }

    private bool Visit(IrLoop loop, int depth)
    {
        (Jump? outerBreak, Jump? outerContinue, bool wasInContinuing) = (_break, _continue, _isInContinuing);
        var own = _break = _continue = new Jump();
        bool isReached = Visit(loop.Body, depth + 1, own.Values) || own.CountAtContinue is not null;

        // At the end of a round, only those values are there that come before each continue. Nothing but its last instruction can end the loop then.
        _visible.ExceptWith(own.Values.Skip(own.CountAtContinue ?? own.Values.Count));
        (_break, _continue, _isInContinuing) = (null, null, true);
        Visit(loop.Continuing, depth + 1, isContinuing: true, isReached: isReached);
        _visible.ExceptWith(own.Values);
        (_break, _continue, _isInContinuing) = (outerBreak, outerContinue, wasInContinuing);
        return own.HasBreak || (isReached && loop.Continuing.Instructions is [.., IrBreakIf]);
    }
}
