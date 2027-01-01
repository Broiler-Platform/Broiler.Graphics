// Tests for functions.mjs, and for what generate.mjs makes out of it. Run with: node --test eng/webgpu/functions.test.mjs

import assert from 'node:assert/strict';
import test from 'node:test';
import { readSignatures } from './functions.mjs';
import { writeFunctionNames, writeFunctions } from './generate.mjs';

// A chapter that has each form in which the specification describes functions.
const chapter = `Text Macro: INT i32 or u32
Text Macro: ALLNUMERICDECL S is AbstractInt, AbstractFloat, i32, u32, f32, or f16<br>T is S, or vecN&lt;S&gt;
Text Macro: FLOATSCALAR [=AbstractFloat=], [=f16=], or [=f32=]

Here is the list of exceptions:
- A call to a function in [[#sync-builtin-functions]]:
    - Has a [=function tag=] of [=NoRestriction=].
    - Has a [=call site tag=] of [=CallSiteRequiredToBeUniform.S=], consisting of an unnamed [=diagnostic/triggering rule=]
        if it is not supported or the [=uniformity scope=] is not subgroup.
    - Additionally for a call to [[#workgroupUniformLoad-builtin|workgroupUniformLoad]], the parameter \`p\` has a [=parameter tag=] of [=ParameterRequiredToBeUniform.S=].
- A call to a function in [[#texturegather]]:
    - Has a [=function tag=] of [=ReturnValueMayBeNonUniform=].
    - Has a [=call site tag=] of [=CallSiteRequiredToBeUniform.S=], consisting of a [=trigger/derivative_uniformity=] element
        if it is not supported or the [=uniformity scope=] is not subgroup.
- A call to a function in [[#subgroup-builtin-functions]]:
    - Has a [=function tag=] of:
        - [=NoRestriction=] if the [=uniformity scope=] is subgroup and the function is one of the following:
            - [[#subgroupadd-builtin|subgroupAdd]]
        - [=ReturnValueMayBeNonUniform=] otherwise
    - Has a [=call site tag=] of [=CallSiteRequiredToBeUniform.S=], consisting of a [=trigger/subgroup_uniformity=] element
        if it is not supported or the [=uniformity scope=] is subgroup.
    - Additionally for the case of a call to [[#subgroupshuffle-builtin|subgroupShuffle]], the parameter \`delta\` has a [=parameter tag=] of [=ParameterRequiredToBeUniform.S=].

# Built-in Functions # {#builtin-functions}

### Value Constructor Built-in Functions ### {#value-constructor-builtin-function}

<table class='data builtin'>
  <tr><td>Overload
      <td><xmp highlight=wgsl>@const @must_use fn array<T, N>(e1 : T, ..., eN : T) -> array<T, N></xmp>
  <tr><td>Parameterization
      <td>\`T\` is [=type/concrete=] and [=constructible=]
  <tr><td>Description <td>Something.
</table>

<table class='data builtin'>
  <tr><td style="width:10%">Overload
      <td>
        <xmp highlight=wgsl>
          @const @must_use fn vec2<T>(e : vec2<S>) -> vec2<T>
          @const @must_use fn vec2(e : vec2<S>) -> vec2<S>
        </xmp>
  <tr><td>Parameterization
      <td>\`T\` is a [=type/concrete=] [=scalar=]<br>
      \`S\` is [=scalar=]
  <tr><td>Description
      <td>Something.
</table>

<table class='data builtin'>
  <tr><td>Overload
      <td><xmp highlight=wgsl>@const @must_use fn mat2x3(e1 : T, ..., e6 : T) -> mat2x3<T></xmp>
  <tr><td>Parameterization
      <td>\`T\` is [FLOATSCALAR]
  <tr><td>Description <td>Something.
</table>

## Numeric Built-in Functions ## {#numeric-builtin-functions}

### \`clamp\` ### {#clamp}
<table class='data builtin'>
  <tr algorithm="clamp">
    <td style="width:10%">Overload
    <td class="nowrap">
      <xmp highlight=wgsl>
        @const @must_use fn clamp(e: T,
                                  low: T ) -> T
      </xmp>
  <tr>
    <td style="width:10%">Parameterization
    <td>[ALLNUMERICDECL]
  <tr>
    <td>Description
    <td>Something.
</table>

### \`ldexp\` ### {#ldexp-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@const @must_use fn ldexp(e1: T, e2: I) -> T</xmp>
  <tr><td>Parameterization
    <td>S is AbstractFloat or f32<br>T is S or vecN&lt;S&gt;<br>
        \`I\` is AbstractInt, i32, vecN&lt;AbstractInt&gt;, or vecN&lt;i32&gt;<br>
        \`I\` is a vector if and only if \`T\` is a vector<br>
        \`T\` can only be [=type/abstract=] if \`I\` is also [=type/abstract=] and vice versa

        Note: This is about something else.
  <tr><td>Description <td>Something.
</table>

### \`bitcast\` ### {#bitcast-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@const @must_use fn bitcast<T>(e : S) -> T</xmp>
  <tr><td>Parameterization
      <td>\`S\` is i32, u32, or f32<br>
      \`T\` is not \`S\` and is i32, u32, or f32
  <tr><td>Description <td>Something.
</table>

### \`frexp\` ### {#frexp-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@const @must_use fn frexp(e: T) -> __frexp_result_vecN_abstract</xmp>
  <tr><td>Parameterization <td>\`T\` is vecN&lt;AbstractFloat&gt;
  <tr><td>Description <td>Something.
</table>

## Texture Built-in Functions ## {#texture-builtin-functions}

### \`textureGather\` ### {#texturegather}

[=shader-creation error|Must=] only be used in a [=fragment=] shader stage.

<table class='data'>
  <thead>
    <tr><td style="width:25%">Parameterization<th>Overload
  </thead>
  <tr algorithm="textureGather 2d">
    <td><var ignore>C</var> is [=i32=], or [=u32=]<br>
        <var ignore>ST</var> is [=i32=], [=u32=], or [=f32=]<br><br>
        |T| is \`texture_2d<ST>\`, \`texture_3d<ST>\`,
               or \`texture_depth_2d\`
    <td>
      <xmp highlight=wgsl>
        @must_use fn textureGather(component: C,
                                   t: T)-> vec4<f32>
      </xmp>

  <tr algorithm="textureGather storage">
    <td><var ignore>AM</var> is [=access/read=] or [=access/read_write=]<br>
        <var ignore>CF</var> depends on the storage texel format <var ignore>F</var>.
        [See the texel format table](#storage-texel-formats) for the mapping of texel
        format to channel format.
    <td>
      <xmp highlight=wgsl>fn textureGather(t : texture_storage_1d<F, AM>, offset : vec2<i32>) -> vec4<CF></xmp>
</table>

**Parameters:**

<table class='data'>
  <tr><td>\`component\`<td>
  <br>When provided, the \`component\` expression [=shader-creation error|must=] be a [=const-expression=] (e.g. \`1\`).<br>
  Its value must be at least 0 and at most 3.
  Values outside of this range will result in a [=shader-creation error=].
  <tr><td>\`offset\`<td>
  The \`offset\` expression [=shader-creation error|must=] be a [=const-expression=] (e.g. \`vec2<i32>(1, 2)\`).<br>
  Each \`offset\` component [=shader-creation error|must=] be at least \`-8\` and at most \`7\`. Values outside
  of this range will result in a [=shader-creation error=].
</table>

## Atomic Built-in Functions ## {#atomic-builtin-functions}

Atomic built-in functions [=shader-creation error|must not=] be used in a [=vertex=] shader stage.

The address space \`AS\` of the \`atomic_ptr\` parameter in all atomic built-in
functions [=shader-creation error|must=] be either [=address spaces/storage=] or [=address spaces/workgroup=].

Unless otherwise specified, |T| [=shader-creation error|must=] be either [=u32=] or [=i32=].

### \`atomicExchange\` ### {#atomic-exchange}

\`\`\`wgsl
fn atomicExchange(
      atomic_ptr: ptr<AS, atomic<T>, read_write>,
      v: T) -> __atomic_compare_exchange_result<T>

struct __atomic_compare_exchange_result<T> {
  old_value : T
}
\`\`\`

### Atomic Store Min and Max Functions ### {#atomic-store-min-max}

#### \`atomicStoreMin\` #### {#atomic-store-min}

\`\`\`wgsl
fn atomicStoreMin(atomic_ptr: ptr<storage, atomic<vec2<u32>>, read_write>,
                  v: vec2<u32>)
\`\`\`

## Synchronization Built-in Functions ## {#sync-builtin-functions}

All synchronization functions [=shader-creation error|must=] only be used in
the [=compute=] shader stage.

### \`workgroupUniformLoad\` ### {#workgroupUniformLoad-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@must_use fn workgroupUniformLoad(p : ptr<workgroup, atomic<T>, read_write>) -> T</xmp>
  <tr><td>Description <td>Something.
</table>

## Subgroup Built-in Functions ## {#subgroup-builtin-functions}

Calls to these functions:
* [=shader-creation error|Must=] only be used in a [=fragment=] or [=compute=] shader stage.

### \`subgroupAdd\` ### {#subgroupadd-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@must_use fn subgroupAdd(e : T) -> T</xmp>
  <tr><td>Preconditions <td>\`T\` is [=type/concrete=] [=numeric scalar=] or [=type/concrete=] [=numeric vector=]
  <tr><td>Description <td>Something.
</table>

### \`subgroupBroadcast\` ### {#subgroupbroadcast-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@must_use fn subgroupBroadcast(e : u32, id : I) -> u32</xmp>
  <tr><td>Preconditions <td>\`I\` is [=u32=] or [=i32=]
  <tr><td>Description <td>Something about \`id\`.

    \`id\` [=shader-creation error|must=] be a [=const-expression=] in the range [0, 128).
</table>

### \`subgroupShuffle\` ### {#subgroupshuffle-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@must_use fn subgroupShuffle(e : u32, id : u32, delta : u32, offset : i32) -> u32</xmp>
  <tr><td>Description
    <td>If \`id\` is outside the range [0, 64), then:
    * It is a [=shader-creation error=] if \`id\` is a [=const-expression=].

    If \`delta\` is greater than 127, then:
    * It is a [=shader-creation error=] if \`delta\` is a [=const-expression=].

    If \`I\` is i32, then:
    * It is a [=shader-creation error=] if \`offset\` is a [=const-expression=] < 0.
</table>

### \`f32\` ### {#f32-builtin}
<table class='data builtin'>
  <tr><td>Overload <td><xmp highlight=wgsl>@const @must_use fn f32(e : T) -> f32</xmp>
  <tr><td>Parameterization <td>\`T\` is a [=type/concrete=] [=scalar=] type
  <tr><td>Description <td>Something.
</table>

# Grammar # {#grammar}
`;

// One change in the text. It has to be there exactly once.
const change = (from, to) => {
  assert.equal(chapter.split(from).length, 2, `The sample has to have this once: ${from}`);
  return chapter.replace(from, () => to);
};

// What the reader makes of a function, in short: for each overload the template, the parameters, the result and the variables.
const show = (name, text = chapter) => readSignatures(text).filter(signature => signature.name === name)
  .map(({ overloads }) => overloads.map(({ variables, template, parameters, result }) =>
    `${template && `<${template}>`}(${parameters.join(' ')}) ${result} ${variables.map(set => set.join('/')).join(' ')}`.trim()));

test('a variable stands only for a scalar type in the end, and choices that have another form are overloads of their own', () => {
  const numbers = 'AbstractInt/AbstractFloat/i32/u32/f32/f16', all = `bool/${numbers}`;
  assert.deepEqual(show('clamp'), [[`($1 $1) $1 ${numbers}`, `(vecN<$1> vecN<$1>) vecN<$1> ${numbers}`]]);
  assert.deepEqual(show('vec2'), [[`<$1>(vec2<$2>) vec2<$1> bool/i32/u32/f32/f16 ${all}`], [`(vec2<$1>) vec2<$1> ${all}`]]);
  assert.deepEqual(show('mat2x3'), [['($1 $1 $1 $1 $1 $1) mat2x3<$1> AbstractFloat/f16/f32']]);
  assert.deepEqual(show('subgroupAdd'), [['($1) $1 i32/u32/f32/f16', '(vecN<$1>) vecN<$1> i32/u32/f32/f16']]);
  assert.deepEqual(show('frexp'), [['(vecN<AbstractFloat>) __frexp_result_vecN_abstract']]);
});

test('sentences about two variables drop overloads, or split them', () => {
  assert.deepEqual(show('ldexp'), [[
    '(AbstractFloat $1) AbstractFloat AbstractInt/i32', '(f32 i32) f32',
    '(vecN<AbstractFloat> vecN<$1>) vecN<AbstractFloat> AbstractInt/i32', '(vecN<f32> vecN<i32>) vecN<f32>',
  ]]);
  assert.deepEqual(show('bitcast'), [['<i32>($1) i32 u32/f32', '<u32>($1) u32 i32/f32', '<f32>($1) f32 i32/u32']]);
});

test('textures and pointers keep what matters about them', () => {
  assert.deepEqual(show('textureGather'), [
    ['($1 texture_2d<$2>) vec4<f32> i32/u32 i32/u32/f32', '($1 texture_3d<$2>) vec4<f32> i32/u32 i32/u32/f32', '($1 texture_depth_2d) vec4<f32> i32/u32'],
    ['(texture_storage_1d<$1,read> vec2<i32>) vec4<$1> f32/i32/u32'],
  ]);
  assert.deepEqual(show('atomicExchange'), [['(ptr<storage|workgroup,atomic<$1>,read_write> $1) __atomic_compare_exchange_result<$1> u32/i32']]);
  assert.deepEqual(show('workgroupUniformLoad'), [['(ptr<workgroup,atomic<$1>,read_write>) $1 u32/i32']]);
});

test('a signature has its text, its sentences, and what is special about it', () => {
  const find = name => readSignatures(chapter).filter(signature => signature.name === name);
  assert.deepEqual(find('clamp').map(({ text, where, attributes, extension, limits }) => ({ text, where, attributes, extension, limits })), [{
    text: 'clamp(e: T, low: T) -> T', where: ['S is AbstractInt, AbstractFloat, i32, u32, f32, or f16', 'T is S or vecN<S>'], attributes: ['const', 'must_use'], extension: null, limits: [],
  }]);
  // Sentences about variables that a signature does not have are left out.
  assert.deepEqual(find('vec2').map(({ where }) => where), [['T is a concrete scalar', 'S is scalar'], ['S is scalar']]);
  assert.deepEqual(find('textureGather').map(({ where }) => where.at(-1)), ['T is texture_2d<ST>, texture_3d<ST>, or texture_depth_2d', 'CF depends on the storage texel format F']);
  assert.deepEqual(find('mat2x3').map(({ text }) => text), ['mat2x3(e1: T, ..., e6: T) -> mat2x3<T>']);
  assert.deepEqual(['subgroupAdd', 'atomicStoreMin', 'atomicExchange'].map(name => find(name)[0].extension), ['subgroups', 'atomic_vec2u_min_max', null]);
  // The one for arrays has any number of parameters, and the compiler looks after it itself.
  assert.deepEqual([...new Set(readSignatures(chapter).map(({ name }) => name))],
    ['vec2', 'mat2x3', 'clamp', 'ldexp', 'bitcast', 'frexp', 'textureGather', 'atomicExchange', 'atomicStoreMin', 'workgroupUniformLoad', 'subgroupAdd', 'subgroupBroadcast', 'subgroupShuffle', 'f32']);
});

test('limits say which values an argument can have, for the versions that have it', () => {
  const find = name => readSignatures(chapter).filter(signature => signature.name === name).map(({ limits }) => limits);
  assert.deepEqual(find('textureGather'), [[{ argument: 0, name: 'component', least: 0, most: 3, isConstant: true }], [{ argument: 1, name: 'offset', least: -8, most: 7, isConstant: true }]]);
  assert.deepEqual(find('subgroupBroadcast'), [[{ argument: 1, name: 'id', least: 0, most: 127, isConstant: true }]]);
  assert.deepEqual(find('subgroupShuffle'), [[
    { argument: 1, name: 'id', least: 0, most: 63, isConstant: false }, { argument: 2, name: 'delta', least: 0, most: 127, isConstant: false },
    { argument: 3, name: 'offset', least: 0, most: 4294967295, isConstant: false },
  ]]);
  assert.throws(() => readSignatures(change('in the range [0, 128)', 'of some kind')), /Nobody knows which values these arguments can have: .*id must be a const-expression of some kind/);
});

test('a function is for the stages that its section or its chapter names', () => {
  const find = name => readSignatures(chapter).filter(signature => signature.name === name).map(({ stages }) => stages);
  const notVertex = ['fragment', 'compute'];
  assert.deepEqual(['clamp', 'textureGather', 'atomicExchange', 'atomicStoreMin', 'workgroupUniformLoad', 'subgroupAdd'].map(name => find(name)[0]),
    [['vertex', 'fragment', 'compute'], ['fragment'], notVertex, notVertex, ['compute'], notVertex]);
  for (const other of ['a [=geometry=] shader stage', 'any [=fragment=] shader stage', 'shaders']) {
    assert.throws(() => readSignatures(change('be used in a [=vertex=] shader stage', `be used in ${other}`)), /Nobody knows in which stages these functions can be used: must not be used in /, other);
  }
  const again = change('## Synchronization Built-in Functions ## {#sync-builtin-functions}\n', '## Synchronization Built-in Functions ## {#sync-builtin-functions}\n\nThey must not be used in a [=vertex=] shader stage.\n');
  assert.throws(() => readSignatures(again), /Nobody knows in which stages these functions can be used: must not be used in a vertex shader stage\. All synchronization/);
});

test('a signature has the rule for its section, and says for whom the result is the same', () => {
  const find = name => readSignatures(chapter).filter(signature => signature.name === name).map(({ rule, uniform, sameArgument }) => [rule, uniform, sameArgument]);
  assert.deepEqual(find('clamp'), [[null, 'all', null]]);
  assert.deepEqual(find('workgroupUniformLoad'), [['synchronization', 'all', 0]]);
  // All versions have it, and also those in a part of the section.
  assert.deepEqual(find('textureGather'), [['derivative_uniformity', 'none', null], ['derivative_uniformity', 'none', null]]);
  assert.deepEqual(['subgroupAdd', 'subgroupBroadcast', 'subgroupShuffle'].map(name => find(name)[0]), [['subgroup_uniformity', 'subgroup', null], ['subgroup_uniformity', 'none', null], ['subgroup_uniformity', 'none', 2]]);

  // Whatever has a rule has to be there.
  assert.throws(() => readSignatures(change('in [[#texturegather]]:', 'in [[#texturegather]] and [[#texturesample]]:')), /The specification has a rule for texturesample, and there is no such function\./);
  assert.throws(() => readSignatures(change('|subgroupAdd]]', '|subgroupSum]]')), /The specification has a rule for subgroupSum, and there is no such function\./);
  assert.throws(() => readSignatures(change('|subgroupShuffle]], the', '|subgroupMix]], the')), /The specification has a rule for subgroupMix, and there is no such function\./);
  assert.throws(() => readSignatures(change('the parameter \`p\`', 'the parameter \`q\`')), /The specification has a rule for the parameter q, which workgroupUniformLoad does not have\./);
});

test('a correction is an error as soon as nobody needs it', () => {
  assert.deepEqual(show('f32'), [['($1) f32 bool/AbstractInt/AbstractFloat/i32/u32/f32/f16']]);
  assert.throws(() => readSignatures(change('[=type/concrete=] [=scalar=] type', '[=scalar=] type')), /does not say any more about f32: T is a concrete scalar type/);
});

test('whatever the specification says in other words is an error', () => {
  assert.throws(() => readSignatures(change('be either [=u32=] or [=i32=].', 'be [=u32=].')), /something else about atomic functions than expected: .*T must be u32/);
  assert.throws(() => readSignatures(change('# Built-in Functions #', '# Functions #')), /Expected one chapter on functions/);
  assert.throws(() => readSignatures(change('fn subgroupAdd(e : T) -> T', 'fn subgroupAdd<e : T')), /This is no signature: @must_use fn subgroupAdd<e : T/);
  for (const [from, to] of [
    ['`T` is not `S` and is i32, u32, or f32', '`T` is anything else'], ['is vecN&lt;AbstractFloat&gt;\n', 'is some vector\n'], ['`T` is [=type/concrete=] [=numeric scalar=]', '`T` and `S` are [=type/concrete=]'],
    ['`I` is a vector if and only if `T` is a vector', '`I` and `T` look the same'],
  ]) {
    assert.throws(() => writeFunctions({ wgsl: change(from, to) }, null, []), /Nobody knows what this means for (ldexp: I and T look the same|subgroupAdd: T and S are )|nothing for the type (anything else|some vector)\./, to);
  }
});

test('the table for the compiler has the names of its types, and every function that there is', () => {
  const names = ['clamp', 'ldexp', 'bitcast', 'frexp', 'textureGather', 'atomicExchange', 'atomicStoreMin', 'workgroupUniformLoad', 'subgroupAdd', 'subgroupBroadcast', 'subgroupShuffle', 'f32'];
  const text = writeFunctions({ wgsl: chapter }, null, names);
  for (const line of [
    '        "atomicStoreMin" => GetAtomicStoreMin(),',
    '        new(Const | MustUse, "clamp(e: T, low: T) -> T", "S is AbstractInt, AbstractFloat, i32, u32, f32, or f16; T is S or vecN<S>",',
    '            new([Scalars.Numbers], [Vec(N, T1), Vec(N, T1)], Vec(N, T1)),',
    '            new([Scalars.Bool | Scalars.I32 | Scalars.U32 | Scalars.F32 | Scalars.F16, Scalars.All], [Vec(2, T2)], Vec(2, T1), T1),',
    '            new([], [Vec(N, AbstractFloat)], Result(ResultKind.Frexp, Vec(N, AbstractFloat))),',
    '            new([Scalars.I32 | Scalars.U32 | Scalars.F32], [Texture("texture_storage_1d", T1, Access.Read), Vec(2, I32)], Vec(4, T1)),',
    '            new([Scalars.I32 | Scalars.U32], [Pointer(AddressSpace.Storage | AddressSpace.Workgroup, Atomic(T1)), T1], Result(ResultKind.CompareExchange, T1)),',
    '        new(None, "atomicStoreMin(atomic_ptr: ptr<storage, atomic<vec2<u32>>, read_write>, v: vec2<u32>)", "",',
    '            new([], [Pointer(AddressSpace.Storage, Atomic(Vec(2, U32))), Vec(2, U32)]),',
    '        ]),', '        ], Extensions.AtomicVec2uMinMax, Stages: ShaderStages.Fragment | ShaderStages.Compute),',
    '        ], Stages: ShaderStages.Compute, Rule: TriggeringRule.Synchronization, SameArgument: 0),',
    '        ], Limits: [new(1, -8, 7, IsConstant: true)], Stages: ShaderStages.Fragment, Rule: TriggeringRule.DerivativeUniformity, Uniformity: Uniformity.None),',
    '        ], Extensions.Subgroups, Stages: ShaderStages.Fragment | ShaderStages.Compute, Rule: TriggeringRule.SubgroupUniformity, Uniformity: Uniformity.Subgroup),',
    '        ], Extensions.Subgroups, Limits: [new(1, 0, 63), new(2, 0, 127), new(3, 0, 4294967295)], Stages: ShaderStages.Fragment | ShaderStages.Compute, Rule: TriggeringRule.SubgroupUniformity, Uniformity: Uniformity.None, SameArgument: 2),',
  ]) assert.ok(text.includes(`${line}\n`), `${line}\n${text}`);
  assert.throws(() => writeFunctions({ wgsl: chapter }, null, [...names, 'abs']), /There is no signature for abs\./);
});

test('backends get the names of all functions, except for those that the compiler takes apart', () => {
  const names = ['bitcast', 'abs', 'dot4U8Packed', 'textureSampleBaseClampToEdge', 'atan2', 'workgroupUniformLoad'];
  const text = writeFunctionNames({ wgsl: '' }, null, names);
  assert.deepEqual([...text.matchAll(/^ {4}(\w+),$/gm)].map(match => match[1]), ['Abs', 'Dot4U8Packed', 'Atan2']);
  assert.throws(() => writeFunctionNames({ wgsl: '' }, null, names.slice(1)), /WGSL has no function bitcast any more\./);
  assert.throws(() => writeFunctionNames({ wgsl: '' }, null, [...names, 'Abs']), /The name Abs would be the same in C#\./);
});
