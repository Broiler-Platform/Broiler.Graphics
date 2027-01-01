using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGpu.Backends;

// What was never written reads as zero, and this is how. The queue sees to it when it takes the stream, because only then is it certain what
// was written before.
public sealed partial class CommandStream
{
    /// <summary>What is cleared right before a command, in the order of the commands. These are named by their index.</summary>
    private readonly List<(int Command, Record Clear)> _clears = [];

    /// <summary>Has everything cleared that a command needs and nobody has written, and notes what the commands write.</summary>
    /// <remarks>All that was submitted before has gone through this already, and nothing comes in between.</remarks>
    internal void ClearUnwritten()
    {
        int computePass = 0;
        for (int i = 0; i < _records.Count; i++)
        {
            ref readonly Record record = ref _records[i];
            switch (record.Kind)
            {
                case Kind.CopyBufferToBuffer:
                    {
                        ref readonly BufferCopy copy = ref record.BufferCopy;
                        Need(i, copy.Source, new ByteRange(copy.SourceOffset, copy.SourceOffset + copy.Size));
                        Fill(copy.Destination, new ByteRange(copy.DestinationOffset, copy.DestinationOffset + copy.Size));
                        break;
                    }

                case Kind.CopyBufferToTexture:
                    {
                        TexelCopy copy = _texelCopies[record.Index];
                        Need(i, copy.Source, Copies.GetBytes(copy.Layout, GetTexture(copy.Destination).Format, copy.DestinationRegion).Bytes);
                        Fill(i, copy.Destination, copy.DestinationRegion);
                        break;
                    }

                case Kind.CopyTextureToBuffer:
                    {
                        TexelCopy copy = _texelCopies[record.Index];
                        Need(i, copy.Source, copy.SourceRegion.Range);
                        (ByteRange bytes, bool hasGaps) = Copies.GetBytes(copy.Layout, GetTexture(copy.Source).Format, copy.SourceRegion);
                        if (hasGaps)
                            Need(i, copy.Destination, bytes);
                        else
                            Fill(copy.Destination, bytes);
                        break;
                    }

                case Kind.CopyTextureToTexture:
                    {
                        TexelCopy copy = _texelCopies[record.Index];
                        Need(i, copy.Source, copy.SourceRegion.Range);
                        Fill(i, copy.Destination, copy.DestinationRegion);
                        break;
                    }

                case Kind.ClearBuffer:
                    Fill(record.BufferRange.Buffer, new ByteRange(record.BufferRange.Offset, record.BufferRange.Offset + record.BufferRange.Size));
                    break;

                case Kind.ResolveQuerySet:
                    {
                        ref readonly QueryResolve resolve = ref record.QueryResolve;
                        Fill(resolve.Destination, new ByteRange(resolve.DestinationOffset, resolve.DestinationOffset + 8ul * resolve.QueryCount));
                        break;
                    }

                case Kind.BeginComputePass:
                    computePass = i;
                    break;

                // Nothing can be cleared inside of a pass. But nothing in it can take away what is there, so it may as well be cleared before.
                case Kind.DispatchWorkgroups:
                    Need(computePass, record.Dispatch.Uses);
                    break;

                case Kind.DispatchWorkgroupsIndirect:
                    Need(computePass, record.Indirect.Uses);
                    break;

                case Kind.BeginRenderPass:
                    {
                        RenderPass pass = _renderPasses[record.Index];
                        ReadOnlySpan<AttachmentContent> contents = CollectionsMarshal.AsSpan(_attachmentContents).Slice(pass.Contents.Start, pass.Contents.Count);
                        foreach (ref readonly AttachmentContent content in contents)
                        {
                            if (content.IsLoaded)
                                Need(i, content.Texture, content.Range);
                        }

                        Need(i, pass.Uses);
                        foreach (ref readonly AttachmentContent content in contents)
                            GetTexture(content.Texture).SetWritten(content.Range, content.IsStored);
                        break;
                    }
            }
        }
    }

    /// <summary>
    /// A pass or a dispatch uses some things. Shaders may read all of them, and where they write, they may leave something out. So there has to be something in
    /// every place.
    /// </summary>
    /// <param name="command">Where the pass begins.</param>
    private void Need(int command, Slice uses)
    {
        for (int i = uses.Start; i < uses.Start + uses.Count; i++)
        {
            ref readonly Use use = ref _uses[i];
            if (use.Kind == UseKind.Buffer)
                Need(command, use.Object, GetBuffer(use.Object).AllBytes);

            // What a pass does with the textures that it draws to, it has told in another way.
            else if (use.Kind == UseKind.Texture && (use.Uses & (ResourceUses.ColorAttachment | ResourceUses.DepthStencilAttachment)) == 0)
                Need(command, use.Object, use.Range);
        }
    }

    /// <summary>A command reads some bytes, or it writes only some of them. Either way there has to be something in all of them before.</summary>
    private void Need(int command, int index, ByteRange bytes)
    {
        GpuBuffer buffer = GetBuffer(index);
        if ((buffer.Usage & GpuBufferUsage.MapWrite) != 0)
        {
            buffer.ClearUnwritten();
        }
        else if (!buffer.IsWritten(bytes))
        {
            foreach (ByteRange unwritten in buffer.FindUnwritten(bytes))
                _clears.Add((command, new Record { Kind = Kind.ClearBuffer, BufferRange = new BufferRange(index, 0, unwritten.Start, unwritten.Length) }));
            buffer.AddWritten(bytes);
        }
    }

    /// <summary>The same for the texels of some layers.</summary>
    private void Need(int command, int index, in TextureRange layers)
    {
        GpuTexture texture = GetTexture(index);
        if (texture.IsWritten(layers))
            return;

        foreach (TextureRange unwritten in texture.FindUnwritten(layers))
            _clears.Add((command, new Record { Kind = Kind.ClearTexture, TextureClear = new TextureClear(index, unwritten) }));
        texture.SetWritten(layers, isWritten: true);
    }

    /// <summary>A command writes all of some bytes, whatever was there before.</summary>
    private void Fill(int index, ByteRange bytes) => GetBuffer(index).AddWritten(bytes);

    /// <summary>A command writes a box of texels. If that is not all of its layers, the rest has to be zero.</summary>
    private void Fill(int command, int index, in TexelRegion region)
    {
        GpuTexture texture = GetTexture(index);
        if (texture.IsWhole(region))
            texture.SetWritten(region.Range, isWritten: true);
        else
            Need(command, index, region.Range);
    }

    private GpuBuffer GetBuffer(int index) => (GpuBuffer)_objects[index];

    private GpuTexture GetTexture(int index) => (GpuTexture)_objects[index];
}
