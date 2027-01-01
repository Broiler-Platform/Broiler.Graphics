using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What compute passes, render passes and render bundles have in common: bind groups, immediate data, and how they end.</summary>
internal static class PassTests
{
    /// <summary>What a command can need.</summary>
    private sealed class Things(GpuDevice device)
    {
        public PassThings Make { get; } = new(device);

        public GpuBuffer Buffer { get; } = new PassThings(device).Buffer("buffer");

        public GpuBindGroup Group { get; } = new PassThings(device) is var make ? make.Group("group", (DynamicUniform, new GpuBufferBinding(make.Buffer("uniforms"), 0, 256))) : null!;

        public GpuTextureView Target { get; } = View(new PassThings(device).Texture("target"));

        public GpuQuerySet Queries { get; } = new PassThings(device).Queries("queries");

        public GpuRenderBundle Bundle { get; } = Bundles(device).Finish(new() { Label = "bundle" });

        public static GpuRenderBundleEncoder Bundles(GpuDevice device) => device.CreateRenderBundleEncoder(new() { Label = "b", ColorFormats = [Any] });

        public GpuComputePassEncoder BeginCompute(GpuCommandEncoder encoder) => encoder.BeginComputePass(new() { Label = "p" });

        public GpuRenderPassEncoder BeginRender(GpuCommandEncoder encoder) => encoder.BeginRenderPass(new() { Label = "p", ColorAttachments = [Color(Target)], OcclusionQuerySet = Queries });
    }

    /// <summary>A command.</summary>
    private sealed record Command<T>(string Name, Action<T, Things> Call)
        where T : GpuEncoder;

    // Every command, and nothing wrong with any of them if they come in this order.

    private static Command<GpuBindingEncoder>[] CommonCommands { get; } =
    [
        new(nameof(GpuBindingEncoder.PushDebugGroup), static (encoder, things) => encoder.PushDebugGroup("group")),
        new(nameof(GpuBindingEncoder.InsertDebugMarker), static (encoder, things) => encoder.InsertDebugMarker("mark")),
        new(nameof(GpuBindingEncoder.PopDebugGroup), static (encoder, things) => encoder.PopDebugGroup()),
        new(nameof(GpuBindingEncoder.SetBindGroup), static (encoder, things) => encoder.SetBindGroup(0, things.Group, 256)),
        new(nameof(GpuBindingEncoder.SetImmediates), static (encoder, things) => encoder.SetImmediates(0, [1, 2, 3, 4])),
    ];

    private static Command<GpuComputePassEncoder>[] ComputeCommands { get; } =
    [
        .. CommonCommands.Select(static command => new Command<GpuComputePassEncoder>(command.Name, (encoder, things) => command.Call(encoder, things))),
        new(nameof(GpuComputePassEncoder.SetPipeline), static (encoder, things) => encoder.SetPipeline(things.Make.Compute("pipeline", things.Group))),
        new(nameof(GpuComputePassEncoder.DispatchWorkgroups), static (encoder, things) => encoder.DispatchWorkgroups(1)),
        new(nameof(GpuComputePassEncoder.DispatchWorkgroupsIndirect), static (encoder, things) => encoder.DispatchWorkgroupsIndirect(things.Buffer, 0)),
    ];

    private static Command<GpuRenderEncoder>[] DrawCommands { get; } =
    [
        .. CommonCommands.Select(static command => new Command<GpuRenderEncoder>(command.Name, (encoder, things) => command.Call(encoder, things))),
        new(nameof(GpuRenderEncoder.SetPipeline), static (encoder, things) => encoder.SetPipeline(things.Make.Render("pipeline", things.Group))),
        new(nameof(GpuRenderEncoder.SetIndexBuffer), static (encoder, things) => encoder.SetIndexBuffer(things.Buffer, GpuIndexFormat.Uint16)),
        new(nameof(GpuRenderEncoder.SetVertexBuffer), static (encoder, things) => encoder.SetVertexBuffer(0, things.Buffer)),
        new(nameof(GpuRenderEncoder.Draw), static (encoder, things) => encoder.Draw(3)),
        new(nameof(GpuRenderEncoder.DrawIndexed), static (encoder, things) => encoder.DrawIndexed(3)),
        new(nameof(GpuRenderEncoder.DrawIndirect), static (encoder, things) => encoder.DrawIndirect(things.Buffer, 0)),
        new(nameof(GpuRenderEncoder.DrawIndexedIndirect), static (encoder, things) => encoder.DrawIndexedIndirect(things.Buffer, 0)),
    ];

    private static Command<GpuRenderPassEncoder>[] RenderCommands { get; } =
    [
        .. DrawCommands.Select(static command => new Command<GpuRenderPassEncoder>(command.Name, (encoder, things) => command.Call(encoder, things))),
        new(nameof(GpuRenderPassEncoder.SetViewport), static (encoder, things) => encoder.SetViewport(0, 0, 1, 1, 0, 1)),
        new(nameof(GpuRenderPassEncoder.SetScissorRect), static (encoder, things) => encoder.SetScissorRect(0, 0, 1, 1)),
        new(nameof(GpuRenderPassEncoder.SetBlendConstant), static (encoder, things) => encoder.SetBlendConstant(new(1, 2, 3, 4))),
        new(nameof(GpuRenderPassEncoder.SetStencilReference), static (encoder, things) => encoder.SetStencilReference(5)),
        new(nameof(GpuRenderPassEncoder.BeginOcclusionQuery), static (encoder, things) => encoder.BeginOcclusionQuery(1)),
        new(nameof(GpuRenderPassEncoder.EndOcclusionQuery), static (encoder, things) => encoder.EndOcclusionQuery()),
        new(nameof(GpuRenderPassEncoder.ExecuteBundles), static (encoder, things) => encoder.ExecuteBundles(things.Bundle)),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a pass or a bundle that has ended takes no command any more, and each one is an error at once", EndedPassTakesNothing));
        tests.Add(("however many commands of a pass are wrong, there is one error for the first of them", FirstWrongCommandCounts));
        tests.Add(("each rule for bind groups and immediate data can be broken alone, in every kind of pass and in bundles", BindingsFollowTheRules));
        tests.Add(("a stage cannot reach the same memory twice if it can write there", WritableBindingsDoNotOverlap));
        tests.Add(("the size of a buffer counts at each draw and dispatch, if the layout leaves that open", OpenSizesAreChecked));
        tests.Add(("immediate data has to be set where a shader reads it", ImmediatesAreComplete));
        tests.Add(("each rule for times can be broken alone, and what comes nearest to that is right", TimesFollowTheRules));
        tests.Add(("what is destroyed can still be used in a pass, and then the queue refuses it, even if nothing draws with it", DestroyedThingsAreRecorded));
        tests.Add(("a pass or a bundle holds on to what it uses", PassesHoldOnToTheirThings));
        tests.Add(("on a lost device passes and bundles do nothing, and nobody says why", LostDeviceRecordsNothing));
        tests.Add(("a wrong argument is no error of the device", WrongArgumentsThrow));
    }

    private static void EndedPassTakesNothing()
    {
        AssertKnown(ComputeCommands, nameof(GpuComputePassEncoder.End));
        AssertKnown(RenderCommands, nameof(GpuRenderPassEncoder.End));
        AssertKnown(DrawCommands.Select(static command => new Command<GpuRenderBundleEncoder>(command.Name, (encoder, things) => command.Call(encoder, things))), nameof(GpuRenderBundleEncoder.Finish));

        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var things = new Things(device);
            GpuRenderBundleEncoder bundles = Things.Bundles(device);
            GpuRenderBundle? bundle = null;
            Array.ForEach(DrawCommands, command => command.Call(bundles, things));
            Check.Equal(null, ErrorOf(device, () => bundle = bundles.Finish()), "What is wrong with the bundle");
            Assert(DrawCommands, bundles, "render bundle encoder \"b\"");
            Check.Equal("The render bundle \"again\" could not be created. The render bundle encoder \"b\" was finished before.", ErrorOf(device, () =>
                Check.True(!bundles.Finish(new() { Label = "again" }).IsValid, "There is no second bundle.")), "What the device says if it is finished again");

            string dump = things.Make.Run(backend, encoder =>
            {
                GpuComputePassEncoder compute = things.BeginCompute(encoder);
                Array.ForEach(ComputeCommands, command => command.Call(compute, things));
                compute.End();
                Assert(ComputeCommands, compute, "compute pass \"p\"");
                Check.Equal("The compute pass \"p\" cannot end. It has ended before.", ErrorOf(device, compute.End), "What the device says if it ends again");

                // That does no harm to what comes after it.
                Check.True(compute.IsValid && encoder.IsValid, "The pass is still valid, and so is the encoder.");
                GpuRenderPassEncoder render = things.BeginRender(encoder);
                Check.Equal("The compute pass \"p\" cannot end. It has ended before.", ErrorOf(device, compute.End), "What it says while another pass is open");
                Array.ForEach(RenderCommands, command => command.Call(render, things));

                // That its encoder was finished once more does no harm to the bundle.
                render.ExecuteBundles(bundle!);
                render.End();
                Assert(RenderCommands, render, "render pass \"p\"");
                Check.Equal("The render pass \"p\" cannot end. It has ended before.", ErrorOf(device, render.End), "What it says if this one ends again");
            });
            Check.Equal((2, 8), (dump.Split("Dispatch").Length - 1, dump.Split(" Draw").Length - 1), "The dispatches and draws that have reached the backend");

            void Assert<T>(Command<T>[] commands, T encoder, string name)
                where T : GpuEncoder
            {
                foreach (Command<T> command in commands)
                    Check.Equal($"The {name} was finished before, so it does not take {command.Name} any more.", ErrorOf(device, () => command.Call(encoder, things)), $"What the device says of {command.Name}");
            }
        }

        AssertClean(backend);

        static void AssertKnown<T>(IEnumerable<Command<T>> commands, string end)
            where T : GpuEncoder => Check.Equal(
                string.Join(' ', typeof(T)
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(method => method.DeclaringType!.IsAssignableTo(typeof(GpuEncoder)) && method.Name != end)
                    .Select(static method => method.Name)
                    .Distinct()
                    .Order()),
                string.Join(' ', commands.Select(static command => command.Name).Order()),
                $"The commands of a {typeof(T).Name} that these tests know");
    }

    private static void FirstWrongCommandCounts()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            Check.Equal("The command buffer \"c\" could not be created. Command 3 of the render pass \"p\", DrawIndexed, is wrong. No index buffer is set.", things.Make.FindProblem(encoder =>
            {
                encoder.ClearBuffer(things.Buffer);
                GpuRenderPassEncoder pass = things.BeginRender(encoder);
                pass.SetPipeline(things.Make.Render("r", []));
                pass.Draw(1);
                Check.True(pass.IsValid, "The pass is valid as long as nothing is wrong.");
                pass.DrawIndexed(1);
                Check.Equal((false, true), (pass.IsValid, encoder.IsValid), "Whether the pass is valid then, and the encoder");

                // Whatever comes now makes no difference, and has no errors of its own.
                Array.ForEach(RenderCommands, command => command.Call(pass, things));
                pass.SetBindGroup(9, null);
                pass.SetVertexBuffer(9, null);
                pass.SetIndexBuffer(things.Buffer, GpuIndexFormat.Uint32, 1);
                pass.SetViewport(0, 0, -1, 0, 0, 0);
                pass.SetScissorRect(9, 9, 99, 99);
                pass.BeginOcclusionQuery(99);
                pass.EndOcclusionQuery();
                pass.EndOcclusionQuery();
                pass.Draw(1);
                pass.End();
                Check.True(!encoder.IsValid, "The encoder is invalid as soon as the pass has ended.");

                // A wrong encoder still has passes. They take commands like any other, and what is wrong in them comes too late.
                GpuComputePassEncoder next = things.BeginCompute(encoder);
                Array.ForEach(ComputeCommands, command => command.Call(next, things));
                next.PopDebugGroup();
                Check.True(!next.IsValid, "This pass is invalid as well.");
                next.End();
            }), "What the device says of all this");

            // A bundle has its error when it is finished.
            CommandStreamPool streams = device.Resources!.Streams;
            CommandStream stream = streams.Rent();
            streams.Return(stream);
            GpuRenderBundleEncoder bundles = Things.Bundles(device);
            Check.Equal(null, ErrorOf(device, () =>
            {
                bundles.InsertDebugMarker("");
                bundles.Draw(1);
                bundles.PopDebugGroup();
            }), "What the device says of a bundle before that");

            // Its memory is free for others at once.
            Check.True(streams.Rent() == stream && stream.Dump() == "", "The stream of a wrong bundle is free, and empty.");
            streams.Return(stream);
            Check.Equal("The render bundle \"c\" could not be created. Command 2 of the render bundle encoder \"b\", Draw, is wrong. No pipeline is set.", ErrorOf(device, () =>
            {
                GpuRenderBundle bundle = bundles.Finish(new() { Label = "c" });
                Check.Equal((false, false, null), (bundle.IsValid, bundles.IsValid, bundle.Commands), "The bundle, its encoder, and the commands");
            }), "What the device says then");

            // Nothing is left open when a pass ends.
            Check.Equal("The command buffer \"c\" could not be created. The compute pass \"p\" has debug groups that are still open. Their number is 2.", things.Make.FindProblem(encoder =>
            {
                encoder.PushDebugGroup("outside");
                GpuComputePassEncoder pass = things.BeginCompute(encoder);
                pass.PushDebugGroup("one");
                pass.PushDebugGroup("two");
                pass.End();
                encoder.PopDebugGroup();
            }), "What the device says of debug groups that do not end in their pass");
            Check.Equal("The command buffer \"c\" could not be created. Command 1 of the render pass \"p\", PopDebugGroup, is wrong. No debug group is open.", things.Make.FindProblem(encoder =>
            {
                encoder.PushDebugGroup("outside");
                GpuRenderPassEncoder pass = things.BeginRender(encoder);
                pass.PopDebugGroup();
                pass.End();
            }), "What it says if one of them ends that began outside");
            Check.Equal("The render bundle \"c\" could not be created. The render bundle encoder \"b\" has debug groups that are still open. Their number is 1.", ErrorOf(device, () =>
            {
                GpuRenderBundleEncoder open = Things.Bundles(device);
                open.PushDebugGroup("one");
                Check.True(!open.Finish(new() { Label = "c" }).IsValid, "This bundle is invalid as well.");
            }), "What it says of those in a bundle");
        }

        AssertClean(backend);
    }

    /// <summary>The kinds of encoders that take bind groups.</summary>
    private static readonly string[] Kinds = ["compute pass", "render pass", "render bundle encoder"];

    /// <summary>Records something in an encoder of some kind, and ends that.</summary>
    /// <returns>What the device says. Null if nothing is wrong, and then the backend has carried it out.</returns>
    private static string? FindProblem(GpuDevice device, FakeDevice backend, string kind, Action<GpuBindingEncoder> record)
    {
        var make = new PassThings(device);
        GpuTextureView target = View(make.Texture("target"));
        GpuRenderBundle? bundle = null;
        if (kind == Kinds[2])
        {
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new() { Label = "p", ColorFormats = [Any] });
            Check.Equal(null, ErrorOf(device, () => record(bundles)), "What the device says before the bundle is finished");
            if (ErrorOf(device, () => bundle = bundles.Finish(new() { Label = "c" })) is { } problem)
                return problem.Replace("The render bundle \"c\"", "The command buffer \"c\"", StringComparison.Ordinal);
        }

        GpuCommandEncoder encoder = make.Encoder();
        Check.Equal(null, ErrorOf(device, () =>
        {
            if (kind == Kinds[0])
            {
                GpuComputePassEncoder pass = encoder.BeginComputePass(new() { Label = "p" });
                record(pass);
                pass.End();
            }
            else
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { Label = "p", ColorAttachments = [Color(target)] });
                if (bundle is null)
                    record(pass);
                else
                    pass.ExecuteBundles(bundle);
                pass.End();
            }
        }), "What the device says before the encoder is finished");

        GpuCommandBuffer? commands = null;
        string? error = ErrorOf(device, () => commands = encoder.Finish(new() { Label = "c" }));
        if (error is null)
            Check.Equal(null, ErrorOf(device, () => device.Queue.Submit(commands!)), "What the queue says");
        backend.Finish(backend.Submitted);
        return error;
    }

    /// <summary>Two pipelines with the same layout, one for each kind of pass.</summary>
    private sealed record Pipelines(GpuComputePipeline Compute, GpuRenderPipeline Render)
    {
        /// <summary>Two that take some bind groups, and do nothing with them.</summary>
        public static Pipelines Idle(PassThings make, string label, params GpuBindGroup?[] groups) => new(make.Compute(label, groups), make.Render(label, groups));

        /// <param name="body">What the shader for computing does, and the one for fragments.</param>
        public static Pipelines Create(PassThings make, string label, GpuPipelineLayout? layout, string declarations, string body) => new(
            make.Compute(label, layout, $"{declarations} @compute @workgroup_size(1) fn main() {{ {body} }}"),
            make.Render(label, layout, code: $"{declarations} @vertex fn v() -> @builtin(position) vec4f {{ return vec4f(); }} @fragment fn f() {{ {body} }}"));

        /// <summary>Sets the one that fits the encoder.</summary>
        public void Set(GpuBindingEncoder encoder)
        {
            (encoder as GpuComputePassEncoder)?.SetPipeline(Compute);
            (encoder as GpuRenderEncoder)?.SetPipeline(Render);
        }

        /// <summary>Has the shaders run that are set.</summary>
        public static void Run(GpuBindingEncoder encoder)
        {
            (encoder as GpuComputePassEncoder)?.DispatchWorkgroups(1);
            (encoder as GpuRenderEncoder)?.Draw(3);
        }
    }

    /// <summary>A rule for what all three kinds of encoders take.</summary>
    /// <param name="Command">The command that is wrong. Null if it is the one that has the shaders run.</param>
    /// <param name="Problem">What the device says of it.</param>
    /// <param name="Wrong">Breaks this rule and no other, with the last command.</param>
    /// <param name="Right">Does something that differs only a little, and is right.</param>
    private sealed record Rule(string? Command, string Problem, Action<GpuBindingEncoder> Wrong, Action<GpuBindingEncoder> Right);

    private static void AssertRules(GpuDevice device, FakeDevice backend, params Rule[] rules)
    {
        foreach (string kind in Kinds)
        {
            foreach (Rule rule in rules)
            {
                string command = rule.Command ?? (kind == Kinds[0] ? nameof(GpuComputePassEncoder.DispatchWorkgroups) : nameof(GpuRenderEncoder.Draw));
                string? problem = FindProblem(device, backend, kind, rule.Wrong);
                int number = 0;
                while (problem?.Contains($" Command {number} ", StringComparison.Ordinal) == false && number < 9)
                    number++;
                Check.Equal($"The command buffer \"c\" could not be created. Command {number} of the {kind} \"p\", {command}, is wrong. {rule.Problem}", problem, "What the device says");
                Check.Equal(null, FindProblem(device, backend, kind, rule.Right), $"What is wrong in a {kind} with the counterpart to \"{rule.Problem}\"");
            }
        }
    }

    private static void BindingsFollowTheRules()
    {
        const string Group = nameof(GpuBindingEncoder.SetBindGroup), Immediates = nameof(GpuBindingEncoder.SetImmediates);
        var (instance, device, backend) = OpenDevice(limits: new GpuSupportedLimits { MinUniformBufferOffsetAlignment = 64, MinStorageBufferOffsetAlignment = 128 });
        var (elsewhere, other, otherBackend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), second = make.Buffer("second");
            GpuBindGroup plain = make.Group("plain", (Uniform, buffer)), same = make.Group("same", (Uniform, second)), reading = make.Group("reading", (StorageRead, buffer)), nothing = make.Group("nothing");
            GpuBindGroup moving = make.Group("moving", (Uniform, make.Buffer("third")), (DynamicUniform, new GpuBufferBinding(buffer, 0, 256)), (DynamicStorage, new GpuBufferBinding(second, 256, 256)));
            GpuBindGroup broken = make.Broken(static make => make.Group("broken", (Uniform, make.Buffer("b", GpuBufferUsage.CopyDst)))), foreign = new PassThings(other) is var there ? there.Group("foreign", (Uniform, there.Buffer("b"))) : null!;
            Pipelines one = Pipelines.Idle(make, "one", plain), last = Pipelines.Idle(make, "last", nothing, null, null, plain), none = Pipelines.Idle(make, "none");
            Pipelines brokenOnes = new(make.Broken(static make => make.Compute("broken", null, "x")), make.Broken(static make => make.Render("broken", null, code: "x"))), foreignOnes = Pipelines.Idle(there, "foreign");

            // It has the same bindings as the layout above. But it belongs to these pipelines, and to no others.
            const string Declaration = "@group(0) @binding(0) var<uniform> u : vec4f;";
            Pipelines own = Pipelines.Create(make, "own", null, Declaration, "_ = u;");
            GpuBindGroup Own(GpuBindingEncoder encoder, Pipelines pipelines) => make.Group("g", encoder is GpuComputePassEncoder ? pipelines.Compute.GetBindGroupLayout(0) : pipelines.Render.GetBindGroupLayout(0), buffer);
            string wrongLayout(string group, string pipeline) => $"The bind group \"{group}\" is set as bind group 0, and its layout is not the one that the PIPELINE \"{pipeline}\" has there.";

            AssertRules(
                device, backend,
                new(Group, "There is no bind group 4, because maxBindGroups is 4.", e => e.SetBindGroup(4, plain), e => e.SetBindGroup(3, plain)),
                new(Group, "There is no bind group 4294967295, because maxBindGroups is 4.", e => e.SetBindGroup(uint.MaxValue, null), e => e.SetBindGroup(0, null)),
                new(Group, "The bind group \"broken\" is invalid.", e => e.SetBindGroup(0, broken), e => e.SetBindGroup(0, plain)),
                new(Group, "The bind group \"foreign\" belongs to another device.", e => e.SetBindGroup(0, foreign), e => e.SetBindGroup(0, plain)),
                new(Group, "The number of dynamic offsets is 1, and for the bind group \"moving\" it has to be 2.", e => e.SetBindGroup(0, moving, 0), e => e.SetBindGroup(0, moving, 0, 0)),
                new(Group, "The number of dynamic offsets is 3, and for the bind group \"moving\" it has to be 2.", e => e.SetBindGroup(0, moving, 0, 0, 0), e => e.SetBindGroup(0, moving, [0, 0])),
                new(Group, "The number of dynamic offsets is 1, and for the bind group \"plain\" it has to be 0.", e => e.SetBindGroup(0, plain, 0), e => e.SetBindGroup(0, plain)),
                new(Group, "The number of dynamic offsets is 1, and without a group it has to be 0.", e => e.SetBindGroup(0, null, 0), e => e.SetBindGroup(0, null)),
                new(Group, "The dynamic offset for binding 1 is 32, and that has to be a multiple of minUniformBufferOffsetAlignment, which is 64.", e => e.SetBindGroup(0, moving, 32, 0), e => e.SetBindGroup(0, moving, 64, 0)),
                new(Group, "The dynamic offset for binding 2 is 64, and that has to be a multiple of minStorageBufferOffsetAlignment, which is 128.", e => e.SetBindGroup(0, moving, 0, 64), e => e.SetBindGroup(0, moving, 0, 128)),
                new(
                    Group, "Binding 1 of the bind group \"moving\" has 256 bytes from 0 on, and with the dynamic offset 832 they go beyond the end of the buffer \"buffer\", which has 1024.",
                    e => e.SetBindGroup(0, moving, 832, 0), e => e.SetBindGroup(0, moving, 768, 0)),
                new(
                    Group, "Binding 2 of the bind group \"moving\" has 256 bytes from 256 on, and with the dynamic offset 640 they go beyond the end of the buffer \"second\", which has 1024.",
                    e => e.SetBindGroup(0, moving, 0, 640), e => e.SetBindGroup(0, moving, 0, 512)),
                new(
                    Group, "Binding 2 of the bind group \"moving\" has 256 bytes from 256 on, and with the dynamic offset 4294967168 they go beyond the end of the buffer \"second\", which has 1024.",
                    e => e.SetBindGroup(0, moving, 0, uint.MaxValue - 127), e => e.SetBindGroup(0, moving, 0, 512)),

                new(Immediates, "The immediate data begins at 2, and that has to be a multiple of 4.", e => e.SetImmediates(2, [1, 2, 3, 4]), e => e.SetImmediates(4, [1, 2, 3, 4])),
                new(Immediates, "There are 4 bytes of immediate data from 64 on, and maxImmediateSize is 64.", e => e.SetImmediates(64, [1, 2, 3, 4]), e => e.SetImmediates(60, [1, 2, 3, 4])),
                new(Immediates, "There are 68 bytes of immediate data from 0 on, and maxImmediateSize is 64.", e => e.SetImmediates(0, new byte[68]), e => e.SetImmediates(0, new byte[64])),
                new(Immediates, "There are 0 bytes of immediate data from 68 on, and maxImmediateSize is 64.", e => e.SetImmediates(68, []), e => e.SetImmediates(64, [])),
                new(Immediates, "There are 4 bytes of immediate data from 4294967292 on, and maxImmediateSize is 64.", e => e.SetImmediates(uint.MaxValue - 3, [1, 2, 3, 4]), e => e.SetImmediates(0, [1, 2, 3, 4])),

                new(null, "No pipeline is set.", static e => Pipelines.Run(e), e => Run(e, none)));

            foreach (string kind in Kinds)
            {
                string pipeline = kind == Kinds[0] ? "compute pipeline" : "render pipeline";
                string command = kind == Kinds[0] ? nameof(GpuComputePassEncoder.DispatchWorkgroups) : nameof(GpuRenderEncoder.Draw);
                Assert("SetPipeline", "The PIPELINE \"broken\" is invalid.", brokenOnes.Set);
                Assert("SetPipeline", "The PIPELINE \"foreign\" belongs to another device.", foreignOnes.Set);
                Assert(command, "The PIPELINE \"one\" takes a bind group 0, and there is none.", e => Run(e, one));
                Assert(command, "The PIPELINE \"one\" takes a bind group 0, and there is none.", e => Run(e, one, plain, null), e => e.SetBindGroup(0, plain), e => e.SetBindGroup(0, null), Pipelines.Run);
                Assert(command, "The PIPELINE \"last\" takes a bind group 3, and there is none.", e => Run(e, last, plain, plain, plain));
                Assert(null, null, e => Run(e, one, plain));
                Assert(null, null, e => Run(e, one, plain), e => e.SetBindGroup(0, null), e => e.SetBindGroup(0, same), Pipelines.Run);
                Assert(command, wrongLayout("reading", "one"), e => Run(e, one, reading));
                Assert(command, wrongLayout("nothing", "one"), e => Run(e, one, nothing));

                // An equal layout is as good as the same one. Where the pipeline has nothing, anything can be.
                Assert(null, null, e => Run(e, one, same));
                Assert(null, null, e => Run(e, last, reading, reading, null, same));

                // A layout that comes out of a pipeline goes with this one alone.
                Assert(null, null, e => Run(e, own, Own(e, own)));
                Assert(command, $"{wrongLayout("plain", "own")} It finds its layouts by itself, so only what its GetBindGroupLayout gives fits.", e => Run(e, own, plain));
                Assert(command, $"{wrongLayout("g", "one")} That layout comes from a pipeline that finds its layouts by itself, and fits no other one.", e => Run(e, one, Own(e, own)));

                // What a pipeline gives out of a layout that the application has made is as good as that, dynamic offsets included.
                Pipelines both = Pipelines.Idle(make, "both", moving);
                Assert(null, null, encoder =>
                {
                    GpuBindGroupLayout layout = kind == Kinds[0] ? both.Compute.GetBindGroupLayout(0) : both.Render.GetBindGroupLayout(0);
                    both.Set(encoder);
                    encoder.SetBindGroup(0, make.Group("g", layout, second, new GpuBufferBinding(buffer, 0, 256), new GpuBufferBinding(make.Buffer("fourth"), 0, 256)), 64, 128);
                    Pipelines.Run(encoder);
                });
                Pipelines twin = Pipelines.Create(make, "twin", null, Declaration, "_ = u;");
                Assert(command, $"{wrongLayout("g", "twin")} It finds its layouts by itself, so only what its GetBindGroupLayout gives fits.", e => Run(e, twin, Own(e, own)));

                void Assert(string? wrongCommand, string? problem, params Action<GpuBindingEncoder>[] steps)
                {
                    string? found = FindProblem(device, backend, kind, encoder => Array.ForEach(steps, step => step(encoder)));
                    string? expected = problem is null ? null : $", {wrongCommand}, is wrong. {problem.Replace("PIPELINE", pipeline, StringComparison.Ordinal)}";
                    Check.Equal(expected, found?[Math.Max(0, found.IndexOf(", ", StringComparison.Ordinal))..], $"What the device says of a {kind}");
                }
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);

        static void Run(GpuBindingEncoder encoder, Pipelines pipelines, params GpuBindGroup?[] groups)
        {
            pipelines.Set(encoder);
            foreach ((int index, GpuBindGroup? group) in groups.Index())
                encoder.SetBindGroup((uint)index, group);
            Pipelines.Run(encoder);
        }
    }

    private static void WritableBindingsDoNotOverlap()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), second = make.Buffer("second");
            GpuTexture texture = make.Texture("texture", layers: 2, levels: 2);
            GpuBindGroupLayoutEntry computing = Storage with { Visibility = GpuShaderStage.Compute }, drawing = Storage with { Visibility = GpuShaderStage.Fragment };
            string overlap(string thing, string first = "binding 0 of group 0", string other = "binding 1 of group 0") => $"B{first[1..]} and {other} have a part of the {thing} in common, and a shader can write there.";

            // Two parts of a buffer may touch, but nothing in one may be in the other.
            Assert(null, make.Group("g", (Storage, Part(buffer, 0, 256)), (Storage, Part(buffer, 256, 256))));
            Assert(null, make.Group("g", (Storage, Part(buffer, 256, 256)), (Storage, Part(buffer, 0, 256))));
            Assert(overlap("buffer \"buffer\""), make.Group("g", (Storage, Part(buffer, 0, 256)), (Storage, Part(buffer, 0, 256))));
            Assert(overlap("buffer \"buffer\""), make.Group("g", (Storage, Part(buffer, 0, 260)), (Storage, Part(buffer, 256, 256))));
            Assert(overlap("buffer \"buffer\""), make.Group("g", (Storage, Part(buffer, 256, 256)), (Storage, buffer)));
            Assert(null, make.Group("g", (Storage, buffer), (Storage, second)));
            Assert(overlap("buffer \"buffer\"", "binding 0 of group 0", "binding 2 of group 1"), make.Group("g", (Storage, buffer)), make.Group("h", (Storage, second), (Uniform, make.Buffer("third")), (Storage, buffer)));

            // The dynamic offsets count, and so does where the binding begins without them.
            GpuBindGroup moving = make.Group("g", (DynamicUniform, Part(second, 0, 256)), (DynamicStorage, Part(buffer, 256, 256)), (Storage, Part(buffer, 512, 256)));
            AssertMoving(null, 0);
            AssertMoving(overlap("buffer \"buffer\"", "binding 1 of group 0", "binding 2 of group 0"), 256);
            AssertMoving(null, 512);
            GpuBindGroup first = make.Group("g", (DynamicStorage, Part(buffer, 0, 256)), (Storage, Part(buffer, 256, 256)));
            AssertSteps(null, Pipelines.Idle(make, "p", first), encoder => encoder.SetBindGroup(0, first, 0));
            AssertSteps(overlap("buffer \"buffer\""), Pipelines.Idle(make, "p", first), encoder => encoder.SetBindGroup(0, first, 256));

            // Two stages may reach the same memory, as long as none of them sees both.
            Assert(null, make.Group("g", (computing, buffer), (drawing, buffer)));
            Assert(overlap("buffer \"buffer\""), make.Group("g", (computing, buffer), (Storage, buffer)));
            Assert(overlap("buffer \"buffer\"", "binding 1 of group 0", "binding 2 of group 0"), make.Group("g", (computing, buffer), (drawing, buffer), (drawing, buffer)));

            // In a texture, these are mip levels and layers.
            Assert(null, make.Group("g", (TextureWrite, View(texture)), (TextureWrite, View(texture, 1))));
            Assert(null, make.Group("g", (TextureReadWrite, View(texture)), (TextureReadWrite, View(texture, 0, 1))));
            Assert(overlap("texture \"texture\""), make.Group("g", (TextureWrite, View(texture, 1, 1)), (TextureWrite, View(texture, 1, 1))));
            Assert(overlap("texture \"texture\""), make.Group("g", (TextureReadWrite, View(texture)), (TextureReadWrite, View(texture))));
            Assert(overlap("texture \"texture\""), make.Group("g", (TextureWrite, View(texture)), (TextureReadWrite, View(texture))));
            Assert(null, make.Group("g", (Storage, buffer), (TextureWrite, View(texture))));

            static GpuBufferBinding Part(GpuBuffer buffer, ulong offset, ulong size) => new(buffer, offset, size);

            void AssertMoving(string? problem, uint offset) => AssertSteps(problem, Pipelines.Idle(make, "p", moving), encoder => encoder.SetBindGroup(0, moving, 0, offset));

            void Assert(string? problem, params GpuBindGroup[] groups) => AssertSteps(problem, Pipelines.Idle(make, "p", groups), encoder =>
            {
                foreach ((int index, GpuBindGroup group) in groups.Index())
                    encoder.SetBindGroup((uint)index, group);
            });

            void AssertSteps(string? problem, Pipelines pipelines, Action<GpuBindingEncoder> set)
            {
                foreach (string kind in Kinds)
                {
                    string? found = FindProblem(device, backend, kind, encoder =>
                    {
                        pipelines.Set(encoder);
                        set(encoder);
                        Pipelines.Run(encoder);
                    });
                    Check.Equal(problem, found?[(found.IndexOf("is wrong. ", StringComparison.Ordinal) + "is wrong. ".Length)..], $"What is wrong in a {kind}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void OpenSizesAreChecked()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);

            // The layout says nothing of the sizes. The array needs room for at least one element.
            const string Declarations = "struct s { a : vec4f, b : array<vec3u> } @group(0) @binding(1) var<uniform> u : mat2x4f; @group(1) @binding(0) var<storage, read_write> w : s;";
            GpuBindGroupLayout first = make.Layout(StorageRead, Uniform), second = make.Layout(Storage);
            Pipelines open = Pipelines.Create(make, "p", make.PipelineLayout(first, second), Declarations, "_ = u[0]; _ = w.a;");
            Assert(null, open, Group(first, 4, 32), Group(second, 32));
            Assert(null, open, Group(first, 4, 1024), Group(second, 1024 - 256));
            Assert("needs 32 bytes in binding 1 of group 0, and the bind group \"g\" has 28 there.", open, Group(first, 4, 28), Group(second, 32));
            Assert("needs 32 bytes in binding 0 of group 1, and the bind group \"g\" has 28 there.", open, Group(first, 4, 32), Group(second, 28));

            // What another entry point needs does not count, nor what no shader uses at all.
            Assert(null, Pipelines.Create(make, "p", make.PipelineLayout(first, second), Declarations, "_ = u[0];"), Group(first, 4, 32), Group(second, 4));
            Assert(null, Pipelines.Create(make, "p", make.PipelineLayout(first, second), Declarations, ""), Group(first, 4, 4), Group(second, 4));

            // If the layout says it, then a group that is too small cannot be made. So there is nothing left to check.
            GpuBindGroupLayout closed = make.Layout(Uniform with { Buffer = new() { MinBindingSize = 16 } });
            Pipelines known = Pipelines.Create(make, "p", make.PipelineLayout(closed), "@group(0) @binding(0) var<uniform> u : vec4f;", "_ = u;");
            Assert(null, known, Group(closed, 16));
            Check.Equal((0, 2), (known.Compute.Needs!.Buffers.Count, open.Render.Needs!.Buffers.Count), "The sizes to check at each dispatch, and at each draw");

            // Each stage of a render pipeline can need something else.
            GpuRenderPipeline both = make.Render("p", make.PipelineLayout(first), code: """
                @group(0) @binding(1) var<uniform> a : vec4f; @group(0) @binding(1) var<uniform> b : mat4x4f;
                @vertex fn v() -> @builtin(position) vec4f { return b[0]; } @fragment fn f() { _ = a; }
                """);
            AssertKinds(Kinds[1..], "needs 64 bytes in binding 1 of group 0, and the bind group \"g\" has 16 there.", new(open.Compute, both), Group(first, 4, 16));
            AssertKinds(Kinds[1..], null, new(open.Compute, both), Group(first, 4, 64));

            GpuBindGroup Group(GpuBindGroupLayout layout, params ulong[] sizes) => make.Group("g", layout, [.. sizes.Select(size => (GpuBindingResource)new GpuBufferBinding(make.Buffer("b"), 0, size))]);

            void Assert(string? problem, Pipelines pipelines, params GpuBindGroup[] groups) => AssertKinds(Kinds, problem, pipelines, groups);

            void AssertKinds(string[] kinds, string? problem, Pipelines pipelines, params GpuBindGroup[] groups)
            {
                foreach (string kind in kinds)
                {
                    string? found = FindProblem(device, backend, kind, encoder =>
                    {
                        pipelines.Set(encoder);
                        foreach ((int index, GpuBindGroup group) in groups.Index())
                            encoder.SetBindGroup((uint)index, group);
                        Pipelines.Run(encoder);
                    });
                    string? expected = problem is null ? null : $"is wrong. A shader of the {(kind == Kinds[0] ? "compute" : "render")} pipeline \"p\" {problem}";
                    Check.Equal(expected, found?[found.IndexOf("is wrong. ", StringComparison.Ordinal)..], $"What is wrong in a {kind}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void ImmediatesAreComplete()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);

            // There are 12 bytes between the first two members that belong to neither.
            const string Declarations = "struct s { a : u32, b : vec3f, c : u32 } var<immediate> i : s;";
            Pipelines asking = Pipelines.Create(make, "p", make.PipelineLayout(64, []), Declarations, "_ = i.c;"), other = Pipelines.Create(make, "other", make.PipelineLayout(64, []), Declarations, "");
            Assert("needs 4 bytes of immediate data from 0 on, and not all of them are set.", asking);
            Assert("needs 16 bytes of immediate data from 16 on, and not all of them are set.", asking, (0, 4));
            Assert("needs 16 bytes of immediate data from 16 on, and not all of them are set.", asking, (0, 28));
            Assert("needs 16 bytes of immediate data from 16 on, and not all of them are set.", asking, (0, 20), (24, 40));
            Assert("needs 4 bytes of immediate data from 0 on, and not all of them are set.", asking, (4, 60));
            Assert(null, asking, (0, 4), (16, 16));
            Assert(null, asking, (28, 4), (16, 12), (0, 4));
            Assert(null, asking, (0, 64));
            Assert(null, other);

            // What is set stays when another pipeline comes, whether that wants it or not.
            foreach (string kind in Kinds)
            {
                Check.Equal(null, FindProblem(device, backend, kind, encoder =>
                {
                    other.Set(encoder);
                    encoder.SetImmediates(16, new byte[16]);
                    Pipelines.Run(encoder);
                    Pipelines.Idle(make, "nothing").Set(encoder);
                    Pipelines.Run(encoder);
                    encoder.SetImmediates(0, new byte[4]);
                    asking.Set(encoder);
                    Pipelines.Run(encoder);
                }), $"What is wrong in a {kind} with immediate data that is set for another pipeline");
            }

            // For a draw, it is what both shaders need together.
            GpuRenderPipeline both = make.Render("p", make.PipelineLayout(64, []), code: """
                struct t { @size(32) a : vec4u, b : u32 } var<immediate> a : vec2u; var<immediate> b : t;
                @vertex fn v() -> @builtin(position) vec4f { _ = a; return vec4f(); } @fragment fn f() { _ = b.b; }
                """);
            Check.Equal("0 to 16, 32 to 36", string.Join(", ", both.Needs!.Immediates.Select(static range => $"{range.Start} to {range.End}")), "What the two need");

            void Assert(string? problem, Pipelines pipelines, params (uint Offset, int Size)[] parts)
            {
                foreach (string kind in Kinds)
                {
                    string? found = FindProblem(device, backend, kind, encoder =>
                    {
                        pipelines.Set(encoder);
                        foreach ((uint offset, int size) in parts)
                            encoder.SetImmediates(offset, new byte[size]);
                        Pipelines.Run(encoder);
                    });
                    string? expected = problem is null ? null : $"is wrong. A shader of the {(kind == Kinds[0] ? "compute" : "render")} pipeline \"p\" {problem}";
                    Check.Equal(expected, found?[found.IndexOf("is wrong. ", StringComparison.Ordinal)..], $"What is wrong in a {kind} with {string.Join(", ", parts)}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void TimesFollowTheRules()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        var (elsewhere, other, otherBackend) = OpenDevice(GpuFeatures.TimestampQuery);
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuTextureView target = View(make.Texture("target"));
            GpuQuerySet times = make.Queries("times", GpuQueryType.Timestamp), samples = make.Queries("samples"), foreign = new PassThings(other).Queries("foreign", GpuQueryType.Timestamp);
            GpuQuerySet broken = make.Broken(static make => make.Queries("broken", GpuQueryType.Timestamp, 4097));
            (string Problem, GpuPassTimestampWrites Wrong, GpuPassTimestampWrites Right)[] rules =
            [
                ("The query set \"broken\" is invalid.", Times(broken, 0, 1), Times(times, 0, 1)),
                ("The query set \"foreign\" belongs to another device.", Times(foreign, 0, 1), Times(times, 0, 1)),
                ("Times need a query set for Timestamp, and the query set \"samples\" is for Occlusion.", Times(samples, 0, 1), Times(times, 0, 1)),
                ("TimestampWrites has neither BeginningOfPassWriteIndex nor EndOfPassWriteIndex.", Times(times, null, null), Times(times, null, 0)),
                ("Both times are to go into query 1 of the query set \"times\".", Times(times, 1, 1), Times(times, 1, 0)),
                ("There is no query 4 in the query set \"times\", which has 4.", Times(times, 4, null), Times(times, 3, null)),
                ("There is no query 4 in the query set \"times\", which has 4.", Times(times, 0, 4), Times(times, 0, 3)),
            ];
            foreach (string kind in Kinds[..2])
            {
                foreach ((string problem, GpuPassTimestampWrites wrong, GpuPassTimestampWrites right) in rules)
                {
                    Check.Equal(problem, string.Join(' ', wrong.FindProblems(device)), "All that is wrong");
                    Check.Equal($"The command buffer \"c\" could not be created. The {kind} \"p\" cannot begin. {problem}", make.FindProblem(encoder => Run(encoder, kind, wrong)), "What the device says");
                    Assert(kind, right);
                }

                // Each time comes outside of the pass, and as close to it as can be.
                Check.Equal("0 before, 3 after", Assert(kind, Times(times, 0, 3)), "The times that are written");
                Check.Equal("2 before, ", Assert(kind, Times(times, 2, null)), "The time before a pass");
                Check.Equal("1 after", Assert(kind, Times(times, null, 1)), "The time after a pass");
            }

            string Assert(string kind, GpuPassTimestampWrites writes)
            {
                string[] parts = make.Run(backend, encoder => Run(encoder, kind, writes)).ReplaceLineEndings("\n").Split(["Begin", "End"], StringSplitOptions.None);
                Check.Equal(3, parts.Length, "What is before, in and after the pass");
                string when(string part, string name) => part.Contains("WriteTimestamp(\"times\", ", StringComparison.Ordinal) ? $"{part[part.IndexOf("WriteTimestamp(\"times\", ", StringComparison.Ordinal) + "WriteTimestamp(\"times\", ".Length]} {name}" : "";
                return $"{when(parts[0], "before, ")}{when(parts[2], "after")}";
            }

            void Run(GpuCommandEncoder encoder, string kind, GpuPassTimestampWrites writes)
            {
                GpuEncoder pass = kind == Kinds[0]
                    ? encoder.BeginComputePass(new() { Label = "p", TimestampWrites = writes })
                    : encoder.BeginRenderPass(new() { Label = "p", ColorAttachments = [Color(target)], TimestampWrites = writes });
                pass.InsertDebugMarker("inside");
                (pass as GpuComputePassEncoder)?.End();
                (pass as GpuRenderPassEncoder)?.End();
            }

            static GpuPassTimestampWrites Times(GpuQuerySet queries, uint? start, uint? end) => new() { QuerySet = queries, BeginningOfPassWriteIndex = start, EndOfPassWriteIndex = end };
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void DestroyedThingsAreRecorded()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTextureView target = View(make.Texture("target"));

            // Nothing is ever drawn or dispatched here, unless it takes its numbers from a buffer.
            Assert("buffer \"x\"", static make => make.Buffer("x"), static (make, buffer) => pass => pass.SetBindGroup(0, make.Group("g", (Uniform, buffer))));
            Assert("texture \"x\"", static make => make.Texture("x"), static (make, texture) => pass => pass.SetBindGroup(3, make.Group("g", (Sampled, View(texture)))));
            Assert("buffer \"x\"", static make => make.Buffer("x"), static (make, buffer) => pass => (pass as GpuRenderEncoder)?.SetVertexBuffer(7, buffer), Kinds[1..]);
            Assert("buffer \"x\"", static make => make.Buffer("x"), static (make, buffer) => pass => (pass as GpuRenderEncoder)?.SetIndexBuffer(buffer, GpuIndexFormat.Uint16), Kinds[1..]);
            Assert("buffer \"x\"", static make => make.Buffer("x"), static (make, buffer) => pass =>
            {
                Pipelines.Idle(make, "p").Set(pass);
                (pass as GpuComputePassEncoder)?.DispatchWorkgroupsIndirect(buffer, 0);
                (pass as GpuRenderEncoder)?.DrawIndirect(buffer, 0);
            });

            // All that a render pass has from the beginning.
            AssertPass("texture \"x\"", static make => make.Texture("x"), static texture => new() { ColorAttachments = [Color(View(texture))] });
            AssertPass("texture \"x\"", static make => make.Texture("x", GpuTextureFormat.Rgba8Unorm), texture => new() { ColorAttachments = [Color(View(make.Texture("several", GpuTextureFormat.Rgba8Unorm, samples: 4)), resolve: View(texture))] });
            AssertPass("texture \"x\"", static make => make.Texture("x", GpuTextureFormat.Depth32Float), static texture => new() { ColorAttachments = [], DepthStencilAttachment = new() { View = View(texture), DepthReadOnly = true } });
            AssertPass("query set \"x\"", static make => make.Queries("x"), queries => new() { ColorAttachments = [Color(target)], OcclusionQuerySet = queries });
            AssertPass("query set \"x\"", static make => make.Queries("x", count: 0), queries => new() { ColorAttachments = [Color(target)], OcclusionQuerySet = queries });
            AssertPass("query set \"x\"", static make => make.Queries("x", GpuQueryType.Timestamp), queries => new() { ColorAttachments = [Color(target)], TimestampWrites = new() { QuerySet = queries, EndOfPassWriteIndex = 0 } });
            AssertSteps("query set \"x\"", static make => make.Queries("x", GpuQueryType.Timestamp), (encoder, queries) => encoder.BeginComputePass(new() { TimestampWrites = new() { QuerySet = queries, BeginningOfPassWriteIndex = 0 } }).End());

            void Assert<T>(string name, Func<PassThings, T> create, Func<PassThings, T, Action<GpuBindingEncoder>> use, params string[] kinds)
                where T : GpuResource
            {
                foreach (string kind in kinds.Length == 0 ? Kinds : kinds)
                {
                    AssertSteps(name, create, (encoder, thing) =>
                    {
                        if (kind == Kinds[0])
                        {
                            GpuComputePassEncoder pass = encoder.BeginComputePass();
                            use(make, thing)(pass);
                            pass.End();
                            return;
                        }

                        GpuRenderPassEncoder render = encoder.BeginRenderPass(new() { ColorAttachments = [Color(target)] });
                        if (kind == Kinds[1])
                        {
                            use(make, thing)(render);
                        }
                        else
                        {
                            GpuRenderBundleEncoder bundles = Things.Bundles(device);
                            use(make, thing)(bundles);
                            render.ExecuteBundles(bundles.Finish());
                        }

                        render.End();
                    });
                }
            }

            void AssertPass<T>(string name, Func<PassThings, T> create, Func<T, GpuRenderPassDescriptor> describe)
                where T : GpuResource => AssertSteps(name, create, (encoder, thing) => encoder.BeginRenderPass(describe(thing)).End());

            void AssertSteps<T>(string name, Func<PassThings, T> create, Action<GpuCommandEncoder, T> use)
                where T : GpuResource
            {
                // It makes no difference whether it is destroyed before it is used or after that.
                foreach (bool isLater in (bool[])[false, true])
                {
                    T thing = create(make);
                    GpuCommandEncoder encoder = make.Encoder();
                    Action destroy = thing switch
                    {
                        GpuBuffer buffer => buffer.Destroy,
                        GpuTexture texture => texture.Destroy,
                        _ => ((GpuQuerySet)(object)thing).Destroy,
                    };
                    GpuCommandBuffer? commands = null;
                    Check.Equal(null, ErrorOf(device, () =>
                    {
                        if (!isLater)
                            destroy();
                        use(encoder, thing);
                        commands = encoder.Finish(new() { Label = "c" });
                        if (isLater)
                            destroy();
                    }), "What the device says before the commands are submitted");
                    Check.Equal($"The commands could not be submitted. The {name} was destroyed. The command buffer \"c\" uses it.", ErrorOf(device, () => device.Queue.Submit(commands!)), "What the queue says");
                }
            }
        }

        AssertClean(backend);
    }

    private static void PassesHoldOnToTheirThings()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        using (instance)
        {
            GpuTextureView target = View(new PassThings(device).Texture("target"));
            device.Queue.Submit(Record(target, null));
            backend.Finish(1);
            instance.Sweep();
            int alive = backend.Alive;
            var held = new GpuObject?[1];

            // There are a buffer in a group, one with vertices and one with indices, a group, and two pipelines with a layout each. An equal layout for a group is the same one for the backend.
            MakeBundle(device, held);
            int ofBundle = CountAlive();
            Check.True(ofBundle >= 6, $"The bundle holds on to {ofBundle} things.");
            device.Queue.Submit(Record(target, held));
            Check.Equal(ofBundle, CountAlive(), "Things that are left while the GPU uses them, and somebody has the bundle");
            backend.Finish(backend.Submitted);
            Check.Equal(ofBundle, CountAlive(), "Things that are left when the GPU has finished, and somebody has the bundle");
            device.Queue.Submit(Record(target, held));
            held[0] = null;
            Check.Equal(ofBundle, CountAlive(), "Things that are left while the GPU uses them, and nobody has the bundle any more");
            backend.Finish(backend.Submitted);
            Check.Equal(0, CountAlive(), "Things that are left then");

            MakeBundle(device, held);
            held[0] = null;
            Check.Equal(0, CountAlive(), "Things that are left of a bundle that was dropped");

            // Whoever has only the encoder of something that has ended has nothing of what was set there.
            foreach (string kind in Kinds)
            {
                held[0] = EndAndDrop(device, target, kind);
                Check.Equal(0, CountAlive(), $"Things that are left while somebody has a {kind} that has ended");
                GC.KeepAlive(held[0]);
            }

            int CountAlive()
            {
                // The pass keeps nothing of this, but there can still be something of it on the stack.
                instance.Sweep();
                CollectGarbage();
                instance.Sweep();
                return backend.Alive - alive;
            }
        }

        AssertClean(backend);

        // None of these is inlined, so that nothing of this method keeps the things alive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void MakeBundle(GpuDevice device, GpuObject?[] held)
        {
            GpuRenderBundleEncoder bundles = Things.Bundles(device);
            var make = new PassThings(device);
            GpuBindGroup group = make.Group("g", (Uniform, make.Buffer("uniforms")));
            bundles.SetPipeline(make.Render("first", group));
            bundles.SetBindGroup(0, group);
            bundles.SetVertexBuffer(0, make.Buffer("vertices"));
            bundles.SetIndexBuffer(make.Buffer("indices"), GpuIndexFormat.Uint16);
            bundles.DrawIndexed(3);
            bundles.SetPipeline(make.Render("second", []));
            bundles.Draw(3);
            held[0] = bundles.Finish();
            Check.True(held[0]!.IsValid, "The bundle is valid.");
        }

        // Does all that holds on to something, and ends it. Nobody gets the commands.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static GpuBindingEncoder EndAndDrop(GpuDevice device, GpuTextureView target, string kind)
        {
            var make = new PassThings(device);
            GpuCommandEncoder commands = make.Encoder();
            GpuBindGroup group = make.Group("g", (Storage, make.Buffer("storage")));
            GpuBindingEncoder encoder = kind == Kinds[0] ? commands.BeginComputePass(new() { TimestampWrites = Times(make) })
                : kind == Kinds[1] ? commands.BeginRenderPass(new() { ColorAttachments = [Color(target)], OcclusionQuerySet = make.Queries("queries"), TimestampWrites = Times(make) })
                : Things.Bundles(device);
            encoder.SetBindGroup(0, group);
            (encoder as GpuRenderEncoder)?.SetVertexBuffer(0, make.Buffer("vertices"));
            (encoder as GpuRenderEncoder)?.SetIndexBuffer(make.Buffer("indices"), GpuIndexFormat.Uint16);
            Pipelines.Idle(make, "p", group).Set(encoder);
            Pipelines.Run(encoder);
            (encoder as GpuComputePassEncoder)?.End();
            (encoder as GpuRenderPassEncoder)?.End();
            Check.True((encoder as GpuRenderBundleEncoder)?.Finish().IsValid ?? commands.Finish().IsValid, "Nothing is wrong with it.");
            return encoder;
        }

        static GpuPassTimestampWrites Times(PassThings make) => new() { QuerySet = make.Queries("times", GpuQueryType.Timestamp), EndOfPassWriteIndex = 0 };

        [MethodImpl(MethodImplOptions.NoInlining)]
        static GpuCommandBuffer Record(GpuTextureView target, GpuObject?[]? held)
        {
            GpuCommandEncoder encoder = target.Device.CreateCommandEncoder();
            GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { ColorAttachments = [Color(target)] });
            if (held is not null)
                pass.ExecuteBundles((GpuRenderBundle)held[0]!);
            pass.End();
            return encoder.Finish();
        }
    }

    private static void LostDeviceRecordsNothing()
    {
        // One that is lost while there are passes, and one that never worked.
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            GpuCommandEncoder computing = things.Make.Encoder(), drawing = things.Make.Encoder();
            GpuComputePassEncoder compute = things.BeginCompute(computing);
            GpuRenderPassEncoder render = things.BeginRender(drawing);
            GpuRenderBundleEncoder bundles = Things.Bundles(device);
            things.Make.Render("r", []).ToString();
            device.Destroy();
            Use(things, computing, compute, drawing, render, bundles);
            Assert(things);
        }

        AssertClean(backend);

        var unplugged = new FakeBackend();
        using GpuInstance late = Open(unplugged);
        GpuAdapter adapter = Request(late)!;
        unplugged.IsUnplugged = true;
        Assert(new Things(Device(adapter)));

        static void Assert(Things things)
        {
            GpuCommandEncoder computing = things.Make.Encoder(), drawing = things.Make.Encoder();
            GpuRenderBundleEncoder? bundles = null;
            Check.Equal(null, ErrorOf(things.Queries.Device, () => bundles = Things.Bundles(things.Queries.Device)), "What the device says of a new bundle");
            Check.True(!bundles!.IsValid, "The encoder for that is invalid.");
            Use(things, computing, things.BeginCompute(computing), drawing, things.BeginRender(drawing), bundles);
        }

        static void Use(Things things, GpuCommandEncoder computing, GpuComputePassEncoder compute, GpuCommandEncoder drawing, GpuRenderPassEncoder render, GpuRenderBundleEncoder bundles) =>
            Check.Equal(null, ErrorOf(computing.Device, () =>
            {
                Array.ForEach(ComputeCommands, command => command.Call(compute, things));
                Array.ForEach(RenderCommands, command => command.Call(render, things));
                Array.ForEach(DrawCommands, command => command.Call(bundles, things));
                compute.DispatchWorkgroups(uint.MaxValue);
                render.ExecuteBundles(bundles.Finish());
                compute.End();
                render.End();
                Check.True(!computing.Finish().IsValid && !drawing.Finish().IsValid, "There is nothing to submit.");
            }), "What the device says");
    }

    private static void WrongArgumentsThrow()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            Check.Equal(null, things.Make.FindProblem(encoder =>
            {
                Check.Throws<ArgumentNullException>(() => encoder.BeginRenderPass(null!), "No descriptor for a render pass");
                Check.Throws<ArgumentNullException>(() => device.CreateRenderBundleEncoder(null!), "No descriptor for a bundle");
                GpuComputePassEncoder compute = things.BeginCompute(encoder);
                Check.Throws<ArgumentNullException>(() => compute.SetPipeline(null!), "No pipeline to compute with");
                Check.Throws<ArgumentNullException>(() => compute.DispatchWorkgroupsIndirect(null!, 0), "No buffer for a dispatch");
                Check.Throws<ArgumentNullException>(() => compute.PushDebugGroup(null!), "No name for a group");
                Check.Throws<ArgumentNullException>(() => compute.InsertDebugMarker(null!), "No text for a mark");
                Check.Throws<InvalidOperationException>(() => compute.SetImmediates(0, [1, 2]), "2 bytes of immediate data");
                Check.Throws<InvalidOperationException>(() => compute.SetImmediates(0, [1, 2, 3]), "3 bytes of immediate data");
                compute.End();
                Check.Throws<InvalidOperationException>(() => compute.SetImmediates(0, [1, 2, 3, 4, 5]), "5 bytes of immediate data in a pass that has ended");
                GpuRenderPassEncoder render = things.BeginRender(encoder);
                Check.Throws<ArgumentNullException>(() => render.SetPipeline(null!), "No pipeline to draw with");
                Check.Throws<ArgumentNullException>(() => render.SetIndexBuffer(null!, GpuIndexFormat.Uint16), "No index buffer");
                Check.Throws<ArgumentNullException>(() => render.DrawIndirect(null!, 0), "No buffer for a draw");
                Check.Throws<ArgumentNullException>(() => render.DrawIndexedIndirect(null!, 0), "No buffer for an indexed draw");
                Check.Throws<ArgumentNullException>(() => render.ExecuteBundles(things.Bundle, null!), "No bundle");
                render.End();
            }), "What is wrong with the rest");

            // A format that the device does not have is as good as none, whatever else is wrong.
            Check.Equal(null, ErrorOf(device, () =>
            {
                Check.Throws<ArgumentException>(() => device.CreateRenderBundleEncoder(new() { ColorFormats = [null, GpuTextureFormat.R16Unorm] }), "A format for colors that takes a feature");
                Check.Throws<ArgumentException>(() => device.CreateRenderBundleEncoder(new() { ColorFormats = [], DepthStencilFormat = GpuTextureFormat.Depth32FloatStencil8 }), "One for depth and stencil");
            }), "What the device says of that");
        }

        AssertClean(backend);
    }
}
