// Reads the built-in functions of WGSL out of its specification. Each version of a function has a signature, such as
// `clamp(e: T, low: T, high: T) -> T`, and sentences about its variables, such as "T is S or vecN<S>". This makes overloads out of both. In
// these, a variable stands only for a scalar type, so that they are easy to compare with the arguments of a call. Whatever does not look as
// expected is an error.

import { only } from './specification.mjs';
import { readUniformityRules } from './uniformity.mjs';

const numbers = ['AbstractInt', 'AbstractFloat', 'i32', 'u32', 'f32', 'f16'], scalars = ['bool', ...numbers];
const isAbstract = scalar => scalar.startsWith('Abstract'), isConcrete = scalar => !isAbstract(scalar);
const withVectors = list => [...list, ...list.map(scalar => `vecN<${scalar}>`)];

// What a variable can be, in other words than a list of types. Where this is a text, it takes the place of the variable.
const phrases = {
  'scalar': scalars,
  'a scalar type': scalars,
  'a concrete scalar': scalars.filter(isConcrete),
  'a concrete scalar type': scalars.filter(isConcrete),
  'scalar or vector': withVectors(scalars),
  'concrete numeric scalar or concrete numeric vector': withVectors(numbers.filter(isConcrete)),
  'a concrete constructible type': 'constructible',
  // The compiler looks at these types itself.
  'an element type for a runtime-sized array': 'any',
  'a host-shareable type': 'any',
  'a host-shareable type without a fixed footprint': 'any',
  'a texel format': 'format',
  'an access mode': 'none',
  'a valid access mode for AS': 'read',
  'read or read_write': 'read',
  'read or read_write and must be valid for AS': 'read',
  'write or read_write': 'write',
  'one of storage, uniform, or workgroup': 'storage|uniform|workgroup',
  'one of storage or workgroup': 'storage|workgroup',
};

// Sentences about two variables. They drop some of the overloads that there would be without them, or split one into several.
const rules = {
  'I is a vector if and only if T is a vector': ({ forms, sets }) => forms.I.includes('<') === forms.T.includes('<') ? [sets] : [],
  'I can only be abstract if T is also abstract': ({ sets }) =>
    [{ ...sets, S: sets.S.filter(isAbstract) }, { ...sets, S: sets.S.filter(isConcrete), I: sets.I.filter(isConcrete) }],
  'T is not S and is i32, u32, or f32': ({ sets }) => sets.T.map(one => ({ ...sets, T: [one], S: sets.S.filter(other => other !== one) })),
};

// The compiler looks at these in another place, because they are about a type that a call gives in its template list.
const others = [
  'T must not be or contain an atomic or buffer type',
  'T must not be nor contain an atomic or buffer type',
  'T must satisfy the address space layout constraints for AS',
];

// The specification says this once for all functions in its section on atomics. One function in another section needs it as well.
const aboutAtomics = ['AS is one of storage or workgroup', 'T is u32 or i32'];

// Where the conformance suite and the browsers agree on something else than the specification.
const corrections = {
  // A whole number without a type of its own would become an i32 before, and f32(5000000000) would be an error.
  f32: { 'T is a concrete scalar type': 'T is a scalar type' },
  // The first argument would become an f32 if the second one is an i32, and ldexp(1e300, -5i) would be an error.
  ldexp: { 'T can only be abstract if I is also abstract and vice versa': 'I can only be abstract if T is also abstract' },
};

// What a module has to enable before it can use a function, by the section that describes it.
const extensions = {
  'Subgroup Built-in Functions': 'subgroups',
  'Quad Operations': 'subgroups',
  'Atomic Store Min and Max Functions': 'atomic_vec2u_min_max',
};

// The parts of a pipeline that run a shader.
export const allStages = ['vertex', 'fragment', 'compute'];

// Every version of every function, in the order of the specification. Functions that make a value of a type have the name of the type.
export function readSignatures(specification) {
  const [chapter] = only([...specification.matchAll(/^# Built-in Functions #.*?(?=^# )/gms)], 'chapter on functions');
  const macros = Object.fromEntries([...specification.matchAll(/^Text Macro: (\w+) (.*)$/gm)].map(([, name, text]) => [name, text]));
  const general = readSentences(chapter.match(/^The address space `AS` of the `atomic_ptr`.*?\.\n\n.*?\./ms)?.[0] ?? '', macros);
  if (!/must be either storage or workgroup$/.test(general[0]) || !/T must be either u32 or i32$/.test(general[1])) {
    throw new Error(`The specification says something else about atomic functions than expected: ${general.join('. ')}`);
  }

  const signatures = [], path = [], uniformity = readUniformityRules(specification), used = new Set();
  for (const [, level, heading, id, section] of chapter.matchAll(/^(#+) (.*?) \1 \{#([\w-]+)[^\n]*\n(.*?)(?=^#+ |(?![^]))/gms)) {
    path.splice(level.length - 1, path.length, { heading, id, stages: readStages(section) });
    const extension = path.map(({ heading }) => extensions[heading]).find(name => name) ?? null;
    const stages = path.map(({ stages }) => stages).find(stages => stages) ?? allStages;
    const limits = readLimits(section), exception = uniformity.find(({ sections }) => path.some(({ id }) => sections.includes(id)));
    for (const { code, sentences } of readVersions(section, macros)) {
      for (const [text] of code.replace(/\s+/g, ' ').matchAll(/(?:@\w+ )*\bfn .*?(?=(?: @\w+)* fn |$)/g)) {
        const [, attributes, name] = text.match(/^((?:@\w+ )*)fn (\w+)/);
        // These stand for any type, for structures and for arrays, which have no overloads that one could list.
        if (['T', 'S', 'array'].includes(name)) continue;
        // What is special about calls of it, if there is something: the rule for them, and for whom it returns the same.
        const rule = exception?.rule ?? null, uniform = exception?.subgroup.includes(name) ? 'subgroup' : exception?.result ?? 'all';
        signatures.push({ name, attributes: attributes.match(/\w+/g) ?? [], extension, stages, rule, uniform, ...readSignature(text.trim(), correct(name, sentences), limits, exception?.same[name]) });
        path.forEach(({ id }) => used.add(id).add(name));
      }
    }
  }

  const unknown = uniformity.flatMap(({ sections, subgroup, same }) => [...sections, ...subgroup, ...Object.keys(same)]).find(name => !used.has(name));
  if (unknown) throw new Error(`The specification has a rule for ${unknown}, and there is no such function.`);
  return signatures;
}

// A correction that nobody needs any more is an error.
function correct(name, sentences) {
  for (const [from, to] of Object.entries(corrections[name] ?? {})) {
    if (!sentences.includes(from)) throw new Error(`The specification does not say any more about ${name}: ${from}`);
    sentences = sentences.map(sentence => sentence === from ? to : sentence);
  }
  return sentences;
}

// In which stages a shader can use a function. The specification says this either for a whole section or for one function, and nothing if this is everywhere.
function readStages(section) {
  const text = removeMarkup(section).replace(/\s+/g, ' ');
  const [rule, ...others] = text.matchAll(/must (only|not) be used in (?:(?:a|the) (\w+(?: or \w+)*) shader stage)?/gi);
  if (!rule) return null;
  const names = rule[2]?.split(' or ') ?? [];
  if (others.length > 0 || names.length === 0 || names.some(name => !allStages.includes(name))) {
    throw new Error(`Nobody knows in which stages these functions can be used: ${text.slice(rule.index, rule.index + 200)}`);
  }
  return rule[1] === 'only' ? allStages.filter(name => names.includes(name)) : allStages.filter(name => !names.includes(name));
}

// Which values an argument can have, and whether it has to be constant. The specification has a few sentences for this, and uses them again and again.
function readLimits(section) {
  const text = removeMarkup(section).replace(/<\/?[a-z][^>]*>/g, ' ').replace(/\s+/g, ' '), limits = new Map();
  const read = (pattern, make) => [...text.matchAll(pattern)].forEach(([, name, ...numbers]) => limits.set(name, { name, isConstant: false, ...make(...numbers.map(Number)) }));
  read(/(\w+) expression must be a const-expression \(e\.g\. .*?\)\. (?:Its value|Each \1 component) must be at least (-?\d+) and at most (-?\d+)\./g, (least, most) => ({ least, most, isConstant: true }));
  read(/(\w+) must be a const-expression in the range \[(\d+), (\d+)\)/g, (least, end) => ({ least, most: end - 1, isConstant: true }));
  read(/If (\w+) is outside the range \[(\d+), (\d+)\), then/g, (least, end) => ({ least, most: end - 1 }));
  read(/If (\w+) is greater than (\d+), then/g, most => ({ least: 0, most }));
  read(/if (\w+) is a const-expression < 0/g, () => ({ least: 0, most: 0xffffffff }));
  if ([...limits.values()].filter(({ isConstant }) => isConstant).length !== [...text.matchAll(/must be a const-expression/g)].length) {
    throw new Error(`Nobody knows which values these arguments can have: ${text.match(/[^.]*must be a const-expression.*/)[0].slice(0, 200)}`);
  }
  return limits;
}

// The code with the signatures in a section, and what the specification says about the variables in it. There are tables with one description, tables with a
// description in each row, and code without any table.
function* readVersions(section, macros) {
  for (const [, table, rows, code] of section.matchAll(/<table class='data builtin'>(.*?)<\/table>|Parameterization<th>Overload\s*<\/thead>(.*?)<\/table>|^```wgsl\n(fn .*?)(?:\n\n.*?)?```/gms)) {
    if (table) {
      const code = table.match(/<xmp[^>]*>(.*?)<\/xmp>/s)?.[1] ?? '', cell = table.match(/<td[^>]*>(?:Parameterization|Preconditions)\s*<td[^>]*>(.*?)(?=<tr)/s)?.[1];
      yield { code, sentences: cell !== undefined ? readSentences(cell, macros) : code.includes('atomic<T>') ? aboutAtomics : [] };
    } else if (rows) {
      for (const [, cell, code] of rows.matchAll(/<tr[^>]*>\s*<td>(.*?)<td>\s*<xmp[^>]*>(.*?)<\/xmp>/gs)) yield { code, sentences: readSentences(cell, macros) };
    } else {
      yield { code, sentences: aboutAtomics };
    }
  }
}

// What a cell says, without its markup and its notes.
function readSentences(cell, macros) {
  const text = removeMarkup(cell.replace(/\[([A-Z]+)\]/g, (_, name) => macros[name] ?? name)).replaceAll('&lt;', '<').replaceAll('&gt;', '>');
  return text.split(/<br>|\n\s*\n/).map(part => part.replace(/\s+/g, ' ').replace(/^ |\.? $|\.$|\. \[See .*$/g, '').replace(/^access mode /, '').replace(/^([^,]*), or /, '$1 or '))
    .filter(sentence => sentence && !sentence.startsWith('Note: '));
}

// Keeps the words of links and of variables.
const removeMarkup = text => text.replace(/\[=([^\]]*)=\]|\[\[#([^\]]*)\]\]/g, (_, term, section) => (term ?? section).split(/[|/]\s*/).at(-1)).replace(/<\/?var[^>]*>|[`|]/g, '');

// The limits are for the parameters of all versions. Not every version has each of them. The last argument names a parameter that has to be the same for all
// invocations, if there is one.
function readSignature(text, sentences, limits, same) {
  const [, name, template = '', list, result = ''] = text.match(/fn (\w+)(?:<(.*?)>)?\((.*?)\) ?(?:-> (.*))?$/) ?? [];
  if (!name) throw new Error(`This is no signature: ${text}`);
  // Some lists are written as e1: T, ..., e6: T.
  const whole = list.replace(/e1 ?: (\w+), \.\.\., e(\d+) ?: \1/, (_, type, count) => Array.from({ length: +count }, (_, index) => `e${index + 1}: ${type}`).join(', '));
  const parameters = whole.split(/, (?=\w+ ?: )/).filter(parameter => parameter).map(parameter => parameter.trim().split(/ ?: /));

  const variables = {};
  for (const sentence of sentences) {
    const [, variable, choices] = sentence.match(/^(\w+) is (?:not \w+ and is )?(.*)$/) ?? [];
    // The format of a texture decides what its channels are. So the variable for these takes the place of the format.
    if (sentence === 'CF depends on the storage texel format F') Object.assign(variables, { CF: ['f32', 'i32', 'u32'], F: 'CF' });
    else if (variable) variables[variable] ??= phrases[choices] ?? choices.split(/, (?:or )?| or /);
    else if (!rules[sentence] && !others.includes(sentence)) throw new Error(`Nobody knows what this means for ${name}: ${sentence}`);
  }

  const overloads = expand([template, ...parameters.map(([, type]) => type), result].map(type => type.replaceAll(' ', '')), variables)
    .flatMap(({ types, sets, forms }) => sentences.filter(sentence => rules[sentence])
      .reduce((all, rule) => all.flatMap(sets => rules[rule]({ sets, forms })), [sets]).map(sets => finish(types, sets)));

  // Only those sentences matter that are about a variable in the signature, or in a later sentence that matters.
  const names = new Set(text.match(/\w+/g)), where = [];
  for (const sentence of sentences.toReversed()) {
    const words = sentence.match(/\w+/g);
    if (!names.has(words[0])) continue;
    words.forEach(word => names.add(word));
    where.unshift(sentence);
  }

  const tidy = text => text.trim().replace(/,(?=\S)/g, ', ').replaceAll(' : ', ': ');
  const own = parameters.flatMap(([name], argument) => limits.has(name) ? [{ argument, ...limits.get(name) }] : []);
  const sameArgument = same ? parameters.findIndex(([name]) => name === same) : null;
  if (sameArgument === -1) throw new Error(`The specification has a rule for the parameter ${same}, which ${name} does not have.`);
  return { limits: own, sameArgument, where, overloads, text: `${name}${template && `<${template}>`}(${tidy(list)})${result && ` -> ${tidy(result)}`}` };
}

// Puts choices in the place of variables, until only those are left that stand for scalar types.
function expand(types, variables, forms = {}) {
  const isSet = choices => Array.isArray(choices) && choices.every(choice => scalars.includes(choice));
  const name = Object.keys(variables).find(name => !isSet(variables[name]) && types.some(type => type.match(/\w+/g)?.includes(name)));
  if (!name) return [{ types, sets: variables, forms }];

  // Choices that differ only in the scalar type are one: out of i32, u32, vecN<i32> and vecN<u32> come T and vecN<T>, and T is i32 or u32.
  const sets = new Map();
  for (const choice of [variables[name]].flat()) {
    const [, before, scalar, after] = choice.match(/^(.*?)(\w+)(>*)$/) ?? [];
    const form = scalars.includes(scalar) ? `${before}${name}${after}` : choice;
    sets.set(form, [...sets.get(form) ?? [], ...scalars.filter(other => other === scalar)]);
  }
  return [...sets].flatMap(([form, set]) => expand(types.map(type => replace(type, name, form)), { ...variables, [name]: set }, { ...forms, [name]: form }));
}

const replace = (type, name, form) => type.replace(new RegExp(`\\b${name}\\b`, 'g'), form);

// Numbers the variables. One that can be nothing else than one type is none.
function finish(types, sets) {
  const variables = [];
  for (const name of new Set((types.join().match(/\w+/g) ?? []).filter(word => sets[word]))) {
    if (sets[name].length > 1) variables.push(sets[name]);
    types = types.map(type => replace(type, name, sets[name].length > 1 ? `$${variables.length}` : sets[name][0]));
  }
  return { variables, template: types[0], parameters: types.slice(1, -1), result: types.at(-1) };
}
