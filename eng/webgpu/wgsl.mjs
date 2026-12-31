// Reads what generate.mjs needs for the WGSL compiler: the words and signs of the language, out of the source of its specification, and
// the characters that names can have, out of a file of Unicode. As in specification.mjs, whatever does not look as expected is an error.

import { only } from './specification.mjs';

// The definitions that a section lists. Each has to have the form that is expected there.
function readDefinitions(specification, heading, form) {
  const [, , section] = only([...specification.matchAll(new RegExp(`^(#+) ${heading} \\1 [^\\n]*\\n(.*?)(?=^#+ )`, 'gms'))], `section "${heading}"`);
  return section.split('\n').filter(line => line.startsWith('* <dfn')).map(line => {
    const definition = line.match(form);
    if (!definition) throw new Error(`The section "${heading}" has something else than expected: ${line}`);
    return definition;
  });
}

export function readKeywords(specification) {
  return readDefinitions(specification, 'Keyword Summary', /^\* <dfn for=syntax_kw noexport>`(\w+)`<\/dfn>$/).map(([, word]) => word);
}

// These have a file of their own, which the specification includes.
export function readReservedWords(list) {
  const lines = list.split('\n').filter(line => line.includes('|'));
  const words = lines.map(line => line.match(/^ *\| `'(\w+)'`(?: *<!--.*-->)?$/)?.[1]);
  if (words.length === 0 || words.includes(undefined)) {
    throw new Error(`The list of reserved words has something else than expected: ${lines[words.indexOf(undefined)] ?? 'nothing'}`);
  }
  return words;
}

// These are not written in a module. Whoever finds the template lists turns signs into the first two of them, and has no use for the third.
const notWritten = ['_template_args_end', '_template_args_start', '_disambiguate_template'];

export function readSigns(specification) {
  const signs = readDefinitions(specification, 'Syntactic Tokens', /^\* <dfn for=syntax_sym lt='(\w+)' noexport>`(?:'([^\s']+)'|\1)`/)
    .map(([, name, text]) => ({ name, text }));
  const others = signs.filter(({ text }) => !text).map(({ name }) => name);
  if (others.join() !== notWritten.join()) throw new Error(`The specification has other tokens that are not written in a module than expected: ${others.join(', ')}`);
  return signs.filter(({ text }) => text);
}

export function readUnicodeVersion(specification) {
  return only([...specification.matchAll(/^\[\[!UnicodeVersion\d+\|Unicode Version ([\d.]+)\]\],$/gm)], 'version of Unicode')[1];
}

// The characters that have a property, as a list of borders: the first ones have it from the first border up to the second, the next ones from the third up to
// the fourth, and so on.
export function readProperty(file, version, property) {
  if (!file.startsWith(`# DerivedCoreProperties-${version}.txt\n`)) throw new Error(`This is not the file of Unicode ${version}.`);
  const borders = [];
  for (const [line, first, last = first] of file.matchAll(new RegExp(`^([0-9A-F]+)(?:\\.\\.([0-9A-F]+))? *; ${property}$`, 'gm'))) {
    const from = parseInt(first, 16), to = parseInt(last, 16) + 1;
    if (from >= to || from < borders.at(-1)) throw new Error(`The file of Unicode is not in order here: ${line}`);
    if (from === borders.at(-1)) borders.pop();
    else borders.push(from);
    borders.push(to);
  }
  if (borders.length === 0) throw new Error(`The file of Unicode has nothing for ${property}.`);
  return borders;
}
