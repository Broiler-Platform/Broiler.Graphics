// Asks Chromium about the shaders in corner-cases.json and writes its answers next to them.
//
//   node record-corner-cases.mjs corner-cases.json
//
// Each entry is written by hand and has a name, a source and, where needed, "webgl": 2, "stage": "vertex" or a
// list of extensions. This tool fills in "accepted" and "log". To add a case, add an entry and run it again.
// "different" says why the front end decides against Chromium on purpose, and "line" is the line of its
// first error where that is not the one that Chromium names.

import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const file = process.argv[2];
if (!file) {
  console.error('usage: node record-corner-cases.mjs corner-cases.json');
  process.exit(2);
}
const { cases } = JSON.parse(readFileSync(file, 'utf8'));
const names = new Set(cases.map(item => item.name));
if (names.size !== cases.length) throw new Error('Two cases have the same name.');

function ask({ webgl, stage, extensions = [], source }) {
  const gl = document.createElement('canvas').getContext(webgl === 2 ? 'webgl2' : 'webgl');
  for (const name of extensions) if (!gl.getExtension(name)) throw new Error(`This Chromium does not have ${name}.`);
  const shader = gl.createShader(stage === 'vertex' ? gl.VERTEX_SHADER : gl.FRAGMENT_SHADER);
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  const answer = { accepted: gl.getShaderParameter(shader, gl.COMPILE_STATUS), log: gl.getShaderInfoLog(shader) ?? '' };
  gl.getExtension('WEBGL_lose_context').loseContext();
  return answer;
}

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const page = await browser.newPage();
const answered = [];
for (const { name, webgl, stage, extensions, source, different, line } of cases) {
  const { accepted, log } = await page.evaluate(ask, { webgl, stage, extensions, source });
  answered.push({
    name, ...webgl ? { webgl } : {}, ...stage ? { stage } : {}, ...extensions ? { extensions } : {}, source, accepted,
    ...log.trim() ? { log: log.replaceAll('\0', '').trimEnd() } : {}, ...different ? { different } : {}, ...line ? { line } : {},
  });
}
const chromiumVersion = browser.version();
await browser.close();

writeFileSync(file, `{\n"chromium": ${JSON.stringify(chromiumVersion)},\n"cases": [\n${answered.map(item => JSON.stringify(item)).join(',\n')}\n]\n}\n`);
console.log(`${answered.length} cases, ${answered.filter(item => item.accepted).length} accepted.`);
