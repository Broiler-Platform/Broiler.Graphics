using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// Runs the IR of a shader step by step, without any GPU. So a test sees what the code does, and not only what it looks like. In this part, control goes from one
/// instruction to the next, and invocations wait for each other.
/// </summary>
/// <remarks>
/// <para>Memory is bytes, as buffers have them, and a pointer is the rest of these from some place on. In values, each scalar is its bits, and everything that has parts is an
/// array of them.</para>
/// <para>If something goes wrong that <see cref="IrRisks"/> has, this machine does what WGSL says. Where that leaves several ways, an index that is too large leads to the last
/// part. But if the module promises that it has a guard against this, the machine stops.</para>
/// </remarks>
internal sealed partial class IrMachine
{
    private readonly IrModule _module;

    // The memory that all invocations see, or those of one workgroup.
    private readonly Dictionary<IrValue, object> _variables = [];
    private readonly Dictionary<IrConstant, object> _constants = [];

    // What fills memory that nobody has written. As a number, it stands out.
    private const byte Garbage = 0xB3;

    /// <param name="resources">What the bind groups give to the shader: the bytes of each buffer, a <see cref="MachineTexture"/>, or anything else for a sampler.</param>
    public IrMachine(IrModule module, params (uint Group, uint Binding, object Resource)[] resources)
    {
        _module = module;
        foreach ((uint group, uint binding, object resource) in resources)
        {
            if (module.Variables.FirstOrDefault(variable => variable.Place == (group, binding)) is { } variable)
                _variables.Add(variable, Pass(resource is byte[] bytes ? new Memory<byte>(bytes) : resource, variable.Type));
        }
    }

    /// <summary>What is behind the variable in the address space <c>immediate</c>.</summary>
    public Memory<byte> Immediates { get; init; }

    /// <summary>Does what this machine cannot do by itself: functions for textures, derivatives and subgroups.</summary>
    public Func<IrBuiltInCall, object[], object>? CallOther { get; init; }

    /// <summary>How many instructions an invocation can go through. A loop that never ends is a mistake.</summary>
    public int MostSteps { get; init; } = 1_000_000;

    private enum Flow
    {
        Next,
        Break,
        Continue,
        Return,
    }

    /// <summary>Runs a compute shader for some workgroups, one after the other.</summary>
    public void Dispatch(uint x = 1, uint y = 1, uint z = 1)
    {
        for (uint i = 0; i < x * y * z; i++)
            Run([i % x, i / x % y, i / x / y], [x, y, z]);
    }

    /// <summary>What is in a variable that the workgroups have for themselves. This is that of the last one that has run.</summary>
    public ReadOnlyMemory<byte> GetMemory(IrVariable variable) => (Memory<byte>)_variables[variable];

    /// <summary>Stops if something happens against which the module has promised to have a guard.</summary>
    private void Watch(IrRisks risk, bool isRight, string what)
    {
        if (!isRight && (_module.Risks & risk) == 0)
            throw new InvalidOperationException($"{what} The module has promised that this does not happen.");
    }

    private void Run(uint[] group, uint[] groups)
    {
        foreach (IrVariable variable in _module.Variables.Where(variable => GetPointer(variable.Type).Space == AddressSpace.Workgroup))
        {
            var bytes = new byte[GetPointer(variable.Type).Target.Size!.Value];
            if ((_module.Risks & IrRisks.WorkgroupMemory) == 0)
                Array.Fill(bytes, Garbage);
            _variables[variable] = new Memory<byte>(bytes);
        }

        (uint x, uint y, uint z) = _module.WorkgroupSize;
        var waiting = new List<IEnumerator<BuiltInFunction>>();
        for (uint i = 0; i < x * y * z; i++)
        {
            uint[] local = [i % x, i / x % y, i / x / y], size = [x, y, z], global = [.. local.Select((part, axis) => part + group[axis] * size[axis])];
            object[] inputs = [.. _module.Inputs.Select(input => input.BuiltIn switch
            {
                "local_invocation_id" => Box(local),
                "local_invocation_index" => i,
                "global_invocation_id" => Box(global),
                "global_invocation_index" => global[0] + groups[0] * x * (global[1] + groups[1] * y * global[2]),
                "workgroup_id" => Box(group),
                "workgroup_index" => group[0] + groups[0] * (group[1] + groups[1] * group[2]),
                "num_workgroups" => Box(groups),
                var name => throw new NotSupportedException($"This machine has no '{name}'."),
            })];
            waiting.Add(new Invocation(this).Call(_module.EntryPoint, inputs).GetEnumerator());
        }

        // Each one goes on up to the next barrier. All of them have to come to the same one, or to the end.
        while (waiting.Count > 0)
        {
            bool[] goesOn = [.. waiting.Select(invocation => invocation.MoveNext())];
            if (goesOn.Distinct().Count() > 1 || (goesOn[0] && waiting.Select(invocation => invocation.Current).Distinct().Count() > 1))
                throw new InvalidOperationException("Not all invocations come to the same barrier.");
            if (!goesOn[0])
                return;
        }

        static object Box(uint[] parts) => Array.ConvertAll(parts, part => (object)part);
    }

    /// <summary>Runs the entry point once, and without others next to it.</summary>
    /// <returns>Its outputs. If it has discarded its fragment, there are none.</returns>
    public object[]? Run(params object[] inputs)
    {
        var invocation = new Invocation(this);
        foreach (BuiltInFunction _ in invocation.Call(_module.EntryPoint, inputs))
        {
            // Nobody else is there to wait for.
        }

        return invocation.IsDiscarded ? null : invocation.Result;
    }

    private static IrPointerType GetPointer(IrType type) => (IrPointerType)type;

    /// <summary>Gives a value to a variable or a function. If its type says how many bytes of a buffer there are, it does not see the others.</summary>
    private static object Pass(object value, IrType type) => type is IrPointerType { Target: IrBufferType { Size: { } size } } && value is Memory<byte> memory ? memory[..(int)size] : value;

    /// <summary>One run of the entry point.</summary>
    private sealed class Invocation
    {
        private readonly IrMachine _machine;

        // The memory that only this one sees.
        private readonly Dictionary<IrValue, object> _variables;

        // The values of the function that runs now.
        private Dictionary<IrValue, object> _values = [];
        private Flow _flow;
        private int _steps;

        public Invocation(IrMachine machine)
        {
            _machine = machine;
            _variables = machine._module.Variables.Where(variable => variable.Initial is not null).ToDictionary(variable => (IrValue)variable, variable => (object)Allocate(Get(variable.Initial!), variable.Initial!.Type));
        }

        /// <summary>What the last function has returned.</summary>
        public object[] Result { get; private set; } = [];

        public bool IsDiscarded { get; private set; }

        /// <summary>Runs a function. Each time when it comes to a barrier, it stops until somebody asks it to go on.</summary>
        public IEnumerable<BuiltInFunction> Call(IrFunction function, object[] arguments)
        {
            Dictionary<IrValue, object> outer = _values;
            _values = function.Parameters.Zip(arguments).ToDictionary(pair => (IrValue)pair.First, pair => Pass(pair.Second, pair.First.Type));
            Result = [];
            foreach (BuiltInFunction barrier in Run(function.Body))
                yield return barrier;
            _flow = Flow.Next;
            _values = outer;
        }

        private static Memory<byte> Allocate(object value, IrType type)
        {
            var bytes = new Memory<byte>(new byte[type.Size!.Value]);
            Write(type, value, bytes.Span);
            return bytes;
        }

        private object Get(IrValue value) => value is IrConstant constant ? _machine.Evaluate(constant)
            : _values.TryGetValue(value, out object? own) || _variables.TryGetValue(value, out own) || _machine._variables.TryGetValue(value, out own) ? own
            : GetPointer(value.Type).Space == AddressSpace.Immediate ? _machine.Immediates
            : throw new InvalidOperationException($"Nobody has given the variable '{value.Name}' to the shader.");

        private object[] GetOperands(IrInstruction instruction) => [.. instruction.Operands.Select(Get)];

        private bool IsTrue(IrValue condition) => (uint)Get(condition) != 0;

        private IEnumerable<BuiltInFunction> Run(IrBlock block)
        {
            foreach (IrInstruction instruction in block.Instructions)
            {
                if (_steps++ > _machine.MostSteps)
                    throw new InvalidOperationException("The shader does not come to an end.");
                IEnumerable<BuiltInFunction>? inner = null;
                switch (instruction)
                {
                    case IrIf choice:
                        inner = Run(IsTrue(choice.Condition) ? choice.Then : choice.Else);
                        break;
                    case IrSwitch choice:
                        inner = Run(Choose(choice));
                        break;
                    case IrLoop loop:
                        inner = Run(loop);
                        break;
                    case IrCall call:
                        inner = Call(call.Function, GetOperands(call));
                        break;
                    case IrBuiltInCall { Function: BuiltInFunction.WorkgroupBarrier or BuiltInFunction.StorageBarrier or BuiltInFunction.TextureBarrier } call:
                        yield return call.Function;
                        break;
                    case IrBreak:
                        _flow = Flow.Break;
                        break;
                    case IrBreakIf { Condition: var condition }:
                        _flow = IsTrue(condition) ? Flow.Break : Flow.Next;
                        break;
                    case IrContinue:
                        _flow = Flow.Continue;
                        break;
                    case IrReturn:
                        (Result, _flow) = (GetOperands(instruction), Flow.Return);
                        break;
                    case IrUnreachable:
                        throw new InvalidOperationException("Control has come to a place to which no way leads.");
                    case IrDiscard:
                        IsDiscarded = true;
                        break;
                    case IrStore store:
                        // What a discarded fragment does stays with itself.
                        if (!IsDiscarded || GetPointer(store.Pointer.Type).Space != AddressSpace.Storage)
                            Write(store.Value.Type, Get(store.Value), ((Memory<byte>)Get(store.Pointer)).Span);
                        break;
                    case IrLocal local:
                        _values[local] = Allocate(Get(local.Initial), local.Initial.Type);
                        break;
                    default:
                        object result = _machine.Calculate(instruction, GetOperands(instruction));
                        if (instruction.Type != IrType.None)
                            _values[instruction] = result;
                        break;
                }

                foreach (BuiltInFunction barrier in inner ?? [])
                    yield return barrier;
                if (instruction is IrSwitch && _flow == Flow.Break)
                    _flow = Flow.Next;
                if (instruction is IrCall && Result is [var value])
                    _values[instruction] = value;
                if (_flow != Flow.Next)
                    yield break;
            }
        }

        private IrBlock Choose(IrSwitch choice)
        {
            uint bits = (uint)Get(choice.Selector);
            long number = choice.Selector.Type == IrScalarType.I32 ? (int)bits : bits;
            return choice.Cases.FirstOrDefault(part => part.Values.Contains(number))?.Body ?? choice.Default;
        }

        private IEnumerable<BuiltInFunction> Run(IrLoop loop)
        {
            while (_flow == Flow.Next)
            {
                foreach (BuiltInFunction barrier in Run(loop.Body))
                    yield return barrier;
                if (_flow is Flow.Break or Flow.Return)
                    break;
                _flow = Flow.Next;
                foreach (BuiltInFunction barrier in Run(loop.Continuing))
                    yield return barrier;
            }

            if (_flow == Flow.Break)
                _flow = Flow.Next;
        }
    }
}
