# WebGPU slices

The tasks of the [WebGPU roadmap](roadmap.webgpu.md), which has the design, the decisions and the
milestones. A card that has been started says so in a status line.

**Reading a card.** The line under a title gives the milestone, the size, the repository that owns the
change, and what has to be finished first. S is one pull request, M is two to four, and L is five to ten
and has to be split before it starts. Names such as I02 or WA-6 belong to the plans of the repository
named beside them.

**What every card includes without saying so:**

- tests for the change, among them one that fails when the rule it adds is broken;
- generated files are committed, and CI checks that generating them again changes nothing;
- a note in `THIRD_PARTY_NOTICES.md` in the same change, where outside material comes in;
- a status line in the card once work on it begins.

| Track | About | Cards |
|---|---|---|
| [C](#c-the-core) | Objects, validation, queues | 14 |
| [S](#s-wgsl) | The shader compiler's front end | 14 |
| [N](#n-native-bindings) | Broiler.Native | 6 |
| [V](#v-vulkan) | The Vulkan backend | 18 |
| [D](#d-direct3d-12) | The Direct3D 12 backend | 13 |
| [R](#r-the-software-adapter) | The software adapter | 7 |
| [J](#j-javascript) | JSeal and the JavaScript binding | 15 |
| [W](#w-webassembly) | WebAssembly modules | 8 |
| [P](#p-pages) | Canvas, HtmlBridge, the browser | 13 |
| [Q](#q-proof) | Conformance, safety, speed, release | 11 |

## C: the core

WG-C03 wrote down what the core promises to backends: in the comments of `IGpuBackendDevice`, of
`ICommandTarget` and of the plans. The cards after it keep these promises. The test backend watches those
that are about commands, and complains when one is broken.

<a id="wg-c01"></a>

### WG-C01: Empty projects and their guard

*M0 · S · Broiler.Graphics · needs nothing*

**Status:** Done on 2026-12-30, in `2be608e`.

- **Work:** Add the packages of the design to this repository as empty projects: to the solution, the test
  script and CI. Mark them as not packable, so that releases stay as they are. Add an architecture test that
  reads the project files, the resolved packages and the compiled assemblies.
- **Accept:** CI is green on `ubuntu-24.04` and `windows-latest`, and packing gives the seven packages it
  gives today. The test fails for each of these when it is planted: a package that is not Broiler's; a
  reference from the WebGPU core to a backend, an engine or `Broiler.Graphics`; a reference from one of the
  seven packages to a WebGPU package; JSeal or the VM in a package other than the two bindings; a WebGPU
  package that imports from or loads a native library itself, which is for Broiler.Native to do; unsafe code
  in a WebGPU project that is no backend. An empty host publishes with NativeAOT and runs.
- **Exclude:** Any WebGPU type.

<a id="wg-c02"></a>

### WG-C02: Objects, lifetimes and invalid objects

*M1 · M · Broiler.Graphics · needs WG-C01*

**Status:** Done on 2026-12-30.

- **Work:** Build `GpuInstance`, `GpuAdapter`, `GpuDevice` and `GpuQueue`, and the base that all device
  objects share: label, device, valid or invalid, destroyed or not. An invalid object can still be passed
  around. What is built from it is invalid too, and it never becomes valid again. A submission keeps what it
  uses until the GPU is done. A finalizer only leaves a note, which the device works off later. Buffers and
  textures count for the memory they hold, and when that has grown enough, the device asks for a collection.
- **Accept:** Shown with object kinds made for the test: what is built from an invalid object is invalid,
  and an object of another device is refused. An object destroyed while a submission uses it goes away after
  that submission, with a queue that the test advances by hand. A loop that drops 100,000 objects keeps the
  number alive bounded.

<a id="wg-c03"></a>

### WG-C03: Command streams and the backend contract

*M1 · M · Broiler.Graphics · needs WG-C02*

**Status:** Done on 2026-12-30.

- **Work:** Define the command stream: fixed-size records in pooled memory, a table of the objects they
  name, and for each render pass and each dispatch a list of what is used and how. Define what a backend
  offers: adapters, devices, creating and releasing each kind of resource, submitting streams for a serial
  number, and the last serial the GPU has finished. Write down what the core has already checked, so that no
  backend checks it again. Generate the enums and flags that the contract names from the pinned
  specification. If creating something fails for want of memory, the core has dropped objects collected,
  waits for them to go back, and tries once more before it reports an error.
- **Accept:** Tests compare streams through a text dump. Recording 10,000 commands allocates nothing once
  the pools are warm. A test backend can replay every kind of command. The contract names no platform type.

<a id="wg-c04"></a>

### WG-C04: Limits, features and formats

*M1 · M · Broiler.Graphics · needs WG-C02, WG-Q01*

**Status:** Done on 2026-12-30.

- **Work:** Generate three tables from the pinned specification, with the generator that WG-C03 began: the
  36 limits with their class and default, the 25 features with the features they require, and the texture
  formats with block size, sample types, uses and copy rules. Use them for adapters and for `requestDevice`.
- **Accept:** The tables agree with the suite's own `capability_info.ts` and `format_info.ts`, compared by
  the conformance program for every set of features that matters. Where they differ, the program has the
  reason. Asking for a limit beyond the adapter's fails, and asking for less than the default gives the
  default. An adapter that breaks one of the specification's guarantees is never offered, and the host's log
  says which one it breaks. Among them is support for either BC or both ETC2 and ASTC compression.

<a id="wg-c05"></a>

### WG-C05: Error scopes, uncaptured errors and losing the device

*M1 · S · Broiler.Graphics · needs WG-C02, WG-C14*

**Status:** Done on 2026-12-31.

- **Work:** Keep one stack of error scopes per device, with the three filters. What no scope takes goes to
  `uncapturederror`, and from there to the host's log, unless somebody handles it. Losing the device,
  through `destroy()` or through the backend, settles `lost` once, and then everything that waits for the
  GPU. Give the contract for backends a way to say that the GPU is lost, and the kinds of objects one way to
  be created that turns whatever goes wrong into an error.
- **Accept:** The innermost scope with the right filter gets the error. Popping an empty stack fails with
  `OperationError`. After a loss, creating objects reports nothing. A device that is only dropped never
  settles `lost`, and nobody keeps it by waiting for that. Things, devices and instances that end in any
  order leave nothing behind, and nobody waits forever.

<a id="wg-c06"></a>

### WG-C06: Buffers and their mapping states

*M1 · M · Broiler.Graphics · needs WG-C03, WG-C05*

**Status:** Done on 2026-12-31.

- **Work:** Implement the creation rules (a buffer that can be mapped for reading may otherwise only receive
  copies, one that can be mapped for writing may otherwise only be copied from) and the states of mapping,
  with `mapAsync`, `getMappedRange`, `mappedAtCreation`, `unmap` and `destroy` in each. Remember which bytes
  were ever written, so that the rest reads as zero. A mapped range is a copy in memory of .NET (decision
  7), so nothing goes wrong if an application uses it for too long. What is written into a buffer that the
  CPU cannot reach comes there through a second buffer and a copy.
- **Accept:** A table-driven test covers every call in every state. Offsets that are no multiple of 8, sizes
  that are no multiple of 4 and overlapping ranges are refused. `unmap`, `destroy` and the loss of the
  device each end a waiting map with `AbortError`, also if the call was wrong and its refusal is still on
  the way. Whatever is done with a buffer, it has the bytes that a simple model of the specification has.

<a id="wg-c07"></a>

### WG-C07: Textures, views and samplers

*M1 · M · Broiler.Graphics · needs WG-C03, WG-C04, WG-C05*

**Status:** Done on 2026-12-31. The calls that the suite's own tests make for this were also recorded and
played on the core, on devices with different features. Of 354,335 different ones, all but 42 come out as
the suite expects. Those 42 belong to `texture_compression_bc_sliced_3d` and
`texture_compression_astc_sliced_3d`. These expect an error on a device that was asked for the 3D feature
alone, but the specification gives such a device the feature for the formats as well.

- **Work:** Implement the rules for creating them on top of the format table: sizes against limits and block
  sizes, mip and sample counts, uses per format, view formats that differ only in sRGB, the defaults of a
  view, its swizzle, and what a sampler may combine. A format whose feature the device lacks makes the call
  throw, as if there were no such format. A view of a destroyed texture is valid, but no backend hears of
  it. Remember for each level and layer whether it was ever written, as WG-C06 does for bytes, and for depth
  and stencil apart.
- **Accept:** Each rule has a test that breaks only that rule. The defaults of a view match the
  specification for every dimension and kind of format.

<a id="wg-c08"></a>

### WG-C08: Layouts and bind groups

*M1 · M · Broiler.Graphics · needs WG-C06, WG-C07*

**Status:** Done on 2026-12-31. The calls that the suite's own tests make for this were played on the core
as well, 21,077 different ones, and all come out as the suite expects. In two places the text of the
specification lets something pass that the suite refuses: a read-only storage buffer with a dynamic offset
takes no slot there, and a pipeline layout may have an empty bind group layout of another device. The core
goes with the suite.

- **Work:** Bind group layouts, compared by content; pipeline layouts, including empty slots; bind groups
  with every kind of resource. Count the slots of each stage against the limits. An external texture counts
  as four sampled textures, one sampler and one uniform buffer. A backend gets it as one 2D texture, because
  there are no frames of videos yet, only the plain textures that such a binding takes as well. A group
  keeps hold of what is in it, so that none of that goes back while the GPU uses the group. Empty groups and
  those with something destroyed in them stay in the core, because no backend could use them.
- **Accept:** Two layouts with equal entries can stand in for each other. Every slot limit has a test at the
  limit and one above it.

<a id="wg-c09"></a>

### WG-C09: Pipelines checked against their shaders

*M2 · M · Broiler.Graphics · needs WG-C08, WG-S09*

**Status:** Done on 2027-01-01. The calls that the suite's own tests make for shader modules, layouts and
pipelines were played on the core, on devices with the features and limits that each test asks for. There
are 91,003 different ones, and all of them come out as the suite expects. Chromium was the second judge for
240,000 random pipelines, about half of them with a mistake. It lost its device over 2 of them, and its
verdict was a different one for 183. There, the core follows the text of the specification: a pipeline
without depth and stencil needs a color target that is not `null`, and with `"auto"`, a shader cannot read a
depth texture with a plain sampler, because the layout then lets this sampler filter. In two other places
the core goes with the suite and with Chromium, and not with the text: a binding has to be visible to the
stage that uses it, and a layout for depths does not fit a shader that reads floats. If something is wrong
with a module, the error of the device says no more than that, because the specification wants nothing of
the shader in there. The details are in the compilation info, and the host's log has the first of them. The
`Async` calls leave the work with the constants, and that of the backend, to other threads.

- **Work:** Shader modules, with what the compiler says about them. Compute and render pipelines: finding
  the entry point when its name is left out, constants, vertex layouts, the interface between the two
  stages, colour targets and blending, depth and stencil, multisampling. Layouts made with `"auto"` only fit
  the pipeline they came from. A format or a blend factor that takes a feature which the device lacks makes
  the call throw, as in WG-C07.
- **Accept:** Each rule has a test that breaks only that rule. A resource of the wrong kind, a binding that
  is too small and a target that does not match the shader's output name the shader variable in the message.
  Where the plain call makes an invalid pipeline, the `Async` one fails with `GPUPipelineError` and the
  right reason.

<a id="wg-c10"></a>

### WG-C10: Command encoders and copies

*M1 · L · Broiler.Graphics · needs WG-C03, WG-C06, WG-C07*

**Status:** Done on 2026-12-31. Programs that the suite's own tests give to an encoder were given to one of
the core as well, 294,151 different ones, and all of them end as the suite expects. In two places the suite
differs from the text of the specification, and the core goes with the suite. By the text, a copy of depth
or stencil takes all layers of a texture, while the suite copies some of them. And the text lets a copy ask
for the depth of a color format, which the suite refuses.

- **Work:** The states of an encoder (open, locked by a pass, ended), copies between buffers and textures,
  clearing, query sets and resolving them, and debug groups. Errors are collected and come out at
  `finish()`. The checks of a command allocate nothing, as M1 asks. Backends get the layout of texels in a
  buffer with nothing left out of it.
- **Accept:** Copy rules are tested at their edges: rows at multiples of 256 bytes, compressed blocks, depth
  and stencil parts, overlapping ranges. Using an encoder after `finish()`, or while a pass is open, gives
  the error the specification names.

<a id="wg-c11"></a>

### WG-C11: Passes, bundles and conflicting uses

*M2 · L · Broiler.Graphics · needs WG-C09, WG-C10, WG-C12*

**Status:** Done on 2027-01-01. Whole sessions of the suite's own tests were written down, from the first
buffer to the submission, and the core was asked the same: 38,580 different ones from the validation tests
and 75,361 from the operation tests, with 6,120,000 calls in all. Each error comes where the suite expects
it, and nowhere else. The test backend watched the promises to backends all the time: at each draw and
dispatch, everything is there that the pipeline needs, and nobody reads what nobody has written. Chromium
judged 9,500 more sessions, which were made up at random, with 810,000 calls. It differs from the core in
one point: two bindings that shaders can write to may share memory if no stage sees both of them. The
specification allows that, and Chromium does not.

In four places the suite differs from the text of the specification, and the core goes with the suite. A
dynamic offset has to leave room for all that the bind group has there, and not only for the least size in
the layout. In one pass, a part of a texture cannot be written through one binding, and both read and
written through another one. A pass that began while another one was open gives an error of its own when it
ends. And a query set for occlusion that was destroyed makes the submission wrong even if the pass asks no
query. Where the suite says nothing and Chromium differs, the core goes with the text: a color to clear with
has to be made of numbers that 32 bits can hold, and a bundle encoder for two samples is no error by itself,
but its bundles fit no pass.

Only whole mip levels are known to have something in them. So a slice of a 3D texture that a pass discards
is cleared right after the pass, if the others stay. In the core, a draw takes about a tenth of a
microsecond and a dispatch about half of one, and neither allocates anything.

- **Work:** Compute passes, render passes and render bundles: the calls that set state, the checks before
  each draw and dispatch, which include the size of a buffer if the layout leaves that open, and the rule
  against using a resource in two conflicting ways at once. For that rule each dispatch stands alone, while
  a render pass counts as a whole. What a pass uses and nobody has written is cleared before it begins, as
  WG-C12 does it for copies. Record state only when a draw or a dispatch needs it, in the order that
  backends are promised: the pipeline, and then what belongs to its layout. A query set without queries
  counts as none in a render pass, because no backend hears of it.
- **Accept:** Writing a buffer in one dispatch and reading it in the next is fine; doing both in one is an
  error. In a render pass it is an error even through a bind group that no draw used. Dynamic offsets are
  checked for alignment and range when they are set. The state after a bundle is the one the specification
  describes. A texture that one pass discards and the next one reads is cleared between the two.

<a id="wg-c12"></a>

### WG-C12: The queue

*M1 · M · Broiler.Graphics · needs WG-C10, WG-C13*

**Status:** Done on 2026-12-31. The suite's own tests of the queue, of mapping, of copies and of zeros in
new memory were run on a small GPU written in JavaScript, which copies and does nothing else. The same calls
were then made on the core with the null adapter, 739,919 different programs on three kinds of devices. All
of them give the same bytes and the same errors. The tests that need a shader or a pass are still to come.

- **Work:** `submit` with its checks: a command buffer that is used twice, or something that is destroyed,
  mapped, or about to be mapped, also in a bind group. If one of them fails, nothing runs. Clears, right
  before the first use of whatever was never written. `writeBuffer` and `writeTexture`, with the rules that
  copies have since WG-C10, but texels may begin at any byte and rows may have any length. The CPU writes
  their data into memory that the GPU copies from, and so it does with what a buffer gets that was mapped at
  creation. These copies are gathered. They go along with the next submission, and before that only if
  somebody waits for them, if there are very many, or after two seconds. `onSubmittedWorkDone`. Keep the two
  orders the specification promises: calls to `onSubmittedWorkDone` settle in the order they were made, and
  a map asked for before such a call settles before it. The GPU never writes into a buffer that is mapped
  for writing, because not every API has such memory. So the CPU clears it, before the GPU gets it for the
  first time.
- **Accept:** The C# samples for copying and mapping run on the null adapter. One test for each of the two
  orders, with work that finishes step by step. A submission that fails its checks runs nothing at all. A
  copy from a buffer or a texture that was never written gives zeros, and a dump shows one clear before it.
  Whatever an application does, its buffers and textures have what a simple model of the specification has.

<a id="wg-c13"></a>

### WG-C13: The null adapter

*M1 · S · Broiler.Graphics · needs WG-C03*

**Status:** Done on 2026-12-31.

- **Work:** A backend that creates every resource, carries out copies and clears of buffers and textures,
  and ignores draws and dispatches. It finishes work when it is told to, so that tests control time, or else
  at once. Its memory holds junk until it is written, like that of a GPU, so that a clear that is missing
  shows. It sees no more of the core than any other backend. For that, the contract says how large a block
  of each texture format is.
- **Accept:** A stream of copies gives the right bytes, and a texture of each format that can be copied both
  ways survives the trip from a buffer and back. Nothing finishes before the test says so. The backend lives
  in a project that is never published, and asking for a fallback adapter never returns it.

<a id="wg-c14"></a>

### WG-C14: Results go back through the host

*M1 · S · Broiler.Graphics · needs WG-C02*

**Status:** Done on 2026-12-30.

- **Work:** Define what a host implements: run this action on the page's thread, in order. Count outstanding
  results in two kinds, those that will come and those that may never come (`device.lost`), so that a host
  can tell whether to wait. While a result depends on the GPU, a thread waits for that. A finalizer that
  leaves a note has the host call back as well, and so does a timer after a submission, so that a page that
  has stopped using WebGPU gives back what it dropped. Bring an event loop for applications that have none.
- **Accept:** Results that are ready together arrive in one call. A host that is shutting down gets no more
  calls. With only results of the second kind outstanding, the number of expected ones is zero. Several
  instances can share a host. The thread is there only while it is needed, and nobody waits for a later
  submission than their own.

## S: WGSL

<a id="wg-s01"></a>

### WG-S01: Tokens

*M2 · S · Broiler.Graphics · needs WG-C01*

**Status:** Done on 2026-12-31. The suite's own tests have 217,074 different modules that are right. None of
them has a problem here, and their template lists are those that the specification's algorithm finds. In two
places, the tokenizer does not go by the letter. By that algorithm, no template list can have a `<=` in it
that follows a number or a bracket. The assumptions that it begins with say otherwise, and all browsers
accept it. And the suite writes the largest number of `f32` as JavaScript does, which is too much by a hair.
So a number is rounded to 64 bits before its size counts.

- **Work:** Turn source text into tokens: blankspace, nested comments, every form of number including
  hexadecimal floats, identifiers by Unicode's rules from a small generated table. Numbers get their values,
  and reserved words are an error. Find template lists before parsing, as the specification asks; without
  that step `f(a < b, c > (d))` has two readings. Positions count UTF-16 units, because the API reports them
  so.
- **Accept:** The specification's examples for literals and templates. Time grows in proportion to the
  length for hostile input, such as a megabyte of `<` or ten thousand nested comments. No input raises an
  exception.

<a id="wg-s02"></a>

### WG-S02: Parser

*M2 · M · Broiler.Graphics · needs WG-S01*

**Status:** Done on 2026-12-31. The parser takes what the grammar takes, and nothing else. The conformance
program checks that with 300,000 modules. It takes each rule of the grammar and breaks it in every way: a
part is missing, or there twice, or something else is in its place or beside it. There is one exception, on
purpose: by the letter, `a & b && c` is `a & b & (&c)`, which never has a type, so the message asks for
parentheses instead. All 132 examples of the specification parse. So do all modules in the suite's tests
that are meant to be right, although 14 of them ask for two extensions that the pinned specification does
not have. The specification has no limit for brackets and for long sums. Here, 128 expressions can be in
each other because of brackets or signs, and 512 in any way, as in Chrome.

- **Work:** Write a parser for the 124 rules of the grammar, with the directives `enable`, `requires` and
  `diagnostic`. In an expression, `--` is two signs, because the specification takes the longest token that
  fits in its place. The grammar takes any name for an attribute or an extension, so check these as well:
  whether there is one of that name, where it stands, and how many arguments it has. After an error, go on
  at the next declaration, so that one run reports more than one mistake. Stop at the nesting limits the
  specification sets.
- **Accept:** Every example in the specification parses, except where its text speaks of a syntax error.
  Source nested 10,000 deep gives an error and not a stack overflow.

<a id="wg-s03"></a>

### WG-S03: Names and declarations

*M2 · S · Broiler.Graphics · needs WG-S02*

**Status:** Done on 2027-01-01. The 270 names that WGSL declares itself are generated from the
specification, and the suite's tests use every one of them. No module in these tests that is meant to be
right has a name that is unknown, a name that is there twice, or a cycle. In one place, this does not go by
the letter. By the specification, the body of a `for` loop cannot declare the name of its loop variable
again. The compilers of Chrome, Firefox and Safari accept it, and a test of the suite needs it.

- **Work:** Scopes, shadowing, built-in names, declarations in any order, cycles between them, names that
  begin with two underscores, which are not allowed. Each name in the tree gets the declaration that it
  stands for, and the declarations of the module get an order in which none needs a later one.
- **Accept:** A test for each kind of cycle and each rule on declaring a name twice. The message names both
  places.

<a id="wg-s04"></a>

### WG-S04: Types, conversions and overloads

*M2 · L · Broiler.Graphics · needs WG-S03*

**Status:** Done on 2027-01-01. The table of built-in functions is generated from the specification
completely: 359 versions of the 151 functions, and of those that make scalars, vectors and matrices. The
tests write out every version with all combinations of types, and compare what the compiler chooses with the
words of the specification, taken literally. Of the 217,089 modules in the suite's validation tests that are
meant to be right, none has a problem with types. Of those that are meant to be wrong, 129,684 have one. The
others wait for the next cards.

- **Work:** All types, the abstract number types with their conversions, references and pointers, and the
  choice between overloads. Which types can be where: in an array or a structure, in each address space, and
  as the type of a parameter or a constant. Whether a name stands for the right kind of thing in its place: a
  value, a type or a function. What each statement needs, such as a place in memory that can be changed for
  an assignment. Whether a value is known early enough, for example when the module is created. Some names
  need an extension: `f16`, and numbers that end with `h`, need `enable f16;`, and the functions for
  subgroups need `enable subgroups;`. Built-in functions are a table, generated from the specification where
  its markup allows it and completed by hand elsewhere.
- **Accept:** Each overload of each built-in function has a call that is right and one that is wrong. The
  message for a wrong call lists the overloads that came closest.

<a id="wg-s05"></a>

### WG-S05: Constant evaluation

*M2 · L · Broiler.Graphics · needs WG-S04*

**Status:** Done on 2027-01-01. All signs are calculated, all 81 functions that the specification marks for
this, and everything that makes a value of a type. Each step of a formula has to fit into its type, and not
only the result, because browsers do it in this way. The suite says for 179,191 constant expressions what
their value can be, and all of them have such a value. None of the 217,089 modules in its validation tests
that are meant to be right has a problem with a value. Of those that are meant to be wrong, 167,458 have a
problem now. Chromium was a second judge, for 46,000 calculations with the numbers at the edges of each type
and for 700,000 random modules. What is left of the differences is explained: a remainder is exact here, a
name that is known only later keeps an expression from being constant, and limits for the size of arrays
belong to WG-S07. In two places, the suite and the browsers agree on something else than the specification,
and the compiler follows them: `f32(5000000000)` is right, and so is `ldexp(1e300, -5i)`.

- **Work:** Evaluate constant expressions with the precision of each type (64-bit for abstract floats,
  32-bit, 16-bit) and with the errors the specification asks for, such as a result that overflows or is not
  finite. Check what depends on a value: an index, the size of an array, the `offset` of a texture function,
  or a `const_assert`. Some values are wrong even if the others are known only later, such as a divisor that
  is zero.
- **Accept:** Tables for each operator and function at the edges of its range. Later, the
  constant-evaluation cases in `shader,execution,expression`.

<a id="wg-s06"></a>

### WG-S06: Rules for statements and functions

*M2 · M · Broiler.Graphics · needs WG-S05*

**Status:** Done on 2027-01-01. For each statement, the compiler knows where it can lead to, and later cards
need that as well. From it follows whether a loop can end and whether a function returns something on every
way. It also checks where the statements that jump can be, that a `switch` has one part for each number and
one `default`, that no `continue` leads past a declaration that the end of its loop needs, that a result is
used if it has to be, and that nothing calls an entry point. A function cannot get two pointers to the same
memory if it writes there, or a pointer to a variable that it also uses by its name. By the text of the
specification, this is so even for a second pointer that the function never uses. But the suite and the
browsers let it, and the compiler follows them. The suite also knows a language feature that lifts the whole
rule, `unrestricted_aliasing`. The specification does not have it at the pinned revision, and neither does
the compiler. None of the 213,644 modules in the suite's validation tests that are meant to be right has a
problem with these rules. Of those that are meant to be wrong, 178,820 have a problem now. The others belong
to later cards: 43,958 are about uniformity (WG-S08), and 4,077 about layouts, stages, entry points and
their attributes (WG-S07). Chromium was a second judge again, for 600,000 random modules. It refuses the
same ones, except for some with a wrong entry point, which are for WG-S07 as well.

- **Work:** Behaviour analysis (does every path return, can this loop end), where `break`, `continue` and
  `return` can be, `switch` and its `default`, `continuing`, `must_use`, and the check that two pointers do
  not reach the same memory.
- **Accept:** The specification's examples for behaviours, and a test for each rule.

<a id="wg-s07"></a>

### WG-S07: Memory layout and entry points

*M2 · M · Broiler.Graphics · needs WG-S05*

**Status:** Done on 2027-01-01. Every type has an alignment and a size, and every member of a structure its
place. The specification's examples lie in memory as their comments say, byte for byte. Uniform buffers have
no extra constraints: the specification lets an implementation lift them, as the language feature
`uniform_buffer_standard_layout`, and the compiler does that. The backends have to keep up with it (WG-V01,
WG-D04). No type can have more than 4,294,967,295 bytes, and outside of storage buffers no array more than
65,535 elements. The specification leaves such limits to the implementation, and these are the ones of
Chromium. The second one comes from HLSL, the shader language of Direct3D. A view has to fit into its buffer
also where a function gets the buffer without its size. From each entry point, the compiler follows all
calls, and finds functions, statements and variables that are not for its stage, and resources with the same
binding numbers. Which functions these are and which built-in values a stage has is generated from the
specification. What a pipeline decides has to wait for WG-S09. Of the modules in the suite's validation
tests that WG-S06 left for this card, two can still pass: they are wrong only on a device that lacks an
extension. Of the 213,644 modules that are meant to be right, 13 have a problem. Eight of these have no
position in a vertex shader, and the suite itself leaves them out. Five use an extension that only Chromium
has. Chromium was the second judge for 600,000 random modules, and the verdicts were the same, except for
one rule that the specification does not have: Chromium wants `@interpolate(flat)` for whole numbers also
where nothing is interpolated.

- **Work:** Alignment, sizes and offsets, with the extra constraints of uniform buffers. Whether a view of a
  buffer fits into it, and how large an array can be. Which variables and functions each shader stage can
  use. Entry points: inputs and outputs, built-in values, interpolation, workgroup size, binding numbers used
  twice. Attributes: which values they can have, which go together, and which need an extension.
- **Accept:** Layouts match the specification's worked examples byte for byte. A test for each rule.

<a id="wg-s08"></a>

### WG-S08: Uniformity

*M2 · M · Broiler.Graphics · needs WG-S06, WG-S07*

**Status:** Done on 2027-01-01. For each value in a function, the compiler finds out what it depends on, and
so whether all invocations have the same. This goes through variables, pointers, loops and calls. If a value
that can differ decides about the way to a barrier, a derivative or a subgroup operation, that is an error.
The message says where this value is and where the difference comes from. Filters turn such findings into
warnings or silence them, except for those about barriers. For this, problems have a severity now, and only
an error makes a module invalid. Which functions have such a rule, for whom their results are the same, and
which inputs are the same for all is generated from the specification. The five worked examples are judged
as it says. So are the modules in the suite's validation tests, except for the 15 that WG-S07 describes. The
time for the analysis grows with the size of a function. Modules of a million characters that are written to
be slow take less than a second. Chromium was the second judge for 400,000 random modules. About uniformity,
the verdicts were the same, except in three rare cases. By the specification, a loop has no second round if
each way through its body leaves it, and Chromium assumes that a `for` or a `while` always has one. It also
takes a pointer to read-only memory for changed if only some invocations give it to a function. And in
`x.a = f(&x)`, it does not see what `f` does to `x`, which the compiler here does.

- **Work:** The analysis that finds derivatives, barriers and subgroup operations in places where
  neighbouring invocations may have taken different paths, and the `diagnostic` filters that soften or
  silence such findings. A filter for a rule that nobody knows is worth a warning.
- **Accept:** The specification's five worked examples. The analysis stays proportional to the size of the
  function.

<a id="wg-s09"></a>

### WG-S09: Reflection and pipeline constants

*M2 · M · Broiler.Graphics · needs WG-S06, WG-S07*

**Status:** Done on 2027-01-01. A checked module has its entry points, and each of them tells what it needs
from a pipeline: buffers with their smallest sizes, textures and samplers, which samplers read which
textures, inputs and outputs, constants, and immediate data with the gaps in them. Functions can hand on
buffers, textures and samplers, and the compiler follows them. These are the first public types of the
package. When a pipeline sets constants, the entry point and all that it needs are checked once more, now
with their values. So each check that had to wait is the same code as for the constants of a module, and its
message names the constants that it comes from. The device decides how large workgroups and subgroups can
be, and how much memory they share. The suite's validation tests have 90,260 pipelines for this, and each
gets the verdict that it has to get. Chromium was the second judge again. From what 37,000 random entry
points tell, 354,000 pipelines were made: with exactly that, which has to work, and with one thing in it
changed, which nearly always has to fail. The verdict was the right one for each of them. For 96,000 random
modules with random constants, its verdict was the same, except for 19 in which it makes a mistake itself.
There are a few rules where the compiler follows the specification, and Chromium does not. If a pipeline
replaces the value of a constant, nobody calculates the one in the module. A whole number loses what is
behind its point before it has to fit. What is behind a `return` counts like all the rest. And if the left
side of `&&` or `||` decides, nothing on the right side is calculated, even if a part of it is known only
while the shader runs.

- **Work:** Report what the core needs to know about an entry point: its resources with their kinds and
  smallest sizes, which samplers meet which textures, inputs and outputs, workgroup size, constants. Apply
  the constants a pipeline supplies, and make the checks that had to wait for them. Among these are the
  sizes of workgroups and subgroups, the lengths of arrays in workgroup memory, and where views of buffers
  begin and end.
- **Accept:** A table of modules with the reflection expected of each. A constant that makes a workgroup too
  large fails when the pipeline is created, and the message names the constant.

<a id="wg-s10"></a>

### WG-S10: The intermediate form

*M2 · M · Broiler.Graphics · needs WG-S09*

**Status:** Done on 2027-01-01. A checked entry point becomes IR, with all that it uses and nothing else.
Each instruction does one thing, each value has a type, and what a pipeline sets is a number already. A
value comes from memory only with a load, and gets there only with a store or a built-in function. Blocks
are in each other, never more than 512 of them, and there are no jumps. No value comes out of a block: what
a branch decides is in a variable. An index that only the running shader knows is in one kind of
instruction, which makes a pointer to a part of some memory. So WG-S11 has one place to guard. If a constant
or another value gets such an index, it is put into memory first. An index that is known, but too large, is
no mistake if it comes from a `let`, and then the shader gets the last part. The entry point gets each of
its inputs by itself, and returns each of its outputs by itself. Backends find the IR as objects in the
plans of both pipelines, and whatever thread makes a pipeline also makes its IR. For 5,000 lines, that takes
a few hundredths of a second. The text form is there for people and for tests. In about 350 modules, one
rule each is broken by hand, and the verifier finds exactly that. It finds nothing wrong with what becomes
of the suite's own shaders. These are 208,000 entry points and functions, and each of them survives the trip
through text. To see whether the code also does what the source says, the tests have a small machine that
runs it one instruction after the other. The suite's execution tests for compute shaders pass there, as far
as they need no textures and no subgroups. These are 56,600 cases. Some 30,000 random programs gave the same
numbers on it as in Chromium on a GPU made of software, except where Chromium makes a mistake itself. In a
loop, it does not set a variable without an initial value back to zero in each round. And its optimizer gets
some signs wrong for vectors whose values it finds out, such as `==` for two vectors of zeros.

- **Work:** Design the IR: typed values, structured control flow, loads and stores that name their address
  space, and none of WGSL's shorthand left. Write the lowering, a verifier and a text form. The lowering
  begins with an entry point whose constants have their values already. Give it to backends: the plans of
  the two pipelines (WG-C03) have no shaders yet. An external texture is a 2D texture there, as it is to
  backends (WG-C08).
- **Accept:** The verifier accepts what the lowering makes of every valid test module, and refuses each of a
  set of modules broken by hand. A module survives the trip through text.

<a id="wg-s11"></a>

### WG-S11: Safety passes

*M4 · M · Broiler.Graphics · needs WG-S10*

**Status:** Done on 2027-01-02. Twelve things can go wrong while a shader runs, and a module says which of
them it still leaves open. Against each of the others there are guards in its code. An index that is too
large leads to the last part of what it is for, wherever that is in memory, and so does one below 0. This
works for every pointer, because a binding has room for at least one element and for each view. Whole
numbers that are divided by 0, large shifts, conversions, and the functions for a range of bits give what
WGSL says. A view begins where its type can begin, and ends inside of its buffer. The invocations of a
workgroup clear its memory together, so that no one of them has to do all of the work. What is known to fit
gets no guard.

Two things are not in the card below. `textureLoad` and `textureStore` can ask for a texel, a layer, a
sample or a mip level that is not there. Vulkan's `robustImageAccess` promises nothing about mip levels, so
a backend cannot leave all of this to the driver. And a loop that never ends can be more than a nuisance: a
compiler for GPUs may take it for granted that each loop ends, and then it can find other guards needless
and leave them out. Browsers guard against this too. So a loop ends after 2^64 rounds now. Nearly all loops
count to some number, which ends them in any case, and these stay as they are.

The core asks for all guards, unless a backend says what it handles itself. So a backend that says nothing
gets safe shaders. The text form has a line for it, such as `safe except for open arrays`.

The small machine in the tests stops now if something goes wrong against which the module promises a guard.
The suite's execution tests for compute shaders pass on it, as far as they need no textures and no
subgroups, and they give the same with guards and without. These are 56,800 cases. All 208,000 entry points
and functions of the suite's own shaders were given guards, and another check, which only looks at the code,
finds that none is missing. 5,800 random programs with guards gave the same numbers as in Chromium, except
for one, in which its optimizer makes the mistake that WG-S10 describes. Where WGSL leaves it open which
part of its memory a shader gets for an index that is too large, Chromium takes the last one as well.

- **Work:** Make every operation harmless before a shader writer sees it. Clamp indices that the backend
  does not guard itself: `IrAccess` is the only instruction with any that are not known. Give division by
  zero, large shifts and conversions from float to integer the results WGSL fixes. A view of a buffer begins
  at a multiple of what its type needs, and it has to end inside of the buffer. Set the memory of workgroups
  to zero. All other variables have a value from the beginning.
- **Accept:** For each pass, the text form of a module shows the bare operation before it and the guarded
  one after it. A backend can declare a pass unnecessary, and a dump shows that it was left out.

<a id="wg-s12"></a>

### WG-S12: Messages for shader authors

*M3 · S · Broiler.Graphics · needs WG-C09, WG-J09*

- **Work:** `getCompilationInfo()` for pages. The core has it since WG-C09, with type, line, position,
  offset and length as the specification counts them. Show the offending line of source to whoever develops
  the page: in the text of each message, and in the host's log. The error of the device stays without it,
  because the specification wants nothing of the shader in there.
- **Accept:** Positions are right after tabs, after Windows line ends and after characters that take two
  UTF-16 units.

<a id="wg-s13"></a>

### WG-S13: Hostile shaders

*M3 · S · Broiler.Graphics · needs WG-S10*

- **Work:** A fuzz target for the front end: the specification's examples as a start, changes that can be
  repeated from a number, and a ceiling on time and memory for one module.
- **Accept:** A CI run of fixed length finds no exception and no broken ceiling. Each past finding stays in
  the starting set.

<a id="wg-s14"></a>

### WG-S14: Optional features

*M11 · L · Broiler.Graphics · needs WG-S10, WG-V10*

- **Work:** One change per feature, through all layers: 16-bit floats, subgroups, clip distances, blending
  from two sources, `primitive-index`, the format tiers, texture swizzles. With subgroups, the adapter's
  info also has to tell their real sizes. The functions for subgroups can ask for an invocation that is not
  there, and this has to be harmless as well (WG-S11).
- **Accept:** Each is offered only where the backend can do it, refused when a page did not ask for it, and
  brings its part of the suite into the lists.

## N: native bindings

<a id="wg-n01"></a>

### WG-N01: A Vulkan package for every system

*M0 · S · Broiler.Native · needs nothing*

- **Work:** Write a decision record for a package `Broiler.Native.Vulkan` that finds the loader by system
  (`libvulkan.so.1`, `libvulkan.so` on Android, `vulkan-1.dll`). It stands beside the packages for single
  systems that record 0001 describes. Say what becomes of `LinuxVulkanNative`, which the renderer in
  Broiler.Graphics uses.
- **Accept:** The record is accepted, and the packing script expects one more package. Nothing changes for
  today's users.

<a id="wg-n02"></a>

### WG-N02: The loader and the function tables

*M4 · M · Broiler.Native · needs WG-N01, decision 8*

- **Work:** Load Vulkan without an exception where it is missing. Fetch its functions once, into three
  tables: before there is an instance, for an instance, for a device. Each entry is a function pointer, and
  an optional function that is missing says so.
- **Accept:** A machine without Vulkan reports "not available". The test output shows the cost of a call
  beside that of the delegate route (2 ns and 31 ns in the first probe). A NativeAOT build makes the call.

<a id="wg-n03"></a>

### WG-N03: The Vulkan 1.3 subset

*M4 · L · Broiler.Native · needs WG-N02*

- **Work:** Bind the functions the backend uses, an estimated 130, with their structures and constants. A small
  generator writes them from Khronos's registry at a pinned version, together with the assurance notes
  that Broiler.Native asks for.
- **Accept:** A test checks the size and the field offsets of every structure. The assurance check passes,
  with every note marked as not yet read by a person.
- **Exclude:** Anything the backend does not call.

<a id="wg-n04"></a>

### WG-N04: Direct3D 12 and DXGI

*M7 · L · Broiler.Native · needs decision 8*

- **Work:** Add to `Broiler.Native.Windows` the device, queue, command lists, heaps, descriptor heaps, root
  signatures, pipelines, fences, queries, the debug layer, and the DXGI calls that choose a graphics card.
  Methods are called through function pointers, by their position in the interface.
- **Accept:** Sizes and positions are tested. On the Windows CI machine WARP creates a device, runs an empty
  list and signals a fence. Methods that return a structure, such as `GetCPUDescriptorHandleForHeapStart`,
  have a test of their own: C++ returns it through a hidden pointer, and a binding that misses this reads
  garbage.

<a id="wg-n05"></a>

### WG-N05: Handles that two APIs share

*M10 · M · Broiler.Native · needs WG-N03, WG-N04*

- **Work:** Vulkan's external memory and semaphores as Windows handles and as Linux file descriptors. On the
  Direct3D 11 side, opening a shared texture and a shared fence.
- **Accept:** On Windows a texture filled through one API is read through the other, in both directions. On
  Linux the same with a file descriptor, where the driver offers it.

<a id="wg-n06"></a>

### WG-N06: Android

*M10 · S · Broiler.Native · needs WG-N03*

- **Work:** The loader's name on Android, the window surface, and `AHardwareBuffer`.
- **Accept:** On one real device a test lists the adapters.

## V: Vulkan

<a id="wg-v01"></a>

### WG-V01: Adapters and devices

*M4 · M · Broiler.Graphics · needs WG-N03, WG-C03, WG-C04, decision 4*

- **Work:** Turn each graphics card into an adapter with limits, features and kind. Require Vulkan 1.3 and
  what the backend relies on: robust buffer and image access, dynamic rendering, the newer barriers,
  timeline semaphores, the Vulkan memory model, cube arrays, independent blending, shading per sample,
  32-bit indices, storage writes from fragment shaders, and uniform buffers with the layout of storage
  buffers (WG-S07). Honour `powerPreference`. Keep the identity numbers that later tell whether two APIs use
  the same card. Have the architecture test read `Broiler.Native.Vulkan` too, and hold the libraries it
  loads to the list in the roadmap. Tell the core which risks of shaders (WG-S11) the device handles: arrays
  without a size only with `robustBufferAccess2`, because plain robust access can write to another place in
  the same buffer, and the suite does not accept that; texels, and mip levels only with
  `robustImageAccess2`; and the memory of workgroups, if the device can set it to zero.
- **Accept:** Mesa's driver yields an adapter with at least the default limits. A card that lacks something
  is skipped, and the log says what it lacked. Two devices from one card do not affect each other.

<a id="wg-v02"></a>

### WG-V02: Memory

*M4 · M · Broiler.Graphics · needs WG-V01*

- **Work:** Take memory from the driver in large blocks and hand out parts of them, with a block of its own
  for a large resource. Keep memory for the GPU, for uploads and for reading back apart.
- **Accept:** A stress test with random sizes ends with nothing allocated. Running out becomes
  `GPUOutOfMemoryError`, tried with a small ceiling. Ten thousand buffers stay below the driver's limit on
  the number of allocations.

<a id="wg-v03"></a>

### WG-V03: Submitting and finishing

*M4 · M · Broiler.Graphics · needs WG-V01, WG-C12, WG-C14*

- **Work:** Command pools that are used again once their work is done, and one timeline semaphore per queue
  as the serial number. The core has a thread that waits for it (WG-C14), so the page's thread and that one
  can wait at the same time.
- **Accept:** Ten thousand small submissions keep memory flat. If a page asks after each of them whether it
  is done, the answers come in order, and what the waiting thread costs is recorded. Closing a device with
  work under way ends without a complaint from the validation layers.

<a id="wg-v04"></a>

### WG-V04: SPIR-V for compute

*M4 · L · Broiler.Graphics · needs WG-S10, WG-S11*

- **Work:** Write SPIR-V from the IR: types with their layout, constants, arithmetic, loads and stores,
  structured control flow, functions, workgroup memory, atomics, barriers, and the built-in values of
  compute shaders. Functions can have pointers as parameters, also to a part of a variable or of a buffer.
  Where SPIR-V does not allow that, write the function once for each variable that it gets. And if a
  function takes a buffer without a size, one that has a size keeps it there. The guards of WG-S11 count on
  one thing: if the number in a `clamp` is no number at all, the result is one of the limits. SPIR-V has
  such a version. And look at what Vulkan says about the remainder of numbers below 0, and about a `clamp`
  whose limits are the wrong way round.
- **Accept:** `spirv-val` accepts the output for every test module. The writer has a text dump, so that its
  tests do not need that tool.

<a id="wg-v05"></a>

### WG-V05: Bindings

*M4 · M · Broiler.Graphics · needs WG-V01, WG-C08*

- **Work:** Descriptor layouts, pools and sets from WebGPU's layouts and groups. Binding numbers may go up
  to 999 with gaps; map them to dense ones. Dynamic offsets, and immediate data as push constants.
- **Accept:** The validation layers accept a group with every kind of buffer binding; textures and samplers
  follow in WG-V08. A layout that uses number 999 costs no more than one that uses number 1. Pools are used
  again.

<a id="wg-v06"></a>

### WG-V06: Compute passes and barriers

*M4 · M · Broiler.Graphics · needs WG-V04, WG-V05, WG-V07, WG-C11*

- **Work:** Compute pipelines, dispatches, and the barriers between them, taken from the lists in the
  stream. An indirect dispatch whose counts exceed the limit must do nothing, which takes a small check on
  the GPU first. The same holds if a shader asks for the number of its workgroup or its invocation, and
  there are more than 32 bits can count.
- **Accept:** Writing in one dispatch and reading in the next is right, and the validation layers report a
  barrier that a test leaves out on purpose. Indirect counts are tested below, at and above the limit.
  Shaders compute what constant evaluation computes for the same expression. The suite's `robust_access`,
  `zero_init` and `value_init` files join the M4 set.

<a id="wg-v07"></a>

### WG-V07: Copying and mapping buffers

*M4 · M · Broiler.Graphics · needs WG-V02, WG-V03, WG-C06*

- **Work:** `copyBufferToBuffer`, `clearBuffer`, `writeBuffer` and both kinds of mapping. The core says what
  has to be cleared (WG-C12), and this does it.
- **Accept:** The mapping files in `api,operation,buffers` join the M4 set. A buffer that was never written,
  or only in part, reads as zero where nothing was written.

<a id="wg-v08"></a>

### WG-V08: Textures

*M5 · L · Broiler.Graphics · needs WG-V02, WG-C07*

- **Work:** Images and views for every format in the core's table, samplers, and binding all of these. The
  layouts of an image over time. Clearing levels and layers when the stream says so.
- **Accept:** Images and views of every format are created and released without a complaint from the
  validation layers. The log of native commands shows one clear before the first use of a level that was
  never written, and none for one that was.

<a id="wg-v09"></a>

### WG-V09: SPIR-V for rendering

*M5 · L · Broiler.Graphics · needs WG-V04*

- **Work:** Vertex and fragment stages: inputs, outputs, interpolation, built-in values, `discard`, all
  texture functions, derivatives. WebGPU's y axis points up and Vulkan's points down; turn it in one place.
  Vulkan wants a point size written, which WebGPU does not have.
- **Accept:** `spirv-val` accepts the output for every test module with a vertex or a fragment stage. The
  text dump shows the turned y axis and the point size, each in one place.

<a id="wg-v10"></a>

### WG-V10: Render pipelines and passes

*M5 · L · Broiler.Graphics · needs WG-V05, WG-V09, WG-V11, WG-C11*

- **Work:** Pipelines with all their state. Passes through dynamic rendering, with load and store
  operations, depth and stencil, multisampling and resolving. Draws, plain and indexed.
- **Accept:** From `api,operation`, the parts `rendering`, `render_pass`, `render_pipeline`, `vertex_state`,
  `sampling`, `resource_init` and `texture_view` join the M5 set, and so do the texture functions in
  `shader,execution,expression`. The validation layers find no layout error in any of them.

<a id="wg-v11"></a>

### WG-V11: Copies with textures

*M5 · M · Broiler.Graphics · needs WG-V07, WG-V08, WG-C10*

- **Work:** Copies between buffers and textures and between textures, and `writeTexture`, for every format,
  compressed ones and the parts of depth-stencil formats included.
- **Accept:** A texture of each format that can be copied both ways survives the trip from a buffer and
  back. The copy files in `api,operation,command_buffer` join the M5 set, those that draw to check their
  result once WG-V10 is in.

<a id="wg-v12"></a>

### WG-V12: Queries

*M5 · S · Broiler.Graphics · needs WG-V10*

- **Work:** Occlusion and timestamp queries, and resolving them into buffers. The specification asks for
  timestamps to be made coarse, so that a page cannot use them as a fine clock.
- **Accept:** A query that was never written resolves to zero. No timestamp in a buffer is finer than 100 µs.

<a id="wg-v13"></a>

### WG-V13: Render bundles

*M5 · S · Broiler.Graphics · needs WG-V10*

- **Work:** A stream plays the commands of its bundles as part of the pass (WG-C03), so there is nothing to
  translate. Run the suite's tests on them, and fix what they find.
- **Accept:** The suite's tests on bundles and `api,operation,memory_sync` join the M5 set. A bundle used in
  two passes gives the same picture in both.
- **Exclude:** The driver's own form of bundles, until a measurement asks for it.

<a id="wg-v14"></a>

### WG-V14: Indirect draws that stay in bounds

*M5 · M · Broiler.Graphics · needs WG-V10*

- **Work:** An indirect draw takes its numbers from a buffer, so the core cannot check them. Make sure that
  it never reads outside the index and vertex buffers: by a guarantee of the driver where it gives one, by a
  small check on the GPU elsewhere. If the first instance is not 0, nothing may be drawn on a device without
  `indirect-first-instance`.
- **Accept:** The suite's `robust_access_vertex` file joins the M5 set. Numbers at the limits of 32 bits are
  harmless.

<a id="wg-v15"></a>

### WG-V15: The pipeline cache

*M6 · S · Broiler.Graphics · needs WG-V10*

- **Work:** Keep the driver's cache between runs, by card and driver version, bounded in size. Keep sites
  apart: with one cache for all, a site could tell from the time it takes what another site has compiled.
- **Accept:** A second start compiles faster, and the figure is recorded. A damaged file is ignored and
  replaced.

<a id="wg-v16"></a>

### WG-V16: Losing the device and leaving cleanly

*M5 · S · Broiler.Graphics · needs WG-V10*

- **Work:** Tell the core that the GPU is lost (WG-C05), wherever a call of the driver may say so, also on
  the thread that waits. Look for leftovers when the process ends.
- **Accept:** A test hook causes the loss at each stage of a frame. After 1,000 devices, no native object and
  no thread is left.

<a id="wg-v17"></a>

### WG-V17: Windows through the installed driver

*M5 · S · Broiler.Graphics · needs WG-V10, WG-Q04*

- **Work:** Run the backend on Windows with `vulkan-1.dll`.
- **Accept:** The M5 scenes run by hand on cards from at least two of NVIDIA, AMD and Intel, and the results
  are kept. A Windows machine without Vulkan reports no adapter, and nothing else happens.

<a id="wg-v18"></a>

### WG-V18: Android

*M10 · M · Broiler.Graphics · needs WG-N06, WG-V10*

- **Work:** Choose the oldest Vulkan worth supporting from the devices that matter, and add what is missing
  there. Phone GPUs draw in tiles, so load and store operations decide the speed.
- **Accept:** The M5 scenes run on one real device. An older device reports no adapter.

## D: Direct3D 12

<a id="wg-d01"></a>

### WG-D01: A trial for DXIL

*M7 · M · Broiler.Graphics · needs WG-N04, WG-S10*

- **Work:** Write the smallest compute shader as a DXIL container from C#: the LLVM 3.7 bitcode, the parts
  that describe it, and the hash. Newer runtimes accept a fixed value that skips the hash check and can be
  asked whether they do. For older ones, compute the hash, whose algorithm Microsoft has published.
- **Accept:** The shader from the roadmap's Appendix A, which doubles 1,024 numbers, gives the right result
  on WARP in CI, and the debug layer's own validator has no complaint. Decision 5 is confirmed or changed,
  with the reasons written down.

<a id="wg-d02"></a>

### WG-D02: Adapters, devices and the queue

*M7 · M · Broiler.Graphics · needs WG-N04, WG-C03, WG-C04, WG-C12*

- **Work:** Adapters with their limits and features, fences as serial numbers, command allocators that are
  used again, and the loss of the device, in which every fence shows the highest number there is. Tell the
  core which risks of shaders (WG-S11) Direct3D handles. Bounds of buffers and of textures are among them.
- **Accept:** The device tests of the Vulkan backend pass unchanged. WARP reports itself as a fallback
  adapter.

<a id="wg-d03"></a>

### WG-D03: The DXIL writer

*M7 · L · Broiler.Graphics · needs WG-D01*

- **Work:** A writer for bitcode and for the container, and a reader for tests. The frame of a module:
  types, metadata, resource tables, entry point.
- **Accept:** The reader gives back what the writer was given. A development check runs Microsoft's
  validator over all test output.

<a id="wg-d04"></a>

### WG-D04: DXIL for compute

*M7 · L · Broiler.Graphics · needs WG-D03, WG-S11*

- **Work:** Everything WG-V04 covers, as DXIL. Its control flow is made of jumps, so the IR's structured
  form is flattened here. Uniform buffers can have any layout (WG-S07), and Direct3D reads them in rows of
  16 bytes, so a load has to find its value in these. For a range of bits, Direct3D only looks at 5 bits of
  its length. So a range of all 32 bits needs a case of its own.
- **Accept:** The development check of WG-D03 accepts every compute module among the tests. The reader finds
  the resources and the workgroup size that reflection reports.

<a id="wg-d05"></a>

### WG-D05: DXIL for rendering

*M7 · L · Broiler.Graphics · needs WG-D04*

- **Work:** Vertex and fragment stages with their signature parts, texture functions, derivatives,
  `discard`.
- **Accept:** The same check accepts every test module with a vertex or a fragment stage. What one stage
  hands to the next has the same place in both signature parts.

<a id="wg-d06"></a>

### WG-D06: Root signatures and descriptor heaps

*M7 · M · Broiler.Graphics · needs WG-D02, WG-C08*

- **Work:** Bind groups as descriptor tables, dynamic offsets as root descriptors, immediate data as root
  constants, within the 64 values a root signature may hold. Share the two heaps that shaders can see. The
  one for samplers holds only 2,048.
- **Accept:** The largest layout that the default limits allow fits. Ten thousand bind groups with a few
  different samplers do not fill the sampler heap.

<a id="wg-d07"></a>

### WG-D07: Resources, states and clearing

*M7 · L · Broiler.Graphics · needs WG-D02, WG-C06, WG-C07*

- **Work:** Buffers and textures in shared heaps, mapping, the states they move through, views, and clearing
  when the stream says so.
- **Accept:** Buffers and textures of every kind are created, mapped, cleared and released without a
  complaint from the debug layer. Its log shows one clear before the first use of what was never written.

<a id="wg-d08"></a>

### WG-D08: Copies and their alignment

*M7 · M · Broiler.Graphics · needs WG-D07, WG-C10*

- **Work:** Direct3D 12 wants rows at multiples of 256 bytes, as WebGPU does, and the start of each texture's
  data at a multiple of 512, which WebGPU does not ask for. Split a copy, or take a detour through a
  temporary buffer.
- **Accept:** The mapping files in `api,operation,buffers` and the copy files in
  `api,operation,command_buffer` run on WARP, those that draw once WG-D10 is in. Offsets are tried at every
  multiple of the block size.

<a id="wg-d09"></a>

### WG-D09: Compute passes

*M7 · M · Broiler.Graphics · needs WG-D04, WG-D06, WG-D08, WG-C11*

- **Work:** Compute pipelines, dispatches, the changes of state between them, and the check on the counts of
  an indirect dispatch, as in WG-V06.
- **Accept:** The parts of `shader,execution` that need no texture and no render stage run on WARP, with a
  list of failures of their own. Results equal the Vulkan backend's for exact operations.

<a id="wg-d10"></a>

### WG-D10: Render pipelines and passes

*M7 · L · Broiler.Graphics · needs WG-D05, WG-D09*

- **Work:** All pipeline state. Render passes with load and store operations, depth and stencil,
  multisampling and resolving. Draws, plain and indexed.
- **Accept:** From `api,operation`, the parts `render_pass`, `render_pipeline`, `sampling`, `resource_init`
  and `texture_view` run on WARP. The debug layer reports no state error.

<a id="wg-d11"></a>

### WG-D11: The small differences

*M7 · S · Broiler.Graphics · needs WG-D10*

- **Work:** In WGSL `vertex_index` and `instance_index` include the start value of the draw. In Direct3D
  they do not, so pass it along. Handle the other mismatches in the same place: the index value that
  restarts a strip, sample positions, depth bias.
- **Accept:** `api,operation,vertex_state` and `api,operation,rendering` run on WARP.

<a id="wg-d12"></a>

### WG-D12: Queries, bundles and indirect draws

*M7 · M · Broiler.Graphics · needs WG-D10, WG-D11*

- **Work:** What WG-V12, WG-V13 and WG-V14 do for Vulkan: queries and resolving them, bundles played inside
  the pass that executes them, and indirect draws that stay in bounds.
- **Accept:** All of `api,operation` and `shader,execution` runs on WARP, with every failure listed.

<a id="wg-d13"></a>

### WG-D13: WARP in CI, and real cards

*M7 · S · Broiler.Graphics · needs WG-D12, WG-Q03, WG-Q04*

- **Work:** A CI lane on `windows-latest` that runs all of it with the debug layer, in shards. The M5 scenes
  on real cards by hand.
- **Accept:** The scenes match the Vulkan pictures within the tolerance of WG-Q04. A planted state error
  fails the lane.

## R: the software adapter

<a id="wg-r01"></a>

### WG-R01: Running shaders on the CPU

*M9 · L · Broiler.Graphics · needs WG-S10, WG-S11, WG-C03*

- **Work:** Turn the IR into a compact program and run it for several invocations at once. Fragments run in
  blocks of two by two, so that derivatives have neighbours to compare. No code is generated at run time.
  The tests of WG-S10 have a machine that runs the IR one instruction after the other. It is slow, but it
  shows what each of them has to do. A loop can go on for longer than anybody wants to wait, in spite of its
  guard. So the program looks from time to time whether its device has ended.
- **Accept:** Exact operations give the same bits as constant evaluation, for every expression that it
  knows. Derivatives of simple functions come out as worked out by hand.

<a id="wg-r02"></a>

### WG-R02: Compute

*M9 · M · Broiler.Graphics · needs WG-R01, WG-C11*

- **Work:** Workgroups, barriers as points where all invocations of a group wait for each other, atomics,
  indirect dispatch.
- **Accept:** The simulation from M4 gives the numbers it gives on Vulkan. The parts of `shader,execution`
  that need no texture and no render stage run with a list of failures of their own.

<a id="wg-r03"></a>

### WG-R03: Textures and sampling

*M9 · L · Broiler.Graphics · needs WG-R01, WG-C07, WG-C10*

- **Work:** Every core format, copies in every direction, filtering, choice of mip level, cubes, comparison,
  gather. Decode BC, because an adapter must offer either BC or both of the other two families.
- **Accept:** A texture of each format that can be copied both ways survives the trip from a buffer and
  back. Sampling agrees with values worked out by hand for each filter, address mode and comparison.

<a id="wg-r04"></a>

### WG-R04: Rasterizing

*M9 · L · Broiler.Graphics · needs WG-R01*

- **Work:** Points, lines and triangles, clipping, the rule for shared edges, interpolation with
  perspective, viewport and scissor.
- **Accept:** Two triangles that share an edge cover each pixel once, at any position. Coverage equals that
  of Mesa's driver for the sample scenes.

<a id="wg-r05"></a>

### WG-R05: Depth, stencil, blending and multisampling

*M9 · M · Broiler.Graphics · needs WG-R03, WG-R04*

- **Work:** Everything after the fragment shader, with four samples per pixel and resolving. Queries and
  bundles.
- **Accept:** All of `api,operation` and the rest of `shader,execution` run with a list of failures of their
  own.

<a id="wg-r06"></a>

### WG-R06: The same pixels everywhere

*M9 · M · Broiler.Graphics · needs WG-R02, WG-R05*

- **Work:** Take out what depends on the machine: math functions whose results differ between systems,
  vector instructions that round differently, the order in which threads finish.
- **Accept:** Identical bytes for every scene on Windows and Linux, with and without vector instructions,
  on one thread and on many.

<a id="wg-r07"></a>

### WG-R07: Speed

*M9 · M · Broiler.Graphics · needs WG-R06*

- **Work:** Vector instructions, and bands of the picture on several threads, as this repository's rasterizer
  does it.
- **Accept:** The bytes do not change. The time per scene before and after is recorded, and the floor for
  later changes is set from it.

## J: JavaScript

<a id="wg-j01"></a>

### WG-J01: JSeal uses the VM's own buffers and promises

*M3 · S · Broiler.JSeal · needs nothing*

- **Work:** Finish JSeal's slices I02, I04 and I08. The VM package they waited for is out and pinned, while
  JSeal still copies through typed arrays and joined strings.
- **Accept:** Those slices' own criteria. Creating and reading 1 MiB costs about what it costs on Broiler.JS,
  against 149 ms and 92 ms measured today.

<a id="wg-j02"></a>

### WG-J02: Views, parts of buffers, and detaching

*M3 · M · Broiler.JSeal, Broiler.JS · needs WG-J01*

- **Work:** An optional interface in JSeal, behind a capability bit of its own. It recognises an
  `ArrayBuffer`, a typed array or a `DataView` by what it is, and not by properties a page can replace. It
  copies a part to or from a span, and detaches a buffer. The VM can detach already; Broiler.JS needs a
  public way to.
- **Accept:** Shared tests on both providers, with a page that replaced `buffer`, `byteLength` and
  `Symbol.species`. A typed array reports its element size, because `writeBuffer` counts in elements.
  Reading 64 bytes of a 100 MiB buffer copies 64 bytes.
- **Exclude:** Sharing storage with an engine (decision 7).

<a id="wg-j03"></a>

### WG-J03: Symbols as property keys

*M3 · S · Broiler.JSeal · needs nothing*

- **Work:** Let a host read and define properties under well-known symbols, `Symbol.iterator` and
  `Symbol.toStringTag` first. Web IDL uses the first to tell a list from a dictionary, and `GPUExtent3D` may
  be either. Interfaces carry their name under the second.
- **Accept:** Shared tests on both providers. The host scripts that HtmlBridge uses for this today keep
  working.

<a id="wg-j04"></a>

### WG-J04: Budgets that a host can set

*M3 · S · Broiler.JSeal, Broiler.VM · needs nothing*

- **Work:** Let the host choose a realm's budgets when it creates one. The VM provider takes the profile's
  defaults and offers nothing else. Settle with the VM's owner what should happen to a page that runs for
  hours, because the hard maxima are finite as well. Say in JSeal's contract how a host learns that a realm
  has ended. Today calls just fail from then on, some of them with an exception of the VM's own.
- **Accept:** A realm with raised budgets survives 10 million empty host calls and 1 GiB of copies. The
  defaults stay as they are. The open question has an entry in the VM's plan.

<a id="wg-j05"></a>

### WG-J05: Buffers a page cannot take away

*M11 · M · Broiler.JS, Broiler.VM, Broiler.JSeal · needs WG-J02*

- **Work:** Add ECMAScript's detach key to both engines: a buffer that has one can only be detached by
  someone who knows the key. Offer it through JSeal for mapped ranges.
- **Accept:** On both engines `transfer()`, `structuredClone` with a transfer list and `postMessage` throw
  `TypeError` for a mapped range, and `unmap()` still detaches it.

<a id="wg-j06"></a>

### WG-J06: The IDL and its generator

*M3 · M · Broiler.Graphics · needs WG-Q01, decision 6*

- **Work:** Take the IDL out of the pinned specification. The generator that WG-C03 began, which writes the
  enums of the core, turns it into C#: the names of enum values, dictionaries, constants and the table of
  members. What a member does stays written by hand.
- **Accept:** A test compares every interface with the IDL: 75 operations and 82 attributes, none missing
  and none extra.

<a id="wg-j07"></a>

### WG-J07: Converting arguments

*M3 · M · Broiler.Graphics · needs WG-J06*

- **Work:** Web IDL's conversions: integers with `[EnforceRange]` and `[Clamp]`, floats that must be finite,
  enums, optional and nullable members, dictionaries read in the prescribed order, lists from anything that
  can be iterated, records, and unions of a list and a dictionary.
- **Accept:** Tables of values for each type, among them values whose conversion runs the page's code. If a
  getter throws, the call ends with that error and nothing has been created.

<a id="wg-j08"></a>

### WG-J08: Interfaces

*M3 · M · Broiler.Graphics · needs WG-J07*

- **Work:** The 36 interfaces with their prototypes, in the way HtmlBridge builds its own: constructors that
  refuse, names, inheritance, members on the prototype, and the same object for the same question. State
  sits in a weak table keyed by the object's identity. Raise every error with JSeal's `Error`: an exception
  of .NET inside a member can be caught by the script on Broiler.JS, and on the VM it goes past every
  `catch`. A page can give a render pass a texture where the core takes only a view. The binding makes that
  view.
- **Accept:** A test reads every interface back from script and finds its members on the prototype, with the
  names, lengths and flags that Web IDL prescribes. A method called on the wrong object throws `TypeError`.

<a id="wg-j09"></a>

### WG-J09: Promises

*M3 · S · Broiler.Graphics · needs WG-J08, WG-C14*

- **Work:** The nine members that give a promise, settled on the page's thread through the host. On the VM,
  every call into the realm from outside costs a turn of its own. So the binding brings a host that wraps
  the one of the application, and runs each action of the core inside a single such call.
- **Accept:** The two orders of WG-C12 hold as script sees them. A hundred promises that settle together
  take one turn on the VM. After a realm is closed, nothing settles and nothing throws.

<a id="wg-j10"></a>

### WG-J10: Mapped ranges

*M3 · M · Broiler.Graphics · needs WG-J14, WG-C06*

- **Work:** `getMappedRange` as a copy, written back and detached at `unmap()`, and only detached at
  `destroy()` of the buffer or of its device, or when the range was mapped for reading. If the page detached
  the range itself, that part of the buffer stays as it was.
- **Accept:** The suite's mapping tests that need no GPU. After `unmap()` the length is zero on both engines.
  The first version works through `Clone` with a transfer list, so it does not wait for WG-J02.

<a id="wg-j11"></a>

### WG-J11: Drawing without garbage

*M5 · M · Broiler.Graphics · needs WG-J08, WG-V10*

- **Work:** Measure what a frame of calls costs and take out the binding's share: a short path for the calls
  a frame makes most (`setPipeline`, `setBindGroup`, `setVertexBuffer`, `draw`, `dispatchWorkgroups`) and
  for small lists such as a colour or a size.
- **Accept:** For those five calls the binding allocates nothing on either engine. Figures before and after
  are kept with WG-Q07.

<a id="wg-j12"></a>

### WG-J12: Errors and events, with and without a DOM

*M3 · M · Broiler.Graphics · needs WG-J08, WG-C05*

- **Work:** `GPUError` with its three kinds, `GPUPipelineError`, `GPUUncapturedErrorEvent`, and `GPUDevice`
  as an event target. On a page they build on the realm's own `Event`, `EventTarget` and `DOMException`,
  which the binding takes from the realm when it is installed. A host without a DOM gets small versions from
  the binding.
- **Accept:** `instanceof` holds along every chain in both kinds of host. `preventDefault()` on an uncaptured
  error keeps it out of the host's log.

<a id="wg-j13"></a>

### WG-J13: When script lets go

*M3 · S · Broiler.Graphics · needs WG-J08, WG-C02*

- **Work:** Tie the life of a device object to its JavaScript object, so that neither keeps the other for
  longer than needed.
- **Accept:** On each engine, a loop that creates and drops 10,000 textures ends with a bounded number alive.
  A texture that only a bind group still refers to stays usable.

<a id="wg-j14"></a>

### WG-J14: The suite's host

*M3 · M · Broiler.Graphics · needs WG-J09, WG-J12, WG-C13, WG-Q01*

- **Work:** Extend the console program of WG-Q01, which only loads the suite so far. Give it `navigator.gpu`
  and timers that work. Let it run the tests named on its command line, on a chosen engine and adapter, and
  write the results as JSON.
- **Accept:** Both engines find the same tests for the same query. Shards cover every test exactly once. The
  program needs no DOM and none of JSeal's module support.

<a id="wg-j15"></a>

### WG-J15: A host for scripts

*M4 · S · Broiler.Graphics · needs WG-J14, WG-V06*

- **Work:** A sample program that runs a script file with `navigator.gpu`, on either engine and a chosen
  adapter.
- **Accept:** The compute sample prints the same numbers on both engines. The program publishes with
  NativeAOT where the engine allows it.

## W: WebAssembly

<a id="wg-w01"></a>

### WG-W01: What WebGPU asks of WA-6

*M0 · S · Broiler.VM · needs nothing*

- **Work:** Write the requirements into the WebAssembly profile's plan while WA-6 is open: imports with up to
  seven numeric parameters and one result, access to the calling instance's memory during a call for
  reading and writing, a charge for the bytes copied, and what holds after the memory has grown. Point to
  the JavaScript profile's decision JSD-0024 as the pattern.
- **Accept:** The plan has an entry for each requirement: taken, changed, or refused with a reason.

<a id="wg-w02"></a>

### WG-W02: A surface for WebAssembly instances

*M8 · L · Broiler.VM · needs WA-6, WG-W01*

- **Work:** The channel itself. A host that registered the capability gets, for the length of a call, a view
  of the instance's memory and a way to charge its budget.
- **Accept:** A view used after the call, or after the memory has grown, is refused. An address outside the
  memory is an error for the module and never for the host.

<a id="wg-w03"></a>

### WG-W03: The import module and its handles

*M8 · M · Broiler.Graphics · needs WG-W02, WG-C12*

- **Work:** Offer the functions of `webgpu.h` as imports. Objects are 32-bit handles that carry a generation,
  so that an old one is noticed. `AddRef` and `Release` count.
- **Accept:** Each of the header's 202 functions has an import with the right signature or is listed as left
  out; those that take structures do their work once WG-W04 is in. An old, foreign or invented handle gives
  the module an error.

<a id="wg-w04"></a>

### WG-W04: C structures in linear memory

*M8 · M · Broiler.Graphics · needs WG-W03*

- **Work:** Read and write the header's 90 structures and 54 enums as C lays them out for 32-bit WebAssembly.
  Generate this from the header's own machine-readable description. Cover chained structures, both forms of
  string, and arrays with a count.
- **Accept:** Sizes and offsets equal what a C compiler reports for the same header. Every read is checked
  against the end of the memory. A chain that loops back ends with an error.

<a id="wg-w05"></a>

### WG-W05: Results without calling into the module

*M8 · M · Broiler.Graphics · needs WG-W03, WG-C14*

- **Work:** Each asynchronous import answers with a number. The module asks for finished numbers through one
  import, or waits for one through another. A C file that is compiled into the module keeps the program's
  callbacks and gives `wgpuInstanceProcessEvents` and `wgpuInstanceWaitAny` their standard meaning.
- **Accept:** An unchanged program that uses callbacks runs. A callback only ever runs inside one of those
  two calls, and the guide says so.

<a id="wg-w06"></a>

### WG-W06: Mapped memory in a module

*M8 · S · Broiler.Graphics · needs WG-W04, WG-W05*

- **Work:** `wgpuBufferReadMappedRange` and `wgpuBufferWriteMappedRange` copy between a buffer and the
  module's memory. `wgpuBufferGetMappedRange` returns an address, so the C file provides memory for it and
  copies around it.
- **Accept:** All three give the same bytes. Growing the memory between mapping and unmapping changes
  nothing.

<a id="wg-w07"></a>

### WG-W07: Sample modules

*M8 · M · Broiler.Graphics · needs WG-W05, WG-W06, WG-V10*

- **Work:** The simulation of M4 and one scene of M5, in C. Commit the source, the module and the exact
  compiler command, so that CI runs the modules without a C compiler.
- **Accept:** The results equal those of the JavaScript versions on the same adapter. A host that offers no
  WebGPU refuses the module at verification.

<a id="wg-w08"></a>

### WG-W08: Hostile modules

*M8 · S · Broiler.Graphics · needs WG-W04, WG-W05*

- **Work:** A fuzz target that makes up handles, addresses, counts and chains.
- **Accept:** A CI run of fixed length finds no exception in the host and no access outside the module's
  memory.

## P: pages

<a id="wg-p01"></a>

### WG-P01: Canvas pixels by reference

*M6, can start now · M · Broiler.HtmlBridge, Broiler.HTML · needs nothing*

- **Work:** HtmlBridge writes a short name for the canvas's pixels into its render projection, where a PNG
  data URL is now, and offers a lookup from name to pixels. The image loader of Broiler.HTML resolves such a
  name through its host. The attribute and Broiler.Layout's image box stay as they are. A document that is
  saved to a file still gets the picture itself.
- **Accept:** A drawn 2D canvas looks as it did, in the window and in a capture. Showing a page encodes no
  PNG. A page that writes such a name itself does not get at a canvas of another document.

<a id="wg-p02"></a>

### WG-P02: The time in animation frames

*M6, can start now · S · Broiler.HtmlBridge · needs nothing*

- **Work:** Pass the time of the frame to `requestAnimationFrame` callbacks, the same for all callbacks of
  one frame. `BrowserEventLoop.DrainStep` always passes 0.
- **Accept:** The value is on the clock of `performance.now()`, rises from frame to frame, and follows the
  virtual clock in a capture.

<a id="wg-p03"></a>

### WG-P03: Repainting without rebuilding

*M6, can start now · M · Broiler.HtmlBridge, Broiler.Browser · needs WG-P01*

- **Work:** Tell "a canvas has new pixels" apart from "the document changed". For the first, the window
  repaints the canvas and skips serialising, comparing, parsing and laying out.
- **Accept:** Counters for those four stay at zero while only a canvas changes. A change to the document in
  the same step still takes the whole route.

<a id="wg-p04"></a>

### WG-P04: The canvas context

*M6 · M · Broiler.Graphics · needs WG-C07, WG-C12*

- **Work:** The canvas context in the core, without a page: configuring, the current texture, a change of
  size, the two alpha modes, and the end of a frame, after which the frame's texture is gone.
- **Accept:** Tests in C#: one texture per frame, however often it is asked for; drawing into the last
  frame's texture is an error; a canvas that was never configured is transparent black.

<a id="wg-p05"></a>

### WG-P05: Reading the frame back

*M6 · M · Broiler.Graphics · needs WG-P04, WG-V11*

- **Work:** Copy each finished frame to memory the CPU can read, with several buffers taking turns so that
  nobody waits. Convert to what the painter expects in one pass, and offer the newest frame to whoever shows
  the canvas.
- **Accept:** The right picture for each canvas format and alpha mode. Frames that follow each other never
  wait for the GPU. A caller that asks to wait gets the newest frame.

<a id="wg-p06"></a>

### WG-P06: A place for what the host brings

*M6, can start now · M · Broiler.HtmlBridge · needs WG-P01*

- **Work:** One more member of `DomBridgeSessionOptions`, beside those for layout, network and cookies.
  Through it a host adds members to `navigator` and a kind of canvas context. HtmlBridge hands over the
  realm, whether the page is a secure context, the canvas with its size, and the end of each frame, after
  the animation callbacks. It also hands over the page's event loop: a way to post a task from any thread,
  and one to say that results are sure to come. It asks back for the current picture, and tells the host
  when the page is left. HtmlBridge names no WebGPU type and references no WebGPU package.
- **Accept:** Shown with a kind of context made up for the test: a capture of a page that draws once after
  an `await` shows the drawing, a result that may never come does not keep the page busy, and a canvas keeps
  the kind of context it was first given. Without the new member nothing changes.

<a id="wg-p07"></a>

### WG-P07: WebGPU in the browser

*M6 · M · Broiler.Browser · needs WG-P03, WG-P06, WG-Q11, decision 10*

- **Work:** Put the JSeal binding and a backend into the place that WG-P06 made. `BrowserApp.BridgeOptions`
  is the one spot for it, because the window and the command line both use it. Add a switch, off unless
  asked for, and the choice of adapter. Run the suite's `web_platform` part in a page.
- **Accept:** The spinning cube animates in the window, and a capture shows it. With the switch off, and on
  pages that are no secure context, `'gpu' in navigator` is false and no GPU library is loaded. A page that
  asked for `device.lost` still counts as finished. Leaving a page releases its devices. The analysis report
  of a page names the adapter it used.

<a id="wg-p08"></a>

### WG-P08: A GPU canvas as a picture

*M6 · S · Broiler.HtmlBridge · needs WG-P07*

- **Work:** `drawImage` from a canvas of the host's kind into a 2D one, and `toDataURL`, both through the
  picture that WG-P06 asks for.
- **Accept:** Within a frame they give what has been drawn so far, and after it what was last shown. In the
  browser, the matching files of `web_platform,canvas` join the M6 set.

<a id="wg-p09"></a>

### WG-P09: Pictures as textures

*M6 · M · Broiler.Graphics, Broiler.HtmlBridge · needs WG-P07, WG-V11*

- **Work:** `copyExternalImageToTexture` from images, from canvases of either kind and from `ImageData`,
  with alpha, flipping and colours as specified. HtmlBridge hands out the pixels behind such an object and
  refuses those of another site that did not permit it. The copy and the conversion happen here.
- **Accept:** In the browser, `web_platform,copyToTexture` for those sources joins the M6 set. Sources that
  HtmlBridge does not have (`ImageBitmap`, `OffscreenCanvas`, `VideoFrame`) are listed as missing.

<a id="wg-p10"></a>

### WG-P10: Workers

*M11 · M · Broiler.HtmlBridge · needs WG-P07*

- **Work:** The place that WG-P06 made, in workers too, so that each worker can have devices of its own.
- **Accept:** In the browser, `web_platform,worker` runs. A worker that ends releases its devices. Two
  threads with a device each on one graphics card run without a complaint from the validation layers.
- **Exclude:** `OffscreenCanvas`, which HtmlBridge does not have.

<a id="wg-p11"></a>

### WG-P11: Images that change

*M10 · M · Broiler.Graphics · needs WG-P05*

- **Work:** An image in a render list whose pixels may differ from one replay to the next, with a version
  number. A renderer uploads only when the number has moved. A source may also offer a shared texture, which
  a renderer may take or ignore.
- **Accept:** Every backend draws it. A frame without a change uploads nothing. Images as they are today
  behave as before.

<a id="wg-p12"></a>

### WG-P12: Shared textures on Windows

*M10 · L · Broiler.Graphics · needs WG-P11, WG-N05, WG-D10*

- **Work:** Let Direct2D draw the canvas's texture itself. Open it in the window's Direct3D 11 device, let
  the GPU wait for the right fence value, and keep two or three textures taking turns. This works only when
  both sides use the same graphics card; otherwise the frame is read back.
- **Accept:** A counter shows that no pixels went through CPU memory. Each way back is forced in a test: two
  cards, a missing extension, a device lost on either side.

<a id="wg-p13"></a>

### WG-P13: Android pages

*M10 · M · Broiler.Browser · needs WG-V18, WG-P07*

- **Work:** The browser's Android application with the Vulkan backend. Android draws pages on the CPU, so
  frames are read back there.
- **Accept:** The spinning cube runs on one real device, and goes on after the application was sent to the
  background and brought back.

## Q: proof

<a id="wg-q01"></a>

### WG-Q01: Pins and notices

*M0 · S · Broiler.Graphics · needs WG-C01, decision 12*

**Status:** Done on 2026-12-30. GitHub runs the workflow for the first time with the pull request that
brings it.

- **Work:** One file with the pinned revisions and their hashes. Scripts that fetch them into a folder git
  ignores, check the hashes, and turn the suite into JavaScript with the TypeScript compiler alone, in the
  version that the suite names itself. The load check from the roadmap's Appendix A, on both engines, in a
  workflow of its own, so that other work in this repository does not wait for it. An entry for each in
  `THIRD_PARTY_NOTICES.md`; this repository does not have that file yet, and once it does, the packaging
  puts it into every package.
- **Accept:** A fresh clone gets to "700 files, 3,301 tests" with two commands. A changed file fails its
  hash. A pull request that changes nothing the workflow depends on does not start it.
  `Directory.Packages.props` is something it depends on, because the versions of the engines are in it.

<a id="wg-q02"></a>

### WG-Q02: Vulkan in CI

*M4 · S · Broiler.Graphics · needs WG-V01, WG-Q01*

- **Work:** A lane in the workflow of WG-Q01, on `ubuntu-24.04` with the packages `mesa-vulkan-drivers`,
  `spirv-tools` and `vulkan-validationlayers`. A variable `BROILER_REQUIRE_VULKAN=1` turns a skipped test
  into a failed one, as `BROILER_REQUIRE_OPENGL=1` does for the OpenGL tests.
- **Accept:** The lane fails without a driver. It also fails for a planted call that the validation layers
  object to and for a planted shader that `spirv-val` refuses.

<a id="wg-q03"></a>

### WG-Q03: Lists of failures, and floors

*M3 · S · Broiler.Graphics · needs WG-J14*

- **Work:** One list for each pair of adapter and engine, with a reason for every entry, and a tool that
  compares a run with the list and with the floor.
- **Accept:** Each of these fails the check: a new failure, a listed test that now passes, an entry without
  a reason.

<a id="wg-q04"></a>

### WG-Q04: Reference pictures

*M5 · M · Broiler.Graphics · needs WG-V10*

- **Work:** The sample scenes, their pictures from Mesa's driver, and a comparison with a stated tolerance.
- **Accept:** A vertex that moved and a wrong blend factor each fail. Each picture names the driver version
  it came from.

<a id="wg-q05"></a>

### WG-Q05: What a page may use up

*M6 · M · Broiler.Graphics · needs WG-P07*

- **Work:** Write the threat model along the specification's own chapters on security and privacy: undefined
  behaviour, uninitialised memory, bounds, driver bugs, timing, denial of service, telling users apart. The
  specification lets a page tell at most 32 kinds of machine apart by limits and features, so round what
  adapters report. Cap each page's GPU memory, devices and pipelines being compiled, and what it can fill of
  the host's memory without the script engine noticing, such as error scopes. A shader that never ends makes
  the system reset the graphics card; the page then loses its device, and after a few losses it gets no new
  adapter.
- **Accept:** Every danger has an answer or is written down as accepted. Each cap has a test. A page that
  loses three devices gets `null` from `requestAdapter()`.

<a id="wg-q06"></a>

### WG-Q06: Fuzzing every door

*M11 · M · Broiler.Graphics · needs WG-S13, WG-J07, WG-V16*

- **Work:** Beside WGSL (WG-S13) and WebAssembly (WG-W08), make up sequences of API calls from the IDL and
  run them from script, on the null adapter and on Mesa's driver with the validation layers.
- **Accept:** A nightly run of fixed length. Every finding becomes a test.

<a id="wg-q07"></a>

### WG-Q07: Budgets for time and memory

*M6 · S · Broiler.Graphics · needs WG-P07, WG-J11*

- **Work:** Turn the probes of the roadmap's Appendix A into benchmarks whose results are kept. Set budgets
  from the first honest run: the cost of a call, of 1,000 draws, of a canvas frame, and the memory of an idle
  device. A proposal to start from: 5 ms of the window's thread for one canvas frame at 1280×720, against the
  94 ms that the PNG alone costs today.
- **Accept:** A change that breaks a budget is visible in its pull request.

<a id="wg-q08"></a>

### WG-Q08: Real machines

*M11 · M · Broiler.Graphics · needs WG-V17, WG-D13*

- **Work:** A table of system, vendor, driver and what was run, and a script that produces an entry.
- **Accept:** At least one entry for each vendor on Windows and on Linux, and one Android device if M10 is
  done.

<a id="wg-q09"></a>

### WG-Q09: Support table, guides and review

*M11 · S · Broiler.Graphics · needs WG-Q05, WG-Q08*

- **Work:** What is supported where and what is missing. A guide for hosts and one for page authors. The
  record of a person's review for the revision that ships.
- **Accept:** Every claim links to the run behind it.

<a id="wg-q10"></a>

### WG-Q10: Moving the pins

*M11, repeated · S · Broiler.Graphics · needs WG-Q03*

- **Work:** Raise the specification, the suite and the header together in `eng/webgpu/pins.json`, and
  TypeScript if the suite names another version by then, generate again, and give every new failure a
  reason.
- **Accept:** One pull request that shows which interfaces, limits, features and tests changed. The old and
  the new floor stand side by side.

<a id="wg-q11"></a>

### WG-Q11: The first packages

*M6 · M · Broiler.Graphics · needs WG-P05, WG-V10, WG-J09, WG-J12, decision 13*

- **Work:** Publish the core, the compiler and the Vulkan backend with this repository's next release, and
  the JSeal binding after it, in a second release group. Broiler.JS had such a group for its shared
  libraries, with a solution filter, a version stream and tags of its own: see `publish-shared.yml` there
  before commit `9719c17`. Settle how the binding names the version of the core it was built against. Bring
  the packing guide and the README's package table up to date, enter the second workflow in the platform's
  list of publishers (`eng/nuget-publishers.json` in Broiler), and have `HUMAN_REVIEW.md` name these
  packages as not reviewed.
- **Accept:** A project outside this repository restores the four packages from NuGet.org alone and draws a
  triangle. A project that references only `Broiler.Graphics` restores exactly what it restored before. The
  other WebGPU packages follow when their milestones are done.
