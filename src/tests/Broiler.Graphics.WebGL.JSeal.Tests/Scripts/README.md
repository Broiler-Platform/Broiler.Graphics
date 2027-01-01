# Scripts, and what Chromium makes of them

| File | Contents |
| --- | --- |
| `cases/<topic>.js` | Small scripts with a name each. Together they have a success and every error of every operation, and what WebGL changes about OpenGL ES. The tests run them on both JavaScript engines and on both kinds of OpenGL context |
| `cases/<topic>.json` | Chromium's answers |
| `cases/helpers.js` | What the cases share |
| `images.json` | Small images that the cases use, as PNG files in base64 |
| `events.js`, `events.json` | What happens to canvases and their contexts over time, in steps, and Chromium's answers |
| `page.js` | The few things of a document that canvases need, for an engine that has none |
| `shape.js`, `interface.json` | Describes every interface, down to the flags of each property, and what Chromium has |
| `random.js` | Random calls. The same seed always gives the same sequence |
| `triangle.png`, `cubes.png` | Chromium's pictures of the scripts of the [demo](../../../demos/Broiler.Graphics.WebGL.Demo) |
| `chromium.mjs` | A page of Chromium with the functions that the scripts expect |
| `record.mjs` | Asks Chromium and writes its answers, `interface.json` and the pictures anew |
| `compare.mjs` | Makes the same random calls in Chromium and here, and shortens every sequence that differs |

`record.mjs` and `compare.mjs` need a Node.js that finds Playwright, and it has to be the version that
[nightly.yml](../../../../.github/workflows/nightly.yml) names. Another one may come with another Chromium.

## Recorded cases

After a change to a case, ask Chromium about its topic. For `events.js`, the topic is `events`:

```sh
node record.mjs textures
```

The answers have to be equal, and it is the specification that decides who is right. Where Chromium does not
keep to it, or where WebGL leaves something open, the case has to avoid the question and say so. One exception
goes through `outside(gl)`: if a draw needs vertices that are outside of their buffer, WebGL allows an error,
and it also allows the driver to make something up (6.6). Chromium does the latter, and this layer refuses.
Whoever runs the script supplies this function, which knows what is right.

What the specifications want and Chromium does not do is in tests in C#, with the reason next to it.

[docs/webgl/operations.md](../../../../docs/webgl/operations.md) lists the errors of every operation. A test
fails as soon as the cases no longer show one of them.

## Random calls

Every night, a workflow compares new sequences. It keeps those that differ, and each comes with its seed. To
look at one again, build the tests in the `Release` configuration and run this:

```sh
node compare.mjs --from 208180063 --count 1 --engine broiler-js --kind DesktopOpenGL
```

`compare.mjs` has a list of the differences that are fine, with the reason for each. After such a step the two
sides may be in different states, so the rest of the sequence is not compared.
