// Asks Chromium for its answers to the cases in cases/, for the constants and the methods of its WebGL 1 interface,
// and for its pictures of the demo's scripts. Run it with a Node.js that finds Playwright:
//
//   node record.mjs [topic]
//
// It writes cases/<topic>.json for each topic, interface.json, triangle.png and cubes.png. With a topic, it only asks
// about that.

import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const { chromium } = createRequire(import.meta.url)('playwright');
const here = new URL('./', import.meta.url);
const read = name => readFileSync(new URL(name, here), 'utf8');
const write = (name, value) => writeFileSync(new URL(name, here), `${JSON.stringify(value, null, 1)}\n`);
const only = process.argv[2];
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const version = browser.version();

async function record(topic) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');
  await page.addScriptTag({
    content: `
      var contexts = [];
      function newContext(attributes, width, height) {
        var canvas = document.createElement("canvas");
        canvas.width = width === undefined ? 8 : width;
        canvas.height = height === undefined ? 8 : height;
        var gl = canvas.getContext("webgl", Object.assign({ antialias: false, stencil: true, preserveDrawingBuffer: true }, attributes));
        contexts.push(gl);
        return gl;
      }
      function outside(gl) { var error = gl.getError(); return error === gl.NO_ERROR ? "allowed" : "error " + error; }
      // Chromium allows only a few contexts at a time.
      function releaseContexts() {
        contexts.forEach(function (gl) { var it = gl.getExtension("WEBGL_lose_context"); if (it) it.loseContext(); });
        contexts = [];
      }`,
  });
  await page.addScriptTag({ content: read('cases/helpers.js') });
  await page.addScriptTag({ content: read(`cases/${topic}.js`) });
  const answers = {};
  for (const name of (await page.evaluate(() => caseNames())).split('\n')) {
    const answer = page.evaluate(name => { const answer = runCase(name); releaseContexts(); return answer; }, name);
    const patience = new Promise((_, fail) => setTimeout(fail, 20_000, new Error(`No answer: ${name}`)).unref());
    answers[name] = JSON.parse(await Promise.race([answer, patience]));
    if (answers[name][0] === 'the case itself threw') console.log(`${topic}, ${name}: ${answers[name][1]}`);
  }

  await page.close();
  write(`cases/${topic}.json`, { chromium: version, answers });
  return Object.keys(answers).length;
}

const topics = readdirSync(new URL('cases/', here)).filter(it => it.endsWith('.js') && it !== 'helpers.js').map(it => it.slice(0, -3)).filter(it => !only || it === only);
const counts = await Promise.all(topics.map(record));
console.log(`Chromium ${version}: ${topics.map((it, i) => `${it} ${counts[i]}`).join(', ')}.`);

if (!only) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');
  const shape = await page.evaluate(() => {
    const descriptors = Object.entries(Object.getOwnPropertyDescriptors(WebGLRenderingContext.prototype));
    return {
      constants: Object.fromEntries(descriptors.filter(([, it]) => typeof it.value === 'number').map(([name, it]) => [name, it.value])),
      methods: Object.fromEntries(descriptors.filter(([name, it]) => typeof it.value === 'function' && name !== 'constructor').map(([name, it]) => [name, it.value.length])),
    };
  });
  write('interface.json', { chromium: version, ...shape });
  for (const [name, width, height, antialias] of [['triangle', 160, 120, false], ['cubes', 320, 240, true]]) {
    const picture = await page.evaluate(([source, width, height, antialias]) => {
      const canvas = document.createElement('canvas');
      canvas.width = width;
      canvas.height = height;
      new Function('gl', source)(canvas.getContext('webgl', { antialias }));
      return canvas.toDataURL('image/png');
    }, [read(`../../../demos/Broiler.Graphics.WebGL.Demo/${name}.js`), width, height, antialias]);
    writeFileSync(new URL(`${name}.png`, here), Buffer.from(picture.split(',')[1], 'base64'));
  }

  console.log(`${Object.keys(shape.constants).length} constants, ${Object.keys(shape.methods).length} methods.`);
}

await browser.close();
