import assert from 'node:assert/strict';
import test from 'node:test';
import { writeExtensions, writeNameCharacters, writeVocabulary } from './generate.mjs';
import { readExtensions, readKeywords, readLanguageExtensions, readProperty, readReservedWords, readSigns, readUnicodeVersion } from './wgsl.mjs';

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
