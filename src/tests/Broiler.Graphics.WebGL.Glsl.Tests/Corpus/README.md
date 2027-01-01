# Recorded shaders

The tests compare the shader front end with Chromium on what is in this folder.

| File | Contents |
| --- | --- |
| `shaders.jsonl.br` | 9,963 different shaders that 540 pages of the Khronos WebGL conformance suite compile, with Chromium's verdict and message for each |
| `programs.jsonl.br` | 6,380 programs that these pages link from those shaders, with Chromium's verdict and the attributes and uniforms that it reports |
| `shaders-webgl2.jsonl.br` | 19,131 different shaders in GLSL ES 3.00 that 1,065 pages for WebGL 2 compile, recorded in the same way |
| `programs-webgl2.jsonl.br` | 17,291 programs made of those. Here, Chromium also says where the blocks of uniforms are, and every uniform in them |
| `corner-cases.json` | 904 small shaders written for questions that the specification leaves open, with Chromium's answers |
| `links.json` | 705 pairs of small shaders, written for questions about linking, with Chromium's answers. Half of them are for WebGL 2 |
| `snippets.json` | About 9,200 pieces of shaders, one rule at a time, sorted into those that Chromium accepts and those that it refuses. Of these, 6,400 are in GLSL ES 3.00 |
| `tables.json` | Which types every operator, constructor and built-in function takes and gives, and what about 1,550 constant expressions come to |
| `tables-webgl2.json` | The same for GLSL ES 3.00, with 4,500 constant expressions |

## Where the front end decides differently

Chromium is the reference, except where the specification clearly says something else. These are all the
differences. Most of them are the same in both versions of the language. Where there is a section after a
semicolon, it is the one of GLSL ES 3.00:

| Shader | Front end | Chromium | Reason |
| --- | --- | --- | --- |
| Two underscores in a row in a name | accepts | refuses | WebGL 1.0, 6.44; 3.8 |
| `#extension` after the code that needs it | accepts | refuses | It counts for the whole shader (WebGL 1.0, 6.35) |
| `lights[1].cells[i]` for a uniform of a vertex shader | accepts | refuses | Such a uniform can take any index (GLSL ES 1.00, Appendix A, 5) |
| `list[(i, -1)]` with the counter `i` of a loop | accepts | refuses | Only a constant expression is refused as a negative index, and this is none (GLSL ES 1.00, 4.1.9 and 5.10) |
| `invariant a, b;` | accepts | refuses | There can be several names (GLSL ES 1.00, 4.6.1; 4.6.1) |
| Writing to `(a, b)` or `(true ? a : b)` | refuses | accepts | Only a variable or a part of one can be written to (GLSL ES 1.00, 5.8; 5.8) |
| Writing to `v.xx[1]` | refuses | accepts | A component comes twice (GLSL ES 1.00, 5.5 and 5.8; 5.5 and 5.8) |
| A field called `gl_Position` or `gl_PointSize` | refuses | accepts | No name of a shader's own may start with `gl_` (GLSL ES 1.00, 3.8; 3.9) |
| `(a, b)` where one of the two is an array or a sampler, or a structure with a sampler in it | refuses | accepts | They cannot be part of such an expression (GLSL ES 1.00, 4.1.7 and 5.9; 4.1.7). In GLSL ES 3.00, Chromium refuses arrays as well |
| A structure with a sampler in it as an `out` or `inout` parameter | refuses | accepts | A sampler cannot come out of a function (GLSL ES 1.00, 4.1.7; 4.1.7) |
| A parameter of type `void[2]` without a name, or `void[2] f();` | refuses | accepts | `void` is only for empty lists and results (GLSL ES 1.00, 4.1.1; 4.1.1) |
| `float[] f();`, a function that is only declared | refuses | accepts | An array that comes out of a function needs a size (GLSL ES 3.00, 6.1) |
| `dFdx(1.0)` where the language wants a constant | accepts | refuses | For a constant it gives the constant 0 (GLSL ES 3.00, 4.3.3) |
| `on ? s : t` for structures without an array | accepts | refuses | Only structures with an array are excluded (WebGL 2.0, 6.26) |
| `struct location { … };` and then `layout(location = 1)` | accepts | refuses | In a layout, the word means nothing but the place (GLSL ES 3.00, 4.3.8) |
| `const int a = f().length();` or `(b = c).length()` inside a function | refuses | accepts | What a call or an assignment gives is not constant, and neither is its length (GLSL ES 3.00, 4.3.3 and 5.9). Chromium refuses the same outside of functions, and as the size of an array |
| `float a = (1.0, 2.0);` outside of functions | refuses | accepts | The value has to be constant, and an expression with commas is not (GLSL ES 3.00, 4.3 and 4.3.3) |
| `layout(location = 1)` for a uniform in a block | refuses | accepts | There, a layout can only be about the order of a matrix (GLSL ES 3.00, 4.3.8.3) |
| `flat in` for a uniform in a block | refuses | accepts | Nothing goes in or out of a block of uniforms (GLSL ES 3.00, 4.3.7). Chromium refuses `in` and `flat` alone |
| `do { } while (true);` | refuses | accepts | The driver would never come back. Chromium refuses `while (true) { }` for that reason, and forgets this form |
| More than 256 parentheses inside each other | refuses | accepts almost 10,000 | A limit of the front end. None of the 8,458 shaders tried from the suite and from five engines needs half of it |
| More than 4,096 numbers in a variable that is no uniform, or 16,384 in all of them | refuses | accepts 16,383 in one | A limit of the front end. Mesa needs half a minute for an array of that size, inside the application. The largest variable of these shaders has 128 numbers, and no shader has more than 1,311 in all |
| Too much work for a driver, such as 20 short functions that each call the one before twice | refuses | accepts, and does not answer for minutes | A limit of the front end, for the same reason. The largest shader of the five engines comes to a tenth of it |

When two shaders are linked, there are some more. The last three are about GLSL ES 3.00:

| Program | Front end | Chromium | Reason |
| --- | --- | --- | --- |
| Uniforms that only fit if small ones go into the gaps beside large ones | accepts | refuses | Whatever fits by the rules of the specification has to be accepted (GLSL ES 1.00, Appendix A, 7; WebGL 1.0, 6.26) |
| Varyings that fill all the room, if the vertex shader also sets `gl_PointSize` | accepts | refuses | Of the variables that the language gives a shader, only those of the fragment shader take up room (GLSL ES 1.00, Appendix A, 7). Mesa has all of it |
| An invariant `gl_FragCoord` or `gl_PointCoord`, if the vertex shader declares `gl_Position` or `gl_PointSize` as invariant but never sets it | accepts | refuses | Only the declaration counts (GLSL ES 1.00, 4.6.4) |
| A uniform whose structure has a sampler before another field in one shader, and after it in the other | refuses | accepts | The order of the fields is part of the type (GLSL ES 1.00, 4.2.4) |
| Varyings that take nearly all the room | accepts | may refuse | In the specification, there is one order for all of them, and fields of structures are like all others (GLSL ES 3.00, 11). Chromium begins with these fields and gives whole vectors to each. And it puts a long array before a shorter one only if both are of the same type. Whatever fits in one of the two ways is fine. With more than 24 varyings, Chromium's order is more complicated, and now and then only Chromium finds room for them |
| `layout(row_major)` in front of a block in one shader, and in front of each of its uniforms in the other | accepts | refuses | The layout of each uniform counts, wherever it comes from (GLSL ES 3.00, 4.3.7) |
| `layout(row_major)` for a uniform in a block that is no matrix, in only one shader | refuses | accepts | It has to be the same in both (WebGL 2.0, 6.28) |

In the files each of them stands under `different`, with its reason. An entry with a `line` reports its
first error on another line than Chromium, because the mistake is there.

A driver may report fewer attributes and uniforms than Chromium does, and shorter arrays, because it
finds out more about what a shader needs. The front end reports what Chromium reports.

## Recording again

The tools need Node.js and [Playwright](https://playwright.dev) with its Chromium. The first one also
needs a checkout of [KhronosGroup/WebGL](https://github.com/KhronosGroup/WebGL) at the revision that it
names; with any other revision it stops. Its first argument is the version of WebGL. For WebGL 2, it takes
about half an hour.

```bash
node record-corpus.mjs 1 ../../../../../WebGL shaders.jsonl.br programs.jsonl.br
```

```bash
node record-corpus.mjs 2 ../../../../../WebGL shaders-webgl2.jsonl.br programs-webgl2.jsonl.br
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
node record-tables.mjs 1 tables.json
```

```bash
node record-tables.mjs 2 tables-webgl2.json
```

Recording again with the same Chromium gives the same files. To ask about something new, add a piece to
either list of a group in `snippets.json`, or an entry with a name and a source to `corner-cases.json`,
or one with a name and two shaders to `links.json`, and run the tool. It moves the piece into the right
list, or adds the answer. With `"webgl": 2`, a group or an entry is for WebGL 2.

To look at the recorded shaders:

```bash
node -p "require('zlib').brotliDecompressSync(require('fs').readFileSync('shaders.jsonl.br')).toString()" | less
```

## Licences

The shaders of the suite belong to the Khronos Group and are used under the licence in
[LICENSE-WebGL.txt](LICENSE-WebGL.txt). Those whose page starts with `deqp/` belong to the Android Open
Source Project and are used under the Apache License 2.0, the same as [this repository](../../../../LICENSE).
Everything else was written for Broiler.
