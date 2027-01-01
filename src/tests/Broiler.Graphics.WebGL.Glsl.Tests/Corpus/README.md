# Recorded shaders

The tests compare the shader front end with Chromium on what is in this folder.

| File | Contents |
| --- | --- |
| `shaders.jsonl.br` | 9,963 different shaders that 540 pages of the Khronos WebGL conformance suite compile, with Chromium's verdict and message for each |
| `programs.jsonl.br` | 6,380 programs that these pages link from those shaders, with Chromium's verdict and the attributes and uniforms that it reports |
| `corner-cases.json` | 904 small shaders written for questions that the specification leaves open, with Chromium's answers |
| `links.json` | 353 pairs of small shaders, written for questions about linking, with Chromium's answers |
| `snippets.json` | About 2,800 pieces of shaders, one rule at a time, sorted into those that Chromium accepts and those that it refuses |
| `tables.json` | Which types every operator, constructor and built-in function takes and gives, and what about 1,300 constant expressions come to |

## Where the front end decides differently

Chromium is the reference, except where the specification clearly says something else. These are all the
differences:

| Shader | Front end | Chromium | Reason |
| --- | --- | --- | --- |
| Two underscores in a row in a name | accepts | refuses | WebGL 1.0, 6.44 |
| `#extension` after the code that needs it | accepts | refuses | It counts for the whole shader (WebGL 1.0, 6.35) |
| `lights[1].cells[i]` for a uniform of a vertex shader | accepts | refuses | Such a uniform can take any index (GLSL ES 1.00, Appendix A, 5) |
| `list[(i, -1)]` with the counter `i` of a loop | accepts | refuses | Only a constant expression is refused as a negative index, and this is none (GLSL ES 1.00, 4.1.9 and 5.10) |
| Writing to `(a, b)` or `(true ? a : b)` | refuses | accepts | Only a variable or a part of one can be written to (GLSL ES 1.00, 5.8) |
| Writing to `v.xx[1]` | refuses | accepts | A component comes twice (GLSL ES 1.00, 5.5 and 5.8) |
| A field called `gl_Position` or `gl_PointSize` | refuses | accepts | No name of a shader's own may start with `gl_` (GLSL ES 1.00, 3.8) |
| `(a, b)` where one of the two is an array or a sampler, or a structure with a sampler in it | refuses | accepts | They cannot be part of such an expression (GLSL ES 1.00, 4.1.7 and 5.9) |
| A structure with a sampler in it as an `out` or `inout` parameter | refuses | accepts | A sampler cannot come out of a function (GLSL ES 1.00, 4.1.7) |
| A parameter of type `void[2]` without a name | refuses | accepts | `void` is only for empty lists and results (GLSL ES 1.00, 4.1.1) |
| More than 256 parentheses inside each other | refuses | accepts almost 10,000 | A limit of the front end. None of the 8,458 shaders tried from the suite and from five engines needs half of it |
| More than 4,096 numbers in a variable that is no uniform, or 16,384 in all of them | refuses | accepts 16,383 in one | A limit of the front end. Mesa needs half a minute for an array of that size, inside the application. The largest variable of these shaders has 128 numbers, and no shader has more than 1,311 in all |
| Too much work for a driver, such as 20 short functions that each call the one before twice | refuses | accepts, and does not answer for minutes | A limit of the front end, for the same reason. The largest shader of the five engines comes to a tenth of it |

When two shaders are linked, there are four more:

| Program | Front end | Chromium | Reason |
| --- | --- | --- | --- |
| Uniforms that only fit if small ones go into the gaps beside large ones | accepts | refuses | Whatever fits by the rules of the specification has to be accepted (GLSL ES 1.00, Appendix A, 7; WebGL 1.0, 6.26) |
| Varyings that fill all the room, if the vertex shader also sets `gl_PointSize` | accepts | refuses | Of the variables that the language gives a shader, only those of the fragment shader take up room (GLSL ES 1.00, Appendix A, 7). Mesa has all of it |
| An invariant `gl_FragCoord` or `gl_PointCoord`, if the vertex shader declares `gl_Position` or `gl_PointSize` as invariant but never sets it | accepts | refuses | Only the declaration counts (GLSL ES 1.00, 4.6.4) |
| A uniform whose structure has a sampler before another field in one shader, and after it in the other | refuses | accepts | The order of the fields is part of the type (GLSL ES 1.00, 4.2.4) |

In the files each of them stands under `different`, with its reason. An entry with a `line` reports its
first error on another line than Chromium, because the mistake is there.

A driver may report fewer attributes and uniforms than Chromium does, and shorter arrays, because it
finds out more about what a shader needs. The front end reports what Chromium reports.

## Recording again

The tools need Node.js and [Playwright](https://playwright.dev) with its Chromium. The first one also
needs a checkout of [KhronosGroup/WebGL](https://github.com/KhronosGroup/WebGL) at the revision that it
names; with any other revision it stops.

```bash
node record-corpus.mjs ../../../../../WebGL shaders.jsonl.br programs.jsonl.br
```

```bash
node record-corner-cases.mjs corner-cases.json
```

```bash
node record-links.mjs links.json
```

```bash
node record-snippets.mjs snippets.json
```

```bash
node record-tables.mjs tables.json
```

Recording again with the same Chromium gives the same files. To ask about something new, add a piece to
either list of a group in `snippets.json`, or an entry with a name and a source to `corner-cases.json`,
or one with a name and two shaders to `links.json`, and run the tool. It moves the piece into the right
list, or adds the answer.

To look at the recorded shaders:

```bash
node -p "require('zlib').brotliDecompressSync(require('fs').readFileSync('shaders.jsonl.br')).toString()" | less
```

## Licences

The shaders of the suite belong to the Khronos Group and are used under the licence in
[LICENSE-WebGL.txt](LICENSE-WebGL.txt). Those whose page starts with `deqp/` belong to the Android Open
Source Project and are used under the Apache License 2.0, the same as [this repository](../../../../LICENSE).
Everything else was written for Broiler.
