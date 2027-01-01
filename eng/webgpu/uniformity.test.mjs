// Tests for uniformity.mjs, and for what generate.mjs makes out of it. Run with: node --test eng/webgpu/uniformity.test.mjs

import assert from 'node:assert/strict';
import test from 'node:test';
import { writeTriggeringRules } from './generate.mjs';
import { readTriggeringRules, readUniformityRules, readUniformValues } from './uniformity.mjs';

// The parts of the specification that this is about, written like the real ones.
const specification = `<table class='data'>
  <caption>Filterable diagnostic triggering rules</caption>
  <thead>
    <tr><th>Filterable Triggering Rule<th>Default Severity<th>Triggering Location<th>Description
  </thead>

  <tr>
    <td><dfn noexport dfn-for="trigger">derivative_uniformity</dfn>
    <td>[=severity/error=]
    <td>Something.
    <td>Something else.

  <tr>
    <td><dfn noexport dfn-for="trigger">subgroup_uniformity</dfn>
    <td>[=severity/error=]
    <td>Something.
    <td>Something else.
</table>

Here is the list of exceptions:
- A call to a function in [[#sync-builtin-functions]]:
    - Has a [=function tag=] of [=NoRestriction=].
    - Has a [=call site tag=] of:
        - [=CallSiteRequiredToBeUniform.S|CallSiteRequiredToBeUniform.error=], with [=potential-trigger-set=]
            consisting of an unnamed [=diagnostic/triggering rule=]
            if [=language_extension/subgroup_uniformity=] is not supported or
            the [=uniformity scope=] is not subgroup.
        - [=CallSiteNoRestriction=] otherwise.
    - Additionally if [=language_extension/subgroup_uniformity=] is not
        supported or the [=uniformity scope=] is not subgroup, for a
        call to [[#workgroupUniformLoad-builtin|workgroupUniformLoad]],
        the parameter \`p\` has a [=parameter tag=] of [=ParameterRequiredToBeUniform.S|ParameterRequiredToBeUniform.error=],
        with [=potential-trigger-set=] consisting of an unnamed [=diagnostic/triggering rule=].
- A call to a function in
    [[#derivative-builtin-functions]], and [[#texturesample]]:
    - Has a [=function tag=] of [=ReturnValueMayBeNonUniform=].
    - Has a [=call site tag=] as follows:
        - If [=language_extension/subgroup_uniformity=] is not supported or the [=uniformity scope=] is not subgroup
            - If there is no such *DF*,
                the call site tag is [=CallSiteRequiredToBeUniform.S|CallSiteRequiredToBeUniform.error=], with [=potential-trigger-set=]
                consisting of a [=trigger/derivative_uniformity=] element.
        - [=CallSiteNoRestriction=] otherwise.
- A call to [[#textureload]]:
    - Has a [=call site tag=] of [=CallSiteNoRestriction=]
    - Has a [=function tag=] as follows:
        - [=ReturnValueMayBeNonUniform=] if the argument corresponding to the \`t\` parameter
            is a [=type/read-write storage texture=]
        - [=NoRestriction=] otherwise
- A call to a function in
    [[#subgroup-builtin-functions]] or [[#quad-builtin-functions]]:
    - Has a [=function tag=] of:
        - [=NoRestriction=] if the [=uniformity scope=] is subgroup and the function is one of the following:
            - [[#subgroupadd-builtin|subgroupAdd]]
            - [[#subgroupall-builtin|subgroupAll]]
        - [=ReturnValueMayBeNonUniform=] otherwise
    - Let *DF* be the [=nearest enclosing diagnostic filter=] for the call site location and triggering rule [=trigger/subgroup_uniformity=]
    - Has a [=call site tag=] as follows:
        - If [=language_extension/subgroup_uniformity=] is not supported or the [=uniformity scope=] is subgroup then:
            - If there is no such *DF*,
                the call site tag is [=CallSiteRequiredToBeUniform.S|CallSiteRequiredToBeUniform.error=], with [=potential-trigger-set=]
                consisting of a [=trigger/subgroup_uniformity=] element.
        - [=CallSiteNoRestriction=] otherwise.
    - Additionally for the case of a call to [[#subgroupshuffleup-builtin|subgroupShuffleUp]] or [[#subgroupshuffledown-builtin|subgroupShuffleDown]],
        the parameter \`delta\` has a [=parameter tag=] of:
        - If [=language_extension/subgroup_uniformity=] is not supported or the [=uniformity scope=] is subgroup then:
            - If there is no such *DF*,
                the parameter tag is [=ParameterRequiredToBeUniform.S|ParameterRequiredToBeUniform.error=], with [=potential-trigger-set=]
                    consisting of a [=trigger/subgroup_uniformity=] element.
        - [=NoRestriction=] otherwise.

Note: This is about something else.

The following built-in input variables are considered uniform:
- [=built-in values/workgroup_id=]
- [=built-in values/subgroup_size=] when used in a [=compute shader stage=]

At [=subgroup uniformity scope=], the following built-in
input variables are also considered uniform:
- [=built-in values/subgroup_id=]

All other ones (see [=built-in values=]) are considered non-uniform.
`;

// One change in the text. It has to be there exactly once.
const change = (from, to) => {
  assert.equal(specification.split(from).length, 2, `The sample has to have this once: ${from}`);
  return specification.replace(from, () => to);
};

test('the rules that have a name are read out of their table', () => {
  assert.deepEqual(readTriggeringRules(specification), ['derivative_uniformity', 'subgroup_uniformity']);
  assert.throws(() => readTriggeringRules(change('derivative_uniformity</dfn>\n    <td>[=severity/error=]', 'derivative_uniformity</dfn>\n    <td>[=severity/warning=]')), /The table of triggering rules has something else than expected: derivative_uniformity, \[=severity\/warning=\]/);
  assert.throws(() => readTriggeringRules(change('subgroup_uniformity</dfn>', 'subgroup uniformity</dfn>')), /something else than expected: subgroup uniformity, /);
  assert.throws(() => readTriggeringRules(change('Filterable diagnostic triggering rules', 'Rules')), /Expected one table of triggering rules/);
});

test('an exception has its sections, its rule, what the functions return, and what has to be the same for them', () => {
  assert.deepEqual(readUniformityRules(specification), [
    { sections: ['sync-builtin-functions'], rule: 'synchronization', result: 'all', subgroup: [], same: { workgroupUniformLoad: 'p' } },
    { sections: ['derivative-builtin-functions', 'texturesample'], rule: 'derivative_uniformity', result: 'none', subgroup: [], same: {} },
    { sections: ['textureload'], rule: null, result: 'all', subgroup: [], same: {} },
    {
      sections: ['subgroup-builtin-functions', 'quad-builtin-functions'], rule: 'subgroup_uniformity', result: 'none', subgroup: ['subgroupAdd', 'subgroupAll'],
      same: { subgroupShuffleUp: 'delta', subgroupShuffleDown: 'delta' },
    },
  ]);
});

test('whatever the specification says in other words about these functions is an error', () => {
  for (const [from, to, problem] of [
    ['Here is the list of exceptions:', 'These are the exceptions:', /Expected one list of functions with rules of their own/],
    ['- A call to [[#textureload]]:', '- A call to textureLoad:', /Nobody knows which functions this is about: - Has a call site tag of CallSiteNoRestriction/],
    ['consisting of a [=trigger/derivative_uniformity=] element.', 'consisting of something.', /Nobody knows which rule this is: /],
    ['consisting of a [=trigger/derivative_uniformity=] element.', 'consisting of an unnamed rule or consisting of a [=trigger/derivative_uniformity=] element or consisting of a [=trigger/other=] element.', /Nobody knows which rule this is: /],
    ['the [=uniformity scope=] is not subgroup\n            - If', 'the [=uniformity scope=] is subgroup\n            - If', /Nobody knows which invocations this is about: /],
    ['is not supported or the [=uniformity scope=] is not subgroup\n            - If', 'is missing\n            - If', /Nobody knows which invocations this is about: /],
    ['is a [=type/read-write storage texture=]', 'is a [=type/write-only storage texture=]', /Nobody knows what these functions return: /],
    ['    - Has a [=function tag=] of [=ReturnValueMayBeNonUniform=].\n', '', /Nobody knows what these functions return: /],
    ['the parameter `p` has a [=parameter tag=] of', 'the first parameter needs', /Nobody knows which arguments have to be the same: /],
  ]) assert.throws(() => readUniformityRules(change(from, to)), problem, to);
});

test('the built-in values that are uniform are read with the stage for which they are', () => {
  assert.deepEqual(readUniformValues(specification), { all: [{ name: 'workgroup_id', stage: null }, { name: 'subgroup_size', stage: 'compute' }], subgroup: [{ name: 'subgroup_id', stage: null }] });
  assert.throws(() => readUniformValues(change('- [=built-in values/workgroup_id=]', '- workgroup_id')), /The list of uniform built-in values has something else than expected: - workgroup_id/);
  assert.throws(() => readUniformValues(change('when used in a [=compute shader stage=]', 'sometimes')), /something else than expected: - \[=built-in values\/subgroup_size=\] sometimes/);
  assert.throws(() => readUniformValues(change('All other ones (see', 'The others (see')), /Expected one list of uniform built-in values/);
});

test('each rule is in the table for the compiler, and every rule of a function is there', () => {
  // All the sections that have exceptions, with one function in each.
  const chapter = ['sync-builtin-functions:workgroupUniformLoad:p', 'derivative-builtin-functions:dpdx:p', 'texturesample:textureSample:p', 'textureload:textureLoad:t', 'quad-builtin-functions:subgroupAll:e']
    .concat(['subgroupAdd', 'subgroupShuffleUp', 'subgroupShuffleDown'].map(name => `subgroup-builtin-functions:${name}:delta`))
    .map(text => text.split(':')).map(([section, name, parameter]) => `## Some functions ## {#${section}}\n\n### \`${name}\` ### {#${name}-builtin}\n\n\`\`\`wgsl\nfn ${name}(${parameter} : T) -> T\n\`\`\`\n`).join('\n');
  const all = text => ({ wgsl: `${text}\n# Built-in Functions # {#builtin-functions}\n\nThe address space \`AS\` of the \`atomic_ptr\` must be either storage or workgroup.\n\nT must be either u32 or i32.\n\n${chapter}\n# Grammar # {#grammar}\n` });
  const text = writeTriggeringRules(all(specification));
  for (const line of ['    Synchronization,', '    DerivativeUniformity, // derivative_uniformity', '        (TriggeringRule.SubgroupUniformity, "subgroup_uniformity"),']) assert.ok(text.includes(`${line}\n`), `${line}\n${text}`);
  assert.throws(() => writeTriggeringRules(all(change('<dfn noexport dfn-for="trigger">subgroup_uniformity</dfn>', 'subgroups'))), /The rule for subgroup\w+ is subgroup_uniformity, and there is no such rule\./);
});
