using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Command encoders and what they make, query sets, and the commands that need no texture. <see cref="TexelCopyTests"/> has the others.</summary>
internal static class EncoderTests
{
    /// <summary>Every command, and nothing wrong with any of them if they come in this order.</summary>
    private static readonly (string Name, Action<GpuCommandEncoder, Things> Call)[] Commands =
    [
        (nameof(GpuCommandEncoder.CopyBufferToBuffer), static (encoder, things) => encoder.CopyBufferToBuffer(things.Source, things.Destination)),
        (nameof(GpuCommandEncoder.CopyBufferToBuffer), static (encoder, things) => encoder.CopyBufferToBuffer(things.Source, 4, things.Destination, 8, 12)),
        (nameof(GpuCommandEncoder.CopyBufferToTexture), static (encoder, things) => encoder.CopyBufferToTexture(new(things.Source), new(things.Picture), new(16))),
        (nameof(GpuCommandEncoder.CopyTextureToBuffer), static (encoder, things) => encoder.CopyTextureToBuffer(new(things.Picture), new(things.Destination), new(16))),
        (nameof(GpuCommandEncoder.CopyTextureToTexture), static (encoder, things) => encoder.CopyTextureToTexture(new(things.Picture), new(things.Copy), new(16, 16))),
        (nameof(GpuCommandEncoder.ClearBuffer), static (encoder, things) => encoder.ClearBuffer(things.Destination)),
        (nameof(GpuCommandEncoder.ResolveQuerySet), static (encoder, things) => encoder.ResolveQuerySet(things.Queries, 1, 2, things.Results, 256)),
        (nameof(GpuCommandEncoder.PushDebugGroup), static (encoder, things) => encoder.PushDebugGroup("group")),
        (nameof(GpuCommandEncoder.InsertDebugMarker), static (encoder, things) => encoder.InsertDebugMarker("mark")),
        (nameof(GpuCommandEncoder.PopDebugGroup), static (encoder, things) => encoder.PopDebugGroup()),
        (nameof(GpuCommandEncoder.BeginComputePass), static (encoder, things) => End(encoder.BeginComputePass())),
        (nameof(GpuCommandEncoder.BeginRenderPass), static (encoder, things) => End(encoder.BeginRenderPass(new() { ColorAttachments = [things.Attachment] }))),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("an encoder makes a command buffer of its commands, and what is left out has a default", CommandsAreRecorded));
        tests.Add(("each rule for commands can be broken alone, and what comes nearest to that is right", CommandsFollowTheRules));
        tests.Add(("however many commands are wrong, there is one error for the first of them, when the encoder is finished", FirstWrongCommandCounts));
        tests.Add(("a finished encoder takes no command any more, and each one is an error at once", FinishedEncoderTakesNothing));
        tests.Add(("while a pass is open, any other command makes the encoder invalid", OpenPassLocksTheEncoder));
        tests.Add(("debug groups have to end in the order in which they began, and all of them", DebugGroupsGoTogether));
        tests.Add(("what is destroyed can still be recorded, because only the queue refuses it", DestroyedThingsAreRecorded));
        tests.Add(("on a lost device an encoder does nothing, and nobody says why", LostDeviceRecordsNothing));
        tests.Add(("commands hold on to what they use, until they are dropped or wrong, or the GPU has finished", CommandsHoldOnToTheirThings));
        tests.Add(("recording a command allocates nothing once the pools are warm", CommandsAllocateNothing));
        tests.Add(("a query set is what was asked for, and there can be one without queries", QuerySetIsAsDescribed));
        tests.Add(("a query set that cannot be is invalid, and can be destroyed all the same", QuerySetsMayFail));
        tests.Add(("the test backend notices a query set that no backend could create", TestBackendNoticesMistakes));
    }

    private static GpuBuffer Buffer(GpuDevice device, string label, ulong size, GpuBufferUsage usage) => device.CreateBuffer(new GpuBufferDescriptor { Label = label, Size = size, Usage = usage });

    private static GpuCommandEncoder Encoder(GpuDevice device) => device.CreateCommandEncoder(new GpuCommandEncoderDescriptor { Label = "e" });

    private static GpuCommandBuffer Finish(GpuCommandEncoder encoder) => encoder.Finish(new GpuCommandBufferDescriptor { Label = "c" });

    /// <summary>Ends a pass, if it has begun.</summary>
    private static void End(GpuEncoder pass)
    {
        if (!pass.IsValid)
            return;
        (pass as GpuComputePassEncoder)?.End();
        (pass as GpuRenderPassEncoder)?.End();
    }

    private static void CommandsAreRecorded()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            GpuCommandEncoder encoder = Encoder(device);
            encoder.PushDebugGroup("copies");
            encoder.CopyBufferToBuffer(things.Source, things.Destination);
            encoder.CopyBufferToBuffer(things.Source, things.Destination, 8);
            encoder.CopyBufferToBuffer(things.Source, 12, things.Destination, 4);
            encoder.CopyBufferToBuffer(things.Source, 12, things.Destination, 4, 8);
            encoder.InsertDebugMarker("here");
            encoder.CopyTextureToTexture(new(things.Picture), new(things.Copy), new(16, 16));
            encoder.PopDebugGroup();
            encoder.ClearBuffer(things.Destination);
            encoder.ClearBuffer(things.Destination, 12);
            encoder.ClearBuffer(things.Destination, 12, 8);
            encoder.ResolveQuerySet(things.Queries, 1, 3, things.Results, 256);
            Check.Equal(("e", device, true), (encoder.Label, encoder.Device, encoder.IsValid), "The encoder");

            GpuCommandBuffer? commands = null;
            Check.Equal(null, ErrorOf(device, () => commands = Finish(encoder)), "What is wrong with it");
            Check.Equal(("c", device, true), (commands!.Label, commands.Device, commands.IsValid), "The command buffer");
            CommandStreamTests.AssertText("""
                PushDebugGroup("copies")
                    UseBuffer("source", CopySource)
                    UseBuffer("destination", CopyDestination)
                    CopyBufferToBuffer("source", 0, "destination", 0, 64)
                    UseBuffer("source", CopySource)
                    UseBuffer("destination", CopyDestination)
                    CopyBufferToBuffer("source", 0, "destination", 0, 8)
                    UseBuffer("source", CopySource)
                    UseBuffer("destination", CopyDestination)
                    CopyBufferToBuffer("source", 12, "destination", 4, 52)
                    UseBuffer("source", CopySource)
                    UseBuffer("destination", CopyDestination)
                    CopyBufferToBuffer("source", 12, "destination", 4, 8)
                    InsertDebugMarker("here")
                    UseTexture("picture", level 0, layer 0, CopySource)
                    UseTexture("copy", level 0, layer 0, CopyDestination)
                    CopyTextureToTexture("picture", level 0, layer 0, (0, 0, 0), 16 x 16 x 1, "copy", level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                PopDebugGroup()
                UseBuffer("destination", CopyDestination)
                ClearBuffer("destination", 0, 64)
                UseBuffer("destination", CopyDestination)
                ClearBuffer("destination", 12, 52)
                UseBuffer("destination", CopyDestination)
                ClearBuffer("destination", 12, 8)
                UseBuffer("results", CopyDestination)
                ResolveQuerySet("queries", 1, 3, "results", 256)

                """, commands.Commands!.Dump());

            // The queue takes the commands once, and nothing is left of them then.
            device.Queue.Submit(commands);
            Check.Equal((false, null), (commands.IsValid, commands.Commands), "The command buffer after that");

            // Neither needs a description.
            commands = device.CreateCommandEncoder().Finish();
            Check.Equal(("", true, ""), (commands.Label, commands.IsValid, commands.Commands!.Dump()), "A command buffer without commands");
            device.Queue.Submit(commands);

            Check.Throws<ArgumentNullException>(() => encoder.CopyBufferToBuffer(null!, things.Destination), "No source");
            Check.Throws<ArgumentNullException>(() => encoder.CopyBufferToBuffer(things.Source, null!), "No destination");
            Check.Throws<ArgumentNullException>(() => encoder.CopyBufferToTexture(default, new(things.Picture), new(1)), "No buffer to copy from");
            Check.Throws<ArgumentNullException>(() => encoder.CopyBufferToTexture(new(things.Source), default, new(1)), "No texture to copy to");
            Check.Throws<ArgumentNullException>(() => encoder.CopyTextureToBuffer(default, new(things.Destination), new(1)), "No texture to copy from");
            Check.Throws<ArgumentNullException>(() => encoder.CopyTextureToBuffer(new(things.Picture), default, new(1)), "No buffer to copy to");
            Check.Throws<ArgumentNullException>(() => encoder.CopyTextureToTexture(default, new(things.Copy), new(1)), "No first texture");
            Check.Throws<ArgumentNullException>(() => encoder.CopyTextureToTexture(new(things.Picture), default, new(1)), "No second texture");
            Check.Throws<ArgumentNullException>(() => encoder.ClearBuffer(null!), "No buffer to clear");
            Check.Throws<ArgumentNullException>(() => encoder.ResolveQuerySet(null!, 0, 1, things.Results, 0), "No query set");
            Check.Throws<ArgumentNullException>(() => encoder.ResolveQuerySet(things.Queries, 0, 1, null!, 0), "No buffer for the answers");
            Check.Throws<ArgumentNullException>(() => encoder.PushDebugGroup(null!), "No name for a group");
            Check.Throws<ArgumentNullException>(() => encoder.InsertDebugMarker(null!), "No text for a mark");
        }

        AssertClean(backend);
    }

    /// <summary>A rule for commands.</summary>
    /// <param name="Command">The command that is wrong.</param>
    /// <param name="Problem">What the device says of it.</param>
    /// <param name="Wrong">Calls it in a way that breaks this rule and no other.</param>
    /// <param name="Right">Does something that differs only a little, and is right.</param>
    private sealed record CommandRule(string Command, string Problem, Action<GpuCommandEncoder, Things> Wrong, Action<GpuCommandEncoder, Things> Right);

    private static void CommandsFollowTheRules()
    {
        // Together with a size of 4, this comes back to 0.
        const ulong AlmostAll = ulong.MaxValue - 3;
        const string Copy = nameof(GpuCommandEncoder.CopyBufferToBuffer), Clear = nameof(GpuCommandEncoder.ClearBuffer), Resolve = nameof(GpuCommandEncoder.ResolveQuerySet);
        CommandRule[] rules =
        [
            new(Copy, "The buffer \"broken\" is invalid. It is to be the source.", static (e, t) => e.CopyBufferToBuffer(t.Broken, t.Destination), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Destination)),
            new(Copy, "The buffer \"broken\" is invalid. It is to be the destination.", static (e, t) => e.CopyBufferToBuffer(t.Source, t.Broken), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Destination)),
            new(Copy, "The buffer \"foreign\" belongs to another device. It is to be the source.", static (e, t) => e.CopyBufferToBuffer(t.Foreign, t.Destination), static (e, t) => e.CopyBufferToBuffer(t.Both, t.Destination)),
            new(Copy, "The buffer \"foreign\" belongs to another device. It is to be the destination.", static (e, t) => e.CopyBufferToBuffer(t.Source, t.Foreign), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Both)),
            new(Copy, "The source needs the usage CopySrc, and the buffer \"destination\" has CopyDst.", static (e, t) => e.CopyBufferToBuffer(t.Destination, t.Both), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Both)),
            new(Copy, "The destination needs the usage CopyDst, and the buffer \"source\" has CopySrc.", static (e, t) => e.CopyBufferToBuffer(t.Both, t.Source), static (e, t) => e.CopyBufferToBuffer(t.Both, t.Destination)),
            new(Copy, "The buffer \"both\" is both the source and the destination.", static (e, t) => e.CopyBufferToBuffer(t.Both, 0, t.Both, 32, 4), static (e, t) => e.CopyBufferToBuffer(t.Both, 0, t.Destination, 32, 4)),
            new(Copy, "The source begins at byte 2 of the buffer \"source\", and that has to be a multiple of 4.", static (e, t) => e.CopyBufferToBuffer(t.Source, 2, t.Destination, 0, 4), static (e, t) => e.CopyBufferToBuffer(t.Source, 4, t.Destination, 0, 4)),
            new(Copy, "The destination begins at byte 6 of the buffer \"destination\", and that has to be a multiple of 4.", static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 6, 4), static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 4, 4)),
            new(Copy, "The size is 6, and it has to be a multiple of 4.", static (e, t) => e.CopyBufferToBuffer(t.Source, t.Destination, 6), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Destination, 8)),
            new(Copy, "The source has 8 bytes from 60 on, and the buffer \"source\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 60, t.Destination, 0, 8), static (e, t) => e.CopyBufferToBuffer(t.Source, 56, t.Destination, 0, 8)),
            new(Copy, "The source has 0 bytes from 68 on, and the buffer \"source\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 68, t.Destination, 0), static (e, t) => e.CopyBufferToBuffer(t.Source, 64, t.Destination, 0)),
            new(Copy, $"The source has 4 bytes from {AlmostAll} on, and the buffer \"source\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, AlmostAll, t.Destination, 0, 4), static (e, t) => e.CopyBufferToBuffer(t.Source, 60, t.Destination, 0, 4)),
            new(Copy, $"The source has {AlmostAll} bytes from 4 on, and the buffer \"source\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 4, t.Destination, 0, AlmostAll), static (e, t) => e.CopyBufferToBuffer(t.Source, 4, t.Destination, 0, 60)),
            new(Copy, "The destination has 8 bytes from 60 on, and the buffer \"destination\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 60, 8), static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 56, 8)),
            new(Copy, "The destination has 0 bytes from 68 on, and the buffer \"destination\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 68, 0), static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 64, 0)),
            new(Copy, $"The destination has 4 bytes from {AlmostAll} on, and the buffer \"destination\" has 64.", static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, AlmostAll, 4), static (e, t) => e.CopyBufferToBuffer(t.Source, 0, t.Destination, 60, 4)),

            // Without a size, it is all of the source, and not what the destination has room for.
            new(Copy, "The destination has 64 bytes from 0 on, and the buffer \"small\" has 16.", static (e, t) => e.CopyBufferToBuffer(t.Source, t.Small), static (e, t) => e.CopyBufferToBuffer(t.Source, t.Small, 16)),

            new(Clear, "The buffer \"broken\" is invalid. It is to be the destination.", static (e, t) => e.ClearBuffer(t.Broken), static (e, t) => e.ClearBuffer(t.Destination)),
            new(Clear, "The buffer \"foreign\" belongs to another device. It is to be the destination.", static (e, t) => e.ClearBuffer(t.Foreign), static (e, t) => e.ClearBuffer(t.Both)),
            new(Clear, "The destination needs the usage CopyDst, and the buffer \"source\" has CopySrc.", static (e, t) => e.ClearBuffer(t.Source), static (e, t) => e.ClearBuffer(t.Destination)),
            new(Clear, "The destination begins at byte 2 of the buffer \"destination\", and that has to be a multiple of 4.", static (e, t) => e.ClearBuffer(t.Destination, 2, 4), static (e, t) => e.ClearBuffer(t.Destination, 4, 4)),
            new(Clear, "The size is 6, and it has to be a multiple of 4.", static (e, t) => e.ClearBuffer(t.Destination, 0, 6), static (e, t) => e.ClearBuffer(t.Destination, 0, 8)),
            new(Clear, "The destination has 8 bytes from 60 on, and the buffer \"destination\" has 64.", static (e, t) => e.ClearBuffer(t.Destination, 60, 8), static (e, t) => e.ClearBuffer(t.Destination, 60, 4)),
            new(Clear, "The destination has 0 bytes from 68 on, and the buffer \"destination\" has 64.", static (e, t) => e.ClearBuffer(t.Destination, 68), static (e, t) => e.ClearBuffer(t.Destination, 64)),
            new(Clear, $"The destination has {AlmostAll} bytes from 4 on, and the buffer \"destination\" has 64.", static (e, t) => e.ClearBuffer(t.Destination, 4, AlmostAll), static (e, t) => e.ClearBuffer(t.Destination, 4, 60)),

            new(Resolve, "The query set \"broken\" is invalid.", static (e, t) => e.ResolveQuerySet(t.BrokenQueries, 0, 1, t.Results, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 0)),
            new(Resolve, "The query set \"foreign\" belongs to another device.", static (e, t) => e.ResolveQuerySet(t.ForeignQueries, 0, 1, t.Results, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 0)),
            new(Resolve, "There is no query 4 in the query set \"queries\", which has 4.", static (e, t) => e.ResolveQuerySet(t.Queries, 4, 0, t.Results, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 3, 0, t.Results, 0)),
            new(Resolve, "There is no query 0 in the query set \"none\", which has 0.", static (e, t) => e.ResolveQuerySet(t.NoQueries, 0, 0, t.Results, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 0, t.Results, 0)),
            new(Resolve, "There are not 4 queries from 1 on in the query set \"queries\", which has 4.", static (e, t) => e.ResolveQuerySet(t.Queries, 1, 4, t.Results, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 1, 3, t.Results, 0)),
            new(Resolve, "There are not 4294967295 queries from 1 on in the query set \"queries\", which has 4.", static (e, t) => e.ResolveQuerySet(t.Queries, 1, uint.MaxValue, t.Large, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 1, 1, t.Large, 0)),
            new(Resolve, "The buffer \"broken\" is invalid. It is to be the destination.", static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Broken, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 0)),
            new(Resolve, "The buffer \"foreign\" belongs to another device. It is to be the destination.", static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Foreign, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 0)),
            new(Resolve, "The destination needs the usage QueryResolve, and the buffer \"destination\" has CopyDst.", static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Destination, 0), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 0)),
            new(Resolve, "The destination begins at byte 128 of the buffer \"results\", and that has to be a multiple of 256.", static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 128), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 1, t.Results, 256)),
            new(Resolve, "The destination has 32 bytes from 256 on, and the buffer \"results\" has 280.", static (e, t) => e.ResolveQuerySet(t.Queries, 0, 4, t.Results, 256), static (e, t) => e.ResolveQuerySet(t.Queries, 0, 3, t.Results, 256)),

            new(nameof(GpuCommandEncoder.PopDebugGroup), "No debug group is open.", static (e, t) => e.PopDebugGroup(), static (e, t) =>
            {
                e.PushDebugGroup("");
                e.PopDebugGroup();
            }),
        ];

        var (instance, device, backend) = OpenDevice();
        var (elsewhere, other, otherBackend) = OpenDevice();
        using (instance)
        using (elsewhere)
        {
            var things = new Things(device, other);
            foreach (CommandRule rule in rules)
            {
                GpuCommandEncoder encoder = Encoder(device);
                GpuCommandBuffer? commands = null;
                Check.Equal(null, ErrorOf(device, () => rule.Wrong(encoder, things)), $"What the device says before the encoder is finished, if \"{rule.Problem}\"");
                Check.Equal(
                    $"The command buffer \"c\" could not be created. Command 1 of the command encoder \"e\", {rule.Command}, is wrong. {rule.Problem}",
                    ErrorOf(device, () => commands = Finish(encoder)),
                    "What it says then");
                Check.True(!encoder.IsValid && !commands!.IsValid, "Neither the encoder nor the command buffer is valid.");

                encoder = Encoder(device);
                Check.Equal(null, ErrorOf(device, () =>
                {
                    rule.Right(encoder, things);
                    commands = Finish(encoder);
                }), $"What is wrong with the counterpart to \"{rule.Problem}\"");
                device.Queue.Submit(commands!);
                backend.Finish(backend.Submitted);
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void FirstWrongCommandCounts()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            List<string> errors = [];
            device.UncapturedError += (_, e) =>
            {
                errors.Add(e.Error.Message);
                e.Handled = true;
            };
            var things = new Things(device);
            CommandStreamPool streams = device.Resources!.Streams;
            CommandStream stream = streams.Rent();
            streams.Return(stream);

            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            encoder.CopyBufferToBuffer(things.Source, things.Destination);
            encoder.InsertDebugMarker("");
            Check.True(encoder.IsValid, "The encoder is valid as long as nothing is wrong.");
            encoder.ClearBuffer(things.Source);
            encoder.PopDebugGroup();
            encoder.CopyBufferToBuffer(things.Source, things.Destination);
            encoder.CopyBufferToBuffer(things.Both, things.Both);

            // Its memory is free for others at once.
            Check.Equal((false, true), (encoder.IsValid, streams.Rent() == stream), "Whether the encoder is valid, and whether its stream is free again");
            Check.Equal("", stream.Dump(), "What is left in that");
            Request(instance);
            Check.Equal(0, errors.Count, "Errors before the encoder is finished");

            GpuCommandBuffer commands = encoder.Finish();
            Request(instance);
            Check.Equal(
                "The command buffer without a label could not be created. Command 3 of the command encoder without a label, ClearBuffer, is wrong. The destination needs the usage CopyDst, and the buffer \"source\" has CopySrc.",
                string.Join(" | ", errors),
                "All errors");
            Check.True(!commands.IsValid && commands.Take() is null, "There is nothing to submit.");
        }

        AssertClean(backend);
    }

    private static void FinishedEncoderTakesNothing()
    {
        Check.Equal(
            string.Join(' ', typeof(GpuCommandEncoder)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(static method => method.DeclaringType!.IsAssignableTo(typeof(GpuEncoder)))
                .Select(static method => method.Name)
                .Where(static name => name != nameof(GpuCommandEncoder.Finish))
                .Distinct()
                .Order()),
            string.Join(' ', Commands.Select(static command => command.Name).Distinct().Order()),
            "The commands that these tests know");

        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            GpuCommandEncoder encoder = Encoder(device);
            Array.ForEach(Commands, command => command.Call(encoder, things));
            GpuCommandBuffer commands = Finish(encoder);
            string recorded = commands.Commands!.Dump();
            foreach ((string name, Action<GpuCommandEncoder, Things> call) in Commands)
                Check.Equal($"The command encoder \"e\" was finished before, so it does not take {name} any more.", ErrorOf(device, () => call(encoder, things)), $"What the device says of {name}");

            GpuComputePassEncoder? pass = null;
            ErrorOf(device, () => pass = encoder.BeginComputePass(new() { Label = "p" }));
            Check.True(!pass!.IsValid, "The pass does not begin.");
            Check.Equal(null, ErrorOf(device, () => pass.DispatchWorkgroups(1)), "What the device says of a command in it");
            Check.Equal("The compute pass \"p\" cannot end. The command encoder \"e\" was finished in the meantime.", ErrorOf(device, pass.End), "What it says of its end");

            GpuCommandBuffer? second = null;
            Check.Equal("The command buffer \"c\" could not be created. The command encoder \"e\" was finished before.", ErrorOf(device, () => second = Finish(encoder)), "What it says when the encoder is finished again");
            Check.Equal((true, false, recorded), (commands.IsValid, second!.IsValid, commands.Commands!.Dump()), "Which command buffer is valid, and what is in it");
            device.Queue.Submit(commands);

            // One that is invalid ends in the same way.
            encoder = Encoder(device);
            encoder.PopDebugGroup();
            Check.True(ErrorOf(device, () => Finish(encoder)) is not null, "There is an error for the command.");
            Check.Equal("The command encoder \"e\" was finished before, so it does not take PopDebugGroup any more.", ErrorOf(device, encoder.PopDebugGroup), "What the device says of one more");
            Check.Equal("The command buffer \"c\" could not be created. The command encoder \"e\" was finished before.", ErrorOf(device, () => Finish(encoder)), "What it says when the encoder is finished again");
        }

        AssertClean(backend);
    }

    private static void OpenPassLocksTheEncoder()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            const string Refusal = "is wrong. A pass is open, so the encoder takes no commands of its own.";
            foreach ((string name, Action<GpuCommandEncoder, Things> call) in Commands)
            {
                GpuCommandEncoder encoder = Encoder(device);
                Check.Equal(null, ErrorOf(device, () =>
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass();
                    call(encoder, things);
                    pass.End();
                }), "What the device says before the encoder is finished");
                Check.Equal($"The command buffer \"c\" could not be created. Command 2 of the command encoder \"e\", {name}, {Refusal}", ErrorOf(device, () => Finish(encoder)), $"What it says of {name}");
            }

            // This holds for other passes too, and it does not matter which of the two ends first. But an encoder that is invalid still has passes, one after the other.
            foreach (bool isInnerFirst in (bool[])[false, true])
            {
                GpuCommandEncoder invalid = Encoder(device);
                GpuComputePassEncoder outer = invalid.BeginComputePass(new() { Label = "outer" });
                GpuRenderPassEncoder inner = invalid.BeginRenderPass(new() { Label = "inner", ColorAttachments = [things.Attachment] });
                Check.Equal((true, false, false), (outer.IsValid, inner.IsValid, invalid.IsValid), "Whether the two passes and the encoder are valid");
                if (!isInnerFirst)
                    Check.Equal(null, ErrorOf(device, outer.End), "What the device says of the end of the outer one");
                Check.Equal("The render pass \"inner\" cannot end. It began while another pass was open.", ErrorOf(device, inner.End), "What it says of the end of the inner one");
                if (isInnerFirst)
                    Check.Equal(null, ErrorOf(device, outer.End), "What it says then of the end of the outer one");
                Check.Equal("The compute pass \"outer\" cannot end. It has ended before.", ErrorOf(device, outer.End), "What it says when that ends again");
                GpuComputePassEncoder next = invalid.BeginComputePass();
                Check.True(next.IsValid, "Another pass can begin after that, even if the encoder is invalid.");
                Check.Equal(null, ErrorOf(device, next.End), "What is wrong with its end");
                Check.Equal($"The command buffer \"c\" could not be created. Command 2 of the command encoder \"e\", BeginRenderPass, {Refusal}", ErrorOf(device, () => Finish(invalid)), "What the device says of all this");
            }

            // What is wrong in a pass is wrong in the encoder, once the pass has ended.
            GpuCommandEncoder wrong = Encoder(device);
            GpuComputePassEncoder mistaken = wrong.BeginComputePass(new() { Label = "p" });
            mistaken.InsertDebugMarker("");
            mistaken.PopDebugGroup();
            Check.Equal((false, true), (mistaken.IsValid, wrong.IsValid), "Whether the pass and the encoder are valid");
            mistaken.End();
            Check.True(!wrong.IsValid, "The encoder is invalid as well when the pass has ended.");
            wrong.PopDebugGroup();
            Check.Equal("The command buffer \"c\" could not be created. Command 2 of the compute pass \"p\", PopDebugGroup, is wrong. No debug group is open.", ErrorOf(device, () => Finish(wrong)), "What it says of a pass that is wrong");

            // An open pass keeps the encoder from being finished, but not from having ended.
            GpuCommandEncoder open = Encoder(device);
            GpuCommandBuffer? commands = null;
            open.ClearBuffer(things.Destination);
            GpuComputePassEncoder left = open.BeginComputePass(new() { Label = "p" });
            Check.Equal("The command buffer \"c\" could not be created. A pass of the command encoder \"e\" is still open.", ErrorOf(device, () => commands = Finish(open)), "What it says of an open pass");
            Check.True(!commands!.IsValid, "The command buffer is invalid.");
            Check.Equal(null, ErrorOf(device, left.PopDebugGroup), "What it says of a command in the pass after that");
            Check.Equal("The compute pass \"p\" cannot end. The command encoder \"e\" was finished in the meantime.", ErrorOf(device, left.End), "What it says of its end");
            Check.Equal("The command encoder \"e\" was finished before, so it does not take PopDebugGroup any more.", ErrorOf(device, open.PopDebugGroup), "What it says of a command after that");

            // Passes and commands can take turns.
            GpuCommandEncoder right = Encoder(device);
            Check.Equal(null, ErrorOf(device, () =>
            {
                right.BeginComputePass().End();
                right.ClearBuffer(things.Destination, 0, 4);
                right.BeginComputePass().End();
                commands = Finish(right);
            }), "What is wrong with passes and commands that take turns");
            device.Queue.Submit(commands);
        }

        AssertClean(backend);
    }

    private static void DebugGroupsGoTogether()
    {
        const string Missing = "The command encoder \"e\" has debug groups that are still open. Their number is";
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // Each letter is a call: one begins a group, and the other ends one.
            foreach ((string calls, string? problem) in new (string, string?)[]
            {
                ("", null), ("()", null), ("(())", null), ("()(())", null),
                ("(", $"{Missing} 1."), ("((", $"{Missing} 2."), ("()((()", $"{Missing} 2."),
                (")", "Command 1 of the command encoder \"e\", PopDebugGroup, is wrong. No debug group is open."),
                ("())", "Command 3 of the command encoder \"e\", PopDebugGroup, is wrong. No debug group is open."),
                ("())(", "Command 3 of the command encoder \"e\", PopDebugGroup, is wrong. No debug group is open."),
            })
            {
                GpuCommandEncoder encoder = Encoder(device);
                foreach (char call in calls)
                {
                    if (call == '(')
                        encoder.PushDebugGroup("");
                    else
                        encoder.PopDebugGroup();
                }

                GpuCommandBuffer? commands = null;
                Check.Equal(problem is null ? null : $"The command buffer \"c\" could not be created. {problem}", ErrorOf(device, () => commands = Finish(encoder)), $"What is wrong with {calls}");
                Check.Equal(problem is null, commands!.IsValid, "Whether the command buffer is valid");
                if (commands.IsValid)
                    device.Queue.Submit(commands);
            }

            // Any text will do. It is the business of a backend what the API below it takes.
            string[] texts = ["", "group", "null\0in\0group\0label", "\0null at beginning", "🌞👆", "\ud83c"];
            GpuCommandEncoder last = Encoder(device);
            foreach (string text in texts)
            {
                last.PushDebugGroup(text);
                last.InsertDebugMarker(text);
                last.PopDebugGroup();
            }

            GpuCommandBuffer named = Finish(last);
            Check.Equal(string.Concat(texts.Select(static text => $"PushDebugGroup(\"{text}\")\n    InsertDebugMarker(\"{text}\")\nPopDebugGroup()\n")), named.Commands!.Dump(), "What the backend gets");
        }

        AssertClean(backend);
    }

    private static void DestroyedThingsAreRecorded()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            things.Source.Destroy();
            things.Destination.Destroy();
            things.Results.Destroy();
            things.Picture.Destroy();
            things.Copy.Destroy();
            things.Queries.Destroy();
            GpuCommandEncoder encoder = Encoder(device);
            GpuCommandBuffer? commands = null;
            Check.Equal(null, ErrorOf(device, () =>
            {
                Array.ForEach(Commands, command => command.Call(encoder, things));
                commands = Finish(encoder);
            }), "What is wrong with that");
            Check.Equal("source destination picture copy queries results attachment view attachment", string.Join(' ', commands!.Commands!.Objects.ToArray().Select(static thing => thing.Label)), "What the queue gets to see");

            // An empty copy uses its things as well, although the backend does not hear of it.
            encoder = Encoder(device);
            encoder.CopyBufferToTexture(new(things.Source), new(things.Picture), new(0));
            commands = Finish(encoder);
            Check.Equal(("", "source picture"), (commands.Commands!.Dump(), string.Join(' ', commands.Commands.Objects.ToArray().Select(static thing => thing.Label))), "What it gets to see of an empty copy");
        }

        AssertClean(backend);
    }

    private static void LostDeviceRecordsNothing()
    {
        // One that is lost while there is an encoder, and one that never worked.
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            GpuCommandEncoder before = Encoder(device), finished = Encoder(device);
            before.ClearBuffer(things.Destination);
            GpuCommandBuffer commands = Finish(finished);
            device.Destroy();
            Use(before, things);
            Use(finished, things);
            Use(Encoder(device), things);
            Check.True(!Encoder(device).IsValid, "A new encoder is invalid.");
            device.Queue.Submit(commands);
            Check.True(!device.CreateQuerySet(new GpuQuerySetDescriptor { Type = GpuQueryType.Occlusion, Count = 1 }).IsValid, "So is a new query set.");
        }

        AssertClean(backend);

        var unplugged = new FakeBackend();
        using GpuInstance late = Open(unplugged);
        GpuAdapter adapter = Request(late)!;
        unplugged.IsUnplugged = true;
        GpuDevice never = Device(adapter);
        Use(Encoder(never), new Things(never));

        static void Use(GpuCommandEncoder encoder, Things things)
        {
            GpuCommandBuffer? commands = null;
            Check.Equal(null, ErrorOf(encoder.Device, () =>
            {
                Array.ForEach(Commands, command => command.Call(encoder, things));
                encoder.BeginComputePass();
                commands = Finish(encoder);
            }), "What the device says");
            Check.True(!commands!.IsValid, "There is nothing to submit.");
        }
    }

    private static void CommandsHoldOnToTheirThings()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var held = new GpuObject?[1];
            Record(device, held, isWrong: false);
            Check.Equal((typeof(GpuCommandEncoder), 2), (held[0]!.GetType(), CountAlive()), "Things that are left while somebody has the encoder");
            FinishHeld(held);
            Check.Equal((typeof(GpuCommandBuffer), 2), (held[0]!.GetType(), CountAlive()), "Things that are left while somebody has the command buffer");
            SubmitHeld(held);
            Check.Equal(2, CountAlive(), "Things that are left while the GPU uses them");
            backend.Finish(1);
            Check.Equal(0, CountAlive(), "Things that are left when it has finished");

            Record(device, held, isWrong: false);
            FinishHeld(held);
            held[0] = null;
            Check.Equal(0, CountAlive(), "Things that are left when the command buffer was dropped");
            Record(device, held, isWrong: false);
            held[0] = null;
            Check.Equal(0, CountAlive(), "Things that are left when the encoder was dropped");
            Record(device, held, isWrong: true);
            Check.Equal((typeof(GpuCommandEncoder), 0), (held[0]!.GetType(), CountAlive()), "Things that are left while somebody has an encoder that is invalid");
            Record(device, held, isWrong: false);
            FinishAndDrop(held);
            Check.Equal((typeof(GpuCommandEncoder), 0), (held[0]!.GetType(), CountAlive()), "Things that are left while somebody has only the encoder, and that is finished");

            int CountAlive()
            {
                instance.Sweep();
                CollectGarbage();
                instance.Sweep();
                return backend.Alive;
            }
        }

        AssertClean(backend);

        // None of these is inlined, so that nothing of this method keeps the things alive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Record(GpuDevice device, GpuObject?[] held, bool isWrong)
        {
            GpuCommandEncoder encoder = Encoder(device);
            encoder.CopyBufferToBuffer(Buffer(device, "", 16, GpuBufferUsage.CopySrc), Buffer(device, "", 16, GpuBufferUsage.CopyDst));
            if (isWrong)
                encoder.PopDebugGroup();
            held[0] = encoder;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void FinishHeld(GpuObject?[] held) => held[0] = Finish((GpuCommandEncoder)held[0]!);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void FinishAndDrop(GpuObject?[] held) => Check.True(Finish((GpuCommandEncoder)held[0]!).IsValid, "The command buffer is valid.");

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void SubmitHeld(GpuObject?[] held)
        {
            var commands = (GpuCommandBuffer)held[0]!;
            commands.Device.Queue.Submit(commands);
            held[0] = null;
        }
    }

    private static void CommandsAllocateNothing()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            long few = Measure(10), many = Measure(10_000);
            Check.Equal(few, many, "The bytes that a frame allocates with 10,000 commands, and with 10");
            Check.True(few < 200, $"These are only the encoder and the command buffer. They have {few} bytes.");

            long Measure(int count)
            {
                long least = long.MaxValue;
                for (int frame = 0; frame < 10; frame++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    GpuCommandEncoder encoder = device.CreateCommandEncoder();
                    for (int recorded = 0; recorded < count; recorded += Commands.Length)
                    {
                        // A pass is an object of its own, and has tests of its own.
                        foreach ((string name, Action<GpuCommandEncoder, Things> call) in Commands)
                        {
                            if (!name.StartsWith("Begin", StringComparison.Ordinal))
                                call(encoder, things);
                        }
                    }

                    device.Queue.Submit(encoder.Finish());
                    backend.Finish(backend.Submitted);
                    instance.Sweep();
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                }

                return least;
            }
        }

        AssertClean(backend);
    }

    private static void QuerySetIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        using (instance)
        {
            foreach ((GpuQueryType type, uint count) in ((GpuQueryType, uint)[])[(GpuQueryType.Occlusion, 1), (GpuQueryType.Timestamp, 2), (GpuQueryType.Occlusion, 4096)])
            {
                GpuQuerySet queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "q", Type = type, Count = count });
                Check.Equal(("q", type, count, true), (queries.Label, queries.Type, queries.Count, queries.IsValid), "The query set");
                Check.Equal(((object)new QuerySetPlan(type, count), "q"), backend.Asked[^1], "What the backend was asked for");
                queries.Destroy();
                queries.Destroy();
                Check.Equal(0, backend.Alive, "Things that are left of it");
            }

            // Some APIs have no empty query sets, and there is nothing to do with one anyway.
            int asked = backend.Asked.Count;
            GpuQuerySet none = device.CreateQuerySet(new GpuQuerySetDescriptor { Type = GpuQueryType.Occlusion, Count = 0 });
            Check.Equal((true, 0u, asked), (none.IsValid, none.Count, backend.Asked.Count), "Whether an empty one is valid, how many queries it has, and what the backend was asked for");
            none.Destroy();
        }

        AssertClean(backend);
    }

    private static void QuerySetsMayFail()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuQuerySet? queries = null;
            Check.Equal(
                "The query set \"q\" could not be created. It has 4097 queries, and there can be no more than 4096.",
                ErrorOf(device, () => queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "q", Type = GpuQueryType.Occlusion, Count = 4097 })),
                "What the device says of too many queries");
            Check.Equal((false, 4097u, 0), (queries!.IsValid, queries.Count, backend.Asked.Count), "Whether it is valid, how many queries it claims to have, and what the backend was asked for");
            Check.Equal(null, ErrorOf(device, queries.Destroy), "What is wrong with destroying it");

            // To a page, it is as if there were no such type.
            Check.Equal(null, ErrorOf(device, () => Check.Throws<ArgumentException>(
                () => device.CreateQuerySet(new GpuQuerySetDescriptor { Type = GpuQueryType.Timestamp, Count = 4097 }), "A query set for timestamps")), "What the device says of that");
            Check.Throws<ArgumentNullException>(() => device.CreateQuerySet(null!), "No descriptor");

            backend.Failure = CreationFailure.OutOfMemory;
            Check.Equal(
                "The query set \"q\" could not be created. There is not enough memory.",
                ErrorOf(device, () => queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "q", Type = GpuQueryType.Occlusion, Count = 1 }), GpuErrorFilter.OutOfMemory),
                "What the device says without memory");
            Check.True(!queries.IsValid, "It is invalid.");
        }

        AssertClean(backend);
    }

    private static void TestBackendNoticesMistakes()
    {
        foreach ((string complaint, QuerySetPlan plan) in ((string, QuerySetPlan)[])
        [
            ("", new QuerySetPlan(GpuQueryType.Occlusion, 4096)),
            ("q was to have 0 queries.", new QuerySetPlan(GpuQueryType.Occlusion, 0)),
            ("q was to have 4097 queries.", new QuerySetPlan(GpuQueryType.Occlusion, 4097)),
            ("q was to be for timestamps on a device that has none.", new QuerySetPlan(GpuQueryType.Timestamp, 1)),
        ])
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                Thing.Make(device, "q", plan, static (backend, plan, label) => backend.CreateQuerySet(plan, label));
                Check.Equal(complaint, string.Join(' ', backend.Complaints), "Complaints of the backend");
            }
        }
    }

    /// <summary>What the commands of these tests use. The labels say what each of them is good for.</summary>
    /// <param name="other">A device that others of these belong to.</param>
    private sealed class Things(GpuDevice device, GpuDevice? other = null)
    {
        private const GpuBufferUsage AnyCopy = GpuBufferUsage.CopySrc | GpuBufferUsage.CopyDst;

        public GpuBuffer Source { get; } = Buffer(device, "source", 64, GpuBufferUsage.CopySrc);

        public GpuBuffer Destination { get; } = Buffer(device, "destination", 64, GpuBufferUsage.CopyDst);

        public GpuBuffer Both { get; } = Buffer(device, "both", 64, AnyCopy);

        public GpuBuffer Small { get; } = Buffer(device, "small", 16, GpuBufferUsage.CopyDst);

        /// <summary>For three answers, if these begin at 256.</summary>
        public GpuBuffer Results { get; } = Buffer(device, "results", 280, GpuBufferUsage.QueryResolve);

        /// <summary>As large as a buffer can be.</summary>
        public GpuBuffer Large { get; } = Buffer(device, "large", device.Limits.MaxBufferSize, GpuBufferUsage.QueryResolve);

        public GpuTexture Picture { get; } = device.CreateTexture(new GpuTextureDescriptor { Label = "picture", Size = new(16, 16), Format = GpuTextureFormat.Rgba8Unorm, Usage = GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst });

        public GpuTexture Copy { get; } = device.CreateTexture(new GpuTextureDescriptor { Label = "copy", Size = new(16, 16), Format = GpuTextureFormat.Rgba8Unorm, Usage = GpuTextureUsage.CopyDst });

        public GpuRenderPassColorAttachment Attachment { get; } = new()
        {
            View = device.CreateTexture(new() { Label = "attachment", Size = new(16, 16), Format = GpuTextureFormat.Rgba8Unorm, Usage = GpuTextureUsage.RenderAttachment }).CreateView(new() { Label = "attachment view" }),
            LoadOp = GpuLoadOp.Clear,
            StoreOp = GpuStoreOp.Store,
        };

        public GpuQuerySet Queries { get; } = CreateQueries(device, "queries", 4);

        public GpuQuerySet NoQueries { get; } = CreateQueries(device, "none", 0);

        /// <summary>One that could not be created. It would have been large enough.</summary>
        public GpuBuffer Broken { get; } = MakeBroken(device, () => Buffer(device, "broken", 64, GpuBufferUsage.MapRead | GpuBufferUsage.QueryResolve | AnyCopy));

        public GpuQuerySet BrokenQueries { get; } = MakeBroken(device, () => CreateQueries(device, "broken", 4097));

        public GpuBuffer Foreign { get; } = Buffer(other ?? device, "foreign", 64, GpuBufferUsage.QueryResolve | AnyCopy);

        public GpuQuerySet ForeignQueries { get; } = CreateQueries(other ?? device, "foreign", 4);

        private static GpuQuerySet CreateQueries(GpuDevice device, string label, uint count) =>
            device.CreateQuerySet(new GpuQuerySetDescriptor { Label = label, Type = GpuQueryType.Occlusion, Count = count });

        private static T MakeBroken<T>(GpuDevice device, Func<T> create)
            where T : GpuResource
        {
            T? thing = null;
            ErrorOf(device, () => thing = create());
            return thing!;
        }
    }
}
