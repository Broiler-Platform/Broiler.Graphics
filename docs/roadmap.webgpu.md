# WebGPU roadmap

**Status, 2027-01-02: proposal, with the first parts built.** [M1](#m1-a-device-that-says-no-correctly) and
[M2](#m2-wgsl-understood) are complete: a C# program can create every object of the core, record copies,
dispatches and draws, submit them, and read back what was copied. All of it is checked as the specification
says, and so are the shaders. It runs on an adapter without a GPU, which carries out the copies and nothing
else, because there is no backend for a real one yet. Built are the projects with the test that guards them
([WG-C01](roadmap.webgpu.slices.md#wg-c01)), the pinned conformance suite, which both script engines load
([WG-Q01](roadmap.webgpu.slices.md#wg-q01)), and in the core the object model
([WG-C02](roadmap.webgpu.slices.md#wg-c02)), the command streams with the contract for backends
([WG-C03](roadmap.webgpu.slices.md#wg-c03)), limits, features and texture formats
([WG-C04](roadmap.webgpu.slices.md#wg-c04)), errors and the loss of a device
([WG-C05](roadmap.webgpu.slices.md#wg-c05)), buffers ([WG-C06](roadmap.webgpu.slices.md#wg-c06)), textures
and samplers ([WG-C07](roadmap.webgpu.slices.md#wg-c07)), layouts and bind groups
([WG-C08](roadmap.webgpu.slices.md#wg-c08)), pipelines that are checked against their shaders
([WG-C09](roadmap.webgpu.slices.md#wg-c09)), command encoders with their copies
([WG-C10](roadmap.webgpu.slices.md#wg-c10)), passes and render bundles
([WG-C11](roadmap.webgpu.slices.md#wg-c11)), the queue ([WG-C12](roadmap.webgpu.slices.md#wg-c12)), the
adapter without a GPU ([WG-C13](roadmap.webgpu.slices.md#wg-c13)), and the way by which results reach the
host ([WG-C14](roadmap.webgpu.slices.md#wg-c14)). The front end of the shader compiler leads from the source
of a module to its tokens ([WG-S01](roadmap.webgpu.slices.md#wg-s01)), on to its syntax tree
([WG-S02](roadmap.webgpu.slices.md#wg-s02)), to what the names in it stand for
([WG-S03](roadmap.webgpu.slices.md#wg-s03)), to the types of all values
([WG-S04](roadmap.webgpu.slices.md#wg-s04)), to the values of constants
([WG-S05](roadmap.webgpu.slices.md#wg-s05)), to the rules for statements and functions
([WG-S06](roadmap.webgpu.slices.md#wg-s06)), to memory layout and entry points
([WG-S07](roadmap.webgpu.slices.md#wg-s07)), to uniformity ([WG-S08](roadmap.webgpu.slices.md#wg-s08)), to
what a pipeline needs to know about a shader ([WG-S09](roadmap.webgpu.slices.md#wg-s09)), and to the
intermediate form that backends get ([WG-S10](roadmap.webgpu.slices.md#wg-s10)). Guards in that form keep a
shader from doing harm, whatever it gets to work with ([WG-S11](roadmap.webgpu.slices.md#wg-s11)). Two
[decisions](#decisions-to-take) have been taken, on where the code lives and on the revision of the
specification. The others are open, and no person has reviewed the plan. It was drafted with AI assistance,
after reading the repositories it names and measuring what it relies on
([Appendix A](#appendix-a-measurements)).

The plan is one WebGPU implementation, written in C#, between Broiler.Native and the code that wants a
GPU: JavaScript through Broiler.JSeal, and WebAssembly modules through the WebAssembly profile of
Broiler.VM. It uses no third-party code.

This file has the design, the decisions and the milestones. The tasks are in
[roadmap.webgpu.slices.md](roadmap.webgpu.slices.md): one card each, with an owner, what it needs, and
how to tell that it is done.

- [In short](#in-short)
- [What runs where](#what-runs-where)
- [Rules the design keeps](#rules-the-design-keeps)
- [Where things stand](#where-things-stand)
- [Design](#design)
- [Decisions to take](#decisions-to-take)
- [Milestones](#milestones)
- [Where to start](#where-to-start)
- [Work in other repositories](#work-in-other-repositories)
- [How progress is proven](#how-progress-is-proven)
- [Risks](#risks)
- [Not in this plan](#not-in-this-plan)
- [Appendix A: measurements](#appendix-a-measurements)
- [Appendix B: revisions](#appendix-b-revisions)

## In short

- **One core with several ends.** `Broiler.Graphics.WebGpu` holds the objects, all validation and the
  queues, and uses a WGSL compiler front end of its own. The backends below it (Vulkan, Direct3D 12, a
  software adapter) and the bindings above it (JSeal, WebAssembly) are separate packages that know only the
  core.
- **It lives in this repository, in packages of its own.** Today's packages reference none of them, so an
  application that takes only Broiler.Graphics gets neither a script engine nor a shader compiler.
- **JavaScript is bound to JSeal, not to an engine.** One binding then serves Broiler.JS and the
  JavaScript profile of Broiler.VM.
- **Rules come before pictures.** 1,799 of the 3,301 tests in the official conformance suite check the rules
  of the API and of its shader language, WGSL, and not what a GPU computes. They can run on an adapter
  that executes nothing. Both Broiler engines already load the whole suite.
- **Vulkan is the first real backend.** It covers Linux and most Windows machines, its shader format can
  be written directly from C#, and CI can run it without a GPU. Direct3D 12 follows, for Windows
  machines without a Vulkan driver.
- **WebAssembly has to wait for its profile.** That profile refuses every module that imports anything.
  What WebGPU needs from it should go into its milestone WA-6 now, before WA-6 is designed.
- **The way a canvas reaches the window has to change first.** Every frame travels as a PNG inside the
  page's HTML. At 1280×720 that costs about 94 ms before the page is even parsed again. The fix helps
  today's 2D canvas as well, and can start at once.
- **It is a large piece of work.** The cards add up to some 270 to 500 pull requests, 160 to 290 of them up
  to the first GPU canvas on a page. What can be checked without a GPU comes first, and four of the first
  ten changes help Broiler even if the rest never happens.

## What runs where

"JavaScript and WebAssembly" is really five routes, and they do not open at the same time.

| Code that uses the GPU | How it gets there | Opens with |
|---|---|---|
| A script run by a console host, on Broiler.JS or on the VM's JavaScript profile | JSeal | M4 |
| A page in Broiler.Browser, on Broiler.JS | JSeal and HtmlBridge | M6 |
| A page in Broiler.Browser, on the VM | The same binding. HtmlBridge can only attach to a Broiler.JS context today (`IDomBridgeRuntime.Attach(JSContext, …)`), so no page runs on the VM yet. An `Attach` that takes an `IJsRealm` is the first step, as Broiler.Browser's `docs/vm-javascript-profile.md` explains. That is HtmlBridge's work and not part of this plan. | when pages run on the VM |
| A WebAssembly module run by a VM host, compiled from C, C++, Rust or Zig against `webgpu.h` | Imports of the WebAssembly profile | M8, after WA-6 |
| A WebAssembly module inside a page, as Emscripten builds it | Its JavaScript glue calls `navigator.gpu`. That takes the `WebAssembly` JavaScript API, which no Broiler component has. | not planned here |

## Rules the design keeps

### No third-party code

Shipped packages depend on .NET and on Broiler packages, and on nothing else. That excludes Dawn, wgpu,
Tint, naga, SPIRV-Cross and DXC, and binding libraries such as Silk.NET and Vortice.

At run time the code may load what the operating system or the graphics driver installed:
`libvulkan.so.1`, `vulkan-1.dll`, `d3d12.dll`, `dxgi.dll` and `d3d11.dll`. It loads them when they are
first needed, never ships them, and reports no adapter where they are missing.

Developers and CI may check the work with outside tools: the official conformance suite (CTS), the
TypeScript compiler that turns it into JavaScript, `spirv-val`, Microsoft's DXIL validator, Mesa's software
driver and the Vulkan validation layers. Nothing that ships may contain them or need them. Broiler.VM draws
the same line for test262.

Tables generated from the W3C specifications carry the W3C notice, and what is generated from
`webgpu.h` carries its BSD notice. Each notice lands in `THIRD_PARTY_NOTICES.md` in the change that
brings the table.

A test holds the packages to the first two paragraphs ([WG-C01](roadmap.webgpu.slices.md#wg-c01)). They load
no native library themselves, because that is for Broiler.Native to do. Its Vulkan package is held to the
list above once it exists ([WG-V01](roadmap.webgpu.slices.md#wg-v01)).

### Other rules

1. **The core names nobody.** `Broiler.Graphics.WebGpu` references no engine, no platform and no other
   Broiler component except its own WGSL package, not even `Broiler.Graphics`.
2. **Today's packages do not depend on it.** None of the seven packages of this repository references a
   WebGPU package, and only the two bindings reference JSeal or the VM.
3. **Everything is checked once, in the core.** A backend may rely on what it is given. A binding converts
   types and adds no rules of its own.
4. **A mistake in a page stays in the page.** It becomes a JavaScript exception or a GPU error, never a .NET
   exception in the host.
5. **Unsafe code lives in Broiler.Native and in the backend packages.** The core, the WGSL compiler and the
   bindings are safe code.
6. **It works under NativeAOT.** No reflection, no code generated at run time.
7. **The GPU is off until the host turns it on.** Without that, a page has no `navigator.gpu` at all.
8. **A conformance figure is never written down alone.** The pinned revisions and the retained run it came
   from stand beside it.

## Where things stand

What the plan builds on, as read on 2026-12-30 ([revisions](#appendix-b-revisions)).

| Component | What is there | What it means here |
|---|---|---|
| Broiler.Native | 10 Vulkan entry points, in the Linux package, for `libvulkan.so.1` only. Direct3D 11 device creation. No Direct3D 12, nothing for Apple systems. Its declarations carry assurance notes. | New bindings, and a Vulkan package that is not tied to one system. |
| Broiler.Graphics | The Vulkan backend creates a device and draws nothing with it. Only Windows composes a page on the GPU; Linux and Android draw it on the CPU and upload the result. Images are uploaded once and never change. A release packs every package under one version. | Reading a canvas back to the CPU costs little on Linux and Android. Windows is where sharing textures pays. The bindings need [a release of their own](#releases). |
| Broiler.JSeal | Objects, constructors, promises, jobs, whole-buffer copies, structured clone. No property keys that are symbols, no reading part of a buffer, no detaching. | Enough to start. Four additions make it good ([WG-J02](roadmap.webgpu.slices.md#wg-j02) to [WG-J05](roadmap.webgpu.slices.md#wg-j05)). |
| JSeal's VM provider | Moves buffers through typed arrays and joined strings, and gives a realm the profile's default budgets, which never refill. | A realm ends after eleven 1 MiB round trips, or about 2.4 million empty host calls. |
| Broiler.VM, JavaScript profile | Reads a buffer into a span, creates one from a span, detaches one, makes promises. All of it is in the published `0.1.0-preview.6`. | JSeal only has to use it: its slices I02, I04 and I08 are prepared and open. |
| Broiler.VM, WebAssembly profile | Decodes, validates and runs modules, but refuses any import. WA-6 (linking and host imports) has not started. A memory tops out at 64 MiB. | The WebAssembly route waits for WA-6 and for a way to reach a module's memory. |
| Broiler.HtmlBridge | A 2D canvas only. `requestAnimationFrame` always passes 0 as the time. No `OffscreenCanvas`, `ImageBitmap` or `VideoFrame`. The host brings the layout, the network and the cookies. | Animations that use the frame time stand still. Some image sources of the API do not exist yet. The host can bring a GPU canvas in the same way. |
| Broiler.Browser | Each animation step turns the whole document into HTML, compares it with the last, and parses and lays it out again if it differs. A canvas is a PNG in that HTML. | A canvas that changes forces all of that, every frame. |

## Design

### Packages

```text
script in a page or a console host               WebAssembly module (webgpu.h)
                 │                                             │
     Broiler.JSeal (IJsRealm)                   Broiler.VM WebAssembly profile
Broiler.JS │ Broiler.VM JS profile                 host imports, after WA-6
                 │                                             │
 ┌───────────────▼───────────────┐          ┌──────────────────▼──────────────────┐
 │ Broiler.Graphics.WebGpu.JSeal │          │ Broiler.Graphics.WebGpu.WasmImports │
 └───────────────┬───────────────┘          └──────────────────┬──────────────────┘
                 └──────────────────────┬──────────────────────┘
                      ┌─────────────────▼─────────────────┐
                      │      Broiler.Graphics.WebGpu      │  objects, validation, errors,
                      │   + Broiler.Graphics.WebGpu.Wgsl  │  command streams, queues, WGSL
                      └─────────────────┬─────────────────┘
             ┌──────────────────────────┼──────────────────────────┐
   ┌─────────▼─────────┐     ┌──────────▼──────────┐      ┌────────▼────────┐
   │ .Vulkan  (SPIR-V) │     │ .Direct3D12  (DXIL) │      │ .Software (CPU) │
   └─────────┬─────────┘     └──────────┬──────────┘      └─────────────────┘
   Broiler.Native.Vulkan     Broiler.Native.Windows
```

| Package | What it holds | References | First published |
|---|---|---|---|
| `Broiler.Graphics.WebGpu.Wgsl` | Tokens to checked modules, constant evaluation, reflection, the typed intermediate form (IR) | nothing | M6 |
| `Broiler.Graphics.WebGpu` | The object model in C#, every validation rule, error scopes, command streams, queues, the backend contract | `Broiler.Graphics.WebGpu.Wgsl` | M6 |
| `Broiler.Graphics.WebGpu.Vulkan` | The Vulkan backend and the SPIR-V writer | the core, `Broiler.Native.Vulkan` | M6 |
| `Broiler.Graphics.WebGpu.Direct3D12` | The Direct3D 12 backend and the DXIL writer | the core, `Broiler.Native.Windows` | M7 |
| `Broiler.Graphics.WebGpu.Software` | An adapter that runs shaders and rasterizes on the CPU | the core | M9 |
| `Broiler.Graphics.WebGpu.JSeal` | The JavaScript interfaces of the specification | the core, `Broiler.JSeal` | M6, second group |
| `Broiler.Graphics.WebGpu.WasmImports` | The functions of `webgpu.h` as imports for WebAssembly modules | the core, the VM's WebAssembly profile | M8, second group |

The last package is not called `Broiler.Graphics.WebGpu.WebAssembly` on purpose. In this repository that
suffix means the opposite: `Broiler.Graphics.WebAssembly` is Broiler itself running in a browser.

SPIR-V is the form in which Vulkan takes shaders, DXIL is that of Direct3D 12. Each writer sits in the
backend that uses it, so an application that takes only Vulkan carries no DXIL code. The writers are plain
managed code and can be tested on every system. A null adapter, which executes nothing but copies, serves
the tests and demos. It lives [among the tests](../src/tests/Broiler.Graphics.WebGpu.Null) and is never
published.

### Releases

A release of this repository packs every project that is marked as packable. A WebGPU project is not, until
its milestone. The first ones ship with [WG-Q11](roadmap.webgpu.slices.md#wg-q11).

The two bindings need more care, because they reference JSeal and the VM. The platform publishes its
repositories in waves, each after everything it references. Broiler.Graphics is in the third wave today and
JSeal in the fifth. If the bindings went out with the rest of this repository, then in a complete release
everything that builds on Broiler.Graphics would have to wait for the script engines. The table is
calculated from the platform's own list of dependencies ([Appendix B](#appendix-b-revisions)).

| How the bindings go out | Waves for a complete release |
|---|---|
| Today, without WebGPU | 6 |
| With the rest of this repository | 9 |
| On their own, referenced by HtmlBridge | 7 |
| On their own, referenced only by applications | 6 |

The plan takes the last line. The two bindings form a second release group
([decision 13](#decisions-to-take)), and HtmlBridge references no WebGPU package. Its session options
already let a host bring the layout, the network and the cookies. One more member lets it bring a kind of
canvas context ([WG-P06](roadmap.webgpu.slices.md#wg-p06)), and the browser fills that place with the JSeal
binding and a backend ([WG-P07](roadmap.webgpu.slices.md#wg-p07)).

### What it looks like in code

A sketch to show where the seams are. The names are not final, but for two parts that exist: what a host
implements ([`IGpuHost`](../src/Broiler.Graphics.WebGpu/IGpuHost.cs), since WG-C14), and the contract with
the backends ([`Backends`](../src/Broiler.Graphics.WebGpu/Backends), since WG-C03). What the two sides
promise each other is written there.

```csharp
// A host gives a realm a GPU, with the backends it chose, in order of preference.
var gpu = new GpuInstance(new GpuInstanceOptions
{
    Backends = [new VulkanBackend(), new SoftwareBackend()],
    Host = eventLoop,                              // IGpuHost, below
});
GpuBinding.Install(realm, navigator, gpu);         // from the JSeal binding: navigator.gpu exists from here on
```

```csharp
/// <summary>What a host implements: the one way by which the core says something later.</summary>
public interface IGpuHost
{
    /// <summary>Runs an action soon, on the page's thread. Called from any thread.</summary>
    void Post(Action action);

    /// <summary>More results are sure to come than before, or fewer. A capture waits for all of them.</summary>
    void ExpectedResultsChanged(int change);
}
```

```csharp
/// <summary>What a backend implements. The core has checked everything before it calls.</summary>
public interface IGpuBackendDevice : IDisposable
{
    Created<IGpuBackendBuffer> CreateBuffer(BufferPlan plan, string label);
    Created<IGpuBackendTexture> CreateTexture(TexturePlan plan, string label);
    // … one member for each kind of thing, which goes back through its Dispose

    ulong Submit(ReadOnlySpan<CommandStream> streams);     // answers a serial number
    ulong FinishedSerial { get; }
    bool WaitFor(ulong serial, TimeSpan timeout);
}

/// <summary>What takes the commands: a stream calls one method for each when it is replayed.</summary>
public interface ICommandTarget
{
    void UseBuffer(IGpuBackendBuffer buffer, ResourceUses uses);    // comes before what uses it
    void BeginRenderPass(in RenderPassPlan pass);
    void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);
    // … one member for each kind of command
}
```

Without any script, the same objects are an ordinary C# API: `adapter.RequestDeviceAsync()`,
`device.CreateBuffer(…)`, `encoder.Finish()`. The bindings are its first two users and get no private door.

### From a script call to the GPU

1. Script calls `pass.draw(3)`. JSeal hands the call to the binding, which checks that `this` really is a
   render pass, converts the arguments as Web IDL says, and calls the core.
2. The core checks the call against the state of the pass and appends a small fixed-size record to a
   command stream. No native call happens.
3. `encoder.finish()` closes the stream. It now has the commands and, for each render pass and each
   dispatch, the list of resources used and how.
4. `queue.submit()` checks that every resource is still alive and not mapped, and puts a clear before the
   first use of whatever was never written. What the page has written through the queue since the last
   submission goes along, in front. The backend turns the streams into native commands. It learns what a
   pass uses before the pass starts, so it can place the barriers.
5. When the GPU is done, the resources can be reused, waiting maps complete and promises settle.

Recording first and translating later is what makes the rest simple. Barriers and clears must come
before a pass begins. Errors in an encoder only surface at `finish()`. And the same stream drives the null
adapter, the software adapter and a text dump for debugging.

### Who runs on which thread

- **The page's thread** makes every call, and the core validates right there. The specification speaks of
  a content timeline and a device timeline; both run on this thread. Results are still delivered later,
  as script expects.
- **Pool threads** compile pipelines for `createRenderPipelineAsync` and its sibling.
- **One thread per device** sleeps until the GPU reaches the next submission, and only while a result
  depends on that. It stays a tenth of a second longer, so that an animation does not start one for every
  frame.
- **Results go back through the host.** The core never touches a realm. When a result is ready, the host
  gets one action to run on the page's thread, and whatever else is ready by then comes with it. The JSeal
  binding runs that action inside a single call into the realm ([WG-J09](roadmap.webgpu.slices.md#wg-j09)),
  because on the VM every call from outside costs a turn of its own.
- **What a page has dropped** goes back in such an action as well. Finalizers ask for one when the collector
  has found something. So does a timer two seconds after a submission, because a submission holds on to what
  it uses until someone sees that the GPU has finished. What a page writes through the queue is submitted
  then too, if nothing else has done that. In this way a page that has stopped drawing gives back its memory
  too.

A page counts as busy while a result is outstanding, so that a capture waits for it. `device.lost` must
not count: it normally never settles, and a page that asks for it would never be finished.

### Compiling WGSL

```text
WGSL text ─► tokens ─► syntax tree ─► names and types ─► rules ─► checked module
                                                          │        │
                             messages for the page ◄──────┤        │ at pipeline creation:
                             reflection for the core ◄────┘        │ pipeline constants, one entry point
                                                                   ▼
                                                                  IR
                                                                   │
                                                        safety passes (bounds, zeroing)
                                                                   │
                                              ┌────────────────────┼────────────────────┐
                                              ▼                    ▼                    ▼
                                        SPIR-V words        DXIL container         CPU program
```

When a pipeline sets constants, the checks that look at values run once more, now with these. So the IR has no
open constants, and nothing behind it has to know that there were any.

There is one front end and one IR. The IR is typed, structured (no jumps, as in WGSL itself) and has a
verifier and a text form, so each writer can be tested without the others. Each of its instructions does one
thing, and an index that only the running shader knows is in one kind of instruction and nowhere else.

The safety passes belong to the IR and not to the writers: an index that leaves its array, a division by
zero and memory that was never written must be harmless on every backend, and one implementation of each is
easier to trust than three. They put guards in front of everything that can go wrong while a shader runs. A
backend gets shaders with all of them, unless it says what the GPU or its driver guards already.

### Memory a page can see

`getMappedRange()` gives script an `ArrayBuffer` that must become unusable at `unmap()`. Both engines keep
the storage of their buffers to themselves. So a mapped range is a copy: bytes go in when script asks for
the range, come back out at `unmap()`, and then the buffer is detached.

Detaching already works through JSeal, by cloning the buffer with itself in the transfer list. A direct
operation is cheaper and clearer ([WG-J02](roadmap.webgpu.slices.md#wg-j02)). One gap stays open until the
engines learn about it: the specification forbids a page to detach a mapped range itself, and on both
engines `transfer()` does it today ([WG-J05](roadmap.webgpu.slices.md#wg-j05)).

### What goes wrong, and who hears of it

| What happened | What the page sees |
|---|---|
| A wrong type, a missing member, a number out of its range | An exception from the call itself |
| Wrong use of the API | An invalid object, and one error in the innermost matching error scope or in `uncapturederror`. If the page does not handle that, the host's log has it. |
| No memory | `GPUOutOfMemoryError`, the same way |
| The driver refused something valid, or our code failed | `GPUInternalError`, the same way, and an entry in the host's log |
| The device is gone | `device.lost` settles, and then everything that was waiting for the GPU. Later calls do nothing and report nothing, as specified. Unless the page destroyed the device itself, the host's log has an entry. |

The C# API throws where script gets an exception or a rejected promise, and the bindings translate. An
`ArgumentException` is a `TypeError`. An `ArgumentOutOfRangeException` and an `OutOfMemoryException` are a
`RangeError`, an `InvalidOperationException` is an `OperationError`, and a cancelled task is an
`AbortError`.

### A canvas on the screen

The route has three stages, and each is useful without the next.

1. **By reference** (M6). HtmlBridge puts a name for the canvas's pixels into the document where a PNG is
   now, and the painter looks the pixels up. A change to the canvas repaints it, and does not touch the
   document. This serves the 2D canvas too.
2. **By reading back** (M6). A GPU canvas copies its finished texture into memory the CPU can read, one
   frame behind, and HtmlBridge shows it under that same name. This works with every backend on every
   system.
3. **By sharing** (M10). On Windows, Direct2D draws the texture itself, where both sides use the same
   graphics card. If they do not, stage 2 stays in charge.

### WebAssembly modules

A module needs three things that its profile does not offer today: imports, access to its memory from the
imported function, and a way to hear about results later.

- **Imports** are WA-6. The channel it plans carries 64-bit integers in and one out. The functions of
  `webgpu.h` fit that: none has more than seven parameters, and the C calling convention for WebAssembly
  passes structures as addresses anyway.
- **Memory** is missing from that plan. The JavaScript profile solved the same problem in its decision
  JSD-0024: registering a capability is the *permission*, and the *channel* is a surface that the profile
  hands to the host, valid only during a call. The proposal is to do the same here
  ([WG-W01](roadmap.webgpu.slices.md#wg-w01), [WG-W02](roadmap.webgpu.slices.md#wg-w02)).
- **Later results** normally arrive through C callbacks, and the profile excludes calling a module's
  function by reference. So the host never does. A small C file, compiled into the module, keeps the
  callbacks, asks the host which operations have finished, and calls them itself
  ([WG-W05](roadmap.webgpu.slices.md#wg-w05)).

## Decisions to take

Decisions 1 and 12 have been taken. The others have a recommendation, which the plan assumes, and the last
column says when the answer is needed.

| # | Question | Recommendation | Why, and what it costs | By |
|---|---|---|---|---|
| 1 | Where does the code live? | **Taken on 2026-12-30: in this repository**, as packages `Broiler.Graphics.WebGpu.*` | The core, the renderers and the canvas work (WG-P11, WG-P12) can change together. The cost is care with releases, which is decision 13. | taken |
| 2 | What is JavaScript bound to? | JSeal only | One binding for both engines. Binding to the VM directly would save part of the 0.5 to 1 µs per call and double the work. | M0 |
| 3 | Which backend first? | Vulkan, then Direct3D 12. The software adapter whenever there is room. | See [In short](#in-short). The first Windows release then needs a Vulkan driver, which graphics card drivers normally install and virtual machines normally lack. | M0 |
| 4 | Which Vulkan? | 1.3. The Linux renderer here asks for 1.2. | 1.3 brings dynamic rendering and simpler barriers, which removes two caches and most special cases. Machines whose driver stops at 1.2 get no adapter. | M4 |
| 5 | How do shaders reach Direct3D 12? | Write DXIL directly. Do not use `d3dcompiler_47.dll`. | The DLL stops at shader model 5.1, so no `f16` and no subgroups. It would put a large C++ compiler in the process, fed by pages. Microsoft's documentation calls the copy in the Windows SDK "not a system component". DXIL is the harder path, so M7 starts with a trial ([WG-D01](roadmap.webgpu.slices.md#wg-d01)). | M7 |
| 6 | Is the binding written by hand? | Generated from the pinned IDL by a small tool in the repository; the output is committed | 163 dictionary members and 277 enum values are easy to get wrong and tedious to review. | M3 |
| 7 | Do mapped ranges copy? | Yes, at first | Sharing storage with an engine changes JSeal's contract. Do it only if a measurement asks for it. | M3 |
| 8 | Is unsafe code allowed? | In Broiler.Native and the backends, for function pointers | A call through a function pointer costs 2 ns, through today's `ComVtable` 31 ns. A frame makes thousands. | M4 |
| 9 | Which interface do WebAssembly modules get? | `webgpu.h`, plus the small C file | The header is declared stable, and Dawn and Emscripten's WebGPU port are written to it. WASI's proposal is in phase 2 and needs the component model, which the VM's profile leaves out. | M8 |
| 10 | Is it on by default? | Off, until M11 | Pages would be driving the graphics driver from inside the browser's own process. | M6 |
| 11 | What does a page learn about the graphics card? | Nothing: the four strings of `GPUAdapterInfo` stay empty unless the host fills them in | The specification allows it, and Broiler tests itself against fingerprinting pages. | M6 |
| 12 | Which revision of the specification? | **Taken on 2026-12-30: one pinned set** ([Appendix B](#appendix-b-revisions)), moved only by [WG-Q10](roadmap.webgpu.slices.md#wg-q10) | The specification is a living draft. | taken |
| 13 | How are the packages released? | In two groups: the bindings on their own, after JSeal and the VM; everything else with this repository | One group would take a complete release of the platform from six waves to nine ([Releases](#releases)). The cost is a second release workflow, as Broiler.JS had until 2026-12-28. | M6 |

## Milestones

```text
M0 ──► M1 ──┬──► M3 ──► M4 ──► M5 ──┬──► M6 ──┬──► M10
  └──► M2 ──┘                       ├──► M7 ──┴──► M11
                                    ├──► M8 (also needs WA-6 in Broiler.VM)
                                    └──► M9
```

The last column adds up the sizes on the cards, where S is one pull request, M two to four and L five to
ten. There are no dates, because there is nothing yet to base one on.

| Milestone | When it is done, you can | Pull requests |
|---|---|---|
| [M0 Ground rules](#m0-ground-rules) | see empty packages that only accept the right things | 4 |
| [M1 A device that says no correctly](#m1-a-device-that-says-no-correctly) | use the whole API from C#, without shaders and without a GPU | 22 to 41 |
| [M2 WGSL understood](#m2-wgsl-understood) | get a precise verdict on any shader, and a pipeline checked against it | 31 to 60 |
| [M3 JavaScript sees navigator.gpu](#m3-javascript-sees-navigatorgpu) | run over half of the official suite's tests on both engines | 22 to 36 |
| [M4 The first real computation](#m4-the-first-real-computation) | run a compute shader from a script on a graphics card | 28 to 54 |
| [M5 Rendering](#m5-rendering) | render from a script into a texture | 27 to 50 |
| [M6 On a page](#m6-on-a-page) | open a page with a spinning cube in Broiler.Browser | 22 to 40 |
| [M7 Windows without Vulkan](#m7-windows-without-vulkan) | do the same on Direct3D 12 | 44 to 86 |
| [M8 WebAssembly modules](#m8-webassembly-modules) | run a C program that uses `webgpu.h` on the VM | 15 to 28 |
| [M9 Broiler's own adapter](#m9-broilers-own-adapter) | render the same pixels on every machine, with no driver | 23 to 46 |
| [M10 Frames without copies, and Android](#m10-frames-without-copies-and-android) | show a full-window canvas on Windows without reading it back, and one on Android | 14 to 27 |
| [M11 Fit to be on by default](#m11-fit-to-be-on-by-default) | decide that every page may use it | 15 to 28 |

A first public preview is possible after M6, with the switch off. M7, M8 and M9 do not depend on each other,
and M11 does not need M10. M10 shares textures on Windows through Direct3D 12, so that part comes after M7.

Some cards can start before their milestone does. The compiler in M2 needs only M0, though its last two
cards, WG-C09 and WG-C11, also need M1. In M6, WG-P01, WG-P02, WG-P03 and WG-P06 need nothing from this
repository. The imports in M8 need M1 and WA-6. In M9, WG-R01 needs WG-S11 and no graphics card.

The longest chain of cards that have to follow one another runs through the shader compiler: WG-C01, WG-S01
to WG-S05, WG-S07, WG-S09, WG-S10, WG-S11, WG-V04, WG-V09, WG-V10, WG-Q11, WG-P07 and WG-Q05. Up to M6 it
takes 44 to 85 of the 156 to 285 pull requests. More people can do the work beside that chain, but they
cannot shorten it.

### M0 Ground rules

The packages exist as empty projects that can only be filled the right way, and the repositories they depend
on know what is coming.

Slices: [WG-C01](roadmap.webgpu.slices.md#wg-c01), [WG-N01](roadmap.webgpu.slices.md#wg-n01),
[WG-W01](roadmap.webgpu.slices.md#wg-w01), [WG-Q01](roadmap.webgpu.slices.md#wg-q01).

Done when:

- decisions 2 and 3 have an answer from the owner;
- the empty projects build and test on Windows and Linux, a release still contains the seven packages it
  contains today, and the architecture test fails for each planted violation: a third-party package, a core
  that references a backend, one of today's packages that references WebGPU, a package that loads a native
  library itself;
- both engines load every file of the pinned suite in CI, 700 files with 3,301 tests; and
- the WebAssembly profile's plan for WA-6 names what WebGPU needs, or records why it refuses.

### M1 A device that says no correctly

Everything that needs no shader, in C#, on a null adapter that executes nothing but copies.

**Status:** Done on 2026-12-31.

Slices: [WG-C02](roadmap.webgpu.slices.md#wg-c02) to [WG-C08](roadmap.webgpu.slices.md#wg-c08),
[WG-C10](roadmap.webgpu.slices.md#wg-c10), [WG-C12](roadmap.webgpu.slices.md#wg-c12) to
[WG-C14](roadmap.webgpu.slices.md#wg-c14).

Done when:

- a C# program can create every object that needs no shader, record copies, submit them and read the
  result back;
- the specification's own rule lists serve as the checklist: it has 98 lists with 491 rules, and each rule
  in the sections covered so far has a test that breaks only that rule and gets exactly one error; and
- recording commands allocates nothing once the pools are warm.

### M2 WGSL understood

The compiler front end, and the checks that need to know what is in a shader.

**Status:** Done on 2027-01-01.

Slices: [WG-S01](roadmap.webgpu.slices.md#wg-s01) to [WG-S10](roadmap.webgpu.slices.md#wg-s10),
[WG-C09](roadmap.webgpu.slices.md#wg-c09), [WG-C11](roadmap.webgpu.slices.md#wg-c11).

Done when:

- the 132 examples in the WGSL specification get the verdict that its text gives them. This takes a list
  made by hand: the markup expects errors in 7 of them, the text calls 3 of those valid, and other examples
  mix valid and invalid lines. The list is in the conformance program. Where an example breaks a rule that
  the specification has elsewhere, the rule counts;
- the IR of every accepted module passes the verifier and survives a round trip through its text form;
- pipelines are checked against their shaders on the null adapter; and
- compile time and memory grow in proportion to the size of the source, up to the limits WGSL sets.

### M3 JavaScript sees navigator.gpu

The JavaScript interfaces, and the first figures from the official suite.

Slices: [WG-J01](roadmap.webgpu.slices.md#wg-j01) to [WG-J04](roadmap.webgpu.slices.md#wg-j04),
[WG-J06](roadmap.webgpu.slices.md#wg-j06) to [WG-J10](roadmap.webgpu.slices.md#wg-j10),
[WG-J12](roadmap.webgpu.slices.md#wg-j12) to [WG-J14](roadmap.webgpu.slices.md#wg-j14),
[WG-S12](roadmap.webgpu.slices.md#wg-s12), [WG-S13](roadmap.webgpu.slices.md#wg-s13),
[WG-Q03](roadmap.webgpu.slices.md#wg-q03).

Done when:

- the 1,799 tests of `api,validation`, `shader,validation` and `idl` run on Broiler.JS and on the VM against
  the null adapter, a selection for each pull request and all of them on the main branch;
- every test that fails is listed with its reason, and so is every test on which the two engines differ;
  and
- the binding runs without a DOM, so that a console host and the suite can use it.

On Broiler.JS this needs nothing from other repositories. WG-J01 to WG-J04 make the VM practical and the
binding faster, and the binding can start before they land.

### M4 The first real computation

Compute shaders on Vulkan, from script to hardware and back.

Slices: [WG-N02](roadmap.webgpu.slices.md#wg-n02), [WG-N03](roadmap.webgpu.slices.md#wg-n03),
[WG-V01](roadmap.webgpu.slices.md#wg-v01) to [WG-V07](roadmap.webgpu.slices.md#wg-v07),
[WG-S11](roadmap.webgpu.slices.md#wg-s11), [WG-J15](roadmap.webgpu.slices.md#wg-j15),
[WG-Q02](roadmap.webgpu.slices.md#wg-q02).

Done when:

- one sample script, a small simulation, gives the same numbers on Broiler.JS and on the VM, in CI on
  Mesa's software driver and by hand on one real graphics card;
- every SPIR-V module produced in CI passes `spirv-val`, and the validation layers report nothing;
- the compute part of `api,operation` and `shader,execution` runs, and the results are recorded as the
  first floor ([ratchet](#how-progress-is-proven)); and
- the process ends without native objects left behind.

### M5 Rendering

Textures, render pipelines and everything else in the core API, still off screen.

Slices: [WG-V08](roadmap.webgpu.slices.md#wg-v08) to [WG-V14](roadmap.webgpu.slices.md#wg-v14),
[WG-V16](roadmap.webgpu.slices.md#wg-v16), [WG-V17](roadmap.webgpu.slices.md#wg-v17),
[WG-J11](roadmap.webgpu.slices.md#wg-j11), [WG-Q04](roadmap.webgpu.slices.md#wg-q04).

Done when:

- the sample scenes (a triangle, a textured cube with depth, a shadow map, multisampling, instancing)
  match their reference images on Mesa's driver;
- all of `api,operation` (267 tests) and `shader,execution` (1,123 tests) runs, with every failure listed;
  and
- the same scenes run on Windows through the installed Vulkan driver, on cards from at least two of NVIDIA,
  AMD and Intel.

### M6 On a page

A GPU canvas in Broiler.Browser, on Windows and Linux.

Slices: [WG-P01](roadmap.webgpu.slices.md#wg-p01) to [WG-P09](roadmap.webgpu.slices.md#wg-p09),
[WG-V15](roadmap.webgpu.slices.md#wg-v15), [WG-Q05](roadmap.webgpu.slices.md#wg-q05),
[WG-Q07](roadmap.webgpu.slices.md#wg-q07), [WG-Q11](roadmap.webgpu.slices.md#wg-q11).

Done when:

- a page with a spinning cube animates, and while only the canvas changes, the document is not
  serialised, parsed or laid out (counted, not judged by eye);
- `drawImage(gpuCanvas, …)` and `toDataURL()` give the canvas's picture, and so does a capture from the
  command line;
- with the switch off, or on a page that is not a secure context, `'gpu' in navigator` is false;
- the time per frame stays within the budget set in WG-Q07; and
- a project that references only `Broiler.Graphics` restores exactly what it restored before.

### M7 Windows without Vulkan

Direct3D 12, with shaders written as DXIL.

Slices: [WG-N04](roadmap.webgpu.slices.md#wg-n04), [WG-D01](roadmap.webgpu.slices.md#wg-d01) to
[WG-D13](roadmap.webgpu.slices.md#wg-d13).

Done when:

- everything that closes M4 and M5 also runs on WARP, the software Direct3D 12 device of Windows, on the
  Windows CI machine, with a list of failures of its own;
- the sample scenes match the Vulkan pictures within the stated tolerance; and
- the browser uses Direct3D 12 where there is no Vulkan driver, and a host can choose either.

### M8 WebAssembly modules

Needs M4 for compute, M5 for rendering, and WA-6 in Broiler.VM.

Slices: [WG-W02](roadmap.webgpu.slices.md#wg-w02) to [WG-W08](roadmap.webgpu.slices.md#wg-w08).

Done when:

- a C program compiled against an unchanged `webgpu.h` runs the simulation of M4 and one scene of M5 on
  the VM, and its results equal those of the JavaScript version;
- a module that passes bad addresses, stale handles or absurd sizes gets an error or a trap, and the host
  carries on; and
- a composition that does not offer WebGPU refuses such a module before running it.

### M9 Broiler's own adapter

A software adapter. It is the only one that is Broiler's all the way down: the same pixels on every
system, for captures and for machines without a driver.

Slices: [WG-R01](roadmap.webgpu.slices.md#wg-r01) to [WG-R07](roadmap.webgpu.slices.md#wg-r07).

Done when:

- it runs `api,operation` and `shader,execution` with a list of failures of its own;
- Windows and Linux give identical bytes for every sample scene; and
- it reports itself as a fallback adapter, and script that asks with `forceFallbackAdapter` gets it.

### M10 Frames without copies, and Android

Slices: [WG-N05](roadmap.webgpu.slices.md#wg-n05), [WG-N06](roadmap.webgpu.slices.md#wg-n06),
[WG-P11](roadmap.webgpu.slices.md#wg-p11) to [WG-P13](roadmap.webgpu.slices.md#wg-p13),
[WG-V18](roadmap.webgpu.slices.md#wg-v18).

Done when:

- on Windows a canvas frame reaches the window without its pixels passing through CPU memory;
- two different graphics cards, a lost device on either side, and a driver without the needed extensions
  each fall back to reading back, without a wrong or missing frame; and
- the spinning cube runs in the Android browser on one real device.

### M11 Fit to be on by default

The switch may flip once the owner is satisfied with these.

Slices: [WG-J05](roadmap.webgpu.slices.md#wg-j05), [WG-P10](roadmap.webgpu.slices.md#wg-p10),
[WG-S14](roadmap.webgpu.slices.md#wg-s14), [WG-Q06](roadmap.webgpu.slices.md#wg-q06),
[WG-Q08](roadmap.webgpu.slices.md#wg-q08) to [WG-Q10](roadmap.webgpu.slices.md#wg-q10).

Done when:

- no test of the suite fails without a written reason, on any supported adapter;
- the threat model has been reviewed by a person, and every door it names has a fuzz target that has run;
- the hardware table has an entry for each claimed combination of system, vendor and driver; and
- `HUMAN_REVIEW.md` covers the exact revision that ships.

## Where to start

The first four help Broiler even if WebGPU is never finished.

1. **[WG-P02](roadmap.webgpu.slices.md#wg-p02)**, HtmlBridge: give `requestAnimationFrame` callbacks the
   time. A small fix; pages that animate by it stand still today.
2. **[WG-P01](roadmap.webgpu.slices.md#wg-p01)**, HtmlBridge and HTML: hand canvas pixels to the painter by
   reference.
3. **[WG-J01](roadmap.webgpu.slices.md#wg-j01)**, JSeal: use the VM's own buffer operations. The work is
   prepared and the package it waited for is out.
4. **[WG-W01](roadmap.webgpu.slices.md#wg-w01)**, VM: put the memory question into WA-6 while it is open.
5. **[WG-C01](roadmap.webgpu.slices.md#wg-c01)**: the empty projects and their architecture test. Done.
6. **[WG-Q01](roadmap.webgpu.slices.md#wg-q01)**: the pins, and the suite loading on both engines. Done.
7. **[WG-N01](roadmap.webgpu.slices.md#wg-n01)**, Native: the record for a Vulkan package.
8. **[WG-C02](roadmap.webgpu.slices.md#wg-c02)**: the object model. Done.
9. **[WG-C03](roadmap.webgpu.slices.md#wg-c03)**: command streams and the contract for backends. Done.
10. **[WG-C04](roadmap.webgpu.slices.md#wg-c04)**: limits, features and formats as generated tables. Done.
11. **[WG-S01](roadmap.webgpu.slices.md#wg-s01)**: the WGSL tokenizer. Done.
12. **[WG-C14](roadmap.webgpu.slices.md#wg-c14)**: results go back through the host. Done.
13. **[WG-C05](roadmap.webgpu.slices.md#wg-c05)**: error scopes, uncaptured errors and losing the device.
    Done.
14. **[WG-C06](roadmap.webgpu.slices.md#wg-c06)**: buffers and their mapping states, the first real objects of
    a device. Done.
15. **[WG-C07](roadmap.webgpu.slices.md#wg-c07)**: textures, views and samplers. Done.
16. **[WG-C08](roadmap.webgpu.slices.md#wg-c08)**: layouts and bind groups. Done.
17. **[WG-C10](roadmap.webgpu.slices.md#wg-c10)**: command encoders and copies. Done.
18. **[WG-C13](roadmap.webgpu.slices.md#wg-c13)**: the null adapter. Done.
19. **[WG-C12](roadmap.webgpu.slices.md#wg-c12)**: the queue, the last card of M1. Done.
20. **[WG-S02](roadmap.webgpu.slices.md#wg-s02)**: the WGSL parser. Done.
21. **[WG-S03](roadmap.webgpu.slices.md#wg-s03)**: names and declarations in WGSL. Done.
22. **[WG-S04](roadmap.webgpu.slices.md#wg-s04)**: types, conversions and overloads in WGSL. Done.
23. **[WG-S05](roadmap.webgpu.slices.md#wg-s05)**: the values of constants in WGSL. Done.
24. **[WG-S06](roadmap.webgpu.slices.md#wg-s06)**: the rules for statements and functions in WGSL. Done.
25. **[WG-S07](roadmap.webgpu.slices.md#wg-s07)**: memory layout and entry points in WGSL. Done.
26. **[WG-S08](roadmap.webgpu.slices.md#wg-s08)**: uniformity in WGSL. Done.
27. **[WG-S09](roadmap.webgpu.slices.md#wg-s09)**: reflection and pipeline constants in WGSL. Done.
28. **[WG-C09](roadmap.webgpu.slices.md#wg-c09)**: pipelines in the core, checked against what the compiler
    tells about their shaders. Done.
29. **[WG-S10](roadmap.webgpu.slices.md#wg-s10)**: the intermediate form, in which pipelines give their
    shaders to backends. Done.
30. **[WG-C11](roadmap.webgpu.slices.md#wg-c11)**: passes, bundles and conflicting uses, the last card of M2.
    Done.
31. **[WG-S11](roadmap.webgpu.slices.md#wg-s11)**: the safety passes, which every backend needs in front of its
    shader writer. Done.
32. **[WG-V04](roadmap.webgpu.slices.md#wg-v04)**: SPIR-V for compute shaders. It needs no graphics card and
    nothing from Broiler.Native, and the longest chain of cards goes on with it.

## Work in other repositories

JSeal's rule applies to every pair: merge and verify the upstream change, publish it, raise the pin, and
only then use it. Candidates are tried from a local feed.

| Repository | Slices |
|---|---|
| Broiler.Native | WG-N01 to WG-N06 |
| Broiler.JSeal | WG-J01 to WG-J05 |
| Broiler.JS | the engine side of WG-J02 and WG-J05 |
| Broiler.VM | WG-W01, WG-W02, its part of WG-J04 and WG-J05, and WA-6 itself |
| Broiler.HtmlBridge | WG-P01 to WG-P03, WG-P06, WG-P08, WG-P10, and its part of WG-P09 |
| Broiler.HTML | the painter's side of WG-P01 |
| Broiler.Browser | the window's side of WG-P03, WG-P07 and WG-P13 |

Everything else is work in this repository.

## How progress is proven

**The official suite is the measure.** The WebGPU CTS is pinned by commit and never copied into a
repository. It turns into JavaScript with the TypeScript compiler alone. A host program loads it through
JSeal, so both engines run the same files, and it needs none of JSeal's unfinished module support.

| Part of the suite | Tests | Cases | Sub-cases | Needs a real backend | First used in |
|---|---|---|---|---|---|
| `shader,validation` | 1,051 | 47,608 | 682,512 | no | M3 |
| `api,validation` | 721 | 44,099 | 401,929 | no | M3 |
| `idl` | 27 | 130 | 130 | no | M3 |
| `shader,execution` | 1,123 | 183,935 | 881,178 | yes | M4, M5 |
| `api,operation` | 267 | 10,754 | 353,599 | yes | M4, M5 |
| `web_platform` | 54 | 3,179 | 63,223 | yes, and a page | M6 |
| `compat`, `util` and others | 58 | 687 | 959 | mixed | M11 |
| Together | 3,301 | 290,392 | 2,383,530 | | |

That is too much for every pull request. Pull requests run a fixed selection, and the main branch runs the
whole suite in shards.

**Results may only get better.** The first recorded run of each part, on each adapter and engine, is its
floor. A test that passed and now fails breaks the build. A test that fails is listed with a reason; a list
entry without one is a bug in the list.

| Lane | Runs | Where |
|---|---|---|
| Unit tests | Core, compiler, bindings, shader writers | Windows and Linux |
| Validation | `api,validation`, `shader,validation` and `idl` on the null adapter, on both engines | Linux |
| Vulkan | Execution tests and scenes on Mesa's software driver, with `spirv-val` and the validation layers | `ubuntu-24.04`, from its own packages |
| Direct3D 12 | The same on WARP, from M7 on | `windows-latest` |
| Pages | `web_platform` and the spinning cube, from M6 on | Broiler.Browser |
| NativeAOT | The samples, published and run | Windows and Linux |
| Hardware | The same tests and scenes, before each release | by hand; results are kept |

The unit tests run with this repository's other tests. The long lanes are a workflow of their own that
starts only when WebGPU files change, so a change to a codec does not wait for them. As with the OpenGL
tests, a missing driver skips the Vulkan lane on a developer's machine and fails it in CI.

**Three things check a shader.** `spirv-val` says whether the output is legal, the execution tests whether
it computes the right thing, and once M9 is there, a second and independent implementation whether the two
agree.

## Risks

| Risk | Why it is real | What the plan does about it |
|---|---|---|
| The compiler and the rules are a large part of the work | The two specifications are 40,000 lines of source | M1 and M2 come first, need no GPU, and are measured by the suite in M3 |
| A driver crash takes the browser with it | Broiler has no separate GPU process | Off by default until M11; a list of tested hardware; a separate process stays an option |
| Realms on the VM run out | Allowances never refill. With the default ones, a page that makes 2,000 GPU calls per frame ends after about 20 seconds. | WG-J01 and WG-J04. The profile's hard maxima are finite as well, so a page that runs for hours needs a decision by the VM's owner. |
| Releases of this repository get tied to the script engines | The bindings reference JSeal and the VM, which are published later than Broiler.Graphics | Two release groups, a guard that keeps JSeal and the VM out of every other package (WG-C01), and nothing packable before WG-Q11 |
| WA-6 has not started | It is a milestone of its own in Broiler.VM | WG-W01 now; nothing but M8 waits for it |
| The specification moves | It is a living draft. The last commit to it was two days before this plan. | Pins, and a slice that moves them |
| Broiler.Native wants an assurance note on every declaration | Vulkan alone brings an estimated 130 functions, and structures to match | A generator writes the declarations with their notes; a test checks every size and offset. Reviewing them still takes a person. |
| DXIL is LLVM bitcode with few descriptions | It is the largest unknown in M7 | A trial first (WG-D01). If it fails, HLSL through `d3dcompiler_47.dll` remains, with its limits. Vulkan already covers most Windows machines with a graphics card. |
| The garbage collector decides when GPU memory is freed | A dropped texture is a few bytes to .NET and many megabytes to the card | `destroy()`, collections that the device asks for when it holds much more than before, a cap per page (WG-C02, WG-Q05) |
| Calls from script are not free | 0.25 to 0.35 µs on Broiler.JS, 0.5 to 1 µs on the VM | Fine for thousands per frame. WG-J11 keeps the binding from adding garbage to that. |
| Nobody reviews it | Broiler's own rule asks for a person's review before a release | WG-Q09, and slices small enough to read |

## Not in this plan

| Left out | What would change that |
|---|---|
| A Metal backend for macOS and iOS | A Broiler application for those systems. Broiler.Native has nothing for them yet. The system compiles Metal's shader language itself, so the rule against third-party code would hold. |
| The `WebAssembly` JavaScript API | A component that takes on both VM profiles. The WebAssembly profile's roadmap (section 17) explains the price. |
| WASI's `wasi:webgpu` | The component model in the VM's profile |
| WebGL, WebNN, WebXR | Plans of their own |
| Compatibility mode on OpenGL ES | A need for Android devices without a recent Vulkan |
| Several queues, ray tracing, features outside the specification | The specification |
| A claim that this is a sandbox | Nothing in this plan |

Worth considering later:

- **A Broiler.Graphics renderer on this core.** One GPU path for Windows, Linux and Android would do what
  the Vulkan replay in [this repository's roadmap](roadmap.md#linux-backends) is meant to do, and a canvas
  would need no sharing at all. Both would live here, so it is worth choosing before anyone starts on that
  replay.
- **The browser's own `navigator.gpu`**, for Broiler applications that run inside another browser.
- **GPU work in a process of its own**, so that a driver crash costs a canvas and not the browser.
- **Video frames** through `importExternalTexture()`. Broiler.Media's Windows player draws straight into a
  window and hands out no frames, so this starts there.
- **The software adapter's shaders on Broiler.VM's universal bytecode**, which has a machine-code writer
  under way.

## Appendix A: measurements

Taken on 2026-12-30 in one Linux container (Ubuntu 24.04, 4 cores of an Intel Xeon at 2.1 GHz, .NET SDK
10.0.116, Release, JIT) against published packages: Broiler.JSeal `0.1.0-preview.9` and what it brings,
Broiler.Graphics `0.1.0-preview.24`. One machine and small probes: read them as orders of magnitude.
WG-Q01 and WG-Q07 turn the ones that matter into repeatable checks.

| Question | Broiler.JS | Broiler.VM |
|---|---|---|
| One host call with three numbers | 248 ns | 528 ns |
| `pass.setBindGroup(0, g)`, both objects checked | 351 ns | 984 ns |
| A new 1 MiB `ArrayBuffer` from host bytes | 1.1 ms | 149 ms |
| Reading 1 MiB back | 0.9 ms | 92 ms |
| 1 MiB round trips in one realm | 256, then stopped by the probe | ended the realm after 11 |
| Empty host calls in one realm | 3,000,000, then stopped by the probe | ended the realm after 2,380,899 |
| Detaching with `Clone(buffer, [buffer])` | works | works |
| A page calling `transfer()` on a host's buffer | detaches it | detaches it |
| Files of the pinned suite that load | 700 of 700, 3,301 tests | 700 of 700, 3,301 tests |

| Question | Answer |
|---|---|
| A native call through a function pointer, a cached delegate, a lookup and delegate as in `ComVtable.Method` | 2.3 ns, 23 ns, 31 ns |
| A compute shader of 133 SPIR-V words written by hand in C#, run through `libvulkan.so.1` with no package | Correct for all 1,024 elements; `spirv-val` accepts it |
| Mesa's software driver from Ubuntu's own packages (25.2.8) | Vulkan 1.4.318. Meets the 22 limits compared with WebGPU's defaults, and has every feature WG-V01 asks for. |
| Turning the suite into JavaScript with TypeScript alone | 1,030 files, 9 MiB, 8 s. What came out is counted under [How progress is proven](#how-progress-is-proven), the cases with Node.js. |
| An 8 MB texture per frame, 60 frames a second, 200 MB of script heap. How to tell the garbage collector? | `GC.AddMemoryPressure` costs 15 full collections a second and 18% of a core, even if every texture is destroyed in time. Counting growth (WG-C02) costs nothing then, and 7 collections and 9% if they are dropped. |
| Recording 10,000 commands first and handing them on later (WG-C03): a pipeline, a bind group, a vertex buffer and a draw, over and over | 12 ns to record a command and 10 ns to hand it on, and no memory allocated |
| A canvas to the painter as a PNG data URL, 640×360 | 64 ms to encode, 7 ms to decode |
| The same, 1280×720 | 73 ms to encode, 21 ms to decode. Copying the pixels takes 0.3 ms. |
| The same, 1920×1080 | 150 ms to encode, 47 ms to decode. Copying the pixels takes 0.4 ms. |

The canvas figures are for a simple picture that compresses well, and leave out parsing and laying out the
page. "Load" means that a file compiles, runs and registers its tests; no test was run, for want of an
implementation.

## Appendix B: revisions

The pins. [`eng/webgpu/pins.json`](../eng/webgpu/pins.json) has them in full, each with the hash of its content.

| What | Revision | Dated |
|---|---|---|
| [WebGPU and WGSL specifications](https://github.com/gpuweb/gpuweb) | `375fd01398683db48c8b2fadab482d0abce0a9d9` | 2026-12-28 |
| [WebGPU CTS](https://github.com/gpuweb/cts) | `0042084b762e1e17c2e0f253147533c0e752200c` | 2026-12-30 |
| [`webgpu.h`](https://github.com/webgpu-native/webgpu-headers) | `a1dc77409bb2b8bd80540cbf4b8db219e123e909` | 2026-09-28 |
| [Unicode](https://www.unicode.org/versions/Unicode14.0.0/), for the characters that names in WGSL can have | 14.0.0, which WGSL names itself | 2021-08-12 |
| TypeScript, for turning the suite into JavaScript | 5.2.2, which the suite names itself | |

At these revisions the API has 36 interfaces, 7 mixins, 56 dictionaries, 33 enums, 36 limits and 25 named
features. `webgpu.h` has 202 functions, 90 structures and 54 enums.

Also read: [WASI's proposal](https://github.com/WebAssembly/wasi-gfx) at `6a776ba` (phase 2,
`wasi:webgpu@0.3.0-rc.2`), and the
[DXIL hash proposal](https://github.com/microsoft/hlsl-specs/blob/main/proposals/infra/INF-0004-validator-hashing.md)
at `47563f7`.

The Broiler repositories, as read: Graphics `619d5bc`, Native `837aec7`, JSeal `910e1b7`, VM `99251d8`,
HtmlBridge `3fabb77`, Browser `b0f74e0`, HTML `b38c7df`, Layout `4619f2b`, JS `c838614`, Media `8d8b3ba`,
Hosting `6387e27`. The publishing order is calculated from `docs/nuget-package-publish-order.json` in the
repository Broiler, at `3842604`.
