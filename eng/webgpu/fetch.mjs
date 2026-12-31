// Fetches what docs/roadmap.webgpu.md takes from outside, at the revisions in pins.json, into .cache/webgpu.
// Everything is checked against its hash, now and each time this runs again. Then the conformance suite is
// turned into JavaScript, with the TypeScript compiler and nothing else. None of it is ever committed or shipped.
//
//   node eng/webgpu/fetch.mjs

import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { basename, dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gunzipSync } from 'node:zlib';

const root = fileURLToPath(new URL('../../', import.meta.url));

export function readPins() {
  return JSON.parse(readFileSync(new URL('pins.json', import.meta.url), 'utf8'));
}

function listFiles(folder) {
  return readdirSync(folder, { recursive: true, withFileTypes: true })
    .filter(entry => !entry.isDirectory())
    .map(entry => relative(folder, join(entry.parentPath, entry.name)).replaceAll('\\', '/'))
    .sort();
}

// One hash for a whole folder: the path, the length and the bytes of every file in it.
export function hashFolder(folder) {
  const hash = createHash('sha256');
  for (const file of listFiles(folder)) {
    const bytes = readFileSync(join(folder, file));
    hash.update(`${file}\0${bytes.length}\0`).update(bytes);
  }
  return hash.digest('hex');
}

function checkFolder(folder, sha256) {
  const found = hashFolder(folder);
  if (found !== sha256) {
    throw new Error(`${folder} is not what is pinned: its hash is ${found}, and pins.json says ${sha256}.\n` +
      'If something in it was changed, delete the folder, and it will be fetched again.');
  }
}

// Fetches one commit of a repository, without its history. The folder gets its name only once its hash is right.
export function fetchRevision({ url, revision, sha256 }, folder) {
  if (existsSync(folder)) return checkFolder(folder, sha256);

  const unchecked = `${folder}.unchecked`;
  const store = mkdtempSync(join(tmpdir(), 'broiler-webgpu-'));
  const git = (...args) => execFileSync('git', [
    `--git-dir=${store}`, `--work-tree=${unchecked}`,
    // The bytes as they are in the repository, whatever this machine does with line ends.
    '-c', 'core.autocrlf=false', '-c', 'core.eol=lf', ...args,
  ], { stdio: ['ignore', 'ignore', 'inherit'] });
  rmSync(unchecked, { recursive: true, force: true });
  mkdirSync(unchecked, { recursive: true });
  try {
    git('init', '--quiet');
    git('fetch', '--quiet', '--depth=1', url, revision);
    git('checkout', '--quiet', 'FETCH_HEAD', '--', '.');
    checkFolder(unchecked, sha256);
    renameSync(unchecked, folder);
  } finally {
    rmSync(store, { recursive: true, force: true });
    rmSync(unchecked, { recursive: true, force: true });
  }
}

// npm serves a package as a compressed tar: for each file a header of 512 bytes, then its bytes, padded to the next 512.
export function readFromPackage(archive, name) {
  const tar = gunzipSync(archive);
  const field = (start, length) => tar.toString('latin1', start, start + length).split('\0')[0].trim();
  for (let header = 0; header + 512 <= tar.length;) {
    const size = parseInt(field(header + 124, 12) || '0', 8);
    if (field(header, 100) === name) return tar.subarray(header + 512, header + 512 + size);
    header += 512 + Math.ceil(size / 512) * 512;
  }
  throw new Error(`The package has no file ${name}.`);
}

// Fetches one file, unless it is there already. The hash is written as npm writes it.
export async function fetchFile({ url, integrity }, file) {
  if (!existsSync(file)) {
    const response = await fetch(url, { signal: AbortSignal.timeout(120_000) });
    if (!response.ok) throw new Error(`HTTP ${response.status} from ${url}`);
    writeFileSync(file, Buffer.from(await response.arrayBuffer()));
  }

  const bytes = readFileSync(file);
  const found = `sha512-${createHash('sha512').update(bytes).digest('base64')}`;
  if (found !== integrity) {
    rmSync(file);
    throw new Error(`${url} is not what is pinned: its hash is ${found}, and pins.json says ${integrity}.`);
  }
  return bytes;
}

async function fetchTypeScript(pin, cache) {
  const archive = join(cache, basename(pin.url));
  const compiler = archive.replace(/\.tgz$/, '.cjs');
  writeFileSync(compiler, readFromPackage(await fetchFile(pin, archive), 'package/lib/typescript.js'));
  return createRequire(import.meta.url)(compiler);
}

// Every file on its own: the types are dropped and imports become require(), which is all that a small host needs.
export function buildSuite(typescript, source, target) {
  const { ModuleKind, ScriptTarget } = typescript;
  const compilerOptions = { module: ModuleKind.CommonJS, target: ScriptTarget.ES2022, esModuleInterop: true, allowJs: true };
  const unfinished = `${target}.unfinished`;
  rmSync(unfinished, { recursive: true, force: true });
  const files = listFiles(source).filter(file => /\.[jt]s$/.test(file) && !file.endsWith('.d.ts'));
  for (const file of files) {
    const { outputText, diagnostics } = typescript.transpileModule(readFileSync(join(source, file), 'utf8'),
      { fileName: file, compilerOptions, reportDiagnostics: true });
    if (diagnostics.length > 0) {
      throw new Error(`TypeScript ${typescript.version} cannot read ${file}: ${typescript.flattenDiagnosticMessageText(diagnostics[0].messageText, ' ')}`);
    }
    const output = join(unfinished, file.replace(/\.ts$/, '.js'));
    mkdirSync(dirname(output), { recursive: true });
    writeFileSync(output, outputText);
  }
  rmSync(target, { recursive: true, force: true });
  renameSync(unfinished, target);
  return files.length;
}

async function main() {
  const cache = join(root, '.cache', 'webgpu');
  mkdirSync(cache, { recursive: true });
  const { specification, suite, header, unicode, typescript } = readPins();
  // The names carry the revision, so that nobody takes an old folder for a new pin.
  const folderOf = (name, { revision }) => join(cache, `${name}-${revision.slice(0, 12)}`);

  for (const [name, pin] of Object.entries({ specification, suite, header })) {
    fetchRevision(pin, folderOf(name, pin));
    console.log(`${name} ${pin.revision.slice(0, 12)}: hash is right`);
  }

  await fetchFile(unicode, join(cache, `unicode-${unicode.version}.txt`));
  console.log(`Unicode ${unicode.version}: hash is right`);

  const compiler = await fetchTypeScript(typescript, cache);
  console.log(`TypeScript ${compiler.version}: hash is right`);

  const target = `${folderOf('suite', suite)}-js`;
  const count = buildSuite(compiler, join(folderOf('suite', suite), 'src'), target);
  console.log(`${count} files of the suite as JavaScript in ${relative(root, target).replaceAll('\\', '/')}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(error => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
