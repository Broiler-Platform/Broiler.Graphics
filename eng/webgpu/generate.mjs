// Writes what the pinned specifications spell out, so that nobody types it by hand. For the WebGPU core, these are enums and flags,
// limits, features, what each texture format can do, and what a shader gets of each vertex format. For the WGSL compiler, these are the
// words and signs of the language, its extensions, the names that it declares itself, its built-in functions and values, the rules for
// diagnostics, and the characters that names can have. What this writes is committed.
//
//   node eng/webgpu/fetch.mjs               once before, because it fetches what this reads
//   node eng/webgpu/generate.mjs
//   node eng/webgpu/generate.mjs --check    writes nothing, and fails if there would be something to change

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readPins } from './fetch.mjs';
import { allStages, readSignatures } from './functions.mjs';
import { readEnum, readFeatures, readFlags, readFormats, readIdl, readLimits, readVertexFormats } from './specification.mjs';
import { readTriggeringRules } from './uniformity.mjs';
import {
  readBuiltInValues, readExtensions, readKeywords, readLanguageExtensions, readPredeclared, readProperty, readReservedWords, readSigns, readUnicodeVersion,
} from './wgsl.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));

// What the core uses, and what each is about. Whoever needs another one adds it here.
const enums = {
  GPUAddressMode: 'What a sampler finds beyond the edge of a texture.',
  GPUBlendFactor: 'What a color is multiplied with before blending.',
  GPUBlendOperation: 'How two colors become one.',
  GPUBufferBindingType: 'What a shader does with a buffer.',
  GPUBufferMapState: 'Whether an application can get at a buffer.',
  GPUCompareFunction: 'When a comparison is passed.',
  GPUCompilationMessageType: 'How bad something is that the compiler says about a shader.',
  GPUCullMode: 'Which side of a triangle is not drawn.',
  GPUDeviceLostReason: 'Why a device was lost.',
  GPUErrorFilter: 'The kinds of errors, and which of them an error scope takes.',
  GPUFilterMode: 'How a sampler gets from texels to a value.',
  GPUFrontFace: 'Which side of a triangle is its front, by the order of its corners.',
  GPUIndexFormat: 'How indices lie in a buffer.',
  GPULoadOp: 'What an attachment holds when a render pass begins.',
  GPUMipmapFilterMode: 'How a sampler gets from two levels of a texture to a value.',
  GPUPipelineErrorReason: 'Why a pipeline could not be created.',
  GPUPrimitiveTopology: 'What the vertices of a draw make up.',
  GPUQueryType: 'What a query set counts.',
  GPUSamplerBindingType: 'What kind of sampler a shader expects.',
  GPUStencilOperation: 'What becomes of a stencil value.',
  GPUStorageTextureAccess: 'What a shader does with a storage texture.',
  GPUStoreOp: 'Whether an attachment is kept when a render pass ends.',
  GPUTextureAspect: 'Which part of a texture that holds both depth and stencil.',
  GPUTextureDimension: 'How many dimensions a texture has.',
  GPUTextureFormat: 'How texels are stored.',
  GPUTextureSampleType: 'What a shader gets when it samples a texture.',
  GPUTextureViewDimension: 'As what a view shows a texture.',
  GPUVertexFormat: 'How an attribute of a vertex lies in a buffer.',
  GPUVertexStepMode: 'Whether a vertex buffer moves on with each vertex or with each instance.',
};
const flags = {
  GPUBufferUsage: 'What a buffer may be used for.',
  GPUColorWrite: 'Which parts of a color are written.',
  GPUMapMode: 'What a buffer is mapped for.',
  GPUShaderStage: 'The stages of a pipeline that see a binding.',
  GPUTextureUsage: 'What a texture may be used for.',
};

// The name in C# for a name in the specification: bgra8unorm-srgb becomes Bgra8UnormSrgb, and COPY_SRC becomes CopySrc.
export function toIdentifier(name) {
  const words = name.toLowerCase()
    // A name in C# cannot begin with a digit, so 2d-array becomes D2Array.
    .replace(/^(\d)d/, 'd$1')
    .replace(/(?<=\d)(?=unorm|snorm|uint|sint|ufloat|float|plus)/g, '-')
    .split(/[-_]/);
  return words.map(word => word[0].toUpperCase() + word.slice(1)).join('_')
    // Two numbers stay apart, as in Unorm10_10_10_2.
    .replace(/(?<!\d)_|_(?!\d)/g, '');
}

function checkNames(type, names) {
  const twice = names.find((name, index) => names.indexOf(name) !== index);
  if (twice) throw new Error(`${type} would have ${twice} twice.`);
}

export function writeEnum(name, summary, members, { isFlags } = {}) {
  checkNames(name, members.map(([member]) => member));
  return [
    `/// <summary>${summary}</summary>`,
    ...(isFlags ? ['[Flags]'] : []),
    `public enum ${name.replace(/^GPU/, 'Gpu')}${isFlags ? ' : uint' : ''}`,
    '{',
    ...members.map(([member, text]) => `    ${member}${text}`),
    '}',
  ].join('\n');
}

function writeEnums(specification) {
  const idl = readIdl(specification);
  const types = [
    ...Object.entries(enums).map(([name, summary]) =>
      [name, writeEnum(name, summary, readEnum(idl, name).map(value => [toIdentifier(value), `, // ${value}`]))]),
    ...Object.entries(flags).map(([name, summary]) =>
      [name, writeEnum(name, summary, [['None', ' = 0,'], ...readFlags(idl, name).map(([flag, value]) => [toIdentifier(flag), ` = ${value},`])], { isFlags: true })]),
  ];
  return types.sort(([a], [b]) => (a < b ? -1 : 1)).map(([, text]) => text).join('\n\n');
}

const capitalize = name => name[0].toUpperCase() + name.slice(1);
const joinFeatures = names => names.map(name => `GpuFeatures.${toIdentifier(name)}`).join(' | ') || 'GpuFeatures.None';

function writeCapabilities(specification) {
  const limits = readLimits(specification), features = readFeatures(specification);
  const typeOf = ({ bits }) => ({ 32: 'uint', 64: 'ulong' })[bits];
  return `/// <summary>What some adapters can do and others cannot. A device has what was asked for, and what that requires.</summary>
/// <remarks>What each of them brings is in the specification: https://www.w3.org/TR/webgpu/#feature-index.</remarks>
[Flags]
public enum GpuFeatures : ulong
{
    None = 0,
${features.map(({ name }, index) => `    ${toIdentifier(name)} = 1UL << ${index}, // ${name}`).join('\n')}
}

/// <summary>The limits by name.</summary>
public enum GpuLimit
{
${limits.map(({ name }) => `    ${capitalize(name)},`).join('\n')}
}

public sealed partial class GpuSupportedLimits
{
    private static readonly ulong[] Defaults =
    [
${limits.map(limit => `        ${limit.default}, // ${limit.name}`).join('\n')}
    ];

${limits.map(limit => `    /// <summary>${limit.default} by default.</summary>
    public ${typeOf(limit)} ${capitalize(limit.name)}
    {
        get => ${limit.bits === 64 ? '' : `(${typeOf(limit)})`}this[GpuLimit.${capitalize(limit.name)}];
        init => this[GpuLimit.${capitalize(limit.name)}] = value;
    }`).join('\n\n')}

    /// <summary>Whether it is the least multiple that something has to have. Any other limit is a maximum.</summary>
    internal static bool IsAlignment(GpuLimit limit) =>
        limit is ${limits.filter(limit => limit.isAlignment).map(({ name }) => `GpuLimit.${capitalize(name)}`).join(' or ')};
}

internal static partial class Capabilities
{
    /// <summary>Every feature with its name in the specification, and what it requires.</summary>
    private static readonly (GpuFeatures Feature, string Name, GpuFeatures Requires)[] Features =
    [
${features.map(({ name, requires }) => `        (${joinFeatures([name])}, "${name}", ${joinFeatures(requires)}),`).join('\n')}
    ];
}`;
}

function writeFormats(specification) {
  const conditions = { always: 'Always', never: 'Never' };
  const writeCondition = condition => conditions[condition] ?? toIdentifier(condition);
  // Leaves out what is the default in C# anyway.
  const write = (values, defaults) => Object.entries(values)
    .filter(([name, value]) => value !== undefined && value !== defaults[name])
    .map(([name, value]) => `${name} = ${value}`).join(', ');
  const writeAspect = (aspect, format) => aspect && `new() { ${write({
    Format: `GpuTextureFormat.${toIdentifier(aspect.format ?? format)}`,
    SampleType: `GpuTextureSampleType.${toIdentifier(aspect.sampleType)}`,
    Filterable: writeCondition(aspect.filterable),
    Bytes: aspect.bytes,
    CanCopyToBuffer: aspect.copySource === 'always',
    CanCopyFromBuffer: aspect.copyDestination === 'always',
  }, { SampleType: 'GpuTextureSampleType.UnfilterableFloat', Filterable: 'Never', Bytes: 0, CanCopyToBuffer: true, CanCopyFromBuffer: true })} }`;
  const rows = readFormats(specification).map(format => `        new() { ${write({
    Format: `GpuTextureFormat.${toIdentifier(format.name)}`,
    Linear: `GpuTextureFormat.${toIdentifier(format.linear)}`,
    Feature: format.feature && toIdentifier(format.feature),
    BlockWidth: format.blockWidth,
    BlockHeight: format.blockHeight,
    Memory: format.memory,
    Components: format.color?.components,
    Color: writeAspect(format.color, format.name),
    Depth: writeAspect(format.depth),
    Stencil: writeAspect(format.stencil),
    ...Object.fromEntries(['render', 'blend', 'multisample', 'resolve', 'writeOnly', 'readOnly', 'readWrite', 'in3D']
      .map(use => [capitalize(use), writeCondition(format[use])])),
    RenderCost: format.renderCost,
    RenderAlignment: format.renderAlignment,
  }, { BlockWidth: 1, BlockHeight: 1, Render: 'Never', Blend: 'Never', Multisample: 'Never', Resolve: 'Never', WriteOnly: 'Never', ReadOnly: 'Never', ReadWrite: 'Never', In3D: 'Never' })} },`);
  return `internal static partial class TextureFormats
{
    /// <summary>In the order of the enum, so that a format is the index of its entry.</summary>
    private static readonly TextureFormatInfo[] Table =
    [
${rows.join('\n')}
    ];
}`;
}

export function writeVertexFormats(specification) {
  // A shader can also take floats in 16 bits.
  const scalars = { u32: 'U32', i32: 'I32', 'f16,f32': 'F32' };
  const rows = readVertexFormats(specification).map(({ name, scalars: types, bytes }) => {
    if (!scalars[types]) throw new Error(`The core has nothing for a vertex format that is ${types.join(' or ')} to a shader.`);
    return `        new(ShaderScalar.${scalars[types]}, ${bytes}), // ${name}`;
  });
  return `internal static partial class VertexFormats
{
    /// <summary>In the order of the enum, so that a format is the index of its entry.</summary>
    private static readonly VertexFormatInfo[] Table =
    [
${rows.join('\n')}
    ];
}`;
}

// Joins items into lines that have so many of them.
function joinLines(items, count) {
  return Array.from({ length: Math.ceil(items.length / count) }, (_, line) => `        ${items.slice(line * count, (line + 1) * count).join(', ')},`).join('\n');
}

export function writeVocabulary({ wgsl, reservedWords }) {
  const keywords = readKeywords(wgsl), signs = readSigns(wgsl), reserved = readReservedWords(reservedWords);
  const others = ['End', 'Unknown', 'Identifier', 'AbstractIntLiteral', 'I32Literal', 'U32Literal', 'AbstractFloatLiteral', 'F32Literal', 'F16Literal', 'TemplateArgsStart', 'TemplateArgsEnd'];
  checkNames('TokenKind', [...others, ...keywords.map(toIdentifier), ...signs.map(({ name }) => toIdentifier(name))]);
  const twice = reserved.find((word, index) => reserved.indexOf(word) !== index || keywords.includes(word));
  if (twice) throw new Error(`The specification has the word ${twice} twice.`);
  const longestFirst = [...signs].sort((a, b) => b.text.length - a.text.length);
  return `/// <summary>The kinds of tokens.</summary>
internal enum TokenKind
{
    /// <summary>Behind all others.</summary>
    End,

    /// <summary>Something that is not WGSL. There is a problem that tells what is wrong with it.</summary>
    Unknown,

    /// <summary>Any word that is no keyword. It may be a name, or something that has a meaning only in some places.</summary>
    Identifier,

    /// <summary>An integer without a suffix.</summary>
    AbstractIntLiteral,
    I32Literal,
    U32Literal,

    /// <summary>A number with a point or an exponent, and without a suffix.</summary>
    AbstractFloatLiteral,
    F32Literal,
    F16Literal,

    /// <summary>The first sign of a template list. It is written like <see cref="LessThan"/>.</summary>
    TemplateArgsStart,

    /// <summary>The last sign of a template list. It is written like <see cref="GreaterThan"/>.</summary>
    TemplateArgsEnd,

    // Keywords
${keywords.map(word => `    ${toIdentifier(word)}, // ${word}`).join('\n')}

    // Signs
${signs.map(({ name, text }) => `    ${toIdentifier(name)}, // ${text}`).join('\n')}
}

/// <summary>The words and signs of the language.</summary>
internal static class Vocabulary
{
    /// <summary>Which keyword a word is. Any other word is an identifier.</summary>
    public static TokenKind FindKeyword(ReadOnlySpan<char> word) => word switch
    {
${keywords.map(word => `        "${word}" => TokenKind.${toIdentifier(word)},`).join('\n')}
        _ => TokenKind.Identifier,
    };

    /// <summary>Whether a word is kept for later versions of the language, so that no module can have it.</summary>
    public static bool IsReserved(ReadOnlySpan<char> word) => word is
${reserved.map((word, index) => `        ${index === 0 ? '' : 'or '}"${word}"`).join('\n')};

    /// <summary>The longest sign that a text begins with. It is unknown, and has no length, if there is none.</summary>
    public static (TokenKind Kind, int Length) FindSign(ReadOnlySpan<char> text) => text switch
    {
${longestFirst.map(({ name, text }) => `        [${[...text].map(character => `'${character}'`).join(', ')}, ..] => (TokenKind.${toIdentifier(name)}, ${text.length}),`).join('\n')}
        _ => (TokenKind.Unknown, 0),
    };

    /// <summary>How a keyword or a sign is written. Other tokens have no text that is always the same.</summary>
    public static string GetText(TokenKind kind) => kind switch
    {
${keywords.map(word => `        TokenKind.${toIdentifier(word)} => "${word}",`).join('\n')}
        TokenKind.TemplateArgsStart => "<",
        TokenKind.TemplateArgsEnd => ">",
${signs.map(({ name, text }) => `        TokenKind.${toIdentifier(name)} => "${text}",`).join('\n')}
        _ => "",
    };
}`;
}

export function writeExtensions({ webgpu, wgsl }) {
  const extensions = readExtensions(wgsl), features = readEnum(readIdl(webgpu), 'GPUFeatureName');
  const unknown = extensions.find(({ feature }) => !features.includes(feature));
  if (unknown) throw new Error(`The extension ${unknown.name} needs the feature ${unknown.feature}, and WebGPU has no such feature.`);
  return `/// <summary>What a module can use only if it enables it, and if the device has the feature for it.</summary>
[Flags]
internal enum Extensions
{
    None = 0,
${extensions.map(({ name }, index) => `    ${toIdentifier(name)} = 1 << ${index}, // ${name}`).join('\n')}
}

/// <summary>The extensions by name.</summary>
internal static class ExtensionTable
{
    /// <summary>Every extension with its name in a module, and the name of the feature.</summary>
    public static readonly (Extensions Extension, string Name, string Feature)[] All =
    [
${extensions.map(({ name, feature }) => `        (Extensions.${toIdentifier(name)}, "${name}", "${feature}"),`).join('\n')}
    ];

    /// <summary>What a module can use without enabling it. It can say that it requires it, but that changes nothing.</summary>
    public static readonly string[] LanguageExtensions =
    [
${readLanguageExtensions(wgsl).map(name => `        "${name}",`).join('\n')}
    ];
}`;
}

// What each kind of predeclared name is about.
const predeclared = {
  Type: 'A type, such as <c>i32</c>.',
  TypeGenerator: 'What makes a type out of a template list, such as <c>array</c>.',
  TypeAlias: 'Another name for a type, such as <c>vec2f</c>.',
  AccessMode: 'How memory can be accessed: <c>read</c>, <c>write</c> or <c>read_write</c>.',
  AddressSpace: 'Where a variable is, such as <c>private</c>.',
  TexelFormat: 'How a storage texture has its texels, such as <c>rgba8unorm</c>.',
  Function: 'A built-in function, such as <c>abs</c>.',
};

export function writePredeclared({ wgsl }) {
  const names = readPredeclared(wgsl);
  const all = Object.values(names).flat(), twice = all.find((name, index) => all.indexOf(name) !== index);
  if (twice) throw new Error(`WGSL would declare ${twice} twice.`);
  const empty = Object.keys(predeclared).find(kind => !names[kind]?.length);
  if (empty) throw new Error(`There is nothing of the kind ${empty}.`);
  return `/// <summary>The kinds of names that WGSL declares itself.</summary>
internal enum PredeclaredKind
{
    /// <summary>WGSL has nothing with that name.</summary>
    None,
${Object.entries(predeclared).map(([kind, summary]) => `
    /// <summary>${summary}</summary>
    ${kind},`).join('\n')}
}

/// <summary>What a module finds without declaring it. If it declares something with the same name, that hides what is here.</summary>
internal static class Predeclared
{
    public static PredeclaredKind Find(string name) => name switch
    {
${Object.entries(names).map(([kind, list]) => `        ${list.map((name, index) => `${index === 0 ? '' : index % 8 === 0 ? '\n        or ' : ' or '}"${name}"`).join('')}
            => PredeclaredKind.${kind},`).join('\n')}
        _ => PredeclaredKind.None,
    };
}`;
}

// How the compiler calls the types in an overload. A number behind a $ stands for a variable.
const patterns = [
  [/^\$(\d)$/, number => `T${number}`],
  [/^(any|constructible|bool|[iu]32|f16|f32|AbstractInt|AbstractFloat)$/, capitalize],
  [/^sampler$/, () => 'Sampler'],
  [/^sampler_comparison$/, () => 'ComparisonSampler'],
  [/^vec([N234])<(.*)>$/, (size, type) => `Vec(${size}, ${toPattern(type)})`],
  [/^mat([CR234])x([CR234])<(.*)>$/, (columns, rows, type) => `Mat(${columns}, ${rows}, ${toPattern(type)})`],
  [/^(texture_storage_\w+)<(.*),(\w+)>$/, (name, type, access) =>
    `Texture("${name}"${type === 'format' ? '' : `, ${toPattern(type)}`}${access === 'none' ? '' : `, Access.${toIdentifier(access)}`})`],
  [/^(texture_\w+)<(.*)>$/, (name, type) => `Texture("${name}", ${toPattern(type)})`],
  [/^(texture_\w+)$/, name => `Texture("${name}")`],
  [/^ptr<([\w|]+),(.*?)(?:,\w+)?>$/, (spaces, type) => `Pointer(${spaces.split('|').map(space => `AddressSpace.${toIdentifier(space)}`).join(' | ')}, ${toPattern(type)})`],
  [/^atomic<(.*)>$/, type => `Atomic(${toPattern(type)})`],
  [/^array<any>$/, () => 'UnsizedArray'],
  [/^buffer(<N>)?$/, () => 'Buffer'],
  [/^__(frexp|modf)_result_(vecN_)?(\w+)$/, (name, vector, scalar) => {
    const type = scalar === 'abstract' ? 'AbstractFloat' : scalar;
    return `Result(ResultKind.${toIdentifier(name)}, ${toPattern(vector ? `vecN<${type}>` : type)})`;
  }],
  [/^__atomic_compare_exchange_result<(.*)>$/, type => `Result(ResultKind.CompareExchange, ${toPattern(type)})`],
];

function toPattern(type) {
  for (const [form, write] of patterns) {
    const parts = type.match(form);
    if (parts) return write(...parts.slice(1));
  }
  throw new Error(`The compiler has nothing for the type ${type}.`);
}

// The sets of scalar types that have a name of their own.
const sets = {
  All: ['bool', 'AbstractInt', 'i32', 'u32', 'AbstractFloat', 'f32', 'f16'],
  Numbers: ['AbstractInt', 'i32', 'u32', 'AbstractFloat', 'f32', 'f16'],
  Floats: ['AbstractFloat', 'f32', 'f16'],
};

function toSet(scalars) {
  const name = Object.keys(sets).find(name => sets[name].length === scalars.length && sets[name].every(scalar => scalars.includes(scalar)));
  return name ? `Scalars.${name}` : sets.All.filter(scalar => scalars.includes(scalar)).map(scalar => `Scalars.${capitalize(scalar)}`).join(' | ');
}

export function writeFunctions({ wgsl }, pins, needed = readPredeclared(wgsl).Function) {
  const signatures = readSignatures(wgsl), names = [...new Set(signatures.map(({ name }) => name))];
  const missing = needed.find(name => !names.includes(name));
  if (missing) throw new Error(`There is no signature for ${missing}.`);

  const writeAttributes = attributes => ['const', 'must_use'].filter(name => attributes.includes(name)).map(toIdentifier).join(' | ') || 'None';
  const writeLimit = ({ argument, least, most, isConstant }) => `new(${argument}, ${least}, ${most}${isConstant ? ', IsConstant: true' : ''})`;
  const writeOverload = ({ variables, template, parameters, result }) => {
    const last = [result && toPattern(result), template && `${result ? '' : 'Template: '}${toPattern(template)}`].filter(text => text);
    return `new([${variables.map(toSet).join(', ')}], [${parameters.map(toPattern).join(', ')}]${last.map(text => `, ${text}`).join('')})`;
  };
  return `/// <summary>
/// The built-in functions, with every version that the specification lists. Functions that make a value of a type have the name of the type. Those for arrays,
/// for structures and for zero values are not here, because they have any number of versions.
/// </summary>
internal static class BuiltInFunctions
{
    /// <returns>All versions, or nothing if there is no such function.</returns>
    public static Signature[] Find(string name) => name switch
    {
${names.map(name => `        "${name}" => Get${capitalize(name)}(),`).join('\n')}
        _ => [],
    };
${names.map(name => `
    private static Signature[] Get${capitalize(name)}() =>
    [
${signatures.filter(signature => signature.name === name).map(({ text, where, attributes, extension, stages, limits, rule, uniform, sameArgument, overloads }) => `        new(${writeAttributes(attributes)}, "${text}", "${where.join('; ')}",
        [
${overloads.map(overload => `            ${writeOverload(overload)},`).join('\n')}
        ]${extension ? `, Extensions.${toIdentifier(extension)}` : ''}${limits.length > 0 ? `, Limits: [${limits.map(writeLimit).join(', ')}]` : ''}${
    stages.length < allStages.length ? `, Stages: ${writeStages(stages)}` : ''}${rule ? `, Rule: TriggeringRule.${toIdentifier(rule)}` : ''}${
    uniform === 'all' ? '' : `, Uniformity: Uniformity.${capitalize(uniform)}`}${sameArgument === null ? '' : `, SameArgument: ${sameArgument}`}),`).join('\n')}
    ];`).join('\n')}
}`;
}

// Functions for which the compiler writes something else into its intermediate form.
const replaced = ['bitcast', 'textureSampleBaseClampToEdge', 'workgroupUniformLoad'];

export function writeFunctionNames({ wgsl }, pins, names = readPredeclared(wgsl).Function) {
  const missing = replaced.find(name => !names.includes(name));
  if (missing) throw new Error(`WGSL has no function ${missing} any more.`);
  const odd = names.find(name => !/^[a-z]/.test(name));
  if (odd) throw new Error(`The name ${odd} would be the same in C#.`);
  return writeEnum(
    'BuiltInFunction', 'The functions that WGSL brings along, except for those that the compiler makes other instructions of. Only the first letter of a name is another one there.',
    names.filter(name => !replaced.includes(name)).map(name => [capitalize(name), ',']));
}

const writeStages = stages => allStages.filter(name => stages.includes(name)).map(name => `ShaderStages.${toIdentifier(name)}`).join(' | ');

// The type of a built-in value, as the compiler makes it. An array can have fewer elements than that.
const valueTypes = [
  [/^(bool|[iu]32|f32)$/, scalar => `new ScalarType(Scalars.${toIdentifier(scalar)})`],
  [/^vec([234])&lt;([iu]32|f32)&gt;$/, (size, scalar) => `new VectorType(${size}, Scalars.${toIdentifier(scalar)})`],
  [/^array&lt;([iu]32|f32), N&gt; \(`N` &le; `(\d+)`\)$/, (scalar, most) => `new ArrayType(new ScalarType(Scalars.${toIdentifier(scalar)}), new Count(${most}, null))`],
];

function writeValueType({ name, type }) {
  for (const [form, write] of valueTypes) {
    const parts = type.match(form);
    if (parts) return write(...parts.slice(1));
  }
  throw new Error(`The compiler has nothing for ${name} with the type ${type}.`);
}

export function writeBuiltInValues({ wgsl }) {
  return `/// <summary>What the stages of a pipeline give to each other under a name that WGSL has for it.</summary>
internal static class BuiltInValues
{
    /// <summary>All of them. The type of an array has the largest number of elements that there can be.</summary>
    public static readonly BuiltInValue[] All =
    [
${readBuiltInValues(wgsl).map(value => `        new("${value.name}", ${writeValueType(value)}${value.inputs.length > 0 ? `, Inputs: ${writeStages(value.inputs)}` : ''}${
    value.outputs.length > 0 ? `, Outputs: ${writeStages(value.outputs)}` : ''}${value.extension ? `, Extension: Extensions.${toIdentifier(value.extension)}` : ''}${
    value.uniform.length > 0 ? `, Uniform: ${writeStages(value.uniform)}` : ''}${value.uniformInSubgroup.length > 0 ? `, UniformInSubgroup: ${writeStages(value.uniformInSubgroup)}` : ''}),`).join('\n')}
    ];
}`;
}

export function writeTriggeringRules({ wgsl }) {
  const names = readTriggeringRules(wgsl);
  const unknown = readSignatures(wgsl).find(({ rule }) => rule && rule !== 'synchronization' && !names.includes(rule));
  if (unknown) throw new Error(`The rule for ${unknown.name} is ${unknown.rule}, and there is no such rule.`);
  return `/// <summary>The rules about functions that invocations have to call together.</summary>
internal enum TriggeringRule
{
    None,

    /// <summary>This one is about functions with which invocations wait for each other. It has no name, so that no module can change how bad its findings are.</summary>
    Synchronization,
${names.map(name => `    ${toIdentifier(name)}, // ${name}`).join('\n')}
}

/// <summary>The rules by name.</summary>
internal static class TriggeringRuleTable
{
    /// <summary>Every rule that has a name, with this name.</summary>
    public static readonly (TriggeringRule Rule, string Name)[] All =
    [
${names.map(name => `        (TriggeringRule.${toIdentifier(name)}, "${name}"),`).join('\n')}
    ];
}`;
}

export function writeNameCharacters({ wgsl, unicode }, { unicode: { version } }) {
  const needed = readUnicodeVersion(wgsl);
  if (needed !== version) throw new Error(`WGSL goes by Unicode ${needed}, and pins.json has ${version}.`);
  const write = (name, property) => `    private static ReadOnlySpan<int> ${name} =>
    [
${joinLines(readProperty(unicode, version, property).map(border => `0x${border.toString(16).toUpperCase()}`), 16)}
    ];`;
  return `// In both tables, every other number is a character that has the property, and the one behind it is the next that does not have it.
internal static partial class NameCharacters
{
    /// <summary>The property XID_Start.</summary>
${write('First', 'XID_Start')}

    /// <summary>The property XID_Continue.</summary>
${write('Others', 'XID_Continue')}
}`;
}

// What the license asks for, by what is in a file.
const notices = {
  webgpu: (sources, pins) => writeW3CNotice('WebGPU', 'https://www.w3.org/TR/webgpu/', pins.specification),
  wgsl: (sources, pins) => writeW3CNotice('WGSL', 'https://www.w3.org/TR/WGSL/', pins.specification),
  unicode: (sources, pins) => `//   This file includes data from DerivedCoreProperties-${pins.unicode.version}.txt of the Unicode Character Database.
//   ${sources.unicode.match(/^# (© .*)$/m)[1]} THIRD_PARTY_NOTICES.md has the license.`,
};

const writeW3CNotice = (name, url, { revision }) => `//   This file includes material derived from ${name}, ${url}, as of revision ${revision.slice(0, 12)}
//   of https://github.com/gpuweb/gpuweb. Copyright © 2026 World Wide Web Consortium.
//   https://www.w3.org/copyright/software-license-2023/`;

const files = {
  'Broiler.Graphics.WebGpu/Enums.g.cs': { from: 'webgpu', using: ['System'], write: ({ webgpu }) => writeEnums(webgpu) },
  'Broiler.Graphics.WebGpu/Capabilities.g.cs': { from: 'webgpu', using: ['System'], write: ({ webgpu }) => writeCapabilities(webgpu) },
  'Broiler.Graphics.WebGpu/TextureFormats.g.cs': {
    from: 'webgpu', using: ['static Broiler.Graphics.WebGpu.GpuFeatures', 'static Broiler.Graphics.WebGpu.TextureFormatInfo'], write: ({ webgpu }) => writeFormats(webgpu),
  },
  'Broiler.Graphics.WebGpu/VertexFormats.g.cs': { from: 'webgpu', using: ['Broiler.Graphics.WebGpu.Wgsl'], write: ({ webgpu }) => writeVertexFormats(webgpu) },
  'Broiler.Graphics.WebGpu.Wgsl/Vocabulary.g.cs': { from: 'wgsl', using: ['System'], write: writeVocabulary },
  'Broiler.Graphics.WebGpu.Wgsl/Extensions.g.cs': { from: 'wgsl', using: ['System'], write: writeExtensions },
  'Broiler.Graphics.WebGpu.Wgsl/Predeclared.g.cs': { from: 'wgsl', using: [], write: writePredeclared },
  'Broiler.Graphics.WebGpu.Wgsl/Functions/BuiltInFunctions.g.cs': {
    from: 'wgsl', write: writeFunctions,
    using: ['Broiler.Graphics.WebGpu.Wgsl.Types', 'static Broiler.Graphics.WebGpu.Wgsl.Functions.FunctionAttributes', 'static Broiler.Graphics.WebGpu.Wgsl.Functions.Pattern'],
  },
  'Broiler.Graphics.WebGpu.Wgsl/Ir/BuiltInFunction.g.cs': { from: 'wgsl', using: [], write: writeFunctionNames },
  'Broiler.Graphics.WebGpu.Wgsl/BuiltInValues.g.cs': { from: 'wgsl', using: ['Broiler.Graphics.WebGpu.Wgsl.Types'], write: writeBuiltInValues },
  'Broiler.Graphics.WebGpu.Wgsl/TriggeringRules.g.cs': { from: 'wgsl', using: [], write: writeTriggeringRules },
  'Broiler.Graphics.WebGpu.Wgsl/NameCharacters.g.cs': { from: 'unicode', using: ['System'], write: writeNameCharacters },
};

// The text of each file, by its name. The sources are texts as well: webgpu, wgsl, reservedWords and unicode.
export function writeFiles(sources, pins) {
  return Object.fromEntries(Object.entries(files).map(([file, { from, using, write }]) => [file, `// <auto-generated>
//   Written by eng/webgpu/generate.mjs. Change that, and not this.
//
${notices[from](sources, pins)}
// </auto-generated>

${using.map(name => `using ${name};\n`).join('')}${using.length > 0 ? '\n' : ''}namespace ${file.split('/').slice(0, -1).join('.')};

${write(sources, pins)}
`]));
}

function main(isCheck) {
  const pins = readPins();
  const specification = `specification-${pins.specification.revision.slice(0, 12)}`;
  const sources = Object.fromEntries(Object.entries({
    webgpu: `${specification}/spec/index.bs`,
    wgsl: `${specification}/wgsl/index.bs`,
    reservedWords: `${specification}/wgsl/wgsl.reserved.bs.include`,
    unicode: `unicode-${pins.unicode.version}.txt`,
  }).map(([name, file]) => {
    const source = `${root}.cache/webgpu/${file}`;
    if (!existsSync(source)) throw new Error(`${file} is not here yet. Run this first: node eng/webgpu/fetch.mjs`);
    return [name, readFileSync(source, 'utf8')];
  }));

  const outdated = [];
  for (const [name, text] of Object.entries(writeFiles(sources, pins))) {
    const file = `src/${name}`;
    // Git may have given the committed file the line ends of this machine.
    if (existsSync(root + file) && readFileSync(root + file, 'utf8').replaceAll('\r\n', '\n') === text) {
      console.log(`${file} is up to date.`);
    } else if (isCheck) {
      outdated.push(file);
    } else {
      writeFileSync(root + file, text);
      console.log(`${file} has been written.`);
    }
  }
  if (outdated.length > 0) {
    throw new Error(`The generator writes something else than ${outdated.join(' and ')}. Run this, and commit what changes: node eng/webgpu/generate.mjs`);
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    main(process.argv.includes('--check'));
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
