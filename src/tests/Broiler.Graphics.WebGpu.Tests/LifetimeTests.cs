using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuBufferUsage;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Everything that can end a thing, a buffer, a texture, a bind group, commands, a device or an instance, in any order.</summary>
internal static class LifetimeTests
{
    public static void Register(List<(string Name, Action Body)> tests) =>
        tests.Add(("whatever happens in whatever order, everything goes back and nobody waits forever", AnythingInAnyOrder));

    private static void AnythingInAnyOrder()
    {
        for (int seed = 0; seed < 100; seed++)
        {
            try
            {
                new Application(new Random(seed)).Run();
            }
            catch (Exception exception)
            {
                throw new CheckFailedException($"With seed {seed}: {exception}");
            }
        }
    }

    /// <summary>What an application knows of a device.</summary>
    private sealed class Owned(GpuDevice device, FakeDevice backend)
    {
        /// <summary>Null once the application has dropped it.</summary>
        public GpuDevice? Device { get; set; } = device;

        public Task<GpuDeviceLostInfo> Lost { get; } = device.Lost;

        public FakeDevice Backend { get; } = backend;

        public bool IsDestroyed { get; set; }

        /// <summary>What the application has asked for. All of it is sure to come.</summary>
        public List<Task> Results { get; } = [];

        /// <summary>The maps that it has asked for. Something comes of all of them, but some are refused or cancelled.</summary>
        public List<Task> Maps { get; } = [];
    }

    /// <summary>An application that does anything at any time. The GPUs, the clock and the garbage collector do the same.</summary>
    private sealed class Application(Random random)
    {
        private readonly ManualHost _host = new();
        private readonly FakeBackend _fake = new();
        private readonly ManualClock _clock = new();
        private readonly List<Owned> _devices = [];
        private readonly List<Thing> _things = [];
        private readonly List<GpuBuffer> _buffers = [];
        private readonly List<GpuTexture> _textures = [];
        private readonly List<GpuResource> _viewsAndSamplers = [];
        private readonly List<GpuBindGroup> _groups = [];
        private readonly List<GpuCommandEncoder> _encoders = [];
        private readonly List<GpuCommandBuffer> _commandBuffers = [];
        private GpuInstance _instance = null!;

        public void Run()
        {
            _instance = Open(_host, _clock, _fake);
            OpenDevice();
            for (int step = 0; step < 130; step++)
                DoAnything();

            // Some applications end in the middle of all that.
            if (random.Next(2) == 0)
                ComeToRest();
            _instance.Dispose();
            _fake.Devices.ForEach(AssertClean);
            Check.Equal(0, _host.Expected[^1], "Results that are still to come");
            Check.True(_devices.TrueForAll(static owned => owned.Results.TrueForAll(static result => result.IsCompleted) && owned.Maps.TrueForAll(static map => map.IsCompleted)), "Nobody waits any longer.");
            Check.True(_devices.TrueForAll(static owned => owned.Device is null || (!owned.Device.IsValid && owned.Lost.IsCompleted)), "No device is usable, and that has been told.");
        }

        private void OpenDevice()
        {
            GpuDevice device = RunDevice(_host, _instance);
            FakeDevice backend = _fake.Devices[^1];
            _devices.Add(new Owned(device, backend));

            // Its GPU may go on at any moment, also right between two questions about it. Other threads ask as well, so this has numbers of its own.
            var numbers = new Random(random.Next());
            backend.WhenAsked = () =>
            {
                if (numbers.Next(10) == 0)
                    backend.Finish(Math.Min(backend.Finished + 1, backend.Submitted));
            };
        }

        // Not inlined, so that nothing of this method keeps alive what the application has dropped.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DoAnything()
        {
            Owned owned = _devices[random.Next(_devices.Count)];
            GpuDevice? device = owned.Device;
            Thing? thing = Pick(_things);
            GpuBuffer? buffer = Pick(_buffers);
            GpuTexture? texture = Pick(_textures);
            GpuBindGroup? group = Pick(_groups);
            GpuCommandEncoder? encoder = Pick(_encoders);
            GpuCommandBuffer? commands = Pick(_commandBuffers);
            switch (random.Next(44))
            {
                case 0 when _devices.Count < 4:
                    OpenDevice();
                    break;
                case 1 or 2 when device is not null:
                    _things.Add(Thing.Make(device, parts: thing is null ? [] : [thing]));
                    break;
                case 3 or 4 when device is not null:
                    Submit(device, [.. _things.FindAll(thing => thing.FindProblem(device) is null && !thing.IsDestroyed && random.Next(2) == 0)]);
                    break;
                case 5 or 6 when device is not null:
                    Await(owned, device);
                    break;
                case 7 when device is not null:
                    device.PushErrorScope((GpuErrorFilter)random.Next(3));
                    device.Report((GpuErrorFilter)random.Next(3), "It does not work.");
                    owned.Results.Add(device.PopErrorScopeAsync());
                    break;
                case 8:
                    thing?.Destroy();
                    break;
                case 9 when thing is not null:
                    _things.Remove(thing);
                    break;
                case 10 when device is not null && random.Next(3) == 0:
                    owned.IsDestroyed = true;
                    device.Destroy();

                    // Two calls, because who began to wait after the end of the device has the answer one call later.
                    _host.Run();
                    _host.Run();
                    Check.True(owned.Lost.IsCompleted && owned.Results.TrueForAll(static result => result.IsCompleted), "Nobody waits for a device that was destroyed.");
                    Check.True(owned.Maps.TrueForAll(static map => map.IsCompleted), "Its maps have ended.");
                    Check.True(_buffers.TrueForAll(buffer => buffer.Device != device || buffer.MapState == GpuBufferMapState.Unmapped), "Its buffers are unmapped.");
                    break;
                case 11 when random.Next(4) == 0:
                    owned.Backend.Lose("The GPU was reset.");
                    break;
                case 12 when random.Next(3) == 0:
                    _things.RemoveAll(thing => thing.Device == device);
                    _buffers.RemoveAll(buffer => buffer.Device == device);
                    _textures.RemoveAll(texture => texture.Device == device);
                    _viewsAndSamplers.RemoveAll(thing => thing.Device == device);
                    _groups.RemoveAll(group => group.Device == device);
                    _encoders.RemoveAll(encoder => encoder.Device == device);
                    _commandBuffers.RemoveAll(commands => commands.Device == device);
                    owned.Device = null;
                    break;
                case 13:
                    owned.Backend.Finish((ulong)random.NextInt64((long)owned.Backend.Submitted + 1));
                    break;
                case 14:
                    _clock.Advance(TimeSpan.FromSeconds(random.Next(3)));
                    break;
                case 15 when random.Next(8) == 0:
                    CollectGarbage();
                    break;
                case 16 or 17 when device is not null:
                    GpuBufferUsage usage = random.Next(6) switch { 0 => MapRead | CopyDst, 1 => MapWrite | CopySrc, 2 => Vertex, 3 => None, _ => CopySrc | CopyDst };
                    _buffers.Add(BufferTests.Create(device, 16, usage, isMapped: random.Next(2) == 0));
                    break;
                case 18 when buffer is not null:
                    Owned owner = _devices.Find(owned => owned.Device == buffer.Device)!;
                    Use(buffer);
                    owner.Maps.Add(buffer.MapAsync((GpuMapMode)random.Next(1, 3)));
                    break;
                case 19 when buffer is { MapState: GpuBufferMapState.Mapped }:
                    WriteOnce(buffer);
                    break;
                case 20 when buffer is not null:
                    if (random.Next(2) == 0)
                        buffer.Unmap();
                    else
                        buffer.Destroy();
                    break;
                case 21 when buffer is not null:
                    _buffers.Remove(buffer);
                    break;
                case 22 when device is not null:
                    _textures.Add(CreateTexture(device, layers: (uint)random.Next(3)));
                    break;
                case 23 when texture is not null:
                    _viewsAndSamplers.Add(texture.CreateView(new GpuTextureViewDescriptor { BaseArrayLayer = (uint)random.Next(2) }));
                    break;
                case 24 when texture is not null:
                    if (random.Next(2) == 0)
                        texture.Destroy();
                    else
                        _textures.Remove(texture);
                    break;
                case 25 when device is not null:
                    _viewsAndSamplers.Add(device.CreateSampler());
                    break;
                case 26 when _viewsAndSamplers.Count > 0:
                    _viewsAndSamplers.RemoveAt(random.Next(_viewsAndSamplers.Count));
                    break;
                case 27 when _viewsAndSamplers.Count > 0:
                    _groups.Add(BindingTests.Wrap(_viewsAndSamplers[random.Next(_viewsAndSamplers.Count)]));
                    break;
                case 28 when group is { IsValid: true } && !group.Bindings.Any(static binding => binding.IsDestroyed):
                    BindingTests.Use(group.Device, group);
                    break;
                case 29 when group is not null:
                    _groups.Remove(group);
                    break;
                case 30 or 31 when device is not null:
                    encoder = device.CreateCommandEncoder();
                    for (int count = random.Next(4); count > 0; count--)
                        Record(encoder);
                    _encoders.Add(encoder);
                    break;
                case 32 when encoder is not null:
                    Record(encoder);
                    break;
                case 33 or 34 when encoder is not null:
                    // Some of them stay, and get more commands after that.
                    _commandBuffers.Add(encoder.Finish());
                    if (random.Next(4) > 0)
                        _encoders.Remove(encoder);
                    break;
                case 35 or 36 or 37 when commands is not null:
                    // Some of these are refused, because of what they use, or because the other ones do not go together with them.
                    GpuCommandBuffer[] submitted = random.Next(4) > 0 ? [commands] : [commands, Pick(_commandBuffers)!];
                    commands.Device.Queue.Submit(submitted);
                    Check.True(submitted.All(static commands => !commands.IsValid), "They are used up in any case.");
                    _commandBuffers.RemoveAll(submitted.Contains);
                    break;
                case 38 when encoder is not null:
                    _encoders.Remove(encoder);
                    break;
                case 39 or 40 when device is not null:
                    device.Queue.WriteBuffer(PickBuffer(device, CopyDst), (ulong)random.Next(3) * 4, new byte[random.Next(3) * 4]);
                    break;
                case 41 when device is not null:
                    device.Queue.WriteTexture(new(PickTexture(device), Origin: new(0, 0, (uint)random.Next(2))), new byte[1024], new(BytesPerRow: 64), new(16, (uint)random.Next(17)));
                    break;
                case 42 or 43 when device is not null:
                    owned.Results.Add(device.Queue.OnSubmittedWorkDoneAsync());
                    break;
                default:
                    _host.Run();
                    break;
            }
        }

        private T? Pick<T>(List<T> list)
            where T : class => list.Count > 0 ? list[random.Next(list.Count)] : null;

        /// <summary>Records a command. Mostly the things for it fit, although they may be destroyed or mapped. Sometimes they are just any.</summary>
        private void Record(GpuCommandEncoder encoder)
        {
            GpuDevice device = encoder.Device;
            switch (random.Next(6))
            {
                case 0:
                    encoder.CopyBufferToBuffer(PickBuffer(device, CopySrc), 0, PickBuffer(device, CopyDst), 8, (ulong)random.Next(3) * 4);
                    break;
                case 1:
                    encoder.ClearBuffer(PickBuffer(device, CopyDst), (ulong)random.Next(5) * 4);
                    break;
                case 2:
                    encoder.CopyBufferToTexture(new(PickBuffer(device, CopySrc)), new(PickTexture(device), Origin: new(0, 0, (uint)random.Next(2))), new(4));
                    break;
                case 3:
                    encoder.CopyTextureToBuffer(new(PickTexture(device)), new(PickBuffer(device, CopyDst)), new((uint)random.Next(5)));
                    break;
                case 4:
                    encoder.CopyTextureToTexture(new(PickTexture(device)), new(PickTexture(device), Origin: new(0, 0, 1)), new(16, 16));
                    break;
                case 5:
                    encoder.InsertDebugMarker("nothing");
                    break;
            }
        }

        private GpuBuffer PickBuffer(GpuDevice device, GpuBufferUsage usage) =>
            PickOne(device, _buffers, buffer => buffer.Usage.HasFlag(usage), () => BufferTests.Create(device, 16, CopySrc | CopyDst));

        private GpuTexture PickTexture(GpuDevice device) => PickOne(device, _textures, static texture => texture.DepthOrArrayLayers == 2, () => CreateTexture(device, layers: 2));

        private T PickOne<T>(GpuDevice device, List<T> list, Predicate<T> isRight, Func<T> create)
            where T : GpuResource
        {
            T? thing = Pick(random.Next(20) == 0 ? list : list.FindAll(thing => thing.Device == device && thing.IsValid && isRight(thing)));
            if (thing is null)
                list.Add(thing = create());
            return thing;
        }

        private static GpuTexture CreateTexture(GpuDevice device, uint layers) =>
            device.CreateTexture(TextureTests.Describe(16, 16, layers, usage: GpuTextureUsage.TextureBinding | GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst));

        /// <summary>Has the GPU use a buffer, if that can be.</summary>
        private static void Use(GpuBuffer buffer)
        {
            GpuCommandEncoder encoder = buffer.Device.CreateCommandEncoder();
            if (buffer.Usage.HasFlag(CopySrc))
                encoder.CopyBufferToBuffer(buffer, BufferTests.Create(buffer.Device, 16, CopyDst));
            else
                encoder.ClearBuffer(buffer);
            buffer.Device.Queue.Submit(encoder.Finish());
        }

        private static void WriteOnce(GpuBuffer buffer)
        {
            try
            {
                buffer.GetMappedRange().Span.Fill(1);
            }
            catch (InvalidOperationException)
            {
                // It has been written to before.
            }
        }

        private void Await(Owned owned, GpuDevice device)
        {
            var serial = (ulong)random.NextInt64((long)owned.Backend.Submitted + 1);
            PendingResult<int> result = _instance.Results.Begin<int>();
            device.Resources!.WhenFinished(serial, () =>
            {
                Check.True(owned.IsDestroyed || owned.Backend.Finished >= serial, "Nobody is told before the GPU has finished.");
                result.Set(0);
            });
            owned.Results.Add(result.Task);
        }

        /// <summary>The GPUs finish, and the application stops. Everything comes that is to come, and goes that is to go.</summary>
        private void ComeToRest()
        {
            // Before that, it uses each device once more. If the GPU is lost, it finds out.
            _devices.ForEach(static owned => Use(owned.Device));
            _fake.Devices.ForEach(static backend => backend.Finish(backend.Submitted));
            _host.Run();
            while (_host.Expected[^1] > 0)
                _host.RunNext();
            foreach (Owned owned in _devices)
            {
                Check.True(owned.Results.TrueForAll(static result => result.IsCompletedSuccessfully) && owned.Maps.TrueForAll(static map => map.IsCompleted), "All results have come.");
                if (owned.Device is not null)
                    Check.Equal(owned.IsDestroyed || owned.Backend.Loss is not null, owned.Lost.IsCompletedSuccessfully, "Whether it was told that the device is lost");
                owned.Device = null;
            }

            _things.Clear();
            _buffers.Clear();
            _textures.Clear();
            _viewsAndSamplers.Clear();
            _groups.Clear();
            _encoders.Clear();
            _commandBuffers.Clear();
            WaitUntil(HasGoneBack, "Everything goes back without another call of the application.");

            static void Use(GpuDevice? device)
            {
                if (device is not null)
                    Submit(device);
            }
        }

        private bool HasGoneBack()
        {
            _clock.Advance(TimeSpan.FromSeconds(2));
            _host.Run();
            CollectGarbage();
            _host.Run();
            return _fake.Devices.TrueForAll(static backend => backend.IsDisposed);
        }
    }
}
