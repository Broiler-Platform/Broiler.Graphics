# Third-party notices

This file lists what the [WebGPU work](docs/roadmap.webgpu.md) takes from outside. It does not claim to be
complete for the rest of the repository.

## Used to develop and test

None of the following is committed to this repository, and none of it is in any package.
[`eng/webgpu/fetch.mjs`](eng/webgpu/fetch.mjs) fetches it into a folder that git ignores, at the revisions
and with the hashes in [`eng/webgpu/pins.json`](eng/webgpu/pins.json).

| What | Whose | License | What it is used for |
|---|---|---|---|
| [WebGPU and WGSL specifications](https://github.com/gpuweb/gpuweb) at `375fd0139868` | The contributors to the W3C's GPU for the Web group | [W3C Software and Document License](https://www.w3.org/copyright/software-license-2023/) for the documents, BSD 3-Clause for the software | Interfaces and tables are to be generated from them |
| [WebGPU conformance test suite](https://github.com/gpuweb/cts) at `0042084b762e` | Copyright 2019 WebGPU CTS Contributors | BSD 3-Clause | Loaded on both script engines, and later run |
| [`webgpu.h`](https://github.com/webgpu-native/webgpu-headers) at `a1dc77409bb2` | Copyright (c) 2019, "WebGPU native" developers | BSD 3-Clause | The interface that WebAssembly modules are to get |
| [TypeScript](https://github.com/microsoft/TypeScript) 5.2.2 | Copyright (c) Microsoft Corporation | Apache-2.0 | Turns the test suite into JavaScript |

The test suite brings [float16](https://github.com/petamoriken/float16) with it, Copyright (c) 2017-2024 Kenta
Moriuchi, under the MIT License.

Once something that is generated from the specifications or from `webgpu.h` is committed, its notice is added
here in the same change.
