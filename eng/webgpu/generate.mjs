// Writes the parts of the WebGPU core that the pinned specification spells out, so that nobody types them by hand: enums and
// flags, limits, features, and what each texture format can do. What this writes is committed.
//
//   node eng/webgpu/fetch.mjs               once before, because it fetches the specification
//   node eng/webgpu/generate.mjs
//   node eng/webgpu/generate.mjs --check    writes nothing, and fails if there would be something to change

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readPins } from './fetch.mjs';
import { readEnum, readFeatures, readFlags, readFormats, readIdl, readLimits } from './specification.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));

// What the core uses, and what each is about. Whoever needs another one adds it here.
const enums = {
  GPUAddressMode: 'What a sampler finds beyond the edge of a texture.',
  GPUBlendFactor: 'What a color is multiplied with before blending.',
  GPUBlendOperation: 'How two colors become one.',
  GPUBufferBindingType: 'What a shader does with a buffer.',
  GPUBufferMapState: 'Whether an application can get at a buffer.',
  GPUCompareFunction: 'When a comparison is passed.',
  GPUCullMode: 'Which side of a triangle is not drawn.',
  GPUDeviceLostReason: 'Why a device was lost.',
  GPUErrorFilter: 'The kinds of errors, and which of them an error scope takes.',
  GPUFilterMode: 'How a sampler gets from texels to a value.',
  GPUFrontFace: 'Which side of a triangle is its front, by the order of its corners.',
  GPUIndexFormat: 'How indices lie in a buffer.',
  GPULoadOp: 'What an attachment holds when a render pass begins.',
  GPUMipmapFilterMode: 'How a sampler gets from two levels of a texture to a value.',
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

export function writeEnum(name, summary, members, { isFlags } = {}) {
  const names = members.map(([member]) => member);
  const twice = names.find((member, index) => names.indexOf(member) !== index);
  if (twice) throw new Error(`${name} would have ${twice} twice.`);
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

const files = {
  'Enums.g.cs': { using: ['System'], write: writeEnums },
  'Capabilities.g.cs': { using: ['System'], write: writeCapabilities },
  'TextureFormats.g.cs': { using: ['static Broiler.Graphics.WebGpu.GpuFeatures', 'static Broiler.Graphics.WebGpu.TextureFormatInfo'], write: writeFormats },
};

// The text of each file, by its name.
export function writeFiles(specification, revision) {
  return Object.fromEntries(Object.entries(files).map(([file, { using, write }]) => [file, `// <auto-generated>
//   Written by eng/webgpu/generate.mjs. Change that, and not this.
//
//   This file includes material derived from WebGPU, https://www.w3.org/TR/webgpu/, as of revision ${revision.slice(0, 12)}
//   of https://github.com/gpuweb/gpuweb. Copyright © 2026 World Wide Web Consortium.
//   https://www.w3.org/copyright/software-license-2023/
// </auto-generated>

${using.map(name => `using ${name};`).join('\n')}

namespace Broiler.Graphics.WebGpu;

${write(specification)}
`]));
}

function main(isCheck) {
  const { specification } = readPins();
  const source = `${root}.cache/webgpu/specification-${specification.revision.slice(0, 12)}/spec/index.bs`;
  if (!existsSync(source)) throw new Error('The specification is not here yet. Run this first: node eng/webgpu/fetch.mjs');

  const outdated = [];
  for (const [name, text] of Object.entries(writeFiles(readFileSync(source, 'utf8'), specification.revision))) {
    const file = `src/Broiler.Graphics.WebGpu/${name}`;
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
