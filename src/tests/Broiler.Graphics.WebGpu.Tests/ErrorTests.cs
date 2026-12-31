using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuErrorFilter;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What goes wrong on a device and who hears of it, and how a device is lost.</summary>
internal static class ErrorTests
{
    private const string Reset = "The GPU was reset.";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the innermost scope with the right filter takes an error", InnermostScopeTakesError));
        tests.Add(("a scope tells the first of its errors", FirstErrorCounts));
        tests.Add(("there is nothing to pop without a scope", ScopesAreBalanced));
        tests.Add(("there may be very many scopes", ManyScopes));
        tests.Add(("an error that no scope takes is raised, after the call that caused it", UncapturedErrorIsRaised));
        tests.Add(("an error that nobody handles goes to the log", UnhandledErrorIsLogged));
        tests.Add(("an internal error goes to the log in any case, and once", InternalErrorIsLogged));
        tests.Add(("a mistake in a loop does not fill the memory", WaitingErrorsAreLimited));
        tests.Add(("whoever throws while they handle an error does not hold up the next one", FailingHandlerDoesNotHoldUpOthers));
        tests.Add(("a device that is destroyed is lost, once", DestroyedDeviceIsLost));
        tests.Add(("a device that is lost from the beginning says so before it is there", DeviceMayBeLostFromTheBeginning));
        tests.Add(("a lost GPU is found by a submission", () => LossIsFound(static (_, _, device) => Submit(device))));
        tests.Add(("a lost GPU is found when something cannot be created, and that is no error", () => LossIsFound(static (_, backend, device) =>
        {
            backend.Failure = new CreationFailure("It is not there.");
            Thing.Make(device);
        })));
        tests.Add(("a lost GPU is found when somebody waits for it", LossIsFoundByWaiting));
        tests.Add(("a lost GPU is found although the page has stopped", LossIsFoundLater));
        tests.Add(("on a lost device nothing goes wrong any more", LostDeviceHasNoErrors));
        tests.Add(("what goes to a lost device does not reach the backend", LostDeviceTakesNoWork));
        tests.Add(("with a device everything ends that waits for its GPU, and the loss is told first", LossEndsWaiting));
        tests.Add(("errors from before a loss are told before it", ErrorsComeBeforeLoss));
        tests.Add(("a device that was dropped is not lost, and nobody keeps it by waiting for that", DroppedDeviceIsNotLost));
        tests.Add(("nobody waits for the loss of a device, until it is certain", LossIsNotExpected));
        tests.Add(("when the instance ends, nobody waits for a loss any longer", EndOfInstanceCancelsLost));
    }

    private static void InnermostScopeTakesError()
    {
        // All stacks of up to four scopes, with each kind of error. The last scope in the stack is the innermost one.
        GpuErrorFilter[] kinds = Enum.GetValues<GpuErrorFilter>();
        IEnumerable<GpuErrorFilter[]> stacks = [[]];
        for (int depth = 0; depth <= 4; depth++, stacks = stacks.SelectMany(stack => kinds.Select(kind => (GpuErrorFilter[])[.. stack, kind])).ToArray())
        {
            foreach (GpuErrorFilter[] stack in stacks)
            {
                foreach (GpuErrorFilter kind in kinds)
                {
                    var host = new ManualHost();
                    using GpuInstance instance = Open(host);
                    GpuDevice device = RunDevice(host, instance);
                    int raised = 0;
                    device.UncapturedError += (_, _) => raised++;
                    Array.ForEach(stack, device.PushErrorScope);
                    device.Report(kind, "It does not work.");

                    Task<GpuError?>[] popped = [.. stack.Select(_ => device.PopErrorScopeAsync())];
                    host.Run();
                    int expected = Array.LastIndexOf(stack, kind);
                    string what = $"{kind} within {string.Join(' ', stack)}";
                    for (int i = 0; i < stack.Length; i++)
                        Check.Equal(i == expected ? new GpuError(kind, "It does not work.") : null, popped[stack.Length - 1 - i].Result, $"{what}: what scope {i} has");
                    Check.Equal(expected < 0 ? 1 : 0, raised, $"{what}: errors that no scope has");
                }
            }
        }
    }

    private static void FirstErrorCounts()
    {
        using GpuInstance instance = Open(new FakeBackend());
        GpuDevice device = Device(Request(instance));
        string? error = ErrorOf(device, () =>
        {
            Thing stranger = Thing.Make(Device(Request(instance)), "stranger");
            Thing.Make(device, "c", parts: Thing.Make(device, "b", parts: Thing.Make(device, "a", parts: stranger)));
        });
        Check.Equal("The thing \"a\" could not be created. The thing \"stranger\" belongs to another device.", error, "The error that the others follow from");
    }

    private static void ScopesAreBalanced()
    {
        var (instance, device, _) = OpenDevice();
        using (instance)
        {
            Check.Throws<InvalidOperationException>(() => Pop(device), "A pop without any scope");
            for (int i = 0; i < 3; i++)
            {
                device.PushErrorScope(Validation);
                Check.Equal(null, Pop(device), "What a scope has if nothing went wrong");
            }

            device.PushErrorScope(Internal);
            device.PushErrorScope(OutOfMemory);
            Pop(device);
            Pop(device);
            Check.Throws<InvalidOperationException>(() => Pop(device), "One pop too many");
        }
    }

    private static void ManyScopes()
    {
        const int Count = 100_000;
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        device.PushErrorScope(Validation);
        for (int i = 0; i < Count; i++)
            device.PushErrorScope(i % 2 == 0 ? OutOfMemory : Internal);
        device.Report(Validation, "It does not work.");

        Task<GpuError?>[] popped = [.. Enumerable.Range(0, Count + 1).Select(_ => device.PopErrorScopeAsync())];
        host.Run();
        Check.Equal((Count, "It does not work."), (popped.Count(static error => error.Result is null), popped[^1].Result?.Message), "Scopes without an error, and what the outermost one has");
    }

    private static void UncapturedErrorIsRaised()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        var raised = new List<string>();
        device.UncapturedError += (sender, e) =>
        {
            Check.True(sender == device, "It comes from the device.");
            raised.Add(e.Error.Message);

            // One that is caused in here has to wait for the next call. So no page can keep its thread busy in this way.
            if (raised.Count == 2)
                device.Report(Validation, "third");
        };
        device.Report(Validation, "first");
        device.Report(OutOfMemory, "second");
        Check.Equal(0, raised.Count, "Errors that are raised during the call");
        host.Run();
        Check.Equal("first second", string.Join(' ', raised), "Errors that are raised after it");
        host.Run();
        Check.Equal("first second third", string.Join(' ', raised), "Errors that are raised after the next call");
    }

    private static void UnhandledErrorIsLogged()
    {
        var host = new ManualHost();
        var log = new List<string>();
        using GpuInstance instance = Open(host, log: log.Add);
        GpuDevice device = RunDevice(host, instance);
        device.Label = "main";
        device.Report(Validation, "It does not fit.");
        host.Run();
        Check.Equal("Nobody has handled an error on the device \"main\". It does not fit.", string.Join('|', log), "The log when nobody listens");

        bool isHandled = false;
        device.UncapturedError += (_, e) => e.Handled = isHandled;
        device.Report(OutOfMemory, "It is too large.");
        host.Run();
        Check.Equal("Nobody has handled an error on the device \"main\". It is too large.", string.Join('|', log.Skip(1)), "The log when nobody handles it");

        isHandled = true;
        device.Report(Validation, "It does not fit.");
        Check.Equal("It does not fit.", ErrorIn(host, device, () => device.Report(Validation, "It does not fit.")), "What a scope has");
        Check.Equal(2, log.Count, "Notes in the log after an error that somebody handles, and one that a scope takes");
    }

    private static void InternalErrorIsLogged()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var log = new List<string>();
        using GpuInstance instance = Open(host, null, fake, log.Add);
        GpuDevice device = RunDevice(host, instance);
        fake.Devices[0].Failure = new CreationFailure("The driver refused it.");
        const string Message = "The thing \"a\" could not be created. The driver refused it.";
        Check.Equal(Message, ErrorIn(host, device, () => Thing.Make(device, "a"), Internal), "What a scope has");
        Check.Equal($"There is an internal error on the device without a label. {Message}", string.Join('|', log), "The log");

        // Whether somebody handles it or not makes no difference.
        Thing.Make(device);
        host.Run();
        device.UncapturedError += static (_, e) => e.Handled = true;
        Thing.Make(device);
        host.Run();
        Check.Equal(3, log.Count, "Notes in the log after three errors");
    }

    private static void WaitingErrorsAreLimited()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        int raised = 0;
        device.UncapturedError += (_, _) => raised++;
        for (int round = 1; round <= 2; round++)
        {
            for (int i = 0; i < 10_000; i++)
                device.Report(Validation, "It does not fit.");
            host.Run();
            Check.Equal(round * 100, raised, "Errors that were raised");
        }

        // Scopes take them all the same.
        for (int i = 0; i < 101; i++)
            device.Report(Validation, "It does not fit.");
        Check.Equal("And this?", ErrorIn(host, device, () => device.Report(Validation, "And this?")), "What a scope has");
    }

    private static void FailingHandlerDoesNotHoldUpOthers()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        int raised = 0;
        device.UncapturedError += (_, _) =>
        {
            if (++raised == 1)
                throw new TimeZoneNotFoundException();
        };
        device.Report(Validation, "first");
        device.Report(Validation, "second");
        Check.Throws<TimeZoneNotFoundException>(host.Run, "What the host gets to see");
        host.Run();
        Check.Equal(2, raised, "Errors that were raised");
    }

    private static void DestroyedDeviceIsLost()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var log = new List<string>();
        using GpuInstance instance = Open(host, null, fake, log.Add);
        GpuDevice device = RunDevice(host, instance);
        Submit(device);
        Task<GpuDeviceLostInfo> lost = device.Lost;
        device.Destroy();
        device.Destroy();
        fake.Devices[0].Lose(Reset);
        Check.Equal((false, false), (device.IsValid, lost.IsCompleted), "Whether it can be used, and whether that is told during the call");
        host.Run();
        Check.Equal(new GpuDeviceLostInfo(GpuDeviceLostReason.Destroyed, "The application destroyed the device."), lost.Result, "How it was lost");
        Check.True(lost == device.Lost, "It is the same task all the time.");

        // Doing it again changes nothing.
        (int calls, int changes) = (host.Calls, host.Expected.Count);
        device.Destroy();
        Check.Equal((calls, changes), (host.Calls, host.Expected.Count), "Calls of the host, and changes in the number of results");
        Check.Equal(0, log.Count, "Notes in the log, because the application knows what it does");
        AssertClean(fake.Devices[0]);
    }

    private static void DeviceMayBeLostFromTheBeginning()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var log = new List<string>();
        using GpuInstance instance = Open(host, null, fake, log.Add);
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        host.Run();
        fake.IsUnplugged = true;
        bool? isKnown = null;
        Task<GpuDevice> device = GetDevice();
        host.Run();
        Check.Equal(new GpuDeviceLostInfo(GpuDeviceLostReason.Unknown, "The adapter could not give a device."), device.Result.Lost.Result, "How it was lost");
        Check.Equal((true, "The device \"gone\" is lost from the beginning. The adapter could not give a device."), (isKnown, string.Join('|', log)), "Whether that was known when it came, and the log");

        async Task<GpuDevice> GetDevice()
        {
            GpuDevice device = await adapter.Result!.RequestDeviceAsync(new GpuDeviceDescriptor { Label = "gone" });
            isKnown = device.Lost.IsCompleted;
            return device;
        }
    }

    /// <summary>Loses the GPU, has something done that finds out, and looks at what becomes of the device.</summary>
    private static void LossIsFound(Action<ManualHost, FakeDevice, GpuDevice> find)
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        var log = new List<string>();
        using GpuInstance instance = Open(host, null, fake, log.Add);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        Thing used = Thing.Make(device, "used"), idle = Thing.Make(device, "idle");
        Submit(device, used);
        int errors = 0;
        device.UncapturedError += (_, _) => errors++;
        backend.Lose(Reset);
        Check.True(device.IsValid, "Nobody has noticed yet.");
        find(host, backend, device);
        host.Run();
        Check.Equal(new GpuDeviceLostInfo(GpuDeviceLostReason.Unknown, Reset), device.Lost.Result, "How it was lost");
        Check.Equal((false, 0, "The device without a label is lost. The GPU was reset."), (device.IsValid, errors, string.Join('|', log)), "Whether it can be used, errors, and the log");
        AssertClean(backend);

        // Its owner may destroy it all the same, and another one is not concerned.
        device.Destroy();
        used.Destroy();
        host.Run();
        Check.True(RunDevice(host, instance).IsValid, "A new adapter gives a new device.");
        GC.KeepAlive(idle);
    }

    private static void LossIsFoundByWaiting() => LossIsFound(static (host, backend, device) =>
    {
        // This is found by the thread of the page itself, because all that the GPU was to do counts as finished.
        device.Resources!.WhenFinished(1, static () => { });
        Check.Equal(0, backend.WaitingThreads, "Threads that wait for a GPU that is lost");
    });

    private static void LossIsFoundLater()
    {
        // The page has stopped, or it waits for a result. It has the loss in both cases, without a call of its own.
        foreach (bool isWaiting in new[] { false, true })
        {
            var host = new ManualHost();
            var fake = new FakeBackend();
            var clock = new ManualClock();
            using GpuInstance instance = Open(host, clock, fake);
            GpuDevice device = RunDevice(host, instance);
            Submit(device);
            if (isWaiting)
            {
                device.Resources!.WhenFinished(1, static () => { });
                WaitUntil(() => fake.Devices[0].WaitingThreads == 1, "A thread waits for the GPU.");
            }

            fake.Devices[0].Lose(Reset);
            if (!isWaiting)
                clock.Advance(TimeSpan.FromSeconds(2));
            host.RunNext();
            Check.Equal(Reset, device.Lost.Result.Message, "How it was lost");
            AssertClean(fake.Devices[0]);
        }
    }

    private static void LostDeviceHasNoErrors()
    {
        var host = new ManualHost();
        var log = new List<string>();
        using GpuInstance instance = Open(host, log: log.Add);
        GpuDevice device = RunDevice(host, instance), other = RunDevice(host, instance);
        int errors = 0;
        device.UncapturedError += (_, _) => errors++;
        device.PushErrorScope(Validation);
        device.Report(Validation, "It does not fit.");
        device.Destroy();

        // Neither the error from before nor the number of scopes can be seen any more.
        Task<GpuError?>[] popped = [.. Enumerable.Range(0, 3).Select(_ => device.PopErrorScopeAsync())];
        device.PushErrorScope(Validation);
        Thing thing = Thing.Make(device, parts: Thing.Make(other));
        device.Report(Internal, "The driver refused it.");
        Check.True(!thing.IsValid && !Thing.Make(device).IsValid, "Nothing is made on it, right or wrong.");
        host.Run();
        Check.True(popped.All(static error => error.IsCompletedSuccessfully && error.Result is null), "No scope has an error.");
        Check.Equal((0, 0), (errors, log.Count), "Errors that were raised, and notes in the log");
    }

    private static void LostDeviceTakesNoWork()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            stream.ClearBuffer(Thing.Make(device), 0, 4);
            device.Destroy();
            device.Queue.Submit(stream);
            Check.Equal(0ul, backend.Submitted, "Submissions that reached the backend");
            Check.Equal((0, true), (stream.Objects.Length, device.Resources.Streams.Rent() == stream), "What the stream still names, and whether it can be used again");
        }

        AssertClean(backend);
    }

    private static void LossEndsWaiting()
    {
        // Whether the application destroys it or the GPU is lost, it is the same.
        foreach (bool isDestroyed in new[] { true, false })
        {
            var host = new ManualHost();
            var fake = new FakeBackend();
            using GpuInstance instance = Open(host, null, fake);
            GpuDevice device = RunDevice(host, instance);
            var order = new List<string>();
            Note(device.Lost, "lost");
            for (ulong serial = 1; serial <= 3; serial++)
            {
                PendingResult<int> result = instance.Results.Begin<int>();
                Note(result.Task, $"{serial}");
                Submit(device);
                device.Resources!.WhenFinished(serial, () => result.Set(device.IsValid ? 1 : 0));
            }

            if (isDestroyed)
                device.Destroy();
            else
                fake.Devices[0].Lose(Reset);
            host.RunNext();
            Check.Equal("lost 0, 1 0, 2 0, 3 0", string.Join(", ", order), "What has come, and whether the device was usable by then");
            Check.Equal(0, host.Expected[^1], "Results that are still to come");

            // It is the same for whoever begins to wait now.
            PendingResult<int> late = instance.Results.Begin<int>();
            Note(late.Task, "late");
            device.Resources!.WhenFinished(3, () => late.Set(0));
            while (!late.Task.IsCompleted)
                host.RunNext();
            Check.Equal("late 0", order[^1], "What has come last");

            // The GPU of a device that was destroyed still has to finish.
            Check.Equal(!isDestroyed, fake.Devices[0].IsDisposed, "Whether the device has gone back");
            if (isDestroyed)
            {
                fake.Devices[0].Finish(3);
                host.RunNext();
            }

            AssertClean(fake.Devices[0]);

            void Note(Task task, string name) =>
                task.ContinueWith(task => order.Add($"{name} {(task as Task<int>)?.Result ?? (device.IsValid ? 1 : 0)}"), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static void ErrorsComeBeforeLoss()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        var order = new List<string>();
        device.UncapturedError += (_, e) => order.Add(e.Error.Message);
        device.Lost.ContinueWith(_ => order.Add("lost"), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        device.Report(Validation, "error");
        device.Destroy();
        host.Run();
        Check.Equal("error lost", string.Join(' ', order), "What has come");
    }

    private static void DroppedDeviceIsNotLost()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        bool hasCome = false;
        Task<GpuDeviceLostInfo> lost = DropButKeepLost();
        DropAndWaitForLoss();
        CollectGarbage();
        host.Run();
        Check.Equal((true, true), (fake.Devices[0].IsDisposed, fake.Devices[1].IsDisposed), "Whether the backend has the devices back");
        Check.Equal((false, false), (lost.IsCompleted, hasCome), "Whether anybody was told that they are lost");

        [MethodImpl(MethodImplOptions.NoInlining)]
        Task<GpuDeviceLostInfo> DropButKeepLost() => RunDevice(host, instance).Lost;

        [MethodImpl(MethodImplOptions.NoInlining)]
        void DropAndWaitForLoss()
        {
            GpuDevice device = RunDevice(host, instance);
            device.Lost.ContinueWith(_ => hasCome = device.Label.Length == 0, TaskScheduler.Default);
        }
    }

    private static void LossIsNotExpected()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        int changes = host.Expected.Count;
        _ = device.Lost;
        Check.Equal((changes, 0), (host.Expected.Count, host.Expected[^1]), "Changes in the number of results, and results that are to come");
        device.Destroy();
        Check.Equal(1, host.Expected[^1], "Results that are to come now");
        host.Run();
        Check.Equal((changes + 2, 0), (host.Expected.Count, host.Expected[^1]), "Changes in the number of results, and results that are to come");
    }

    private static void EndOfInstanceCancelsLost()
    {
        var host = new ManualHost();
        var log = new List<string>();
        GpuInstance instance = Open(host, log: log.Add);
        GpuDevice alive = RunDevice(host, instance), destroyed = RunDevice(host, instance), told = RunDevice(host, instance);
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        told.Destroy();
        host.Run();

        // The instance has forgotten this one by the time it ends, but nobody has been told yet.
        destroyed.Destroy();
        instance.Sweep();
        instance.Dispose();
        Check.Equal((true, true, true), (alive.Lost.IsCanceled, destroyed.Lost.IsCanceled, told.Lost.IsCompletedSuccessfully), "Whether it is cancelled for two of them, and was told for the third");
        Check.Equal(0, host.Expected[^1], "Results that are still to come");

        // A device that comes too late is lost at once, and nobody is called for it.
        Task<GpuDevice> late = adapter.Result!.RequestDeviceAsync();
        Check.True(late.IsCompleted && late.Result.Lost.IsCompletedSuccessfully && !late.Result.IsValid, "The late one is lost.");
        alive.Destroy();
        Check.Equal(0, log.Count, "Notes in the log");
    }

    private static GpuError? Pop(GpuDevice device) => Loop.Run(device.PopErrorScopeAsync);

    private static string? ErrorIn(ManualHost host, GpuDevice device, Action action, GpuErrorFilter filter = Validation)
    {
        device.PushErrorScope(filter);
        action();
        Task<GpuError?> error = device.PopErrorScopeAsync();
        host.Run();
        return error.Result?.Message;
    }
}
