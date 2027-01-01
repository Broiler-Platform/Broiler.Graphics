// Reads what generate.mjs needs for the WGSL compiler: the words and signs of the language and its extensions, out of the source of its
// specification, and the characters that names can have, out of a file of Unicode. As in specification.mjs, whatever does not look as
// expected is an error.

import { allStages } from './functions.mjs';
import { only, readFirstTable, readTable } from './specification.mjs';
import { readUniformValues } from './uniformity.mjs';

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

// What a module can enable, with the feature of WebGPU that a device needs for it.
export function readExtensions(specification) {
  return readTable(specification, 'Enable Extensions').slice(1).map(([name, feature]) => {
    const extension = { name: name.match(/^`(\w+)`$/)?.[1], feature: feature.match(/"([\w-]+)"/)?.[1] };
    if (!extension.name || !extension.feature) throw new Error(`The table of extensions has something else than expected: ${name}, ${feature}`);
    return extension;
  });
}

// What a module can require. It has these anyway, if the implementation has them.
export function readLanguageExtensions(specification) {
  return readTable(specification, 'Language Extensions').slice(1).map(([name]) => {
    if (!/^\w+$/.test(name)) throw new Error(`The table of language extensions has something else than expected: ${name}`);
    return name;
  });
}

// What WGSL declares itself, by kind. A module finds these names without declaring them.
export function readPredeclared(specification) {
  const summary = 'Predeclared Types and Type-Generators Summary';
  const [, types] = only([...specification.matchAll(new RegExp(`^#+ ${summary} #.*?:\\n(.*?)\\n\\nWGSL also predeclares`, 'gms'))], 'list of types');
  const generators = readNames(readTable(specification, summary).slice(1).map(([name]) => name));
  // The summary leaves this one out.
  const buffer = readTable(specification, 'Buffer Types').slice(1).some(([type]) => type === 'buffer') ? ['buffer'] : [];

  const aliases = [...specification.matchAll(/^WGSL also \[=predeclared\|predeclares=\] the following \[=type aliases=\]:$/gm)]
    .flatMap(({ index }) => readNames(readFirstTable(specification.slice(index)).slice(1).map(([name]) => name)));

  const enumerants = readTable(specification, 'Predeclared enumerants').slice(1);
  const readEnumerants = type => readNames(enumerants.filter(([name]) => name.startsWith(`[=${type}=]`)).map(([, name]) => name));
  // Here, the table of enumerants leaves one out. The other one has all of them, and one that cannot be written.
  const spaces = readNames(readTable(specification, 'Address Spaces').slice(1).map(([name]) => name)).filter(name => name !== 'handle');

  return {
    Type: readNames(types.split('\n').map(line => line.replace(/^\* /, ''))),
    TypeGenerator: [...generators, ...buffer],
    TypeAlias: aliases,
    AccessMode: readEnumerants('access mode'),
    AddressSpace: spaces,
    TexelFormat: readEnumerants('texel format'),
    Function: readFunctions(specification),
  };
}

// A name is written as such, or as a link to its definition.
function readNames(cells) {
  return cells.map(cell => {
    const name = cell.match(/^(?:(\w+)|\[=(?:[\w ]+\/)?(\w+)=\])$/);
    if (!name) throw new Error(`This is no name: ${cell}`);
    return name[1] ?? name[2];
  });
}

// Every built-in function has a heading, and some have one for signed and one for unsigned values. Those that make a value of a type come
// before them, and have the name of the type.
function readFunctions(specification) {
  const [, section] = only([...specification.matchAll(/^# Built-in Functions #.*?^## Constructor Built-in Functions ##.*?\n(?=## )(.*?)(?=^# )/gms)], 'chapter on functions');
  const names = [...section.matchAll(/^(#+) (.*`.*) \1 \{#/gm)].map(([, , heading]) => {
    const name = heading.match(/^`(\w+)`(?: \((?:un)?signed\))?$/)?.[1];
    if (!name) throw new Error(`This is no heading for a function: ${heading}`);
    return name;
  });
  return [...new Set(names)];
}

// What a shader gets from the stages around it, or gives to them, under a name that WGSL has for it. Where this is the same in several stages, the table has
// several rows. For inputs, there is also in which stages all invocations of a workgroup or of a draw get the same, and in which ones at least those of a subgroup do.
export function readBuiltInValues(specification) {
  const values = new Map();
  for (const [link, stage, direction, type, needed = ''] of readTable(specification, 'Built-in Inputs and Outputs').slice(1)) {
    const name = link.match(/^\[=built-in values\/(\w+)=\]$/)?.[1], extensions = needed.split(' and ').filter(text => text).map(text => text.match(/^\[=((?:language_)?extension)\/(\w+)=\]$/));
    const value = values.get(name) ?? { name, type, extension: null, inputs: [], outputs: [], uniform: [], uniformInSubgroup: [] };
    if (!name || !allStages.includes(stage) || !['input', 'output'].includes(direction) || extensions.includes(null) || value.type !== type) {
      throw new Error(`The table of built-in values has something else than expected: ${[link, stage, direction, type, needed].join(', ')}`);
    }
    // A language extension is there without being enabled.
    value.extension = extensions.find(([, kind]) => kind === 'extension')?.[2] ?? null;
    value[`${direction}s`].push(stage);
    values.set(name, value);
  }

  const { all, subgroup } = readUniformValues(specification);
  for (const [property, list] of [['uniform', all], ['uniformInSubgroup', subgroup]]) {
    for (const { name, stage } of list) {
      const { inputs = [] } = values.get(name) ?? {}, stages = stage ? [stage] : inputs;
      if (stages.length === 0 || stages.some(name => !inputs.includes(name))) throw new Error(`No shader gets ${name}${stage ? ` in the stage ${stage}` : ''}, but the specification says that it is uniform.`);
      values.get(name)[property] = stages;
    }
  }
  return [...values.values()];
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
