using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuBufferUsage;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Buffers: how they are created, and the states of mapping them.</summary>
internal static class BufferTests
{
    private const string Reset = "The GPU was reset.";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a buffer is what was asked for, and the backend gives a little more where it has to", BufferIsAsDescribed));
        tests.Add(("a buffer has at least one usage, and one that can be mapped has only the copy for that", UsagesGoTogether));
        tests.Add(("a buffer goes up to the limit of its device", SizeIsLimited));
        tests.Add(("a buffer that is mapped at creation needs a size for that, and memory", MappedAtCreationMayThrow));
        tests.Add(("every call does what it should in every state", EveryCallInEveryState));
        tests.Add(("a map needs the usage for it", MapsNeedTheirUsage));
        tests.Add(("a map covers what lies in the buffer, from a multiple of 8 on, with a multiple of 4", MapsCoverTheBuffer));
        tests.Add(("a mapped range lies in what is mapped, under the same rules", RangesLieInTheMap));
        tests.Add(("mapped ranges do not overlap, and an empty one only within another", RangesDoNotOverlap));
        tests.Add(("what is wrong with a call is told, with the name of the buffer", ProblemsAreTold));
        tests.Add(("what is written while a buffer is mapped is in it afterwards, and nothing else changes", WrittenBytesArrive));
        tests.Add(("what was never written reads as zero", UnwrittenBytesAreZero));
        tests.Add(("what is written into a range for reading is lost, and so is what comes after the end", OtherWritesAreLost));
        tests.Add(("a map waits for what uses the buffer, and for nothing else", MapWaitsForItsBuffer));
        tests.Add(("a map reads what the GPU has written", MapReadsWhatTheGpuWrote));
        tests.Add(("a buffer that the CPU cannot reach is filled by the GPU", GpuFillsOtherBuffers));
        tests.Add(("the test backend notices what no backend could do with a buffer", TestBackendNoticesMistakes));
        tests.Add(("without memory for that, the device has an error, and the buffer stays as it is", FillingMayFail));
        tests.Add(("a map that is too large for .NET fails, and the buffer can be used", MapMayBeTooLarge));
        tests.Add(("a lost GPU ends the maps that wait, and leaves the others", LossLeavesMappedBuffers));
        tests.Add(("a mapped buffer that was dropped goes back", DroppedMappedBufferGoesBack));
        tests.Add(("whatever is done with a buffer, it has the bytes that the specification says", BuffersAreAsInTheModel));
        tests.Add(("written bytes are counted right, in any order", WrittenBytesAreCounted));
    }

    private static void BufferIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach ((ulong size, ulong allocated) in new[] { (0ul, 4ul), (1ul, 4ul), (4ul, 4ul), (5ul, 8ul), (4096ul, 4096ul) })
            {
                GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Label = "vertices", Size = size, Usage = Vertex | CopyDst });
                Check.True(buffer.IsValid && buffer.Device == device, "It is valid, and belongs to its device.");
                Check.Equal((size, Vertex | CopyDst, "vertices", GpuBufferMapState.Unmapped), (buffer.Size, buffer.Usage, buffer.Label, buffer.MapState), "The buffer");
                Check.Equal((new BufferPlan(allocated, Vertex | CopyDst), "vertices"), ((BufferPlan, string))backend.Asked[^1], "What the backend was asked for");
            }

            Check.Throws<ArgumentNullException>(() => device.CreateBuffer(null!), "No descriptor");
        }

        AssertClean(backend);
    }

    private static void UsagesGoTogether()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // All combinations of usages, and a few with a bit that is none.
            const uint All = 0x3FF, Bogus = 0x400;
            for (uint bits = 0; bits <= (All | Bogus); bits += bits < All ? 1u : 37u)
            {
                var usage = (GpuBufferUsage)bits;
                bool isRight = bits is > 0 and <= All
                    && (!usage.HasFlag(MapRead) || usage is MapRead or (MapRead | CopyDst))
                    && (!usage.HasFlag(MapWrite) || usage is MapWrite or (MapWrite | CopySrc));
                foreach (bool isMapped in new[] { false, true })
                {
                    GpuBuffer? buffer = null;
                    string? error = ErrorOf(device, () => buffer = device.CreateBuffer(new GpuBufferDescriptor { Size = 8, Usage = usage, MappedAtCreation = isMapped }));
                    Check.Equal((isRight, isRight), (error is null, buffer!.IsValid), $"Whether {usage} is right, and whether such a buffer is valid");
                    Check.Equal((usage, isMapped ? GpuBufferMapState.Mapped : GpuBufferMapState.Unmapped), (buffer.Usage, buffer.MapState), $"A buffer with {usage}");
                    buffer.Destroy();
                }
            }
        }

        AssertClean(backend);
    }

    private static void SizeIsLimited()
    {
        using GpuInstance instance = Open(new FakeBackend { Limits = new GpuSupportedLimits { MaxBufferSize = 1ul << 40 } });
        GpuDevice device = Device(Request(instance)), large = Device(Request(instance), new GpuDeviceDescriptor { RequiredLimits = new() { MaxBufferSize = 1ul << 40 } });
        foreach ((GpuDevice Device, ulong Limit) item in new[] { (device, 1ul << 28), (large, 1ul << 40) })
        {
            foreach ((ulong Size, bool IsRight) variant in new[] { (item.Limit - 1, true), (item.Limit, true), (item.Limit + 1, false), (ulong.MaxValue, false) })
                Check.Equal(variant.IsRight, ErrorOf(item.Device, () => Create(item.Device, variant.Size, CopySrc)) is null, $"Whether {variant.Size} bytes are allowed when the limit is {item.Limit}");
        }
    }

    private static void MappedAtCreationMayThrow()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // Nothing else happens then: there is no error of the device, although this usage is wrong as well.
            Check.Equal(null, ErrorOf(device, () =>
            {
                foreach (ulong size in new ulong[] { 1, 2, 6, 4097 })
                    Check.Throws<ArgumentOutOfRangeException>(() => Create(device, size, None, isMapped: true), $"{size} bytes, mapped at creation");
                foreach (ulong size in new[] { (ulong)Array.MaxLength + 1 & ~3ul, (1ul << 53) - 8, ulong.MaxValue - 3 })
                    Check.Throws<OutOfMemoryException>(() => Create(device, size, None, isMapped: true), $"{size} bytes, mapped at creation");
            }), "What is wrong with that");
            Check.Equal(0, backend.Asked.Count, "What the backend was asked for");

            // A size that is only wrong is no reason to throw, because an application cannot know that yet.
            GpuBuffer? buffer = null;
            Check.True(ErrorOf(device, () => buffer = Create(device, (1 << 28) + 4, CopySrc, isMapped: true)) is not null, "It is too large.");
            Check.Equal((false, (1 << 28) + 4), (buffer!.IsValid, buffer.GetMappedRange().Length), "Whether it is valid, and how much of it is mapped");
        }

        AssertClean(backend);
    }

    /// <summary>What each call does in each state. This is written down from the specification, and not from what the code does.</summary>
    /// <remarks>
    /// First what the call says: it gives a range, throws, or refuses a map at once. A star stands for an error of the device. Then the state right
    /// after the call: Unmapped, Pending or Mapped, with a plus if the queue may use the buffer. Last, what comes of the map that is on its way
    /// then, whichever call began it.
    /// </remarks>
    private const string Table = """
        state                              | MapAsync              | GetMappedRange      | Unmap        | Destroy     | device.Destroy
        new                                | P, mapped             | throws U+           | U+           | U           | U
        waiting for the GPU                | refuses* P, mapped    | throws P, mapped    | U+, aborted  | U, aborted  | U, aborted
        waiting to be refused              | refuses* P+, refused  | throws P+, refused  | U+, aborted  | U, aborted  | U, aborted
        mapped                             | refuses* M            | gives M             | U+           | U           | U
        mapped at creation                 | refuses* M            | gives M             | U+           | U           | U
        unmapped                           | P, mapped             | throws U+           | U+           | U           | U
        unmapped while waiting             | P, mapped             | throws U+           | U+           | U           | U
        refused                            | P, mapped             | throws U+           | U+           | U           | U
        destroyed                          | * P, refused          | throws U            | U            | U           | U
        destroyed while mapped             | * P, refused          | throws U            | U            | U           | U
        invalid                            | * P, refused          | throws U            | U            | U           | U
        invalid, mapped at creation        | refuses* M            | gives M             | U            | U           | U
        on a destroyed device              | P, aborted            | throws U            | U            | U           | U
        mapped, then the device destroyed  | P, aborted            | throws U            | U            | U           | U
        mapped at creation on that device  | refuses M             | gives M             | U            | U           | U
        mapped, then the GPU lost          | refuses M             | gives M             | U            | U           | U
        """;

    private static void EveryCallInEveryState()
    {
        string[][] rows = [.. Table.Split('\n').Select(static line => line.Split('|').Select(static cell => cell.Trim()).ToArray())];
        foreach (string[] row in rows.Skip(1))
        {
            for (int column = 1; column < row.Length; column++)
                Check.Equal(row[column], Try(row[0], rows[0][column]), $"{rows[0][column]} on a buffer that is {row[0]}");
        }
    }

    /// <summary>Brings a buffer into a state, makes a call, and says what happens, in the words of the table.</summary>
    private static string Try(string state, string call)
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        if (state.EndsWith("on that device") || state == "on a destroyed device" && call == "")
            device.Destroy();
        GpuBuffer buffer = Create(device, 16, state.StartsWith("invalid") ? None : MapWrite | CopySrc, isMapped: state.Contains("mapped at creation"));
        Task? map = null;
        switch (state)
        {
            case "waiting for the GPU":
                Use(device, buffer);
                map = buffer.MapAsync(GpuMapMode.Write);
                break;
            case "waiting to be refused":
                map = buffer.MapAsync(GpuMapMode.Read);
                break;
            case "refused":
                buffer.MapAsync(GpuMapMode.Read);
                host.Run();
                break;
            case "mapped" or "unmapped" or "destroyed while mapped" or "mapped, then the device destroyed" or "mapped, then the GPU lost":
                buffer.MapAsync(GpuMapMode.Write);
                host.Run();
                break;
            case "unmapped while waiting":
                Use(device, buffer);
                buffer.MapAsync(GpuMapMode.Write);
                buffer.Unmap();
                host.Run();
                break;
        }

        if (state == "unmapped")
            buffer.Unmap();
        if (state.StartsWith("destroyed"))
            buffer.Destroy();
        if (state is "on a destroyed device" or "mapped, then the device destroyed")
            device.Destroy();
        if (state == "mapped, then the GPU lost")
        {
            backend.Lose(Reset);
            instance.Results.CallBack();
            host.Run();
            Check.True(!device.IsValid, "The device is lost.");
        }

        // Now the call, and what the device has to say about it.
        device.PushErrorScope(GpuErrorFilter.Validation);
        string says = "";
        try
        {
            switch (call)
            {
                case "MapAsync":
                    Task task = buffer.MapAsync(GpuMapMode.Write);
                    says = task.IsCompleted ? task.Exception?.InnerException is InvalidOperationException ? "refuses" : "?" : "";
                    map = task.IsCompleted ? map : task;
                    break;
                case "GetMappedRange":
                    says = buffer.GetMappedRange().Length == 16 ? "gives" : "?";
                    break;
                case "Unmap":
                    buffer.Unmap();
                    break;
                case "Destroy":
                    buffer.Destroy();
                    break;
                case "device.Destroy":
                    device.Destroy();
                    break;
            }
        }
        catch (InvalidOperationException)
        {
            says = "throws";
        }

        Task<GpuError?> error = device.PopErrorScopeAsync();
        GpuBufferMapState after = buffer.MapState;
        string text = $"{after.ToString()[..1]}{(IsAvailable(buffer) ? "+" : "")}";
        Check.True(map is not { IsCompleted: true }, "What is on its way comes later.");

        // And what comes of the map that is on its way. If it has ended, nobody waits for the GPU any more.
        host.Run();
        bool hasEnded = map is { IsCanceled: true };
        backend.Finish(backend.Submitted);
        while (host.Expected[^1] > 0)
            host.RunNext();
        string? outcome = map switch
        {
            null => null,
            { IsCompletedSuccessfully: true } => "mapped",
            { IsCanceled: true } => hasEnded ? "aborted" : "aborted too late",
            { Exception.InnerException: InvalidOperationException } => "refused",
            _ => "?",
        };
        GpuBufferMapState end = outcome switch { null => after, "mapped" => GpuBufferMapState.Mapped, _ => GpuBufferMapState.Unmapped };
        Check.Equal(end, buffer.MapState, $"The state in the end, after {call} on a buffer that is {state}");
        says += error.Result is null ? "" : "*";
        instance.Dispose();
        AssertClean(backend);
        return $"{(says.Length > 0 ? $"{says} " : "")}{text}{(outcome is null ? "" : $", {outcome}")}";
    }

    private static void MapsNeedTheirUsage()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        device.UncapturedError += static (_, e) => e.Handled = true;
        foreach (GpuBufferUsage usage in Enum.GetValues<GpuBufferUsage>().Append(MapRead | CopyDst).Append(MapWrite | CopySrc))
        {
            foreach (GpuMapMode mode in new[] { GpuMapMode.None, GpuMapMode.Read, GpuMapMode.Write, GpuMapMode.Read | GpuMapMode.Write, (GpuMapMode)4 })
            {
                Task map = Create(device, 8, usage).MapAsync(mode);
                host.Run();
                bool isRight = (mode == GpuMapMode.Read && usage.HasFlag(MapRead)) || (mode == GpuMapMode.Write && usage.HasFlag(MapWrite));
                Check.Equal((isRight, !isRight), (map.IsCompletedSuccessfully, map.Exception?.InnerException is InvalidOperationException), $"Whether a buffer with {usage} can be mapped for {mode}, and whether it is refused");
            }
        }
    }

    private static void MapsCoverTheBuffer()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        device.UncapturedError += static (_, e) => e.Handled = true;
        foreach (ulong length in new ulong[] { 0, 16, 18, 24 })
        {
            foreach ((ulong offset, ulong? size) in Ranges(length))
            {
                GpuBuffer buffer = Create(device, length, MapRead);
                Task map = buffer.MapAsync(GpuMapMode.Read, offset, size);
                host.Run();
                ulong end = offset + (size ?? (length > offset ? length - offset : 0));
                bool isRight = offset % 8 == 0 && (end - offset) % 4 == 0 && end <= length;
                Check.Equal(isRight, map.IsCompletedSuccessfully, $"Whether {size?.ToString() ?? "all"} from {offset} on can be mapped, of {length}");
                if (isRight)
                    Check.Equal((int)(end - offset), buffer.GetMappedRange(offset, end - offset).Length, "How much is mapped");
            }
        }

        // Sums that go beyond all numbers are no way around this.
        Task[] maps = [Create(device, 16, MapRead).MapAsync(GpuMapMode.Read, 8, ulong.MaxValue - 3), Create(device, 16, MapRead).MapAsync(GpuMapMode.Read, ulong.MaxValue - 7, 16)];
        host.Run();
        Check.True(maps.All(static map => map.Exception?.InnerException is InvalidOperationException), "Both are refused.");
    }

    private static void RangesLieInTheMap()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        const ulong Length = 24;
        foreach ((ulong start, ulong end) in new[] { (0ul, 24ul), (0ul, 16ul), (8ul, 24ul), (8ul, 16ul), (8ul, 8ul) })
        {
            GpuBuffer buffer = Create(device, Length, MapWrite);
            foreach ((ulong offset, ulong? size) in Ranges(Length))
            {
                buffer.MapAsync(GpuMapMode.Write, start, end - start);
                host.Run();

                // Without a size, it goes up to the end of the buffer, and not of what is mapped.
                ulong last = offset + (size ?? (Length > offset ? Length - offset : 0));
                bool isRight = offset % 8 == 0 && (last - offset) % 4 == 0 && offset >= start && last <= end;
                bool isGiven = true;
                try
                {
                    Check.Equal((int)(last - offset), buffer.GetMappedRange(offset, size).Length, "How much is given");
                }
                catch (InvalidOperationException)
                {
                    isGiven = false;
                }

                Check.Equal(isRight, isGiven, $"Whether {size?.ToString() ?? "all"} from {offset} on is given when {start} to {end} is mapped");
                buffer.Unmap();
            }

            buffer.MapAsync(GpuMapMode.Write, start, end - start);
            host.Run();
            Check.Throws<InvalidOperationException>(() => buffer.GetMappedRange(8, ulong.MaxValue - 3), "A range that goes beyond all numbers");
            Check.Throws<InvalidOperationException>(() => buffer.GetMappedRange(ulong.MaxValue - 7, 8), "A range that begins at the end of all numbers");
        }
    }

    private static void RangesDoNotOverlap()
    {
        var (instance, device, _) = OpenDevice();
        using (instance)
        {
            // All ways to ask for three ranges, one after the other. The comparison is the one of the official suite.
            (ulong Start, ulong End)[] all = [.. from start in new ulong[] { 0, 8, 16, 24 } from length in new ulong[] { 0, 4, 8, 12, 24 } where start + length <= 32 select (start, start + length)];
            foreach ((ulong, ulong) first in all)
            {
                foreach ((ulong, ulong) second in all)
                {
                    foreach ((ulong, ulong) third in all)
                    {
                        GpuBuffer buffer = Create(device, 32, CopySrc, isMapped: true);
                        var given = new List<(ulong Start, ulong End)>();
                        foreach ((ulong start, ulong end) in new[] { first, second, third })
                        {
                            bool isFree = given.TrueForAll(other => start >= other.End || other.Start >= end);
                            bool isGiven = true;
                            try
                            {
                                buffer.GetMappedRange(start, end - start);
                            }
                            catch (InvalidOperationException)
                            {
                                isGiven = false;
                            }

                            Check.Equal(isFree, isGiven, $"Whether {start} to {end} is given after {string.Join(' ', given)}");
                            if (isGiven)
                                given.Add((start, end));
                        }

                        buffer.Destroy();
                    }
                }
            }
        }
    }

    private static void ProblemsAreTold()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Label = "b", Size = 16, Usage = MapWrite | CopySrc });

        AssertError("The buffer \"b\" could not be created. It has no usage.", () => Make(16, None));
        AssertError("The buffer \"b\" could not be created. Its usage has bits that stand for nothing: 0xc00.", () => Make(16, CopySrc | (GpuBufferUsage)0xC00));
        AssertError("The buffer \"b\" could not be created. With MapRead, it may have no other usage than CopyDst. It has MapRead, CopySrc.", () => Make(16, MapRead | CopySrc));
        AssertError("The buffer \"b\" could not be created. With MapWrite, it may have no other usage than CopySrc. It has MapWrite, Uniform.", () => Make(16, MapWrite | Uniform));
        AssertError("The buffer \"b\" could not be created. Its size is 268435457, and maxBufferSize is 268435456.", () => Make((1 << 28) + 1, CopySrc));

        // The error of the device and what the task has say the same.
        AssertRefused("The buffer \"b\" could not be mapped. It has no MapRead among its usages.", GpuMapMode.Read, 0, 16);
        AssertRefused("The buffer \"b\" could not be mapped. It has to be mapped either for Read or for Write, and not for None.", GpuMapMode.None, 0, 16);
        AssertRefused("The buffer \"b\" could not be mapped. It has to be mapped either for Read or for Write, and not for Read, Write.", GpuMapMode.Read | GpuMapMode.Write, 0, 16);
        AssertRefused("The buffer \"b\" could not be mapped. The offset has to be a multiple of 8, and it is 4.", GpuMapMode.Write, 4, 4);
        AssertRefused("The buffer \"b\" could not be mapped. The size has to be a multiple of 4, and it is 2.", GpuMapMode.Write, 0, 2);
        AssertRefused("The buffer \"b\" could not be mapped. It has 16 bytes, which does not include 12 from 8 on.", GpuMapMode.Write, 8, 12);
        AssertThrows("The buffer \"b\" cannot give out a mapped range. It is not mapped.", 0, 16);
        buffer.MapAsync(GpuMapMode.Write, 8);
        AssertRefused("The buffer \"b\" could not be mapped. It is mapped already, or about to be.", GpuMapMode.Write, 0, 16);
        AssertThrows("The buffer \"b\" cannot give out a mapped range. The offset has to be a multiple of 8, and it is 12.", 12, 4);
        AssertThrows("The buffer \"b\" cannot give out a mapped range. The size has to be a multiple of 4, and it is 3.", 8, 3);
        AssertThrows("The buffer \"b\" cannot give out a mapped range. It is mapped from 8 to 16, which does not include 16 bytes from 0 on.", 0, 16);
        buffer.GetMappedRange(8, 4);
        AssertThrows("The buffer \"b\" cannot give out a mapped range. The 8 bytes from 8 on overlap a range that was given out before.", 8, 8);
        buffer.Destroy();
        AssertRefused("The buffer \"b\" could not be mapped. It was destroyed.", GpuMapMode.Write, 0, 16);
        buffer = Make(16, None);
        AssertRefused("The buffer \"b\" could not be mapped. The buffer \"b\" is invalid.", GpuMapMode.Write, 0, 16);

        GpuBuffer Make(ulong size, GpuBufferUsage usage) => device.CreateBuffer(new GpuBufferDescriptor { Label = "b", Size = size, Usage = usage });

        void AssertError(string expected, Action action)
        {
            device.PushErrorScope(GpuErrorFilter.Validation);
            action();
            Task<GpuError?> error = device.PopErrorScopeAsync();
            host.Run();
            Check.Equal(expected, error.Result?.Message, "What is wrong");
        }

        void AssertRefused(string expected, GpuMapMode mode, ulong offset, ulong size)
        {
            Task map = Task.CompletedTask;
            AssertError(expected, () => map = buffer.MapAsync(mode, offset, size));
            Check.Equal(expected, map.Exception?.InnerException?.Message, "Why it was refused");
        }

        void AssertThrows(string expected, ulong offset, ulong size)
        {
            string? message = null;
            try
            {
                buffer.GetMappedRange(offset, size);
            }
            catch (InvalidOperationException exception)
            {
                message = exception.Message;
            }

            Check.Equal(expected, message, "Why there is no range");
        }
    }

    private static void WrittenBytesArrive()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        GpuBuffer buffer = Create(device, 32, MapWrite | CopySrc);
        Map(GpuMapMode.Write);
        Fill(buffer.GetMappedRange(8, 8), 1);
        Fill(buffer.GetMappedRange(24, 4), 9);
        buffer.Unmap();
        Check.Equal("EE EE EE EE EE EE EE EE 01 02 03 04 05 06 07 08 EE EE EE EE EE EE EE EE 09 0A 0B 0C EE EE EE EE", Show(Memory(buffer)), "What the backend has");

        // Mapping another part later changes only what is asked for.
        Map(GpuMapMode.Write, 0, 16);
        Memory<byte> range = buffer.GetMappedRange(0, 12);
        Check.Equal("00 00 00 00 00 00 00 00 01 02 03 04", Show(range.Span), "What the range has to begin with");
        range.Span[8] = 0xFF;
        buffer.Unmap();
        Map(GpuMapMode.Write);
        Check.Equal("00 00 00 00 00 00 00 00 FF 02 03 04 05 06 07 08 00 00 00 00 00 00 00 00 09 0A 0B 0C 00 00 00 00", Show(buffer.GetMappedRange().Span), "What the buffer has now");
        instance.Dispose();
        AssertClean(fake.Devices[0]);

        void Map(GpuMapMode mode, ulong offset = 0, ulong? size = null)
        {
            Task map = buffer.MapAsync(mode, offset, size);
            host.Run();
            Check.True(map.IsCompletedSuccessfully, "It is mapped.");
        }
    }

    private static void UnwrittenBytesAreZero()
    {
        var host = new ManualHost();
        using GpuInstance instance = Open(host);
        GpuDevice device = RunDevice(host, instance);
        foreach (GpuBufferUsage usage in new[] { MapRead | CopyDst, MapWrite | CopySrc })
        {
            foreach (bool isMapped in new[] { false, true })
            {
                GpuBuffer buffer = Create(device, 24, usage, isMapped);
                if (isMapped)
                {
                    Check.True(IsZero(buffer.GetMappedRange(8)), "A buffer begins with zeros.");
                    buffer.Unmap();
                }

                // What was mapped at creation, and not asked for then, has not been written either.
                buffer.MapAsync(usage.HasFlag(MapRead) ? GpuMapMode.Read : GpuMapMode.Write);
                host.Run();
                Check.True(IsZero(buffer.GetMappedRange()), $"All of it is zero, with {usage}.");
            }
        }
    }

    private static void OtherWritesAreLost()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        GpuBuffer buffer = Create(device, 8, MapRead | CopyDst, isMapped: true);
        Memory<byte> atCreation = buffer.GetMappedRange();
        Fill(atCreation, 1);
        buffer.Unmap();
        buffer.MapAsync(GpuMapMode.Read);
        host.Run();
        Memory<byte> forReading = buffer.GetMappedRange();
        Fill(atCreation, 0x20);
        Fill(forReading, 0x40);
        buffer.Unmap();
        buffer.MapAsync(GpuMapMode.Read);
        host.Run();
        Check.Equal("01 02 03 04 05 06 07 08", Show(buffer.GetMappedRange().Span), "What the buffer has");
        buffer.Destroy();
        Fill(forReading, 0x60);
        AssertComplaints(fake.Devices[0]);
    }

    private static void MapWaitsForItsBuffer()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        GpuBuffer buffer = Create(device, 16, MapWrite | CopySrc), idle = Create(device, 16, MapWrite | CopySrc);
        Use(device, buffer);
        Use(device, buffer);
        Submit(device);
        Task map = buffer.MapAsync(GpuMapMode.Write), other = idle.MapAsync(GpuMapMode.Write);
        host.Run();
        Check.Equal((false, true), (map.IsCompleted, other.IsCompletedSuccessfully), "Whether the buffer that the GPU uses is mapped, and the idle one");
        backend.Finish(1);
        host.Run();
        Check.Equal(GpuBufferMapState.Pending, buffer.MapState, "The state when the GPU still has something to do with it");
        backend.Finish(2);
        host.RunNext();
        Check.True(map.IsCompletedSuccessfully, "It is mapped, although the GPU has not finished everything.");
        AssertComplaints(backend);
    }

    private static void MapReadsWhatTheGpuWrote()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        GpuBuffer source = Create(device, 16, MapWrite | CopySrc, isMapped: true), result = Create(device, 24, MapRead | CopyDst);
        Fill(source.GetMappedRange(), 1);
        source.Unmap();
        GpuCommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(source, 4, result, 8, 8);
        device.Queue.Submit(encoder.Finish());
        Task map = result.MapAsync(GpuMapMode.Read);
        host.Run();
        Check.True(!map.IsCompleted, "It is not mapped before the GPU has finished.");
        fake.Devices[0].Finish(1);
        host.RunNext();
        Check.Equal("00 00 00 00 00 00 00 00 05 06 07 08 09 0A 0B 0C 00 00 00 00 00 00 00 00", Show(result.GetMappedRange().Span), "What has been read");
        AssertComplaints(fake.Devices[0]);
    }

    private static void GpuFillsOtherBuffers()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Label = "vertices", Size = 32, Usage = Vertex | CopyDst, MappedAtCreation = true });
            Fill(buffer.GetMappedRange(8, 8), 1);
            buffer.GetMappedRange(16, 0);
            Fill(buffer.GetMappedRange(24, 4), 9);
            buffer.Unmap();
            Check.Equal((0ul, true), (backend.Submitted, IsAvailable(buffer)), "Submissions when it is unmapped, and whether the queue can use the buffer");

            // The next submission takes this along, and its own commands come after that.
            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            encoder.ClearBuffer(buffer, 12, 4);
            device.Queue.Submit(encoder.Finish());
            Check.Equal((1ul, true), (backend.Submitted, Memory(buffer).ToArray().All(static value => value == FakeDevice.Buffer.Junk)), "Submissions then, and whether the GPU has not begun yet");
            backend.Finish(1);
            Check.Equal("EE EE EE EE EE EE EE EE 01 02 03 04 00 00 00 00 EE EE EE EE EE EE EE EE 09 0A 0B 0C EE EE EE EE", Show(Memory(buffer)), "What the backend has");
            instance.Sweep();
            Check.Equal(1, backend.Alive, "What is left: the buffer, and not what it was filled from");

            // Nothing is submitted for a buffer that nobody has written to, or that is destroyed.
            GpuBuffer untouched = Create(device, 16, Vertex, isMapped: true), empty = Create(device, 0, Vertex, isMapped: true), destroyed = Create(device, 16, Vertex, isMapped: true);
            untouched.Unmap();
            empty.GetMappedRange();
            empty.Unmap();
            Fill(destroyed.GetMappedRange(), 1);
            destroyed.Destroy();
            device.Queue.SubmitUploads();
            Check.Equal(1ul, backend.Submitted, "Submissions");
        }

        AssertClean(backend);
    }

    private static void TestBackendNoticesMistakes()
    {
        AssertNoticed("The CPU reached for , which it cannot reach.", static (device, _) => Reach(Create(device, 4, Vertex)));
        AssertNoticed("The CPU reached for  while the GPU was using it.", static (device, _) =>
        {
            GpuBuffer buffer = Create(device, 4, MapWrite | CopySrc);
            Use(device, buffer);
            Reach(buffer);
        });
        AssertNoticed("The CPU reached for  after it had gone back.", static (device, _) =>
        {
            GpuBuffer buffer = Create(device, 4, MapWrite | CopySrc);
            var backend = (IGpuBackendBuffer)buffer.Entry!.Resource;
            buffer.Destroy();
            backend.Read(0, new byte[4]);
        });
        AssertNoticed("The GPU was to write into a buffer that is mapped for writing.", static (device, stream) =>
        {
            stream.ClearBuffer(Create(device, 4, MapWrite | CopySrc), 0, 4);
            SubmitAsIs(device, stream);
        });

        static void Reach(GpuBuffer buffer) => ((IGpuBackendBuffer)buffer.Entry!.Resource).Write(0, new byte[4]);

        static void AssertNoticed(string complaint, Action<GpuDevice, CommandStream> mistake)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
                mistake(device, device.Resources!.Streams.Rent());
            Check.Equal(complaint, string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
        }
    }

    private static void FillingMayFail()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Label = "vertices", Size = 16, Usage = Vertex, MappedAtCreation = true });
            Fill(buffer.GetMappedRange(), 1);
            backend.Room = 1;
            Check.Equal("The copy of the data for the buffer \"vertices\" could not be created. There is not enough memory.",
                ErrorOf(device, buffer.Unmap, GpuErrorFilter.OutOfMemory), "What is wrong");
            Check.Equal((true, 0ul, true), (IsAvailable(buffer), backend.Submitted, Memory(buffer).ToArray().All(static value => value == FakeDevice.Buffer.Junk)),
                "Whether it can be used, submissions, and whether it is as it was");
        }

        AssertClean(backend);
    }

    private static void MapMayBeTooLarge()
    {
        const ulong Size = 1ul << 32;
        var host = new ManualHost();
        var fake = new FakeBackend { Limits = new GpuSupportedLimits { MaxBufferSize = Size } };
        using GpuInstance instance = Open(host, null, fake);
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        host.Run();
        GpuDevice device = RunDevice(host, adapter.Result!, new GpuDeviceDescriptor { RequiredLimits = new() { MaxBufferSize = Size } });
        int errors = 0;
        device.UncapturedError += (_, _) => errors++;
        GpuBuffer buffer = Create(device, Size, MapWrite | CopySrc);
        Check.True(buffer.IsValid, "The backend has it.");
        Task map = buffer.MapAsync(GpuMapMode.Write);
        host.Run();
        Check.True(map.Exception?.InnerException is OutOfMemoryException, "It cannot be mapped.");
        Check.Equal((GpuBufferMapState.Unmapped, true, 0), (buffer.MapState, IsAvailable(buffer), errors), "The state, whether the queue can use it, and errors");
        map = buffer.MapAsync(GpuMapMode.Write, Size - 8);
        host.Run();
        Check.Equal((true, 4), (map.IsCompletedSuccessfully, buffer.GetMappedRange(Size - 8, 4).Length), "Whether its end can be mapped, and what is given of that");
    }

    private static void LossLeavesMappedBuffers()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        GpuBuffer mapped = Create(device, 8, MapRead | CopyDst, isMapped: true), waiting = Create(device, 8, MapRead | CopyDst), filled = Create(device, 8, Vertex, isMapped: true);
        Fill(mapped.GetMappedRange(), 1);
        mapped.Unmap();
        mapped.MapAsync(GpuMapMode.Read);
        host.Run();
        Use(device, waiting);
        Task map = waiting.MapAsync(GpuMapMode.Read);
        backend.Lose(Reset);
        host.RunNext();
        Check.Equal((true, GpuBufferMapState.Unmapped), (map.IsCanceled, waiting.MapState), "What has come of the map that was waiting");

        // This has been read already, so it can still be had.
        Check.Equal("01 02 03 04 05 06 07 08", Show(mapped.GetMappedRange().Span), "What was mapped before");
        Fill(filled.GetMappedRange(), 1);
        filled.Unmap();
        mapped.Unmap();
        AssertClean(backend);
    }

    private static void DroppedMappedBufferGoesBack()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        Memory<byte> range = Drop();
        CollectGarbage();
        host.Run();
        Check.Equal(0, fake.Devices[0].Alive, "Buffers that are left");
        Fill(range, 1);
        Check.Equal("01 02 03 04 05 06 07 08", Show(range.Span), "What the application still has");

        [MethodImpl(MethodImplOptions.NoInlining)]
        Memory<byte> Drop() => Create(device, 8, Vertex, isMapped: true).GetMappedRange();
    }

    /// <summary>Does anything with some buffers, and compares them with the simplest thing that behaves as the specification says.</summary>
    private static void BuffersAreAsInTheModel()
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var host = new ManualHost();
            var fake = new FakeBackend();
            using GpuInstance instance = Open(host, null, fake);
            GpuDevice device = RunDevice(host, instance);
            device.UncapturedError += static (_, e) => e.Handled = true;
            FakeDevice backend = fake.Devices[0];
            GpuBufferUsage usage = random.Next(3) switch { 0 => MapRead | CopyDst, 1 => MapWrite | CopySrc, _ => Vertex };
            const int Size = 64;
            bool isMapped = usage == Vertex || random.Next(2) == 0;
            GpuBuffer buffer = Create(device, Size, usage, isMapped);

            // The model: what the buffer has, and what is mapped of it.
            var content = new byte[Size];
            var isWritten = new bool[Size];
            (int Start, int End, byte[] Data, bool IsForWriting)? mapping = isMapped ? (0, Size, new byte[Size], true) : null;
            var ranges = new List<(int Start, Memory<byte> Bytes)>();
            for (int step = 0; step < 40; step++)
            {
                int start = random.Next(Size / 8 + 1) * 8, length = random.Next((Size - start) / 4 + 1) * 4;
                switch (random.Next(4))
                {
                    case 0 when mapping is null && usage != Vertex:
                        if (random.Next(2) == 0)
                            Use(device, buffer);
                        bool isForWriting = usage.HasFlag(MapWrite);
                        Task map = buffer.MapAsync(isForWriting ? GpuMapMode.Write : GpuMapMode.Read, (ulong)start, (ulong)length);
                        if (random.Next(4) == 0)
                        {
                            buffer.Unmap();
                            break;
                        }

                        backend.Finish(backend.Submitted);
                        while (!map.IsCompleted)
                            host.RunNext();
                        mapping = (start, start + length, content[start..(start + length)], isForWriting);
                        break;
                    case 1 or 2 when mapping is { } mapped && start >= mapped.Start && start + length <= mapped.End
                        && ranges.TrueForAll(range => start >= range.Start + range.Bytes.Length || range.Start >= start + length):
                        Memory<byte> bytes = buffer.GetMappedRange((ulong)start, (ulong)length);
                        Check.Equal(Show(mapped.Data.AsSpan(start - mapped.Start, length)), Show(bytes.Span), $"With seed {seed}: what {start} to {start + length} has");
                        random.NextBytes(bytes.Span);
                        bytes.Span.CopyTo(mapped.Data.AsSpan(start - mapped.Start));
                        ranges.Add((start, bytes));
                        break;
                    case 3 when mapping is { } mapped:
                        buffer.Unmap();
                        if (mapped.IsForWriting)
                        {
                            mapped.Data.CopyTo(content, mapped.Start);
                            foreach ((int rangeStart, Memory<byte> range) in ranges)
                                Array.Fill(isWritten, true, rangeStart, range.Length);
                        }

                        mapping = null;
                        ranges.Clear();
                        break;
                }
            }

            buffer.Unmap();
            if (mapping is { IsForWriting: true } last)
            {
                last.Data.CopyTo(content, last.Start);
                foreach ((int rangeStart, Memory<byte> range) in ranges)
                    Array.Fill(isWritten, true, rangeStart, range.Length);
            }

            device.Queue.SubmitUploads();
            backend.Finish(backend.Submitted);
            byte[] expected = [.. content.Select((value, i) => isWritten[i] ? value : FakeDevice.Buffer.Junk)];
            Check.Equal(Show(expected), Show(Memory(buffer)), $"With seed {seed}: what the backend has");
            instance.Dispose();
            AssertClean(backend);
        }
    }

    private static void WrittenBytesAreCounted()
    {
        for (int seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            var written = new WrittenBytes();
            var model = new bool[24];
            for (int step = 0; step < 12; step++)
            {
                int start = random.Next(model.Length + 1), end = random.Next(start, model.Length + 1);
                written.Add(new ByteRange((ulong)start, (ulong)end));
                Array.Fill(model, true, start, end - start);

                // Of any part, it names each stretch that was written, once and in order.
                int from = random.Next(model.Length + 1), to = random.Next(from, model.Length + 1);
                string expected = string.Concat(model[from..to].Select(static value => value ? '#' : '.'));
                var found = new char[to - from];
                Array.Fill(found, '.');
                ulong previous = 0;
                bool isFirst = true;
                foreach (ByteRange range in written.FindWritten(new ByteRange((ulong)from, (ulong)to)))
                {
                    Check.True(range.Length > 0 && (isFirst || range.Start > previous), "Stretches are not empty, and neither touch nor overlap.");
                    (previous, isFirst) = (range.End, false);
                    Array.Fill(found, '#', (int)range.Start - from, (int)range.Length);
                }

                Check.Equal(expected, new string(found), $"With seed {seed}: what was written from {from} to {to}");

                // The rest is what was not, and there is none if all of it was.
                var part = new ByteRange((ulong)from, (ulong)to);
                Array.Fill(found, '#');
                foreach (ByteRange range in written.FindUnwritten(part))
                {
                    Check.True(range.Length > 0, "No stretch is empty.");
                    Array.Fill(found, '.', (int)range.Start - from, (int)range.Length);
                }

                Check.Equal(expected, new string(found), $"With seed {seed}: what was not written from {from} to {to}");
                if (part.Length > 0)
                    Check.Equal(!expected.Contains('.'), written.Includes(part), $"With seed {seed}: whether all from {from} to {to} was written");
            }
        }
    }

    public static GpuBuffer Create(GpuDevice device, ulong size, GpuBufferUsage usage, bool isMapped = false) =>
        device.CreateBuffer(new GpuBufferDescriptor { Size = size, Usage = usage, MappedAtCreation = isMapped });

    /// <summary>Has the GPU do something with a buffer, without a change to it.</summary>
    public static void Use(GpuDevice device, GpuBuffer buffer)
    {
        CommandStream stream = device.Resources!.Streams.Rent();
        stream.CopyBufferToBuffer(buffer, 0, Thing.Make(device), 0, 4);
        SubmitAsIs(device, stream);
    }

    /// <summary>Offsets and sizes in and around a buffer, right ones and wrong ones.</summary>
    private static IEnumerable<(ulong Offset, ulong? Size)> Ranges(ulong length)
    {
        for (ulong offset = 0; offset <= length + 8; offset += 2)
        {
            yield return (offset, null);
            for (ulong size = 0; size <= length + 8; size += 2)
                yield return (offset, size);
        }
    }

    /// <summary>What the backend has in a buffer, as far as the application has asked for it.</summary>
    private static ReadOnlySpan<byte> Memory(GpuBuffer buffer) => ((FakeDevice.Buffer)buffer.Entry!.Resource).Bytes.AsSpan(0, (int)buffer.Size);

    private static void Fill(Memory<byte> bytes, byte first)
    {
        for (int i = 0; i < bytes.Length; i++)
            bytes.Span[i] = (byte)(first + i);
    }

    private static bool IsZero(Memory<byte> bytes) => !bytes.Span.ContainsAnyExcept((byte)0);

    private static string Show(ReadOnlySpan<byte> bytes) => string.Join(' ', Convert.ToHexString(bytes).Chunk(2).Select(static digits => new string(digits)));

    private static void AssertComplaints(FakeDevice backend) => Check.Equal("", string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
}
