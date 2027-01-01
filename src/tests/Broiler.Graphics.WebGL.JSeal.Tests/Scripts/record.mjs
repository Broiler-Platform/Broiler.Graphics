// Asks Chromium for its answers to the cases in cases/, for the shape of its interfaces, and for its pictures of the
// demo's scripts. Run it with a Node.js that finds Playwright:
//
//   node record.mjs [topic]
//
// It writes cases/<topic>.json for each topic, events.json, interface.json, triangle.png and cubes.png. With a topic, it
// only asks about that. "events" is one, too. The cases for WebGL 1 run once more on contexts for WebGL 2, and those
// answers go to cases/<topic>.webgl2.json. The topics in cases/webgl2 are for WebGL 2 alone, such as "webgl2/buffers".

import { readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { openPage } from './chromium.mjs';

const { chromium } = createRequire(import.meta.url)('playwright');
const here = new URL('./', import.meta.url);
const read = name => readFileSync(new URL(name, here), 'utf8');
const write = (name, value) => writeFileSync(new URL(name, here), `${JSON.stringify(value, null, 1)}\n`);
const only = process.argv[2];
const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const browserVersion = browser.version();

async function record([topic, isWebGL2, target]) {
  const open = async () => {
    const page = await openPage(browser, isWebGL2);
    for (const name of ['helpers', topic]) await page.addScriptTag({ content: read(`cases/${name}.js`) });
    return page;
  };
  let page = await open();
  const answers = {}, crashes = [];
  let missing = 0;
  for (const name of (await page.evaluate(() => caseNames())).split('\n')) {
    const answer = page.evaluate(name => { const answer = runCase(name); releaseContexts(); return answer; }, name);
    const patience = new Promise((_, fail) => setTimeout(fail, 20_000, new Error(`No answer: ${name}`)).unref());
    try {
      answers[name] = JSON.parse(await Promise.race([answer, patience]));
    } catch (problem) {
      if (!String(problem).includes('crashed')) throw problem;

      // Some wrong calls end the process of Chromium that runs the page. A case has to do without them.
      crashes.push(name);
      page = await open();
      continue;
    }

    if (answers[name]?.[0] !== 'the case itself threw') continue;

    // Some cases for WebGL 1 need something that WebGL 2 does not have, such as the object of an extension.
    if (target === topic) console.log(`${target}, ${name}: ${answers[name][1]}`);
    else answers[name] = null, missing++;
  }

  await page.close();
  if (crashes.length > 0) throw new Error(`${target}: Chromium crashes in ${crashes.join(' and in ')}`);
  write(`cases/${target}.json`, { chromium: browserVersion, answers });
  return `${Object.keys(answers).length}${missing ? ` (${missing} need WebGL 1)` : ''}`;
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
      for (let tries = 0; tries < 50 && (tries === 0 || answer === 'again'); tries++) {
        answer = await page.evaluate(([name, i]) => runStep(name, i), [name, i]);
        await page.waitForTimeout(300);
      }
    }
    await page.close();
    return [name, answer];
  }));
  write('events.json', { chromium: browserVersion, answers: Object.fromEntries(answers) });
  return answers.length;
}

if (only === 'events') {
  console.log(`Chromium ${browserVersion}: ${await recordEvents()} scenarios.`);
  await browser.close();
  process.exit();
}

const scripts = folder => readdirSync(new URL(`cases/${folder}`, here)).filter(it => it.endsWith('.js') && it !== 'helpers.js').map(it => folder + it.slice(0, -3)).filter(it => !only || it === only);
const lists = [...scripts('').flatMap(topic => [[topic, false, topic], [topic, true, `${topic}.webgl2`]]), ...scripts('webgl2/').map(topic => [topic, true, topic])];
const counts = [];

// One process of the browser draws for all pages. With more of them at once, each only waits longer for its turn.
const rest = [...lists.keys()];
await Promise.all(Array.from({ length: 6 }, async () => {
  while (rest.length > 0) {
    const i = rest.shift();
    counts[i] = await record(lists[i]);
  }
}));
console.log(`Chromium ${browserVersion}: ${lists.map((it, i) => `${it[2]} ${counts[i]}`).join(', ')}.`);

if (!only) {
  const page = await browser.newPage();
  await page.setContent('<!DOCTYPE html>');
  await page.addScriptTag({ content: read('shape.js') });
  const definitions = name => read(`../../../generators/Broiler.Graphics.WebGL.JSeal.Generator/Definitions/${name}.idl`);
  const names = (...texts) => texts.flatMap(text => [...text.matchAll(/^\s*interface (?!mixin)(\w+)/gm)].map(it => it[1]));
  const shape = JSON.parse(await page.evaluate(([names, extensions]) => shape(...['webgl', 'webgl2'].map(it => document.createElement('canvas').getContext(it)), names, extensions),
    [names(definitions('webgl'), definitions('webgl2')), names(definitions('extensions')).filter(name => name !== 'WebGLVertexArrayObjectOES')]));
  write('interface.json', { chromium: browserVersion, ...shape });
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
