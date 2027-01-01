using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Takes what shaders work with, which are bind groups and immediate data, and commands that run shaders. That is what passes and render bundles have in common.</summary>
/// <remarks>
/// What is set goes to the backend only when a draw or a dispatch needs it. So the order in which an application sets things does not matter, and what it sets twice is
/// recorded once.
/// </remarks>
public abstract class GpuBindingEncoder : GpuEncoder
{
    private readonly BoundGroup[] _groups;
    private readonly byte[] _immediates;

    /// <summary>Which of the immediate data were set.</summary>
    private readonly WrittenBytes _setImmediates = new();

    /// <summary>Those that have changed since they were recorded, and maybe some between them. This is empty if there are none.</summary>
    private ByteRange _changedImmediates;

    /// <summary>The bindings that shaders can write to. Only <see cref="FindOverlapProblem"/> needs it, and begins with an empty one.</summary>
    private readonly List<(int Group, GroupBinding Binding, ulong Offset)> _writableBindings = [];
    private GpuPipeline? _pipeline;
    private GpuPipeline? _recordedPipeline;

    /// <summary>Whether it is certain that what is set goes together.</summary>
    private bool _isChecked;

    private protected GpuBindingEncoder(GpuDevice device, string label)
        : base(device, label)
    {
        _groups = new BoundGroup[device.Limits.MaxBindGroups];
        _immediates = new byte[device.Limits.MaxImmediateSize];
    }

    /// <summary>The pipeline that is set. Null if there is none.</summary>
    private protected GpuPipeline? Pipeline
    {
        get => _pipeline;
        set
        {
            _isChecked &= value == _pipeline;
            _pipeline = value;
        }
    }

    /// <summary>How many bind groups there is room for up to the last one that is set.</summary>
    private protected int GroupSpace => Array.FindLastIndex(_groups, static bound => bound.Group is not null) + 1;

    /// <summary>Whether what is set counts as used, even if no draw or dispatch ever needs it.</summary>
    private protected abstract bool UsesAllThatIsSet { get; }

    /// <summary>Sets a bind group for the draws or dispatches that follow.</summary>
    /// <param name="index">Which one of the groups it is for a pipeline.</param>
    /// <param name="bindGroup">The group. Null takes away the one that is there.</param>
    /// <param name="dynamicOffsets">
    /// How many bytes to go on from where the group has its buffers. There has to be one for each binding whose layout says so, in the order of their numbers. Each is a
    /// multiple of a limit of the device, which depends on what the buffer is for.
    /// </param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpubindingcommandsmixin-setbindgroup</remarks>
    public void SetBindGroup(uint index, GpuBindGroup? bindGroup, params ReadOnlySpan<uint> dynamicOffsets)
    {
        if (Accept(FindGroupProblem(index, bindGroup, dynamicOffsets)) is not { } stream)
            return;

        ref BoundGroup bound = ref _groups[index];
        if (bound.Group == bindGroup && dynamicOffsets.SequenceEqual(bound.Offsets))
            return;

        bound.Set(bindGroup, dynamicOffsets);
        _isChecked = false;
        if (bindGroup is null)
            return;

        // The queue wants to know of every group, even if no shader gets to see it.
        stream.Hold(bindGroup);
        if (UsesAllThatIsSet)
            stream.Scope.Add(bindGroup);
    }

    /// <summary>Sets some of the immediate data, which shaders get without a buffer.</summary>
    /// <param name="rangeOffset">Where the bytes go. This has to be a multiple of 4.</param>
    /// <param name="data">The bytes. Their number has to be a multiple of 4. They are taken at once, so the application can change them after this call.</param>
    /// <exception cref="InvalidOperationException">The number of bytes is not a multiple of 4.</exception>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpubindingcommandsmixin-setimmediates</remarks>
    public void SetImmediates(uint rangeOffset, ReadOnlySpan<byte> data)
    {
        if (data.Length % 4 != 0)
            throw new InvalidOperationException($"Immediate data has to be a multiple of 4 bytes, and this is {data.Length}.");

        uint most = (uint)_immediates.Length;
        string? problem =
            rangeOffset % 4 != 0 ? $"The immediate data begins at {rangeOffset}, and that has to be a multiple of 4."
            : rangeOffset > most || data.Length > most - rangeOffset ? $"There are {data.Length} bytes of immediate data from {rangeOffset} on, and {GpuSupportedLimits.NameOf(GpuLimit.MaxImmediateSize)} is {most}."
            : null;
        if (Accept(problem) is null || data.IsEmpty)
            return;

        data.CopyTo(_immediates.AsSpan((int)rangeOffset));
        var range = new ByteRange(rangeOffset, rangeOffset + (uint)data.Length);
        _setImmediates.Add(range);
        _changedImmediates = _changedImmediates.Length == 0 ? range : new ByteRange(Math.Min(_changedImmediates.Start, range.Start), Math.Max(_changedImmediates.End, range.End));
    }

    /// <summary>What keeps shaders from running with what is set. Null if nothing does.</summary>
    /// <remarks>
    /// https://www.w3.org/TR/webgpu/#abstract-opdef-validate-encoder-bind-groups and
    /// https://www.w3.org/TR/webgpu/#abstract-opdef-validate-immediate-data
    /// </remarks>
    private protected string? FindBindingProblem()
    {
        if (_isChecked)
            return null;
        if (_pipeline is not { Layout: { } layout, Needs: { } needs })
            return "No pipeline is set.";

        string? problem = FindGroupProblem(layout) ?? FindSizeProblem(needs) ?? FindOverlapProblem(layout) ?? FindImmediateProblem(needs);
        _isChecked = problem is null;
        return problem;
    }

    /// <summary>Adds the bind groups that the pipeline uses to all that is used.</summary>
    private protected void AddGroupsTo(UsageScope scope)
    {
        IReadOnlyList<GpuBindGroupLayout?> layouts = _pipeline!.Layout!.Groups;
        for (int i = 0; i < layouts.Count; i++)
        {
            if (layouts[i] is not null)
                scope.Add(_groups[i].Group!);
        }
    }

    /// <summary>What keeps a draw or a dispatch from taking its numbers from a buffer. Null if nothing does.</summary>
    /// <param name="size">How many bytes these numbers have.</param>
    private protected string? FindIndirectProblem(GpuBuffer buffer, ulong offset, ulong size) =>
        FindBufferProblem(buffer, GpuBufferUsage.Indirect)
        ?? (offset % 4 != 0 ? $"The numbers begin at byte {offset} of the {buffer}, and that has to be a multiple of 4."
            : !buffer.Includes(offset, size) ? $"The numbers have {size} bytes from {offset} on, and the {buffer} has {buffer.Size}."
            : null);

    /// <summary>What keeps a buffer from being used in some way. Null if nothing does.</summary>
    private protected string? FindBufferProblem(GpuBuffer buffer, GpuBufferUsage usage) =>
        buffer.FindProblem(Device)
        ?? ((buffer.Usage & usage) == 0 ? $"This takes a buffer with the usage {usage}, and the {buffer} has {buffer.Usage}." : null);

    /// <summary>Records what has changed since the last draw or dispatch: first the pipeline, and then what belongs to its layout.</summary>
    private protected void RecordBindings(CommandStream stream)
    {
        GpuPipeline pipeline = _pipeline!;
        GpuPipelineLayout layout = pipeline.Layout!;
        if (pipeline != _recordedPipeline)
        {
            if (pipeline is GpuComputePipeline)
                stream.SetComputePipeline(pipeline);
            else
                stream.SetRenderPipeline(pipeline);

            // With another layout, the backend has nothing of all this any more.
            if (layout != _recordedPipeline?.Layout)
            {
                foreach (ref BoundGroup bound in _groups.AsSpan())
                    bound.IsRecorded = false;
                _changedImmediates = new ByteRange(0, layout.ImmediateSize);
            }

            _recordedPipeline = pipeline;
        }

        for (int i = 0; i < layout.Groups.Count; i++)
        {
            ref BoundGroup bound = ref _groups[i];
            if (layout.Groups[i] is null || bound.IsRecorded)
                continue;
            stream.SetBindGroup((uint)i, bound.Group!, bound.Offsets);
            bound.IsRecorded = true;
        }

        // What lies beyond the layout is of no use to this pipeline, nor to others with the same one. For any other, all of it comes again.
        ulong end = Math.Min(_changedImmediates.End, layout.ImmediateSize);
        if (_changedImmediates.Start < end)
            stream.SetImmediates((uint)_changedImmediates.Start, _immediates.AsSpan((int)_changedImmediates.Start, (int)(end - _changedImmediates.Start)));
        _changedImmediates = default;
    }

    /// <summary>Forgets everything that is set, and that anything was recorded.</summary>
    private protected void ResetBindings()
    {
        _writableBindings.Clear();
        foreach (ref BoundGroup bound in _groups.AsSpan())
            bound.Set(null, []);
        Array.Clear(_immediates);
        _setImmediates.Clear();
        _changedImmediates = default;
        _pipeline = _recordedPipeline = null;
        _isChecked = false;
    }

    private string? FindGroupProblem(uint index, GpuBindGroup? group, ReadOnlySpan<uint> offsets)
    {
        if (index >= _groups.Length)
            return $"There is no bind group {index}, because {GpuSupportedLimits.NameOf(GpuLimit.MaxBindGroups)} is {_groups.Length}.";
        if (group?.FindProblem(Device) is { } problem)
            return problem;

        int[] bindings = group?.Layout.DynamicBindings ?? [];
        if (offsets.Length != bindings.Length)
            return $"The number of dynamic offsets is {offsets.Length}, and {(group is null ? "without a group" : $"for the {group}")} it has to be {bindings.Length}.";

        for (int i = 0; i < bindings.Length; i++)
        {
            GroupBinding binding = group!.Bindings[bindings[i]];
            GpuLimit alignment = binding.Entry.Buffer!.Type == GpuBufferBindingType.Uniform ? GpuLimit.MinUniformBufferOffsetAlignment : GpuLimit.MinStorageBufferOffsetAlignment;
            if (offsets[i] % Device.Limits[alignment] != 0)
                return $"The dynamic offset for binding {binding.Entry.Binding} is {offsets[i]}, and that has to be a multiple of {GpuSupportedLimits.NameOf(alignment)}, which is {Device.Limits[alignment]}.";

            // By the specification, it would be enough if the least size in the layout fits. But the official suite wants all that the group has there, and so does Chromium.
            if (!binding.Buffer!.Includes(binding.Offset + offsets[i], binding.Size))
            {
                return $"Binding {binding.Entry.Binding} of the {group} has {binding.Size} bytes from {binding.Offset} on, and with the dynamic offset {offsets[i]} "
                    + $"they go beyond the end of the {binding.Buffer}, which has {binding.Buffer.Size}.";
            }
        }

        return null;
    }

    /// <summary>Looks for a bind group that is missing, or that is not made for the pipeline.</summary>
    private string? FindGroupProblem(GpuPipelineLayout layout)
    {
        for (int i = 0; i < layout.Groups.Count; i++)
        {
            if (layout.Groups[i] is not { } wanted)
                continue;
            if (_groups[i].Group is not { } group)
                return $"The {_pipeline} takes a bind group {i}, and there is none.";
            if (wanted.IsEquivalentTo(group.Layout))
                continue;

            string reason =
                wanted.Owner is not null ? $" It finds its layouts by itself, so only what its {nameof(GpuPipeline.GetBindGroupLayout)} gives fits."
                : group.Layout.Owner is not null ? " That layout comes from a pipeline that finds its layouts by itself, and fits no other one."
                : "";
            return $"The {group} is set as bind group {i}, and its layout is not the one that the {_pipeline} has there.{reason}";
        }

        return null;
    }

    /// <summary>Looks for a buffer that is too small, where only the shaders know how large it has to be.</summary>
    private string? FindSizeProblem(PipelineNeeds needs)
    {
        for (int i = 0; i < needs.Buffers.Count; i++)
        {
            (int index, int place, ulong bytes) = needs.Buffers[i];
            GpuBindGroup group = _groups[index].Group!;
            GroupBinding binding = group.Bindings[place];
            if (binding.Size < bytes)
                return $"A shader of the {_pipeline} needs {bytes} bytes in binding {binding.Entry.Binding} of group {index}, and the {group} has {binding.Size} there.";
        }

        return null;
    }

    /// <summary>Looks for two bindings that reach the same memory, and through which the shader of one stage could write.</summary>
    /// <remarks>
    /// If only one of them is for writing, then the thing is used in two ways that do not go together. That is found elsewhere, so this looks only for what shaders can write.
    /// https://www.w3.org/TR/webgpu/#abstract-opdef-encoder-bind-groups-alias-a-writable-resource
    /// </remarks>
    private string? FindOverlapProblem(GpuPipelineLayout layout)
    {
        _writableBindings.Clear();
        for (int i = 0; i < layout.Groups.Count; i++)
        {
            if (layout.Groups[i] is null)
                continue;

            BoundGroup bound = _groups[i];
            foreach (int place in bound.Group!.WritableBindings)
            {
                GroupBinding binding = bound.Group.Bindings[place];
                int dynamic = Array.IndexOf(bound.Group.Layout.DynamicBindings, place);
                ulong offset = binding.Offset + (dynamic < 0 ? 0 : bound.Offsets[dynamic]);
                foreach ((int otherGroup, GroupBinding other, ulong otherOffset) in _writableBindings)
                {
                    if ((binding.Entry.Visibility & other.Entry.Visibility) != 0 && Overlap(binding, offset, other, otherOffset))
                    {
                        GpuResource memory = (GpuResource?)binding.Buffer ?? binding.TextureView!.Texture;
                        return $"Binding {other.Entry.Binding} of group {otherGroup} and binding {binding.Entry.Binding} of group {i} have a part of the {memory} in common, and a shader can write there.";
                    }
                }

                _writableBindings.Add((i, binding, offset));
            }
        }

        return null;

        static bool Overlap(in GroupBinding binding, ulong offset, in GroupBinding other, ulong otherOffset) => binding.Buffer is not null
            ? binding.Buffer == other.Buffer && offset < otherOffset + other.Size && otherOffset < offset + binding.Size
            : binding.TextureView!.Texture == other.TextureView?.Texture && binding.TextureView.Shape.Range.Overlaps(other.TextureView!.Shape.Range);
    }

    /// <summary>Looks for immediate data that a shader needs and nobody has set.</summary>
    private string? FindImmediateProblem(PipelineNeeds needs)
    {
        for (int i = 0; i < needs.Immediates.Count; i++)
        {
            ByteRange range = needs.Immediates[i];
            if (!_setImmediates.Includes(range))
                return $"A shader of the {_pipeline} needs {range.Length} bytes of immediate data from {range.Start} on, and not all of them are set.";
        }

        return null;
    }

    /// <summary>A bind group that is set.</summary>
    private struct BoundGroup
    {
        /// <summary>Has room for as many offsets as there ever were.</summary>
        private uint[]? _offsets;
        private int _offsetCount;

        /// <summary>Null if there is none.</summary>
        public GpuBindGroup? Group { get; private set; }

        public readonly ReadOnlySpan<uint> Offsets => _offsets.AsSpan(0, _offsetCount);

        /// <summary>Whether the backend has it, for the layout of the last pipeline that it got.</summary>
        public bool IsRecorded { get; set; }

        public void Set(GpuBindGroup? group, ReadOnlySpan<uint> offsets)
        {
            (Group, IsRecorded, _offsetCount) = (group, false, offsets.Length);
            if (_offsets is null || _offsets.Length < offsets.Length)
                _offsets = offsets.ToArray();
            else
                offsets.CopyTo(_offsets);
        }
    }
}
