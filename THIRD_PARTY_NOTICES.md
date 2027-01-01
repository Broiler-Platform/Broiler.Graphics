# Third-party notices

This file lists what the [WebGPU work](docs/roadmap.webgpu.md) takes from outside. It does not claim to be
complete for the rest of the repository.

## In the packages of the WebGPU work

None of these packages is published yet.

[`eng/webgpu/generate.mjs`](eng/webgpu/generate.mjs) writes the files whose names end in `.g.cs`.

### WebGPU and WGSL

The files in [`src/Broiler.Graphics.WebGpu`](src/Broiler.Graphics.WebGpu) are generated from the source of the WebGPU
specification: enums and flags, limits, features, what each texture format can do, and what a shader gets of each
vertex format.
[`Vocabulary.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/Vocabulary.g.cs),
[`Extensions.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/Extensions.g.cs),
[`Predeclared.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/Predeclared.g.cs),
[`BuiltInFunctions.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/Functions/BuiltInFunctions.g.cs),
[`BuiltInFunction.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/Ir/BuiltInFunction.g.cs),
[`BuiltInValues.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/BuiltInValues.g.cs) and
[`TriggeringRules.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/TriggeringRules.g.cs) are generated from the source of the
WGSL specification: the words and signs of the language, its extensions, the names that it declares itself, the
versions of its built-in functions, the values that shaders get and give, and the rules for diagnostics. The names
have been fitted to C#.

This software includes material derived from [WebGPU](https://www.w3.org/TR/webgpu/) and
[WebGPU Shading Language](https://www.w3.org/TR/WGSL/), as of revision `375fd0139868` of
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

### Unicode

[`NameCharacters.g.cs`](src/Broiler.Graphics.WebGpu.Wgsl/NameCharacters.g.cs) says which characters a name in WGSL can
have. It is generated from `DerivedCoreProperties-14.0.0.txt` of the Unicode Character Database, as it is in
[ICU](https://github.com/unicode-org/icu), the Unicode Consortium's own library, at `a56dde820dc3`.

The license that comes with it:

> COPYRIGHT AND PERMISSION NOTICE (ICU 58 and later)
>
> Copyright © 1991-2020 Unicode, Inc. All rights reserved.
> Distributed under the Terms of Use in https://www.unicode.org/copyright.html.
>
> Permission is hereby granted, free of charge, to any person obtaining a copy of the Unicode data files and any associated documentation (the "Data Files") or Unicode software and any associated documentation (the "Software") to deal in the Data Files or Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, and/or sell copies of the Data Files or Software, and to permit persons to whom the Data Files or Software are furnished to do so, provided that either
> (a) this copyright and permission notice appear with all copies of the Data Files or Software, or
> (b) this copyright and permission notice appear in associated Documentation.
>
> THE DATA FILES AND SOFTWARE ARE PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT OF THIRD PARTY RIGHTS.
> IN NO EVENT SHALL THE COPYRIGHT HOLDER OR HOLDERS INCLUDED IN THIS NOTICE BE LIABLE FOR ANY CLAIM, OR ANY SPECIAL INDIRECT OR CONSEQUENTIAL DAMAGES, OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THE DATA FILES OR SOFTWARE.
>
> Except as contained in this notice, the name of a copyright holder shall not be used in advertising or otherwise to promote the sale, use or other dealings in these Data Files or Software without prior written authorization of the copyright holder.

## Used to develop and test

None of the following is committed to this repository, and none of it is in any package.
[`eng/webgpu/fetch.mjs`](eng/webgpu/fetch.mjs) fetches it into a folder that git ignores, at the revisions
and with the hashes in [`eng/webgpu/pins.json`](eng/webgpu/pins.json).

| What | Whose | License | What it is used for |
|---|---|---|---|
| [WebGPU and WGSL specifications](https://github.com/gpuweb/gpuweb) at `375fd0139868` | The contributors to the W3C's GPU for the Web group | [W3C Software and Document License](https://www.w3.org/copyright/software-license-2023/) for the documents, BSD 3-Clause for the software | Interfaces and tables are generated from them, and the parser for WGSL is compared with their grammar and their examples |
| [WebGPU conformance test suite](https://github.com/gpuweb/cts) at `0042084b762e` | Copyright 2019 WebGPU CTS Contributors | BSD 3-Clause | Loaded on both script engines, and later run |
| One file of the [Unicode Character Database](https://www.unicode.org/ucd/) 14.0.0, from [ICU](https://github.com/unicode-org/icu) at `a56dde820dc3` | Copyright © 1991-2020 Unicode, Inc. | The one above | A table is generated from it |
| [`webgpu.h`](https://github.com/webgpu-native/webgpu-headers) at `a1dc77409bb2` | Copyright (c) 2019, "WebGPU native" developers | BSD 3-Clause | The interface that WebAssembly modules are to get |
| [TypeScript](https://github.com/microsoft/TypeScript) 5.2.2 | Copyright (c) Microsoft Corporation | Apache-2.0 | Turns the test suite into JavaScript |

The test suite brings [float16](https://github.com/petamoriken/float16) with it, Copyright (c) 2017-2024 Kenta
Moriuchi, under the MIT License.

Once something else that is generated from the specifications, or something from `webgpu.h`, is committed, its notice
is added here in the same change.
