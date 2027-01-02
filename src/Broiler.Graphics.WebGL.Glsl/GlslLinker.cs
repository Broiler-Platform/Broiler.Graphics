using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Decides whether a vertex shader and a fragment shader fit together (roadmap M4-6, M8-9): what goes from one
/// to the other, the uniforms that they share, and what the driver has room for. The driver checks much of
/// this too, but not every driver in the same way.
/// </summary>
internal sealed class GlslLinker
{
    // More would not help anybody, and a page can declare thousands of variables that do not fit.
    private const int MostMessages = 100;

    private readonly GlslInterface _vertex;
    private readonly GlslInterface _fragment;
    private readonly GlslResources _resources;
    private readonly GlslLinkRequest _request;
    private readonly List<string> _messages = [];

    /// <summary>Structures that have been compared. Others can contain them thousands of times.</summary>
    private readonly HashSet<(GlslStructure, GlslStructure, bool)> _compared = [];

    private readonly Dictionary<GlslVariable, int> _places = [];
    private readonly List<Captured> _captured = [];

    private bool _hasSamplerOfTwoPrecisions;

    private GlslLinker(GlslInterface vertex, GlslInterface fragment, GlslResources resources, GlslLinkRequest request)
    {
        _vertex = vertex;
        _fragment = fragment;
        _resources = resources;
        _request = request;
    }

    private bool IsEs300 => _vertex.Version == GlslVersion.Es300;

    public static GlslProgram Link(GlslTranslation vertex, GlslTranslation fragment, GlslResources resources, GlslLinkRequest request)
    {
        if (vertex.Interface is null || fragment.Interface is null)
            return GlslProgram.Failed([$"the {(vertex.Interface is null ? "vertex" : "fragment")} shader has errors of its own"]);
        if (vertex.Interface.Version != fragment.Interface.Version)
            return GlslProgram.Failed(["the two shaders are not written in the same version of the language"]);

        var linker = new GlslLinker(vertex.Interface, fragment.Interface, resources, request);
        linker.FindCaptured();
        linker.CheckVaryings();
        linker.CheckInvariance("gl_FragCoord", "gl_Position");
        linker.CheckInvariance("gl_PointCoord", "gl_PointSize");
        linker.CheckUniforms();
        linker.CheckBlocks();
        linker.PlaceAttributes();
        if (linker._messages.Count > 0)
            return GlslProgram.Failed(linker._messages);

        if (linker._hasSamplerOfTwoPrecisions && resources.KeepsPrecision)
        {
            (vertex, fragment) = (vertex.WithHighSamplers(), fragment.WithHighSamplers());

            // The longer word can only matter to a shader that was as long as it may be.
            if (vertex.DriverSource is null || fragment.DriverSource is null)
                return GlslProgram.Failed([$"the {(vertex.DriverSource is null ? "vertex" : "fragment")} shader becomes too long for a driver"]);
        }

        return linker.Describe(vertex, fragment);
    }

    private GlslProgram Describe(GlslTranslation vertex, GlslTranslation fragment)
    {
        // Both shaders can use the same uniform, and have the same block. Nobody says in which order a page finds them, but
        // browsers put samplers behind the others, and those of blocks at the end.
        List<GlslActiveVariable> uniforms = [.. _vertex.ActiveUniforms.Concat(_fragment.ActiveUniforms).DistinctBy(variable => variable.Name)
            .SelectMany(GlslInterface.PartsOf).OrderBy(uniform => GlslInterface.IsSampler(uniform.Type))];
        var blocks = new List<GlslActiveBlock>();
        foreach (GlslUniformBlock block in _vertex.Blocks.Concat(_fragment.Blocks).DistinctBy(block => block.Name))
        {
            uniforms.AddRange(GlslInterface.PartsOf(block, blocks.Count));
            bool IsUsedBy(GlslInterface shader) => shader.Blocks.Any(own => own.Name == block.Name && own.IsActive);
            var first = new GlslActiveBlock(block.Name, GlslNames.ForDriver(block), (int)GlslBlockLayout.SizeOf(block.Fields), IsUsedBy(_vertex), IsUsedBy(_fragment));
            if (block.ArraySize == 0)
                blocks.Add(first);
            for (int i = 0; i < block.ArraySize; i++)
            {
                string element = string.Create(CultureInfo.InvariantCulture, $"[{i}]");
                blocks.Add(first with { Name = first.Name + element, DriverName = first.DriverName + element });
            }
        }

        return GlslProgram.Linked(
            vertex,
            fragment,
            [.. _vertex.ActiveAttributes.SelectMany(variable => GlslInterface.PartsOf(variable).Select(part => part with { Location = _places.TryGetValue(variable, out int place) ? place : null }))],
            uniforms,
            blocks,
            [.. _fragment.Outputs.SelectMany(variable => GlslInterface.PartsOf(variable).Select(part => part with { Location = variable.Location ?? 0 }))],
            [.. _captured.Select(captured => new GlslActiveVariable(captured.Name, captured.DriverName, GlslInterface.NumberOf(captured.Type), 1))]);
    }

    private void Add(string message)
    {
        if (_messages.Count < MostMessages)
            _messages.Add(message);
    }

    /// <summary>
    /// Whatever a fragment shader reads, the vertex shader has to declare in the same way (GLSL ES 1.00,
    /// 4.3.5 and 4.6.4; GLSL ES 3.00, 4.3.9 and 4.3.10). It does not have to set it.
    /// </summary>
    private void CheckVaryings()
    {
        Dictionary<string, GlslVariable> sent = _vertex.Varyings.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        var shared = new List<GlslVariable>();
        foreach (GlslVariable read in _fragment.Varyings.Where(variable => variable.IsStaticallyUsed))
        {
            if (!sent.TryGetValue(read.Name, out GlslVariable? variable))
                Add($"varying '{read.Name}' is not declared in the vertex shader");
            else if (FindDifference(read.Name, new Part(variable), new Part(read), withPrecision: false) is { } difference)
                Add("varying " + difference);
            else if (!IsEs300 && variable.IsInvariant != read.IsInvariant)
                Add($"varying '{read.Name}' is invariant in only one of the shaders");
            else if ((variable.Interpolation == GlslInterpolation.Flat) != (read.Interpolation == GlslInterpolation.Flat))
                Add($"varying '{read.Name}' is flat in only one of the shaders");
            else
                shared.Add(read);
        }

        // What the language itself gives a fragment shader takes up room as well. Here, and for invariance,
        // browsers only count what can happen.
        IEnumerable<GlslVariable> given = _fragment.BuiltIns.Where(variable =>
            variable is { IsActive: true, Name: "gl_FragCoord" or "gl_FrontFacing" or "gl_PointCoord" });
        HashSet<string> sharedNames = [.. shared.Select(variable => variable.Name)];
        IEnumerable<(string, GlslType)> PartsSent(GlslVariable variable) => sharedNames.Contains(variable.Name)
            ? [(variable.Name, variable.Type)]
            : _captured.Where(captured => captured.Variable == variable).Select(captured => (captured.Name, captured.Type));
        (string, GlslType)[] all = [.. _vertex.Varyings.SelectMany(PartsSent), .. given.Select(variable => (variable.Name, variable.Type))];

        // Browsers do this in another way than the specification. Whatever fits in one of the two ways is fine.
        if (GlslPacking.FindMisfit(all, _resources.VaryingVectors) is { } misfit && GlslPacking.FindMisfit(all, _resources.VaryingVectors, likeBrowsers: true) is not null)
            Add($"varying '{misfit}' does not fit; the driver has room for {_resources.VaryingVectors} vectors");
    }

    /// <summary>
    /// What the fragment shader gets here is made from what the vertex shader sets, so it cannot be
    /// invariant alone (GLSL ES 1.00, 4.6.4). In GLSL ES 3.00, a fragment shader has no say in this.
    /// </summary>
    private void CheckInvariance(string read, string source)
    {
        if (_fragment.BuiltIn(read) is { IsInvariant: true, IsActive: true } && !_vertex.BuiltIn(source).IsInvariant)
            Add($"'{read}' can only be invariant if '{source}' is");
    }

    /// <summary>
    /// Looks up what is to be captured with transform feedback (OpenGL ES 3.0, 2.12.8). Browsers do not allow this for arrays.
    /// </summary>
    private void FindCaptured()
    {
        long components = 0;
        foreach (string name in _request.CapturedVaryings)
        {
            if (_captured.Exists(captured => captured.Name == name))
                Add($"'{name}' cannot be captured twice");
            else if (name.Contains('[', StringComparison.Ordinal))
                Add($"'{name}' cannot be captured, because it is part of an array");
            else if (FindCaptured(name) is not { } found)
                Add($"'{name}' cannot be captured, because the vertex shader has no such output");
            else if (found.Type.IsArray || found.Type.IsStructure)
                Add($"'{name}' cannot be captured, because it is {(found.Type.IsArray ? "an array" : "a structure")}");
            else if (_request.CapturesSeparately && found.Type.Size > _resources.SeparatelyCapturedComponents)
                Add($"'{name}' cannot be captured into a buffer of its own, because it has more than {_resources.SeparatelyCapturedComponents} components");
            else
            {
                _captured.Add(found);
                components += found.Type.Size;
            }
        }

        if (!_request.CapturesSeparately && components > _resources.CapturedComponents)
            Add($"{components} components are to be captured; the driver has room for {_resources.CapturedComponents}");
    }

    private Captured? FindCaptured(string name)
    {
        string[] path = name.Split('.');
        IEnumerable<GlslVariable> builtIns = _vertex.BuiltIns.Where(variable => variable is { IsActive: true, Name: "gl_Position" or "gl_PointSize" });
        if (_vertex.Varyings.Concat(builtIns).FirstOrDefault(variable => variable.Name == path[0]) is not { } variable)
            return null;

        var found = new Captured(name, variable.IsBuiltIn ? variable.Name : GlslNames.ForDriver(variable), variable.Type, variable);
        foreach (string field in path.Skip(1))
        {
            if (found.Type.IsArray || found.Type.Structure?.Find(field) is not { } next)
                return null;
            found = found with { DriverName = $"{found.DriverName}.{GlslNames.ForDriver(field)}", Type = next.Type };
        }

        return found;
    }

    private void CheckUniforms()
    {
        // The shaders share one set of uniforms, so two of the same name have to be the same (GLSL ES 1.00,
        // 4.3.4). Browsers look at the precision only if both shaders use the uniform.
        Dictionary<string, GlslVariable> known = _vertex.Uniforms.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        foreach (GlslVariable uniform in _fragment.Uniforms)
        {
            if (known.TryGetValue(uniform.Name, out GlslVariable? other)
                && FindDifference(uniform.Name, new Part(other), new Part(uniform), uniform.IsStaticallyUsed && other.IsStaticallyUsed) is { } difference)
            {
                Add("uniform " + difference);
            }
        }

        long samplers = CheckRoom("vertex", [.. _vertex.ActiveUniforms], _resources.VertexUniformVectors, _resources.VertexTextureImageUnits)
            + CheckRoom("fragment", [.. _fragment.ActiveUniforms], _resources.FragmentUniformVectors, _resources.TextureImageUnits);
        if (samplers > _resources.CombinedTextureImageUnits)
            Add($"the two shaders use {samplers} samplers together; the driver has room for {_resources.CombinedTextureImageUnits}");
    }

    /// <summary>
    /// Checks whether the driver has room for the uniforms of a shader. Answers how many samplers there
    /// are, or 0 if that alone is too many.
    /// </summary>
    private long CheckRoom(string stage, GlslVariable[] uniforms, int vectors, int units)
    {
        long samplers = uniforms.Sum(uniform => uniform.Type.SamplerCount);
        if (samplers > units)
        {
            Add($"the {stage} shader uses {samplers} samplers; the driver has room for {units}");
            return 0;
        }

        // GLSL ES 3.00 does not say how uniforms are packed, and browsers give each of them vectors of its own.
        string? misfit = null;
        if (IsEs300)
        {
            long free = vectors;
            misfit = uniforms.FirstOrDefault(uniform => (free -= uniform.Type.VectorCount) < 0)?.Name;
        }
        else
        {
            misfit = GlslPacking.FindMisfit(uniforms.Select(uniform => (uniform.Name, uniform.Type)), vectors);
        }

        if (misfit is not null)
            Add($"uniform '{misfit}' does not fit; the driver has room for {vectors} vectors in a {stage} shader");
        return samplers;
    }

    /// <summary>
    /// Two blocks of one name have to be the same in everything, whether the shaders use them or not (GLSL ES 3.00, 4.3.7). Each
    /// takes up room as well, for the page has to give it a buffer.
    /// </summary>
    private void CheckBlocks()
    {
        Dictionary<string, GlslUniformBlock> known = _vertex.Blocks.ToDictionary(block => block.Name, StringComparer.Ordinal);
        foreach (GlslUniformBlock block in _fragment.Blocks)
        {
            if (!known.TryGetValue(block.Name, out GlslUniformBlock? other))
                continue;
            if (block.HasInstanceName != other.HasInstanceName)
                Add($"uniform block '{block.Name}' has an instance name in only one of the shaders");
            else if (FindDifference(block.Name, new Part(other), new Part(block), withPrecision: true) is { } difference)
                Add("uniform block " + difference);
        }

        CheckOpenNames();
        long count = CheckRoomForBlocks("vertex", _vertex.Blocks, _resources.VertexUniformBlocks) + CheckRoomForBlocks("fragment", _fragment.Blocks, _resources.FragmentUniformBlocks);
        if (count > _resources.CombinedUniformBlocks)
            Add($"the two shaders have {count} blocks of uniforms together; the driver has room for {_resources.CombinedUniformBlocks}");
        foreach (GlslUniformBlock block in _vertex.Blocks.Concat(_fragment.Blocks).DistinctBy(block => block.Name))
        {
            if (GlslBlockLayout.SizeOf(block.Fields) is var size && size > _resources.UniformBlockSize)
                Add($"uniform block '{block.Name}' takes {size} bytes; the driver has room for {_resources.UniformBlockSize}");
        }
    }

    /// <summary>
    /// The uniforms of a block without an instance name have only their own names, as those outside of blocks have. So a
    /// name can mean only one of them, even if each is in another shader.
    /// </summary>
    private void CheckOpenNames()
    {
        static IEnumerable<(string Name, string? Block)> OpenNames(GlslInterface shader) =>
            shader.Uniforms.Select(uniform => (uniform.Name, (string?)null))
                .Concat(shader.Blocks.Where(block => !block.HasInstanceName).SelectMany(block => block.Fields.Fields.Select(field => (field.Name, (string?)block.Name))));

        Dictionary<string, string?> known = OpenNames(_vertex).ToDictionary(item => item.Name, item => item.Block, StringComparer.Ordinal);
        foreach ((string name, string? block) in OpenNames(_fragment))
        {
            if (known.TryGetValue(name, out string? other) && other != block)
                Add($"uniform '{name}' is {Where(other)} in the vertex shader and {Where(block)} in the fragment shader");
        }

        static string Where(string? block) => block is null ? "in no block" : $"in block '{block}'";
    }

    private long CheckRoomForBlocks(string stage, IReadOnlyList<GlslUniformBlock> blocks, int limit)
    {
        long count = blocks.Sum(block => Math.Max(block.ArraySize, 1L));
        if (count <= limit)
            return count;

        Add($"the {stage} shader has {count} blocks of uniforms; the driver has room for {limit}");
        return 0;
    }

    /// <summary>
    /// Gives each attribute the place that the shader or the page wants, and the others the first ones that are left. A
    /// matrix takes a place for each column. No two can share one (WebGL 1.0, 6.31). In GLSL ES 3.00, this goes for those
    /// that the shader does not use as well (WebGL 2.0, 6.17).
    /// </summary>
    private void PlaceAttributes()
    {
        GlslVariable[] attributes = [.. _vertex.Attributes.Where(variable => IsEs300 || variable.IsActive)];
        int needed = attributes.Sum(variable => variable.Type.Columns);
        if (needed > _resources.VertexAttribs)
        {
            Add($"the attributes need {needed} places; the driver has {_resources.VertexAttribs}");
            return;
        }

        var owners = new string?[_resources.VertexAttribs];
        string? OwnerAt(GlslVariable attribute, int place) => owners.AsSpan(place, attribute.Type.Columns).ToArray().FirstOrDefault(owner => owner is not null);
        void Place(GlslVariable attribute, int place)
        {
            owners.AsSpan(place, attribute.Type.Columns).Fill(attribute.Name);
            _places.Add(attribute, place);
        }

        var others = new List<GlslVariable>();
        foreach (GlslVariable attribute in attributes)
        {
            long place = attribute.Location ?? (_request.AttributeLocations.TryGetValue(attribute.Name, out uint wanted) ? wanted : -1L);
            if (place < 0)
                others.Add(attribute);
            else if (place + attribute.Type.Columns > owners.Length)
                Add($"attribute '{attribute.Name}' does not fit at {place}; the driver has {owners.Length} places");
            else if (OwnerAt(attribute, (int)place) is { } owner)
                Add($"attribute '{attribute.Name}' cannot be at {place}, where '{owner}' is");
            else
                Place(attribute, (int)place);
        }

        foreach (GlslVariable attribute in others)
        {
            int place = 0;
            while (place + attribute.Type.Columns <= owners.Length && OwnerAt(attribute, place) is not null)
                place++;
            if (place + attribute.Type.Columns <= owners.Length)
                Place(attribute, place);
            else
                Add($"there is no place left for attribute '{attribute.Name}'");
        }
    }

    /// <summary>
    /// Says what is different about two variables or blocks, or null. For structures, that can also be their names,
    /// and the names and the order of their fields.
    /// </summary>
    private string? FindDifference(string name, Part vertex, Part fragment, bool withPrecision)
    {
        (GlslType first, GlslType second) = (vertex.Type, fragment.Type);
        if (first with { Structure = null } != second with { Structure = null } || first.Structure?.Name != second.Structure?.Name)
            return $"'{name}' is of type '{first}' in the vertex shader and '{second}' in the fragment shader";
        if (vertex.IsRowMajor != fragment.IsRowMajor)
            return $"'{name}' is row_major in only one of the shaders";

        if (withPrecision && vertex.Precision != fragment.Precision)
        {
            if (!first.IsSampler)
                return $"'{name}' is {GlslWords.TextOf(vertex.Precision)} in the vertex shader and {GlslWords.TextOf(fragment.Precision)} in the fragment shader";
            _hasSamplerOfTwoPrecisions = true;
        }

        if (first.Structure is not { } one || second.Structure is not { } other || !_compared.Add((one, other, withPrecision)))
            return null;
        if (one.Fields.Count != other.Fields.Count)
            return $"'{name}' has {one.Fields.Count} fields in the vertex shader and {other.Fields.Count} in the fragment shader";
        foreach ((GlslField field, GlslField sibling) in one.Fields.Zip(other.Fields))
        {
            if (field.Name != sibling.Name)
                return $"'{name}' has a field '{field.Name}' in the vertex shader where it has '{sibling.Name}' in the fragment shader";
            if (FindDifference($"{name}.{field.Name}", new Part(field), new Part(sibling), withPrecision) is { } difference)
                return difference;
        }

        return null;
    }

    /// <summary>What two shaders have to agree about.</summary>
    private readonly record struct Part(GlslType Type, GlslPrecision Precision, bool IsRowMajor)
    {
        public Part(GlslVariable variable)
            : this(variable.Type, variable.Precision, false)
        {
        }

        public Part(GlslField field)
            : this(field.Type, field.Precision, field.IsRowMajor)
        {
        }

        public Part(GlslUniformBlock block)
            : this(new GlslType(GlslBasicType.Structure, Structure: block.Fields, ArraySize: block.ArraySize), GlslPrecision.None, false)
        {
        }
    }

    /// <param name="Name">What the page calls it.</param>
    /// <param name="Variable">The output that it is, or that it is a field of.</param>
    private sealed record Captured(string Name, string DriverName, GlslType Type, GlslVariable Variable);
}
