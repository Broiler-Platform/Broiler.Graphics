// Reads what the specification of WGSL says about invocations that take different ways: which functions all of them have to call together, and which values are
// the same for all of them. Whatever does not look as expected is an error.

import { only, readFirstTable } from './specification.mjs';

// The rules whose findings a module can make less bad, or silence.
export function readTriggeringRules(specification) {
  const [table] = only([...specification.matchAll(/^<table class='data'>\n *<caption>Filterable diagnostic triggering rules<\/caption>.*?<\/table>/gms)], 'table of triggering rules');
  return readFirstTable(table).slice(1).map(([name, severity]) => {
    if (!/^\w+$/.test(name) || severity !== '[=severity/error=]') throw new Error(`The table of triggering rules has something else than expected: ${name}, ${severity}`);
    return name;
  });
}

// Keeps the words of links.
const removeMarkup = text => text.replace(/\[=([^\]]*)=\]|\[\[#([^\]]*)\]\]/g, (_, term, section) => (term ?? section).split(/[|/]\s*/).at(-1)).replace(/[`*]/g, '').replace(/\s+/g, ' ').trim();

// What the specification says about the results of functions, and what this means: even if all invocations give the same arguments, they get the same for 'all' of
// them, or 'none' of them can rely on that. The functions that the last text names give at least the same to all invocations of a subgroup.
const results = [
  [/^of NoRestriction\.$/, 'all'],
  [/^of ReturnValueMayBeNonUniform\.$/, 'none'],
  // The compiler looks at the type of the texture itself.
  [/^as follows: - ReturnValueMayBeNonUniform if the argument corresponding to the t parameter is a read-write storage texture - NoRestriction otherwise$/, 'all'],
  [/^of: - NoRestriction if the uniformity scope is subgroup and the function is one of the following: - ((?:\w+ - )+)ReturnValueMayBeNonUniform otherwise$/, 'none'],
];

// The functions for which the specification makes exceptions. Each entry has the sections that describe them, the rule for them, what they return, the functions of
// which a subgroup gets the same, and the parameters that have to be the same for all invocations. Functions without an exception have no rule, and what they return
// depends only on their arguments.
export function readUniformityRules(specification) {
  const [, list] = only([...specification.matchAll(/^Here is the list of exceptions:\n((?:- .*\n(?: .*\n)*)+)/gm)], 'list of functions with rules of their own');
  return list.split(/^(?=- )/m).map(item => {
    const [, head, body] = item.match(/^- A call to (.*?):\n(.*)$/s) ?? [], text = removeMarkup(body ?? item);
    const fail = what => { throw new Error(`Nobody knows ${what}: ${text.slice(0, 300)}`); };
    const sections = [...(head ?? '').matchAll(/\[\[#([\w-]+)\]\]/g)].map(([, section]) => section);
    if (sections.length === 0) fail('which functions this is about');

    const rules = new Set([...text.matchAll(/consisting of (?:a (\w+) element|an unnamed triggering rule)/g)].map(([, name]) => name ?? 'synchronization'));
    const needs = /\w+RequiredToBeUniform/.test(text);
    if (rules.size !== (needs ? 1 : 0)) fail('which rule this is');
    const [rule = null] = rules;
    // The compiler knows itself which invocations each rule is about.
    const isForSubgroups = [...text.matchAll(/not supported or the uniformity scope is (not )?subgroup/g)].map(([, not]) => !not);
    if (needs && isForSubgroups.length === 0 || isForSubgroups.some(is => is !== (rule === 'subgroup_uniformity'))) fail('which invocations this is about');

    const about = text.match(/- Has a function tag (.*?)(?= - (?:Has|Let|Additionally) |$)/)?.[1] ?? '';
    const [form, result] = results.find(([form]) => form.test(about)) ?? fail('what these functions return');

    const parameters = [...text.matchAll(/- Additionally .*?for (?:the case of )?a call to (\w+(?: or \w+)*), the parameter (\w+) has a parameter tag of:? .*?ParameterRequiredToBeUniform/g)];
    if (parameters.length !== text.split('- Additionally ').length - 1) fail('which arguments have to be the same');
    return {
      sections, rule, result, subgroup: about.match(form)[1]?.split(' - ').slice(0, -1) ?? [],
      same: Object.fromEntries(parameters.flatMap(([, names, parameter]) => names.split(' or ').map(name => [name, parameter]))),
    };
  });
}

// The built-in values that are the same for all invocations of a workgroup or of a draw, and those that are the same at least for a subgroup. If the specification
// names a stage for this, they have it with them.
export function readUniformValues(specification) {
  const text = /^The following built-in input variables are considered uniform:\n((?:- .*\n)+)\nAt \[=subgroup uniformity scope=\], the following built-in\ninput variables are also considered uniform:\n((?:- .*\n)+)\nAll other ones /gm;
  const [all, subgroup] = only([...specification.matchAll(text)], 'list of uniform built-in values').slice(1).map(list => list.trimEnd().split('\n').map(line => {
    const [, name, stage = null] = line.match(/^- \[=built-in values\/(\w+)=\](?: when used in a \[=(\w+) shader stage=\])?$/) ?? [];
    if (!name) throw new Error(`The list of uniform built-in values has something else than expected: ${line}`);
    return { name, stage };
  }));
  return { all, subgroup };
}
