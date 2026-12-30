# Third-party notices

This file lists what the [WebGPU work](docs/roadmap.webgpu.md) takes from outside. It does not claim to be
complete for the rest of the repository.

## In the packages of the WebGPU work

None of these packages is published yet.

The files in [`src/Broiler.Graphics.WebGpu`](src/Broiler.Graphics.WebGpu) whose names end in `.g.cs` are generated
from the source of the WebGPU specification, by [`eng/webgpu/generate.mjs`](eng/webgpu/generate.mjs): enums and flags,
limits, features, and what each texture format can do. Their names have been fitted to C#.

This software includes material derived from [WebGPU](https://www.w3.org/TR/webgpu/), as of revision `375fd0139868` of
<https://github.com/gpuweb/gpuweb>. Copyright © 2026 World Wide Web Consortium.
<https://www.w3.org/copyright/software-license-2023/>

The license, W3C Software and Document License:

> By obtaining and/or copying this work, you (the licensee) agree that you have read, understood, and will comply with the following terms and conditions.
>
> Permission to copy, modify, and distribute this work, with or without modification, for any purpose and without fee or royalty is hereby granted, provided that you include the following on ALL copies of the work or portions thereof, including modifications:
>
> The full text of this NOTICE in a location viewable to users of the redistributed or derivative work.
>
> Any pre-existing intellectual property disclaimers, notices, or terms and conditions. If none exist, the W3C software and document short notice should be included.
>
> Notice of any changes or modifications, through a copyright statement on the new code or document such as "This software or document includes material copied from or derived from [title and URI of the W3C document]. Copyright © [$year-of-document] World Wide Web Consortium. https://www.w3.org/copyright/software-license-2023/"
>
> THIS WORK IS PROVIDED "AS IS," AND COPYRIGHT HOLDERS MAKE NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO, WARRANTIES OF MERCHANTABILITY OR FITNESS FOR ANY PARTICULAR PURPOSE OR THAT THE USE OF THE SOFTWARE OR DOCUMENT WILL NOT INFRINGE ANY THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.
>
> COPYRIGHT HOLDERS WILL NOT BE LIABLE FOR ANY DIRECT, INDIRECT, SPECIAL OR CONSEQUENTIAL DAMAGES ARISING OUT OF ANY USE OF THE SOFTWARE OR DOCUMENT.
>
> The name and trademarks of copyright holders may NOT be used in advertising or publicity pertaining to the work without specific, written prior permission. Title to copyright in this work will at all times remain with copyright holders.

## Used to develop and test

None of the following is committed to this repository, and none of it is in any package.
[`eng/webgpu/fetch.mjs`](eng/webgpu/fetch.mjs) fetches it into a folder that git ignores, at the revisions
and with the hashes in [`eng/webgpu/pins.json`](eng/webgpu/pins.json).

| What | Whose | License | What it is used for |
|---|---|---|---|
| [WebGPU and WGSL specifications](https://github.com/gpuweb/gpuweb) at `375fd0139868` | The contributors to the W3C's GPU for the Web group | [W3C Software and Document License](https://www.w3.org/copyright/software-license-2023/) for the documents, BSD 3-Clause for the software | Interfaces and tables are generated from them |
| [WebGPU conformance test suite](https://github.com/gpuweb/cts) at `0042084b762e` | Copyright 2019 WebGPU CTS Contributors | BSD 3-Clause | Loaded on both script engines, and later run |
| [`webgpu.h`](https://github.com/webgpu-native/webgpu-headers) at `a1dc77409bb2` | Copyright (c) 2019, "WebGPU native" developers | BSD 3-Clause | The interface that WebAssembly modules are to get |
| [TypeScript](https://github.com/microsoft/TypeScript) 5.2.2 | Copyright (c) Microsoft Corporation | Apache-2.0 | Turns the test suite into JavaScript |

The test suite brings [float16](https://github.com/petamoriken/float16) with it, Copyright (c) 2017-2024 Kenta
Moriuchi, under the MIT License.

Once something else that is generated from the specifications, or something from `webgpu.h`, is committed, its notice
is added here in the same change.
