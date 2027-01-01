// Asks Chromium for its answers to the cases in cases/, for the shape of its interfaces, and for its pictures of the
// demo's scripts. Run it with a Node.js that finds Playwright:
//
//   node record.mjs [topic]
//
// It writes cases/<topic>.json for each topic, events.json, interface.json, triangle.png and cubes.png. With a topic, it
// only asks about that. "events" is one, too.

import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const { chromium } = createRequire(import.meta.url)('playwright');
const here = new URL('./', import.meta.url);
const read = name => readFileSync(new URL(name, here), 'utf8');
const write = (name, value) => writeFileSync(new URL(name, here), `${JSON.stringify(value, null, 1)}\n`);
const only = process.argv[2];
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const version = browser.version();

// The pictures of images.json as <img>, and others that are of no use. They are there before the cases begin.
const images = JSON.parse(read('images.json'));
async function loadImages(page) {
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
}

async function record(topic) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');
  await loadImages(page);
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

// The scenarios of events.js take their time, so each has a page of its own, and they run side by side.
async function recordEvents() {
  const open = async () => {
    const page = await browser.newPage();
    await page.setContent('<!DOCTYPE html>');
    await page.addScriptTag({ content: 'function newCanvas(width, height) { return Object.assign(document.createElement("canvas"), { width: width, height: height }); }' });
    await page.addScriptTag({ content: read('events.js') });
    return page;
  };
  const list = (await (await open()).evaluate(() => scenarioNames())).split('\n').map(line => line.split('\t'));
  const answers = await Promise.all(list.map(async ([name, steps]) => {
    const page = await open();
    let answer;
    for (let i = 0; i < steps; i++) {
      answer = await page.evaluate(([name, i]) => runStep(name, i), [name, i]);
      await page.waitForTimeout(300);
    }
    await page.close();
    return [name, answer];
  }));
  write('events.json', { chromium: version, answers: Object.fromEntries(answers) });
  return answers.length;
}

if (only === 'events') {
  console.log(`Chromium ${version}: ${await recordEvents()} scenarios.`);
  await browser.close();
  process.exit();
}

const topics = readdirSync(new URL('cases/', here)).filter(it => it.endsWith('.js') && it !== 'helpers.js').map(it => it.slice(0, -3)).filter(it => !only || it === only);
const counts = await Promise.all(topics.map(record));
console.log(`Chromium ${version}: ${topics.map((it, i) => `${it} ${counts[i]}`).join(', ')}.`);

if (!only) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');
  await page.addScriptTag({ content: read('shape.js') });
  const definitions = name => read(`../../../generators/Broiler.Graphics.WebGL.JSeal.Generator/Definitions/${name}.idl`);
  const names = text => [...text.matchAll(/^\s*interface (?!mixin)(\w+)/gm)].map(it => it[1]);
  const shape = JSON.parse(await page.evaluate(([names, extensions]) => shape(document.createElement('canvas').getContext('webgl'), names, extensions),
    [names(definitions('webgl')), names(definitions('extensions')).filter(name => name !== 'WebGLVertexArrayObjectOES')]));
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

  console.log(`${Object.keys(shape.interfaces).length} interfaces, and ${Object.keys(shape.extensions).length} of extensions; ${await recordEvents()} scenarios.`);
}

await browser.close();
