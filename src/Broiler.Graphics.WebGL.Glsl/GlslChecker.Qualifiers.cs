using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslChecker
{
    private const string OnlyStd140 = "WebGL has only the layout std140";

    /// <summary>The outputs of a fragment shader in GLSL ES 3.00, each with its place in the text.</summary>
    private readonly List<(GlslVariable Variable, GlslPosition Position)> _outputs = [];

    /// <summary>What <c>layout(row_major) uniform;</c> has set for the blocks that follow.</summary>
    private bool _isRowMajor;

    // ---- what a variable is ------------------------------------------------------------------------

    /// <summary>
    /// What the word in front of a type makes of a variable. What goes in and out depends on the kind of shader in GLSL
    /// ES 3.00, and has words of its own in GLSL ES 1.00.
    /// </summary>
    private GlslVariableKind KindOf(GlslQualifiers qualifiers) => qualifiers.Storage switch
    {
        // Inside a function there is only const, and the parser has reported everything else.
        GlslStorage.Const => GlslVariableKind.Constant,
        _ when !_scopes.IsGlobal => GlslVariableKind.Ordinary,
        GlslStorage.Uniform => GlslVariableKind.Uniform,
        GlslStorage.Attribute => GlslVariableKind.Attribute,
        GlslStorage.Varying => GlslVariableKind.Varying,
        GlslStorage.In => _stage == GlslStage.Vertex ? GlslVariableKind.Attribute : GlslVariableKind.Varying,
        GlslStorage.Out => _stage == GlslStage.Vertex ? GlslVariableKind.Varying : GlslVariableKind.Output,
        _ => GlslVariableKind.Ordinary,
    };

    /// <summary>
    /// Checks whether the qualifiers of GLSL ES 3.00 go together (4.3 and 4.6). Answers the location that they give, if any.
    /// </summary>
    private int? CheckQualifiers(GlslQualifiers qualifiers, GlslVariableKind kind, int variables)
    {
        if (!IsEs300 || !_scopes.IsGlobal)
            return null;
        if (qualifiers.IsInvariant && qualifiers.Storage != GlslStorage.Out)
            Error(qualifiers, "invariant", "only what leaves a shader can be invariant");
        if ((qualifiers.Interpolation != GlslInterpolation.None || qualifiers.IsCentroid) && kind != GlslVariableKind.Varying)
            Error(qualifiers, "", "flat, smooth and centroid are only for what goes from a vertex shader to a fragment shader");

        int? location = null;
        foreach (GlslLayoutSyntax item in qualifiers.Layout)
        {
            if (item.Name != "location")
                Error(item, item.Name, IsBlockLayout(item.Name) ? "is only for blocks of uniforms" : "is no layout that the language knows");
            else if (kind is not (GlslVariableKind.Attribute or GlslVariableKind.Output))
                Error(item, item.Name, "only attributes of a vertex shader and outputs of a fragment shader have a location");
            else if (location is not null)
                Error(item, item.Name, "is there twice");
            else if (variables > 1)
                Error(item, item.Name, "two variables cannot share a location");
            else
                location = ReadLocation(item);
        }

        return location;
    }

    private int? ReadLocation(GlslLayoutSyntax item)
    {
        if (item.Value is null)
            Error(item, item.Name, "needs a number, as in \"location = 0\"");
        else if (!GlslNumbers.TryReadInteger(item.Value, out uint value) || value > int.MaxValue)
            Error(item, item.Value, "number is too large");
        else
            return (int)value;
        return null;
    }

    private static bool IsBlockLayout(string name) => name is "std140" or "shared" or "packed" or "row_major" or "column_major";

    /// <summary>Why a variable of this kind cannot have this type, or null if it can.</summary>
    private string? ProblemWith(GlslVariableKind kind, GlslQualifiers qualifiers, GlslType type)
    {
        if (type.IsUnknown)
            return null;
        if (type.IsVoid)
            return "a variable cannot have this type";
        if (type.ContainsSampler && kind != GlslVariableKind.Uniform)
            return "samplers can only be uniforms or parameters of a function";
        return IsEs300 ? ProblemInEs300(kind, qualifiers, type) : ProblemInEs100(kind, type);
    }

    /// <summary>The rules of GLSL ES 1.00 (4.3).</summary>
    private static string? ProblemInEs100(GlslVariableKind kind, GlslType type) => kind switch
    {
        GlslVariableKind.Attribute or GlslVariableKind.Varying when type.Basic != GlslBasicType.Float => "attributes and varyings can only be made of floating point numbers",
        GlslVariableKind.Attribute when type.IsArray => "an attribute cannot be an array",
        GlslVariableKind.Constant when type.ContainsArray => "an array cannot be constant, because nothing can give it a value in this version of the language",
        _ => null,
    };

    /// <summary>The rules of GLSL ES 3.00 (4.3.4 and 4.3.6).</summary>
    private static string? ProblemInEs300(GlslVariableKind kind, GlslQualifiers qualifiers, GlslType type)
    {
        bool isStructure = type.Basic == GlslBasicType.Structure;
        switch (kind)
        {
            case GlslVariableKind.Attribute when isStructure || type.IsArray || type.Basic == GlslBasicType.Bool:
                return "an attribute has to be a number, a vector of numbers or a matrix";
            case GlslVariableKind.Output when isStructure || type.Basic == GlslBasicType.Bool || type.Columns > 1:
                return "an output of a fragment shader has to be a number or a vector of numbers, or an array of them";
            case GlslVariableKind.Varying:
                if (isStructure && (type.IsArray || type.Structure!.ContainsArray || type.Structure.Nesting > 1))
                    return "no array of structures can go from a vertex shader to a fragment shader, and no structure with an array or another structure in it";
                if (Contains(GlslBasicType.Bool))
                    return "truth values cannot go from a vertex shader to a fragment shader";
                if (qualifiers.Interpolation != GlslInterpolation.Flat && (Contains(GlslBasicType.Int) || Contains(GlslBasicType.UInt)))
                    return "there is nothing between two whole numbers, so this needs \"flat\" in front";
                return null;
            default:
                return null;
        }

        bool Contains(GlslBasicType basic) => type.Structure?.Fields.Any(field => field.Type.Basic == basic) ?? type.Basic == basic;
    }

    /// <summary>
    /// What is wrong with a type that has no variable after it, or null. Nobody should mind what stands in front of it
    /// (GLSL ES 3.00, 4.8), but browsers check some of the rules anyway.
    /// </summary>
    private string? ProblemAlone(GlslVariableKind kind, GlslQualifiers qualifiers, GlslType type)
    {
        if (!IsEs300)
            return type.Basic is GlslBasicType.Int or GlslBasicType.Bool ? ProblemWith(kind, qualifiers, type) : null;
        bool isHarmless = type.IsUnknown
            || (type.Basic == GlslBasicType.Structure && (kind == GlslVariableKind.Output || (kind == GlslVariableKind.Attribute && !type.IsArray)));
        return isHarmless ? null : ProblemInEs300(kind, qualifiers, type);
    }

    // ---- outputs -----------------------------------------------------------------------------------

    /// <summary>
    /// Checks where the variables with a location go. Two outputs cannot go to the same buffer, and if there is more than
    /// one, each has to say where it goes (GLSL ES 3.00, 4.3.8.2). Two attributes at one place are for the linker to report.
    /// </summary>
    private void CheckLocations()
    {
        var taken = new GlslVariable?[_resources.DrawBuffers];
        foreach ((GlslVariable variable, GlslPosition position) in _outputs)
        {
            if (variable.Location is null && _outputs.Count > 1)
            {
                _diagnostics.Error(position, variable.Name, "needs a location, as in \"layout(location = 0)\", because there is more than one output");
                continue;
            }

            int first = variable.Location ?? 0;
            int count = Math.Max(variable.Type.ArraySize, 1);
            if (first > taken.Length - count)
            {
                _diagnostics.Error(position, variable.Name, string.Create(CultureInfo.InvariantCulture, $"location is too large; the driver has {taken.Length} buffers to draw to"));
                continue;
            }

            for (int i = first; i < first + count; i++)
            {
                if (taken[i] is { } other)
                {
                    _diagnostics.Error(position, variable.Name, string.Create(CultureInfo.InvariantCulture, $"location {i} is taken by '{other.Name}'"));
                    break;
                }

                taken[i] = variable;
            }
        }
    }

    // ---- blocks of uniforms ------------------------------------------------------------------------

    /// <summary>
    /// Reads what a layout says about the matrices in a block, or in one uniform of it. The last word counts.
    /// </summary>
    /// <param name="canHaveStd140">A block can say this, and so can the default, but a single uniform cannot.</param>
    private bool ReadBlockLayout(GlslQualifiers qualifiers, bool isRowMajor, bool canHaveStd140)
    {
        foreach (GlslLayoutSyntax item in qualifiers.Layout)
        {
            if (!IsBlockLayout(item.Name) || item.Value is not null)
                Error(item, item.Name, "is no layout for a block of uniforms");
            else if (item.Name is "shared" or "packed")
                Error(item, item.Name, OnlyStd140);
            else if (item.Name == "std140" && !canHaveStd140)
                Error(item, item.Name, "is for a whole block and not for one uniform in it");
            else if (item.Name != "std140")
                isRowMajor = item.Name == "row_major";
        }

        return isRowMajor;
    }

    /// <summary>Qualifiers without anything after them. Only <c>layout(…) uniform;</c> means something (GLSL ES 3.00, 4.3.8).</summary>
    private void CheckLayout(GlslLayoutDeclaration declaration)
    {
        GlslQualifiers qualifiers = declaration.Qualifiers;
        if (qualifiers.Layout.Count == 0 || qualifiers.Storage != GlslStorage.Uniform || HasMoreThanStorage(qualifiers))
            Error(declaration, "", "only \"layout(…) uniform;\" can stand alone, without a type");
        else
            _isRowMajor = ReadBlockLayout(qualifiers, _isRowMajor, canHaveStd140: true);
    }

    private static bool HasMoreThanStorage(GlslQualifiers qualifiers) =>
        qualifiers.IsInvariant || qualifiers.IsCentroid || qualifiers.Interpolation != GlslInterpolation.None;

    /// <summary>
    /// Checks a block of uniforms (GLSL ES 3.00, 4.3.7). If it has a name in the shader, that becomes a variable. If not,
    /// its uniforms do.
    /// </summary>
    private void CheckUniformBlock(GlslBlockDeclaration declaration)
    {
        if (declaration.Qualifiers.Storage != GlslStorage.Uniform || HasMoreThanStorage(declaration.Qualifiers))
            Error(declaration.Qualifiers, "", "only uniforms can be in a block, and nothing but a layout can stand before that word");
        bool isRowMajor = ReadBlockLayout(declaration.Qualifiers, _isRowMajor, canHaveStd140: true);

        // The page uses this name to find the block. In the shader, it only keeps others from being called the same.
        var fields = new GlslStructure(declaration.Name);
        Declare(new GlslBlockName(declaration.Name), declaration.Position);
        CheckFields(declaration, declaration.Fields, fields, field =>
        {
            if (field.Qualifiers.Storage is not (GlslStorage.None or GlslStorage.Uniform) || HasMoreThanStorage(field.Qualifiers))
                Error(field.Qualifiers, field.Name, "only a layout and the word uniform can stand before a uniform in a block");
            return ReadBlockLayout(field.Qualifiers, isRowMajor, canHaveStd140: false);
        });
        foreach (GlslFieldSyntax field in declaration.Fields.Where(field => field.Type.Type.ContainsSampler))
            Error(field, field.Name, "a block cannot contain a sampler, because a buffer cannot");

        var type = new GlslType(GlslBasicType.Block, Structure: fields);
        if (declaration.Array is not null)
            type = WithArray(type, declaration.Array, declaration.Array, canBeOpen: false);
        var block = new GlslUniformBlock(declaration.Name, fields, type.ArraySize) { HasInstanceName = declaration.Instance is not null };
        if (declaration.Instance is { } instance)
            block.Variables = [DeclareUniform(instance.Name, type, GlslPrecision.None, instance.Position)];
        else
            block.Variables = [.. declaration.Fields.Where(field => fields.Find(field.Name) is not null).DistinctBy(field => field.Name).Select(FieldAsVariable)];
        _blocks.Add(block);

        GlslVariable FieldAsVariable(GlslFieldSyntax syntax)
        {
            GlslField field = fields.Find(syntax.Name)!;
            return DeclareUniform(field.Name, field.Type, field.Precision, syntax.Position);
        }

        GlslVariable DeclareUniform(string name, GlslType of, GlslPrecision precision, GlslPosition position)
        {
            var variable = new GlslVariable(name, of, precision, GlslVariableKind.Uniform) { IsGlobal = true, Block = block };
            Declare(variable, position);
            return variable;
        }
    }
}
