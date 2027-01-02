# WebGL layer: roadmap

**Status: proposal, with seven pieces built.** WebGL 1 and WebGL 2 are complete in C# and for scripts,
on both JavaScript engines and on both kinds of OpenGL context
([M2](#m2-one-triangle-through-every-layer), [M3](#m3-the-webgl-1-core), [M8](#m8-webgl-2)): all 225
operations and 31 extensions, with the errors that Chromium gives. The shader front end
([M4](#m4-the-glsl-es-front-end)) checks the shaders of both versions and writes them for the driver,
and random shaders have been through it. All of this still has to show that it holds for a week of
nights. Scripts have the whole interfaces, with images, canvases and events
([M5](#m5-webgl-1-for-javascript)). Two tasks there wait for an efficient way to a script's buffers,
which Broiler.JSeal has to open (U-3). Pages draw with it in Broiler's browser, for people who turn it
on ([M6](#m6-the-browser-behind-a-setting)), and scenes of Babylon.js and PixiJS look there as they do
in Chromium. Nothing of it is released yet: it is on branches of six repositories, and each needs the
packages of the one before it ([the order](#m6-the-browser-behind-a-setting)). The first is
Broiler.Native with the OpenGL ES bindings ([M1](#m1-opengl-es-bindings-in-broilernative)). Until that
is merged and published, this repository cannot restore its packages, and no nightly run can begin.
What nobody has tried yet is a Windows PC with a graphics driver. The next step is
[M7](#m7-webgl-1-conformance) or M8-13, as Q-10 decides.

Two decisions are taken: Broiler checks WebGL calls and shaders itself (Q-2), and it works without
ANGLE (Q-3). This plan builds the layer that [architecture.md](architecture.md) describes. Decisions
`D-n` are explained there, and so are the measurements this plan refers to. Broiler.Browser and
Broiler.HtmlBridge list WebGL as deferred under FP-09, and this plan takes up that entry.

- [Overview](#overview)
- [Decisions the owner has to take](#decisions-the-owner-has-to-take)
- [Work in other repositories](#work-in-other-repositories)
- Milestones: [M0](#m0-decisions-probes-and-pins) · [M1](#m1-opengl-es-bindings-in-broilernative) ·
  [M2](#m2-one-triangle-through-every-layer) · [M3](#m3-the-webgl-1-core) ·
  [M4](#m4-the-glsl-es-front-end) · [M5](#m5-webgl-1-for-javascript) ·
  [M6](#m6-the-browser-behind-a-setting) · [M7](#m7-webgl-1-conformance) · [M8](#m8-webgl-2) ·
  [M9](#m9-webassembly-modules) · [M10](#m10-gpu-presentation-and-platforms) ·
  [M11](#m11-hardening-and-release) · [Later](#later)
- [Test lanes](#test-lanes)
- [Risks](#risks)
- [Appendix A: every operation and its task](#appendix-a-every-operation-and-its-task)
- [Appendix B: extensions](#appendix-b-extensions)

**How to read it.** Sizes say how much there is to review, not how long it takes: **S** is one small
pull request, **M** one substantial or a few small ones, **L** several with a design note first, and
**XL** has to be split before it starts. There are no dates. A task is done when its last column is
true and tested. A milestone is done when its exit gate holds. Counts of test pages refer to the
conformance suite at the revision named in the architecture document.

## Overview

| | Result | Needs | Work in |
| --- | --- | --- | --- |
| **M0** | Decisions taken; probes and pinned sources in the repository | | Graphics, Native |
| **M1** | Every OpenGL ES 3.0 command callable from safe C# | M0 | Native |
| **M2** | One script draws a triangle on both engines and on both kinds of OpenGL context | M1 | Graphics |
| **M3** | All 137 operations of WebGL 1, from C# | M2 | Graphics |
| **M4** | Shaders from untrusted sources | M0 | Graphics |
| **M5** | WebGL 1 from JavaScript, without a browser | M3, U-1 to U-4 | Graphics, JSeal |
| **M6** | WebGL in Broiler.Browser, behind a setting | M4, M5, U-8 | HtmlBridge, Layout, HTML, Browser |
| **M7** | WebGL 1 passes the conformance suite | M6 | Graphics, Browser |
| **M8** | WebGL 2, which current libraries ask for first | M4, M5; M6 to reach pages | Graphics |
| **M9** | WebAssembly modules draw without JavaScript | M3, U-5, U-6; M4 for foreign modules | Graphics, VM |
| **M10** | Frames stay on the GPU; Android and Windows | M6 | Graphics |
| **M11** | Hardened and reviewed; on by default where conformance is shown | M7, U-9 | all |

```mermaid
flowchart LR
  M0["M0<br/>decisions"] --> M1["M1<br/>bindings"] --> M2["M2<br/>one triangle"] --> M3["M3<br/>WebGL 1 core"]
  M3 --> M5["M5<br/>JavaScript"] --> M6["M6<br/>browser"] --> M7["M7<br/>conformance"] --> M11["M11<br/>release"]
  M0 --> M4["M4<br/>shader front end"] --> M6
  M4 --> M8["M8<br/>WebGL 2"]
  M5 --> M8
  M6 --> M10["M10<br/>GPU, platforms"]
  M3 --> M9["M9<br/>WebAssembly"]
  JS["U-1 to U-4<br/>buffers, allowances"] --> M5
  RAF["U-8<br/>frame time"] --> M6
  WA["U-5, U-6<br/>imports, caller memory"] --> M9
  VID["U-9<br/>video"] --> M11
  M8 -.-> M11
  M9 -.-> M11
  M10 -.-> M11
```

Dotted lines count only if that part is released. The longest way to a page that draws is M0, M1, M2,
M3, M5, M6.

**WebGL 2 matters more than its place in the list suggests.** The current releases of three.js,
MapLibre GL, PlayCanvas and luma.gl need `webgl2`. Babylon.js and PixiJS ask for it first and still
fall back to `webgl`. WebGL 1 has to come first because WebGL 2 contains it, but M8 should not wait
for the end of M7 (Q-10).

**Three pieces of work can start early:**

- **M4** needs no other milestone's code. It is the largest single piece, so it should start right
  after M0.
- **Live surfaces** (M6-1, M6-2, M6-5, M6-6, M6-7 and M6-9) replace the PNG route for the 2D canvas
  too. They are worth doing even if WebGL is never switched on.
- **U-1 to U-4** are small, belong to other repositories, and are needed by M5.

**Useful places to stop:**

| After | What works |
| --- | --- |
| M2 | Proof that the layers fit together |
| M5 | Applications can give their *own* scripts 3D graphics, with or without a browser |
| M6 | People can turn WebGL on. Pages that accept WebGL 1 draw |
| M8-13 | So do pages that need WebGL 2 |
| M11 | WebGL is on by default on the systems that pass |

## Decisions the owner has to take

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Question | Recommendation | Needed by |
| --- | --- | --- | --- |
| **Q-1** | Does the layer live in Broiler.Graphics or in a repository of its own? | Broiler.Graphics (D-12). The shader front end is being built there. | M0 |
| **Q-2** | Broiler's own validator and shader front end, or ANGLE on every platform? | **Decided on 2026-12-30: its own** (D-3, D-4). ANGLE everywhere would have saved M4 and part of M3. The price would have been a third-party native library of 6 to 13 MB on every platform, and no packaged build was found for Android. | M0, done |
| **Q-3** | Does WebGL on Windows need ANGLE? | **Decided on 2026-12-30: no.** The layer uses the graphics driver's OpenGL 4.3 or later (D-1). A PC without such a driver has no WebGL, unless the application adds an OpenGL ES library itself. Broiler neither ships nor tests one. | M1, done |
| **Q-4** | How does Broiler.Native review 246 generated declarations? | The generator, its input and a sample are the unit of review. The generated file is excluded in `hairs.config.json`, with that reason. ADR 0002 on the M1 branch proposes this. Merging it decides the question. | M1 |
| **Q-5** | Page allowances on the VM: refilled every turn, or a larger lifetime total? | Refilled (U-4). A total only moves the end. | M5 |
| **Q-6** | May pages read the real GPU name? | Not by default. The privacy test pages that Broiler runs read it. | M6 |
| **Q-7** | Which systems and GPUs are claimed, who runs the suite on them, and who submits the results to Khronos? | Linux first, with two vendors. Nothing is claimed that nobody runs. If nobody submits, WebGL stays behind the setting. | M7 |
| **Q-8** | When does milestone WA-6 of the WebAssembly profile start? | Before M9-5. Nothing after that can be tested without it. | M9 |
| **Q-9** | May pages use the driver inside the application's process by default? | Only after M11, and with a clear statement in the documentation. | M11 |
| **Q-10** | What comes first after M6: the WebGL 1 list (M7) or WebGL 2 (M8)? | WebGL 2, up to M8-13. Four of the six libraries named above need it. | M6 |

Where nobody has decided yet, the tasks below assume the recommendation.

## Work in other repositories

Each entry becomes an issue in its repository (M0-5). The last column says what the layer does until
it is done.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Repository | Work | Done when | Until then |
| --- | --- | --- | --- | --- |
| **U-1** | Broiler.VM, JavaScript profile | Describe a buffer or view, and copy a range out of it and into it, on `JsHostRealm`. Known by the engine's own type; no page code runs; charged for the range. Extends JSD-0024 section 12. | 64 bytes cost the same in a 1 KiB and in a 16 MiB buffer; detached, resized, shared and foreign values each have a case | Reads copy the whole buffer. Writes make a second buffer, and the engine copies from there |
| **U-2** | Broiler.JS | Let a provider see the buffer, offset and length of a typed array and a `DataView`. Today they are partly `internal`. | The provider needs no property of the page's objects | As U-1 |
| **U-3** | Broiler.JSeal | `IJsBufferViews` with the capability `BufferViews`, in both providers, with shared conformance cases. Adopt the VM's native buffer calls at the same time (JSeal I02 and I04; the pinned VM package already has them). | Pages that replace prototypes, getters or species change nothing | The binding's interim reader (M2-8) |
| **U-4** | Broiler.VM and Broiler.JSeal | Implement `VmAllowanceMode.Replenishing` as ADR 0007 defines it, and let a JSeal host choose allowances. Look again at one fuel unit per copied byte. **Done** in Broiler.JSeal 0.1.0-preview.10: every script, call and round of jobs has an allowance of its own (`VmAllowances`), and one that spends it ends the page's scripts. | A page runs 10 minutes at 60 turns a second with 2,000 calls and 8 MB of uploads each, and an endless loop is still stopped within one turn. The run of 10 minutes is still to be made; with U-3 it will not take hours | |
| **U-5** | Broiler.VM, WebAssembly profile | WA-6: imports, linking and host functions. Already planned there. | As that plan says | M9-5 and what follows wait |
| **U-6** | Broiler.VM, WebAssembly profile | A host function that sees the caller's memory for the length of the call. The planned channel carries integers only. | A range outside the memory cannot be read or written; nothing can keep the memory after the call | As U-5 |
| **U-7** | Broiler.VM and Broiler.JSeal | Tell the host that a turn is about to end, on the turn's own thread. | A context bound in one turn can be bound in the next on any driver | Release after every call, about 0.7 µs each |
| **U-8** | Broiler.HtmlBridge | Give `requestAnimationFrame` callbacks the frame's time instead of 0. **Done** with M6. | The value fits `performance.now()` and is the same for all callbacks of a frame | |
| **U-9** | Broiler.HtmlBridge and Broiler.Media | A `<video>` that plays and gives its current frame as pixels: H.264, or VP8 and VP9. Today `canPlayType` answers no, and the only video player runs on Windows and draws straight into a window. | `texture-npot-video.html` and `video-rotation.html` pass. Every other page that uses video skips itself without a codec | WebGL cannot be called conformant, so it stays off by default |
| **U-10** | Broiler.JS | Let go of realms. Two static tables hold objects of every realm for good: the prototypes of iterators (`JSGenerator`, `JSRegExpStringIterator`) and the cache for reading properties. One `for…of` is enough. | A realm that is disposed of leaves the memory, whatever its scripts did | Every page whose scripts do that stays in memory, with or without WebGL |

## Milestones

### M0. Decisions, probes and pins

**Goal:** settle what shapes the packages, and make this plan's numbers repeatable.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M0-1 | Go through D-1 to D-12 and Q-1, Q-2 and Q-4. D-1, D-3, D-4 and Q-2 are decided. | S | Each says accepted, changed or rejected, by whom and when |
| M0-2 | Add the probes behind the measurements as `Broiler.Graphics.WebGL.Diagnostic`. The suffix keeps a project from being packed. | M | One command prints the tables and writes JSON |
| M0-3 | Pin every outside source by revision and SHA-256: interface definitions, `gl.xml`, the conformance suite. Chromium is pinned through the version of Playwright. | S | A script fetches them, checks them, and fails on a wrong hash. For `gl.xml` that is **done** (M1) |
| M0-4 | Write the decision record in Broiler.Native for a generated package that serves several platforms (Q-4). | S | Accepted there, next to ADR 0001. It is **written**, as ADR 0002 |
| M0-5 | File U-1 to U-10 where they belong, and point FP-09 at this plan. | S | The table above links to the issues |
| M0-6 | Have a person read the [security table](architecture.md#security). | S | Reviewer, date and changes are recorded |

**Exit gate:** M1 and M2 have no open decision, and the probes have run on one Linux and one Windows
machine.

### M1. OpenGL ES bindings in Broiler.Native

**Goal:** one package, `Broiler.Native.OpenGLES`, for Linux, Android and Windows.

**Order:** M1-2, then M1-1, M1-5 and M1-6. M1-3, M1-4 and M1-9 do not depend on them. M1-8 comes last.

**Where it is:** on a branch of Broiler.Native that is not merged yet. The marks below refer to it.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M1-1 | Write the generator. It reads `gl.xml` and a list of commands, and writes function pointers, constants and methods. The output is checked in. | L | **Done.** CI runs it again and nothing changes |
| M1-2 | List the commands: the 246 of ES 3.0, and extension groups with a reason each (robustness, debug output, `EGLImage`, parallel compile, timer queries, indexed draw buffers, clip control). | S | **Done**, with 22 commands in eight groups. A missing extension is a flag; a missing core command is one error that names them all |
| M1-3 | Load the driver: by name on Linux and Android, from the system folder on Windows, or from an absolute folder that the application names. | M | **Done.** Decoys of `opengl32.dll` and `libEGL.dll` on the search path are not loaded |
| M1-4 | Bind EGL by hand, as today: displays (surfaceless, X11), context attributes, sync, images. | M | **Done.** ES contexts and desktop contexts are created on Mesa with the same code |
| M1-5 | Replace the pointers of 120 commands with spans. Where the size depends on state, say so in the signature and prefer the variants that take a size. | L | **Done.** A project without `AllowUnsafeBlocks` calls everything: the tests are one |
| M1-6 | Test it: every command resolves, and signatures match `gl.xml` when read by a second, separate reader. | M | **Done.** The suite calls every command on both kinds of contexts, on Mesa in CI. The system package `libegl1` is enough |
| M1-7 | Publish a small consumer with Native AOT and trimming. | S | **Done** with the tests themselves, 2.4 MB. No warnings; it draws a triangle |
| M1-8 | Inventory, consumer guide, packaging, first preview; pin it here. | M | `Directory.Packages.props` names a published version. **Open:** the owner merges and publishes. The rest is written |
| M1-9 | Bind WGL by hand in `Broiler.Native.Windows`: hidden window (see [threads](architecture.md#turns-and-threads)), pixel format, context attributes, robustness. The commands of OpenGL 1.1 come from `opengl32.dll` itself, all others from `wglGetProcAddress`. | M | The table is complete on a Windows PC with a graphics driver. Without one, the error says so. **Written:** complete under Wine, and the error was seen on a Windows build machine. **Open:** a PC with a driver, and robust contexts, which Wine does not offer |

`LinuxOpenGlFunctions` and `AndroidGlesNative` stay for now. The presenters move over in M10.

**Exit gate:** 246 of 246 commands through a published package, in CI on both kinds of Mesa context
and once on a Windows PC. CI is done. The package and the PC are open.

### M2. One triangle through every layer

**Goal:** a thin version of everything, so that the layers meet before any of them is complete.

**Order:** M2-1 to M2-3, then M2-4 to M2-6, then the binding (M2-7, M2-8) and the demo. The desktop
context (M2-9) and the look at Windows (M2-10) can start once M2-2 is done. They should, because they
show early whether the Windows route holds.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M2-1 | Add the projects and a test runner, wired into the solution, `eng/run-tests.sh` and the packaging documents. | S | CI builds, tests and packs them. **Written.** **Open:** CI needs the published preview of Broiler.Native (M1-8) |
| M2-2 | Create a device: find the driver, ask for a robust context, explain every refusal. | M | **Done.** Each reason to refuse has a test. Mesa plays three of them for real, and a driver that fails on purpose the others |
| M2-3 | Turns, and one tracker per thread that the presenters share (D-8). | M | **Done.** The OpenGL tests still pass; a context and a presenter alternate on one thread. Without the tracker, that test fails |
| M2-4 | First drawing buffer: colour, depth, stencil, resizing, and a copy with the top row first and straight alpha. | M | **Done.** An asymmetric picture comes out the right way up |
| M2-5 | The 25 operations a triangle needs (listed below), each with its errors. | M | **Done.** 103 cases in one script, a success and each error of every operation. The answers are those of Chromium, which are recorded next to it |
| M2-6 | Trusted shaders only (D-4). | S | **Done.** A device for untrusted content is refused, and the message says why |
| M2-7 | First JSeal binding: interface objects, receiver checks, constants. | M | **Done.** `gl instanceof WebGLRenderingContext`; a method called on a wrong receiver is a `TypeError` |
| M2-8 | Interim buffer reader over what JSeal has now, behind the interface U-3 will fill. | S | **Done.** Replacing it changes one class. Its tests are for the interface, so they stay |
| M2-9 | Run the same tests on a desktop OpenGL 4.3 context in CI on Linux. It is the kind that Windows drivers offer. | S | **Done** with the tests themselves: each one runs on both kinds of context |
| M2-10 | Run the probes and the triangle on Windows PCs with graphics from NVIDIA, AMD and Intel. This has not been tried. | M | A table names card, driver, OpenGL version, robust access and result. If one maker's driver does not work, Q-3 is looked at again. **Open.** Under Wine, with Mesa as the driver, both test suites pass on the Windows path |
| M2-11 | A demo that runs a script file and writes a PNG. | S | **Done.** `src/demos/Broiler.Graphics.WebGL.Demo` |

The 25 operations are `getError`, `createShader`, `shaderSource`, `compileShader`,
`getShaderParameter`, `getShaderInfoLog`, `createProgram`, `attachShader`, `linkProgram`,
`getProgramParameter`, `getProgramInfoLog`, `useProgram`, `getAttribLocation`, `getUniformLocation`,
`uniform4f`, `createBuffer`, `bindBuffer`, `bufferData`, `enableVertexAttribArray`,
`vertexAttribPointer`, `viewport`, `clearColor`, `clear`, `drawArrays` and `readPixels`.

**Exit gate:** one unchanged script gives the same picture on Broiler.JS and the VM, on an ES
context and on a desktop context. Flat areas are equal, and edges differ by at most one step per
channel. Creating and disposing 1,000 contexts leaves nothing behind. **It holds.** The four pictures
are equal in every pixel, and so is the picture of Chromium in flat areas. 37 of 19,200 pixels differ
from Chromium's by one step.

**What it leaves to later milestones:** on the VM, every call moves the context to the thread and back,
until JSeal can say that a turn ends (U-7). The rest of what was missing here came with M3.

### M3. The WebGL 1 core

**Goal:** everything WebGL 1 can do, from C#, with WebGL's errors. Section numbers refer to the WebGL
1.0 draft. [Appendix A](#appendix-a-every-operation-and-its-task) lists the operations of each task.

**Order:** M3-1 and M3-3 first. M3-2 and M3-4 to M3-9 can then go on side by side. M3-14 and M3-16
start with the first of them and grow with the rest.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M3-1 | Objects: creating, deleting, deleting while in use, and using an object of another context. | M | **Done.** Every object type has all four cases. What a page forgets is deleted in a later turn |
| M3-2 | State. The core knows its own state, and `getParameter` answers from a table: name, type, source (own state, driver limit, computed). | L | **Done.** Every name in the interface definition has a row, and no query of own state reaches the driver. A sweep over all constants does the same for every other argument that is a name |
| M3-3 | Errors. One flag per code, as in GL. Errors from the layer's own work never reach the page. | S | **Done.** Debug builds and tests ask the driver after every call and fail on a surprise |
| M3-4 | Buffers. A buffer is an index buffer or it is not, for life (6.1). New storage is zeroed. | M | **Done.** Storage that was never written reads as zero |
| M3-5 | Vertex input and drawing: offsets and strides (6.5), index buffer bounds (6.7), no current program (6.37), textures that are also the target (6.27). | L | **Done.** Draws beyond the index buffer fail on Mesa too, which stays silent by itself |
| M3-6 | Textures: allowed formats as a table, sizes in 64 bits, clearing before first use, flipping and premultiplying in managed code, cube maps, compressed data. | XL | **Done.** Sizes at every limit are computed or refused, never wrapped |
| M3-7 | Framebuffers and reading: the default framebuffer stands for the drawing buffer; combined depth and stencil (6.8); missing attachments (6.28, 6.29); reading outside (6.11). | L | **Done.** Each incomplete state has a test |
| M3-8 | Programs and uniforms. A location belongs to one link of one program. Types and counts are checked against the front end's list. A failed link (6.43). | L | **Done.** A location from before a new link is refused |
| M3-9 | Fixed-function state, with WebGL's extra rules for stencil, depth range, constant blending and line width (6.12, 6.14, 6.15, 6.30). | M | **Done.** Each rule has a case that a plain ES driver accepts and the core refuses |
| M3-10 | The full drawing buffer: all context attributes, antialiasing, clearing after presenting unless preserved, a smaller size when the wanted one is impossible, the live surface. | L | **Done.** Each attribute is tested on and off |
| M3-11 | Losing and restoring a context. The driver's reset status is asked for at the end of a turn. | M | **Done.** Every operation has its defined answer while the context is lost |
| M3-12 | The extension registry and the first 12 extensions ([Appendix B](#appendix-b-extensions)). | L | **Done**, with the five of M4-8. A constant of an extension is refused until the page asks for that extension |
| M3-13 | Budgets: bytes per context and per page, and the number of contexts. | M | **Done.** Going over gives `OUT_OF_MEMORY` or loses the oldest context, never a crash |
| M3-14 | The comparison with Chromium: random call sequences on both, shortened when they differ, and a list of differences that WebGL allows. | L | It runs every night and keeps what it finds. **Written.** **Open:** the nights begin when the workflow is on the main branch and the packages can be restored |
| M3-15 | A table from operation to section to tests. | S | **Done.** [operations.md](operations.md). CI fails for an operation without a test for success and one for each defined error |
| M3-16 | Even out a desktop context: the seven differences listed under [D-1](architecture.md#d-1-one-native-interface-the-commands-of-opengl-es-30). | M | **Done.** Every test of this milestone passes on both kinds of context. The one about sRGB came with the formats of WebGL 2, and the one about points when the suite ran on desktop OpenGL |

**M3-6 splits into** the format table with its size arithmetic; uploads from memory with the
`pixelStorei` settings; clearing before first use; copies from a framebuffer; parameters, mipmaps and
completeness, with WebGL 1's rules for sizes that are no power of two; compressed formats.

**How it was checked.** In three ways. The first runs on every pull request, the second is meant for
every night, and the third was done once:

- Chromium's answers are recorded for more than 700 small scripts: a success and each error of every
  operation, every pair of mistakes for 22 operations, and every constant in place of every name.
  Both engines give the same answers, on both kinds of context.
- `compare.mjs` makes random calls in Chromium and here. By hand, on 2026-12-31, it ran until two runs
  in a row, each as large as a night, had no difference that its list does not explain. These two have
  19,200 sequences with 1.4 million steps. More than 75,000 sequences before them found mistakes here
  that no written test had looked for.
- 2,776 mistakes were planted in the core and the binding, one at a time: a condition turned around, a
  limit moved by one, a call left out. What no test noticed got a test, unless nobody can see the
  difference from outside, as with a cache.

**Where Chromium decides differently.** The list in [compare.mjs][allowed] has the reason for each
case. The larger ones are:

- A draw that needs vertices outside of their buffer is refused here. Chromium reads something else
  instead. Both are allowed (6.6), but one page of the suite wants the error for instances.
- Chromium also lets pages draw into textures with three floating-point numbers. The extensions leave
  that open, and OpenGL ES 3.0 has no such thing.
- Chromium remembers some arguments that it has refused, and answers questions with them.
- Three mistakes of Chromium are not repeated here, and tests show what is right. A `copyTexImage2D`
  without pixels leaves the old image. If a page deletes the framebuffer in use, the stencil test can
  stay off until the next `bindFramebuffer`. If a framebuffer still has a texture that was deleted,
  draws go on with it until the next `bindTexture`.

[allowed]: ../../src/tests/Broiler.Graphics.WebGL.JSeal.Tests/Scripts/compare.mjs

**What the core does about drivers** that a page does not notice:

- It keeps the values of uniforms, because a driver may drop a uniform that the shader does not need,
  or shorten an array. The front end gives each attribute and uniform two names, one for the page and
  one for the driver.
- A texture that is not complete by the rules of WebGL 1 is black. An OpenGL ES 3.0 driver has other
  rules for sizes that are no power of two, so the core puts a black texture in its place while it
  draws.
- Without robust buffer access, it looks at all indices of a draw itself. It keeps a copy of them for
  that.
- After `generateMipmap` for a texture that the page draws into, it binds the framebuffer anew. Mesa
  has moved the texture then, and would lose what is drawn.
- Textures with three floating-point numbers get a fourth one in the driver. OpenGL ES 3.0 refuses
  `generateMipmap` for three.

One peculiarity of Mesa stays: it does not draw into a texture if a later level does not fit the first
one and is one texel wide or high. `checkFramebufferStatus` answers `FRAMEBUFFER_UNSUPPORTED` then. The
specification allows such a framebuffer, but such a level is of no use to a page.

**What it leaves to later milestones:** nobody paints the live surface yet (M6-1). A shader that
never ends keeps the graphics card busy (M11-2). On the VM, a page still has a limit for its whole
life (U-4). Images and the events of a lost context came with M5.

**Exit gate:** M3-15 has no gaps. The nightly comparison has had no unexplained difference for seven
nights. Calls with only numbers allocate nothing once warm. **The first and the last hold**, and a test
watches each of them. The seven nights are open.

### M4. The GLSL ES front end

**Goal:** the driver sees only shaders that Broiler has read, checked and written again.

**Order:** the corpus (M4-10) comes first, because it shows at every step what is still missing. M4-1
to M4-4 build on each other. Fuzzing (M4-11) starts with the parser.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M4-1 | Source text: allowed characters (6.21), line continuation, length of tokens and names (6.20, 6.23). | S | **Done.** Every rule has a shader that passes and one that fails |
| M4-2 | Preprocessor: macros, conditions, `defined` (6.34), `#version`, the place of `#extension` (6.35). | M | **Done.** Expansion has a limit |
| M4-3 | Parser and syntax tree. | L | **Done.** Deep nesting ends in an error message, not in a stack overflow |
| M4-4 | Types, scopes, precision, built-in functions and variables, overloads, constant expressions. | XL | **Done.** Every built-in function has a case for each overload and one wrong call |
| M4-5 | What WebGL 1 forbids: Appendix A of GLSL ES (loops and indexing), reserved prefixes, nested structures (6.22). | M | **Done.** The two shaders Mesa accepted in the probe are refused |
| M4-6 | The shader's interface: attributes, uniforms, varyings, what is used, matching the two stages, packing (6.26), colliding names (6.41). | M | **Done.** It equals what Chromium reports for the 6,378 programs of the corpus whose shaders the front end knows |
| M4-7 | Output in GLSL ES 3.00: renamed identifiers, clamped indices, initial values (6.32, 6.33, 6.39). | L | **Done.** Mesa compiles the output for every shader the front end accepts, on both kinds of context, and links every program. The pages of the suite draw the same when their shaders are replaced by it |
| M4-8 | Extensions in shaders: derivatives, fragment depth, texture level of detail, several draw buffers, `WEBGL_debug_shaders`. | M | **Done.** They work on Mesa, which lacks one of the driver extensions |
| M4-9 | Messages in the form that browsers use (`ERROR: 0:1: 'while' : …`). Pages parse them. | S | **Done.** Line numbers equal Chromium's for every failing shader of the corpus, except for two that have two mistakes, where Chromium names the second one first |
| M4-10 | A corpus from the pinned suite, with Chromium's verdicts written down. | M | **Done**, with 9,963 shaders from 540 pages. It runs without a GPU and without a browser on every pull request |
| M4-11 | Fuzzing by changing valid shaders, with limits on time and memory. | M | **Done.** Three jobs try random shaders every night, two with a driver and one with Chromium, and the tests take the first 1,600. They begin when the bindings are published |

**M4-4 splits into** types, conversions and scopes; built-in functions and variables; constant
expressions; precision.

**Where it stands:** the front end and Chromium agree on 9,940 of the 9,963 recorded shaders. In 15,
two underscores follow each other in a name, which WebGL allows (6.44) and Chromium does not. The other
8 need extensions that the front end does not have yet. The two also agree on about 2,800 pieces of
shaders, on 353 pairs of small ones, and on every combination of types for operators, constructors and
built-in functions. The few other differences are on purpose, and [a list][differences] gives the
section for each.

**How the output was checked.** On every pull request, Mesa compiles all recorded shaders that the
front end accepts and links their programs, with both kinds of context, and draws small shaders whose
result is known. Three more checks were made once, by hand, on 2026-12-30:

- 513 pages of the suite ran in Chromium with the front end in charge of every shader and program. Of
  about 191,800 checks, 61 on 13 pages failed. Most of those fail with the pages' own shaders as well,
  because the test needs a context for WebGL 2, where a few rules are different. Of the others, 8 need
  an extension that the front end does not have, and 8 are about double underscores (see
  [M7](#m7-webgl-1-conformance)).
- About 4,600 random shaders, each some 5,000 characters long, drew the same in both versions: 2,800 in
  Chromium and 1,800 on Mesa. A single one did not. There, Chromium's own compiler for GLSL ES 3.00 was
  wrong, and Mesa drew it right.
- The Khronos reference compiler took the output of 60,000 shaders, most of them made by random
  changes.

**What random shaders found (M4-11).** The first long runs were made by hand, on 2026-12-31 and
2027-01-01. About 510,000 random shaders and programs went to the front end, and what it accepted
went to Mesa. Chromium got 119,000 shaders and programs, and 99,000 pairs of shaders that may or may
not fit together. The last comparison was about as long as a nightly one, with 144,000 shaders, as
many pairs and 29,000 programs to draw. The list of known differences explains every one that it
found.

- A few lines could keep the driver busy until all memory is used up. There is now a limit on the
  work that a shader makes, and a lower one for variables that are no uniforms. The heaviest
  recorded shader makes an eighth of the work that is allowed, and the heaviest demo that we could
  think of about half.
- Two kinds of numbers ended the process, coordinates that are no number and one division. Mesa also
  makes this division by itself when it works out after how many rounds a loop ends, so one line
  without any division was enough. The front end writes something else for all of them
  ([D-4](architecture.md#d-4-shaders-pass-a-front-end)). They are the first entries for the driver
  list of M11-3.
- Mesa took half a minute for a shader with 60,000 structures that nothing used. They are left out now.
- LLVM 20.1, the compiler of Mesa's software driver, crashed for 7 of about 150,000 random programs.
  It does so with the page's own text as well, so the front end cannot prevent it.
  `GALLIVM_PERF=nopt` in the environment does, and it is another entry for M11-3.
- LLVM also gets `2 * a != 0` wrong after a loop that can take another number of rounds for each
  pixel. Pages can only write such loops with WebGL 2. But the front end made some itself, where it
  hides the end of a loop, and two drawings came out wrong. Now the end is the same for all pixels.
  [Two files][faults] show both faults of LLVM.
- The front end refused two things that the grammar or all browsers allow: `float[2] a;` in a
  structure, and `Light, a;` in a function, where `Light` is a structure. Both are corrected. To be
  sure about such details, a script changes one word of each recorded piece in every way and asks
  both sides. That makes 3.6 million shaders, and the two agree about all of them, or the difference
  is on the list.
- Chromium with its software driver reads wrong numbers from some arrays and vectors of whole
  numbers and bools if all their zeros stand in the shader. Mesa does not. Arrays now get their
  zeros from a loop, as browsers do it. Vectors stay as they are, because pages have the same
  problem with their own text, and it was about one program in 13,000. Mesa draws a page's own text
  wrongly now and then. So if it draws something else from ours, Chromium has to judge.

[differences]: ../../src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Corpus/README.md#where-the-front-end-decides-differently
[faults]: ../../src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Fuzzing/README.md#mistakes-of-drivers

**What the output does differently**, beyond names and indices, because GLSL ES 3.00 and drivers are
stricter here:

- An index into an array of samplers has to be constant (GLSL ES 3.00, 4.1.7.1). WebGL 1 also allows
  the counter of a loop, so such a call goes to a new function with a branch for each element. The same
  holds for outputs (4.3.6), so `gl_FragData` is an ordinary array that is copied at the end.
- An initial value outside of functions has to be constant (4.3). WebGL 1 also allows uniforms and
  other such variables (6.33), so these assignments move to the start of `main`.
- Only outputs can be invariant (4.6.1), so a fragment shader loses the word before its varyings.
- Functions of the language cannot be overloaded (6.1), so a shader's own `sin(int)` gets another name.
- Sizes of arrays and constant indices are written as numbers. Where the language leaves a result open,
  such as `pow(0.0, 0.0)`, the driver could otherwise calculate another size than the check did.
- Whether a function without a value can stand between commas is up to the driver (5.9). A new function
  makes the call and gives a value.
- Everything is `highp`, except on phones, because pages count on the 32 bits that browsers on PCs
  calculate with (see [D-4](architecture.md#d-4-shaders-pass-a-front-end)). That came with M8.
- Browsers link two shaders that give one sampler different precisions, and drivers do not. On phones,
  such a program gets new versions of both, with `highp` samplers.
- What can never happen is left out: functions nobody calls, branches that a constant decides, and
  variables and structures without use. Pages see from that which attributes and uniforms are active.
- The end of a long loop gets a uniform added that is always zero. The driver does not know that, so
  it cannot repeat the body until the shader is too large. Pages are told one vector for uniforms
  less than there is, and never more than 1,024, because Mesa needs minutes for shaders with
  thousands of uniforms. Arrays with four elements or more get their zeros from a loop, as in
  browsers, because drivers are slower with a list of them or make mistakes.
- A division of whole numbers cannot overflow, and for Mesa's software driver the coordinates for a
  texture are clamped. A condition that ends a loop early gets a comparison added that is always
  false, such as `^^ zero > 1`, and the driver does not know that. Without these, a page could end
  the process.

**Exit gate:** the front end and Chromium agree on every shader of `conformance/glsl` and
`conformance/ogles` (457 pages), or the difference is listed with its section. Seven nights of
fuzzing without a crash, a hang or a broken limit. Together with the gate of M3, this allows
contexts for untrusted content. **The first holds.** The seven nights are open, because no nightly
run can begin before the bindings are published.

### M5. WebGL 1 for JavaScript

**Goal:** the interface a page expects, on both engines, tested without a browser.

**Order:** M5-1 to M5-3 first. M5-4 waits for U-3, and M5-11 for M5-4. The rest can go on side by
side. **Done are all tasks but these two.**

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M5-1 | Generate names, lengths, overloads and constants from the pinned interface definition. The bodies are written by hand. | L | **Done.** A definition without a body does not compile. What scripts find equals the definition and Chromium, down to the flags of each property |
| M5-2 | WebIDL conversions: numbers, nullable objects, sequences, dictionaries. | M | **Done.** What throws and what is a GL error follows the definition. Every operation was called with 22 odd values in place of every argument |
| M5-3 | Identity and lifetime (D-9). | M | **Done.** `gl.getParameter(gl.ARRAY_BUFFER_BINDING) === buffer`; dropped objects, and dropped canvases with their contexts, are deleted in a later turn |
| M5-4 | Buffers through U-3, for the operations that take a buffer or a list, and for `readPixels`. | M | The cost follows the range |
| M5-5 | Arrays that WebGL returns, built with constructors taken before page code runs. | S | **Done.** A page that replaces `Float32Array` changes nothing, and neither does one that replaces every function it can reach |
| M5-6 | Images in `texImage2D` and `texSubImage2D`, through the host interface: `ImageData`, `<img>`, `<canvas>`. Video and `ImageBitmap` are refused by name until the bridge has them. | M | **Done.** An image that is not origin-clean is a `SecurityError`. Colour spaces came along |
| M5-7 | Context attributes, and the lost, restored and creation-error events. | M | **Done.** Preventing the default decides whether a context is restored |
| M5-8 | Installing on demand. Both interfaces together have 1,712 constant properties. | S | **Done.** A page that never uses WebGL pays 0.15 ms on Broiler.JS and at most 1 ms on the VM. Before, it was more than 100 ms |
| M5-9 | Several realms, and disposal in any order. | M | **Done.** Frames that go away take their contexts along |
| M5-10 | One shared test suite for both providers. | M | **Done.** A difference between engines is listed below |
| M5-11 | A runner for conformance pages without a browser: a small script supplies the few members of `document` and `window` that the suite's harness uses. | L | The first floor is recorded, and it may only rise |

**How it came out.** The bodies did not have to be written by hand: each is one call of the core,
and the definition says enough to write it. The generator knows a handful of exceptions.
`WebGLContextEvent` is the only interface that is still written by hand, because it inherits from
the document's `Event`.

**Where Chromium 159 does not do what the specifications say**, the binding follows these:

- An array with an iterator of its own is read through that iterator.
- Of a step of an iterator, `done` is read first, and `value` only if there is one.
- A character outside of ASCII in the name of a uniform is an error, whatever its lower eight bits say.
- With `UNPACK_COLORSPACE_CONVERSION_WEBGL` set to `NONE`, images are not converted, not even to
  `unpackColorSpace`.

**Where the engines differ:**

- Broiler.JS keeps a realm in memory as soon as one of its scripts calls a method of a prototype or
  walks through an array, with or without WebGL (U-10). The VM does not.
- On the VM, a list without an end stops the realm, because it uses up what a task may do (U-4). On
  Broiler.JS, the page gets a `RangeError` after 16 million numbers.

**What it leaves to later milestones:** `SharedArrayBuffer` is refused by name, because nobody can
copy out of one before U-3.

**Exit gate:** the interface equals the definition. The test of U-4 (10 minutes, 2,000 calls and 8 MB
a turn) passes on both engines. 64 bytes from a 16 MiB buffer cost at most twice as much as from a
1 KiB buffer. **The first holds.** The other two need U-3.

### M6. The browser, behind a setting

**Goal:** real pages draw, for people who turn it on.

**Order:** two strands. Live surfaces are M6-1, M6-2, M6-5, M6-6, M6-7 and M6-9, in this order. The
WebRTC roadmap in the Broiler repository needs the same thing for live video (RTC-5). WebGL itself is
M6-3, M6-4, M6-8, M6-10 and M6-11. **All are done, on branches.**

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Where | Size | Done when |
| --- | --- | --- | --- | --- |
| M6-1 | `ILiveSurface` (D-10), with an implementation over a bitmap. | Graphics | M | **Done.** A surface says when it has a new frame, and nothing repaints without one |
| M6-2 | Images whose pixels can be replaced, on every renderer. | Graphics | M | **Done.** A new frame needs no new image handle |
| M6-3 | The host supplies contexts through `DomBridgeSessionOptions`, as it supplies the layout view. The bridge knows canvases and images, and `Broiler.HtmlBridge.WebGL`, a package of its own, puts the binding on top of that (M5-7). A canvas has one kind of context for as long as it lives. | HtmlBridge | M | **Done.** Without a supplier, everything is as before |
| M6-4 | `toDataURL`, `drawImage` and resizing for a canvas with WebGL. | HtmlBridge | M | **Done.** In the task that drew, they see the picture. Later they see a cleared buffer, unless it is preserved. Twelve pages answer as in Chromium |
| M6-5 | The document carries the surface's identity: `data-broiler-surface`, a number. The session has the surfaces. | HtmlBridge | S | **Done.** Two frames of one page give the same document |
| M6-6 | The canvas box paints from its surface, in the CPU renderer and in the render list. | Layout, HTML | M | **Done.** Size, fit, clipping, round corners and opacity are those of an image, on the CPU down to the pixel |
| M6-7 | If only surfaces changed, repaint without serializing, parsing or laying out. | HTML, Browser | L | **Done.** Counters in a test stay at zero |
| M6-8 | End the turn after every task, and use the frame time of U-8. | HtmlBridge | S | **Done.** Between tasks no context is current; debug builds check it |
| M6-9 | Move the 2D canvas to surfaces and remove the PNG route. | HtmlBridge, Layout | M | **Done.** `data-broiler-canvas-bitmap` is gone, and the canvas tests pass |
| M6-10 | The setting, off by default (D-11). Its text says that the implementation is not conformant yet. Renderer strings follow Q-6. | Browser | S | **Done:** `--webgl`, on Linux, on Windows and for the command line. With it off, `getContext('webgl')` answers `null` |
| M6-11 | Compare pages with Chromium: a triangle, a textured cube, and one scene each from Babylon.js and PixiJS. | Browser | M | **Done.** At most one pixel in 200 may differ by more than 8 of 255. At the last look, it was one in 400 for PixiJS and one in 1,500 for Babylon.js, all at edges |

**How it came out.** M6-5 and M6-9 became one step. There was to be a host that asks for surfaces
while the others keep the PNG, but the bridge would have had to do everything twice. So every host has
to hand the surfaces to the renderer now. Those in Broiler.Browser do. The command line, the runner for
the web platform tests and the old application in the Broiler repository have to follow when they raise
their versions: `canvasSurfaces` is a parameter of `HtmlRender`'s methods, and
`InteractiveSession.CopyCanvasPictures()` keeps the pictures when the page is gone. Until then, they
show canvases empty.

**What nobody had planned:**

- **A page that animates was never loaded.** The browser waited for an end that no animation has, and
  gave up after a thousand frames. Now it waits for the rest of the page and ten frames.
- **The clock ran away.** It goes to the next timer when a page has nothing else to do, so that nobody
  waits. A page that animates has a frame to draw at any moment, and each came with the next timer: a
  counter of seconds counted sixty of them in one. In a window, the clock is the real one now while a
  page animates. A capture works as before.
- **Two threads.** While a page loads, its scripts run on one thread and the window paints on another.
  A script that draws and then works for a while would have left its canvas empty until the end. So the
  surface of a bitmap keeps the last finished picture for whoever comes in the middle.

**The order of the releases**, because each needs the package before it on nuget.org: Broiler.Native
0.1.0-preview.13, Broiler.Graphics preview.26, Broiler.Layout preview.43, Broiler.HTML preview.44,
Broiler.HtmlBridge preview.36, and then the browser.

**What it leaves to later:**

- An animation that is driven by a timer, and not by `requestAnimationFrame`, stops five seconds after
  the last input. The browser has that rule for every page, because one with an interval would never
  come to rest. The step without a document makes it cheap to look at again.
- Babylon.js takes 50 seconds to start on Broiler.JS and 15 on Broiler.VM: nine megabytes of script
  that the engine compiles. PixiJS takes 10 and 4. After that, a frame of either is quick.
- The Android app has no switch.

**Exit gate:** an animated page of 1280x720 runs without the document being laid out again. Putting a
finished frame on the page costs at most a fiftieth of the PNG route on the same machine. **The first
holds. The second holds for 2D canvases and for WebGL without smooth edges, and not yet for all of
WebGL.** The PNG route takes 91 to 235 ms for a page with nothing but a canvas, as well as the picture
compresses. Compared with that, on a machine without a graphics card:

| | A frame | Part of the PNG route |
| --- | --- | --- |
| 2D canvas | 0.8 ms | at most a 110th |
| WebGL without smooth edges | 1.0 to 1.5 ms | at most a 60th |
| … without alpha | 2.5 ms | a 36th to a 94th |
| … with smooth edges, which is the default | 5.6 ms | a 16th to a 42nd |

4 ms of the last one go into making one pixel of four samples. Mesa's software driver calculates that,
and a graphics card has hardware for it. The rest is the way through the memory of the CPU, which
[M10](#m10-gpu-presentation-and-platforms) saves.

### M7. WebGL 1 conformance

**Goal:** all 971 pages of the suite that apply to WebGL 1. Khronos grants no exceptions, so there is
no list of accepted failures.

**Order:** M7-1 and M7-2 first, the rest side by side.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M7-1 | Run the suite in the browser through `--evaluate-page`, in parts, with a floor per folder that may only rise. The runner for the privacy test pages in the Broiler repository shows how. | L | A pull request that lowers a floor fails |
| M7-2 | Run everything once and sort the failures: wrong answer, missing browser feature, crash. | S | Every group has an issue. Crashes come first |
| M7-3 | Shaders: `glsl`, `ogles`. | L | 457 pages pass |
| M7-4 | `textures`. 48 of its pages need `ImageBitmap` and skip themselves without it. | L | 162 of 164 pages pass; the other two wait for U-9 |
| M7-5 | Objects, state and drawing: `attribs`, `buffers`, `limits`, `programs`, `reading`, `renderbuffers`, `rendering`, `state`, `uniforms`. | L | 139 pages pass |
| M7-6 | Context and page: `canvas`, `context`, `misc`, `offscreencanvas`, `typedarrays`. The `offscreencanvas` pages accept that the feature is absent. | M | 75 pages pass |
| M7-7 | `extensions`, `more` and the WebGL 1 part of `deqp`. | L | 136 pages pass |
| M7-8 | Real GPUs (Q-7). | M | Reports with driver, revision and result are in the repository |
| M7-9 | Ten public pages that accept WebGL 1, by hand. | M | Problems have issues or fixes |

**Two pages of M7-3 cannot pass as they are.** WebGL allows two underscores in a row in a name (6.44),
and so does the front end. `shader-with-reserved-words.html` wants such names to be refused, as
Chromium does. `shader-with-double-underscore.html` wants them to be accepted, but it uses an attribute
in a fragment shader, so it fails everywhere. Both have to be reported to Khronos. If no change comes
before results are submitted, the front end can refuse these names, too.

**Most of this is known already.** In the same way as for [M8](#m8-webgl-2), 969 of the pages have
run in Chromium with this core behind them, on 2027-01-01 and 2027-01-02, and 958 of them pass, on
both kinds of driver. Seven of the others want something that the small program between the page and
the core does not have, two are those named above, and one is a fault of Mesa. One page of M7-4
needs something that nobody has written yet: `texture-srgb-upload.html` only works with the
extension `EXT_sRGB`.

**Exit gate:** every page passes but the two that wait for U-9, on the software driver and on GPUs of
two vendors.

### M8. WebGL 2

**Goal:** the 88 further operations, GLSL ES 3.00, and the 1,977 pages that need them. Section numbers
refer to the WebGL 2.0 draft.

**Order:** M8-9 is the long one and should start first. M8-1 to M8-7 can go on side by side. M8-13
needs M6 and M8-1 to M8-10, but not the full lists of pages.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M8-1 | Vertex arrays, instancing, integer attributes (13 operations). | M | 52 pages pass. **Done in Chromium** |
| M8-2 | Copying and reading buffers, indexed binding points (5). | M | 13 pages pass. **Done in Chromium** |
| M8-3 | Textures with fixed storage, 3D and array textures, samplers (14). | XL | 1,339 pages pass. 884 of them upload from 13 kinds of image, so M5-6 decides much of this. **Done in Chromium**, but for two: one wants images with 10 bits for each colour, and one has not run, because it needs too much memory |
| M8-4 | Several render targets, multisampling, blits, invalidation (12). | L | 181 pages pass. **Done in Chromium** |
| M8-5 | Unsigned and non-square uniforms, uniform blocks (21). A draw fails if a block's buffer is too small (6.7). M8-9 already says how large each block is and where its uniforms are. | L | 23 pages pass. **Done in Chromium** |
| M8-6 | Queries and sync objects (13). Results never appear within the same frame (6.23, 6.39). | M | 4 pages pass. **Done in Chromium** |
| M8-7 | Transform feedback, and no buffer in two roles at once (10; 6.3). M8-9 already checks what a program captures. | L | 39 pages pass. **Done in Chromium** |
| M8-8 | Rules that belong to no single family: shader outputs match the target (6.21), samplers match the texture (6.22), primitive restart is always on (6.18), and the rest of section 6. | M | **Done.** Every subsection has a test |
| M8-9 | GLSL ES 3.00 in the front end, with `std140` as the only block layout (6.25). | XL | 187 pages pass. **Done in Chromium** |
| M8-10 | The JavaScript binding, with 128 overloads and the `srcOffset` and `length` forms. | M | **Done.** The interface equals the definition |
| M8-11 | Extensions of WebGL 2 ([Appendix B](#appendix-b-extensions)). Those that became core disappear from the list. | L | 30 pages pass. **Done in Chromium** |
| M8-12 | The rest of the suite: context, state, the mixed pages of `deqp`, and `wasm`. | L | 109 pages pass. **Done in Chromium**, but for the 19 of `wasm`, which need `WebAssembly` and up to 16 GB of memory |
| M8-13 | Offer `webgl2` behind the setting: **done** with M6. Compare one scene each from three.js, MapLibre GL and PlayCanvas with Chromium, in the browser. | M | Differences stay within the tolerance of M6-11 |

**M8-3 splits into** fixed storage and its formats; 3D and array textures; samplers and completeness;
uploads from each kind of image; compressed formats. **M8-9 splits into** syntax, with integers and
`switch`; layouts and blocks; new built-in functions and samplers; output.

**Where M8 stands:** everything is written. Of M8-13, the three scenes are left. C# gets a context
with `TryCreateWebGL2Context`, and a script with `getContext("webgl2")`. It has the operations of both
versions, GLSL ES 3.00 and 18 extensions. The browser cannot run the suite yet (M7-1). So "done in
Chromium" stands for something else: the pages ran there, and a small program handed each call to this
core and its binding, in place of Chromium's own WebGL.

**How it was checked.** The first of these runs on every pull request, the second is meant for every
night, and the others were done by hand on 2027-01-01 and 2027-01-02:

- Chromium's answers are recorded for 401 small scripts that need WebGL 2. Each part of section 6
  has one, and 56 go through every pair of mistakes. Most scripts for WebGL 1 run a second time in a
  context for WebGL 2, because it gives some other answers. Both engines agree with Chromium, on
  both kinds of context.
- `compare.mjs` makes random calls of WebGL 2 as well. So far, it has compared about 43,000
  sequences with 3.3 million steps. The last mistake that it has found came after 1.7 million. Every
  other difference is on the list below.
- 2,843 of the 2,865 pages of the suite have run on contexts for WebGL 2, with this core on OpenGL
  ES, and 2,831 of them pass, with 1.09 billion checks. Of those that need WebGL 2, only one does
  not. Eight of the other pages want something that the small program between the page and the core
  does not have, such as a picture that was shown, two want names with two underscores to be refused
  (see [M7](#m7-webgl-1-conformance)), and one is a fault of Mesa (see below). 22 pages have not
  run, because they need up to 16 GB of memory. On desktop OpenGL, 2,399 of the pages have run, and
  the same twelve do not pass. After the last changes to the core, 2,736 pages ran again on OpenGL
  ES, and 2,020 on desktop OpenGL. Two had stopped passing by then, each because of a correction
  somewhere else, and pass again now. So the suite has to run after every change to the core, and
  not once ([M7-1](#m7-webgl-1-conformance)).
- Scenes by five engines look as in Chromium: three.js, Babylon.js, PlayCanvas, PixiJS and MapLibre
  GL. Among other things, they use shadows in array textures, depth peeling, calculations with
  textures, several render targets with smooth edges, and particles from transform feedback. Only
  single pixels at edges and the grain of noise differ. This has found a mistake that nothing else
  had found: Mesa calculated with 16 bits ([D-4](architecture.md#d-4-shaders-pass-a-front-end)).
- About 2,500 mistakes were planted into the new code, one at a time: another operator, a condition
  turned around, a line left out. The tests noticed nine of ten at once. The others were looked at
  one by one. Most of them change nothing that anybody could see, and the rest have a test now. One
  of them led to a real mistake.
- Every operation got extreme numbers in place of each of its numbers, alone and in pairs. This came
  after a look at the code had found the worst mistake of this milestone: with the settings that
  WebGL 2 adds to `pixelStorei`, the size of an image could wrap around 64 bits, and then the driver
  was told to read from far outside of a buffer. All of the above had missed it, so this is now a
  test, too.
- In the end, a second agent read the code on its own, and looked for ways to crash the application
  or to read memory of others. It found the second bad mistake: an operation that runs out of memory
  destroys contexts that nobody uses any more. If one of those had an open query, the operation went
  on without its own context. Behind another of its finds was the third one: if the copy of a page's
  texels broke off, the image stayed, with whatever had been in its memory before. It also found two
  wrong pictures, and buffers that vertex arrays kept alive without being charged for them. None of
  this replaces the review by a person ([M11-7](#m11-hardening-and-release)).

**Where Chromium decides differently.** The list in [compare.mjs][allowed] has the section for each
case, and tests in C# show what is right. The larger ones are:

- Every question about a program that is not linked is an error (6.20). Chromium answers a few.
- A refused `bindBufferRange` leaves nothing behind. Chromium remembers the buffer and its place.
- `drawBuffers([NONE])` holds until the page says something else. Chromium forgets it when the
  framebuffer gets another attachment.
- A `getBufferSubData` beyond the end of the buffer is an error and leaves the array as it was.
- A framebuffer takes only levels between the first and the last one of a texture. Chromium takes the
  first one even if it lies beyond the last, and fails a page of the suite for that.
- A texture that is not complete is black with an alpha of 1, for whole numbers too. A shader that
  asks for a level that is not there gets zeros (6.12).
- Offsets count in full. Chromium cuts some of them to 32 bits, so 2^32 is 0 there.
- Whole numbers can be multiplied with alpha on their way into a texture. Chromium's page crashes.
- A page that forgets a fence does no harm here.

Where the specification and the suite disagree, the suite decides, because it defines what
conformance is. Three rules came from that: a draw without a colour is an error, and so is one
without values for all its instances, and a drawing buffer that would be too large becomes smaller
instead.

**What the core does about drivers** that a page does not notice, besides the list of
[M3](#m3-the-webgl-1-core):

- It ends open queries before their context goes. Mesa's software driver frees them with the context
  while its threads still write into them, so a page could have damaged the application's memory.
- It interrupts transform feedback for a link that captures something, and deletes buffers and
  objects of feedback only when it is over. Mesa refuses both while it is active.
- A blit keeps to the pixels that the source really has. Drivers mix in colours from beyond the
  edge, or refuse an area because of a depth buffer that is not even there.
- Each kind of sampler has a black texture of its own for textures that are not complete. And a
  texture whose first level lies beyond its last one is no problem for a shader that needs only one,
  although Mesa thinks so.
- On desktop OpenGL, it draws points in a larger view, because that leaves a point out as soon as
  its centre is outside
  ([D-1](architecture.md#d-1-one-native-interface-the-commands-of-opengl-es-30)).
- `gl_DrawID` is a uniform of the core, because no driver here has the extension.
- Mesa keeps things from before when a texture gets other memory. So a texture gets an empty image
  first if `texStorage2D` comes after a draw. And a framebuffer is bound anew when one of its
  textures has moved, also if it is only read from.
- Mesa makes no smaller versions of a texture that begins with a later level if one of its sides is
  a single texel long. It does if it has a first level for that moment.

Three faults of Mesa stay, because little can be done about them in front of it. The first two are
only in its software driver:

- With several samples for each pixel, the scissor test lets half of them through in the pixels to
  the left of the box and below it. One page of the suite fails for that.
- For an occlusion query, two triangles that fill a rectangle count as nothing at all. Two pages
  fail for that, unless the driver runs without its fast way for rectangles
  (`LP_PERF=no_rast_linear`). All runs of the suite had this setting, and the nightly comparison has
  it, too.
- A texture with three dimensions gets no smaller versions if it begins with a later level, one of
  its sides is a single texel long, and the page has put something else on its first level.

**What it leaves to later milestones:** images have 8 bits for each colour, also where the file has
10 (U-9 may change that), and the pages of `wasm` need [L-1](#later). All of this ran on Mesa's
software driver. Nobody has tried it on a graphics card yet (M7-8), nor on Windows (M10-5).

**The shader front end (M8-9):** it and Chromium agree on the shaders and programs that the suite
has for WebGL 2, on 6,400 pieces of shaders, on 352 pairs of small ones, and on every combination of
types for operators, constructors and built-in functions. Where they do not, it is on purpose, and
[the same list][differences] has the section. Programs also have the same uniforms at the same places
in their blocks. The checks for this are the ones of M4: a corpus that runs on every pull request, and
random shaders every night.

Five engines have shown that this holds for real pages, too. The current versions of three.js,
Babylon.js, PlayCanvas, PixiJS and MapLibre GL, and some older ones, built 2,406 shaders and 1,338
programs for many materials and settings. Both sides give the same verdict about all of them, Mesa
links every one that Chromium links, and the heaviest needs a tenth of the work that the front end
allows. That was on 2027-01-01, by hand.

**How the output was checked.** All of this was done on 2027-01-01, by hand, except for the first:

- On every pull request, Mesa compiles all recorded shaders and links their programs, with both kinds
  of context. Wherever the driver has an opinion, it agrees with the front end about names, types and
  places.
- Before there were operations for WebGL 2, the 1,065 pages of the suite that compile shaders for it
  ran in Chromium with only the front end in charge, of every shader and program. About a billion
  checks passed. By now, the whole core has done the same, as described above.
- Random shaders for WebGL 2 took the same ways as those of M4-11. About 43,000 shaders and programs
  went to the front end and then to Mesa, with both kinds of context. Chromium got 170,000 shaders with
  a few other words, 130,000 pairs that may or may not fit together, and 2,700 programs to draw. The
  list of known differences explains all that is left.
- A script changed one word of each recorded piece in every way and asked both sides, as in M4-11. For
  WebGL 2, that makes 7.5 million shaders. The two sides agree about all of them, or the difference is
  on the list.
- Another 60,000 pairs had varyings that nearly fill all the room. There, every browser and driver is
  free to find room where the specification does not. Only two of these pairs fit in Chromium and not
  in the front end.

**What random shaders found.** Mesa gets six more things wrong, and three of them stop the application.
Two nested `switch` statements keep the driver busy forever, a line that copies an array ends the
process, and after the usual three statements that exchange two matrices of an array, Mesa does not
finish the shader. The last one goes for WebGL 1 as well, and for all of Mesa's drivers. Of the 3,300
shaders that the engines have built for both versions, none does this. The front end writes something
else for all three, and for two that make a wrong colour. The sixth has no remedy yet: if a function
has more than about 80 `return` statements in a row, as some palettes do, the colour is wrong, also
for the page's own text. The [list of such mistakes][faults] has them all.

**What the output does differently** for GLSL ES 3.00, beyond what [M4](#m4-the-glsl-es-front-end)
lists:

- The variables of a `switch` stand before it, because a label can jump over their first value.
- Loops of any form hide from the driver when they end, for the same reason as the long ones of
  WebGL 1.
- A block of uniforms is complete or not there at all. The driver does not get to see one that nobody
  uses, although a page can ask about it and has to give it a buffer.
- An output that the shader never names is not there either. A page that draws into its buffer gets an
  error (6.4).
- Of a name that gets longer than 1,000 characters, only a hash is left. A page may use 1,024, and a
  driver takes no more.

**Exit gate:** a WebGL 2 run of the suite passes on the terms of M7. It has 2,865 pages: the 1,977
above, and 888 of M7's, run again on a WebGL 2 context. Six pages of `conformance2/wasm` fail
wherever `WebAssembly` does not exist, so a complete run also needs [L-1](#later). **Open**, because
it takes the browser, and GPUs of two vendors. What is known without them stands above.

### M9. WebAssembly modules

**Goal:** a module built from C or Rust draws through the same core, without JavaScript.

**Order:** M9-1 to M9-4 work on a span of bytes and need only M3. M9-5 is the first that waits for U-5
and U-6.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M9-1 | Write down the import surface: every function with its signature, and what differs from C. | M | It is a document with a version |
| M9-2 | Object numbers in one table with the objects of JavaScript. | S | A number is never used twice in a context |
| M9-3 | Generate the argument readers. `gl.xml` says how long most pointed-to data is. | L | Ranges at both ends of memory are right to the byte |
| M9-4 | Write the odd ones by hand: `glShaderSource` with its table of pointers, and `glGetString` through the module's `malloc`. | M | A shader in several pieces compiles, with lengths and without |
| M9-5 | Connect to the profile's host functions, with a signature identity for each. | M | An unknown `gl` import fails at verification and is named |
| M9-6 | The module's life: the host creates the context, calls an exported frame function with the time, and ends the turn. | S | A module without that function is refused with a message |
| M9-7 | Allowances. Every import is a host call. The default allows one million of them in a lifetime, the maximum 4.3 billion. | S | The 10 minutes of U-4 pass |
| M9-8 | Test modules in C and Rust, built for the first WebAssembly feature set (`-mcpu=mvp`; `wasm32v1-none` in Rust). The profile refuses bulk memory and sign extension until its WA-8. Source and binary are checked in, and the compiler is pinned. | M | Building again gives the same binary |
| M9-9 | One scene from both guests. | S | Same pixels, same errors |

Two limits remain and must be documented. The profile gives a module at most 64 MiB of memory, and it
interprets the code. Large game engines will not run well, whatever this layer does.

**Exit gate:** M9-9 passes. No pointer a module can pass reads or writes outside its memory.

### M10. GPU presentation and platforms

**Goal:** a frame that was drawn on the GPU is shown without a trip through main memory.

**Order:** M10-1 pays off only with M10-2, so they belong together. Android (M10-3) and Windows
(M10-4, M10-5) do not depend on each other.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M10-1 | Linux: draw into a texture that the presenter can use, through `EGLImage`, with a fence between the two. The contexts share nothing else, so a lost page context leaves the presenter alone. | L | No tearing and no early read; the probe showed the exchange itself works |
| M10-2 | Compositing: the page is still drawn on the CPU, with the canvas areas left open, and the GPU joins the layers. If something overlaps in a way layers cannot express, copy as before. | XL | Every case gives the picture of the copying route |
| M10-3 | Android, with the presenter's ES context. Devices without robust buffer access need vertex ranges checked on the CPU, or are refused. | L | Tested on GPUs of two makers |
| M10-4 | Windows: share the texture with the Direct3D 11 device behind Direct2D, through an extension of the graphics driver (`WGL_NV_DX_interop2` or `GL_EXT_memory_object_win32`). Without one, copy as before. | L | A removed device ends as `BDeviceLostException` and recovers |
| M10-5 | Windows on real PCs: the tests of M3 and M6 with graphics from NVIDIA, AMD and Intel. Faults go into the driver list (M11-3). | M | The support table names makers, driver versions and results |
| M10-6 | One round of frame callbacks per displayed frame. | M | Latency is measured before and after |
| M10-7 | Move the presenters to the new bindings, and the Linux one to an ES context. All 22 GL functions it uses exist in ES 3.0. | M | Their tests pass, and Broiler.Native has one set of GL declarations |

**M10-2 splits into** deciding which canvases can be layers; drawing the page with open areas; joining
the layers on each presenter; falling back; comparing both routes.

The Vulkan presenter keeps copying until it can present by itself (see the
[Graphics roadmap](../roadmap.md#linux-backends)).

**Exit gate:** on each platform claimed, frames reach the window without being read back, and the
copying route still passes the same tests.

### M11. Hardening and release

**Goal:** something that may meet the open web.

**Order:** M11-1 can start with M3 and M4. M11-8 and M11-9 come last. Everything else can be released
without them, with the setting off by default.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Task | Size | Done when |
| --- | --- | --- | --- |
| M11-1 | Fuzz three surfaces all the time: shaders, call sequences, sizes. Keep what they find. | M | Two weeks without a new finding |
| M11-2 | Watch GPU time with a fence at the end of each turn. A context that goes over is lost, and its page gets no new one until it is loaded again. | L | A shader that never ends does not stop the application |
| M11-3 | A list of known bad drivers and their remedies, as data. M4-11 and M8-9 have found the [first ten][faults]: eight in Mesa and two in the LLVM behind it. The operations of [M8](#m8-webgl-2) have added six in Mesa: queries that outlive their context, the scissor test with several samples, occlusion queries for rectangles, storage for a texture that was drawn with, smaller versions of one that begins with a later level, and framebuffers that are only read from. | M | Every entry names driver, versions and the test that shows the fault |
| M11-4 | Speed: drop calls that change nothing, keep compiled programs per driver, compile in parallel. | L | Measured on the pages of M6-11 and M8-13, before and after |
| M11-5 | Long runs: an hour of animation, 10,000 contexts, pausing and resuming on Android. | M | Memory and handles stay level |
| M11-6 | Documents: a guide for hosts, limits, a support table, what happens on a PC without a graphics driver, and the statement about the driver inside the process. | M | A host can turn WebGL on by following the guide alone |
| M11-7 | A security review by a person, `HUMAN_REVIEW.md`, third-party notices. | L | The reviewed revision is the released one |
| M11-8 | Submit the results to Khronos (Q-7). Its rules say that an implementer does not judge its own conformance. | M | Khronos has accepted them |
| M11-9 | Turn WebGL on by default, one system at a time (Q-9). | S | The support table names system, vendors and suite revision |

**Exit gate:** M11-7 names no open serious finding, and the support table claims only what a lane
shows.

### Later

These are not planned here. They are listed because something above refers to them.

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Item | Why it waits |
| --- | --- | --- |
| **L-1** | The JavaScript API for WebAssembly. Emscripten output needs it. | It belongs to the bridge and JSeal. Its hard part is one memory that both engines see, which the WebAssembly profile's roadmap calls its "largest unpriced risk" |
| **L-2** | `OffscreenCanvas` and WebGL in workers. | On the VM, JSeal does not offer worker realms yet |
| **L-3** | GL on its own thread, then in its own process. | The core marks every call that waits for the driver, so this can come later. It is the real answer to Q-9 |
| **L-4** | Use the browser's own WebGL when Broiler itself runs inside a browser. | Fits below the same core, in place of Broiler.Native |
| **L-5** | macOS, WebGPU, WebXR. | Broiler.Graphics has no macOS backend; the others are projects of their own |

## Test lanes

| Lane | Runs on | When | Since |
| --- | --- | --- | --- |
| Core, binding and front end | Linux, Mesa software driver, both engines, both kinds of context | Every pull request | M2. The front end is in it already |
| Reference | Linux, Chromium through Playwright | Every night | M3 |
| Windows | PCs with graphics from NVIDIA, AMD and Intel | Before a release | M2 |
| Shader corpus | Anywhere, no GPU | Every pull request | M4 |
| Conformance without a browser | Linux | Every night, in parts | M5 |
| Conformance in the browser | Linux | Every night, in parts | M7, with WebGL 2 from M8 |
| Fuzzing and long runs | Linux | Every night | M4 |
| Android | Emulator, then devices | Weekly | M10 |
| Real GPUs | Machines of Q-7 | Before a claim or a release | M7 |

Hosted build machines for Windows have no graphics driver, so the Windows lane needs real PCs. What is
special about desktop contexts is still tested on every pull request, on Linux.

A skipped test counts as a gap, not as a pass. `BROILER_REQUIRE_OPENGL=1` already makes the OpenGL
tests fail instead of skipping, and the new lanes use it too.

## Risks

| ID&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | Risk | Sign | Answer |
| --- | --- | --- | --- |
| **R-1** | The front end (M4) grows past what one project can carry. | M4-4 keeps splitting; differences with Chromium stop falling | Offer WebGL 1 shaders first and GLSL ES 3.00 later. If that is not enough, reopen Q-2 |
| **R-2** | WA-6 does not start, and M9 waits. | No issue in progress when M5 is done | M9 is on no other milestone's path. Ship without it |
| **R-3** | The VM's allowances stay as they are. | U-4 is open when M5 starts | **Over:** U-4 is done, and the browser draws on both engines |
| **R-4** | The frame path crosses five repositories and stalls. | One of the packages that M6 names is published and the next is not | Hosts keep the versions that they have, and with them the PNG route, until all are there. HtmlBridge preview.36 is the one that must not go out before HTML preview.44 |
| **R-5** | A driver bug becomes a hole in the application. | Fuzzing or a public report. **It has happened:** random shaders found ten. The front end avoids seven of them, and one more in WebGL 1. Queries found one that writes into memory of the application, and the core avoids it | Off by default until M11, limits and driver list there, a process of its own in L-3 |
| **R-6** | Conformance cannot be claimed: nobody runs real GPUs, or video (U-9) does not come. | Q-7 has no names when M6 ends | WebGL stays behind the setting. Everything else can be released |
| **R-7** | Human review cannot follow. In Broiler.Native 878 of 1,008 units were waiting before M1, and it adds 174. | Generated files show up as unreviewed units | Q-4: review the generator, not its output |
| **R-8** | Graphics drivers on Windows are missing, too old or too different. | M2-10 finds PCs that fail, or the suite fails on one maker's driver only | The driver list (M11-3) first. If that is not enough, reopen Q-3: an OpenGL ES library fits below the same table |
| **R-9** | WebGL makes users easier to recognise. | The privacy test pages report new values | Q-6, and masked limits if that is not enough |

## Appendix A: every operation and its task

WebGL 1 has 137 operations on its context and WebGL 2 adds 88. Each appears once. The lists were
checked against the pinned interface definitions.

| Task&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | WebGL 1 operations |
| --- | --- |
| M3-1 (18) | `create`, `delete` and `is` for `Buffer`, `Framebuffer`, `Program`, `Renderbuffer`, `Shader`, `Texture` |
| M3-2 (8) | `disable`, `enable`, `finish`, `flush`, `getParameter`, `hint`, `isEnabled`, `pixelStorei` |
| M3-3 (1) | `getError` |
| M3-4 (4) | `bindBuffer`, `bufferData`, `bufferSubData`, `getBufferParameter` |
| M3-5 (15) | `disableVertexAttribArray`, `drawArrays`, `drawElements`, `enableVertexAttribArray`, `getVertexAttrib`, `getVertexAttribOffset`, `vertexAttrib1f` to `4f`, `vertexAttrib1fv` to `4fv`, `vertexAttribPointer` |
| M3-6 (12) | `activeTexture`, `bindTexture`, `compressedTexImage2D`, `compressedTexSubImage2D`, `copyTexImage2D`, `copyTexSubImage2D`, `generateMipmap`, `getTexParameter`, `texImage2D`, `texParameterf`, `texParameteri`, `texSubImage2D` |
| M3-7 (10) | `bindFramebuffer`, `bindRenderbuffer`, `checkFramebufferStatus`, `clear`, `framebufferRenderbuffer`, `framebufferTexture2D`, `getFramebufferAttachmentParameter`, `getRenderbufferParameter`, `readPixels`, `renderbufferStorage` |
| M3-8 (39) | `attachShader`, `bindAttribLocation`, `compileShader`, `detachShader`, `getActiveAttrib`, `getActiveUniform`, `getAttachedShaders`, `getAttribLocation`, `getProgramInfoLog`, `getProgramParameter`, `getShaderInfoLog`, `getShaderParameter`, `getShaderPrecisionFormat`, `getShaderSource`, `getUniform`, `getUniformLocation`, `linkProgram`, `shaderSource`, `useProgram`, `validateProgram`; `uniform1` to `uniform4` with `f`, `i`, `fv`, `iv`; `uniformMatrix2fv` to `4fv` |
| M3-9 (25) | `blendColor`, `blendEquation`, `blendEquationSeparate`, `blendFunc`, `blendFuncSeparate`, `clearColor`, `clearDepth`, `clearStencil`, `colorMask`, `cullFace`, `depthFunc`, `depthMask`, `depthRange`, `frontFace`, `lineWidth`, `polygonOffset`, `sampleCoverage`, `scissor`, `stencilFunc`, `stencilFuncSeparate`, `stencilMask`, `stencilMaskSeparate`, `stencilOp`, `stencilOpSeparate`, `viewport` |
| M3-10 (2) | `drawingBufferStorage`, `getContextAttributes` |
| M3-11 (1) | `isContextLost` |
| M3-12 (2) | `getExtension`, `getSupportedExtensions` |

| Task&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp;&nbsp; | WebGL 2 operations |
| --- | --- |
| M8-1 (13) | `create`, `delete`, `is` and `bind` for `VertexArray`; `drawArraysInstanced`, `drawElementsInstanced`, `drawRangeElements`, `vertexAttribDivisor`, `vertexAttribI4i`, `vertexAttribI4iv`, `vertexAttribI4ui`, `vertexAttribI4uiv`, `vertexAttribIPointer` |
| M8-2 (5) | `bindBufferBase`, `bindBufferRange`, `copyBufferSubData`, `getBufferSubData`, `getIndexedParameter` |
| M8-3 (14) | `create`, `delete`, `is` and `bind` for `Sampler`; `compressedTexImage3D`, `compressedTexSubImage3D`, `copyTexSubImage3D`, `getSamplerParameter`, `samplerParameterf`, `samplerParameteri`, `texImage3D`, `texStorage2D`, `texStorage3D`, `texSubImage3D` |
| M8-4 (12) | `blitFramebuffer`, `clearBufferfi`, `clearBufferfv`, `clearBufferiv`, `clearBufferuiv`, `drawBuffers`, `framebufferTextureLayer`, `getInternalformatParameter`, `invalidateFramebuffer`, `invalidateSubFramebuffer`, `readBuffer`, `renderbufferStorageMultisample` |
| M8-5 (21) | `uniform1` to `uniform4` with `ui` and `uiv`; the six non-square `uniformMatrix…fv`; `getActiveUniformBlockName`, `getActiveUniformBlockParameter`, `getActiveUniforms`, `getFragDataLocation`, `getUniformBlockIndex`, `getUniformIndices`, `uniformBlockBinding` |
| M8-6 (13) | `create`, `delete`, `is`, `begin` and `end` for `Query`; `clientWaitSync`, `deleteSync`, `fenceSync`, `getQuery`, `getQueryParameter`, `getSyncParameter`, `isSync`, `waitSync` |
| M8-7 (10) | `create`, `delete`, `is`, `bind`, `begin`, `end`, `pause` and `resume` for `TransformFeedback`; `getTransformFeedbackVarying`, `transformFeedbackVaryings` |

## Appendix B: extensions

The Khronos registry has 57 extensions at the pinned revision: 18 ratified, 36 approved by the
community and 3 drafts. An extension is offered only if the driver has what it needs, a test covers it
and its pages in the suite pass. A page never sees one by accident.

| Task | Extensions |
| --- | --- |
| M3-12, the first 12 | `ANGLE_instanced_arrays`, `EXT_blend_minmax`, `EXT_texture_filter_anisotropic`, `OES_element_index_uint`, `OES_texture_float`, `OES_texture_float_linear`, `OES_texture_half_float`, `OES_texture_half_float_linear`, `OES_vertex_array_object`, `WEBGL_compressed_texture_s3tc`, `WEBGL_depth_texture`, `WEBGL_lose_context` |
| M4-8, in shaders | `EXT_frag_depth`, `EXT_shader_texture_lod`, `OES_standard_derivatives`, `WEBGL_debug_shaders`, `WEBGL_draw_buffers` |
| M6-10, as Q-6 decides | `WEBGL_debug_renderer_info` |
| M7-4, for one page | `EXT_sRGB` |
| M8-11, common ones | `EXT_color_buffer_float`, `EXT_color_buffer_half_float`, `EXT_disjoint_timer_query_webgl2`, `EXT_float_blend`, `EXT_texture_compression_bptc`, `EXT_texture_compression_rgtc`, `EXT_texture_norm16`, `KHR_parallel_shader_compile`, `OES_draw_buffers_indexed`, `WEBGL_color_buffer_float`, `WEBGL_compressed_texture_astc`, `WEBGL_compressed_texture_etc`, `WEBGL_compressed_texture_s3tc_srgb`, `WEBGL_multi_draw` |

The first three rows are all 18 ratified extensions. The rest of the registry is taken up when a page
needs it.
