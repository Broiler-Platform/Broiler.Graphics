using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Finds what links an entry point with the rest of a pipeline. The module has no errors.</summary>
internal sealed class InterfaceReader
{
    private readonly Dictionary<Declaration, ShaderResource> _resources;
    private readonly WgslType? _immediate;
    private readonly OriginFinder _origins = new();

    /// <param name="order">Everything that the module declares outside of functions, behind all that it needs.</param>
    public InterfaceReader(FunctionDeclaration function, Declaration[] order)
    {
        HashSet<Declaration> needed = NameResolver.FindNeeded(function);
        Function = function;
        Needed = [.. order.Where(needed.Contains)];

        Inputs = [.. function.Parameters.SelectMany(parameter => MakeValues(parameter.Name.Text, parameter.ResolvedType!, parameter.Link!))];
        Outputs = function.ReturnType is null ? [] : [.. MakeValues(null, function.ResolvedType!, function.ResultLink!)];

        VariableDeclaration[] variables = [.. Needed.OfType<VariableDeclaration>()];
        Constants = [.. variables.Where(variable => variable.Kind == VariableKind.Override).OrderBy(constant => constant.Start).Select(MakeConstant)];
        Dictionary<Declaration, long> views = FindViews();
        _resources = variables.Where(variable => variable.ResolvedType is ReferenceType { IsResource: true })
            .ToDictionary(variable => (Declaration)variable, variable => MakeResource(variable, views.GetValueOrDefault(variable)));
        Resources = [.. _resources.Values.OrderBy(resource => resource.Group).ThenBy(resource => resource.Binding)];

        // There is only one variable for these data, and it has a size.
        _immediate = variables.Select(variable => variable.ResolvedType).OfType<ReferenceType>().FirstOrDefault(type => type.Space == AddressSpace.Immediate)?.Store;
        ImmediateSize = _immediate is null ? 0 : (uint)WgslType.RoundUp(SlotSize, _immediate.LeastByteSize);
    }

    private const int SlotSize = 4;

    public FunctionDeclaration Function { get; }

    /// <summary>The function and everything that it needs, each one behind all that it needs itself.</summary>
    public Declaration[] Needed { get; }

    public IReadOnlyList<ShaderValue> Inputs { get; }

    public IReadOnlyList<ShaderValue> Outputs { get; }

    public IReadOnlyList<ShaderResource> Resources { get; }

    public IReadOnlyList<ShaderConstant> Constants { get; }

    public uint ImmediateSize { get; }

    private IEnumerable<FunctionDeclaration> Functions => Needed.OfType<FunctionDeclaration>();

    public bool UsesImmediate(uint slot) => _immediate is not null && HasData(_immediate, (long)slot * SlotSize);

    /// <summary>Finds out whether a type has data in four bytes, or whether these only fill a gap.</summary>
    /// <param name="start">Where the bytes begin, counted from the beginning of the type. This can be before it.</param>
    private static bool HasData(WgslType type, long start) => start > -SlotSize && start < type.LeastByteSize && type switch
    {
        StructType structure => structure.Members.Any(member => HasData(member.Type, start - member.Offset)),
        MatrixType matrix => Enumerable.Range(0, matrix.Columns).Any(column => HasData(matrix.GetPart(0), start - column * WgslType.RoundUp(matrix.Alignment, matrix.GetPart(0).LeastByteSize))),
        _ => true,
    };

    /// <summary>Finds which textures the shader reads with which samplers.</summary>
    public IReadOnlyList<SamplerUse> FindSamplerUses()
    {
        // A function can get both as parameters. Then only its calls show what these are. So for each function, this keeps what still depends on them.
        var open = new Dictionary<FunctionDeclaration, HashSet<(Declaration Texture, Declaration Sampler)>>();
        var uses = new HashSet<(Declaration Texture, Declaration Sampler)>();
        foreach (FunctionDeclaration function in Functions)
        {
            var own = new HashSet<(Declaration Texture, Declaration Sampler)>();
            foreach (CallExpression call in function.Calls)
            {
                if (call.Callee.Declaration is not FunctionDeclaration called)
                {
                    if (Array.Find(call.Arguments, argument => argument.TargetType is SamplerType) is { } sampler)
                        Add(_origins.Find(Array.Find(call.Arguments, argument => argument.TargetType is TextureType)!)!, _origins.Find(sampler)!);
                    continue;
                }

                if (open[called].Count == 0)
                    continue;
                Dictionary<Declaration, Declaration> arguments = call.Arguments.Zip(called.Parameters).Where(pair => pair.Second.ResolvedType is TextureType or SamplerType)
                    .ToDictionary(pair => (Declaration)pair.Second, pair => _origins.Find(pair.First)!);
                foreach ((Declaration texture, Declaration sampler) in open[called])
                    Add(arguments.GetValueOrDefault(texture, texture), arguments.GetValueOrDefault(sampler, sampler));
            }

            open.Add(function, own);

            void Add(Declaration texture, Declaration sampler) => (texture is Parameter || sampler is Parameter ? own : uses).Add((texture, sampler));
        }

        return [.. uses.Select(use => new SamplerUse(_resources[use.Texture], (ShaderSampler)_resources[use.Sampler]))
            .OrderBy(use => (use.Texture.Group, use.Texture.Binding, use.Sampler.Group, use.Sampler.Binding))];
    }

    /// <summary>Finds how many bytes the largest view of each buffer needs at least, wherever it begins. Functions can also get a pointer to the buffer.</summary>
    private Dictionary<Declaration, long> FindViews()
    {
        var sizes = new Dictionary<Declaration, long>();
        foreach (CallExpression call in Functions.SelectMany(function => function.Calls))
        {
            if (call is { Signature: not null, Type: PointerType { Store: var type } })
                Add(call.Arguments[0], type.LeastByteSize);
            else if (call.Callee.Declaration is FunctionDeclaration called)
            {
                foreach ((Expression argument, Parameter parameter) in call.Arguments.Zip(called.Parameters))
                {
                    if (sizes.TryGetValue(parameter, out long size))
                        Add(argument, size);
                }
            }
        }

        return sizes;

        void Add(Expression buffer, long size)
        {
            Declaration origin = _origins.Find(buffer)!;
            sizes[origin] = Math.Max(sizes.GetValueOrDefault(origin), size);
        }
    }

    /// <param name="view">How many bytes the largest view of it needs at least, if it is a buffer.</param>
    private static ShaderResource MakeResource(VariableDeclaration variable, long view)
    {
        var type = (ReferenceType)variable.ResolvedType!;
        string name = variable.Name.Text;
        uint group = GetNumber(AttributeKind.Group), binding = GetNumber(AttributeKind.Binding);
        return type.Store switch
        {
            SamplerType sampler => new ShaderSampler(name, group, binding, sampler.IsComparison),
            TextureType { Name: "texture_external" } => new ShaderExternalTexture(name, group, binding),
            TextureType { Format: { } format } texture => new ShaderStorageTexture(name, group, binding, FindDimension(texture), format, texture.Access),
            TextureType texture => new ShaderTexture(
                name, group, binding, FindDimension(texture), texture.Channel == Scalars.None ? ShaderScalar.F32 : FindScalar(texture.Channel),
                IsDepth: texture.Name.Contains("_depth_", StringComparison.Ordinal), IsMultisampled: texture.Name.Contains("_multisampled_", StringComparison.Ordinal)),
            var store => new ShaderBuffer(name, group, binding, type.Space == AddressSpace.Uniform, type.Access == Access.ReadWrite, (ulong)FindSize(store, view)),
        };

        uint GetNumber(AttributeKind kind) => (uint)SyntaxAttribute.Find(variable.Attributes, kind)!.GetNumber()!.Value;
    }

    /// <summary>Finds how many bytes a buffer needs at least. An array without a size counts as one with a single element.</summary>
    private static long FindSize(WgslType store, long view) => store switch
    {
        BufferType { Size: null } => view,
        StructType structure => WgslType.RoundUp(structure.Alignment, structure.LeastByteSize),
        _ => store.LeastByteSize,
    };

    internal static TextureDimension FindDimension(TextureType texture) => texture.Name switch
    {
        [.., '1', 'd'] => TextureDimension.D1,
        [.., '3', 'd'] => TextureDimension.D3,
        [.., 'c', 'u', 'b', 'e'] => TextureDimension.Cube,
        var name when name.EndsWith("cube_array", StringComparison.Ordinal) => TextureDimension.CubeArray,
        var name when name.EndsWith("2d_array", StringComparison.Ordinal) => TextureDimension.D2Array,
        _ => TextureDimension.D2,
    };

    /// <summary>Makes an input or output, or one for each member if it is a structure.</summary>
    private IEnumerable<ShaderValue> MakeValues(string? name, WgslType type, StageLink link)
    {
        if (type is not StructType structure)
            return [MakeValue(name, type, link)];
        StructDeclaration declared = Needed.OfType<StructDeclaration>().First(declaration => declaration.Name.Text == structure.Name);
        return declared.Members.Zip(structure.Members, (member, described) => MakeValue(described.Name, described.Type, member.Link!));
    }

    private static ShaderValue MakeValue(string? name, WgslType type, StageLink link) => new()
    {
        Name = name,
        Scalar = FindScalar(type.Scalar),
        Count = type is ScalarType ? 1 : (int)type.PartCount!.Value,
        Location = (uint?)link.Location,
        BuiltIn = link.BuiltIn?.Name,
        Interpolation = link.Interpolation,
        Sampling = link.Sampling,
        BlendSource = (uint?)link.BlendSource,
        DepthMode = link.DepthMode,
        IsInvariant = link.IsInvariant,
    };

    private static ShaderConstant MakeConstant(VariableDeclaration constant) => new(
        constant.Name.Text, (uint?)SyntaxAttribute.Find(constant.Attributes, AttributeKind.Id)?.GetNumber(), FindScalar(constant.ResolvedType!.Scalar), constant.Initializer is not null);

    internal static ShaderScalar FindScalar(Scalars scalar) => scalar switch
    {
        Scalars.Bool => ShaderScalar.Bool,
        Scalars.I32 => ShaderScalar.I32,
        Scalars.U32 => ShaderScalar.U32,
        Scalars.F16 => ShaderScalar.F16,
        _ => ShaderScalar.F32,
    };
}
