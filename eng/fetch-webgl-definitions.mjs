// Downloads the interface definitions of WebGL and its extensions at the revision that sources.json pins, and refuses
// anything else. It writes the .idl files next to sources.json. They are in the repository, so this is only needed
// after a change to sources.json.
//
//   node eng/fetch-webgl-definitions.mjs [--check]
//
// With --check, it says whether the files are what it would write.

import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';

const folder = new URL('../src/generators/Broiler.Graphics.WebGL.JSeal.Generator/Definitions/', import.meta.url);
const { repository, revision, files } = JSON.parse(readFileSync(new URL('sources.json', folder), 'utf8'));
const isCheck = process.argv[2] === '--check';

async function download([path, sha256]) {
  const url = `${repository.replace('github.com', 'raw.githubusercontent.com')}/${revision}/${path}`;
  const response = await fetch(url, { signal: AbortSignal.timeout(60_000) });
  if (!response.ok) throw new Error(`HTTP ${response.status} from ${url}`);
  const data = Buffer.from(await response.arrayBuffer());
  const hash = createHash('sha256').update(data).digest('hex');
  if (hash !== sha256) throw new Error(`${url} has the hash ${hash} and not ${sha256}.`);
  return [path, data.toString('utf8')];
}

const all = await Promise.all(Object.entries(files).map(download));
const versions = all.filter(([path]) => path.endsWith('.idl')).map(([path, text]) => [path.split('/').pop(), text]);
const extensions = all.filter(([path]) => path.endsWith('.xml'));

// The definition of an extension is a part of an XML file. The notice of webgl.idl holds for them, too.
const notice = /\/\/ Copyright[^]*?(?=\n\n)/.exec(versions[0][1])[0];
const parts = extensions.map(([path, xml]) => {
  const text = /<idl[^>]*>([^]*?)<\/idl>/.exec(xml)[1].replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&amp;', '&');
  return `// ${path}\n${text.split('\n').map(line => line.trimEnd()).join('\n').trim()}\n`;
});

let different = 0;
for (const [name, text] of [...versions, ['extensions.idl', `// The definitions of the extensions that Broiler offers, put together by eng/fetch-webgl-definitions.mjs\n\n${notice}\n\n${parts.join('\n')}`]]) {
  const target = new URL(name, folder);
  let now;
  try { now = readFileSync(target, 'utf8').replaceAll('\r\n', '\n'); } catch { /* It is not there yet. */ }
  if (now === text) continue;
  different++;
  if (!isCheck) writeFileSync(target, text);
  console.log(isCheck ? `${name} is not what ${revision} has.` : `${name} has been written.`);
}

if (different === 0) console.log('The definitions are the pinned ones.');
process.exitCode = isCheck && different > 0 ? 1 : 0;
