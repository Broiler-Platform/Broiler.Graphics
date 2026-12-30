using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Instances, adapters, devices and queues, and what all objects of a device have in common.</summary>
internal static class ObjectTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("every request finds a new adapter, or none if there is none", EveryRequestFindsNewAdapter));
        tests.Add(("adapters come from the backends in their order, and a fallback adapter can be insisted on", BackendsAreAskedInOrder));
        tests.Add(("an adapter gives a single device", AdapterGivesOneDevice));
        tests.Add(("an adapter that has gone gives a device that is lost, and nothing on that is valid", UnpluggedAdapterGivesLostDevice));
        tests.Add(("a label starts as described, can be changed, and shows in messages", LabelsNameObjects));
        tests.Add(("what is made from something invalid is invalid, down the whole line", InvalidityIsContagious));
        tests.Add(("an object of another device is refused", OtherDevicesObjectIsRefused));
        tests.Add(("destroying gives back at once what is not in use, and only once", DestroyingGivesBackAtOnce));
        tests.Add(("what the GPU uses goes back when it has finished, and not before", UsedThingsWaitForTheGpu));
        tests.Add(("what was dropped goes back when the device is used next", DroppedThingsGoBack));
        tests.Add(("what was dropped while the GPU uses it waits for that too", DroppedThingsWaitForTheGpu));
        tests.Add(("a loop that drops 100,000 objects keeps few of them alive", LoopKeepsFewAlive));
        tests.Add(("a collection is worth it when what is held has grown", GrowthIsWorthACollection));
        tests.Add(("destroying a device takes everything along, and the device goes last", DestroyedDeviceTakesAllAlong));
        tests.Add(("a device that was dropped goes back when the instance is used next", DroppedDeviceGoesBack));
        tests.Add(("an object may outlive its device, and be destroyed or dropped after it", ObjectsMayOutliveTheirDevice));
        tests.Add(("disposing an instance ends its devices and waits for their GPUs", DisposedInstanceWaits));
    }

    private static void EveryRequestFindsNewAdapter()
    {
        using var instance = Open(new FakeBackend());
        GpuAdapter? first = Request(instance), second = Request(instance);
        Check.True(first is not null && second is not null && first != second, "Two requests find two adapters.");

        using var none = Open(new FakeBackend(adapters: 0));
        Check.Equal(null, Request(none), "An adapter where there is none");
        using var empty = Open();
        Check.Equal(null, Request(empty), "An adapter without any backend");
    }

    private static void BackendsAreAskedInOrder()
    {
        FakeBackend nothing = new(adapters: 0), gpu = new(adapters: 2), software = new(isFallback: true);
        using var instance = Open(nothing, gpu, software);
        Device(Request(instance));
        Check.Equal((1, 0), (gpu.Devices.Count, software.Devices.Count), "Devices of the GPU and of the software");

        Device(Request(instance, new GpuRequestAdapterOptions { ForceFallbackAdapter = true }));
        Check.Equal((1, 1), (gpu.Devices.Count, software.Devices.Count), "Devices of the GPU and of the software");

        using var onlyGpu = Open(gpu);
        Check.Equal(null, Request(onlyGpu, new GpuRequestAdapterOptions { ForceFallbackAdapter = true }), "A fallback adapter where there is none");
    }

    private static void AdapterGivesOneDevice()
    {
        var backend = new FakeBackend();
        using var instance = Open(backend);
        GpuAdapter adapter = Request(instance)!;
        GpuDevice device = Device(adapter);
        Check.True(device.IsValid && device.Queue.Device == device && device.Device == device, "The device is valid, has a queue, and belongs to itself.");

        Check.Throws<InvalidOperationException>(() => Device(adapter), "A second device");
        device.Destroy();
        Check.Throws<InvalidOperationException>(() => Device(adapter), "Another device after the first was destroyed");
        Check.Equal(1, backend.Devices.Count, "Devices of the backend");
    }

    private static void UnpluggedAdapterGivesLostDevice()
    {
        var backend = new FakeBackend();
        using var instance = Open(backend);
        GpuAdapter adapter = Request(instance)!;
        backend.IsUnplugged = true;
        GpuDevice device = Device(adapter, new GpuDeviceDescriptor { Label = "gone" });
        Check.True(!device.IsValid && device.Queue is not null, "The device is there, and lost.");
        Check.Equal("The device \"gone\" is lost.", Thing.Make(device, new FakeDevice()).Problem, "What is wrong with a thing on it");
        device.Destroy();

        // It does not come back, even if the backend does.
        backend.IsUnplugged = false;
        Check.True(!Device(adapter).IsValid, "The next device of this adapter is lost as well.");
        Check.True(Device(Request(instance)).IsValid, "One of a new adapter is not.");
    }

    private static void LabelsNameObjects()
    {
        using var instance = Open(new FakeBackend());
        GpuDevice device = Device(Request(instance), new GpuDeviceDescriptor { Label = "main", DefaultQueue = new GpuQueueDescriptor { Label = "work" } });
        Check.Equal(("main", "work"), (device.Label, device.Queue.Label), "The labels of device and queue");
        device.Label = "renamed";
        Check.Equal("device \"renamed\"", device.ToString(), "The device in a message");
        device.Label = "";
        Check.Equal("device without a label", device.ToString(), "The device in a message");
        Check.Throws<ArgumentNullException>(() => device.Label = null!, "No label at all");
    }

    private static void InvalidityIsContagious()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var other = Device(Request(instance));
            Thing stranger = Thing.Make(other, backend, "stranger");
            Thing invalid = Thing.Make(device, backend, "a", parts: stranger);
            Thing next = Thing.Make(device, backend, "b", parts: [Thing.Make(device, backend, "fine"), invalid]);
            Thing last = Thing.Make(device, backend, "c", parts: next);
            Check.Equal((false, false, false), (invalid.IsValid, next.IsValid, last.IsValid), "Whether they are valid");
            Check.Equal("The thing \"a\" is invalid.", next.Problem, "What is wrong with b");
            Check.Equal("The thing \"b\" is invalid.", last.Problem, "What is wrong with c");

            // Nothing that is done to them makes them valid.
            stranger.Destroy();
            invalid.Label = "other";
            invalid.Destroy();
            Check.True(!invalid.IsValid && Thing.Make(device, backend, parts: invalid).Problem == "The thing \"other\" is invalid.", "It stays invalid.");
            Check.Equal(1, backend.Alive, "Things that the backend has: only the one that is fine");
        }
    }

    private static void OtherDevicesObjectIsRefused()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuDevice other = Device(Request(instance));
            Check.Equal("The thing \"mine\" belongs to another device.", Thing.Make(other, backend, parts: Thing.Make(device, backend, "mine")).Problem, "What is wrong with a thing");
            Check.Equal("The queue without a label belongs to another device.", device.Queue.FindProblem(other), "What is wrong with a queue");
            Check.Equal(null, device.Queue.FindProblem(device), "What is wrong with the queue on its own device");
        }
    }

    private static void DestroyingGivesBackAtOnce()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Thing[] things = [.. "abcd".Select(name => Thing.Make(device, backend, name.ToString()))];
            foreach (int index in (int[])[1, 1, 3, 0])
                things[index].Destroy();
            Check.Equal("b d a", string.Join(' ', backend.Returned), "What has gone back");
            Check.Equal((true, true), (things[1].IsValid, things[1].IsDestroyed), "Whether b is valid, and destroyed");
            Check.Equal((true, false), (things[2].IsValid, things[2].IsDestroyed), "Whether c is valid, and destroyed");
        }

        AssertClean(backend);
    }

    private static void UsedThingsWaitForTheGpu()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Thing first = Thing.Make(device, backend, "first"), both = Thing.Make(device, backend, "both"), second = Thing.Make(device, backend, "second");
            Submit(device, backend, first, both);
            Submit(device, backend, both, second);
            second.Destroy();
            both.Destroy();
            first.Destroy();
            instance.Sweep();
            Check.Equal("", string.Join(' ', backend.Returned), "What has gone back while the GPU works");

            backend.Finish(1);
            instance.Sweep();
            Check.Equal("first", string.Join(' ', backend.Returned), "What has gone back after the first submission");

            // The next thing that is made on the device looks after it as well.
            backend.Finish(2);
            Thing late = Thing.Make(device, backend, "late");
            Check.Equal("both first second", string.Join(' ', backend.Returned.Order()), "What has gone back after both");

            // What was used once is not held up by what the GPU does later.
            Submit(device, backend, late);
            backend.Finish(3);
            Submit(device, backend);
            late.Destroy();
            Check.Equal("late", backend.Returned[^1], "What went back last");
            backend.Finish(4);
        }

        AssertClean(backend);
    }

    private static void DroppedThingsGoBack()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Thing kept = Thing.Make(device, backend, "kept", parts: Drop(device, backend, "part of kept"));
            Drop(device, backend, "dropped");
            CollectGarbage();
            Check.Equal("", string.Join(' ', backend.Returned), "What has gone back before the device is used");
            Thing.Make(device, backend);
            Check.Equal("dropped part of kept", string.Join(' ', backend.Returned.Order()), "What has gone back");
            GC.KeepAlive(kept);
        }

        AssertClean(backend);
    }

    private static void DroppedThingsWaitForTheGpu()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            DropAfterUse(device, backend);
            CollectGarbage();
            instance.Sweep();
            Check.Equal(1, backend.Alive, "Things that the backend has while the GPU works");
            backend.Finish(1);
            instance.Sweep();
            Check.Equal(0, backend.Alive, "Things that the backend has after that");
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void DropAfterUse(GpuDevice device, FakeDevice backend) => Submit(device, backend, Thing.Make(device, backend));
    }

    private static void LoopKeepsFewAlive()
    {
        foreach (long bytes in (long[])[0, 1 << 20])
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                // A thousand a frame. Between frames, a page has something else to do as well.
                for (int frame = 0; frame < 100; frame++)
                {
                    for (int i = 0; i < 1000; i++)
                        Drop(device, backend, "", bytes);
                    Thread.Sleep(1);
                }

                Check.True(backend.MostAlive < 20_000, $"Of 100,000 things of {bytes} bytes, less than 20,000 were alive at a time. There were {backend.MostAlive}.");
            }

            AssertClean(backend);
        }
    }

    private static void GrowthIsWorthACollection()
    {
        const long Texture = 8 << 20;

        // A page that destroys every texture before it makes the next one never needs any.
        var held = new HeldMemory();
        for (int i = 0; i < 10_000; i++)
        {
            Check.True(!held.Add(Texture), "Nothing has grown.");
            held.Remove(Texture);
        }

        // One that drops them needs one for every 64 MiB, whether or not it helps.
        held = new HeldMemory();
        int[] asked = [.. Enumerable.Range(1, 27).Where(_ => held.Add(Texture))];
        Check.Equal("9 18 27", string.Join(' ', asked), "The textures that were worth a collection");

        // If one has helped, growth counts from there.
        for (int i = 0; i < 27; i++)
            held.Remove(Texture);
        asked = [.. Enumerable.Range(1, 9).Where(_ => held.Add(Texture))];
        Check.Equal("9", string.Join(' ', asked), "The textures that were worth a collection after everything had gone back");

        // Where much is held, it takes more: a page that loads 8 GiB, and keeps it, pays for few.
        held = new HeldMemory();
        Check.Equal(15, Enumerable.Range(0, 1024).Count(_ => held.Add(Texture)), "Collections while 8 GiB are loaded");
    }

    private static void DestroyedDeviceTakesAllAlong()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Thing idle = Thing.Make(device, backend, "idle"), used = Thing.Make(device, backend, "used");
            Submit(device, backend, used);
            device.Destroy();
            device.Destroy();
            Check.Equal("idle", string.Join(' ', backend.Returned), "What has gone back at once");
            Check.True(!device.IsValid && idle.IsValid && used.FindProblem(device) == "The device without a label is lost.", "The device is lost, and what was made on it is of no use.");
            Check.True(!Thing.Make(device, backend).IsValid, "Nothing can be made on it.");

            backend.Finish(1);
            Check.True(!backend.IsDisposed, "The device goes back when the instance is used next.");
            instance.Sweep();
            Check.Equal(("idle used", true), (string.Join(' ', backend.Returned), backend.IsDisposed), "What has gone back, and whether the device has");
        }

        AssertClean(backend);
    }

    private static void DroppedDeviceGoesBack()
    {
        var fake = new FakeBackend();
        using (var instance = Open(fake))
        {
            DropDevice(instance, fake);
            CollectGarbage();
            Check.True(!fake.Devices[0].IsDisposed, "Nothing happens before the instance is used.");
            Request(instance);
            Check.Equal((0, false), (fake.Devices[0].Alive, fake.Devices[0].IsDisposed), "Things left, and whether the device has gone back while its GPU works");
            fake.Devices[0].Finish(1);
            Request(instance);
            Check.True(fake.Devices[0].IsDisposed, "It goes back after that.");
        }

        AssertClean(fake.Devices[0]);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void DropDevice(GpuInstance instance, FakeBackend fake)
        {
            GpuDevice device = Device(Request(instance));
            Thing.Make(device, fake.Devices[0], "of a dropped device");
            Submit(device, fake.Devices[0]);
        }
    }

    private static void ObjectsMayOutliveTheirDevice()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Thing thing = Thing.Make(device, backend, "thing");
            Drop(device, backend, "dropped");
            device.Destroy();
            Check.True(backend.IsDisposed, "The device has gone back.");
            thing.Destroy();
            CollectGarbage();
            instance.Sweep();
            Request(instance);
        }

        AssertClean(backend);
    }

    private static void DisposedInstanceWaits()
    {
        var fake = new FakeBackend();
        var instance = Open(fake);
        GpuDevice device = Device(Request(instance)), idle = Device(Request(instance));
        GpuAdapter adapter = Request(instance)!;
        Thing thing = Thing.Make(device, fake.Devices[0], "thing");
        Submit(device, fake.Devices[0], thing);
        instance.Dispose();
        instance.Dispose();
        Check.True(!device.IsValid && !idle.IsValid, "Both devices are lost.");
        Check.Equal((1, 0), (fake.Devices[0].Waits, fake.Devices[1].Waits), "Waits for the busy GPU, and for the idle one");
        Check.True(fake.Devices.TrueForAll(static backend => backend.IsDisposed), "Both have gone back.");
        foreach (FakeDevice backend in fake.Devices)
            AssertClean(backend);

        // A page that has been left may still have a call under way.
        Check.Equal(null, Request(instance), "An adapter of an instance that was disposed");
        Check.True(!Device(adapter).IsValid && fake.Devices.Count == 2, "A device of an older adapter is lost.");
    }

    private static GpuInstance Open(params FakeBackend[] backends) => new(new GpuInstanceOptions { Backends = backends });

    private static (GpuInstance Instance, GpuDevice Device, FakeDevice Backend) OpenDevice()
    {
        var backend = new FakeBackend();
        GpuInstance instance = Open(backend);
        GpuDevice device = Device(Request(instance));
        return (instance, device, backend.Devices[0]);
    }

    private static GpuAdapter? Request(GpuInstance instance, GpuRequestAdapterOptions? options = null) =>
        instance.RequestAdapterAsync(options).GetAwaiter().GetResult();

    private static GpuDevice Device(GpuAdapter? adapter, GpuDeviceDescriptor? descriptor = null) =>
        adapter!.RequestDeviceAsync(descriptor).GetAwaiter().GetResult();

    private static void Submit(GpuDevice device, FakeDevice backend, params Thing[] things) =>
        device.Queue.Keep(backend.Submit([.. things.Select(static thing => thing.Backend!)]), things);

    /// <summary>Makes something that nobody refers to afterwards.</summary>
    /// <returns>Something else that is valid, for use as a part.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static GpuQueue Drop(GpuDevice device, FakeDevice backend, string label, long bytes = 0)
    {
        Thing.Make(device, backend, label, bytes);
        return device.Queue;
    }

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>Whether a backend got everything back, and was treated as promised.</summary>
    private static void AssertClean(FakeDevice backend)
    {
        Check.Equal("", string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
        Check.Equal((0, true), (backend.Alive, backend.IsDisposed), "Things left with the backend, and whether the device has gone back");
    }
}
