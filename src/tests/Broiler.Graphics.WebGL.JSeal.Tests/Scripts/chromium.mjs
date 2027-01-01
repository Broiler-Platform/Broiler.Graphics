// A page of Chromium with the functions that the scripts in this folder expect from whoever runs them. ScriptHost.cs has
// the same ones for the engines of Broiler.

import { readFileSync } from 'node:fs';

const images = JSON.parse(readFileSync(new URL('images.json', import.meta.url), 'utf8'));

const functions = `
  var contexts = [];
  function newContext(attributes, width, height) {
    var canvas = document.createElement("canvas");
    canvas.width = width === undefined ? 8 : width;
    canvas.height = height === undefined ? 8 : height;
    var gl = canvas.getContext(isWebGL2 ? "webgl2" : "webgl", Object.assign({ antialias: false, stencil: true, preserveDrawingBuffer: true }, attributes));
    contexts.push(gl);
    return gl;
  }
  function image(name) { return window.images[name]; }
  function imageData(width, height, bytes) { return new ImageData(new Uint8ClampedArray(bytes), width, height); }
  function paint(width, height, bytes) {
    var canvas = Object.assign(document.createElement("canvas"), { width: width, height: height });
    var context = canvas.getContext("2d");
    if (width * height > 0) context.putImageData(imageData(width, height, bytes), 0, 0);
    return canvas;
  }
  function outside(gl) { var error = gl.getError(); return error === gl.NO_ERROR ? "allowed" : "error " + error; }
  // Chromium allows only a few contexts at a time.
  function releaseContexts() {
    contexts.forEach(function (gl) { var it = gl.getExtension("WEBGL_lose_context"); if (it) it.loseContext(); });
    contexts = [];
  }`;

// Scripts can ask for the version of WebGL that all their contexts have: isWebGL2 is true or false.
export async function openPage(browser, isWebGL2 = false) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');

  // The pictures of images.json as <img>, and others that are of no use. They are there before the scripts begin.
  await page.route('http://foreign.example/colours.png', route => route.fulfill({ contentType: 'image/png', body: Buffer.from(images.colours, 'base64') }));
  await page.route('http://foreign.example/loading.png', () => {});
  await page.evaluate(async images => {
    window.images = { empty: new Image() };
    const load = (name, source) => {
      const it = window.images[name] = new Image();
      return new Promise(done => { it.onload = it.onerror = done; it.src = source; if (name === 'loading') done(); });
    };
    await Promise.all([...Object.entries(images).map(([name, data]) => load(name, `data:image/png;base64,${data}`)), load('broken', 'data:image/png;base64,AAAA'),
      load('foreign', 'http://foreign.example/colours.png'), load('loading', 'http://foreign.example/loading.png')]);
  }, images);
  await page.addScriptTag({ content: functions });
  await page.addScriptTag({ content: `var isWebGL2 = ${isWebGL2};` });
  return page;
}
