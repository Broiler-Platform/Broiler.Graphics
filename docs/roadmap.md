# Broiler.Graphics roadmap

This document lists only unfinished work. Implemented codec, raster, Direct2D, Linux
preview, and browser-Canvas milestones are represented by the code and tests rather
than repeated as history here.

## Image codecs

### APNG inter-frame optimization

`EncodeAnimation` currently emits full-canvas `SOURCE`/`NONE` frames. Reduce encoded
size without changing decoded pixels:

1. compute the tight dirty rectangle between consecutive frames;
2. emit correct `fcTL` offsets and cropped `fdAT` payloads;
3. choose `SOURCE`/`OVER` and, where useful, `BACKGROUND`/`PREVIOUS`;
4. keep frame zero as the complete `IDAT` fallback; and
5. validate lossless round trips plus decoding with an independent implementation.

The optimized result must never be larger than the existing full-frame encoding for the
same input; otherwise the encoder must keep the current representation.

## Linux backends

The OpenGL CPU-present path, initial native replay, Vulkan device path, X11 preview, and
diagnostics exist. The remaining work is:

- implement Vulkan WSI/swapchain creation, resize, image upload, and presentation;
- add Vulkan-native command replay with an explicit CPU fallback;
- extend OpenGL-native replay beyond opaque rectangles and rectangular clips to the
  command families justified by measurements (images, text, rounded geometry,
  transforms, and translucent drawing);
- add a Wayland presentation path only after its ownership and input/text boundaries are
  explicit; and
- complete the hardware/software matrix on x64 and Arm64 with llvmpipe/lavapipe and
  representative Mesa drivers.

Exit gate:

- backend/CPU artifact comparisons stay within documented tolerances;
- unsupported commands always take a deterministic fallback;
- window resize and device-loss paths recover without stale resources;
- diagnostics identify the selected driver/device without leaking sensitive device
  paths; and
- the preview matrix records distro, display server, GPU/driver, architecture, and
  result.

Raw Linux keyboard and mouse handling is owned by Broiler.Input. This repository should
consume its neutral events at the demo/application boundary rather than duplicate evdev
policy.

## Browser WebAssembly backend

The direct Canvas 2D planner, browser replay module, CPU fallback, and headless
conformance tests are implemented. Production-support evidence is still open:

- run committed Chromium, Firefox, and WebKit browser tests, including AOT publish;
- compare CPU and Canvas artifacts with explicit text/antialias tolerances;
- measure frame time, input-to-present latency, memory, and a ten-minute soak on
  reference hardware;
- verify text measurement, caret, and selection geometry within one CSS pixel for the
  claimed font set; and
- document the intentionally ignored or reinterpreted render options and opaque-canvas
  limitation in public API guidance.

UI scheduling, input, clipboard, accessibility, and application-port work belong to
Broiler.UI and the browser host. Skia compatibility removal belongs to Broiler.HTML;
Broiler.Graphics has no Skia package to remove.

## WebGPU

[A plan](roadmap.webgpu.md) for a WebGPU implementation in this repository, in packages of its own, with its
tasks in [roadmap.webgpu.slices.md](roadmap.webgpu.slices.md). It is a proposal, and most of its decisions
are open. The first parts are built: the projects, the object model of the core, its command streams, the
contract for backends, tables of limits, features and texture formats, errors and the loss of a device,
buffers, textures, samplers, layouts and bind groups, pipelines, command encoders with their copies, passes
and render bundles, the queue, an adapter without a GPU for tests, and the way by which results reach the
application. There is also the front end of the shader compiler. It turns the source of a module into a
syntax tree, finds out what its names stand for, gives every value a type, calculates the constants, checks
the rules for statements and functions, lays out the memory, checks the entry points, finds calls to which
not all invocations of a shader may get, tells what a pipeline needs to know about a shader, and writes each
shader down in a form for backends, with guards against everything that can go wrong while it runs. With
that, the core checks pipelines against their shaders, and gives these to backends. So milestones M1 and M2
of the plan are complete. The backends for real GPUs are still to come.

Today's packages would change in two places:

- [WG-P11](roadmap.webgpu.slices.md#wg-p11): images in a render list whose pixels may change from one
  replay to the next; and
- [WG-P12](roadmap.webgpu.slices.md#wg-p12): canvas textures that Direct2D draws without copying them
  through CPU memory.

The Vulkan replay under [Linux backends](#linux-backends) and a renderer on the WebGPU core would do much
the same job, so it is worth choosing one before starting either.

## Release hardening

Before claiming a new preview revision:

- rerun managed codec fuzzing and malformed-input limits;
- run Windows native-backend lifecycle/device-loss tests;
- complete the Linux and browser matrices above; and
- update `HUMAN_REVIEW.md` for the exact revision and scope.
