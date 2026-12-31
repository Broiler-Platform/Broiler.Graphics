// Asks Chromium for its answers to operations.js, for the constants and the methods of its WebGL 1
// interface, and for its picture of the demo's triangle.js. Run it with a Node.js that finds Playwright:
//
//   node record.mjs
//
// It writes operations.json, interface.json and triangle.png next to itself.

import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const { chromium } = createRequire(import.meta.url)('playwright');
const here = new URL('./', import.meta.url);
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const page = await browser.newPage();
await page.setContent('<!DOCTYPE html>');
await page.addScriptTag({
  content: `
    var contexts = [];
    function newContext() {
      var canvas = document.createElement("canvas");
      canvas.width = canvas.height = 8;
      var gl = canvas.getContext("webgl", { antialias: false, stencil: true, preserveDrawingBuffer: true });
      contexts.push(gl);
      return gl;
    }
    function outside(gl) { var error = gl.getError(); return error === gl.NO_ERROR ? "allowed" : "error " + error; }
    // Chromium allows only a few contexts at a time.
    function releaseContexts() {
      contexts.forEach(function (gl) { gl.getExtension("WEBGL_lose_context").loseContext(); });
      contexts = [];
    }`,
});
await page.addScriptTag({ content: readFileSync(new URL('operations.js', here), 'utf8') });

const answers = {};
for (const name of (await page.evaluate(() => caseNames())).split('\n')) {
  const answer = page.evaluate(name => { const answer = runCase(name); releaseContexts(); return answer; }, name);
  const patience = new Promise((_, fail) => setTimeout(fail, 20_000, new Error(`No answer: ${name}`)).unref());
  answers[name] = JSON.parse(await Promise.race([answer, patience]));
}

const shape = await page.evaluate(() => {
  const descriptors = Object.entries(Object.getOwnPropertyDescriptors(WebGLRenderingContext.prototype));
  return {
    constants: Object.fromEntries(descriptors.filter(([, it]) => typeof it.value === 'number').map(([name, it]) => [name, it.value])),
    methods: Object.fromEntries(descriptors.filter(([name, it]) => typeof it.value === 'function' && name !== 'constructor').map(([name, it]) => [name, it.value.length])),
  };
});
const picture = await page.evaluate(source => {
  const canvas = document.createElement('canvas');
  canvas.width = 160;
  canvas.height = 120;
  new Function('gl', source)(canvas.getContext('webgl', { antialias: false }));
  return canvas.toDataURL('image/png');
}, readFileSync(new URL('../../../demos/Broiler.Graphics.WebGL.Demo/triangle.js', here), 'utf8'));
writeFileSync(new URL('triangle.png', here), Buffer.from(picture.split(',')[1], 'base64'));
const version = browser.version();
await browser.close();

const write = (name, value) => writeFileSync(new URL(name, here), `${JSON.stringify(value, null, 1)}\n`);
write('operations.json', { chromium: version, answers });
write('interface.json', { chromium: version, ...shape });
const odd = Object.entries(answers).filter(([, answer]) => String(answer[0]).startsWith('the case itself threw'));
console.log(`Chromium ${version}: ${Object.keys(answers).length} cases, ${Object.keys(shape.constants).length} constants, ${Object.keys(shape.methods).length} methods.`, odd);
