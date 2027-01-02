using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A backend whose GPU finishes work when a test says so.</summary>
/// <param name="adapters">How many adapters it finds.</param>
internal sealed class FakeBackend(int adapters = 1, bool isFallback = false) : IGpuBackend
{
    /// <summary>The devices it has opened, in this order.</summary>
    public List<FakeDevice> Devices { get; } = [];

    /// <summary>Whether its adapters have gone, so that none gives a device any more.</summary>
    public bool IsUnplugged { get; set; }

    /// <summary>What its adapters report. These are the fewest that an adapter may have.</summary>
    public GpuFeatures Features { get; init; } = GpuFeatures.TextureCompressionBc;

    /// <summary>What its adapters report. These are the defaults, unless a test says otherwise.</summary>
    public GpuSupportedLimits Limits { get; init; } = new();

    public IReadOnlyList<IGpuBackendAdapter> FindAdapters() => [.. Enumerable.Range(0, adapters).Select(_ => new Adapter(this))];

    private sealed class Adapter(FakeBackend backend) : IGpuBackendAdapter
    {
        public string Name => "Fake";

        public bool IsFallback => backend.IsFallback;

        public GpuFeatures Features => backend.Features;

        public GpuSupportedLimits Limits => backend.Limits;

        public IGpuBackendDevice? CreateDevice(DevicePlan plan, string label)
        {
            if (backend.IsUnplugged)
                return null;

            var device = new FakeDevice(plan, label);
            backend.Devices.Add(device);
            return device;
        }
    }

    private bool IsFallback { get; } = isFallback;
}

/// <summary>
/// A device that keeps count of what it gives and what it gets back. It also watches what the core has promised to backends, on its
/// own account: see <see cref="Complaints"/>.
/// </summary>
internal sealed class FakeDevice : IGpuBackendDevice
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly FakeCommands _commands;
    private readonly object _progress = new();

    // Pipelines are made on other threads, and several of them may do that at a time. So everybody locks this who writes something down.
    private readonly object _books = new();
    private readonly Queue<(ulong Serial, Buffer? Source, long SourceOffset, Buffer Destination, long DestinationOffset, long Size)> _copies = new();
    private ulong _finished;

    public FakeDevice(DevicePlan plan, string label)
    {
        Plan = plan;
        Label = label;
        _commands = new FakeCommands(this);
    }

    /// <summary>What it was created with.</summary>
    public DevicePlan Plan { get; }

    public string Label { get; }

    /// <summary>What was done to it that a real backend would not survive.</summary>
    public List<string> Complaints { get; } = [];

    /// <summary>What it was asked to create, in this order.</summary>
    public List<(object Plan, string Label)> Asked { get; } = [];

    /// <summary>What has gone back, by name, in this order.</summary>
    public List<string> Returned { get; } = [];

    /// <summary>What it says about shaders.</summary>
    public IrRisks HandledRisks { get; set; }

    /// <summary>What has something in it, if the device is strict.</summary>
    public FakeContents? Contents { get; private set; }

    /// <summary>Each draw and each dispatch, with all that is set and that its pipeline uses. This is for strict devices, if a test wants to know it.</summary>
    public List<string>? Draws { get; set; }

    /// <summary>What each submission had it do, if a test wants to know that.</summary>
    public List<string>? Dumps { get; set; }

    /// <summary>The kinds of commands that it has carried out.</summary>
    public IReadOnlySet<string> Commands => _commands.Kinds;

    /// <summary>How many things it has room for.</summary>
    public int Room { get; set; } = int.MaxValue;

    /// <summary>Why it creates nothing, if that has another reason than a lack of room.</summary>
    public CreationFailure? Failure { get; set; }

    public int Alive { get; private set; }

    public int MostAlive { get; private set; }

    public int Waits { get; private set; }

    /// <summary>What a thread does that has a pipeline made, before it gets that. It knows the label.</summary>
    public Action<string>? WhenMakingPipeline { get; set; }

    /// <summary>The threads that have had a pipeline made.</summary>
    public HashSet<Thread> PipelineMakers { get; } = [];

    public bool IsDisposed { get; private set; }

    /// <summary>The number of the last submission.</summary>
    public ulong Submitted { get; private set; }

    ulong IGpuBackendDevice.FinishedSerial
    {
        get
        {
            lock (_progress)
            {
                if (IsDisposed)
                    Complaints.Add("It was asked for its progress after it had gone back.");
                WhenAsked?.Invoke();
                return _finished;
            }
        }
    }

    /// <summary>Something that happens just when somebody asks how far the GPU is.</summary>
    public Action? WhenAsked { get; set; }

    /// <summary>What has happened if the GPU is lost.</summary>
    public string? Loss { get; private set; }

    /// <summary>What happens to the GPU with the next work that it gets. Null if it stays.</summary>
    public string? LossOfNextSubmission { get; set; }

    string? IGpuBackendDevice.Loss
    {
        get
        {
            Watch(!IsDisposed, "It was asked whether the GPU is lost after it had gone back.");
            string? loss = Loss;
            WhenLossIsKnown?.Invoke();
            return loss;
        }
    }

    /// <summary>What happens between the moment when the core asks whether the GPU is lost, and the one when it gets the answer.</summary>
    public Action? WhenLossIsKnown { get; set; }

    /// <summary>Loses the GPU. All that it was to do counts as finished, and so does everything after that.</summary>
    public void Lose(string message)
    {
        Loss = message;
        lock (_progress)
            _copies.Clear();
        Finish(ulong.MaxValue);
    }

    /// <summary>Has the GPU copy something when it finishes the submission that is being carried out. Without a source, these are zeros.</summary>
    public void CopyLater(IGpuBackendBuffer? source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size)
    {
        Watch((((Buffer)destination).Plan.Usage & GpuBufferUsage.MapWrite) == 0, "The GPU was to write into a buffer that is mapped for writing.");
        lock (_progress)
            _copies.Enqueue((Submitted, (Buffer?)source, (long)sourceOffset, (Buffer)destination, (long)destinationOffset, (long)size));
    }

    /// <summary>How many other threads are waiting for the GPU right now.</summary>
    public int WaitingThreads { get; private set; }

    /// <summary>All other threads that have ever waited for the GPU.</summary>
    public HashSet<Thread> Waiters { get; } = [];

    /// <summary>The number of the last submission that the GPU has finished.</summary>
    public ulong Finished
    {
        get
        {
            lock (_progress)
                return _finished;
        }
    }

    /// <summary>
    /// Has the device look at more: nothing may be read that nobody has written, and at a draw or a dispatch, everything has to be there that the core promises. This is for
    /// what comes from encoders and the queue, and not for streams that a test puts together by hand.
    /// </summary>
    public void BeStrict() => Contents = new FakeContents(Watch);

    /// <summary>Lets the GPU finish everything up to a submission.</summary>
    public void Finish(ulong serial)
    {
        lock (_progress)
        {
            _finished = Math.Max(_finished, serial);
            while (_copies.TryPeek(out var copy) && copy.Serial <= _finished)
            {
                _copies.Dequeue();
                if (copy.Source is null)
                    Array.Clear(copy.Destination.Bytes, (int)copy.DestinationOffset, (int)copy.Size);
                else
                    Array.Copy(copy.Source.Bytes, copy.SourceOffset, copy.Destination.Bytes, copy.DestinationOffset, copy.Size);
            }

            Monitor.PulseAll(_progress);
        }
    }

    ulong IGpuBackendDevice.Submit(ReadOnlySpan<CommandStream> streams)
    {
        Watch(!IsDisposed, "It was given work after it had gone back.");
        Submitted++;
        foreach (CommandStream stream in streams)
            _commands.CarryOut(stream);
        if (LossOfNextSubmission is { } message)
            Lose(message);
        Dumps?.Add(string.Concat(streams.ToArray().Select(static stream => stream.Dump())));
        return Submitted;
    }

    bool IGpuBackendDevice.WaitFor(ulong serial, TimeSpan timeout)
    {
        // The thread of the page cannot wait for what the test does later, so for that one the GPU finishes right away.
        if (Environment.CurrentManagedThreadId == _thread)
        {
            Watch(serial <= Submitted, "It was to wait for a submission that there never was.");
            Waits++;
            Finish(serial);
            return true;
        }

        lock (_progress)
        {
            if (serial > Submitted)
                Complaints.Add("It was to wait for a submission that there never was.");
            Waiters.Add(Thread.CurrentThread);
            WaitingThreads++;
            while (_finished < serial)
                Monitor.Wait(_progress);
            WaitingThreads--;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_progress)
        {
            Watch(!IsDisposed, "It went back twice.");
            Watch(Alive == 0, $"It went back before {Alive} of its resources.");
            Watch(_finished >= Submitted, "It went back while its GPU was working.");
            Watch(WaitingThreads == 0, "It went back while a thread was waiting for it.");
            IsDisposed = true;
        }
    }

    public void Watch(bool isRight, string complaint)
    {
        WatchOnAnyThread(isRight, complaint);
        WatchThread();
    }

    private void WatchThread() => WatchOnAnyThread(Environment.CurrentManagedThreadId == _thread, "It was used from another thread.");

    private void WatchOnAnyThread(bool isRight, string complaint)
    {
        lock (_books)
        {
            if (!isRight)
                Complaints.Add(complaint);
        }
    }

    Created<IGpuBackendBuffer> IGpuBackendDevice.CreateBuffer(BufferPlan plan, string label) =>
        Refuse(plan, label) is { } failure ? failure : new Buffer(this, label, plan);

    Created<IGpuBackendTexture> IGpuBackendDevice.CreateTexture(TexturePlan plan, string label) =>
        Refuse(plan, label) is { } failure ? failure : new Texture(this, label, plan);

    Created<IGpuBackendTextureView> IGpuBackendDevice.CreateTextureView(TextureViewPlan plan, string label)
    {
        // A real driver looks at none of this, and goes wrong without a word.
        var texture = (Texture)plan.Texture;
        (TexturePlan of, TextureRange range) = (texture.Plan, plan.Range);
        uint layers = of.Dimension == GpuTextureDimension.D2 ? of.Size.DepthOrArrayLayers : 1;
        Watch(IsThere(texture), $"{label} was to show a texture that is not there.");
        Watch(range.MipLevelCount > 0 && (ulong)range.BaseMipLevel + range.MipLevelCount <= of.MipLevelCount, $"{label} was to show mip levels that are not there.");
        Watch(range.ArrayLayerCount > 0 && (ulong)range.BaseArrayLayer + range.ArrayLayerCount <= layers, $"{label} was to show layers that are not there.");
        Watch(range.Aspect != GpuTextureAspect.All || plan.Format == of.Format || of.ViewFormats.Contains(plan.Format), $"{label} was to show a texture in a format that this was not made for.");
        Watch(plan.Usage != GpuTextureUsage.None && (plan.Usage & ~of.Usage) == 0, $"{label} was to be used for something that its texture was not made for.");
        Watch(plan.Swizzle == "rgba" || Plan.Features.HasFlag(GpuFeatures.TextureComponentSwizzle), $"{label} was to change the channels on a device that cannot.");
        return Refuse(plan, label) is { } failure ? failure : new TextureView(this, label, plan);
    }

    Created<IGpuBackendSampler> IGpuBackendDevice.CreateSampler(SamplerPlan plan, string label)
    {
        Watch(plan.LodMinClamp >= 0 && plan.LodMinClamp <= plan.LodMaxClamp && plan.LodMaxClamp <= 32, $"{label} was to use mip levels that there are not.");
        Watch(plan.MaxAnisotropy >= 1, $"{label} was to use no texel at all.");
        return Refuse(plan, label) is { } failure ? failure : new Sampler(this, label);
    }

    Created<IGpuBackendQuerySet> IGpuBackendDevice.CreateQuerySet(QuerySetPlan plan, string label)
    {
        Watch(plan.Count is > 0 and <= 4096, $"{label} was to have {plan.Count} queries.");
        Watch(plan.Type != GpuQueryType.Timestamp || Plan.Features.HasFlag(GpuFeatures.TimestampQuery), $"{label} was to be for timestamps on a device that has none.");
        return Refuse(plan, label) is { } failure ? failure : new QuerySet(this, label, plan);
    }

    Created<IGpuBackendBindGroupLayout> IGpuBackendDevice.CreateBindGroupLayout(BindGroupLayoutPlan plan, string label)
    {
        IReadOnlyList<GpuBindGroupLayoutEntry> entries = plan.Entries;
        Watch(entries.Count > 0, $"{label} was to be a layout of nothing.");
        Watch(entries.Zip(entries.Skip(1)).All(static pair => pair.First.Binding < pair.Second.Binding), $"{label} was to have its bindings out of order.");
        Watch(
            entries.All(static entry => ((object?[])[entry.Buffer, entry.Sampler, entry.Texture, entry.StorageTexture]).Count(static kind => kind is not null) == 1 && entry.ExternalTexture is null),
            $"{label} was to have a binding for something that a backend does not know.");
        return Refuse(plan, label) is { } failure ? failure : new BindGroupLayout(this, label, plan);
    }

    Created<IGpuBackendBindGroup> IGpuBackendDevice.CreateBindGroup(BindGroupPlan plan, string label)
    {
        var layout = (BindGroupLayout)plan.Layout;
        IReadOnlyList<GpuBindGroupLayoutEntry> entries = layout.Plan.Entries;
        Watch(IsThere(layout), $"{label} was to have a layout that is not there.");
        Watch(entries.Count == plan.Resources.Count, $"{label} was to have {plan.Resources.Count} things for {entries.Count} bindings.");
        foreach ((GpuBindGroupLayoutEntry entry, BoundResource resource) in entries.Zip(plan.Resources))
        {
            bool isRight =
                entry.Buffer is not null ? resource.Buffer is Buffer buffer && IsThere(buffer) && resource.Size > 0 && resource.Offset + resource.Size <= buffer.Plan.Size
                : entry.Sampler is not null ? resource.Sampler is Sampler sampler && IsThere(sampler)
                : resource.TextureView is TextureView view && IsThere(view) && IsThere((Texture)view.Plan.Texture)
                    && view.Plan.Dimension == (entry.Texture?.ViewDimension ?? entry.StorageTexture!.ViewDimension)
                    && view.Plan.Usage.HasFlag(entry.Texture is null ? GpuTextureUsage.StorageBinding : GpuTextureUsage.TextureBinding);
            Watch(isRight, $"{label} was to have something in binding {entry.Binding} that has no place there.");
        }

        return Refuse(plan, label) is { } failure ? failure : new BindGroup(this, label, plan);
    }

    Created<IGpuBackendPipelineLayout> IGpuBackendDevice.CreatePipelineLayout(PipelineLayoutPlan plan, string label)
    {
        Watch(plan.Groups.All(layout => layout is null || IsThere((BindGroupLayout)layout)), $"{label} was to have the layout of a group that is not there.");
        Watch(plan.Groups.Count == 0 || plan.Groups[^1] is not null, $"{label} was to end with no group.");
        Watch(plan.ImmediateSize % 4 == 0, $"{label} was to have {plan.ImmediateSize} bytes of immediate data.");
        return Refuse(plan, label) is { } failure ? failure : new PipelineLayout(this, label, plan);
    }

    Created<IGpuBackendComputePipeline> IGpuBackendDevice.CreateComputePipeline(ComputePipelinePlan plan, string label)
    {
        WatchCode(plan.Shader, ShaderStages.Compute, label);
        return RefusePipeline(plan, plan.Layout, label) is { } failure ? failure : new ComputePipeline(this, label, plan);
    }

    Created<IGpuBackendRenderPipeline> IGpuBackendDevice.CreateRenderPipeline(RenderPipelinePlan plan, string label)
    {
        WatchCode(plan.VertexShader, ShaderStages.Vertex, label);
        if (plan.FragmentShader is { } fragment)
            WatchCode(fragment, ShaderStages.Fragment, label);
        WatchOnAnyThread(plan.VertexBuffers.Count == 0 || plan.VertexBuffers[^1] is not null, $"{label} was to end with no vertex buffer.");
        WatchOnAnyThread(plan.Targets.Count == 0 || plan.Targets[^1] is not null, $"{label} was to end with no color target.");
        WatchOnAnyThread(plan.Targets.Count > 0 || plan.DepthStencil is not null, $"{label} was to draw to nothing.");
        if (plan.DepthStencil is { } state)
        {
            TextureFormatInfo format = TextureFormats.Get(state.Format);
            WatchOnAnyThread(format.Depth is not null || state is { DepthWriteEnabled: false, DepthCompare: GpuCompareFunction.Always }, $"{label} was to use depths that there are not.");
            WatchOnAnyThread(format.Stencil is not null || (state.StencilFront, state.StencilBack).Equals((new GpuStencilFaceState(), new GpuStencilFaceState())), $"{label} was to use stencil values that there are not.");
        }

        return RefusePipeline(plan, plan.Layout, label) is { } failure ? failure : new RenderPipeline(this, label, plan);
    }

    private void WatchCode(IrModule code, ShaderStages stage, string label)
    {
        WatchOnAnyThread(code.Stage == stage, $"{label} was to run a shader for the stage {code.Stage} where one for {stage} has to be.");
        string? problem = code.FindProblems().FirstOrDefault();
        WatchOnAnyThread(problem is null, $"{label} was to run a shader with something wrong in it: {problem}");
    }

    private CreationFailure? RefusePipeline(object plan, IGpuBackendPipelineLayout layout, string label)
    {
        lock (_books)
            PipelineMakers.Add(Thread.CurrentThread);
        WhenMakingPipeline?.Invoke(label);
        WatchOnAnyThread(IsThere((PipelineLayout)layout), $"{label} was to have a layout that is not there.");
        return RefuseOnAnyThread(plan, label);
    }

    /// <summary>Whether something was created by this device, and has not gone back.</summary>
    private bool IsThere(Resource resource) => resource.Device == this && !resource.IsDisposed;

    /// <summary>Notes what it is asked for, and says why it cannot create it. Null if it can.</summary>
    private CreationFailure? Refuse(object plan, string label)
    {
        WatchThread();
        return RefuseOnAnyThread(plan, label);
    }

    private CreationFailure? RefuseOnAnyThread(object plan, string label)
    {
        WatchOnAnyThread(!IsDisposed, $"{label} was created after the device had gone back.");
        lock (_books)
        {
            Asked.Add((plan, label));
            return Failure ?? (Alive >= Room ? CreationFailure.OutOfMemory : null);
        }
    }

    /// <summary>Something that a device has created.</summary>
    public abstract class Resource : IDisposable
    {
        protected Resource(FakeDevice device, string name)
        {
            Device = device;
            Name = name;
            lock (device._books)
                device.MostAlive = Math.Max(device.MostAlive, ++device.Alive);
        }

        public FakeDevice Device { get; }

        public string Name { get; }

        /// <summary>The last submission that uses it.</summary>
        public ulong UsedUntil { get; set; }

        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            Device.Watch(!IsDisposed, $"{Name} went back twice.");
            Device.Watch(UsedUntil <= Device._finished, $"{Name} went back while the GPU was using it.");
            IsDisposed = true;
            lock (Device._books)
            {
                Device.Alive--;
                if (Name.Length > 0)
                    Device.Returned.Add(Name);
            }
        }
    }

    /// <summary>A buffer with memory of its own. Whatever was never written there is no zero, as on a real GPU.</summary>
    public sealed class Buffer(FakeDevice device, string name, BufferPlan plan) : Resource(device, name), IGpuBackendBuffer
    {
        public const byte Junk = 0xEE;

        private byte[]? _bytes;

        public BufferPlan Plan { get; } = plan;

        /// <summary>The memory. It is there only once somebody looks, because some tests have buffers of many gigabytes.</summary>
        public byte[] Bytes
        {
            get
            {
                if (_bytes is null)
                {
                    _bytes = new byte[Plan.Size];
                    Array.Fill(_bytes, Junk);
                }

                return _bytes;
            }
        }

        public void Read(ulong offset, Span<byte> destination)
        {
            CheckReach();
            Bytes.AsSpan((int)offset, destination.Length).CopyTo(destination);
        }

        public void Write(ulong offset, ReadOnlySpan<byte> source)
        {
            CheckReach();
            source.CopyTo(Bytes.AsSpan((int)offset));
            Device.Contents?.Write(this, offset, (ulong)source.Length);
        }

        private void CheckReach()
        {
            // These texts are only put together if there is something wrong, because some tests count what is allocated.
            if (IsDisposed)
                Device.Watch(false, $"The CPU reached for {Name} after it had gone back.");
            if ((Plan.Usage & (GpuBufferUsage.MapRead | GpuBufferUsage.MapWrite)) == 0)
                Device.Watch(false, $"The CPU reached for {Name}, which it cannot reach.");
            if (UsedUntil > Device.Finished)
                Device.Watch(false, $"The CPU reached for {Name} while the GPU was using it.");
        }
    }

    public sealed class Texture(FakeDevice device, string name, TexturePlan plan) : Resource(device, name), IGpuBackendTexture
    {
        public TexturePlan Plan { get; } = plan;
    }

    public sealed class TextureView(FakeDevice device, string name, TextureViewPlan plan) : Resource(device, name), IGpuBackendTextureView
    {
        public TextureViewPlan Plan { get; } = plan;
    }

    private sealed class Sampler(FakeDevice device, string name) : Resource(device, name), IGpuBackendSampler;

    public sealed class QuerySet(FakeDevice device, string name, QuerySetPlan plan) : Resource(device, name), IGpuBackendQuerySet
    {
        public QuerySetPlan Plan { get; } = plan;
    }

    public sealed class BindGroupLayout(FakeDevice device, string name, BindGroupLayoutPlan plan) : Resource(device, name), IGpuBackendBindGroupLayout
    {
        public BindGroupLayoutPlan Plan { get; } = plan;
    }

    public sealed class BindGroup(FakeDevice device, string name, BindGroupPlan plan) : Resource(device, name), IGpuBackendBindGroup
    {
        public BindGroupPlan Plan { get; } = plan;
    }

    public sealed class PipelineLayout(FakeDevice device, string name, PipelineLayoutPlan plan) : Resource(device, name), IGpuBackendPipelineLayout
    {
        public PipelineLayoutPlan Plan { get; } = plan;
    }

    public sealed class ComputePipeline(FakeDevice device, string name, ComputePipelinePlan plan) : Resource(device, name), IGpuBackendComputePipeline
    {
        public ComputePipelinePlan Plan { get; } = plan;
    }

    public sealed class RenderPipeline(FakeDevice device, string name, RenderPipelinePlan plan) : Resource(device, name), IGpuBackendRenderPipeline
    {
        public RenderPipelinePlan Plan { get; } = plan;
    }
}
