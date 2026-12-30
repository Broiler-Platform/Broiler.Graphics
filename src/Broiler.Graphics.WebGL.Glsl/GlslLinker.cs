using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Decides whether a vertex shader and a fragment shader fit together (roadmap M4-6): what goes from one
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
    private readonly List<string> _messages = [];

    /// <summary>Structures that have been compared. Others can contain them thousands of times.</summary>
    private readonly HashSet<(GlslStructure, GlslStructure, bool)> _compared = [];

    private bool _hasSamplerOfTwoPrecisions;

    private GlslLinker(GlslInterface vertex, GlslInterface fragment, GlslResources resources)
    {
        _vertex = vertex;
        _fragment = fragment;
        _resources = resources;
    }

    public static GlslProgram Link(GlslTranslation vertex, GlslTranslation fragment, GlslResources resources)
    {
        if (vertex.Interface is null || fragment.Interface is null)
            return GlslProgram.Failed([$"the {(vertex.Interface is null ? "vertex" : "fragment")} shader has errors of its own"]);

        var linker = new GlslLinker(vertex.Interface, fragment.Interface, resources);
        linker.CheckVaryings();
        linker.CheckInvariance("gl_FragCoord", "gl_Position");
        linker.CheckInvariance("gl_PointCoord", "gl_PointSize");
        linker.CheckUniforms();
        linker.CheckAttributes();
        if (linker._messages.Count > 0)
            return GlslProgram.Failed(linker._messages);

        if (linker._hasSamplerOfTwoPrecisions)
        {
            (vertex, fragment) = (vertex.WithHighSamplers(), fragment.WithHighSamplers());

            // The longer word can only matter to a shader that was as long as it may be.
            if (vertex.DriverSource is null || fragment.DriverSource is null)
                return GlslProgram.Failed([$"the {(vertex.DriverSource is null ? "vertex" : "fragment")} shader becomes too long for a driver"]);
        }

        // Both shaders can use the same uniform.
        IEnumerable<GlslVariable> uniforms = vertex.Interface!.ActiveUniforms.Concat(fragment.Interface!.ActiveUniforms).DistinctBy(variable => variable.Name);
        return GlslProgram.Linked(
            vertex,
            fragment,
            [.. vertex.Interface.Attributes.Where(variable => variable.IsActive).SelectMany(GlslInterface.PartsOf)],
            [.. uniforms.SelectMany(GlslInterface.PartsOf)]);
    }

    private void Add(string message)
    {
        if (_messages.Count < MostMessages)
            _messages.Add(message);
    }

    /// <summary>
    /// Whatever a fragment shader reads, the vertex shader has to declare in the same way (GLSL ES 1.00,
    /// 4.3.5 and 4.6.4). It does not have to set it.
    /// </summary>
    private void CheckVaryings()
    {
        Dictionary<string, GlslVariable> sent = _vertex.Varyings.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        var shared = new List<GlslVariable>();
        foreach (GlslVariable read in _fragment.Varyings.Where(variable => variable.IsStaticallyUsed))
        {
            if (!sent.TryGetValue(read.Name, out GlslVariable? variable))
                Add($"varying '{read.Name}' is not declared in the vertex shader");
            else if (variable.Type != read.Type)
                Add($"varying '{read.Name}' is of type '{variable.Type}' in the vertex shader and '{read.Type}' in the fragment shader");
            else if (variable.IsInvariant != read.IsInvariant)
                Add($"varying '{read.Name}' is invariant in only one of the shaders");
            else
                shared.Add(read);
        }

        // What the language itself gives a fragment shader takes up room as well. Here, and for invariance,
        // browsers only count what can happen.
        IEnumerable<GlslVariable> given = _fragment.BuiltIns.Where(variable =>
            variable is { IsActive: true, Name: "gl_FragCoord" or "gl_FrontFacing" or "gl_PointCoord" });
        if (GlslPacking.FindMisfit(shared.Concat(given), _resources.VaryingVectors) is { } misfit)
            Add($"varying '{misfit}' does not fit; the driver has room for {_resources.VaryingVectors} vectors");
    }

    /// <summary>
    /// What the fragment shader gets here is made from what the vertex shader sets, so it cannot be
    /// invariant alone (GLSL ES 1.00, 4.6.4).
    /// </summary>
    private void CheckInvariance(string read, string source)
    {
        if (_fragment.BuiltIn(read) is { IsInvariant: true, IsActive: true } && !_vertex.BuiltIn(source).IsInvariant)
            Add($"'{read}' can only be invariant if '{source}' is");
    }

    private void CheckUniforms()
    {
        // The shaders share one set of uniforms, so two of the same name have to be the same (GLSL ES 1.00,
        // 4.3.4). Browsers look at the precision only if both shaders use the uniform.
        Dictionary<string, GlslVariable> known = _vertex.Uniforms.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        foreach (GlslVariable uniform in _fragment.Uniforms)
        {
            if (known.TryGetValue(uniform.Name, out GlslVariable? other)
                && FindDifference(uniform.Name, (other.Type, other.Precision), (uniform.Type, uniform.Precision), uniform.IsStaticallyUsed && other.IsStaticallyUsed) is { } difference)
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

        if (GlslPacking.FindMisfit(uniforms, vectors) is { } misfit)
            Add($"uniform '{misfit}' does not fit; the driver has room for {vectors} vectors in a {stage} shader");
        return samplers;
    }

    private void CheckAttributes()
    {
        // A matrix takes a place for each column.
        int places = _vertex.Attributes.Where(variable => variable.IsActive).Sum(variable => variable.Type.Columns);
        if (places > _resources.VertexAttribs)
            Add($"the attributes need {places} places; the driver has {_resources.VertexAttribs}");
    }

    /// <summary>
    /// Says what is different about two uniforms, or null. For structures, that can also be their names,
    /// and the names and the order of their fields.
    /// </summary>
    private string? FindDifference(
        string name, (GlslType Type, GlslPrecision Precision) vertex, (GlslType Type, GlslPrecision Precision) fragment, bool withPrecision)
    {
        (GlslType first, GlslType second) = (vertex.Type, fragment.Type);
        if (first with { Structure = null } != second with { Structure = null } || first.Structure?.Name != second.Structure?.Name)
            return $"'{name}' is of type '{first}' in the vertex shader and '{second}' in the fragment shader";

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
            if (FindDifference($"{name}.{field.Name}", (field.Type, field.Precision), (sibling.Type, sibling.Precision), withPrecision) is { } difference)
                return difference;
        }

        return null;
    }
}
