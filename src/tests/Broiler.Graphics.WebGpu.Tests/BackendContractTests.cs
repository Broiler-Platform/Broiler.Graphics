using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What the core asks of a backend, apart from the commands.</summary>
internal static partial class BackendContractTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the contract names no platform", ContractNamesNoPlatform));
        tests.Add(("each kind of thing is created as planned, and goes back", EachKindIsCreatedAndGoesBack));
        tests.Add(("when memory runs out, what was dropped goes back and makes room", DroppedThingsMakeRoom));
        tests.Add(("when memory runs out, what the GPU still uses makes room too", UsedThingsMakeRoom));
        tests.Add(("when memory runs out and nothing can go back, that is the answer, after two tries", NoRoomIsReported));
        tests.Add(("what fails for another reason is not tried again", OtherFailuresAreNotRepeated));
        tests.Add(("if the GPU goes while the core makes room, there is no second try", LostDevicesGetNoSecondTry));
    }

    private static void ContractNamesNoPlatform()
    {
        // All that is public in the core, and not only what a backend implements: the contract uses the rest.
        Check.Equal("", Join(typeof(IGpuBackend).Assembly.GetExportedTypes().SelectMany(FindPlatform)), "What the public types say about a platform");
        Check.Equal(
            "PlantedContract.GetVulkanImage | PlantedContract.Image: System.IntPtr | PlantedContract.Open: System.Runtime.InteropServices.SafeHandle",
            Join(FindPlatform(typeof(PlantedContract))),
            "What is found in a contract that names one");

        static string Join(IEnumerable<string> findings) => string.Join(" | ", findings.Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>The members of a type that name a platform, or have a type that belongs to one.</summary>
    private static IEnumerable<string> FindPlatform(Type type)
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        if (PlatformName().IsMatch(type.Name))
            yield return type.Name;

        foreach (MemberInfo member in type.GetMembers(Declared))
        {
            IEnumerable<Type> types = member switch
            {
                FieldInfo { IsPublic: true } or FieldInfo { IsFamily: true } => [((FieldInfo)member).FieldType],
                PropertyInfo property when property.GetAccessors().Length > 0 => [property.PropertyType],
                MethodInfo { IsPublic: true, IsSpecialName: false } method => [method.ReturnType, .. method.GetParameters().Select(static parameter => parameter.ParameterType)],
                ConstructorInfo { IsPublic: true } constructor => constructor.GetParameters().Select(static parameter => parameter.ParameterType),
                _ => [],
            };
            if (types.Any() && PlatformName().IsMatch(member.Name))
                yield return $"{type.Name}.{member.Name}";
            foreach (Type foreign in types.SelectMany(Unwrap).Where(static type => !IsNeutral(type)))
                yield return $"{type.Name}.{member.Name}: {foreign}";
        }

        static IEnumerable<Type> Unwrap(Type type) =>
            type.IsPointer ? [type]
            : type.HasElementType ? Unwrap(type.GetElementType()!)
            : type.IsGenericType ? [type.GetGenericTypeDefinition(), .. type.GetGenericArguments().SelectMany(Unwrap)]
            : [type];

        // Ours, or one of the types of .NET that mean the same everywhere.
        static bool IsNeutral(Type type) =>
            !type.IsPointer && !type.IsFunctionPointer && type != typeof(nint) && type != typeof(nuint)
            && (type.IsGenericParameter || type.Namespace is "System" or "System.Collections.Generic" or "System.Threading.Tasks"
                || type.Assembly.GetName().Name!.StartsWith("Broiler.Graphics.WebGpu", StringComparison.Ordinal));
    }

    [GeneratedRegex("Vulkan|^Vk|Direct3D|D3D|Dxgi|Metal|OpenGL|Egl|Hwnd|HResult|Windows|Linux|Android|Wayland|X11")]
    private static partial Regex PlatformName();

    /// <summary>A contract as it must not be.</summary>
    private interface PlantedContract
    {
        nint Image { get; }

        void Open(System.Runtime.InteropServices.SafeHandle window);

        int GetVulkanImage();
    }

    private static void EachKindIsCreatedAndGoesBack()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var made = new List<Thing>();
            var expected = new List<(object, string)>();
            T Create<TPlan, T>(TPlan plan, Func<IGpuBackendDevice, TPlan, string, Created<T>> create)
                where TPlan : class
                where T : class, IDisposable
            {
                string label = typeof(T).Name[11..];
                Thing thing = Thing.Make(device, label, plan, create);
                Check.True(thing.IsValid, $"The {label} is valid.");
                made.Add(thing);
                expected.Add((plan, label));
                return (T)thing.Entry!.Resource;
            }

            var buffer = Create(new BufferPlan(256, GpuBufferUsage.Uniform | GpuBufferUsage.CopyDst), static (backend, plan, label) => backend.CreateBuffer(plan, label));
            var texture = Create(
                new TexturePlan(GpuTextureDimension.D2, new GpuExtent3D(64, 64, 6), GpuTextureFormat.Bgra8Unorm, 3, 1, GpuTextureUsage.TextureBinding, [GpuTextureFormat.Bgra8UnormSrgb]),
                static (backend, plan, label) => backend.CreateTexture(plan, label));
            var view = Create(
                new TextureViewPlan(texture, GpuTextureViewDimension.Cube, GpuTextureFormat.Bgra8UnormSrgb, new TextureRange(GpuTextureAspect.All, 1, 2, 0, 6), GpuTextureUsage.TextureBinding, "rgba"),
                static (backend, plan, label) => backend.CreateTextureView(plan, label));
            var sampler = Create(
                new SamplerPlan(GpuAddressMode.Repeat, GpuAddressMode.Repeat, GpuAddressMode.ClampToEdge, GpuFilterMode.Linear, GpuFilterMode.Linear, GpuMipmapFilterMode.Linear, 0, 32, null, 4),
                static (backend, plan, label) => backend.CreateSampler(plan, label));
            Create(new QuerySetPlan(GpuQueryType.Occlusion, 2), static (backend, plan, label) => backend.CreateQuerySet(plan, label));
            var groupLayout = Create(
                new BindGroupLayoutPlan(
                [
                    new() { Binding = 0, Visibility = GpuShaderStage.Vertex, Buffer = new() { HasDynamicOffset = true } },
                    new() { Binding = 7, Visibility = GpuShaderStage.Fragment, Sampler = new() },
                    new() { Binding = 999, Visibility = GpuShaderStage.Fragment, Texture = new() { ViewDimension = GpuTextureViewDimension.Cube } },
                ]),
                static (backend, plan, label) => backend.CreateBindGroupLayout(plan, label));
            Create(
                new BindGroupPlan(groupLayout, [new BoundResource(buffer, 0, 64), new BoundResource(sampler), new BoundResource(view)]),
                static (backend, plan, label) => backend.CreateBindGroup(plan, label));
            var layout = Create(new PipelineLayoutPlan([null, groupLayout], 16), static (backend, plan, label) => backend.CreatePipelineLayout(plan, label));
            Create(new ComputePipelinePlan(layout, ComputeCode), static (backend, plan, label) => backend.CreateComputePipeline(plan, label));
            Create(
                new RenderPipelinePlan(
                    layout,
                    VertexCode,
                    null,
                    [new() { ArrayStride = 12, Attributes = [new GpuVertexAttribute(GpuVertexFormat.Float32x3, 0, 0)] }],
                    new GpuPrimitiveState { CullMode = GpuCullMode.Back },
                    new DepthStencilPlan(GpuTextureFormat.Depth24Plus, true, GpuCompareFunction.Less, new(), new(), 0xFF, 0xFF, 0, 0, 0),
                    new GpuMultisampleState { Count = 4 },
                    [new() { Format = GpuTextureFormat.Bgra8Unorm, Blend = new(new(), new()) }]),
                static (backend, plan, label) => backend.CreateRenderPipeline(plan, label));

            // One for each method of the contract that creates something.
            Check.Equal(typeof(IGpuBackendDevice).GetMethods().Count(static method => method.Name.StartsWith("Create", StringComparison.Ordinal)), made.Count, "Kinds of things");
            Check.True(backend.Asked.SequenceEqual(expected), "The backend is asked for each as it was planned, in the same order.");
            made.ForEach(static thing => thing.Destroy());
            Check.Equal(string.Join(' ', made.Select(static thing => thing.Label)), string.Join(' ', backend.Returned), "What has gone back");
        }

        AssertClean(backend);
    }

    private static void DroppedThingsMakeRoom()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            backend.Room = 3;
            Thing kept = Thing.Make(device, "kept");
            Drop("one");
            Drop("two");
            Thing next = Thing.Make(device, "next");
            Check.True(next.IsValid, "There is room for the next one.");
            Check.Equal("one two", string.Join(' ', backend.Returned.Order()), "What has gone back");
            Check.Equal("kept one two next next", string.Join(' ', backend.Asked.Select(static asked => asked.Label)), "What the backend was asked for");
            GC.KeepAlive(kept);
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Drop(string label) => Thing.Make(device, label);
    }

    private static void UsedThingsMakeRoom()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            backend.Room = 2;
            Drop("dropped");
            Thing destroyed = Thing.Make(device, "destroyed");
            Submit(device, destroyed);
            destroyed.Destroy();
            Check.True(Thing.Make(device, "next").IsValid, "There is room for the next one.");
            Check.Equal("destroyed dropped", string.Join(' ', backend.Returned.Order()), "What has gone back");
            Check.Equal(1, backend.Waits, "Waits for the GPU");
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Drop(string label) => Submit(device, Thing.Make(device, label));
    }

    private static void NoRoomIsReported()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            backend.Room = 1;
            Thing kept = Thing.Make(device, "kept"), next = kept;
            string? error = ErrorOf(device, () => next = Thing.Make(device, "next"), GpuErrorFilter.OutOfMemory);
            Check.Equal((false, "The thing \"next\" could not be created. There is not enough memory."), (next.IsValid, error), "Whether the next one is valid, and what is wrong with it");
            Check.Equal("kept next next", string.Join(' ', backend.Asked.Select(static asked => asked.Label)), "What the backend was asked for");

            // It is no worse for that: once there is room, there are things again.
            kept.Destroy();
            Check.True(Thing.Make(device, "last").IsValid, "There is room for another one.");
        }

        AssertClean(backend);
    }

    private static void OtherFailuresAreNotRepeated()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // The words are no sign: a backend that means the lack of memory says so with the one value for it.
            backend.Failure = new CreationFailure(CreationFailure.OutOfMemory.Message);
            Check.Equal("The thing \"a\" could not be created. There is not enough memory.", ErrorOf(device, () => Thing.Make(device, "a"), GpuErrorFilter.Internal), "What is wrong with a thing");
            Check.Equal(1, backend.Asked.Count, "How often the backend was asked");
        }

        AssertClean(backend);
    }

    private static void LostDevicesGetNoSecondTry()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // What the application has written waits for the next submission. To make room, the core submits it at once, and hears of the loss by that.
            GpuBuffer buffer = device.CreateBuffer(new() { Size = 16, Usage = GpuBufferUsage.CopyDst });
            device.Queue.WriteBuffer(buffer, 0, new byte[16]);
            backend.LossOfNextSubmission = "It is gone.";
            backend.Failure = CreationFailure.OutOfMemory;
            int errors = 0;
            device.UncapturedError += (_, _) => errors++;
            Thing thing = Thing.Make(device, "a");
            Check.Equal((false, false, "It is gone.", 0), (thing.IsValid, device.IsValid, Loop.Run(() => device.Lost).Message, errors), "Whether the thing and the device are valid, how that came, and errors");
            Check.Equal(1, backend.Asked.Count(static asked => asked.Label == "a"), "How often the backend was asked");
        }

        AssertClean(backend);
    }
}
