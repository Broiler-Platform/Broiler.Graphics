import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { appendFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { pathToFileURL } from 'node:url';
import { gzipSync } from 'node:zlib';
import { buildSuite, fetchFile, fetchRevision, hashFolder, readFromPackage, readPins } from './fetch.mjs';

function temporaryFolder(t) {
  const folder = mkdtempSync(join(tmpdir(), 'broiler-webgpu-test-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  return folder;
}

function write(folder, files) {
  for (const [name, text] of Object.entries(files)) {
    mkdirSync(dirname(join(folder, name)), { recursive: true });
    writeFileSync(join(folder, name), text);
  }
  return folder;
}

// A repository on this machine stands in for the ones on GitHub.
function commit(folder, files) {
  const git = (...args) => execFileSync('git', ['-c', 'user.name=Test', '-c', 'user.email=test@example.invalid',
    '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false', ...args], { cwd: folder, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  git('init', '--quiet');
  write(folder, files);
  git('add', '--all');
  git('commit', '--quiet', '--message=test');
  return { url: pathToFileURL(folder).href, revision: git('rev-parse', 'HEAD').trim() };
}

test('every pin names a commit or a package, and its hash', () => {
  const { specification, suite, header, unicode, typescript, ...others } = readPins();
  assert.deepEqual(others, {});
  for (const { url, revision, sha256 } of [specification, suite, header]) {
    assert.match(url, /^https:\/\/github\.com\/[\w.-]+\/[\w.-]+$/);
    assert.match(revision, /^[0-9a-f]{40}$/);
    assert.match(sha256, /^[0-9a-f]{64}$/);
  }
  assert.match(unicode.version, /^\d+\.\d+\.\d+$/);
  assert.match(unicode.url, /^https:\/\/raw\.githubusercontent\.com\/unicode-org\/icu\/[0-9a-f]{40}\/[\w/]+\/DerivedCoreProperties\.txt$/);
  assert.match(unicode.integrity, /^sha512-[\w+/]{86}==$/);
  assert.match(typescript.url, /^https:\/\/registry\.npmjs\.org\/typescript\/-\/typescript-\d+\.\d+\.\d+\.tgz$/);
  assert.match(typescript.integrity, /^sha512-[\w+/]{86}==$/);
});

test('the hash of a folder is that of its names and bytes, and of nothing else', t => {
  const files = { 'a.txt': 'one\n', 'b/c.txt': 'two\n', 'b/d.txt': '' };
  const expected = hashFolder(write(temporaryFolder(t), files));
  assert.equal(hashFolder(write(temporaryFolder(t), Object.fromEntries(Object.entries(files).reverse()))), expected);

  for (const changed of [
    { ...files, 'a.txt': 'One\n' },
    { ...files, 'a.txt': 'one\r\n' },
    { ...files, 'a.txt': 'one\nt', 'b/c.txt': 'wo\n' },
    { 'A.txt': 'one\n', 'b/c.txt': 'two\n', 'b/d.txt': '' },
    { 'a.txt': 'one\n', 'b/c.txt': 'two\n' },
    { ...files, 'e.txt': '' },
  ]) {
    assert.notEqual(hashFolder(write(temporaryFolder(t), changed)), expected, JSON.stringify(changed));
  }

  // One file must not pass for two, whose names and bytes make up the same row.
  const two = hashFolder(write(temporaryFolder(t), { a: 'x', b: 'y' }));
  assert.notEqual(hashFolder(write(temporaryFolder(t), { a: 'xb\0y' })), two);
  assert.notEqual(hashFolder(write(temporaryFolder(t), { a: 'xby' })), two);
});

test('a revision is fetched once and checked every time, and a changed file fails', t => {
  const folder = temporaryFolder(t);
  const files = { 'spec.txt': 'one\n', 'src/test.ts': 'two\n' };
  const origin = join(folder, 'origin');
  mkdirSync(origin);
  const pin = { ...commit(origin, files), sha256: hashFolder(write(join(folder, 'expected'), files)) };

  const target = join(folder, 'target');
  fetchRevision(pin, target);
  assert.equal(readFileSync(join(target, 'src/test.ts'), 'utf8'), 'two\n');

  // It is not fetched again: there is nowhere to fetch it from.
  renameSync(origin, join(folder, 'gone'));
  fetchRevision(pin, target);

  appendFileSync(join(target, 'src/test.ts'), ' ');
  assert.throws(() => fetchRevision(pin, target), /is not what is pinned/);
});

test('a revision with another hash is refused, and nothing of it stays', t => {
  const folder = temporaryFolder(t);
  const origin = join(folder, 'origin');
  mkdirSync(origin);
  const pin = { ...commit(origin, { 'spec.txt': 'one\n' }), sha256: '0'.repeat(64) };
  const target = join(folder, 'target');
  assert.throws(() => fetchRevision(pin, target), /is not what is pinned/);
  assert.equal(existsSync(target), false);
  assert.equal(existsSync(`${target}.unchecked`), false);
});

test('a file is fetched once and checked every time, and one with another hash does not stay', async t => {
  const folder = temporaryFolder(t);
  const text = 'one\r\ntwo\n';
  const pin = {
    url: `data:text/plain;base64,${Buffer.from(text).toString('base64')}`,
    integrity: `sha512-${createHash('sha512').update(text).digest('base64')}`,
  };
  const file = join(folder, 'file.txt');
  assert.equal((await fetchFile(pin, file)).toString(), text);
  assert.equal(readFileSync(file, 'utf8'), text);
  // It is not fetched again: there is nowhere to fetch it from.
  assert.equal((await fetchFile({ ...pin, url: 'https://example.invalid/' }, file)).toString(), text);

  appendFileSync(file, ' ');
  await assert.rejects(fetchFile(pin, file), /is not what is pinned/);
  assert.equal(existsSync(file), false);
  await assert.rejects(fetchFile({ ...pin, url: 'data:text/plain,other' }, file), /is not what is pinned/);
  assert.equal(existsSync(file), false);
});

test('line ends arrive as they are in the repository, whatever git is set to on this machine', t => {
  const folder = temporaryFolder(t);
  const origin = join(folder, 'origin');
  mkdirSync(origin);
  const files = { 'unix.txt': 'one\ntwo\n', 'windows.txt': 'one\r\ntwo\r\n', '.gitattributes': 'marked.txt text\n', 'marked.txt': 'one\ntwo\n' };
  const pin = { ...commit(origin, files), sha256: hashFolder(write(join(folder, 'expected'), files)) };

  const settings = join(folder, 'gitconfig');
  const before = process.env.GIT_CONFIG_GLOBAL;
  t.after(() => before === undefined ? delete process.env.GIT_CONFIG_GLOBAL : process.env.GIT_CONFIG_GLOBAL = before);
  process.env.GIT_CONFIG_GLOBAL = settings;
  for (const setting of ['autocrlf = true', 'eol = crlf']) {
    writeFileSync(settings, `[core]\n\t${setting}\n`);
    fetchRevision(pin, join(folder, setting.split(' ')[0]));
  }
});

test('a file is read out of a package, wherever it is in it', () => {
  const entry = (name, text) => {
    const header = Buffer.alloc(512);
    header.write(name, 0, 'latin1');
    header.write(`${text.length.toString(8).padStart(11, '0')}\0`, 124, 'latin1');
    return Buffer.concat([header, Buffer.from(text.padEnd(Math.ceil(text.length / 512) * 512, '\0'), 'latin1')]);
  };
  const archive = gzipSync(Buffer.concat([
    entry('package/empty', ''), entry('package/long', 'x'.repeat(513)), entry('package/wanted', 'found'), Buffer.alloc(1024),
  ]));
  assert.equal(readFromPackage(archive, 'package/wanted').toString(), 'found');
  assert.equal(readFromPackage(archive, 'package/long').length, 513);
  assert.equal(readFromPackage(archive, 'package/empty').length, 0);
  assert.throws(() => readFromPackage(archive, 'package/missing'), /no file package\/missing/);
});

test('the suite is built from its sources alone, and a source that the compiler cannot read stops it', t => {
  const folder = temporaryFolder(t);
  const source = write(join(folder, 'src'), { 'a.ts': 'one', 'b/c.js': 'two', 'types.d.ts': 'three', 'picture.png': 'four' });
  const target = write(join(folder, 'js'), { 'old.js': 'left from before' });
  const compiler = {
    version: '0', ModuleKind: {}, ScriptTarget: {}, flattenDiagnosticMessageText: text => text,
    transpileModule: (text, { fileName }) => ({ outputText: `${fileName}: ${text}`, diagnostics: text === 'bad' ? [{ messageText: 'no' }] : [] }),
  };
  assert.equal(buildSuite(compiler, source, target), 2);
  assert.equal(readFileSync(join(target, 'a.js'), 'utf8'), 'a.ts: one');
  assert.equal(readFileSync(join(target, 'b/c.js'), 'utf8'), 'b/c.js: two');
  assert.equal(existsSync(join(target, 'old.js')), false);

  write(source, { 'd.ts': 'bad' });
  assert.throws(() => buildSuite(compiler, source, target), /cannot read d\.ts: no/);
  assert.equal(existsSync(join(target, 'a.js')), true);
});
