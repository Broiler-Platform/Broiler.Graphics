using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>How results come back: through the host, on its thread, in order.</summary>
internal static class ResultTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("results come later, in order, and with one call for all that are ready", ResultsComeTogether));
        tests.Add(("what a result sets off comes with the next call", FollowingResultsComeLater));
        tests.Add(("the host knows how many results are sure to come", HostKnowsWhatToWaitFor));
        tests.Add(("instances can share a host", InstancesShareHost));
        tests.Add(("a result may be found on any thread, and arrives on that of the page", ResultsArriveOnOneThread));
        tests.Add(("of several outcomes the first one counts", FirstOutcomeCounts));
        tests.Add(("whoever throws does not hold up the others", FailuresDoNotHoldUpOthers));
        tests.Add(("a result that may never come keeps nothing alive", WaitingForNothingKeepsNothing));
        tests.Add(("a host that is shutting down gets no more calls", ClosedHostIsLeftAlone));
        tests.Add(("an instance can end in the middle of a call of the host", InstanceEndsDuringCall));
        tests.Add(("after the end, nobody waits forever", NobodyWaitsAfterTheEnd));
        tests.Add(("what waits for the GPU comes when that has finished, in the right order", GpuResultsComeInOrder));
        tests.Add(("a call that is asked for while the host runs one is not lost", CallDuringCallIsNotLost));
        tests.Add(("nobody is held up by who waits for a later submission", EarlierSubmissionsAreNotHeldUp));
        tests.Add(("the thread that waits for the GPU is there only while it is needed", ThreadEnds));
        tests.Add(("an animation does not start a thread for every frame", ThreadStaysForNextFrame));
        tests.Add(("an instance can end while its threads wait, at any moment", InstanceEndsWhileWaiting));
        tests.Add(("no call is lost, whichever way the threads meet", NoCallIsLost));
        tests.Add(("the first note of a finalizer has the host call back", FinalizersHaveTheHostCall));
        tests.Add(("a page that stops gives back what its last submission used", IdlePageGivesBack));
        tests.Add(("a device that was destroyed goes back as soon as the GPU has finished", DestroyedDeviceGoesBackByItself));
        tests.Add(("the GPU may finish at any moment, also between two questions", GpuMayFinishAtAnyMoment));
        tests.Add(("who waits for the GPU of a device that was dropped is told when it has finished", DroppedDeviceIsWaitedFor));
        tests.Add(("the event loop runs what is there, and no more", LoopRunsWhatIsDue));
        tests.Add(("the event loop keeps everything on its thread", LoopKeepsItsThread));
    }

    private static void ResultsComeTogether()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        var order = new List<string>();
        Task first = Note(instance.RequestAdapterAsync(), "first"), second = Note(instance.RequestAdapterAsync(), "second");
        Check.Equal((false, false, 1), (first.IsCompleted, second.IsCompleted, host.Calls), "Whether they are there, and calls of the host");

        host.Run();
        Check.Equal(("first second", 1), (string.Join(' ', order), host.Calls), "What has come, and calls of the host");

        async Task Note(Task result, string name)
        {
            await result;
            order.Add(name);
        }
    }

    private static void FollowingResultsComeLater()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        Task<GpuDevice> device = GetDevice();
        host.Run();
        Check.Equal((false, 2), (device.IsCompleted, host.Calls), "Whether the device is there after the adapter, and calls of the host");
        host.Run();
        Check.Equal((true, 2), (device.IsCompleted, host.Calls), "Whether it is there after the next call, and calls of the host");

        async Task<GpuDevice> GetDevice() => await (await instance.RequestAdapterAsync())!.RequestDeviceAsync();
    }

    private static void HostKnowsWhatToWaitFor()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);

        // One that may never come, as the loss of a device, is none of them. Neither when it begins, nor when it comes.
        PendingResult<string> lost = instance.Results.Begin<string>(mayNeverCome: true);
        Check.Equal(0, host.Expected.Count, "Changes in the number of results");
        var others = new List<int>();
        Task first = CountOthers(), second = CountOthers();
        Check.Equal("1 2", string.Join(' ', host.Expected), "The number of results as they begin");
        host.Run();
        Check.Equal("1 2 1 0", string.Join(' ', host.Expected), "The number of results until they have come");
        Check.Equal("1 0", string.Join(' ', others), "How many others are to come at the moment when each of them is there");
        lost.Set("gone");
        host.Run();
        Check.Equal(("gone", 4), (lost.Task.Result, host.Expected.Count), "The result that did come, and changes in the number");

        async Task CountOthers()
        {
            await instance.RequestAdapterAsync();
            others.Add(host.Expected[^1]);
        }
    }

    private static void InstancesShareHost()
    {
        var host = new ManualHost();
        using GpuInstance first = Open(host);
        GpuInstance second = Open(host);
        Task ofFirst = first.RequestAdapterAsync(), ofSecond = second.RequestAdapterAsync();
        PendingResult<int> endless = second.Results.Begin<int>();
        Check.Equal("1 2 3", string.Join(' ', host.Expected), "The number of results as they begin");
        host.Run();
        Check.Equal((true, true, 1), (ofFirst.IsCompleted, ofSecond.IsCompleted, host.Expected[^1]), "Whether they have come, and results that are still to come");

        // One that ends takes back what has not come, and nothing of the other.
        Task last = first.RequestAdapterAsync();
        second.Dispose();
        Check.Equal((true, 1), (endless.Task.IsCanceled, host.Expected[^1]), "Whether it is cancelled, and results that are still to come");
        host.Run();
        Check.Equal((true, 0), (last.IsCompletedSuccessfully, host.Expected[^1]), "Whether it has come, and results that are still to come");
    }

    private static void ResultsArriveOnOneThread()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        int page = Environment.CurrentManagedThreadId;
        PendingResult<int>[] results = [.. Enumerable.Range(0, 100).Select(_ => instance.Results.Begin<int>())];
        var arrivedOn = new HashSet<int>();

        // This is how a binding takes them. An await would go astray if the thread had a context of its own.
        foreach (PendingResult<int> result in results)
            result.Task.ContinueWith(_ => arrivedOn.Add(Environment.CurrentManagedThreadId), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new OtherContext());
        try
        {
            Parallel.For(0, results.Length, i => results[i].Set(i));
            while (!results.All(static result => result.Task.IsCompleted))
                host.RunNext();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        Check.Equal(4950, results.Sum(static result => result.Task.Result), "The sum of all results");
        Check.Equal(page.ToString(), string.Join(' ', arrivedOn), "The threads on which they arrived");
        Check.Equal(0, host.Expected[^1], "Results that are still to come");
    }

    private sealed class OtherContext : SynchronizationContext;

    private static void FirstOutcomeCounts()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        PendingResult<int> result = instance.Results.Begin<int>();
        result.Set(1);
        result.Fail(new InvalidOperationException());
        result.Set(2);
        host.Run();
        result.Set(3);
        host.Run();
        Check.Equal((1, "1 0"), (result.Task.Result, string.Join(' ', host.Expected)), "The result, and the number of those to come");
    }

    private static void FailuresDoNotHoldUpOthers()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        bool hasRun = false;
        instance.Results.Add(static () => throw new InvalidOperationException());
        instance.Results.Add(() => hasRun = true);
        Check.Throws<InvalidOperationException>(host.Run, "What the host gets to see");
        Check.Equal((false, 2), (hasRun, host.Calls), "Whether the other one has run, and calls of the host");
        host.Run();
        Check.True(hasRun, "The other one comes with the next call.");

        // The same if it is the core or a backend that throws, which they should not.
        var fake = new FakeBackend();
        using GpuInstance other = Open(host, null, fake);
        Submit(RunDevice(host, other));
        fake.Devices[0].WhenAsked = static () => throw new InvalidOperationException();
        hasRun = false;
        other.Results.Add(() => hasRun = true);
        Check.Throws<InvalidOperationException>(host.Run, "What the host gets to see");
        fake.Devices[0].WhenAsked = null;
        host.Run();
        Check.True(hasRun, "The result comes with the next call.");

        // And what is found after that has the host call as always.
        fake.Devices[0].WhenAsked = static () => throw new InvalidOperationException();
        other.Results.CallBack();
        Check.Throws<InvalidOperationException>(host.Run, "What the host gets to see");
        fake.Devices[0].WhenAsked = null;
        hasRun = false;
        other.Results.Add(() => hasRun = true);
        host.Run();
        Check.True(hasRun, "The next result comes too.");
    }

    private static void WaitingForNothingKeepsNothing()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        WaitForLoss();
        CollectGarbage();
        host.Run();
        Check.True(fake.Devices[0].IsDisposed, "The device has gone back, although somebody wanted to know when it is lost.");

        [MethodImpl(MethodImplOptions.NoInlining)]
        void WaitForLoss()
        {
            GpuDevice device = RunDevice(host, instance);
            instance.Results.Begin<int>(mayNeverCome: true).Task.ContinueWith(_ => device.Destroy(), TaskScheduler.Default);
        }
    }

    private static void NobodyWaitsAfterTheEnd()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);

        // The device is gone, but the instance is not: whatever waits for its GPU is told that it has finished.
        Submit(device);
        fake.Devices[0].Finish(1);
        device.Destroy();
        host.Run();
        Check.True(fake.Devices[0].IsDisposed, "The device has gone back.");
        PendingResult<int> late = instance.Results.Begin<int>();
        bool isDone = false;
        device.Resources!.WhenFinished(1, () =>
        {
            isDone = true;
            late.Set(1);
        });
        Check.True(!isDone, "Nothing happens before the call returns.");
        while (!late.Task.IsCompleted)
            host.RunNext();

        // The instance is gone too.
        instance.Dispose();
        Check.True(instance.Results.Begin<int>().Task.IsCanceled, "A result that begins now is cancelled at once.");
        AssertClean(fake.Devices[0]);
    }

    private static void ClosedHostIsLeftAlone()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        GpuInstance instance = Open(host, null, fake);
        Task<GpuAdapter?> used = instance.RequestAdapterAsync();
        host.Run();
        GpuDevice device = RunDevice(host, used.Result!);
        DropThing(device);

        // One is on its way, one is found on another thread later on, one may never come, and one waits for the GPU.
        Task adapter = instance.RequestAdapterAsync();
        PendingResult<int> working = instance.Results.Begin<int>(), lost = instance.Results.Begin<int>(mayNeverCome: true), mapped = instance.Results.Begin<int>();
        device.Resources!.WhenFinished(Submit(device), () => mapped.Set(1));
        int calls = host.Calls;
        instance.Dispose();
        Check.Equal((true, true, true), (adapter.IsCanceled, working.Task.IsCanceled, mapped.Task.IsCanceled), "Whether they are cancelled");
        Check.Equal(0, host.Expected[^1], "Results that are still to come");
        int changes = host.Expected.Count;
        lost.Set(1);

        Task.Run(() => working.Set(5)).Wait();
        CollectGarbage();
        host.Run();
        Check.Equal((calls, changes), (host.Calls, host.Expected.Count), "Calls of the host, and changes in the number of results");
        Check.True(!lost.Task.IsCompleted, "What may never come does not come any more.");
        AssertClean(fake.Devices[0]);

        // Without the host, an answer is there at once.
        Task<GpuAdapter?> none = instance.RequestAdapterAsync();
        Check.True(none.IsCompleted && none.Result is null, "There is no adapter any more.");
        Check.True(used.Result!.RequestDeviceAsync().Exception?.InnerException is InvalidOperationException, "An adapter that gave its device still refuses another one.");
    }

    private static void InstanceEndsDuringCall()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        GpuInstance instance = Open(host, null, fake);
        RunDevice(host, instance);
        bool hasRun = false;
        instance.Results.Add(instance.Dispose);
        instance.Results.Add(() => hasRun = true);
        Task adapter = instance.RequestAdapterAsync();
        host.Run();
        Check.Equal((false, true), (hasRun, adapter.IsCanceled), "Whether the next action has run, and whether the result after it is cancelled");
        AssertClean(fake.Devices[0]);
    }

    private static void GpuResultsComeInOrder()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        var order = new List<string>();
        Submit(device);
        Submit(device);

        // The specification: who asks when all work is done gets answers in the order of asking, and after the maps from before.
        When(2, "map of 2");
        When(2, "done 2");
        When(1, "map of 1");
        When(2, "done 2 again");
        int calls = host.Calls;
        backend.Finish(1);
        host.RunNext();
        Check.Equal(("map of 1", calls + 1), (string.Join(", ", order), host.Calls), "What has come after the first submission, and calls of the host");
        backend.Finish(2);
        host.RunNext();
        Check.Equal(("map of 1, map of 2, done 2, done 2 again", calls + 2), (string.Join(", ", order), host.Calls), "What has come after both, and calls of the host");

        // Nobody waits for what is finished already, but it comes later all the same.
        When(1, "map of 1 again");
        Check.Equal((4, calls + 3), (order.Count, host.Calls), "What has come, and calls of the host");
        host.Run();
        Check.Equal((5, false), (order.Count, device.Resources!.IsWaiting && backend.WaitingThreads > 0), "What has come, and whether a thread is waiting");

        void When(ulong serial, string name)
        {
            PendingResult<string> result = instance.Results.Begin<string>();
            result.Task.ContinueWith(task => order.Add(task.Result), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            device.Resources!.WhenFinished(serial, () => result.Set(name));
        }
    }

    private static void CallDuringCallIsNotLost()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice first = RunDevice(host, instance), second = RunDevice(host, instance);
        Thing thing = Thing.Make(first, "thing");
        Submit(second);

        // The host's call has looked at the first device, and is at the second one, when another thread finds that the first is not needed any more.
        fake.Devices[1].WhenAsked = () =>
        {
            fake.Devices[1].WhenAsked = null;
            Task.Run(() => first.Resources!.Abandon(thing.Entry!)).Wait();
        };
        instance.Results.CallBack();
        int calls = host.Calls;
        host.Run();
        Check.Equal((calls + 1, 1), (host.Calls, fake.Devices[0].Alive), "Calls of the host, and things that are left");
        host.Run();
        Check.Equal(0, fake.Devices[0].Alive, "Things that are left after that call");
        GC.SuppressFinalize(thing);
    }

    private static void EarlierSubmissionsAreNotHeldUp()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        for (int i = 0; i < 3; i++)
            Submit(device);

        bool hasCome = false;
        device.Resources!.WhenFinished(3, static () => { });
        WaitUntil(() => backend.WaitingThreads == 1, "The thread waits.");
        device.Resources!.WhenFinished(2, () => hasCome = true);
        backend.Finish(1);
        backend.Finish(2);
        host.RunNext();
        Check.True(hasCome, "The result for the second submission is there, while the third is still running.");
    }

    private static void ThreadEnds()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        Submit(device);
        Check.True(!device.Resources!.IsWaiting, "Nobody waits for a submission as such.");

        for (ulong serial = 1; serial <= 3; serial++)
        {
            device.Resources!.WhenFinished(serial, static () => { });
            Check.True(device.Resources!.IsWaiting, "A thread waits for the GPU.");
            fake.Devices[0].Finish(serial);
            host.RunNext();
            Submit(device);
            if (serial == 2)
                WaitUntil(() => !device.Resources!.IsWaiting, "The thread has ended.");
        }
    }

    private static void ThreadStaysForNextFrame()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        for (int frame = 0; frame < 20; frame++)
        {
            ulong serial = Submit(device);
            device.Resources!.WhenFinished(serial, static () => { });
            WaitUntil(() => backend.WaitingThreads == 1, "A thread waits for the frame.");
            backend.Finish(serial);
            host.RunNext();
        }

        // On a machine that is very busy, a frame may come too late for the thread. But not every other one.
        Check.True(backend.Waiters.Count < 10, $"There were {backend.Waiters.Count} threads for 20 frames.");
    }

    private static void InstanceEndsWhileWaiting()
    {
        for (int round = 0; round < 300; round++)
        {
            var host = new ManualHost();
            var fake = new FakeBackend(adapters: 1);
            using GpuInstance instance = Open(host, null, fake);
            GpuDevice device = RunDevice(host, instance);
            device.Resources!.WhenFinished(Submit(device), static () => { });

            // At once, while the thread starts, while it waits, or just when the GPU finishes.
            Task? finishing = round % 3 == 0 ? Task.Run(() => fake.Devices[0].Finish(1)) : null;
            Thread.SpinWait(round % 7 * 1000);
            if (round % 2 == 0)
                device.Destroy();
            instance.Dispose();
            finishing?.Wait();
            AssertClean(fake.Devices[0]);
        }
    }

    private static void NoCallIsLost()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];

        // Results that meet in every way: from the GPU, from another thread, and from the page itself.
        for (int round = 0; round < 3000; round++)
        {
            PendingResult<int> mapped = instance.Results.Begin<int>(), compiled = instance.Results.Begin<int>();
            ulong serial = Submit(device);
            device.Resources!.WhenFinished(serial, () => mapped.Set(1));
            Task elsewhere = Task.Run(() =>
            {
                if (serial % 2 == 0)
                    compiled.Set(2);
                backend.Finish(serial);
                if (serial % 2 != 0)
                    compiled.Set(2);
            });
            while (!mapped.Task.IsCompleted || !compiled.Task.IsCompleted)
                host.RunNext();
            elsewhere.Wait();
        }

        Check.Equal(0, host.Expected[^1], "Results that are still to come");
    }

    private static void FinalizersHaveTheHostCall()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        int calls = host.Calls;
        for (int round = 1; round <= 2; round++)
        {
            for (int i = 0; i < 10; i++)
                DropThing(device);
            CollectGarbage();
            Check.Equal((calls + round, 10), (host.Calls, fake.Devices[0].Alive), "Calls of the host, and things that are left before it runs anything");
            host.Run();
            Check.Equal(0, fake.Devices[0].Alive, "Things that are left");
        }

        DropDevice();
        calls = host.Calls;
        CollectGarbage();
        host.Run();
        Check.Equal((calls + 1, true), (host.Calls, fake.Devices[1].IsDisposed), "Calls of the host, and whether the other device has gone back");

        [MethodImpl(MethodImplOptions.NoInlining)]
        void DropDevice() => RunDevice(host, instance);
    }

    private static void IdlePageGivesBack()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var clock = new ManualClock();
        using GpuInstance instance = Open(host, clock, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        int calls = host.Calls;

        // It draws for a while, destroys one thing, drops another one, and never comes by again.
        for (int frame = 0; frame < 100; frame++)
            Submit(device);
        SubmitLast();
        clock.Advance(TimeSpan.FromSeconds(1.9));
        Check.Equal(calls, host.Calls, "Calls of the host at first");

        // The GPU is still busy when somebody looks for the first time.
        clock.Advance(TimeSpan.FromSeconds(0.2));
        host.Run();
        Check.Equal((calls + 1, 2), (host.Calls, backend.Alive), "Calls of the host after two seconds, and things that are left");
        backend.Finish(backend.Submitted);
        clock.Advance(TimeSpan.FromSeconds(2));
        host.Run();
        Check.Equal((calls + 2, "destroyed"), (host.Calls, string.Join(' ', backend.Returned)), "Calls of the host after two more, and what has gone back");
        CollectGarbage();
        host.Run();
        Check.Equal((calls + 3, 0), (host.Calls, backend.Alive), "Calls of the host after a collection, and things that are left");

        // From here on there is nothing to look for.
        clock.Advance(TimeSpan.FromHours(1));
        Check.Equal(calls + 3, host.Calls, "Calls of the host an hour later");

        [MethodImpl(MethodImplOptions.NoInlining)]
        void SubmitLast()
        {
            Thing destroyed = Thing.Make(device, "destroyed");
            Submit(device, destroyed, Thing.Make(device, "dropped"));
            destroyed.Destroy();
        }
    }

    private static void DestroyedDeviceGoesBackByItself()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var clock = new ManualClock();
        using GpuInstance instance = Open(host, clock, fake);
        GpuDevice device = RunDevice(host, instance);
        Submit(device, Thing.Make(device, "thing"));
        device.Destroy();
        host.Run();
        Check.Equal((false, 1), (fake.Devices[0].IsDisposed, fake.Devices[0].Alive), "Whether the device has gone back while the GPU works, and things that are left");
        fake.Devices[0].Finish(1);
        host.RunNext();
        AssertClean(fake.Devices[0]);

        // Nobody looks after it any more.
        int calls = host.Calls;
        clock.Advance(TimeSpan.FromHours(1));
        Check.Equal(calls, host.Calls, "Calls of the host an hour later");
    }

    private static void GpuMayFinishAtAnyMoment()
    {
        // It finishes right when the core asks how far it is, for the first time, for the second time, and so on.
        for (int moment = 1; moment <= 12; moment++)
        {
            var host = new ManualHost();
            var fake = new FakeBackend();
            using GpuInstance instance = Open(host, null, fake);
            GpuDevice device = RunDevice(host, instance);
            FakeDevice backend = fake.Devices[0];
            Thing destroyed = Thing.Make(device, "destroyed"), kept = Thing.Make(device, "kept");
            Submit(device, destroyed, kept);
            int questions = 0;
            backend.WhenAsked = () =>
            {
                if (++questions == moment)
                    backend.Finish(1);
            };
            destroyed.Destroy();
            instance.Sweep();
            device.Destroy();
            instance.Sweep();
            host.Run();
            instance.Dispose();
            Check.Equal("", string.Join(' ', backend.Complaints.Distinct()), $"Complaints of the backend when the GPU finishes at question {moment}");
            AssertClean(backend);
            GC.KeepAlive(kept);
        }
    }

    private static void DroppedDeviceIsWaitedFor()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        bool hasCome = false;
        Drop();
        CollectGarbage();
        host.Run();
        Check.Equal((false, false), (hasCome, fake.Devices[0].IsDisposed), "Whether the result has come while the GPU works, and the device has gone back");

        // It still comes if the page calls something after the GPU has finished, and before the host does.
        fake.Devices[0].Finish(1);
        instance.Sweep();
        host.RunNext();
        Check.Equal((true, true), (hasCome, fake.Devices[0].IsDisposed), "Whether the result has come, and the device has gone back");
        AssertClean(fake.Devices[0]);

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Drop()
        {
            GpuDevice device = RunDevice(host, instance);
            device.Resources!.WhenFinished(Submit(device), () => hasCome = true);
        }
    }

    private static void LoopRunsWhatIsDue()
    {
        var loop = new GpuEventLoop();
        var order = new List<string>();
        loop.RunDue();
        loop.Post(() =>
        {
            order.Add("one");
            loop.Post(() => order.Add("three"));
        });
        loop.Post(() => order.Add("two"));
        loop.RunDue();
        Check.Equal("one two", string.Join(' ', order), "What has run the first time");
        loop.RunDue();
        Check.Equal("one two three", string.Join(' ', order), "What has run the second time");

        using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [new FakeBackend()], Host = loop });
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        Check.Equal((1, false), (loop.ExpectedResults, adapter.IsCompleted), "Results that are sure to come, and whether this one is there");
        loop.RunDue();
        Check.Equal((0, true), (loop.ExpectedResults, adapter.IsCompleted), "Results that are sure to come, and whether this one is there");

        // Whoever waits until there are none left does not wait for an instance that is gone.
        var other = new GpuInstance(new GpuInstanceOptions { Backends = [], Host = loop });
        other.RequestAdapterAsync();
        other.Dispose();
        Check.Equal(0, loop.ExpectedResults, "Results that are sure to come from an instance that is gone");
    }

    private static void LoopKeepsItsThread()
    {
        var loop = new GpuEventLoop();
        int thread = Environment.CurrentManagedThreadId;
        SynchronizationContext? before = SynchronizationContext.Current;
        string where = loop.Run(async () =>
        {
            await Task.Delay(1);
            bool isHere = Environment.CurrentManagedThreadId == thread;
            await Task.Run(static () => Thread.Sleep(1));
            return $"{isHere} {Environment.CurrentManagedThreadId == thread}";
        });
        Check.Equal("True True", where, "Whether it goes on here after each await");
        Check.True(SynchronizationContext.Current == before, "The thread is as it was.");

        // It also ends when the last step is made somewhere else, or not at all.
        Check.Equal(7, loop.Run(static () => Task.Run(static () => 7)), "A result from another thread");
        Check.Equal(8, loop.Run(static () => Task.FromResult(8)), "A result that is there at once");
        Check.Throws<InvalidOperationException>(() => loop.Run(static async () =>
        {
            await Task.Delay(1);
            throw new InvalidOperationException();
        }), "What goes wrong in there");
        Check.True(SynchronizationContext.Current == before, "The thread is as it was.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DropThing(GpuDevice device) => Thing.Make(device);
}
