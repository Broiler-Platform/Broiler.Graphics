# Scripts, and what Chromium makes of them

| File | Contents |
| --- | --- |
| `cases/<topic>.js` | Small scripts with a name each. Together they have a success and every error of every operation, and what WebGL changes about OpenGL ES. The tests run them on both JavaScript engines and on both kinds of OpenGL context |
| `cases/<topic>.json` | Chromium's answers |
| `cases/helpers.js` | What the cases share |
| `random.js` | Random calls. The same seed always gives the same sequence |
| `interface.json` | The constants and the methods of Chromium's `WebGLRenderingContext`, with the number of parameters |
| `triangle.png` | Chromium's picture of the demo's [triangle.js](../../../demos/Broiler.Graphics.WebGL.Demo/triangle.js), 160x120 pixels |
| `record.mjs` | Asks Chromium and writes its answers, `interface.json` and `triangle.png` anew |
| `compare.mjs` | Makes the same random calls in Chromium and here, and shortens every sequence that differs |

Both `.mjs` files need a Node.js that finds Playwright, and it has to be the version that
[nightly.yml](../../../../.github/workflows/nightly.yml) names. Another one may come with another Chromium.

## Recorded cases

After a change to a case, ask Chromium about its topic:

```sh
node record.mjs textures
```

The answers have to be equal, and it is the specification that decides who is right. Where Chromium does not
keep to it, or where WebGL leaves something open, the case has to avoid the question and say so. One exception
goes through `outside(gl)`: if a draw needs vertices that are outside of their buffer, WebGL allows an error,
and it also allows the driver to make something up (6.6). Chromium does the latter, and this layer refuses.
Whoever runs the script supplies this function, which knows what is right.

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
