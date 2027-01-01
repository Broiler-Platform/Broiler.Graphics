// Asks Chromium about the snippets in snippets.json and sorts them by its answers.
//
//   node record-snippets.mjs snippets.json
//
// Each group has a frame, which is the text before and after a snippet, and every snippet is compiled
// alone in it. To add a snippet, put it into either list of its group and run this again. "different"
// names the snippets where the front end decides against Chromium on purpose, and says why. A group with
// "webgl": 2 is for a context of WebGL 2.

import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const file = process.argv[2];
if (!file) {
  console.error('usage: node record-snippets.mjs snippets.json');
  process.exit(2);
}
const { groups } = JSON.parse(readFileSync(file, 'utf8'));

function ask({ webgl, stage, sources }) {
  const gl = document.createElement('canvas').getContext(webgl === 2 ? 'webgl2' : 'webgl');
  const answers = sources.map(source => {
    const shader = gl.createShader(stage === 'vertex' ? gl.VERTEX_SHADER : gl.FRAGMENT_SHADER);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    const accepted = gl.getShaderParameter(shader, gl.COMPILE_STATUS);
    gl.deleteShader(shader);
    return accepted;
  });
  if (gl.isContextLost()) throw new Error('Chromium lost the context.');
  gl.getExtension('WEBGL_lose_context').loseContext();
  return answers;
}

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const page = await browser.newPage();
for (const group of groups) {
  const snippets = [...group.accepted, ...group.refused];
  if (new Set(snippets).size !== snippets.length) throw new Error(`A snippet is in "${group.name}" twice.`);
  for (const name of Object.keys(group.different ?? {})) if (!snippets.includes(name)) throw new Error(`"different" names a snippet that is not in "${group.name}": ${name}`);
  const answers = await page.evaluate(ask, { webgl: group.webgl, stage: group.stage, sources: snippets.map(snippet => group.before + snippet + group.after) });
  group.accepted = snippets.filter((_, i) => answers[i]);
  group.refused = snippets.filter((_, i) => !answers[i]);
  console.log(`${group.name}: ${group.accepted.length} accepted, ${group.refused.length} refused`);
}
const chromiumVersion = browser.version();
await browser.close();

const list = items => `[${items.map(item => '\n' + JSON.stringify(item)).join(',')}\n]`;
const written = groups.map(({ name, webgl, stage, before, after, accepted, refused, different }) => `{
"name": ${JSON.stringify(name)},${webgl ? `
"webgl": ${webgl},` : ''}
"stage": ${JSON.stringify(stage)},
"before": ${JSON.stringify(before)},
"after": ${JSON.stringify(after)},
"accepted": ${list(accepted)},
"refused": ${list(refused)}${different ? `,
"different": {${Object.entries(different).map(([snippet, why]) => `\n${JSON.stringify(snippet)}: ${JSON.stringify(why)}`).join(',')}
}` : ''}
}`);
writeFileSync(file, `{\n"chromium": ${JSON.stringify(chromiumVersion)},\n"groups": [\n${written.join(',\n')}\n]\n}\n`);
