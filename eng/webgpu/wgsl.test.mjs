import assert from 'node:assert/strict';
import test from 'node:test';
import { writeBuiltInValues, writeExtensions, writeNameCharacters, writePredeclared, writeVocabulary } from './generate.mjs';
import {
  readBuiltInValues, readExtensions, readKeywords, readLanguageExtensions, readPredeclared, readProperty, readReservedWords, readSigns, readUnicodeVersion,
} from './wgsl.mjs';

// A specification as small as it can be: written like the real one, with a few entries of each kind.
const specification = `The [[#keyword-summary]] has all keywords.

The form of an identifier is based on the
[[!UnicodeVersion14|Unicode Version 14.0.0]],
with the following elaborations.

## Keyword Summary ## {#keyword-summary}

* <dfn for=syntax_kw noexport>\`alias\`</dfn>
* <dfn for=syntax_kw noexport>\`const_assert\`</dfn>

## Reserved Words ## {#reserved-words}

The following are reserved words:

## Syntactic Tokens ## {#syntactic-tokens}

A <dfn>syntactic token</dfn> is a sequence of special code points, used:
* to spell an expression operator, or
* as punctuation: to group, sequence, or separate other grammar elements.

The [=syntactic tokens=] are:

* <dfn for=syntax_sym lt='and_and' noexport>\`'&&'\` (Code points: \`U+0026\` \`U+0026\`)</dfn>
* <dfn for=syntax_sym lt='less_than' noexport>\`'<'\` (Code point: \`U+003C\`)</dfn> (also <dfn for=syntax_sym lt='_less_than' noexport>\`_less_than\`</dfn> for template disambiguation)
* <dfn for=syntax_sym lt='underscore' noexport>\`'_'\` (Code point: \`U+005F\`)</dfn>
* <dfn for=syntax_sym lt='_template_args_end' noexport>\`_template_args_end\`</dfn>
    * Text:  \`'>'\` (Code point: \`U+003E\`)
* <dfn for=syntax_sym lt='_template_args_start' noexport>\`_template_args_start\`</dfn>
    * Text: \`'<'\` (Code point: \`U+003C\`)
* <dfn for=syntax_sym lt='_disambiguate_template' noexport>\`_disambiguate_template\`</dfn>
    * Text: None

# Built-in Functions # {#builtin-functions}

* <dfn for=syntax_kw noexport>\`not_a_keyword\`</dfn>
`;

const reservedWords = `<div class='syntax' noexport='true'>
  <dfn for=syntax>_reserved</dfn> :

    | \`'NULL'\`   <!-- HLSL -->

    | \`'co_await'\`   <!-- C++ -->

    | \`'wgsl'\`
</div>
`;

const extensions = `### Enable Extensions ### {#enable-extensions-sec}

<table class='data'>
  <caption>Enable-extensions</caption>
  <thead>
    <tr><th>WGSL enable-extension
        <th>WebGPU {{GPUFeatureName}}
        <th>Description
  </thead>
  <tr><td><dfn noexport dfn-for="extension">\`f16\`</dfn>
      <td>[[WebGPU#shader-f16|"shader-f16"]]
      <td>The [=f16=] type is valid to use.
  <tr><td><dfn noexport dfn-for="extension">\`clip_distances\`</dfn>
      <td>{{GPUFeatureName/"clip-distances"}}
      <td>Another one of "these".
</table>

### Language Extensions ### {#language-extensions-sec}

<table class='data'>
  <caption>Language extensions</caption>
  <thead>
    <tr><th style="width:30%">WGSL language extension
        <th>Description
  </thead>
  <tr><td><dfn for="language_extension">linear_indexing</dfn>
      <td>Some text.
  <tr><td><dfn for="language_extension">packed_4x8_integer_dot_product</dfn>
      <td>
      More text.
</table>
`;

const webgpu = `<script type=idl>
enum GPUFeatureName {
    "clip-distances",
    "shader-f16",
};
</script>
`;

const names = `### Vector Types ### {#vector-types}

WGSL also [=predeclared|predeclares=] the following [=type aliases=]:

<table class='data'>
  <thead>
    <tr><th>Predeclared alias<th>Original type<th>Restrictions
  </thead>
  <tr>
      <td><dfn noexport>vec2i</dfn>
      <td>vec2&lt;i32&gt;
      <td>
  <tr>
      <td><dfn noexport>vec2h</dfn>
      <td>vec2&lt;f16&gt;
      <td>Requires the [=extension/f16|f16 extension=].
</table>

### Matrix Types ### {#matrix-types}

WGSL also [=predeclared|predeclares=] the following [=type aliases=]:

<table class='data'>
  <tr><th>Predeclared alias<th>Original type<th>Restrictions
  <tr><td><dfn noexport>mat2x2f</dfn> <td>mat2x2&lt;f32&gt; <td>
</table>

## Buffer Types ## {#buffer-types}

<table class='data'>
  <tr><th>Type<th>Description
  <tr><td algorithm="fixed-size buffer type">buffer&lt;|N|&gt;<td>One with a size.
  <tr><td>buffer<td>One without.
</table>

### Predeclared enumerants ### {#predeclared-enumerants}

<table class=data>
  <tr><th>Enumeration<br>(Cannot be spelled in WGSL)<th>Predeclared enumerant<th>Required language extension
  <tr><td rowspan=2>[=access mode=]<td>[=access/read=]<td rowspan=2>
  <tr><td>[=access/read_write=]
  <tr><td rowspan=1>[=address space=]

      Note: The \`handle\` address space is never written in a WGSL source.
      <td>[=address spaces/function=]<td>
  <tr><td>[=texel format=]
      <td>[=texel format/rgba8unorm=]<td>
</table>

## Predeclared Types and Type-Generators Summary ## {#predeclared-types}

The [=predeclared=] [=types=] that can be spelled in WGSL source are:
* [=bool=]
* [=type/sampler=]

WGSL also predeclares the return types for some functions.

<table class=data>
  <tr><th>Predeclared type-generator<th>Cross-reference
  <tr><td>array<td rowspan=2>See [[#array-types]]
  <tr><td>vec2
</table>

## Address Spaces ## {#address-space}

<table class='data'>
  <tr><th>Address space<th>Notes
  <tr><td><dfn noexport dfn-for="address spaces">function</dfn><td>
  <tr><td><dfn noexport dfn-for="address spaces">immediate</dfn><td>
  <tr><td><dfn noexport dfn-for="address spaces">handle</dfn><td>
</table>

# Built-in Functions # {#builtin-functions}

Some text about \`functions\`.

## Constructor Built-in Functions ## {#constructor-builtin-function}

#### \`array\` #### {#array-builtin}

## Numeric Built-in Functions ## {#numeric-builtin-functions}

### \`abs\` ### {#abs-float-builtin}

### \`extractBits\` (signed) ### {#extractBits-signed-builtin}

### \`extractBits\` (unsigned) ### {#extractBits-unsigned-builtin}

### Atomic Read-modify-write Functions ### {#atomic-rmw}

#### \`atomicAdd\` #### {#atomic-add}

# Grammar # {#grammar}

### \`not_a_function\` ### {#not-a-function}
`;

const builtInValues = `#### Built-in Inputs and Outputs #### {#builtin-inputs-outputs}

<table class='data'>
  <caption>Built-in input and output values</caption>
  <thead>
    <tr><th>Name<th>Stage<th>Direction<th>Type<th>[=Extension=]
  </thead>
  <tr><td>[=built-in values/clip_distances=]
      <td>vertex
      <td>output
      <td>array&lt;f32, N&gt; (\`N\` &le; \`8\`)
      <td>[=extension/clip_distances=]
  <tr><td rowspan=2>[=built-in values/position=]
      <td>vertex
      <td>output
      <td>vec4&lt;f32&gt;
      <td rowspan=3>
  <tr>
      <td>fragment
      <td>input
      <td>vec4&lt;f32&gt;
  <tr><td>[=built-in values/front_facing=]
      <td>fragment
      <td>input
      <td>bool
  <tr><td>[=built-in values/workgroup_index=]
      <td>compute
      <td>input
      <td>u32
      <td>[=language_extension/linear_indexing=]
  <tr><td rowspan=2>[=built-in values/subgroup_id=]
      <td>compute
      <td>input
      <td>u32
      <td rowspan=2>[=extension/subgroups=] and [=language_extension/subgroup_id=]
  <tr>
      <td>fragment
      <td>input
      <td>u32
</table>

The following built-in input variables are considered uniform:
- [=built-in values/workgroup_index=]
- [=built-in values/subgroup_id=] when used in a [=compute shader stage=]

At [=subgroup uniformity scope=], the following built-in
input variables are also considered uniform:
- [=built-in values/position=]

All other ones (see [=built-in values=]) are considered non-uniform.
`;

const unicode = `# DerivedCoreProperties-14.0.0.txt
# Derived Property: XID_Start

0041..005A    ; ID_Start
0041..005A    ; XID_Start
0061..007A    ; XID_Start
00AA          ; XID_Start
00AB..00AC    ; XID_Start
10C00..10C48  ; XID_Start

0030..0039    ; XID_Continue
`;

function change(text, from, to) {
  assert.equal(text.split(from).length, 2, from);
  return text.replace(from, to);
}

test('words and signs are read out of their sections, and whatever else is there is an error', () => {
  assert.deepEqual(readKeywords(specification), ['alias', 'const_assert']);
  assert.deepEqual(readSigns(specification), [{ name: 'and_and', text: '&&' }, { name: 'less_than', text: '<' }, { name: 'underscore', text: '_' }]);
  assert.deepEqual(readReservedWords(reservedWords), ['NULL', 'co_await', 'wgsl']);

  assert.throws(() => readKeywords(change(specification, '## Keyword Summary ##', '## Keywords ##')), /Expected one section "Keyword Summary" in the specification, and found 0\./);
  assert.throws(() => readKeywords(change(specification, '`alias`</dfn>', '`alias`</dfn> (deprecated)')), /"Keyword Summary" has something else than expected: .*alias.*deprecated/);
  assert.throws(() => readSigns(change(specification, "`'&&'`", '`&&`')), /"Syntactic Tokens" has something else than expected: .*and_and/);
  assert.throws(() => readSigns(change(specification, "lt='_disambiguate_template' noexport>`_disambiguate_template`", "lt='_other' noexport>`_other`")), /other tokens that are not written in a module than expected: .*_other/);
  assert.throws(() => readReservedWords(change(reservedWords, "`'co_await'`", "`'co-await'`")), /something else than expected: .*co-await/);
  assert.throws(() => readReservedWords(''), /something else than expected: nothing/);
});

test('extensions are read out of their tables, those to enable with the feature that a device needs', () => {
  assert.deepEqual(readExtensions(extensions), [{ name: 'f16', feature: 'shader-f16' }, { name: 'clip_distances', feature: 'clip-distances' }]);
  assert.deepEqual(readLanguageExtensions(extensions), ['linear_indexing', 'packed_4x8_integer_dot_product']);

  assert.throws(() => readExtensions(change(extensions, '`f16`', 'f16')), /The table of extensions has something else than expected: f16, /);
  assert.throws(() => readExtensions(change(extensions, '|"shader-f16"]]', '|shader-f16]]')), /The table of extensions has something else than expected: `f16`, /);
  assert.throws(() => readLanguageExtensions(change(extensions, 'linear_indexing', 'linear indexing')), /The table of language extensions has something else than expected: linear indexing/);
});

test('each extension has a flag of its own, and needs a feature that there is', () => {
  const text = writeExtensions({ webgpu, wgsl: extensions });
  for (const line of ['    F16 = 1 << 0, // f16', '    ClipDistances = 1 << 1, // clip_distances', '        (Extensions.ClipDistances, "clip_distances", "clip-distances"),', '        "packed_4x8_integer_dot_product",']) {
    assert.ok(text.includes(`${line}\n`), line);
  }

  assert.throws(() => writeExtensions({ webgpu: change(webgpu, 'shader-f16', 'f16'), wgsl: extensions }), /The extension f16 needs the feature shader-f16, and WebGPU has no such feature\./);
});

test('the names that WGSL declares itself are gathered from everywhere, and whatever does not look like a name is an error', () => {
  assert.deepEqual(readPredeclared(names), {
    Type: ['bool', 'sampler'], TypeGenerator: ['array', 'vec2', 'buffer'], TypeAlias: ['vec2i', 'vec2h', 'mat2x2f'], AccessMode: ['read', 'read_write'],
    AddressSpace: ['function', 'immediate'], TexelFormat: ['rgba8unorm'], Function: ['abs', 'extractBits', 'atomicAdd'],
  });

  assert.throws(() => readPredeclared(change(names, '* [=bool=]', '* [=bool=] or so')), /This is no name: \[=bool=\] or so/);
  assert.throws(() => readPredeclared(change(names, 'WGSL also predeclares the', 'WGSL has the')), /Expected one list of types/);
  assert.throws(() => readPredeclared(change(names, '### `abs` ###', '### `abs` (float) ###')), /This is no heading for a function: `abs` \(float\)/);
  assert.throws(() => readPredeclared(change(names, '# Built-in Functions #', '# Functions #')), /Expected one chapter on functions/);
});

test('each name that WGSL declares itself has one kind, and there is something of each kind', () => {
  const text = writePredeclared({ wgsl: names });
  for (const line of ['    TypeAlias,', '        "array" or "vec2" or "buffer"\n            => PredeclaredKind.TypeGenerator,', '        "function" or "immediate"\n            => PredeclaredKind.AddressSpace,']) {
    assert.ok(text.includes(`${line}\n`), line);
  }

  // As soon as the summary has this one as well, nothing has to be added to it.
  assert.throws(() => writePredeclared({ wgsl: change(names, '<tr><td>vec2\n', '<tr><td>buffer\n') }), /WGSL would declare buffer twice\./);
  assert.throws(() => writePredeclared({ wgsl: change(names, '[=texel format=]', '[=texel=]') }), /There is nothing of the kind TexelFormat\./);
});

test('a built-in value has one entry with all its stages, and a type that the compiler has as well', () => {
  const plain = { extension: null, inputs: [], outputs: [], uniform: [], uniformInSubgroup: [] };
  assert.deepEqual(readBuiltInValues(builtInValues), [
    { ...plain, name: 'clip_distances', type: 'array&lt;f32, N&gt; (`N` &le; `8`)', extension: 'clip_distances', outputs: ['vertex'] },
    { ...plain, name: 'position', type: 'vec4&lt;f32&gt;', inputs: ['fragment'], outputs: ['vertex'], uniformInSubgroup: ['fragment'] }, { ...plain, name: 'front_facing', type: 'bool', inputs: ['fragment'] },
    { ...plain, name: 'workgroup_index', type: 'u32', inputs: ['compute'], uniform: ['compute'] }, { ...plain, name: 'subgroup_id', type: 'u32', extension: 'subgroups', inputs: ['compute', 'fragment'], uniform: ['compute'] },
  ]);
  const text = writeBuiltInValues({ wgsl: builtInValues });
  for (const line of [
    'new("clip_distances", new ArrayType(new ScalarType(Scalars.F32), new Count(8, null)), Outputs: ShaderStages.Vertex, Extension: Extensions.ClipDistances),',
    'new("position", new VectorType(4, Scalars.F32), Inputs: ShaderStages.Fragment, Outputs: ShaderStages.Vertex, UniformInSubgroup: ShaderStages.Fragment),', 'new("front_facing", new ScalarType(Scalars.Bool), Inputs: ShaderStages.Fragment),',
    'new("subgroup_id", new ScalarType(Scalars.U32), Inputs: ShaderStages.Fragment | ShaderStages.Compute, Extension: Extensions.Subgroups, Uniform: ShaderStages.Compute),',
  ]) assert.ok(text.includes(`        ${line}\n`), `${line}\n${text}`);

  for (const [from, to] of [
    ['[=built-in values/front_facing=]', 'front_facing'], ['<td>compute\n      <td>input\n      <td>u32\n      <td>[=l', '<td>mesh\n      <td>input\n      <td>u32\n      <td>[=l'], ['<td>input\n      <td>bool', '<td>both\n      <td>bool'],
    ['<td>[=extension/clip_distances=]', '<td>[=feature/clip_distances=]'], ['<td>input\n      <td>vec4&lt;f32&gt;', '<td>input\n      <td>vec4&lt;f16&gt;'],
  ]) assert.throws(() => readBuiltInValues(change(builtInValues, from, to)), /The table of built-in values has something else than expected: /, to);
  assert.throws(() => writeBuiltInValues({ wgsl: change(builtInValues, '<td>bool', '<td>mat2x2&lt;f32&gt;') }), /The compiler has nothing for front_facing with the type mat2x2&lt;f32&gt;\./);

  // Only what a shader gets can be the same for all invocations.
  assert.throws(() => readBuiltInValues(change(builtInValues, '- [=built-in values/workgroup_index=]', '- [=built-in values/workgroup_id=]')), /No shader gets workgroup_id, but the specification says that it is uniform\./);
  assert.throws(() => readBuiltInValues(change(builtInValues, '- [=built-in values/workgroup_index=]', '- [=built-in values/clip_distances=]')), /No shader gets clip_distances, but the specification says that it is uniform\./);
  assert.throws(() => readBuiltInValues(change(builtInValues, 'in a [=compute shader stage=]', 'in a [=vertex shader stage=]')), /No shader gets subgroup_id in the stage vertex, but the specification says that it is uniform\./);
});

test('the version of Unicode is the one that the text on identifiers names', () => {
  assert.equal(readUnicodeVersion(specification), '14.0.0');
  assert.throws(() => readUnicodeVersion(change(specification, '[[!UnicodeVersion14|', '[[!Unicode|')), /Expected one version of Unicode/);
});

test('a property is read as a list of borders, in which neighbours are one', () => {
  assert.deepEqual(readProperty(unicode, '14.0.0', 'XID_Start'), [0x41, 0x5B, 0x61, 0x7B, 0xAA, 0xAD, 0x10C00, 0x10C49]);
  assert.deepEqual(readProperty(unicode, '14.0.0', 'XID_Continue'), [0x30, 0x3A]);

  assert.throws(() => readProperty(unicode, '15.0.0', 'XID_Start'), /not the file of Unicode 15\.0\.0/);
  assert.throws(() => readProperty(unicode, '14.0.0', 'Math'), /nothing for Math/);
  assert.throws(() => readProperty(change(unicode, '0061..007A', '0051..007A'), '14.0.0', 'XID_Start'), /not in order here: 0051\.\.007A/);
  assert.throws(() => readProperty(change(unicode, '00AB..00AC', '00AC..00AB'), '14.0.0', 'XID_Start'), /not in order here: 00AC\.\.00AB/);
});

test('the vocabulary has each word once, and finds the longest sign first', () => {
  const text = writeVocabulary({ wgsl: change(specification, "* <dfn for=syntax_sym lt='and_and'", "* <dfn for=syntax_sym lt='and' noexport>`'&'`</dfn>\n* <dfn for=syntax_sym lt='and_and'"), reservedWords });
  for (const line of ['    ConstAssert, // const_assert', '    LessThan, // <', '        "const_assert" => TokenKind.ConstAssert,', '        or "co_await"', '        or "wgsl";']) {
    assert.ok(text.includes(`${line}\n`), line);
  }
  assert.ok(text.indexOf("['&', '&', ..] => (TokenKind.AndAnd, 2),") < text.indexOf("['&', ..] => (TokenKind.And, 1),"));
  // The other way round, a sign of a template list has the text of the sign that it looks like.
  for (const [kind, sign] of [['ConstAssert', 'const_assert'], ['AndAnd', '&&'], ['TemplateArgsStart', '<']]) assert.ok(text.includes(`        TokenKind.${kind} => "${sign}",\n`), kind);

  assert.throws(() => writeVocabulary({ wgsl: specification, reservedWords: change(reservedWords, 'NULL', 'wgsl') }), /has the word wgsl twice/);
  assert.throws(() => writeVocabulary({ wgsl: specification, reservedWords: change(reservedWords, 'NULL', 'alias') }), /has the word alias twice/);
  assert.throws(() => writeVocabulary({ wgsl: change(specification, '`alias`', '`end`'), reservedWords }), /TokenKind would have End twice/);
});

test('the characters of names are written only if they are of the right version', () => {
  const text = writeNameCharacters({ wgsl: specification, unicode }, { unicode: { version: '14.0.0' } });
  assert.ok(text.includes('0x41, 0x5B, 0x61, 0x7B, 0xAA, 0xAD, 0x10C00, 0x10C49,\n'), text);
  assert.throws(() => writeNameCharacters({ wgsl: specification, unicode }, { unicode: { version: '15.0.0' } }), /WGSL goes by Unicode 14\.0\.0, and pins\.json has 15\.0\.0\./);
});
