using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Takes commands that draw, and what they draw with. That is what render passes and render bundles have in common.</summary>
public abstract class GpuRenderEncoder : GpuBindingEncoder
{
    private readonly BoundBuffer[] _vertexBuffers;
    private BoundBuffer _indexBuffer;
    private GpuIndexFormat _indexFormat;

    private protected GpuRenderEncoder(GpuDevice device, string label)
        : base(device, label) => _vertexBuffers = new BoundBuffer[device.Limits.MaxVertexBuffers];

    /// <summary>What it draws to. Null if something is wrong with that.</summary>
    internal RenderTargets? Targets { get; private protected set; }

    /// <summary>Whether no pipeline may write depths.</summary>
    internal bool IsDepthReadOnly { get; private protected set; }

    /// <summary>Whether no pipeline may write stencil values.</summary>
    internal bool IsStencilReadOnly { get; private protected set; }

    /// <summary>How many draws there are so far, those in render bundles included.</summary>
    internal ulong DrawCount { get; private protected set; }

    /// <summary>All that is set counts for the whole pass, and it makes no difference whether there is a draw.</summary>
    private protected sealed override bool UsesAllThatIsSet => true;

    /// <summary>Sets the pipeline for the draws that follow. It has to be made for the formats that are drawn to here.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-setpipeline</remarks>
    public void SetPipeline(GpuRenderPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (Accept(Stream is null ? null : FindPipelineProblem(pipeline)) is not null)
            Pipeline = pipeline;
    }

    /// <summary>Sets the buffer that indexed draws take their indices from.</summary>
    /// <param name="buffer">Needs <see cref="GpuBufferUsage.Index"/>.</param>
    /// <param name="offset">Where the indices begin, in bytes. This has to be a multiple of what an index has.</param>
    /// <param name="size">How many bytes there are for them. Without this, they go up to the end of the buffer.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-setindexbuffer</remarks>
    public void SetIndexBuffer(GpuBuffer buffer, GpuIndexFormat indexFormat, ulong offset = 0, ulong? size = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ulong length = size ?? buffer.GetRest(offset);
        string? problem =
            FindBufferProblem(buffer, GpuBufferUsage.Index)
            ?? (offset % GetBytes(indexFormat) != 0 ? $"The indices begin at byte {offset} of the {buffer}. With the format {indexFormat}, that has to be a multiple of {GetBytes(indexFormat)}."
                : FindRangeProblem(buffer, offset, length));
        if (Accept(problem) is not { } stream)
            return;

        stream.Scope.Add(buffer, ResourceUses.Index);
        bool isRecorded = _indexBuffer.Is(buffer, offset, length) && _indexFormat == indexFormat && _indexBuffer.IsRecorded;
        _indexBuffer = new BoundBuffer(buffer, offset, length, isRecorded);
        _indexFormat = indexFormat;
    }

    /// <summary>Sets a buffer that draws take vertices or instances from.</summary>
    /// <param name="slot">Which one of the vertex buffers it is for a pipeline.</param>
    /// <param name="buffer">Needs <see cref="GpuBufferUsage.Vertex"/>. Null takes away the one that is there.</param>
    /// <param name="offset">Where the vertices begin, in bytes. This has to be a multiple of 4.</param>
    /// <param name="size">How many bytes there are for them. Without this, they go up to the end of the buffer.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-setvertexbuffer</remarks>
    public void SetVertexBuffer(uint slot, GpuBuffer? buffer, ulong offset = 0, ulong? size = null)
    {
        ulong length = size ?? buffer?.GetRest(offset) ?? 0;
        string? problem =
            slot >= _vertexBuffers.Length ? $"There is no vertex buffer {slot}, because {GpuSupportedLimits.NameOf(GpuLimit.MaxVertexBuffers)} is {_vertexBuffers.Length}."
            : buffer is null ? offset > 0 || length > 0 ? $"There is no buffer, so there cannot be {length} bytes from {offset} on." : null
            : FindBufferProblem(buffer, GpuBufferUsage.Vertex)
                ?? (offset % 4 != 0 ? $"The vertices begin at byte {offset} of the {buffer}, and that has to be a multiple of 4." : FindRangeProblem(buffer, offset, length));
        if (Accept(problem) is not { } stream)
            return;

        ref BoundBuffer bound = ref _vertexBuffers[slot];
        if (buffer is not null)
            stream.Scope.Add(buffer, ResourceUses.Vertex);
        bound = new BoundBuffer(buffer, offset, length, bound.Is(buffer, offset, length) && bound.IsRecorded);
    }

    /// <summary>Draws vertices in the order in which they are.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-draw</remarks>
    public void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
        if (AcceptDraw(FindDrawProblem((ulong)firstVertex + vertexCount, (ulong)firstInstance + instanceCount), isEmpty: vertexCount == 0 || instanceCount == 0) is { } stream)
            stream.Draw(vertexCount, instanceCount, firstVertex, firstInstance);
    }

    /// <summary>Draws vertices in the order that indices say.</summary>
    /// <param name="baseVertex">What is added to each index to get the number of the vertex. An index may be out of range, and then it is not certain what is drawn.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-drawindexed</remarks>
    public void DrawIndexed(uint indexCount, uint instanceCount = 1, uint firstIndex = 0, int baseVertex = 0, uint firstInstance = 0)
    {
        string? problem = FindDrawProblem(vertices: null, (ulong)firstInstance + instanceCount) ?? FindIndexProblem((ulong)firstIndex + indexCount);
        if (AcceptDraw(problem, isEmpty: indexCount == 0 || instanceCount == 0) is not { } stream)
            return;

        RecordIndexBuffer(stream);
        stream.DrawIndexed(indexCount, instanceCount, firstIndex, baseVertex, firstInstance);
    }

    /// <summary>Draws like <see cref="Draw"/>, and takes the four numbers for that from a buffer.</summary>
    /// <param name="indirectBuffer">Needs <see cref="GpuBufferUsage.Indirect"/>.</param>
    /// <param name="indirectOffset">
    /// Where the numbers begin, in bytes. This has to be a multiple of 4. Each of them has 32 bits. The first instance has to be 0 on a device without
    /// <see cref="GpuFeatures.IndirectFirstInstance"/>, or else nothing is drawn.
    /// </param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-drawindirect</remarks>
    public void DrawIndirect(GpuBuffer indirectBuffer, ulong indirectOffset)
    {
        ArgumentNullException.ThrowIfNull(indirectBuffer);
        if (AcceptDraw(FindDrawProblem(vertices: null, instances: null) ?? FindIndirectProblem(indirectBuffer, indirectOffset, size: 16), isEmpty: false) is not { } stream)
            return;

        stream.Scope.Add(indirectBuffer, ResourceUses.Indirect);
        stream.DrawIndirect(indirectBuffer, indirectOffset);
    }

    /// <summary>Draws like <see cref="DrawIndexed"/>, and takes the five numbers for that from a buffer.</summary>
    /// <param name="indirectBuffer">Needs <see cref="GpuBufferUsage.Indirect"/>.</param>
    /// <param name="indirectOffset">Where the numbers begin, in bytes. All that <see cref="DrawIndirect"/> says of them holds here too.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurendercommandsmixin-drawindexedindirect</remarks>
    public void DrawIndexedIndirect(GpuBuffer indirectBuffer, ulong indirectOffset)
    {
        ArgumentNullException.ThrowIfNull(indirectBuffer);
        string? problem = FindDrawProblem(vertices: null, instances: null) ?? FindIndexProblem(indices: null) ?? FindIndirectProblem(indirectBuffer, indirectOffset, size: 20);
        if (AcceptDraw(problem, isEmpty: false) is not { } stream)
            return;

        RecordIndexBuffer(stream);
        stream.Scope.Add(indirectBuffer, ResourceUses.Indirect);
        stream.DrawIndexedIndirect(indirectBuffer, indirectOffset);
    }

    /// <summary>Forgets everything that is set, and that anything was recorded.</summary>
    private protected void Reset()
    {
        ResetBindings();
        Array.Clear(_vertexBuffers);
        _indexBuffer = default;
    }

    private static uint GetBytes(GpuIndexFormat format) => format == GpuIndexFormat.Uint16 ? 2u : 4u;

    private static string? FindRangeProblem(GpuBuffer buffer, ulong offset, ulong size) =>
        buffer.Includes(offset, size) ? null : $"There are to be {size} bytes from {offset} on, and the {buffer} has {buffer.Size}.";

    /// <summary>Takes a draw, and records what it needs.</summary>
    /// <param name="isEmpty">Whether it draws nothing, so that no backend has to hear of it. It counts all the same.</param>
    /// <returns>Where to record the draw itself. Null if nobody needs it.</returns>
    private CommandStream? AcceptDraw(string? problem, bool isEmpty, [CallerMemberName] string command = "")
    {
        if (Accept(problem, command) is not { } stream)
            return null;

        DrawCount++;
        if (isEmpty)
            return null;

        RecordBindings(stream);
        IReadOnlyList<VertexBufferNeed?> needs = ((GpuRenderPipeline)Pipeline!).DrawNeeds!.VertexBuffers;
        for (int slot = 0; slot < needs.Count; slot++)
        {
            ref BoundBuffer bound = ref _vertexBuffers[slot];
            if (needs[slot] is null || bound.IsRecorded)
                continue;
            stream.SetVertexBuffer((uint)slot, bound.Buffer!, bound.Offset, bound.Size);
            bound.IsRecorded = true;
        }

        return stream;
    }

    private void RecordIndexBuffer(CommandStream stream)
    {
        if (!_indexBuffer.IsRecorded)
            stream.SetIndexBuffer(_indexBuffer.Buffer!, _indexFormat, _indexBuffer.Offset, _indexBuffer.Size);
        _indexBuffer.IsRecorded = true;
    }

    private string? FindPipelineProblem(GpuRenderPipeline pipeline)
    {
        if (pipeline.FindProblem(Device) is { } problem)
            return problem;

        DrawNeeds needs = pipeline.DrawNeeds!;
        return !needs.Targets.Matches(Targets!) ? $"The {pipeline} draws to {needs.Targets}, and the {this} has {Targets}."
            : needs.WritesDepth && IsDepthReadOnly ? $"The {pipeline} writes depths, and the {this} only reads them."
            : needs.WritesStencil && IsStencilReadOnly ? $"The {pipeline} writes stencil values, and the {this} only reads them."
            : null;
    }

    /// <summary>What keeps a draw from working with what is set. Null if nothing does, or if nobody needs the draw.</summary>
    /// <param name="vertices">How many vertices there have to be in each buffer that has vertices. Null if nobody knows.</param>
    /// <param name="instances">How many instances there have to be in each buffer that has instances. Null if nobody knows.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-valid-to-draw</remarks>
    private string? FindDrawProblem(ulong? vertices, ulong? instances)
    {
        if (Stream is null)
            return null;
        if (FindBindingProblem() is { } problem)
            return problem;

        var pipeline = (GpuRenderPipeline)Pipeline!;
        IReadOnlyList<VertexBufferNeed?> needs = pipeline.DrawNeeds!.VertexBuffers;
        for (int slot = 0; slot < needs.Count; slot++)
        {
            if (needs[slot] is not { } need)
                continue;
            ref readonly BoundBuffer bound = ref _vertexBuffers[slot];
            if (bound.Buffer is null)
                return $"The {pipeline} takes a vertex buffer {slot}, and there is none.";

            ulong count = (need.IsPerInstance ? instances : vertices) ?? 0;
            if (count > 0 && (count - 1) * need.Stride + need.LastStride > bound.Size)
                return $"{(need.IsPerInstance ? "Instance" : "Vertex")} number {count} ends at byte {(count - 1) * need.Stride + need.LastStride} of vertex buffer {slot}, and the {bound.Buffer} has {bound.Size} there.";
        }

        // This is about places, so what is set counts up to the last one, and it makes no difference whether the pipeline uses that.
        (int groups, int buffers) = (GroupSpace, Array.FindLastIndex(_vertexBuffers, static bound => bound.Buffer is not null) + 1);
        uint most = Device.Limits.MaxBindGroupsPlusVertexBuffers;
        return groups + buffers > most
            ? $"The bind groups take {groups} places and the vertex buffers {buffers}. Together, that is more than {GpuSupportedLimits.NameOf(GpuLimit.MaxBindGroupsPlusVertexBuffers)}, which is {most}."
            : null;
    }

    /// <summary>What keeps an indexed draw from working with the index buffer. Nothing is wrong with the pipeline by now.</summary>
    /// <param name="indices">How many indices there have to be. Null if nobody knows.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-valid-to-draw-indexed</remarks>
    private string? FindIndexProblem(ulong? indices)
    {
        if (Stream is null)
            return null;
        if (_indexBuffer.Buffer is not { } buffer)
            return "No index buffer is set.";

        DrawNeeds needs = ((GpuRenderPipeline)Pipeline!).DrawNeeds!;
        if (needs.DrawsStrips && needs.StripIndexFormat != _indexFormat)
        {
            string wanted = needs.StripIndexFormat is { } format ? $"it takes indices of the format {format}" : $"it has no {nameof(GpuPrimitiveState.StripIndexFormat)}, so it takes no indices";
            return $"The {Pipeline} draws strips, and {wanted}. Those of the {buffer} are set as {_indexFormat}.";
        }

        ulong there = _indexBuffer.Size / GetBytes(_indexFormat);
        return indices > there ? $"Index number {indices} is needed, and the {buffer} has {there} there." : null;
    }

    /// <summary>A buffer with vertices or indices that is set.</summary>
    private record struct BoundBuffer(GpuBuffer? Buffer, ulong Offset, ulong Size, bool IsRecorded)
    {
        public readonly bool Is(GpuBuffer? buffer, ulong offset, ulong size) => (Buffer, Offset, Size) == (buffer, offset, size);
    }
}
