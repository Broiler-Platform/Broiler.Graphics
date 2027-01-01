using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Random programs with passes and bundles, and a simple model that knows what each draw and each dispatch has to see.</summary>
internal static class PassModelTests
{
    public static void Register(List<(string Name, Action Body)> tests) =>
        tests.Add(("whatever is set in whatever order, a draw or a dispatch sees what was set last, and is wrong if something is missing", AnythingInAnyOrder));

    private static void AnythingInAnyOrder()
    {
        (int valid, int invalid, int draws) = (0, 0, 0);
        for (int seed = 0; seed < 150; seed++)
        {
            try
            {
                var application = new Application(new Random(seed));
                application.Run();
                (valid, invalid, draws) = (valid + application.Valid, invalid + application.Invalid, draws + application.Draws);
            }
            catch (Exception exception)
            {
                throw new CheckFailedException($"With seed {seed}: {exception}");
            }
        }

        Check.True(valid > 200 && invalid > 50 && draws > 2000, $"There were {valid} command buffers that were right, {invalid} that were wrong, and {draws} draws and dispatches.");
    }

    /// <summary>A bind group, and what it has for the layout of a pipeline. Two groups with the same kind can stand in for each other.</summary>
    private sealed record Group(GpuBindGroup Thing, int Kind);

    /// <param name="Groups">The kinds of bind groups that it takes. Null where it takes none.</param>
    /// <param name="Slots">The vertex buffers that it takes.</param>
    private sealed record Pipeline(GpuPipeline Thing, int?[] Groups, uint ImmediateSize, bool[] Slots);

    /// <summary>What is set in a pass or in a bundle, as the specification says it.</summary>
    private sealed class State
    {
        public Pipeline? Pipeline { get; set; }

        public (Group? Group, uint[] Offsets)[] Groups { get; } = [.. Enumerable.Repeat<(Group?, uint[])>((null, []), 4)];

        public byte[] Immediates { get; } = new byte[64];

        public (string Name, ulong Offset, ulong Size)?[] Vertices { get; } = new (string, ulong, ulong)?[8];

        public (string Name, GpuIndexFormat Format, ulong Offset, ulong Size)? Indices { get; set; }

        /// <summary>What a pass has and a bundle does not.</summary>
        public SortedDictionary<string, string> Others { get; } = [];

        /// <summary>Whether nothing is missing for a draw or a dispatch.</summary>
        public bool IsComplete(bool isIndexed) => Pipeline is not null
            && Pipeline.Groups.Index().All(group => group.Item is null || Groups[group.Index].Group?.Kind == group.Item)
            && Pipeline.Slots.Index().All(slot => !slot.Item || Vertices[slot.Index] is not null)
            && (!isIndexed || Indices is not null);

        public void Reset()
        {
            Pipeline = null;
            Array.Fill(Groups, (null, []));
            Array.Clear(Immediates);
            Array.Clear(Vertices);
            Indices = null;
        }

        /// <summary>What a draw or a dispatch sees, in the words of <see cref="FakePass"/>.</summary>
        public string Describe(string command, bool isIndexed)
        {
            List<string> parts = [command, Pipeline!.Thing.Label];
            foreach ((int index, int? kind) in Pipeline.Groups.Index())
            {
                if (kind is not null)
                    parts.Add($"group {index}: {Groups[index].Group!.Thing.Label} {string.Join(' ', Groups[index].Offsets)}");
            }

            if (Pipeline.ImmediateSize > 0)
                parts.Add($"immediates: {Convert.ToHexString(Immediates, 0, (int)Pipeline.ImmediateSize)}");
            foreach ((int slot, bool isUsed) in Pipeline.Slots.Index())
            {
                if (isUsed && Vertices[slot] is var (name, offset, size))
                    parts.Add($"vertices {slot}: {name} {offset} {size}");
            }

            if (isIndexed && Indices is var (indices, format, start, length))
                parts.Add($"indices: {indices} {format} {start} {length}");
            return string.Join(", ", parts);
        }
    }

    private sealed class Application
    {
        private readonly Random _random;
        private readonly GpuInstance _instance;
        private readonly GpuDevice _device;
        private readonly FakeDevice _backend;
        private readonly PassThings _make;
        private readonly GpuBuffer[] _buffers;
        private readonly Group[] _groups;
        private readonly Pipeline[] _computePipelines;
        private readonly Pipeline[] _renderPipelines;
        private readonly GpuRenderPassDescriptor _pass;

        /// <summary>Some bundles, and what their draws see.</summary>
        private readonly List<(GpuRenderBundle Bundle, List<string> Seen)> _bundles = [];

        public Application(Random random)
        {
            _random = random;
            (_instance, _device, _backend) = OpenDevice();
            _backend.BeStrict();
            _backend.Draws = [];
            _make = new PassThings(_device);
            _buffers = [.. Enumerable.Range(0, 4).Select(i => _make.Buffer($"b{i}"))];

            // There are three kinds of groups, with up to two dynamic offsets. The layouts of the groups are equal to those of the pipelines, but they are others.
            GpuBindGroupLayoutEntry reading = StorageRead with { Buffer = new() { Type = GpuBufferBindingType.ReadOnlyStorage, HasDynamicOffset = true } };
            GpuBindGroupLayoutEntry[][] kinds = [[Uniform], [DynamicUniform, StorageRead], [reading, Uniform, DynamicUniform]];
            _groups = [.. Enumerable.Range(0, 9).Select(i => new Group(
                _make.Group($"g{i}", _make.Layout(kinds[i % 3]), [.. kinds[i % 3].Select(_ => (GpuBindingResource)new GpuBufferBinding(Any(_buffers), 256, 256))]), i % 3))];
            GpuBindGroupLayout[] layouts = [.. kinds.Select(_make.Layout)];
            (GpuPipelineLayout Layout, int?[] Groups, uint ImmediateSize)[] ofPipelines = [.. Enumerable.Range(0, 4).Select(i =>
            {
                int?[] groups = [.. Enumerable.Range(0, random.Next(5)).Select(_ => random.Next(3) == 0 ? null : (int?)random.Next(3))];
                uint size = Any((uint[])[0, 4, 16, 64]);
                return (_make.PipelineLayout(size, [.. groups.Select(kind => kind is null ? null : layouts[kind.Value])]), groups, size);
            })];
            _computePipelines = [.. Enumerable.Range(0, 4).Select(i =>
            {
                var (layout, groups, size) = Any(ofPipelines);
                return new Pipeline(_make.Compute($"c{i}", layout), groups, size, []);
            })];
            _renderPipelines = [.. Enumerable.Range(0, 6).Select(i =>
            {
                var (layout, groups, size) = Any(ofPipelines);
                bool[] slots = [.. Enumerable.Range(0, random.Next(5)).Select(_ => random.Next(2) == 0)];
                return new Pipeline(_make.Render($"r{i}", layout, [.. slots.Select((isUsed, slot) => isUsed ? Vertices(4 * (ulong)random.Next(1, 5), (GpuVertexStepMode)random.Next(2), (uint)slot) : null)]), groups, size, slots);
            })];
            Check.True(_computePipelines.Concat(_renderPipelines).All(static pipeline => pipeline.Thing.IsValid) && _groups.All(static group => group.Thing.IsValid), "Everything is valid.");
            _pass = new() { Label = "p", ColorAttachments = [Color(View(_make.Texture("target")))] };
        }

        /// <summary>How many command buffers were right.</summary>
        public int Valid { get; private set; }

        public int Invalid { get; private set; }

        /// <summary>How many draws and dispatches the backend has got.</summary>
        public int Draws { get; private set; }

        public void Run()
        {
            using (_instance)
            {
                for (int i = 0; i < 3; i++)
                {
                    GpuRenderBundleEncoder bundles = _device.CreateRenderBundleEncoder(new() { ColorFormats = [PassThings.Any] });
                    List<string> seen = [];
                    bool isRight = Record(bundles, _renderPipelines, seen);
                    GpuRenderBundle? bundle = null;
                    Check.Equal(isRight, ErrorOf(_device, () => bundle = bundles.Finish()) is null, "Whether a bundle is right");
                    if (isRight)
                        _bundles.Add((bundle!, seen));
                }

                for (int i = 0; i < 4; i++)
                    Submit();
            }

            AssertClean(_backend);
        }

        private T Any<T>(IReadOnlyList<T> things) => things[_random.Next(things.Count)];

        private uint Number(int end) => (uint)_random.Next(end);

        /// <summary>Records some passes, and looks at what the backend got of them.</summary>
        private void Submit()
        {
            GpuCommandEncoder encoder = _device.CreateCommandEncoder();
            List<string> seen = [];
            bool isRight = true;
            for (uint i = Number(4); i <= 4; i++)
            {
                if (_random.Next(3) == 0)
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass();
                    isRight &= Record(pass, _computePipelines, seen);
                    pass.End();
                }
                else
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(_pass);
                    isRight &= Record(pass, _renderPipelines, seen);
                    pass.End();
                }
            }

            GpuCommandBuffer? commands = null;
            string? problem = ErrorOf(_device, () => commands = encoder.Finish());
            Check.Equal(isRight, problem is null, $"Whether the command buffer is right. What the device says: {problem}");
            if (!isRight)
            {
                Invalid++;
                return;
            }

            _backend.Draws!.Clear();
            Check.Equal(null, ErrorOf(_device, () => _device.Queue.Submit(commands!)), "What the queue says");
            _backend.Finish(_backend.Submitted);
            Check.EqualText(string.Join('\n', seen), string.Join('\n', _backend.Draws), "What the draws and dispatches see");
            Valid++;
            Draws += seen.Count;
        }

        /// <summary>Gives an encoder some commands.</summary>
        /// <param name="seen">Gets what each of the draws and dispatches sees.</param>
        /// <returns>Whether all of them are right.</returns>
        private bool Record(GpuBindingEncoder encoder, Pipeline[] pipelines, List<string> seen)
        {
            var state = new State();
            if (encoder is GpuRenderPassEncoder)
            {
                state.Others["viewport"] = "0 0 16 16 0 1";
                state.Others["scissor"] = "0 0 16 16";
                state.Others["blend"] = "0 0 0 0";
                state.Others["stencil"] = "0";
            }

            bool isRight = true;
            for (int step = 10 + _random.Next(50); step > 0; step--)
            {
                int kind = _random.Next(encoder is GpuRenderPassEncoder ? 12 : encoder is GpuRenderEncoder ? 10 : 8);
                if (kind < 2)
                    SetPipeline(encoder, state.Pipeline = Any(pipelines));
                else if (kind < 4)
                    SetBindGroup(encoder, state);
                else if (kind == 4)
                    SetImmediates(encoder, state);
                else if (kind < 8)
                    isRight &= Run(encoder, state, seen, isRight);
                else if (kind < 10)
                    SetBuffer((GpuRenderEncoder)encoder, state);
                else if (kind == 10)
                    SetOthers((GpuRenderPassEncoder)encoder, state);
                else if (_random.Next(2) == 0)
                    ExecuteBundles((GpuRenderPassEncoder)encoder, state, seen);
            }

            return isRight;
        }

        private static void SetPipeline(GpuBindingEncoder encoder, Pipeline pipeline)
        {
            (encoder as GpuComputePassEncoder)?.SetPipeline((GpuComputePipeline)pipeline.Thing);
            (encoder as GpuRenderEncoder)?.SetPipeline((GpuRenderPipeline)pipeline.Thing);
        }

        private void SetBindGroup(GpuBindingEncoder encoder, State state)
        {
            uint index = Number(4);

            // Most of the time, it is a group that the pipeline takes.
            Group? group = _random.Next(12) == 0 ? null
                : state.Pipeline?.Groups.ElementAtOrDefault((int)index) is { } kind && _random.Next(6) > 0 ? _groups[(3 * _random.Next(3)) + kind]
                : Any(_groups);
            uint[] offsets = [.. Enumerable.Range(0, group?.Kind ?? 0).Select(_ => 256 * Number(3))];
            encoder.SetBindGroup(index, group?.Thing, offsets);
            state.Groups[index] = (group, offsets);
        }

        private void SetImmediates(GpuBindingEncoder encoder, State state)
        {
            uint offset = 4 * Number(17);
            byte[] data = new byte[4 * _random.Next((int)(64 - offset) / 4 + 1)];
            _random.NextBytes(data);
            encoder.SetImmediates(offset, data);
            data.CopyTo(state.Immediates, offset);

            // The encoder has its own copy.
            Array.Clear(data);
        }

        private void SetBuffer(GpuRenderEncoder encoder, State state)
        {
            GpuBuffer buffer = Any(_buffers);
            ulong offset = 16 * Number(8);
            ulong? size = _random.Next(2) == 0 ? null : 512;
            if (_random.Next(4) == 0)
            {
                GpuIndexFormat format = Any(Enum.GetValues<GpuIndexFormat>());
                encoder.SetIndexBuffer(buffer, format, offset, size);
                state.Indices = (buffer.Label, format, offset, size ?? 1024 - offset);
                return;
            }

            uint slot = Number(5);
            bool isNone = _random.Next(12) == 0;
            if (isNone)
                encoder.SetVertexBuffer(slot, null);
            else
                encoder.SetVertexBuffer(slot, buffer, offset, size);
            state.Vertices[slot] = isNone ? null : (buffer.Label, offset, size ?? 1024 - offset);
        }

        private void SetOthers(GpuRenderPassEncoder encoder, State state)
        {
            uint number = Number(8);
            switch (_random.Next(4))
            {
                case 0:
                    encoder.SetViewport(number, 1, 2, 3, 0.25f, 0.5f);
                    state.Others["viewport"] = $"{number} 1 2 3 {0.25f} {0.5f}";
                    break;
                case 1:
                    encoder.SetScissorRect(1, number, 2, 3);
                    state.Others["scissor"] = $"1 {number} 2 3";
                    break;
                case 2:
                    encoder.SetBlendConstant(new(1, 2, number, 3));
                    state.Others["blend"] = $"1 2 {number} 3";
                    break;
                default:
                    encoder.SetStencilReference(number);
                    state.Others["stencil"] = $"{number}";
                    break;
            }
        }

        private void ExecuteBundles(GpuRenderPassEncoder encoder, State state, List<string> seen)
        {
            (GpuRenderBundle Bundle, List<string> Seen)[] bundles = [.. Enumerable.Range(0, _bundles.Count == 0 ? 0 : _random.Next(4)).Select(_ => Any(_bundles))];
            encoder.ExecuteBundles([.. bundles.Select(static bundle => bundle.Bundle)]);
            seen.AddRange(bundles.SelectMany(static bundle => bundle.Seen).Select(draw => $"{draw}{Show(state)}"));
            state.Reset();
        }

        private static string Show(State state) => string.Concat(state.Others.Select(static other => $", {other.Key}: {other.Value}"));

        /// <summary>Draws or dispatches, if something is there for that. Once in a while, this does so even if something is missing.</summary>
        /// <returns>Whether nothing is missing, or nothing was done.</returns>
        private bool Run(GpuBindingEncoder encoder, State state, List<string> seen, bool isRight)
        {
            bool isIndexed = encoder is GpuRenderEncoder && _random.Next(2) == 0, isIndirect = _random.Next(3) == 0;
            bool isComplete = state.IsComplete(isIndexed);
            if (!isComplete && _random.Next(40) > 0)
                return true;

            (uint a, uint b, uint c, uint d) = (Number(4), Number(4), Number(4), Number(4));
            GpuBuffer numbers = Any(_buffers);
            (string command, Action call, bool isEmpty) = (encoder, isIndexed, isIndirect) switch
            {
                (GpuComputePassEncoder pass, _, false) => ($"Dispatch {a} {b} {c}", (Action)(() => pass.DispatchWorkgroups(a, b, c)), a * b * c == 0),
                (GpuComputePassEncoder pass, _, true) => ($"DispatchIndirect {numbers.Label} {4 * a}", () => pass.DispatchWorkgroupsIndirect(numbers, 4 * a), false),
                (GpuRenderEncoder pass, false, false) => ($"Draw {a} {b} {c} {d}", () => pass.Draw(a, b, c, d), a * b == 0),
                (GpuRenderEncoder pass, false, true) => ($"DrawIndirect {numbers.Label} {4 * a}", () => pass.DrawIndirect(numbers, 4 * a), false),
                (GpuRenderEncoder pass, true, false) => ($"DrawIndexed {a} {b} {c} -5 {d}", () => pass.DrawIndexed(a, b, c, -5, d), a * b == 0),
                (GpuRenderEncoder pass, true, true) => ($"DrawIndexedIndirect {numbers.Label} {4 * a}", () => pass.DrawIndexedIndirect(numbers, 4 * a), false),
                _ => throw new InvalidOperationException(),
            };
            call();
            if (isRight && isComplete && !isEmpty)
                seen.Add($"{state.Describe(command, isIndexed)}{Show(state)}");
            return isComplete;
        }
    }
}
