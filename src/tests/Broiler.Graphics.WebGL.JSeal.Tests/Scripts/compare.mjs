// Makes the same random calls in Chromium and through the binding, and compares every answer and every picture
// (random.js, roadmap M3-14). A sequence that differs is shortened to the calls that it needs.
//
//   node compare.mjs [--webgl 1] [--from 1] [--count 200] [--steps 80] [--engine broiler-js] [--kind OpenGLES] [--out folder]
//
// It needs a Node.js that finds Playwright, and the test project built in the Release configuration. The exit
// code is 1 if there is a difference that nothing explains. What it finds goes to the folder, one file each.

import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { openPage } from './chromium.mjs';

const { values: options } = parseArgs({
  options: {
    from: { type: 'string', default: '1' }, count: { type: 'string', default: '200' }, steps: { type: 'string', default: '80' },
    webgl: { type: 'string', default: '1' }, engine: { type: 'string', default: 'broiler-js' }, kind: { type: 'string', default: 'OpenGLES' }, out: { type: 'string' },
    most: { type: 'string', default: '10' }, app: { type: 'string', default: '../bin/Release/net10.0/Broiler.Graphics.WebGL.JSeal.Tests.dll' },
  },
});
const here = new URL('./', import.meta.url);
const isWebGL2 = options.webgl === '2';

// ---- what may differ ----------------------------------------------------------------------------------------

const PLACE_FOR_DEPTH = /^gl\.framebuffer(Texture2D|Renderbuffer)\(36160, (36096|36128|33306)/;
const PLACE_FOR_DEPTH_ASKED = /^gl\.getFramebufferAttachmentParameter\(36160, (36096|36128|33306)/;

// If the pixels cannot be read, there is an error in place of the picture.
const isError = picture => picture?.length === 1;

// Whether the calls of a step have the same answers, apart from some where the difference is harmless. Most steps have one.
function isSameBut(step, isHarmless) {
  const theirs = step.chromium[1].split(';'), ours = step.ours[1].split(';');
  return theirs.length === ours.length && theirs.every((it, i) => it === ours[i] || isHarmless(it, ours[i]));
}
const isStricter = step => isSameBut(step, (theirs, ours) => theirs === ours.replace(' INVALID_OPERATION', ''));
const hasCapturedLess = step => /captured/.test(step.chromium[0]) && isSameBut(step, (theirs, ours) => theirs === ours.replace(' INVALID_OPERATION', '') || (/Array\[/.test(theirs) && /Array\[/.test(ours)));
const hasOtherErrors = step => isSameBut(step, (theirs, ours) => /^ +INVALID_\w+$/.test(theirs) && /^ +INVALID_\w+$/.test(ours));

// WebGL leaves these open, or the other side does not keep to it. After such a step the two contexts are no
// longer in the same state, so the rest of the sequence is not compared, unless "goesOn" says that nothing else
// has changed.
const ALLOWED = [
  {
    why: 'A draw needs vertices outside of their buffer. An implementation may refuse that or make something up (6.6).',
    when: step => step.reasons.some(it => it.includes('A buffer does not have that many vertices')) && (isStricter(step) || hasCapturedLess(step)),
  },
  {
    why: 'A page may be able to draw into textures with three floating-point numbers. In Chromium it is (WEBGL_color_buffer_float, EXT_color_buffer_half_float).',
    when: step => step.hasThreeFloats && /checkFramebufferStatus|clear|draw|copyTex|readPixels|getParameter|makeFramebuffer/.test(step.chromium[0]) &&
      (step.ours[1].includes('36054') || step.ours[1].includes('INVALID_FRAMEBUFFER_OPERATION') || step.chromium[1].includes('36053') || (isError(step.chromium[2]) && !step.ours[2])),
  },
  {
    why: 'Without OES_texture_float_linear, texels of floating-point numbers cannot be mixed. Chromium does so for luminance and alpha.',
    when: step => step.reasons.some(it => it.includes('generateMipmap: Texels of this kind')) && !step.chromium[1].includes('INVALID'),
  },
  {
    why: 'With its extensions for floating-point framebuffers, Chromium no longer keeps the blend colour between 0 and 1.',
    when: step => step.usesFloats && step.chromium[0] === 'gl.getParameter(32773)',
    goesOn: true,
  },
  {
    why: 'Chromium does not look at a second attachment for depth or stencil as long as there are too many.',
    when: step => PLACE_FOR_DEPTH.test(step.chromium[0]) && step.chromium[1] === '' && /INVALID_(ENUM|VALUE|OPERATION)/.test(step.ours[1]),
  },
  {
    why: 'Chromium remembers an attachment that it has refused, and says so when it is asked.',
    when: step => step.hasRefusedPlace && /^gl\.getFramebufferAttachmentParameter/.test(step.chromium[0]),
    goesOn: true,
  },
  {
    why: 'Chromium remembers an attachment that it has refused, and the framebuffer is not complete or refuses more.',
    when: step => step.hasRefusedPlace && (/INVALID_FRAMEBUFFER_OPERATION|360(54|57|61)/.test(step.chromium[1]) || (isError(step.chromium[2]) && !step.ours[2]) ||
      ((PLACE_FOR_DEPTH.test(step.chromium[0]) || /^gl\.delete(Texture|Renderbuffer)/.test(step.chromium[0])) && step.chromium[1].includes('INVALID_'))),
  },
  {
    why: 'Chromium remembers the format of a renderbufferStorage that it has refused.',
    when: step => step.hasRefusedStorage && step.chromium[0] === 'gl.getRenderbufferParameter(36161, 36164)',
    goesOn: true,
  },
  {
    why: 'Chromium answers for a framebuffer with too many attachments for depth and stencil, as if it had fewer.',
    when: step => /^gl\.getParameter\(3573[89]\)$/.test(step.chromium[0]) && step.ours[1] === 'null INVALID_OPERATION',
    goesOn: true,
  },
  {
    why: 'Chromium answers for a framebuffer with too many attachments for depth and stencil, as if it had fewer.',
    when: step => PLACE_FOR_DEPTH_ASKED.test(step.chromium[0]) && step.chromium[1] === '0 INVALID_ENUM' && /^\d+$/.test(step.ours[1]),
    goesOn: true,
  },
  {
    why: 'While a buffer is bound for texels, null in place of an array is an error (WebGL 2.0, 4.7.6). Chromium reads from the buffer.',
    when: step => step.reasons.some(it => /^INVALID_OPERATION: tex(Sub)?Image3D: A buffer is bound to PIXEL_UNPACK_BUFFER/.test(it)) && isStricter(step),
  },
  {
    why: 'framebufferTexture2D takes flat textures and sides of a cube map (OpenGL ES 3.0, 4.4.2.4). With TEXTURE_3D, TEXTURE_2D_ARRAY or 0, Chromium attaches others, too.',
    when: step => /^gl\.framebufferTexture2D\(\d+, \d+, (0|32879|35866), textures/.test(step.chromium[0]) && isStricter(step),
  },
  {
    why: 'Halves cannot become whole numbers in a blit. With only EXT_color_buffer_half_float, Chromium has no error for that.',
    when: step => step.reasons.some(it => it.startsWith('INVALID_OPERATION: blitFramebuffer: The two framebuffers have different types of numbers')) && isStricter(step),
  },
  {
    why: 'Stencil values are whole numbers without a sign (OpenGL ES 3.0, 6.1.13). Chromium says what the depths next to them are.',
    when: step => /^gl\.getFramebufferAttachmentParameter\(\d+, 36128, 33297\)$/.test(step.chromium[0]) && /^(35863|5126)$/.test(step.chromium[1]) && step.ours[1] === '5125',
    goesOn: true,
  },
  {
    why: 'Chromium still answers for a buffer that was deleted while another vertex array has it, although it is not bound any more.',
    when: step => step.hasDeletedBuffer && /^gl\.getBufferParameter/.test(step.chromium[0]) && /^\d+$/.test(step.chromium[1]) && step.ours[1] === 'null INVALID_OPERATION',
    goesOn: true,
  },
  {
    why: 'Chromium remembers a vertexAttribPointer that it has refused, and says so when it is asked.',
    when: step => step.hasRefusedPointer && /^gl\.getVertexAttrib/.test(step.chromium[0]),
    goesOn: true,
  },
  {
    why: 'Chromium remembers a vertexAttribPointer that it has refused, and takes it for one when it draws.',
    when: step => step.hasRefusedPointer && /draw(Arrays|Elements|RangeElements)/i.test(step.chromium[0]) &&
      (step.reasons.some(it => it.includes('A vertex attribute is enabled but has no buffer')) || step.chromium[1] === ' INVALID_OPERATION'),
  },
  {
    why: 'After useProgram(null), Chromium still draws with a program that was deleted, if many draws come in one call.',
    when: step => step.chromium[0].startsWith('ext.multiDraw') && step.reasons.some(it => it.includes('No linked program is in use')) && isStricter(step),
  },
  {
    why: 'Several arguments are wrong, and WebGL does not say which one counts. Chromium does not look at an internal format of 0.',
    when: step => /gl\.texImage2D\(\d+, -?\d+, 0,/.test(step.chromium[0]) &&
      step.ours[1].replace('INVALID_VALUE', '?') === step.chromium[1].replace(/INVALID_(ENUM|OPERATION)/, '?'),
    goesOn: true,
  },
  {
    why: 'Several things are wrong, and WebGL does not say which one counts. In Chromium, it is an image that is not there.',
    when: step => /image\((empty|loading)\)/.test(step.chromium[0]) && step.chromium[1] === ' INVALID_VALUE' && /^ INVALID_(ENUM|OPERATION)$/.test(step.ours[1]),
    goesOn: true,
  },
  {
    why: 'Mesa cannot draw into a texture if a later level is one texel wide or high and does not fit the first one.',
    when: step => step.hasLaterLevel && (/INVALID_FRAMEBUFFER_OPERATION|36061/.test(step.ours[1]) || (step.chromium[2] && !step.ours[2])),
  },
  {
    why: 'After an error, questions for a parameter are answered with null. Some of Chromium\'s answers are 0 or -1.',
    when: step => /^gl\.get(Buffer|FramebufferAttachment|Indexed)Parameter/.test(step.chromium[0]) && step.chromium[1].replace(/^(0|-1) /, 'null ') === step.ours[1],
    goesOn: true,
  },

  // Only in WebGL 2
  {
    why: 'Questions about a program that is not linked are errors in WebGL 2 (6.20). Chromium answers three of them.',
    when: step => /^gl\.(getUniformBlockIndex|getUniformIndices|getActiveUniforms)/.test(step.chromium[0]) && step.reasons.some(it => it.includes('is not linked')),
    goesOn: true,
  },
  {
    why: 'If the colours of a framebuffer have different formats, WebGL 2 has no answer for their bits (4.7.2). Chromium gives those of the first one.',
    when: step => step.reasons.some(it => it.includes('have different formats')),
    goesOn: true,
  },
  {
    why: 'A framebuffer draws into its first colour only, until drawBuffers says something else. Chromium compares the type of the others as well.',
    when: step => /^gl\.clearBuffer\w+\(6144, [1-9]/.test(step.chromium[0]) && step.chromium[1] === ' INVALID_OPERATION' && step.ours[1] === '',
    goesOn: true,
  },
  {
    why: 'A framebuffer draws into its first colour only, until drawBuffers says something else. Chromium refuses to clear it if another one has whole numbers.',
    when: step => /^gl\.clear\(/.test(step.chromium[0]) && step.chromium[1] === ' INVALID_OPERATION' && step.ours[1] === '',
  },
  {
    why: 'Several things are wrong, and WebGL does not say which one counts:',
    when: step => isWebGL2 && hasOtherErrors(step) && step.chromium[1] !== step.ours[1],
    goesOn: true,
    isListed: true,
  },
  {
    why: 'Chromium overlooks textures with three dimensions when it deletes one, and the texture stays bound.',
    when: step => step.hasDeletedTexture && step.reasons.some(it => it.includes('No texture is bound to the target')),
  },
  {
    why: 'The drawing buffer has one draw buffer. Chromium gives the same answer for the others.',
    when: step => step.chromium[0] === 'gl.getParameter(34854)' && step.chromium[1] === '1029' && step.ours[1] === '0',
    goesOn: true,
  },
];

// ---- the two sides ------------------------------------------------------------------------------------------

const { chromium } = createRequire(import.meta.url)('playwright');
const sources = ['random.js', ...isWebGL2 ? ['random.webgl2.js'] : []].map(name => readFileSync(new URL(name, here), 'utf8'));

async function openChromium() {
  const browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  const page = await openPage(browser, isWebGL2);
  for (const source of sources) await page.addScriptTag({ content: source });
  return {
    play: requests => page.evaluate(requests => requests.map(it => {
      try { return { trace: JSON.parse(JSON.stringify(play(it.seed, it.count, it.skipped))) }; } catch (error) { return { exception: String(error && error.stack) }; } finally { releaseContexts(); }
    }), requests),
    close: () => browser.close(),
  };
}

async function openBroiler() {
  const app = fileURLToPath(new URL(options.app, here));
  const child = spawn('dotnet', [app, '--play', options.engine, options.kind, options.webgl], { stdio: ['pipe', 'pipe', 'inherit'] });
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  const next = async () => { const line = await lines.next(); if (line.done) throw new Error('The player has ended.'); return line.value; };
  let first;
  do first = await next(); while (!first.startsWith('ready'));
  if (first !== `ready ${createHash('sha256').update(sources.join('')).digest('hex')}`) throw new Error('The test project was built from other scripts than these. Build it again.');
  return {
    play: async requests => {
      for (const it of requests) child.stdin.write(`${JSON.stringify(it)}\n`);
      const answers = [];
      for (const _ of requests) answers.push(JSON.parse(await next()));
      return answers;
    },
    close: () => child.stdin.end('\n'),
  };
}

// ---- comparing ----------------------------------------------------------------------------------------------

const isNear = (first, second, i, j) => [0, 1, 2, 3].every(c => Math.abs(first[i + c] - second[j + c]) <= first[0]);

// Whether two pictures of 8 x 8 pixels are the same, except that an edge may lie one pixel further: drivers count
// in fractions of a pixel, and not in the same ones. Then each pixel that differs looks like one next to it. The tip
// of a thin triangle can be a pixel of its own, so a few without such a neighbour are fine. If it is thinner than a
// pixel all along, there is a line of them.
function hasMovedEdges(first, second) {
  if (first?.length !== 257 || second?.length !== 257) return false;
  const others = [], tips = [];
  const at = (x, y) => 1 + ((y * 8) + x) * 4;
  for (let y = 0; y < 8; y++) {
    for (let x = 0; x < 8; x++) {
      if (isNear(first, second, at(x, y), at(x, y))) continue;
      others.push([x, y]);
      let hasOurs = false, hasTheirs = false;
      for (let v = Math.max(y - 1, 0); v <= Math.min(y + 1, 7); v++) {
        for (let u = Math.max(x - 1, 0); u <= Math.min(x + 1, 7); u++) {
          hasOurs ||= isNear(first, second, at(u, v), at(x, y));
          hasTheirs ||= isNear(first, second, at(x, y), at(u, v));
        }
      }
      if (!hasOurs || !hasTheirs) tips.push([x, y]);
    }
  }

  const neighbours = ([x, y]) => others.filter(([u, v]) => Math.max(Math.abs(u - x), Math.abs(v - y)) === 1).length;
  return tips.length <= 3 || tips.every(tip => neighbours(tip) >= 1 && neighbours(tip) <= 3);
}

function isClose(first, second) {
  if (!first || !second) return !first === !second;
  if (first.length !== second.length) return false;
  for (let i = 1; i < first.length; i++) if (Math.abs(first[i] - second[i]) > first[0]) return false;
  return true;
}

let moved = 0;
const explained = new Map();

// The first step whose answers differ, or null. "allowed" says that something on the list explains it.
function findDifference(theirs, ours) {
  if (theirs.exception || ours.exception) return { index: -1, chromium: ['', theirs.exception ?? '', null], ours: ['', ours.exception ?? '', null], reasons: [], allowed: null };
  let usesFloats = false, hasThreeFloats = false, hasDeletedTexture = false, hasDeletedBuffer = false, hasRefusedPlace = false, hasRefusedStorage = false, hasRefusedPointer = false, hasLaterLevel = false, isMoved = false;
  for (let index = 0; index < theirs.trace.length; index++) {
    const a = theirs.trace[index], b = ours.trace[index];
    if (!a && !b) continue;
    usesFloats ||= a[0].includes('OES_texture_float') || a[0].includes('OES_texture_half_float');
    hasDeletedTexture ||= a[0].includes('gl.deleteTexture(textures');
    hasDeletedBuffer ||= a[0].includes('gl.deleteBuffer(buffers');
    hasThreeFloats ||= /gl\.texImage2D\(\d+, -?\d+, 6407, .*6407, (5126|36193)/.test(a[0]);
    hasRefusedPlace ||= /^gl\.framebuffer/.test(a[0]) && b[1].includes('INVALID');
    hasRefusedStorage ||= /^gl\.renderbufferStorage/.test(a[0]) && b[1].includes('INVALID');
    hasRefusedPointer ||= /vertexAttribI?Pointer/.test(a[0]) && b[1].includes('INVALID');
    hasLaterLevel ||= /gl\.(copyT|compressedT|t)exImage2D\(\d+, [1-9]/.test(a[0]);
    if (a[0] === b[0] && a[1] === b[1]) {
      if (isClose(a[2], b[2])) continue;

      // Once an edge has moved, everything that comes of it differs too, for example what readPixels gives.
      isMoved ||= hasMovedEdges(a[2], b[2]);
      if (isMoved) { moved++; continue; }
    }
    const step = { index, chromium: a, ours: b, reasons: ours.reasons[index] ?? [], usesFloats, hasThreeFloats, hasDeletedTexture, hasDeletedBuffer, hasRefusedPlace, hasRefusedStorage, hasRefusedPointer, hasLaterLevel };
    const allowed = ALLOWED.find(it => it.when(step));
    if (allowed?.isListed) {
      const what = `${allowed.why} ${a[0].slice(0, a[0].indexOf('('))}, ${a[1].trim()} there and ${b[1].trim()} here`;
      explained.set(what, (explained.get(what) ?? 0) + 1);
    }
    if (!allowed?.goesOn) return { ...step, allowed: allowed?.why ?? null };
  }
  return null;
}

const [browser, broiler] = await Promise.all([openChromium(), openBroiler()]);
const ask = async requests => {
  const [theirs, ours] = await Promise.all([browser.play(requests), broiler.play(requests)]);
  return requests.map((_, i) => ({ theirs: theirs[i], ours: ours[i], difference: findDifference(theirs[i], ours[i]) }));
};

// Leaves out steps for as long as something still differs that nothing explains.
async function shorten(seed, count) {
  let skipped = [];
  const differs = async list => { const [it] = await ask([{ seed, count, skipped: list }]); return it.difference && !it.difference.allowed ? it.difference : null; };
  let size = count;
  while (size >= 1) {
    let hasShrunk = false;
    for (let first = count; first > 0; first -= size) {
      const more = [];
      for (let i = Math.max(first - size, 0); i < first; i++) if (!skipped.includes(i)) more.push(i);
      if (more.length === 0) continue;
      const found = await differs([...skipped, ...more]);
      if (!found) continue;
      skipped = [...skipped, ...more];
      hasShrunk = true;
    }
    if (size === 1 && !hasShrunk) break;
    size = size === 1 ? 1 : Math.floor(size / 2);
  }
  return skipped.sort((a, b) => a - b);
}

const pixels = list => {
  if (!list) return 'none';
  const rows = [];
  for (let i = 1; i < list.length; i += 32) rows.push(list.slice(i, i + 32).reduce((text, v, k) => text + (k % 4 === 0 ? '  ' : ',') + v, ''));
  return `(may be off by ${list[0]})\n    ${rows.join('\n    ')}`;
};

let steps = 0, found = 0;
const from = Number(options.from), count = Number(options.count), length = Number(options.steps);
for (let first = from; first < from + count && found < Number(options.most); first += 20) {
  const requests = [];
  for (let seed = first; seed < Math.min(first + 20, from + count); seed++) requests.push({ seed, count: length, skipped: [] });
  for (const [i, { theirs: whole, difference }] of (await ask(requests)).entries()) {
    steps += difference ? Math.max(difference.index, 0) : length;
    if (!difference) continue;
    if (difference.allowed) {
      explained.set(difference.allowed, (explained.get(difference.allowed) ?? 0) + 1);
      continue;
    }

    found++;
    const { seed } = requests[i];
    const skipped = await shorten(seed, difference.index + 1 || length);
    let [{ theirs, difference: last }] = await ask([{ seed, count: difference.index + 1 || length, skipped }]);

    // Something may come only now and then, when a thread is slow for example. Then there is nothing to shorten.
    const comesBack = last !== null && !last.allowed;
    if (!comesBack) [theirs, last] = [whole.trace ? { trace: whole.trace.slice(0, difference.index + 1) } : whole, difference];
    const calls = theirs.trace ? theirs.trace.filter(Boolean).map(it => `  ${it[0]}\n      -> ${it[1]}`).join('\n') : theirs.exception;
    const report = `Seed ${seed}, WebGL ${options.webgl}, ${options.engine}, ${options.kind}${comesBack ? '' : ', but it did not come back when it was played again'}\n${calls}\n  Chromium: ${last.chromium[1]}\n  Broiler:  ${last.ours[1]}   ${last.reasons.join(' | ')}\n` +
      (isClose(last.chromium[2], last.ours[2]) ? '' : `  Pixels in Chromium ${pixels(last.chromium[2])}\n  Pixels here ${pixels(last.ours[2])}\n`);
    console.log(report);
    if (options.out) {
      mkdirSync(options.out, { recursive: true });
      writeFileSync(`${options.out}/webgl${options.webgl}-${options.engine}-${options.kind}-${seed}.txt`, report);
      writeFileSync(`${options.out}/webgl${options.webgl}-${options.engine}-${options.kind}-${seed}.json`, `${JSON.stringify({ seed, count: difference.index + 1 || length, skipped })}\n`);
    }
  }
}

console.log(`WebGL ${options.webgl}, ${options.engine}, ${options.kind}: ${count} sequences from ${from}, ${steps} steps compared, ${found} unexplained differences, ${moved} pictures with an edge that lies a little further.`);
for (const [why, times] of explained) console.log(`  ${times} times: ${why}`);
await browser.close();
broiler.close();
process.exitCode = found > 0 ? 1 : 0;
