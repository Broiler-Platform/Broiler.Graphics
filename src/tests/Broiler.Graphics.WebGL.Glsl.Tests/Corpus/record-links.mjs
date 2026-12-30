// Asks Chromium about the pairs of shaders in links.json and writes its answers next to them.
//
//   node record-links.mjs links.json
//
// Each entry is written by hand and has a name, a vertex shader and a fragment shader. This tool fills in
// whether they could be linked, the message, and the attributes and uniforms that Chromium then reports.
// To add a pair, add an entry and run it again. "different" says why the front end decides against Chromium
// on purpose.

import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const file = process.argv[2];
if (!file) {
  console.error('usage: node record-links.mjs links.json');
  process.exit(2);
}
const { pairs } = JSON.parse(readFileSync(file, 'utf8'));
const names = new Set(pairs.map(pair => pair.name));
if (names.size !== pairs.length) throw new Error('Two pairs have the same name.');

function ask(pairs) {
  const types = { 0x1406: 'float', 0x8B50: 'vec2', 0x8B51: 'vec3', 0x8B52: 'vec4', 0x1404: 'int', 0x8B53: 'ivec2', 0x8B54: 'ivec3', 0x8B55: 'ivec4',
    0x8B56: 'bool', 0x8B57: 'bvec2', 0x8B58: 'bvec3', 0x8B59: 'bvec4', 0x8B5A: 'mat2', 0x8B5B: 'mat3', 0x8B5C: 'mat4', 0x8B5E: 'sampler2D', 0x8B60: 'samplerCube' };
  const gl = document.createElement('canvas').getContext('webgl');
  return pairs.map(({ name, vertex, fragment }) => {
    const program = gl.createProgram();
    for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
      const shader = gl.createShader(type);
      gl.shaderSource(shader, source);
      gl.compileShader(shader);
      if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(`${name}: a shader has an error of its own: ${gl.getShaderInfoLog(shader)}`);
      gl.attachShader(program, shader);
    }

    // The program is not deleted. Chromium sometimes loses the context if that happens right after linking.
    gl.linkProgram(program);
    const linked = gl.getProgramParameter(program, gl.LINK_STATUS);
    const list = (count, get) => linked ? Array.from({ length: gl.getProgramParameter(program, count) }, (_, i) => {
      const { name, type, size } = get.call(gl, program, i);
      return `${types[type]} ${name} ${size}`;
    }).sort() : [];
    const answer = { linked, log: gl.getProgramInfoLog(program) ?? '', attributes: list(gl.ACTIVE_ATTRIBUTES, gl.getActiveAttrib), uniforms: list(gl.ACTIVE_UNIFORMS, gl.getActiveUniform) };
    if (gl.isContextLost()) throw new Error(`${name}: Chromium has lost the context.`);
    return answer;
  });
}

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const page = await browser.newPage();
const answers = await page.evaluate(ask, pairs);
const answered = pairs.map(({ name, vertex, fragment, different }, i) => {
  const { linked, log, attributes, uniforms } = answers[i];
  return { name, vertex, fragment, linked, ...log.trim() ? { log: log.replaceAll('\0', '').trimEnd() } : {}, ...linked ? { attributes, uniforms } : {}, ...different ? { different } : {} };
});
const chromiumVersion = browser.version();
await browser.close();

writeFileSync(file, `{\n"chromium": ${JSON.stringify(chromiumVersion)},\n"pairs": [\n${answered.map(pair => JSON.stringify(pair)).join(',\n')}\n]\n}\n`);
console.log(`${answered.length} pairs, ${answered.filter(pair => pair.linked).length} linked.`);
