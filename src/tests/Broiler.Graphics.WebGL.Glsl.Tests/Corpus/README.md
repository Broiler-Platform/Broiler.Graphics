# Recorded shaders

The tests compare the shader front end with Chromium on the shaders in this folder.

| File | Contents |
| --- | --- |
| `shaders.jsonl.br` | 9,963 different shaders that 540 pages of the Khronos WebGL conformance suite compile, with Chromium's verdict and message for each |
| `corner-cases.json` | 707 small shaders written for questions that the specification leaves open, with Chromium's answers |

Chromium passes every shader test in these pages except one. It still refuses names with two underscores
in a row, which the WebGL 1.0 draft allows (section 6.44).

## Recording again

Both tools need Node.js and [Playwright](https://playwright.dev) with its Chromium. The first one also
needs a checkout of [KhronosGroup/WebGL](https://github.com/KhronosGroup/WebGL) at the revision that it
names; with any other revision it stops.

```bash
node record-corpus.mjs ../../../../../WebGL shaders.jsonl.br
```

```bash
node record-corner-cases.mjs corner-cases.json
```

Recording again with the same revision and the same Chromium gives the same files. To add a corner case,
add an entry with a name and a source to `corner-cases.json` and run the second tool.

To look at the recorded shaders:

```bash
node -p "require('zlib').brotliDecompressSync(require('fs').readFileSync('shaders.jsonl.br')).toString()" | less
```

## Licences

The shaders of the suite belong to the Khronos Group and are used under the licence in
[LICENSE-WebGL.txt](LICENSE-WebGL.txt). Those whose page starts with `deqp/` belong to the Android Open
Source Project and are used under the Apache License 2.0, the same as [this repository](../../../../LICENSE).
The corner cases were written for Broiler.
