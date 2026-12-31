using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

/// <summary>A device of a <see cref="NullBackend"/>. Unless its work finishes at once, this is where it is told to.</summary>
public sealed class NullDevice : IGpuBackendDevice
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly bool _finishesAtOnce;
    private readonly List<NullDevice> _devices;
    private readonly NullCommands _commands = new();

    // These belong to several threads, so whoever uses them locks the first one.
    private readonly Queue<(ulong Serial, CommandStream[] Streams)> _work = new();
    private ulong _submitted;
    private ulong _finished;

    /// <param name="devices">Those that are open. This one takes itself out when it ends.</param>
    internal NullDevice(bool finishesAtOnce, List<NullDevice> devices)
    {
        _finishesAtOnce = finishesAtOnce;
        _devices = devices;
    }

    /// <summary>The number of the last submission. 0 if there is none.</summary>
    public ulong SubmittedSerial
    {
        get
        {
            lock (_work)
                return _submitted;
        }
    }

    public ulong FinishedSerial
    {
        get
        {
            lock (_work)
                return _finished;
        }
    }

    /// <summary>Nothing ever happens to this one.</summary>
    public string? Loss => null;

    /// <summary>Finishes submissions, in their order. What they copy and clear happens only now. Any thread can call this.</summary>
    /// <param name="serial">The last one to finish. Without this, it is all that there are.</param>
    public void Finish(ulong serial = ulong.MaxValue)
    {
        lock (_work)
        {
            while (_work.TryPeek(out (ulong Serial, CommandStream[] Streams) next) && next.Serial <= serial)
            {
                foreach (CommandStream stream in next.Streams)
                    stream.Replay(_commands);
                _work.Dequeue();
                _finished = next.Serial;
            }

            Monitor.PulseAll(_work);
        }
    }

    public ulong Submit(ReadOnlySpan<CommandStream> streams)
    {
        lock (_work)
        {
            _work.Enqueue((++_submitted, streams.ToArray()));
            if (_finishesAtOnce)
                Finish();
            return _submitted;
        }
    }

    /// <remarks>
    /// The thread that uses the device cannot wait for something that it would do later itself. So for that one, the work finishes now. The
    /// core has it wait only when a device ends, or when there is not enough memory.
    /// </remarks>
    public bool WaitFor(ulong serial, TimeSpan timeout)
    {
        lock (_work)
        {
            if (Environment.CurrentManagedThreadId == _thread)
                Finish(serial);

            for (long start = Stopwatch.GetTimestamp(); _finished < serial;)
            {
                bool isEndless = timeout == Timeout.InfiniteTimeSpan;
                TimeSpan left = isEndless ? timeout : timeout - Stopwatch.GetElapsedTime(start);
                if (left < TimeSpan.Zero && !isEndless)
                    return false;
                Monitor.Wait(_work, left);
            }

            return true;
        }
    }

    public void Dispose() => _devices.Remove(this);

    // Memory is an array of .NET, so what does not fit into one is too large.

    Created<IGpuBackendBuffer> IGpuBackendDevice.CreateBuffer(BufferPlan plan, string label) =>
        plan.Size > (ulong)Array.MaxLength ? CreationFailure.OutOfMemory : new NullBuffer(plan);

    Created<IGpuBackendTexture> IGpuBackendDevice.CreateTexture(TexturePlan plan, string label)
    {
        var texture = new NullTexture(plan);
        return texture.IsTooLarge ? CreationFailure.OutOfMemory : texture;
    }

    // Of all the others, nobody ever sees more than that they are there.

    Created<IGpuBackendTextureView> IGpuBackendDevice.CreateTextureView(TextureViewPlan plan, string label) => new NullThing();

    Created<IGpuBackendSampler> IGpuBackendDevice.CreateSampler(SamplerPlan plan, string label) => new NullThing();

    Created<IGpuBackendQuerySet> IGpuBackendDevice.CreateQuerySet(QuerySetPlan plan, string label) => new NullThing();

    Created<IGpuBackendBindGroupLayout> IGpuBackendDevice.CreateBindGroupLayout(BindGroupLayoutPlan plan, string label) => new NullThing();

    Created<IGpuBackendBindGroup> IGpuBackendDevice.CreateBindGroup(BindGroupPlan plan, string label) => new NullThing();

    Created<IGpuBackendPipelineLayout> IGpuBackendDevice.CreatePipelineLayout(PipelineLayoutPlan plan, string label) => new NullThing();

    Created<IGpuBackendComputePipeline> IGpuBackendDevice.CreateComputePipeline(ComputePipelinePlan plan, string label) => new NullThing();

    Created<IGpuBackendRenderPipeline> IGpuBackendDevice.CreateRenderPipeline(RenderPipelinePlan plan, string label) => new NullThing();

    private sealed class NullThing :
        IGpuBackendTextureView, IGpuBackendSampler, IGpuBackendQuerySet, IGpuBackendBindGroupLayout, IGpuBackendBindGroup, IGpuBackendPipelineLayout, IGpuBackendComputePipeline, IGpuBackendRenderPipeline
    {
        public void Dispose()
        {
        }
    }
}
