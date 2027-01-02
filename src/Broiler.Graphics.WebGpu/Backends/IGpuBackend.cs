using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Backends;

/// <summary>One way to reach a GPU, such as Vulkan. The host chooses which ones there are.</summary>
public interface IGpuBackend
{
    /// <summary>The adapters of this machine, the best one first. None if what the backend needs is not installed.</summary>
    IReadOnlyList<IGpuBackendAdapter> FindAdapters();
}

/// <summary>A GPU, or something that stands in for one.</summary>
/// <remarks>
/// It does all that the specification asks of every adapter. A GPU that cannot do that has no place in <see cref="IGpuBackend.FindAdapters"/>.
/// The core also looks at what is reported here, and never offers an adapter that breaks one of the guarantees of the specification:
/// https://www.w3.org/TR/webgpu/#adapter-capability-guarantees.
/// </remarks>
public interface IGpuBackendAdapter
{
    /// <summary>What it is called, for people to read. This goes to the log of the host, and never to a page.</summary>
    string Name { get; }

    /// <summary>Whether it stands in for a GPU: slower than one, and available where there is none.</summary>
    bool IsFallback { get; }

    /// <summary>The optional features that it has. <see cref="GpuFeatures.CoreFeaturesAndLimits"/> needs no mention, because every adapter has them.</summary>
    GpuFeatures Features { get; }

    /// <summary>How far its devices can go. What it allows for every shader stage also holds for the vertex and the fragment stage.</summary>
    GpuSupportedLimits Limits { get; }

    /// <summary>Opens a device of its own. Null if the adapter cannot give one, for example because it is no longer there.</summary>
    IGpuBackendDevice? CreateDevice(DevicePlan plan, string label);
}

/// <summary>A device of a backend: it creates things, and has the GPU work with them.</summary>
/// <remarks>
/// <para>The core has done the following before it calls, so no backend does it again.</para>
/// <list type="bullet">
/// <item>Everything that the specification calls an error has been found and reported. What arrives here is within the limits and
/// features of the device, and its parts fit each other.</item>
/// <item>Nothing is left open. Where a page may leave something out, its default has been put in.</item>
/// <item>Every object that is passed in was created by this device, and has not gone back.</item>
/// <item>Nothing goes back while the GPU uses it. When something is disposed, the GPU has finished every submission that uses it,
/// also through something else, as it does a sampler through a bind group. Things go back in any order: a texture may go before its
/// views, and a buffer before the bind groups that it is in. What is left then is not used any more. It is only disposed as well.</item>
/// <item>What was never written reads as zero. The core puts a command into the stream that clears it first. If the buffer has
/// <see cref="GpuBufferUsage.MapWrite"/>, it writes the zeros itself. So a backend does not keep count of that.</item>
/// <item>A shader does no harm, whatever it gets to work with. It has guards against everything that <see cref="IrRisks"/> lists, except for
/// <see cref="HandledRisks"/>.</item>
/// </list>
/// <para>What is left to the backend:</para>
/// <list type="bullet">
/// <item>Barriers. The stream says before each pass, dispatch and copy what is used and how, see <see cref="ICommandTarget"/>.</item>
/// <item>Numbers that only the GPU sees, in index buffers and in indirect buffers. They must not lead outside of the buffers that are
/// set.</item>
/// </list>
/// <para>A backend throws nothing. What cannot be created is answered with a <see cref="CreationFailure"/>.</para>
/// <para>The core makes its calls from one thread. There are two exceptions. Another thread waits for the GPU: it uses
/// <see cref="FinishedSerial"/> and <see cref="WaitFor"/> at any time, also while the first one does. And pipelines may be created on
/// several threads at a time.</para>
/// <para>The device is disposed last, after everything that was created on it, and when the GPU has finished every submission.</para>
/// </remarks>
public interface IGpuBackendDevice : IDisposable
{
    /// <summary>The number of the last submission that the GPU has finished, with all those before it. 0 if there is none.</summary>
    /// <remarks>Once the GPU is lost, all of them count as finished.</remarks>
    ulong FinishedSerial { get; }

    /// <summary>What has happened if the GPU is lost. Null as long as it is not.</summary>
    /// <remarks>
    /// <para>The page gets to read this, so it must not tell which graphics card or driver there is.</para>
    /// <para>A driver may tell of a loss in any call, also in one of the thread that waits. The backend remembers it until the core asks for
    /// it here. That is after each submission, when something could not be created, and when the core looks what the GPU has finished. Until
    /// then the core may still create and submit things, and read and write buffers. That does nothing any more, and it does not matter what
    /// is answered.</para>
    /// </remarks>
    string? Loss { get; }

    /// <summary>What can go wrong in a shader without any harm, because the backend or the GPU sees to that. The shaders in its plans have no guards against this.</summary>
    /// <remarks>This never changes.</remarks>
    IrRisks HandledRisks => IrRisks.None;

    /// <summary>Waits until the GPU has finished a submission.</summary>
    /// <returns>Whether it has. If not, the time was up.</returns>
    bool WaitFor(ulong serial, TimeSpan timeout);

    /// <summary>Has the GPU carry out streams, one after the other.</summary>
    /// <param name="streams">They do not change any more, and stay until the submission has finished. So a backend may still read them after this call, on a thread of its own.</param>
    /// <returns>A number for the submission, greater than that of any other before it.</returns>
    ulong Submit(ReadOnlySpan<CommandStream> streams);

    Created<IGpuBackendBuffer> CreateBuffer(BufferPlan plan, string label);

    Created<IGpuBackendTexture> CreateTexture(TexturePlan plan, string label);

    Created<IGpuBackendTextureView> CreateTextureView(TextureViewPlan plan, string label);

    Created<IGpuBackendSampler> CreateSampler(SamplerPlan plan, string label);

    Created<IGpuBackendQuerySet> CreateQuerySet(QuerySetPlan plan, string label);

    Created<IGpuBackendBindGroupLayout> CreateBindGroupLayout(BindGroupLayoutPlan plan, string label);

    Created<IGpuBackendBindGroup> CreateBindGroup(BindGroupPlan plan, string label);

    Created<IGpuBackendPipelineLayout> CreatePipelineLayout(PipelineLayoutPlan plan, string label);

    Created<IGpuBackendComputePipeline> CreateComputePipeline(ComputePipelinePlan plan, string label);

    Created<IGpuBackendRenderPipeline> CreateRenderPipeline(RenderPipelinePlan plan, string label);
}
