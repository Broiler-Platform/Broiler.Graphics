# Scripts, and what Chromium makes of them

| File | Contents |
| --- | --- |
| `operations.js` | A case for success and one for each error of every operation that the WebGL layer has. The tests run it on both JavaScript engines and on both kinds of OpenGL context |
| `operations.json` | Chromium's answers |
| `interface.json` | The constants and the methods of Chromium's `WebGLRenderingContext`, with the number of parameters |
| `triangle.png` | Chromium's picture of the demo's [triangle.js](../../../demos/Broiler.Graphics.WebGL.Demo/triangle.js), 160x120 pixels |
| `record.mjs` | Writes the other three anew |

After a change to `operations.js` or `triangle.js`, run this with a Node.js that finds Playwright:

```sh
node record.mjs
```

The answers have to be equal, with one exception. If a draw needs vertices that are outside of their
buffer, WebGL allows an error, and it also allows the driver to make something up (6.6). Chromium does the
latter, and this layer refuses. Whoever runs the script supplies `outside(gl)`, which knows what is right.
