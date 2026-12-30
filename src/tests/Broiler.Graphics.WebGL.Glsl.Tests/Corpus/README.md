# Recorded shaders

The tests compare the shader front end with Chromium on what is in this folder.

| File | Contents |
| --- | --- |
| `shaders.jsonl.br` | 9,963 different shaders that 540 pages of the Khronos WebGL conformance suite compile, with Chromium's verdict and message for each |
| `corner-cases.json` | 873 small shaders written for questions that the specification leaves open, with Chromium's answers |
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
| Writing to `(a, b)` or `(true ? a : b)` | refuses | accepts | Only a variable or a part of one can be written to (GLSL ES 1.00, 5.8) |
| Writing to `v.xx[1]` | refuses | accepts | A component comes twice (GLSL ES 1.00, 5.5 and 5.8) |
| A field called `gl_Position` or `gl_PointSize` | refuses | accepts | No name of a shader's own may start with `gl_` (GLSL ES 1.00, 3.8) |
| A parameter of type `void[2]` without a name | refuses | accepts | `void` is only for empty lists and results (GLSL ES 1.00, 4.1.1) |
| More than 256 parentheses inside each other | refuses | accepts almost 10,000 | A limit of the front end. None of the 8,443 shaders tried from the suite and from five engines needs half of it |

In `corner-cases.json` and `snippets.json` each of them stands under `different`, with its reason. An
entry with a `line` reports its first error on another line than Chromium, because the mistake is there.

## Recording again

The tools need Node.js and [Playwright](https://playwright.dev) with its Chromium. The first one also
needs a checkout of [KhronosGroup/WebGL](https://github.com/KhronosGroup/WebGL) at the revision that it
names; with any other revision it stops.

```bash
node record-corpus.mjs ../../../../../WebGL shaders.jsonl.br
```

```bash
node record-corner-cases.mjs corner-cases.json
```

```bash
node record-snippets.mjs snippets.json
```

```bash
node record-tables.mjs tables.json
```

Recording again with the same Chromium gives the same files. To ask about something new, add a piece to
either list of a group in `snippets.json`, or an entry with a name and a source to `corner-cases.json`,
and run the tool. It moves the piece into the right list.

To look at the recorded shaders:

```bash
node -p "require('zlib').brotliDecompressSync(require('fs').readFileSync('shaders.jsonl.br')).toString()" | less
```

## Licences

The shaders of the suite belong to the Khronos Group and are used under the licence in
[LICENSE-WebGL.txt](LICENSE-WebGL.txt). Those whose page starts with `deqp/` belong to the Android Open
Source Project and are used under the Apache License 2.0, the same as [this repository](../../../../LICENSE).
Everything else was written for Broiler.
