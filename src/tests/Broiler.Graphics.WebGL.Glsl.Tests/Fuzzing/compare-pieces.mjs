// Takes every recorded piece of a shader, changes one word of it in every way, and compares what Chromium and the
// front end say. compare.mjs changes words at random and can miss a rare case for a long time. This misses none, so
// it is for the day after a change of the parser or the checker.
//
//   node compare-pieces.mjs [--webgl 1|2] [--changes move,replace,insert] [--part 0/1]
//
//   move     leaves a word out, doubles it, or puts it behind the next one, two or three
//   replace  puts each of the words below in its place
//   insert   puts each of them in front of it
//
// That makes some millions of shaders. With --part 0/4, 1/4 and so on, several processes share them. both-sides.mjs
// says what it needs. The exit code is 1 if there is a difference that nothing explains.

import { readFileSync } from 'node:fs';
import { parseArgs } from 'node:util';
import { openBothSides, summarize, whyAllowed } from './both-sides.mjs';

const { values: options } = parseArgs({
  options: { webgl: { type: 'string', default: '1' }, changes: { type: 'string', default: 'move,replace,insert' }, part: { type: 'string', default: '0/1' }, app: { type: 'string' } },
});
const webgl = Number(options.webgl);

// Something of every kind: types, qualifiers, statements, signs, numbers and names.
const WORDS = {
  1: `void float int bool vec3 ivec3 bvec3 mat3 sampler2D struct S const uniform varying attribute in out inout highp invariant
    precision if else for while do return break continue discard ( ) [ ] { } , ; : ? = += * / + - ++ ! == < && ^^ . 0 1 2. true f a
    gl_FragColor gl_Position texture2D vec4 switch #`,
  2: `void float int uint bool vec3 uvec3 mat2x3 sampler3D struct S const uniform in out flat centroid layout highp invariant
    precision if for while do switch case default return break continue discard ( ) [ ] { } , ; : ? = %= * << + - ++ ~ == < && | . 0 1u 2.
    true f a length location std140 gl_Position texture vec4 varying #`,
}[webgl].split(/\s+/);

const CHANGES = {
  * move(words) {
    for (let i = 0; i < words.length; i++) {
      const before = words.slice(0, i), after = words.slice(i + 1);
      yield [...before, ...after];
      yield [...before, words[i], words[i], ...after];
      for (let over = 1; over <= 3 && over <= after.length; over++) yield [...before, ...after.slice(0, over), words[i], ...after.slice(over)];
    }
  },
  * replace(words) {
    for (let i = 0; i < words.length; i++) for (const word of WORDS) if (word !== words[i]) yield [...words.slice(0, i), word, ...words.slice(i + 1)];
  },
  * insert(words) {
    for (let i = 0; i <= words.length; i++) for (const word of WORDS) yield [...words.slice(0, i), word, ...words.slice(i)];
  },
};

// The pieces, each with what stands before and after it. Where there are lines or comments in a piece, a change would
// mean something else.
function readPieces() {
  const read = name => JSON.parse(readFileSync(new URL(`../Corpus/${name}`, import.meta.url), 'utf8')), groups = new Map();
  const add = (stage, before, after, piece) => {
    if (/#|\n|\/\/|\/\*/.test(piece)) return;
    const key = JSON.stringify([stage === 'vertex' ? 'Vertex' : 'Fragment', before, after]);
    groups.set(key, (groups.get(key) ?? new Set()).add(piece));
  };
  const isMine = it => (it.webgl ?? 1) === webgl;
  for (const { stage, before, after, accepted, refused } of read('snippets.json').groups.filter(isMine)) for (const piece of [...accepted, ...refused]) add(stage, before, after, piece);
  for (const { name, stage, extensions, source } of read('corner-cases.json').cases.filter(isMine)) {
    // The name of such a case ends with the piece.
    const piece = name.slice(name.indexOf(': ') + 2).replace(/^\{ (.*) \}$/, '$1'), around = source.split(piece);
    if (!extensions && around.length === 2) add(stage, ...around, piece);
  }
  return groups;
}

const WORD = /[A-Za-z_]\w*|0[xX]\w+|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?[uUfF]?|<<=?|>>=?|\+\+|--|&&|\|\||\^\^|[-+*/%&|^<>=!]=|\S/g;
function* questions() {
  for (const [key, pieces] of readPieces()) {
    const [stage, before, after] = JSON.parse(key), seen = new Set();
    for (const piece of pieces) {
      for (const change of options.changes.split(',')) {
        for (const words of CHANGES[change](piece.match(WORD) ?? [])) {
          const text = words.join(' ');
          if (seen.has(text)) continue;
          seen.add(text);
          yield { kind: 'Words', webgl, stage, text: before + text + after, piece: text };
        }
      }
    }
  }
}

const { ask, close } = await openBothSides(options.app);
const [part, parts] = options.part.split('/').map(Number), differences = new Map(), explained = new Map();
let all = 0, accepted = 0, batch = [], at = 0;
async function compare() {
  for (const [i, it] of (await ask(batch)).entries()) {
    all++;
    if (it.ours.accepted) accepted++;
    if (!it.difference) continue;
    const why = whyAllowed(it);
    if (why) explained.set(why, (explained.get(why) ?? 0) + 1);
    else differences.set(it.difference.what, [...differences.get(it.difference.what) ?? [], batch[i].piece]);
  }
  batch = [];
}
for (const question of questions()) {
  if (at++ % parts !== part) continue;
  batch.push(question);
  if (batch.length === 500) await compare();
}
await compare();

for (const [what, pieces] of differences) console.log(`${pieces.length} times: ${what}\n${pieces.slice(0, 20).map(it => `    ${it}`).join('\n')}`);
console.log(`WebGL ${webgl}: ${all} shaders, ${accepted} accepted, ${[...differences.values()].flat().length} differences that nothing explains.`);
const isUseful = summarize(explained, all);
await close();
process.exitCode = differences.size > 0 || !isUseful ? 1 : 0;
