// Gives the same random shaders to Chromium and to the front end, and compares what they say (roadmap M4-11):
//
//   Words    recorded shaders with a few other words. Both sides accept them, or neither does
//   Linking  pairs of shaders. Both sides link them, with the same active attributes and uniforms, or neither does
//   Drawing  programs that are valid. The page's text and ours, which always needs WebGL 2, give the same colour
//   Unset    the same for programs that read variables before they set them, and with other loops in our text
//
//   node compare.mjs [--webgl 1|2] [--from 1] [--count 2000] [--minutes 60] [--kinds Words,Linking,Drawing,Unset] [--out folder] [--most 10]
//   node compare.mjs --judge findings [--out folder]
//
// The second one is for what the run with a driver (FuzzRun.cs) is unsure about. There, Mesa has drawn one thing from
// the page's text and another from ours. If ours is what Chromium draws, all is well.
//
// both-sides.mjs says what it needs. A number always stands for the same shader. The exit code is 1 if there is a
// difference that nothing explains. What it finds is shortened and goes to the folder, one file each.

import { mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { parseArgs } from 'node:util';
import { openBothSides, summarize, whyAllowed } from './both-sides.mjs';

const { values: options } = parseArgs({
  options: {
    webgl: { type: 'string', default: '1' }, from: { type: 'string', default: '1' }, count: { type: 'string', default: '2000' }, minutes: { type: 'string', default: '60' },
    kinds: { type: 'string', default: 'Words,Linking,Drawing,Unset' }, out: { type: 'string' }, most: { type: 'string', default: '10' }, app: { type: 'string' }, judge: { type: 'string' },
  },
});
const { ask, close } = await openBothSides(options.app, !options.judge);

// Leaves out lines, then statements and then words, for as long as the same thing differs. The lines that make a colour
// stay as they are, and nothing gets divided by zero. Otherwise, the rest could be about numbers that nobody has defined.
async function shorten(question, text, what) {
  const end = Date.now() + 60_000, kept = text.split('\n').filter(line => /acc = mod\(|[cC]olor = vec4\(floor\(acc/.test(line));
  const differs = async list => {
    const shorter = list.join('');
    if (!kept.every(line => shorter.includes(line)) || /\bmod\([^;]*, *(0?\.0*|0)\)|\/ *(0?\.0*|0)(?![\d.])/.test(shorter)) return false;
    const [it] = await ask([{ ...question, text: shorter }]);
    return it.difference?.what === what && !whyAllowed(it);
  };
  for (let length = Infinity; text.length < length;) {
    length = text.length;
    for (const signs of [/(?<=\n)/, /(?<=[\n;{}])/, /(?<=[\n;{}(),.?:=<>!&|^+*/[\] -])|(?=[\n;{}(),.?:=<>!&|^+*/[\] -])/]) {
      let parts = text.split(signs);
      for (let size = Math.max(parts.length >> 1, 1); size > 0; size >>= 1) {
        for (let at = 0; at < parts.length && Date.now() < end;) {
          const rest = [...parts.slice(0, at), ...parts.slice(at + size)];
          if (await differs(rest)) parts = rest;
          else at += size;
        }
      }
      text = parts.join('');
    }
  }
  return text;
}

const totals = new Map(), explained = new Map();
let found = 0;

// Asks both sides, and writes down what nothing explains.
async function look(questions) {
  for (const [i, it] of (await ask(questions)).entries()) {
    const { kind, number, webgl } = questions[i], total = totals.get(kind) ?? { all: 0, accepted: 0 };
    totals.set(kind, { all: total.all + 1, accepted: total.accepted + (it.ours.accepted ? 1 : 0) });
    if (!it.difference) continue;
    const why = whyAllowed(it);
    if (why) {
      explained.set(why, (explained.get(why) ?? 0) + 1);
      continue;
    }

    found++;
    const short = await shorten(questions[i], it.ours.text, it.difference.what);
    const [last] = await ask([{ ...questions[i], text: short }]);
    const difference = last.difference ?? it.difference;
    const report = `${kind} ${number}${webgl === 2 ? ' for WebGL 2' : ''}: ${difference.what}\n${difference.details}\n-------- ${it.ours.stage} ${it.ours.extensions.join(' ')}\n${short}\n`;
    console.log(report);
    if (options.out) {
      mkdirSync(options.out, { recursive: true });
      writeFileSync(`${options.out}/${kind}-${number}.txt`, `${report}\n======== before it was shortened\n${it.ours.text}\n`);
    }
  }
}

if (options.judge) {
  for (const name of readdirSync(options.judge, { recursive: true }).filter(name => /unsure-[^/]*$/.test(name))) {
    const [, kind, number, rest, text] = /^-------- (\w+) (\d+) (.*)\n([^]*)$/.exec(readFileSync(`${options.judge}/${name}`, 'utf8')), before = found;
    await look([{ kind, number: Number(number), webgl: rest.endsWith('WebGL2') ? 2 : 1, text, draws: true }]);
    if (found === before) console.log(`${kind} ${number}: Mesa is wrong about the page's text, and right about ours.`);
  }
} else {
  // How many numbers there are for each one that is tried. A drawing takes much longer than the others.
  const STEPS = { Words: 1, Linking: 1, Drawing: 10, Unset: 10 };
  const from = Number(options.from), to = from + Number(options.count), end = Date.now() + Number(options.minutes) * 60_000;
  for (let first = from; first < to && found < Number(options.most) && Date.now() < end; first += 100) {
    for (const kind of options.kinds.split(',')) {
      const questions = [];
      for (let number = first; number < Math.min(first + 100, to); number++) if (number % STEPS[kind] === 0) questions.push({ kind, number, webgl: Number(options.webgl) });
      await look(questions);
    }
  }
}

console.log(`${options.judge ? 'Judged' : `WebGL ${options.webgl}, from ${options.from} on`}: ${[...totals].map(([kind, it]) => `${it.all} ${kind} (${it.accepted} accepted)`).join(', ') || 'nothing'}, ${found} differences that nothing explains.`);
const count = kinds => kinds.reduce((sum, kind) => sum + (totals.get(kind)?.all ?? 0), 0);
const isUseful = summarize(explained, count([...totals.keys()]), count(['Drawing', 'Unset']));
await close();
process.exitCode = found > 0 || !isUseful ? 1 : 0;
