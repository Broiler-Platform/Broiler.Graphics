using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Instructions, one after the other. Each can use the values of those before it, and of those before the instruction that this block is in.</summary>
public sealed class IrBlock
{
    private readonly List<IrInstruction> _instructions = [];

    internal IrBlock()
    {
    }

    public IReadOnlyList<IrInstruction> Instructions => _instructions;

    /// <summary>Whether control never gets to its end, because its last instruction leads somewhere else.</summary>
    public bool IsClosed => _instructions is [.., IrTerminator];

    internal void Add(IrInstruction instruction) => _instructions.Add(instruction);

    /// <summary>Puts other instructions in place of all that are here.</summary>
    internal void Replace(IEnumerable<IrInstruction> instructions)
    {
        IrInstruction[] all = [.. instructions];
        _instructions.Clear();
        _instructions.AddRange(all);
    }
}

public sealed class IrFunction
{
    internal IrFunction(string name, IReadOnlyList<IrParameter> parameters, IrType result)
    {
        Name = name;
        Parameters = parameters;
        Result = result;
    }

    /// <summary>What the module calls it. In a module, each function has a name of its own.</summary>
    public string Name { get; }

    public IReadOnlyList<IrParameter> Parameters { get; }

    /// <summary>The type of what it returns. For a function that returns nothing, and for the entry point, this is <see cref="IrType.None"/>.</summary>
    public IrType Result { get; }

    public IrBlock Body { get; } = new();
}

/// <summary>A shader in the form for backends, which is called the intermediate form, or IR: an entry point with everything that it uses, and nothing else.</summary>
/// <remarks>
/// <para>It does the same as the source, but nothing in it is written in a short way any more:</para>
/// <list type="bullet">
/// <item>
/// Each instruction does one thing. Values come from memory only with <see cref="IrLoad"/>, and get there only with <see cref="IrStore"/>. The built-in functions for atomics
/// and textures are the only exceptions.
/// </item>
/// <item>What constants are made of has been calculated, also with those that the pipeline sets.</item>
/// <item>There are no jumps. Blocks are in each other, and never more than <see cref="MostDepth"/> of them. So whoever goes through them can use methods that call themselves.</item>
/// <item>No value comes out of a block. What a branch decides is in a variable.</item>
/// <item>An index that is known only while the shader runs is only in <see cref="IrAccess"/>. Functions for textures can have numbers of texels, layers, samples and levels like that.</item>
/// <item>The entry point gets each input as a parameter, and returns each output by itself. They are in no structure.</item>
/// <item>An external texture is a 2D texture of floats with one level.</item>
/// </list>
/// <para><see cref="ToString"/> shows it as text, and <see cref="Read"/> understands that.</para>
/// </remarks>
public sealed class IrModule
{
    /// <summary>How many blocks can be in each other, with the body of the function.</summary>
    public const int MostDepth = 512;

    internal IrModule(ShaderStages stage, IReadOnlyList<ShaderValue> inputs, IReadOnlyList<ShaderValue> outputs, IReadOnlyList<IrVariable> variables, IReadOnlyList<IrFunction> functions)
    {
        Stage = stage;
        Inputs = inputs;
        Outputs = outputs;
        Variables = variables;
        Functions = functions;
    }

    /// <summary>The only stage for which it is.</summary>
    public ShaderStages Stage { get; }

    /// <summary>How many invocations a workgroup has in each dimension. This is only for compute shaders.</summary>
    public (uint X, uint Y, uint Z) WorkgroupSize { get; init; }

    /// <summary>How many invocations a subgroup has to have. It is null if the device can choose.</summary>
    public uint? SubgroupSize { get; init; }

    /// <summary>What can still go wrong while it runs. Against everything else, there are guards in its code.</summary>
    public IrRisks Risks { get; init; } = IrRisks.All;

    /// <summary>What the parameters of the entry point are, one by one.</summary>
    public IReadOnlyList<ShaderValue> Inputs { get; }

    /// <summary>What the values are that the entry point returns, one by one.</summary>
    public IReadOnlyList<ShaderValue> Outputs { get; }

    /// <summary>The variables outside of functions.</summary>
    public IReadOnlyList<IrVariable> Variables { get; }

    /// <summary>All functions, each one behind all that it calls. So the entry point is the last one.</summary>
    public IReadOnlyList<IrFunction> Functions { get; }

    public IrFunction EntryPoint => Functions[^1];

    /// <summary>The type of an input or an output.</summary>
    internal static IrType FindType(ShaderValue value)
    {
        var scalar = new IrScalarType(value.Scalar);
        return value.BuiltIn == "clip_distances" ? new IrArrayType(scalar, (uint)value.Count) : value.Count == 1 ? scalar : new IrVectorType(value.Count, value.Scalar);
    }

    /// <summary>Checks that everything in it is as it has to be. If the compiler has made it, this finds nothing. It is for tests, and for those who change it.</summary>
    /// <returns>What is wrong.</returns>
    public IReadOnlyList<string> FindProblems() => IrVerifier.Check(this);

    /// <summary>Shows it as text, for people to read, and for tests.</summary>
    public override string ToString() => IrWriter.Write(this);

    /// <summary>Reads the text of a module. It can have mistakes of the kind in it that <see cref="FindProblems"/> finds.</summary>
    /// <exception cref="FormatException">The text has another form. The message has the line.</exception>
    public static IrModule Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return IrReader.Read(text);
    }
}
