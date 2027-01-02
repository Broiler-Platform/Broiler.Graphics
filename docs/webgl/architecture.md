# WebGL layer: architecture

**Status: proposal, with WebGL 1 and WebGL 2 in the code.** The core and the shader front end are
complete for both versions, and scripts on both engines find their whole interfaces, with images,
canvases and events. Their buffers still take a slow way (U-3). Broiler's browser draws with it for
people who turn it on (M6). D-1, D-3 and D-4 are decided. The other decisions below are
recommendations until the owner takes them. The [roadmap](roadmap.md) plans the work. Statements
about other repositories were read on 2026-12-30 at the revisions in [Sources](#sources), and the
numbers in [Measurements](#measurements) were taken that day, unless they say otherwise.

- [What it is](#what-it-is)
- [What the code says today](#what-the-code-says-today)
- [Decisions](#decisions)
- [Packages and dependencies](#packages-and-dependencies)
- [Contracts](#contracts)
- [One call, from both guests](#one-call-from-both-guests)
- [Turns and threads](#turns-and-threads)
- [Security](#security)
- [Measurements](#measurements)
- [Sources](#sources)

## What it is

One WebGL implementation in managed code. It sits on the OpenGL ES bindings of Broiler.Native and
serves two kinds of guest:

- **JavaScript**, through Broiler.JSeal. The same binding then runs on Broiler.JS and on the
  JavaScript profile of Broiler.VM.
- **WebAssembly**, through functions that a module imports from the WebAssembly profile of
  Broiler.VM, with no JavaScript in between.

Both reach the same context object. There is one validator, one object table and one set of security
rules, whichever guest makes the call.

```text
      page or host script                         WebAssembly module
              │ gl.drawArrays(…)                          │ call $glDrawArrays
   ┌──────────▼───────────┐                   ┌───────────▼───────────┐
   │ Broiler.JS │ VM (JS) │                   │ VM (WebAssembly)      │
   └──────────┬───────────┘                   └───────────┬───────────┘
              │ Broiler.JSeal                             │ host functions (WA-6, not built)
   ┌──────────▼───────────┐                   ┌───────────▼───────────┐
   │ …Graphics.WebGL.JSeal│                   │ …Graphics.WebGL.Wasm  │
   └──────────┬───────────┘                   └───────────┬───────────┘
              └───────────────────┬───────────────────────┘
                    ┌─────────────▼──────────────┐      ┌──────────────────────────┐
                    │ Broiler.Graphics.WebGL     │──────│ …Graphics.WebGL.Glsl     │
                    │ objects, state, validation │      │ GLSL ES front end        │
                    └─────────────┬──────────────┘      └──────────────────────────┘
                    ┌─────────────▼──────────────┐
                    │ Broiler.Native.OpenGLES    │  one table: the commands of OpenGL ES 3.0
                    └─────────────┬──────────────┘
       EGL: the system's OpenGL ES driver (Linux, Android) │ WGL: the OpenGL driver (Windows)
```

## What the code says today

These facts shape the design. Each was read in the source or measured, not assumed.

| Fact | Where | What follows |
| --- | --- | --- |
| Native binds 22 GL functions on Linux and 23 on Android. OpenGL ES 3.0 has 246. No shader, buffer, uniform or draw call is among them, and Windows has no GL at all. | `LinuxOpenGlFunctions.cs`, `AndroidGlesNative.cs`, `gl.xml` | The binding layer has to be built first |
| Page script runs on Broiler.JS: "no page script has ever run on the VM". | Broiler.Browser `docs/vm-javascript-profile.md` | Bind at JSeal, which reaches both engines |
| A host can read an `ArrayBuffer` only as a whole copy. It cannot learn a view's type or range without asking the page, and it cannot write into an existing buffer except element by element. | JSeal `IJsRealmCapabilities.cs:108`, VM `JsHostRealm.cs:895` and `:950` | `bufferSubData` and `readPixels` need a new contract |
| The VM's JavaScript realm has one lifetime allowance of 50,000,000 fuel. 2,000 empty GL calls per frame use it up in 1,189 frames, 20 seconds at 60 fps. | JSeal `VmEngineProvider.cs:206`, measured | A page that animates cannot live on the VM yet |
| `VmAllowanceMode.Replenishing` is specified in ADR 0007 and declared, but nothing reads it. | VM `VmRuntimeCreationOptions.cs:49` | The fix has a home upstream |
| The WebAssembly profile refuses every module that has an import, and its host channel carries 64-bit integers only. | VM `WebAssemblyProfile.cs:240`, `VmProfileContracts.cs:353`, tested | The WebAssembly half waits for milestone WA-6 of that profile |
| Every turn of the VM's JavaScript profile runs on a new thread. | VM `JsExecution.cs:845`, `:885`, `:968` | A GL context cannot belong to "the script's thread" |
| A canvas reaches the page as a PNG in a `data:` URL, and a changed page is serialized, parsed and laid out again. | HtmlBridge `Serialization.Rendering.cs:159`, Browser `BrowserApp.cs:2697` | A frame needs another way onto the screen |
| `requestAnimationFrame` callbacks always receive the time 0. | HtmlBridge `BrowserEventLoop.cs:411` | Animations that use the time stand still |
| `getContext` answers `null` for everything but `2d`. For the 2D canvas, the bridge already answers the pixels of an image and whether they are origin-clean. | HtmlBridge `CanvasBinding.cs:124`, `ICanvasHost.cs:34` | That is the place to connect to |

**Since then**, four of them have changed. JSeal gives every script and call on the VM an allowance
of its own (U-4), so pages can live there. And M6 has changed the last three.

## Decisions

### D-1. One native interface: the commands of OpenGL ES 3.0

**Decided on 2026-12-30** (Q-3 in the roadmap).

WebGL is defined against OpenGL ES. Linux and Android have ES drivers, reached through EGL. Windows
has none, but the graphics card's own OpenGL driver can take their place. OpenGL 4.3 and later
contains all 246 commands of ES 3.0 and accepts shaders written in GLSL ES 3.00. There, the layer
creates a desktop context through WGL. A single function table resolved every command and drew the
same triangle on both kinds of context. WebGL 1 and WebGL 2 both run on it.

A desktop context differs in seven places. The probe showed the first six, and a page of the Khronos
suite the last one:

| Difference | Seen | Remedy |
| --- | --- | --- |
| Points ignore the size that the shader sets | 1 pixel, not 64 | Switch on `GL_PROGRAM_POINT_SIZE` |
| Colours are not converted when drawing into sRGB | 128, not 187 | Switch on `GL_FRAMEBUFFER_SRGB` |
| Cube maps are not filtered across their edges | Off by default | Switch on `GL_TEXTURE_CUBE_MAP_SEAMLESS` |
| Luminance and alpha textures do not exist | `INVALID_VALUE` | Red or red-green textures with a swizzle |
| A float texture with an unsized format loses its range | 64, not 159 | Always ask for a sized format |
| A few queries fail, such as `GL_RED_BITS` | `INVALID_ENUM` | The core knows the answer itself |
| A point vanishes as soon as its centre leaves the view | Nothing, not half a point | For points, the view becomes larger by half of the largest one, and the vertex shader makes the positions smaller by the same factor. If transform feedback captures them, they are drawn twice: once for that, without pixels, and once for the pixels |

The core has all of these remedies. Luminance and alpha work the same way on OpenGL ES, so there is
only one path. Mesa offers both kinds of context, and every
test runs on both. Only WGL itself needs a Windows PC. Its bindings have run under Wine, with Mesa as
the driver, and a Windows build machine has shown how a PC without a graphics driver is reported. A PC
with one has not been tried yet.

Windows by itself brings only OpenGL 1.1. On a PC without a proper graphics driver, such as many
virtual machines, there is no WebGL, and `getContext` answers `null`. An application that needs more
can name a folder with an OpenGL ES library of its choice. Broiler neither ships nor tests one.

The context is separate from the desktop GL context that `LinuxOpenGlCpuPresentSession` uses to
present.

*Not taken:* ANGLE, the library with which Chrome and Firefox turn OpenGL ES into Direct3D on
Windows. It reaches more PCs and behaves alike on all of them, but it is a third-party native
library that would have to ship with every application. Vulkan or Direct3D directly were not taken
either, because that amounts to writing a GL driver.

### D-2. The bindings are one generated package, `Broiler.Native.OpenGLES`

224 of the 246 commands are missing on Linux and 223 on Android. Writing both sets by hand would mean
two copies of the same declarations in a repository where 878 of 1,008 units still await human review.
Khronos publishes the signatures in `gl.xml` under Apache-2.0, the licence Broiler uses, so a
generator can write one copy for every platform. Only creating a context differs: EGL is bound in this
package, and WGL in `Broiler.Native.Windows`, which already owns the window functions that WGL needs.

The package offers a safe surface. 120 of the 246 commands take pointers. Those take a span instead, so
a pointer and its length cannot disagree and callers need no unsafe code. Inside, function pointers
replace marshalled delegates: 3.1 ns per call instead of 14.7.

It is written (M1). ADR 0002 in Broiler.Native has the details, among them what stands in for each kind
of pointer and what a person reviews in place of the generated files.

### D-3. The managed core checks every call, whatever driver is below

**Decided on 2026-12-30** (Q-2 in the roadmap).

A plain driver does not know WebGL's rules. Mesa compiled both test shaders that WebGL must reject. It
also reported no error when a draw read past the end of the index buffer, which WebGL requires to be
`INVALID_OPERATION`. Chromium refused all three. A name that a driver does not expect can even crash
it: Mesa 25.2.8 calls a function that is not there when `glGetIntegerv` asks for `GL_DEVICE_LUID_EXT`.
So the core validates everywhere, and hands on only names from its own lists.

The second opinion in tests comes from Chromium, which other Broiler test suites already use as their
reference. The same calls go to the managed core and to a page in Chromium, and the errors and pixels
must agree, except where WebGL allows more than one answer. Vertices outside a buffer are such a case:
an implementation may refuse the draw or read zeros. There are two such comparisons. Recorded cases
show each error of each operation ([operations.md](operations.md)), and a nightly run makes random
calls on both sides. Where Chromium does not keep to the specification, the specification decides, and
the run has a list of these cases.

For WebGL 2 there is more that a driver gets wrong or does not say, for example about a buffer that
transform feedback still fills. The core keeps such calls away from it, and the
[roadmap](roadmap.md#m8-webgl-2) lists them.

Numbers that no sensible page has are a third matter, because neither comparison comes across them.
With the settings that WebGL 2 adds to `pixelStorei`, a page can describe an image that ends 2^97
bytes behind its beginning. The core calculates such sizes exactly, and a test puts extreme numbers
into every argument of every operation. None of them may end in an exception, or in something that
only the driver notices.

Two rules need the driver's part of the answer. Whether a framebuffer works at all is up to the
driver, so it has the last word after WebGL's own checks. And if it has robust buffer access, it keeps
to the buffers while it reads vertices through indices. Otherwise the core looks at every index.

*Not taken:* leaving the checks to ANGLE. That would tie every platform to a third-party native
library, and no packaged build was found for Android. Checks in the JavaScript binding were not
taken either, because WebAssembly would then need a second set.

### D-4. Shaders pass a front end

**Decided on 2026-12-30** (Q-2 in the roadmap).

A front end in managed code parses the shader, checks it, rewrites it and hands the driver new source.
It is a separate package without native code, so that it can be tested and fuzzed alone.

It writes GLSL ES 3.00 for both input dialects, which both kinds of context accept. There is a second
reason. On Mesa's ES 3 context the driver extension `GL_EXT_shader_texture_lod` is absent, while the
same function is part of GLSL ES 3.00. With 1.00 output, WebGL's `EXT_shader_texture_lod` could not be
offered there.

**Every number has all its bits**, except on phones. A page can ask for less precision with
`mediump` and `lowp`, and `lowp` is the default for samplers. On PCs, browsers still calculate with
32 bits, and pages count on that without knowing it. Mesa takes 16 bits where it may. Then noise
made from `fract(sin(x) * 43758.5)` is gone, and a texture with large numbers loses them. So the
driver gets to see `highp` everywhere. On Android it gets the words of the page, as it does from
browsers there, because fewer bits make shaders faster.

The driver works inside the application and not in a process of its own, as it does in browsers. So the
front end also keeps from it what would stall it or end the process:

- **Too much work.** Drivers put a function in the place of every call, and repeat short loops. With
  16 short functions that each call the one before twice, Mesa needs 20 seconds and 3 GB, and every
  further one doubles both. Chromium does not answer within a minute either, but there only its
  graphics process hangs. The front end estimates the work after it has left out what does nothing,
  and refuses a shader that could take more than a few minutes. It counts every round of a short
  loop. At the end of a long one it adds a uniform that is always zero. The driver does not know
  that, so it cannot repeat the body beyond what was counted.
- **Numbers that end the process.** Random shaders have found two in Mesa 25.2.8. Its software
  driver reads from an accidental address if it can tell in advance that the coordinates for a
  texture are not a number, as in `texture2D(image, vec2(0.0 / 0.0))`. And the smallest whole number
  divided by -1 stops the processor. If both are constants, that happens already when any of Mesa's
  drivers translates the shader. Mesa also divides like that by itself when it works out after how
  many rounds something ends a loop. So one line is enough, without any division:

  ```glsl
  for (int i = 1; i > 0; i--) { if (i < -2147483647) break; }
  ```

  The front end writes something else for the coordinates and the divisions. And it hides from the
  driver what ends a loop early, unless that only compares the counter with a small constant.
  Nothing of this harms Chromium with its own driver.
- **Mistakes that stop the driver.** A page can run into one with a few ordinary lines. In Mesa
  25.2.8, `continue` inside two nested `switch` statements starts the outer one again, so this loop
  never ends:

  ```glsl
  for (int i = 0; i < 3; i++) switch (a) { case 1: switch (b) { case 1: continue; } }
  ```

  And `list[i].a = a;` with whole arrays ends the process if the index is `mediump`. The worst one
  needs no more than WebGL 1. If a shader exchanges two matrices and reads `v[i]` somewhere, Mesa
  either never finishes it, or loses one of the two:

  ```glsl
  mat2 v[2]; mat2 t = v[0]; v[0] = v[1]; v[1] = t;
  ```

  The front end says all of them in another way. The [list of such mistakes][mistakes] has the rest,
  with those that only make a wrong colour.

What it cannot prevent is a fault in the compiler behind a driver. Mesa's software driver uses LLVM,
and version 20.1 crashes for a few large shaders with loops, also for the page's own text. Of about
150,000 random programs, 7 did that. They have between 3,700 and 13,000 characters. None of more
than 8,000 shaders of the conformance suite and of five engines makes it crash. Only a process of
its own protects from such faults (L-3 in the roadmap).

The front end reads both versions of the language. The core has limits on memory, and the front end has
them on the work for the driver. There is none yet on the time that a drawing takes (M11-2), and in
WebGL 2 a page can write a loop that never ends. The nightly runs of both have not begun either. Until
then, a host has to say one of two things to get a device:

- `WebGLShaderTrust.HostAuthored`: the scripts and the shaders are the host's own. No page may reach
  such a context.
- `WebGLShaderTrust.UntrustedAtOwnRisk`: a user has turned WebGL on for pages and was told what that
  means. This is for the setting of a browser (D-11). It gives up no protection: the driver has to
  keep shaders within their buffers, and there is no exact clock.

[mistakes]: ../../src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Fuzzing/README.md#mistakes-of-drivers

### D-5. JavaScript binds at JSeal, not at the VM's host surface

JSeal is where both engines meet, and page script runs on the one that the VM's `JsHostRealm` does
not reach. HtmlBridge also forbids a binding to name an engine and enforces it with a budget that may
only fall. The binding depends on the `Broiler.JSeal` contracts package, which has no dependencies.

### D-6. WebAssembly binds directly, with the C signatures of OpenGL ES

A module imports `env.glBufferData`, `env.glDrawElements` and so on, with the C types of
`GLES3/gl3.h`. Pointers are offsets into its memory. WebGL's restrictions still apply, because the
same core executes the call.

This serves modules that are linked with undefined GL symbols allowed. It does **not** make ordinary
Emscripten output run. That output calls JavaScript glue, which needs the JavaScript API for
WebAssembly (`WebAssembly.instantiate` and `WebAssembly.Memory`), and nothing in Broiler provides it.
Once something does, those modules reach WebGL through the JavaScript binding and need nothing new
here.

### D-7. Guest memory is copied by range, never as a whole and never aliased

Today a 64-byte matrix inside a 16 MiB buffer costs 3.2 ms and 16 MiB of garbage on Broiler.JS. On
the VM, the same matrix in a 4 MiB buffer costs 80 ms. The conformance suite calls `bufferData` on
the last 4 bytes of a 16 GB view. The JavaScript binding therefore needs to describe a view and to
copy a range of it in either direction.

Lending out the guest's own bytes for the length of a call would save one more copy. The VM's decision
JSD-0024 and JSeal's contract both exclude that today, and the driver copies in any case. It stays an
option, to be raised only with a measurement.

WebAssembly is different. Its memory is a pinned array, and it can only grow while the module runs. A
host function that does not call back into the module can pass a span over it straight to the driver.

### D-8. A native context belongs to a turn, not to a thread

See [Turns and threads](#turns-and-threads).

### D-9. A GL object lives as long as its wrapper, and only a turn deletes it

WebGL deletes an object when the page drops it. The JavaScript wrapper's identity
(`JsValue.ObjectIdentity`) keys a weak table, as HtmlBridge does for DOM wrappers. A finalizer runs on
its own thread, where no context is current, so it only queues the object. The next turn deletes it.
What the context still uses, such as a bound texture, it holds strongly.

The garbage collector does not know that a small object stands for a large texture. If a page runs out
of memory, the core therefore lets it collect garbage before it says no.

A whole context ends the same way, when nobody has the canvas or the context any more. What is bound in
it belongs to the page, and often leads back to the context: many libraries write `buffer.gl = gl`. So
the device and the budget know every context, but hold none. Otherwise, a canvas that a page drops
would stay until the page goes, and a page that nobody disposes of would stay for good.

### D-10. A frame reaches the page as a live surface, not as document content

Today's route costs 483 ms for one 1280x720 frame in PNG encoding and decoding alone, before the
page is laid out again. A canvas instead gets a *live surface*: an identity, a size and a version
that moves when there is a new frame. The document carries the identity, the painter asks for the
pixels, and a new frame repaints the canvas without touching the document.

Nothing in this is special to WebGL. The 2D canvas can use the same route, and the WebRTC roadmap in
the Broiler repository asks for the same thing for live video (RTC-5). The contract therefore does not
name a canvas.

The contract exists (`ILiveSurface`), a WebGL context has such a surface, and every renderer can
draw one. How that works is [below](#live-surface). Since M6, every canvas goes this way, in
Broiler.HtmlBridge, Broiler.Layout, Broiler.HTML and the browser, and the PNG is gone.

### D-11. Off, then a setting, then on by default

Khronos asks a new implementation not to offer `webgl` by default before it conforms. That means no
failing test on GPUs of two vendors per operating system. There are no exceptions, and Khronos
decides from submitted results. An option that turns WebGL on earlier is allowed if its
documentation says that the implementation is not conformant yet. This layer follows that. With the
setting on, `webgl` with its alias `experimental-webgl` and `webgl2` work.

*Not taken:* offering only `experimental-webgl`, which Khronos would allow by default. PixiJS, for
example, never asks for that name, and three.js and others need `webgl2`.

### D-12. The layer lives in Broiler.Graphics

This repository already owns EGL sessions, surfaces, device loss, CI with a software GL driver, and
the packages that present. A repository of its own would first have to duplicate those. The packages
below do not depend on the presenters, so they can still move out later.

## Packages and dependencies

| Package | Repository | Contents | May depend on |
| --- | --- | --- | --- |
| `Broiler.Native.OpenGLES` | Broiler.Native | Generated table of ES 3.0, EGL, library loading | `Broiler.Native` |
| `Broiler.Graphics.WebGL` | Broiler.Graphics | Devices, contexts, objects, state, validation, drawing buffer | `Broiler.Graphics`, `Broiler.Native.OpenGLES`, `Broiler.Native.Windows` for WGL, `…WebGL.Glsl` |
| `Broiler.Graphics.WebGL.Glsl` | Broiler.Graphics | GLSL ES 1.00 and 3.00 front end | nothing |
| `Broiler.Graphics.WebGL.JSeal` | Broiler.Graphics | WebIDL binding for JavaScript | `…WebGL`, `Broiler.JSeal` |
| `Broiler.Graphics.WebGL.Wasm` | Broiler.Graphics | Import surface for WebAssembly | `…WebGL`, `Broiler.VM.Profile.WebAssembly` |

Four rules. A test holds the first three:

1. `Broiler.Graphics.WebGL` names no JavaScript engine, no VM and no DOM type.
2. `…WebGL.JSeal` references the JSeal contracts and no provider.
3. No package here sets `AllowUnsafeBlocks`. Unsafe code stays in Broiler.Native.
4. No package here contains a native binary.

`Broiler.Graphics.WebGL.Wasm` serves WebAssembly guests inside a Broiler application. It is unrelated
to the existing `Broiler.Graphics.WebAssembly`, which lets Broiler itself run inside a browser.

## Contracts

These sketches fix responsibilities. Names may change in review.

### Native

```csharp
namespace Broiler.Native.OpenGLES;

public sealed class GlesLibrary
{
    // Linux and Android: the system's OpenGL ES driver, by its known names.
    public static bool TryOpenSystem(out GlesLibrary? library, out string diagnostic);

    // Another OpenGL ES library, from a folder the application names. Never the DLL search path.
    public static GlesLibrary OpenFrom(string absoluteDirectory);

    public EglFunctions Egl { get; }               // opens an EglDisplay, which creates contexts
    public nint GetProcAddress(string name);
}

public sealed partial class GlesFunctions          // generated from gl.xml
{
    // Fails once, naming every core command the driver lacks. The lookup comes from EGL or from WGL.
    public static GlesFunctions LoadCurrentContext(Func<string, nint> getProcAddress);

    public bool IsDesktop { get; }
    public bool HasRobustness { get; }             // one flag for each group of extensions

    public void BindBuffer(uint target, uint buffer);
    public void BufferSubData(uint target, nint offset, ReadOnlySpan<byte> data);
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, [UncheckedLength] Span<byte> pixels);
}

namespace Broiler.Native.Windows.OpenGL;

public sealed class WglDisplay : IDisposable       // the hidden window and the driver behind it
{
    public static WglDisplay Open();               // says so if the PC has no graphics driver
    public nint CreateContext(ReadOnlySpan<int> attributes, nint shareContext = 0);
    public nint GetProcAddress(string name);
}
```

How many bytes `glTexImage2D` or `glReadPixels` touches depends on state that a span does not show.
For those commands the core computes the size. Where the driver has variants that take the buffer's
size, such as `glReadnPixels`, the binding uses them, and the driver checks once more.

### Core

This part exists:

```csharp
namespace Broiler.Graphics.WebGL;

public sealed class WebGLDevice : IDisposable      // the graphics driver, once per application
{
    public static bool TryCreate(WebGLDeviceOptions options, out WebGLDevice? device, out string diagnostic);
    public bool TryCreateContext(WebGLContextAttributes attributes, int width, int height,
        out WebGLContext? context, out string diagnostic, WebGLBudget? budget = null);
    public bool TryCreateWebGL2Context(/* the same */ out WebGL2Context? context, /* … */);
    public bool IsRobust { get; }
}

public sealed class WebGLBudget                    // what the contexts of one page share
{
    public WebGLBudget(long maxBytes, int maxContexts);
    public long BytesInUse { get; }
}

public readonly ref struct WebGLTurn : IDisposable // for the thread, and for all contexts on it
{
    public static WebGLTurn Enter();
    public static int Begin();                     // for a host with one method for the beginning
    public static void End(int turn);              // and another one for the end
}

public class WebGLContext : IDisposable
{
    public uint GetError();
    public event Action<string>? ErrorRecorded;    // the same in words, for a console
    public bool IsContextLost { get; }

    public WebGLBuffer CreateBuffer();
    public void BindBuffer(uint target, WebGLBuffer? buffer);
    public void BufferData(uint target, ReadOnlySpan<byte> data, uint usage);
    public void BufferData(uint target, IWebGLClientMemory? data, uint usage);
    public void TexImage2D(uint target, int level, uint internalFormat, uint format, uint type, BBitmap? picture);
    public void DrawArrays(uint mode, int first, int count);
    // … one method per WebGL operation. An invalid call records a GL error and changes nothing else.

    // For the host:
    public ILiveSurface Surface { get; }           // the picture, for whoever paints the page
    public void Resize(int width, int height);     // when the canvas changes
    public void EndFrame();                        // the picture is on the screen, whether or not somebody copied it
    public BBitmap CopyDrawingBuffer();            // top row first, straight alpha, sRGB

    public event Action? Lost;                     // webglcontextlost
    public void AllowRestoring();                  // the page has prevented the default
    public event Action? RestoringRequested;       // the page has asked for it, or there is room
    public bool TryRestore(out string diagnostic); // then webglcontextrestored
}

public sealed class WebGL2Context : WebGLContext   // what WebGL 2 adds, in the same way
{
    public void DrawArraysInstanced(uint mode, int first, int count, int instances);
    public void TexStorage3D(uint target, int levels, uint internalFormat, int width, int height, int depth);
    // …
    public void EndTask();                         // only for hosts without turns, see below
}

public interface IWebGLClientMemory                // a typed array, for example
{
    WebGLElementType ElementType { get; }
    long ByteLength { get; }
    void CopyTo(long offset, Span<byte> destination);
    void CopyFrom(long offset, ReadOnlySpan<byte> source);
}
```

A diagnostic says why there is no device: no driver, a driver that is too old or lacks commands, or
content that nobody vouches for. Creating a device for untrusted content will also need robust buffer
access, which makes reads outside a buffer harmless, and a driver that can report a reset. The core
asks for both today and says in `IsRobust` whether it got them.

The core does not take a span where a copy is expensive, but `IWebGLClientMemory`. It copies only after
everything else is checked, and only the part that it needs. What is larger than 64 MiB goes in several
parts.

Everything a page can set is kept in the core. So `getParameter` never asks the driver, and a context
can be restored without looking at what the old one had. Extensions are flags. Whatever needs one
looks at the flag, and until the page has asked for the extension, its constants are like any other
wrong number. What extensions have added to WebGL 1 and WebGL 2 has by itself is a flag that is set
from the beginning.

Most operations are the same in both versions, and a few lines in them ask which one it is. The driver
never learns of most targets for buffers, such as the ones for copies and for pixels. They are places
in the core, and for its own work the core uses one of the driver's. So a page cannot get in the way
of an upload by leaving a buffer bound somewhere.

**Some answers wait for the script to end.** In WebGL 2, the result of a query and the state of a fence
stay the same for as long as a script runs (6.23, 6.39). The core counts turns for that, and new
answers come only with the next one. Therefore a turn lasts until the promise jobs of the script have
run. Where nobody opens turns, somebody has to say when the script is done (`EndTask`).

**Shaders are read on other threads.** `compileShader` returns at once, and so does `linkProgram`.
Whoever asks for something that depends on them waits. In the whole process, at most one thread less
than there are processors does this work. If all of them are busy, the thread of the page does it
itself, so a page cannot pile up work. The driver gets a program only when somebody needs it, because
it has to happen in a turn. With `KHR_parallel_shader_compile`, a page can ask whether it would have
to wait.

A budget counts what the page has asked for: buffers, textures, renderbuffers and the drawing
buffer. Something that was deleted counts for as long as a vertex array or a framebuffer still needs
it. A driver needs more than all that for itself, and the budget does not know how much. Going over
gives the page `OUT_OF_MEMORY`, before the driver hears of it. The page gets the same if the
application has no memory for a copy of what it hands over. Only a drawing buffer becomes smaller
instead, as WebGL wants it (2.2). With one context too many, the one that was not used for the
longest time is lost, as in browsers. If its page wants it back, it waits until another one goes. If
it came back at once, two canvases would take the place from each other forever.

**Pictures as textures** are converted to the format that the page wants. A page can also choose the
colour space, both for that and for its drawing buffer: sRGB or Display P3, each also linear.
Everything that Broiler paints is sRGB, so the picture of a context is converted on its way to the
screen.

A context has *lives*. Losing it destroys everything in the driver at once. Restoring starts a new
life with a new drawing buffer, and objects of an earlier life are refused, because their numbers mean
something else by then.

### Shader front end

This part exists. `GlslResources` says how much the driver has room for, and whether it is for WebGL 2:

```csharp
namespace Broiler.Graphics.WebGL.Glsl;

public static class GlslFrontEnd
{
    public static GlslTranslation Translate(GlslStage stage, string source, GlslExtensions extensions, GlslResources resources);
    public static GlslProgram Link(GlslTranslation vertex, GlslTranslation fragment, GlslResources resources, GlslLinkRequest? request = null);
}

public sealed record GlslLinkRequest               // what the page has asked for before it links
{
    public IReadOnlyDictionary<string, uint> AttributeLocations { get; init; }
    public IReadOnlyList<string> CapturedVaryings { get; init; }
    public bool CapturesSeparately { get; init; }
}

public sealed class GlslTranslation
{
    public GlslStage Stage { get; }
    public string InfoLog { get; }
    public string? DriverSource { get; }           // null if the shader has an error
}

public sealed class GlslProgram
{
    public bool IsLinked { get; }
    public string InfoLog { get; }
    public string VertexSource { get; }            // nearly always the DriverSource of the shader
    public string FragmentSource { get; }
    public IReadOnlyList<GlslActiveVariable> Attributes { get; }
    public IReadOnlyList<GlslActiveVariable> Uniforms { get; }
    public IReadOnlyList<GlslActiveBlock> Blocks { get; }
    public IReadOnlyList<GlslActiveVariable> Outputs { get; }
    public IReadOnlyList<GlslActiveVariable> CapturedVaryings { get; }
    public int ColorOutputs { get; }               // 0 if the shader gives no colour
}

public sealed record GlslActiveVariable(string Name, string DriverName, uint Type, int Size)
{
    public int? Location { get; init; }            // of an attribute or an output
    public GlslBlockPlace? Place { get; init; }    // of a uniform in a block
}

public sealed record GlslActiveBlock(string Name, string DriverName, int Size, bool IsInVertexShader, bool IsInFragmentShader);
public readonly record struct GlslBlockPlace(int Block, int Offset, int ArrayStride, int MatrixStride, bool IsRowMajor);
```

`compileShader` calls `Translate`, and the driver compiles what comes out. `linkProgram` calls `Link`.
If the shaders fit together, the driver links the two sources of the program. The core answers
questions about attributes, uniforms, blocks and outputs from these lists instead of trusting the
driver's reflection, which depends on how much the driver optimizes. It also tells the driver where the
attributes go, as `Link` has chosen. A block of uniforms that no shader uses is in the list, because
WebGL 2 wants a buffer for it, but the driver never gets to see it. The other way round, `gl_DrawID`
of `WEBGL_multi_draw` is a uniform of the layer's own. The core sets it before each draw, so no driver
needs to have that extension.

What the driver gets does the same as the page's shader, with three additions: an index that is not
constant is clamped, every variable starts with a value, and what the language leaves open in constant
expressions has been decided. Each name gets a prefix, so it cannot mean anything else to the driver.
The [roadmap](roadmap.md#m4-the-glsl-es-front-end) lists the other changes.

Inside, one step follows the other: preprocessor, parser, checker, pruner, writer. The pruner takes out
what can never happen, and what the rest names is active.

### JavaScript binding

```csharp
namespace Broiler.Graphics.WebGL.JSeal;

public sealed class WebGLBinding : IDisposable     // one for each realm
{
    // Before the first script of the page. Without a host, scripts get contexts only through Wrap.
    public static WebGLBinding Install(IJsRealm realm, IWebGLScriptHost? host = null);

    // canvas.getContext("webgl", options) or "webgl2": the same object every time, or null
    public JsValue GetContext(JsValue canvas, string type, JsValue options);

    public JsValue Wrap(WebGLContext context);     // for a context that the host has created itself
    public bool TryGetContext(JsValue value, out WebGLContext? context);
    public void Dispose();                         // when the page goes, before or after its realm
}
```

It defines the interface objects and constants, checks the receiver, and converts the arguments by the
rules of Web IDL. All rules of WebGL itself are in the core.

**The interfaces come from Khronos.** `src/generators/Broiler.Graphics.WebGL.JSeal.Generator` reads the
pinned definition of WebGL and its extensions, and writes names, constants, lengths, overloads and the
conversion of every argument. Each body is one call of the core, so the code does not compile if the
core lacks something. A test compares what scripts find with the definition and with Chromium.

**They cost nothing until somebody asks.** In place of each interface object, there is a getter on the
global object. The first look makes the interface and puts an ordinary property there. Until then,
`Object.getOwnPropertyDescriptor` shows the getter, and that is the only trace.

**The page cannot get in between.** It can replace `Float32Array`, `Object.defineProperty` or any other
function. What the binding needs of the engine it takes while it installs. It runs no script of its
own for that, because Broiler.JS would compile each one anew for every realm.

**It reads lists as Web IDL says**, with the iterator that the page has given them. Chromium reads
arrays by their indices, whatever the iterator.

### JavaScript host seam

The binding needs a few things that only a document knows:

```csharp
namespace Broiler.Graphics.WebGL.JSeal;

public interface IWebGLScriptHost
{
    // The context for a canvas, or the reason for a log why there is none. The page does not get to see it.
    bool TryCreateContext(JsValue canvas, WebGLContextAttributes attributes, bool isWebGL2,
        out WebGLContext? context, out string diagnostic);

    // Whether the canvas has a context of another kind, such as 2d. Then it never gets one of these.
    bool HasOtherContext(JsValue canvas);

    // The pixels of an image, a canvas or an ImageData, and whether they are origin-clean.
    bool TryGetImage(JsValue value, out WebGLImage? image);

    // Fires a WebGLContextEvent at the canvas. True if the page prevented the default.
    bool DispatchContextEvent(JsValue canvas, string type, string statusMessage);

    // A task of its own on the thread of the page. Any thread may call this.
    void QueueTask(Action task, TimeSpan delay);
}
```

`Broiler.HtmlBridge.WebGL` implements it for pages. A host without a DOM can implement it in a few
lines and give its scripts WebGL without a browser. `TestPage.cs`, which the tests use, is such a
host.

The object of a canvas has to live as long as the canvas is in the document. The binding knows the
canvas by this object, and with a new one the canvas would get a second context.

**When a context is lost**, the page gets `webglcontextlost`. If it prevents the default, the context
comes back: after `restoreContext` if the page gave it up itself, and otherwise as soon as there is
room for it. If the driver cannot give one yet, as after a reset of the graphics card, the binding
tries again after one second, then two, and so on up to a minute.

### Buffer views in JSeal

An optional interface with its own capability bit, as JSeal's roadmap asks of new contracts. Until
JSeal has it, the binding has a smaller one of its own, with one class behind it. That class has to
copy the whole buffer for each read:

```csharp
public interface IJsBufferViews                    // JsCapabilities.BufferViews = 1 << 12
{
    // An ArrayBuffer, SharedArrayBuffer, typed array or DataView, known by the engine's own type.
    // Reads no property and runs no page code.
    bool TryDescribe(JsValue value, out JsBufferRange range);

    JsBufferStatus CopyOut(JsValue value, long byteOffset, Span<byte> destination);
    JsBufferStatus CopyIn(JsValue value, long byteOffset, ReadOnlySpan<byte> source);
}

public readonly record struct JsBufferRange(JsBufferElement Element, long ByteLength,
    bool IsShared, bool IsResizable);
```

Offsets count from the start of the view. The cost depends on the range, not on the buffer behind it.
A detached buffer has no bytes. The binding needs to know about resizable buffers, because Web IDL
makes them a `TypeError` for every operation of WebGL.

### WebAssembly imports

1. Imports use the module name `env` and the C name. An import the layer does not have makes the
   module fail verification, not its first call.
2. Object names are the layer's own numbers, never the driver's. 0 means none.
3. A pointer range that leaves the module's memory traps, as the module's own load would. Every other
   mistake is a GL error that `glGetError` returns.
4. WebGL has no client-side arrays, no `glMapBufferRange` and no program binaries. The last two are
   not importable.
5. `glGetString` returns a pointer, so the string needs a place in the module's memory. The layer
   calls the module's exported `malloc`. Without one, the function returns 0 and records an error.

The profile needs a host function that can see the caller's memory. The core's channel carries 64-bit
integers only, so this has to be a seam of the profile, as JSD-0024 is for JavaScript:

```csharp
public ref struct WasmHostCall                     // proposed for the profile, with WA-6
{
    public ReadOnlySpan<ulong> Arguments { get; }  // bit patterns, floats included
    public Span<ulong> Results { get; }
    public Span<byte> Memory { get; }              // memory 0 of the caller; ends with this call
}
```

### Live surface

```csharp
namespace Broiler.Graphics.Rendering;

public interface ILiveSurface
{
    ulong Id { get; }
    int PixelWidth { get; }
    int PixelHeight { get; }
    long ContentVersion { get; }                   // moves when there is a new frame to show
    BSurfaceAlpha Alpha { get; }                   // Opaque, Premultiplied or Straight
    bool TryCopyFrame(int width, int height, Span<byte> rgba, int stride);
    BBitmap? TakePicture();                        // the frame of now, for somebody who wants only that
}

public interface IBroilerRenderer
{
    BImageHandle CreateImage(ILiveSurface surface);
    // and what it had before
}
```

Two kinds of surface exist: the drawing buffer of a WebGL context, and `BBitmapSurface` for
everything that is a bitmap, such as a 2D canvas or the frames of a video. While a script draws into
such a bitmap (`BeginEdit`, `EndEdit`), painters keep the picture that they have. Nobody waits, and
nobody sees half of a picture. A painter that comes for the first time has none to keep. If that
happens, as it does while a page loads on another thread, the surface copies each finished picture
before the next change, and everybody gets that in the meantime.

**A renderer fetches the frames itself.** `CreateImage(surface)` gives a handle like that of any other
image. Each time the renderer draws it, it looks whether `ContentVersion` has moved, and only then
copies. So one handle and one render list do for all frames, and a page that only changes its canvases
needs nothing but a repaint. An image has one size for life. If the surface gets another one, the last
frame stays until the host has made a new list. Whoever replaces a list makes the new one before the
old one goes. Then the last frame goes over to the new list, even if the page has begun to draw the
next one.

`BBitmap` stores straight alpha and counts rows from the top. WebGL's default is premultiplied alpha,
and GL counts rows from the bottom. The surface says which alpha it has, and `TryCopyFrame` always
answers top row first. A GPU version without the copy is part of
[milestone M10](roadmap.md#m10-gpu-presentation-and-platforms).

The painter may run on another thread than the script. While the script has the context,
`TryCopyFrame` answers `false`, and the painter keeps what it has. It says which size it expects,
because that can have changed since it asked. The other way round, a script waits for a painter, which
needs the context only for a moment.

Copying a frame counts as showing it. Unless the page wants to keep the drawing buffer, it is empty
when the page draws or reads the next time. What is on the screen stays there, as in Chromium, until
the page really draws: a page that only reads from its empty buffer makes the context keep a copy of
the last frame.

**Alpha and scale are those of Chromium.** A premultiplied colour can be brighter than its alpha
allows, and then it adds its light to the page. A detour through straight alpha would lose that, and
be wrong by up to half of the range. So the renderers keep premultiplied frames as they are. Only
the one for WebAssembly cannot, because a browser takes nothing but straight alpha there. A canvas that
is shown in another size is smoothed: every pixel is a mix of the four around it, also if the canvas
becomes much smaller. Images are different there, for they have smaller versions.

## One call, from both guests

**JavaScript:** `gl.bufferSubData(gl.ARRAY_BUFFER, 64, view)`

1. The engine calls the binding with the receiver and three arguments.
2. The binding looks the receiver up in its table of contexts. Anything else is a `TypeError`.
3. It converts all arguments in WebIDL order. This can run page code, so it comes before anyone looks
   at `view`.
4. `TryDescribe(view)` answers the length. A value that is no buffer is a `TypeError`.
5. The core opens a turn if none is open and checks the target, the bound buffer, and
   `offset + length` in 64 bits. If a check fails, it records the error and returns.
6. Only now are the bytes copied, into a pooled block, and passed to the driver.

No page code runs between steps 4 and 6, so the view cannot change in between. A call that fails
costs no copy.

**WebAssembly:** `glBufferSubData(GL_ARRAY_BUFFER, 64, size, pointer)`

1. The profile calls the host function with four integers and the caller's memory.
2. The layer slices `memory[pointer..pointer + size]`. If the range does not fit, the module traps.
3. The core makes the checks of step 5 above, in the same method.
4. The slice goes to the driver without a copy in between.

## Turns and threads

EGL and WGL let a context be current on one thread at a time. EGL refuses a second live thread with
`EGL_BAD_ACCESS`. The two engines use threads differently:

- Broiler.JS runs page script on the thread that also lays out and presents.
- The VM's JavaScript profile starts a new thread for every turn and waits for it to end.

A *turn* fits both. Whoever runs a script, callback or job opens it. The first GL call in it makes the
native context current. Later calls only compare a field. When the script is done, the turn releases
the context. A turn without GL calls costs 10 ns, so a host can open one for every task.

The alternative is what the presenters do now: make the context current and release it around every
operation. That took 675 ns here, several times the cost of a call from Broiler.JS.

Four rules follow:

1. **Whoever runs the script ends the turn**, after its promise jobs. HtmlBridge does it where its
   event loop already runs the checkpoint after each task. For the VM, JSeal has to report the end of a
   turn. Until it does, the binding opens a turn of its own for every call, which is slower but
   correct, and asks the host for a task to find out when the script is done. In C#, a call without a
   turn is an exception.
2. **One tracker per thread knows what is current.** The presenters for Linux and Android share it
   (`BCurrentContext`), or they would unbind a WebGL context without either side noticing. A test lets
   both draw in turns. Without the tracker, WebGL loses its picture at once.
3. **A thread that ends without releasing is a defect.** Mesa released the context by itself in the
   test. The design does not rely on that.
4. **On Windows, the hidden window that WGL needs belongs to the device.** Windows destroys a window
   when the thread that made it ends, and on the VM every turn has a thread of its own. So the window
   is created on a thread of the host, never during a turn.

Later, a thread of its own for GL, or a separate process, could stand behind the same core. Every
method that must wait for the driver's answer is therefore marked in the core from the beginning.

## Security

WebGL gives untrusted code access to the graphics driver. Each threat needs a place that stops it and
a test that shows it.

| Threat | Stopped by | Shown by |
| --- | --- | --- |
| Sizes that make the driver read or write past managed memory | Arithmetic in the core that is exact, also where the numbers of a page go beyond 64 bits; the driver's limits; spans and size-taking variants in Native | Unit tests at the limits, extreme numbers in every argument, random calls |
| Reading what another program left in GPU memory | Buffers are zeroed; textures and renderbuffers are cleared before first use. If the copy of a page's texels breaks off, the image goes | Reads of never-written objects of every kind and format, and after copies that break off, on a driver that hands out memory full of something |
| Vertices or array elements outside their bounds | The core checks every range that a draw names; a robust context covers vertices behind indices, and without one the core looks at the indices; the front end clamps array indices | Unit tests with and without a robust context; conformance suite, `attribs` and `rendering` |
| Using up all memory | A budget for each page and a limit for each context. What a vertex array or a framebuffer still needs counts, also after it was deleted | Unit tests that go over, for every kind of object, and that delete what is still needed |
| Shaders that stall the driver or end the process | Only checked and rewritten source reaches it, without the numbers that Mesa cannot take; limits on size, nesting, count and work ([D-4](#d-4-shaders-pass-a-front-end)) | Shader corpus, new random shaders every night |
| Objects of another context | The object table knows each object's context | Unit tests per object type |
| Commands that reach another context | An operation that looks for memory can destroy contexts that nobody uses any more. Afterwards it takes the thread back, or ends if its own context is lost | 12 operations that run out of memory while another context with an open query goes |
| Pixels of another origin | The host says whether an image is origin-clean; otherwise `SecurityError` | Cases with such an image; browser tests with a second origin (M6) |
| Draws that never end | Reset notification, which exists; a watch on GPU time, which does not (M11-2) | Hang tests on a software driver |
| A planted `opengl32.dll` or `libEGL.dll` | Windows' library comes from the system folder only, any other from an absolute folder that the application names | A test that puts decoys on the search path |
| Recognising users by their GPU | `RENDERER` and `VENDOR` name Broiler. `WEBGL_debug_renderer_info` exists only if the host wants pages to know the graphics card (`RevealsGraphicsCard`) | Unit tests of both |
| Measuring what others do with an exact clock | `EXT_disjoint_timer_query_webgl2` exists only for hosts that vouch for their scripts. Khronos wants exact times there, so the clock cannot be made coarse | Unit test of the list of extensions |

**What this does not cover.** The driver runs in the application's process. A driver bug that a
valid WebGL call can trigger is a bug in the application, and one is known, in the compiler behind
Mesa's software driver. Another one is out of reach now: this driver frees a query together with its
context, although its threads may still write into it. So the core ends every query before a context
goes. Browsers put the GPU into a separate process for this reason, and Broiler
has none. Until it does, the documentation has to say so wherever the feature is switched on.

## Measurements

Taken on 2026-12-30 in a 4-core Linux container with .NET 10.0.16, Mesa 25.2.8 (llvmpipe) and the
published Broiler packages: JSeal `preview.9`, VM `preview.6`, Graphics `preview.24`. Each number is
the best of several short runs on one machine, so read them as orders of magnitude. The probes are not
in the repository; roadmap task M0-2 adds them.

**Drivers**

| | Mesa, OpenGL ES 3.2 | Mesa, desktop OpenGL 4.5 | Chromium 159 |
| --- | --- | --- | --- |
| ES 3.0 commands found, same table | 246 of 246 | 246 of 246 | |
| Robust buffer access and reset notification | yes | yes | |
| Triangle drawn and read back | exact | exact | exact |
| `while` loop in a WebGL 1 shader (must fail) | compiled | compiled | rejected |
| `webgl_` prefix in a shader (must fail) | compiled | compiled | rejected |
| Draw reads past the index buffer (must fail) | no error | no error | `INVALID_OPERATION` |
| Draw reads vertices past their buffer (may fail or read zeros) | no error | no error | no error |

The desktop context has the core profile. On the ES context one call took 14.7 ns through a
marshalled delegate and 3.1 ns through a function pointer, and `glReadPixels` took 0.21 ms for
1280x720 and 0.53 ms for 1920x1080. The finished bindings take 3.1 ns too, checks included, and 16 ns
for a state query. Chromium ran headless on its software driver. It answered 200,000 random calls, each
followed by `getError`, in 18 seconds.

**Engines, through JSeal**

| | broiler-js | broiler-vm |
| --- | --- | --- |
| One round of a loop that adds a number | 27 ns | 256 ns |
| One round that calls a host function without arguments | 83 ns | 441 ns |
| … with 3 numbers | 130 ns | 589 ns |
| … with `null` and 4 numbers | 165 ns | 673 ns |
| 2,000 empty calls per frame | 20,000 frames, still running | ended after 1,189 frames |
| 1 MiB buffer reads | 256, still running | ended after 46 |
| 64 bytes from a 4 MiB buffer | 0.8 ms, 4 MiB allocated | 80 ms, 37 MiB allocated |
| 64 bytes from a 16 MiB buffer | 3.2 ms, 16 MiB allocated | ended |

On the VM the fuel allowance was at 50,000,000 of 50,000,000 each time, while 1,222 of 1,000,000 host
calls were used in the first case. A realm that has ended cannot be used again. The profile allows a
host to grant at most 2^40 fuel. At one unit per byte that is 37 minutes of 1920x1080 video uploads at
60 fps, so a larger allowance only moves the end.

**Contexts and presentation**

| | |
| --- | --- |
| Make current and release, per pair | 675 ns |
| Switch between two contexts | 376 ns |
| Make the current context current again | 131 ns |
| ES renders into a texture of the desktop GL context through `EGLImage` | exact |
| PNG encode, base64 and decode of one frame, 640x360 and 1280x720 | 131 and 483 ms |

**A frame on its way to the page**, 1280x720, measured on 2027-01-02 with four CPU cores and Mesa's
software driver. The drawing of the picture is not in it, nor is the painting of the window, which
takes another 3 to 6 ms:

| | |
| --- | --- |
| Before M6, in the browser: PNG, and the page serialized, parsed and laid out | 91 ms for a scene, 101 ms for coloured boxes, 235 ms for noise |
| A 2D canvas | 0.8 ms |
| WebGL, without smooth edges | 1.0 to 1.5 ms |
| … without alpha | 2.5 ms |
| … with smooth edges | 5.6 ms |
| A scene of Babylon.js, with its scripts and the painting | 25 ms |
| A scene of PixiJS, with its scripts and the painting | 18 ms |

**The layer as it is now**, measured on 2027-01-01 on a slower machine of the same kind, with warm
code. The short times differ from run to run, because .NET compiles the code anew:

| | broiler-js, in a turn of the host | broiler-js, without one | broiler-vm |
| --- | --- | --- | --- |
| `gl.drawArrays(4, 0, 0)` | 0.3 to 0.5 µs | 1.2 to 1.5 µs | 1.3 to 1.8 µs |
| `gl.uniform4f(null, 1, 0, 0, 1)` | 0.5 to 0.6 µs | 1.3 to 1.7 µs | 1.6 to 2.3 µs |
| `gl.uniformMatrix4fv` with a `Float32Array` | 2 µs | 4 µs | 7 to 15 µs |
| … with an array of 16 numbers | 4 µs | 3 µs | 7 to 12 µs |
| `gl.texSubImage2D` with 256x256 texels | 0.05 to 0.1 ms | | 5 to 6 ms |
| … with an image of that size | 0.2 to 0.35 ms | | 0.2 to 0.3 ms |
| Installing the binding in a realm | 0.15 ms | | 0.5 to 1 ms |
| The first look at `WebGLRenderingContext` | 3 ms | | 1 ms |

The binding before M5 took 120 to 140 ms to install on this machine, and 50 µs for every operation
with a buffer or a view. Most of that went into scripts of its own, which are gone.

The first two calls take 10 to 30 ns from C#, the driver included. Everything that takes a buffer
still goes through the interim buffer reader. It copies the whole buffer, so 64 bytes out of a large
one remain slow until U-3 replaces it. On the VM, fewer than 50 uploads of 1 MiB end the realm
(U-4).

**WebAssembly:** a module that imports `env.glClear` is refused with `InvalidArtifact` and
`UnknownFeature`. So are modules with an imported memory, bulk memory or sign extension. Modules
with a data segment, a function table, a start function, a mutable global or floats run and give the
right result.

## Sources

| Repository | Revision |
| --- | --- |
| Broiler.Graphics | `619d5bce9a` |
| Broiler | `38426041ac` |
| Broiler.Native | `837aec7919` |
| Broiler.VM | `99251d89c0` |
| Broiler.JSeal | `910e1b73a6` |
| Broiler.HtmlBridge | `3fabb77018` |
| Broiler.HTML | `b38c7df81b` |
| Broiler.Layout | `4619f2b19f` |
| Broiler.Browser | `b0f74e0afa` |
| Broiler.JS | `c8386149d2` |
| Broiler.Media | `8d8b3ba344` |
| [KhronosGroup/WebGL](https://github.com/KhronosGroup/WebGL) (specifications, extensions, conformance suite; MIT) | `2b9666b8a8` |
| [KhronosGroup/OpenGL-Registry](https://github.com/KhronosGroup/OpenGL-Registry) (`gl.xml`; Apache-2.0) | `6af574a140` |
| [`@webref/idl`](https://www.npmjs.com/package/@webref/idl) (interface definitions) | 3.88.3 |

- [WebGL 1.0](https://registry.khronos.org/webgl/specs/latest/1.0/) and
  [WebGL 2.0](https://registry.khronos.org/webgl/specs/latest/2.0/). Section numbers in the roadmap
  refer to these drafts.
- [Rules for claiming conformance](https://github.com/KhronosGroup/WebGL/blob/main/sdk/tests/CONFORMANCE_RULES.txt)
- Which WebGL version a library asks for was read in its npm package: `three` 0.188.0 (only `webgl2`
  since r163), `maplibre-gl` 6.23.1, `playcanvas` 2.25.0, `@luma.gl/webgl` 9.4.2, `@babylonjs/core`
  9.40.0 and `pixi.js` 8.24.0.
