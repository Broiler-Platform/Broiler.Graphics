// Records the shaders of the Khronos WebGL conformance suite together with Chromium's verdict on each,
// and the programs that the suite links from them.
//
//   node record-corpus.mjs <checkout of KhronosGroup/WebGL> <shaders.jsonl.br> <programs.jsonl.br> [folder ...]
//
// The pages are served from the checkout and opened in Chromium through Playwright. Every shader that a
// page compiles is written down once per set of enabled extensions: stage, source, whether Chromium
// accepted it, and Chromium's message. Drawing is switched off, because only the compiler matters here.
// The output is JSON, one shader per line after a line about the recording, compressed with Brotli. It is
// sorted, so recording again with the same revision and browser gives the same file.
//
// A program is a pair of shaders, given by their places in the first file. With it stands whether Chromium
// could link the two, its message, and the attributes and uniforms that it then reports.

import { execFileSync } from 'node:child_process';
import { createReadStream, existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import { dirname, extname, join, normalize, relative, resolve } from 'node:path';
import { brotliCompressSync, constants } from 'node:zlib';

const PINNED_REVISION = '2b9666b8a8d14939e0f3133b6b1e74f0e41b8d4b';
const SUITE_VERSION = [1, 0, 4];
const PARALLEL_PAGES = 4;
const PAGE_TIMEOUT = 60_000;

const [checkout, output, programOutput, ...chosen] = process.argv.slice(2);
if (!checkout || !output || !programOutput) {
  console.error('usage: node record-corpus.mjs <checkout of KhronosGroup/WebGL> <shaders.jsonl.br> <programs.jsonl.br> [folder ...]');
  process.exit(2);
}
const folders = chosen.length ? chosen : ['conformance/extensions', 'conformance/glsl', 'conformance/ogles', 'deqp/data/gles2/shaders'];
const revision = execFileSync('git', ['-C', checkout, 'rev-parse', 'HEAD'], { encoding: 'utf8' }).trim();
if (revision !== PINNED_REVISION) {
  console.error(`The checkout is at ${revision}, but the corpus is pinned to ${PINNED_REVISION}.`);
  process.exit(1);
}
const root = resolve(checkout, 'sdk/tests');

// ---- the pages of a WebGL 1 run, read from the suite's own lists -------------------------------

function parseVersion(text) {
  const parts = text.split('.').map(Number);
  return [parts[0] ?? 0, parts[1] ?? 0, parts[2] ?? 0];
}

function atLeast(have, want) {
  for (let i = 0; i < 3; i++) if (have[i] !== want[i]) return have[i] > want[i];
  return true;
}

function readList(file, inherited) {
  const pages = [];
  for (const raw of readFileSync(file, 'utf8').split('\n')) {
    const line = raw.trim();
    if (!line || /^(#|\/\/|;)/.test(line)) continue;
    const words = line.split(/\s+/);
    let min = inherited;
    let path = '';
    for (let i = 0; i < words.length; i++) {
      if (words[i] === '--min-version') min = words[++i];
      else if (words[i] === '--max-version') i++;
      else if (words[i] !== '--slow') path = words[i];
    }
    const full = normalize(join(dirname(file), path));
    if (path.endsWith('.txt')) pages.push(...readList(full, min));
    else if (atLeast(SUITE_VERSION, parseVersion(min))) pages.push(relative(root, full).replaceAll('\\', '/'));
  }
  return pages;
}

const pages = folders.flatMap(folder => readList(join(root, folder, '00_test_list.txt'), '1.0.0'));

// ---- a file server for the suite ----------------------------------------------------------------

const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.jpg': 'image/jpeg' };
const server = createServer((request, response) => {
  const path = normalize(join(root, decodeURIComponent(new URL(request.url, 'http://localhost').pathname)));
  if (!path.startsWith(root) || !existsSync(path) || !statSync(path).isFile()) {
    response.writeHead(404).end();
    return;
  }
  response.writeHead(200, { 'content-type': types[extname(path)] ?? 'text/plain' });
  createReadStream(path).pipe(response);
});
await new Promise(done => server.listen(0, '127.0.0.1', done));
const origin = `http://127.0.0.1:${server.address().port}/`;

// ---- what runs inside each page -----------------------------------------------------------------

function hook() {
  const shaders = [];
  const programs = [];
  let finished = false;
  Object.defineProperty(window, '__recorded', { get: () => ({ shaders, programs, finished }) });
  // The suite reports to window.parent, which is this window when a page is opened by itself.
  window.webglTestHarness = { reportResults() {}, notifyFinished() { finished = true; } };

  // The extensions of WebGL 1 that change what a shader may say.
  const relevant = new Set(['EXT_frag_depth', 'EXT_shader_texture_lod', 'OES_standard_derivatives', 'WEBGL_blend_func_extended',
    'WEBGL_draw_buffers', 'WEBGL_multi_draw']);
  const enabled = new WeakMap();
  const compiled = new WeakMap();
  const types = { 0x1406: 'float', 0x8B50: 'vec2', 0x8B51: 'vec3', 0x8B52: 'vec4', 0x1404: 'int', 0x8B53: 'ivec2', 0x8B54: 'ivec3', 0x8B55: 'ivec4',
    0x8B56: 'bool', 0x8B57: 'bvec2', 0x8B58: 'bvec3', 0x8B59: 'bvec4', 0x8B5A: 'mat2', 0x8B5B: 'mat3', 0x8B5C: 'mat4', 0x8B5E: 'sampler2D', 0x8B60: 'samplerCube' };
  const gl = WebGLRenderingContext.prototype;
  const { compileShader, getActiveAttrib, getActiveUniform, getAttachedShaders, getExtension, getProgramInfoLog, getProgramParameter,
    getShaderInfoLog, getShaderParameter, getShaderSource, linkProgram } = gl;
  gl.getExtension = function (name) {
    const extension = getExtension.call(this, name);
    if (extension && relevant.has(name)) {
      if (!enabled.has(this)) enabled.set(this, new Set());
      enabled.get(this).add(name);
    }
    return extension;
  };
  gl.compileShader = function (shader) {
    compileShader.call(this, shader);
    const source = getShaderSource.call(this, shader);
    if (source === null) return;
    compiled.set(shader, shaders.length);
    shaders.push({
      stage: getShaderParameter.call(this, shader, 0x8B4F) === 0x8B31 ? 'vertex' : 'fragment',
      extensions: [...enabled.get(this) ?? []].sort(),
      accepted: getShaderParameter.call(this, shader, 0x8B81),
      log: getShaderInfoLog.call(this, shader) ?? '',
      source,
    });
  };
  gl.linkProgram = function (program) {
    linkProgram.call(this, program);
    const pair = (getAttachedShaders.call(this, program) ?? []).map(shader => compiled.get(shader));
    if (pair.length !== 2 || pair.includes(undefined)) return;
    const linked = getProgramParameter.call(this, program, 0x8B82);
    const list = (count, get) => linked ? Array.from({ length: getProgramParameter.call(this, program, count) }, (_, i) => {
      const { name, type, size } = get.call(this, program, i);
      return `${types[type]} ${name} ${size}`;
    }) : [];
    programs.push({ pair, linked, log: getProgramInfoLog.call(this, program) ?? '', attributes: list(0x8B89, getActiveAttrib), uniforms: list(0x8B86, getActiveUniform) });
  };
  for (const name of ['drawArrays', 'drawElements', 'readPixels', 'clear', 'finish']) gl[name] = function () {};
}

// ---- recording ----------------------------------------------------------------------------------

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const context = await browser.newContext();
await context.addInitScript(hook);

const limits = await (async () => {
  const page = await context.newPage();
  await page.goto(origin + 'README.md');
  const found = await page.evaluate(() => {
    const gl = document.createElement('canvas').getContext('webgl');
    const names = ['MAX_VERTEX_ATTRIBS', 'MAX_VERTEX_UNIFORM_VECTORS', 'MAX_VARYING_VECTORS', 'MAX_VERTEX_TEXTURE_IMAGE_UNITS',
      'MAX_COMBINED_TEXTURE_IMAGE_UNITS', 'MAX_TEXTURE_IMAGE_UNITS', 'MAX_FRAGMENT_UNIFORM_VECTORS'];
    const values = Object.fromEntries(names.map(name => [name, gl.getParameter(gl[name])]));
    const drawBuffers = gl.getExtension('WEBGL_draw_buffers');
    values.MAX_DRAW_BUFFERS_WEBGL = drawBuffers ? gl.getParameter(drawBuffers.MAX_DRAW_BUFFERS_WEBGL) : 1;
    return values;
  });
  await page.close();
  return found;
})();

const found = new Map();
const foundPrograms = new Map();
const unfinished = [];
let compiled = 0;
let next = 0;

async function work() {
  while (next < pages.length) {
    const path = pages[next++];
    const page = await context.newPage();
    try {
      await page.goto(origin + path, { waitUntil: 'load', timeout: PAGE_TIMEOUT });
      await page.waitForFunction(() => window.__recorded.finished, null, { timeout: PAGE_TIMEOUT });
    } catch {
      unfinished.push(path);
    }
    const { shaders, programs } = await page.evaluate(() => window.__recorded).catch(() => ({ shaders: [], programs: [] }));
    await page.close();
    const keys = [];
    for (const shader of shaders) {
      compiled++;
      // Chromium ends its messages with a NUL on some paths; it is not part of the text.
      shader.log = shader.log.replaceAll('\0', '').trimEnd();
      const key = JSON.stringify([shader.stage, shader.extensions, shader.source]);
      keys.push(key);
      const known = found.get(key);
      if (!known) found.set(key, { page: path, ...shader });
      else {
        if (known.accepted !== shader.accepted) throw new Error(`Two verdicts on one shader: ${known.page} and ${path}`);
        if (path < known.page) known.page = path;
      }
    }
    for (const { pair, linked, log, attributes, uniforms } of programs) {
      // With a shader that was refused there is nothing to link.
      if (!pair.every(number => shaders[number].accepted)) continue;
      if (shaders[pair[0]].stage === 'fragment') pair.reverse();
      const [vertex, fragment] = pair.map(number => keys[number]);
      const key = vertex + fragment;
      const known = foundPrograms.get(key);
      if (known && known.linked !== linked) throw new Error(`Two verdicts on one program: ${known.page} and ${path}`);
      if (!known || path < known.page) {
        foundPrograms.set(key, { page: path, vertex, fragment, linked, log: log.replaceAll('\0', '').trimEnd(), attributes: attributes.sort(), uniforms: uniforms.sort() });
      }
    }
  }
}
await Promise.all(Array.from({ length: PARALLEL_PAGES }, work));
const version = browser.version();
await browser.close();
server.close();

const ordinal = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const shaders = [...found.values()].sort((a, b) =>
  ordinal(a.page, b.page) || ordinal(a.stage, b.stage) || ordinal(a.extensions.join(), b.extensions.join()) || ordinal(a.source, b.source));
const header = { suite: revision, chromium: version, folders, pages: pages.length, shaders: shaders.length, limits };
const rows = shaders.map(({ page, stage, extensions, accepted, log, source }) =>
  ({ page, stage, ...extensions.length ? { extensions } : {}, accepted, ...log ? { log } : {}, source }));
writePacked(output, [header, ...rows]);

const places = new Map(shaders.map(({ stage, extensions, source }, i) => [JSON.stringify([stage, extensions, source]), i]));
const programs = [...foundPrograms.values()].map(program => ({ ...program, vertex: places.get(program.vertex), fragment: places.get(program.fragment) }))
  .sort((a, b) => a.vertex - b.vertex || a.fragment - b.fragment);
writePacked(programOutput, [
  { suite: revision, chromium: version, programs: programs.length },
  ...programs.map(({ log, ...program }) => ({ ...program, ...log ? { log } : {} })),
]);

function writePacked(file, lines) {
  const text = lines.map(line => JSON.stringify(line)).join('\n') + '\n';
  writeFileSync(file, brotliCompressSync(text, {
    params: {
      [constants.BROTLI_PARAM_MODE]: constants.BROTLI_MODE_TEXT,
      [constants.BROTLI_PARAM_QUALITY]: 10,
      [constants.BROTLI_PARAM_LGWIN]: 24,
      [constants.BROTLI_PARAM_SIZE_HINT]: Buffer.byteLength(text),
    },
  }));
}

const accepted = shaders.filter(shader => shader.accepted).length;
console.log(`${pages.length} pages compiled ${compiled} shaders: ${shaders.length} different ones, ${accepted} accepted, ${shaders.length - accepted} rejected.`);
console.log(`${programs.length} different programs, ${programs.filter(program => program.linked).length} of them linked.`);
if (unfinished.length) console.log(`Pages that did not finish (their shaders so far are recorded):\n  ${unfinished.sort().join('\n  ')}`);
