using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <content>Attributes with numbers. Those that are about the inputs and outputs of a shader, the <see cref="InterfaceChecker"/> looks at.</content>
internal sealed partial class TypeChecker
{
    // The constants that a pipeline can set by a number.
    private readonly Dictionary<long, Name> _numbers = [];

    /// <summary>Finds the values in attributes. Where one is wrong, it is null afterwards, so that nobody uses it.</summary>
    private void Visit(SyntaxAttribute[] attributes)
    {
        foreach (SyntaxAttribute attribute in attributes)
        {
            if (AttributeRule.Find(attribute.Kind) is not { } rule)
                continue;
            if (rule.Extension != Extensions.None)
                CheckExtension(attribute, $"@{rule.Name}", rule.Extension);
            if (rule.Values is not { } values)
                continue;

            CheckIntegers(attribute.Arguments);
            foreach (Expression argument in attribute.Arguments)
            {
                CheckPhase(argument, values.Latest);
                if (argument.TargetType is not ScalarType { Kind: Scalars.I32 or Scalars.U32 } || !CheckValue(argument, values))
                    argument.Value = null;
            }
        }
    }

    private bool CheckValue(Expression argument, AttributeValues values)
    {
        if (!_evaluator.CheckRange(argument, values.Least, values.Most))
            return false;
        if (!values.IsPowerOfTwo || argument.Value is not ScalarConstant number || BitOperations.IsPow2(number.Integer))
            return true;
        _problems.Add(argument, $"This has to be a power of two, and not {number}.");
        return false;
    }

    /// <summary>Checks that a variable has a place among the resources of a pipeline if it is one of them, and only then.</summary>
    private void CheckBinding(VariableDeclaration variable)
    {
        // In functions, no variable has any attribute.
        if (variable.ResolvedType is not ReferenceType { Space: not AddressSpace.Function } reference)
            return;
        SyntaxAttribute[] attributes = [.. variable.Attributes.Where(attribute => attribute.Kind is AttributeKind.Group or AttributeKind.Binding)];
        if (reference.IsResource && attributes.Length < 2)
            _problems.Add(variable.Name, $"{ProblemList.Quote(variable.Name.Text)} is a resource. So it needs '@group' and '@binding'.");
        else if (!reference.IsResource && attributes.Length > 0)
            _problems.Add(attributes[0], $"This is only for resources, and not for variables in the address space {Quote(reference.Space)}.");
    }

    /// <summary>Checks that no other constant has the same number for a pipeline.</summary>
    private void CheckNumber(VariableDeclaration constant)
    {
        if (SyntaxAttribute.Find(constant.Attributes, AttributeKind.Id) is { } attribute && attribute.GetNumber() is { } number && !_numbers.TryAdd(number, constant.Name))
            _problems.Add(attribute, $"{ProblemList.Quote(_numbers[number].Text)} has the number {number} already.");
    }

    /// <summary>Reads the alignment that a member is to have.</summary>
    /// <returns>It, or null if the member has that of its type.</returns>
    private long? ReadAlignment(StructMember member, WgslType type)
    {
        if (SyntaxAttribute.Find(member.Attributes, AttributeKind.Align) is not { } attribute || attribute.GetNumber() is not { } alignment)
            return null;
        if (alignment >= type.Alignment)
            return alignment;
        _problems.Add(attribute, $"{Quote(type)} has an alignment of {type.Alignment}. So a member cannot have {alignment}.");
        return null;
    }

    /// <summary>Reads how many bytes a member is to have.</summary>
    /// <returns>It, or null if the member has as many as its type.</returns>
    private long? ReadSize(StructMember member, WgslType type)
    {
        if (SyntaxAttribute.Find(member.Attributes, AttributeKind.Size) is not { } attribute || attribute.GetNumber() is not { } size)
            return null;
        if (size >= type.ByteSize)
            return size;
        _problems.Add(attribute, type.ByteSize is { } needed
            ? $"{Quote(type)} has {needed} bytes. So a member cannot have {size}."
            : $"How many bytes {Quote(type)} has shows only when the shader runs. So this cannot be changed.");
        return null;
    }
}
