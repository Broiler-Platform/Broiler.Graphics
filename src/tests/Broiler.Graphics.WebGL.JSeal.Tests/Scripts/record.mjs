// Asks Chromium for its answers to the cases in cases/, for the shape of its interfaces, and for its pictures of the
// demo's scripts. Run it with a Node.js that finds Playwright:
//
//   node record.mjs [topic]
//
// It writes cases/<topic>.json for each topic, events.json, interface.json, triangle.png and cubes.png. With a topic, it
// only asks about that. "events" is one, too.

import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { openPage } from './chromium.mjs';

const { chromium } = createRequire(import.meta.url)('playwright');
const here = new URL('./', import.meta.url);
const read = name => readFileSync(new URL(name, here), 'utf8');
const write = (name, value) => writeFileSync(new URL(name, here), `${JSON.stringify(value, null, 1)}\n`);
const only = process.argv[2];
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const version = browser.version();

async function record(topic) {
  const page = await openPage(browser);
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
