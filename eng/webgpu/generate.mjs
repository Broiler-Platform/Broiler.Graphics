// Writes the parts of the WebGPU core that the pinned specification spells out, so that nobody types them by hand.
// So far these are the enums and flags. What this writes is committed.
//
//   node eng/webgpu/fetch.mjs               once before, because it fetches the specification
//   node eng/webgpu/generate.mjs
//   node eng/webgpu/generate.mjs --check    writes nothing, and fails if there would be something to change

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readPins } from './fetch.mjs';

const root = fileURLToPath(new URL('../../', import.meta.url));

// What the core uses, and what each is about. Whoever needs another one adds it here.
const enums = {
  GPUAddressMode: 'What a sampler finds beyond the edge of a texture.',
  GPUBlendFactor: 'What a color is multiplied with before blending.',
  GPUBlendOperation: 'How two colors become one.',
  GPUBufferBindingType: 'What a shader does with a buffer.',
  GPUCompareFunction: 'When a comparison is passed.',
  GPUCullMode: 'Which side of a triangle is not drawn.',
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
  GPUShaderStage: 'The stages of a pipeline that see a binding.',
  GPUTextureUsage: 'What a texture may be used for.',
};

export function readIdl(specification) {
  return [...specification.matchAll(/^<script type=idl>\n(.*?)^<\/script>/gms)].map(([, block]) => block).join('\n');
}

function readBody(idl, kind, name) {
  const body = idl.match(new RegExp(`^${kind} ${name} \\{\\n(.*?)^\\};`, 'ms'))?.[1];
  if (body === undefined) throw new Error(`The specification has no ${kind} ${name}.`);
  return body.replace(/\/\/.*/g, '');
}

export function readEnum(idl, name) {
  return [...readBody(idl, 'enum', name).matchAll(/"([^"]*)"/g)].map(([, value]) => value);
}

export function readFlags(idl, name) {
  return [...readBody(idl, 'namespace', name).matchAll(/const GPUFlagsConstant (\w+)\s*=\s*(0x[0-9A-Fa-f]+);/g)]
    .map(([, flag, value]) => [flag, value]);
}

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

export function writeEnums(specification, revision) {
  const idl = readIdl(specification);
  const types = [
    ...Object.entries(enums).map(([name, summary]) =>
      [name, writeEnum(name, summary, readEnum(idl, name).map(value => [toIdentifier(value), `, // ${value}`]))]),
    ...Object.entries(flags).map(([name, summary]) =>
      [name, writeEnum(name, summary, [['None', ' = 0,'], ...readFlags(idl, name).map(([flag, value]) => [toIdentifier(flag), ` = ${value},`])], { isFlags: true })]),
  ];
  return `// <auto-generated>
//   Written by eng/webgpu/generate.mjs. Change that, and not this.
//
//   This file includes material derived from WebGPU, https://www.w3.org/TR/webgpu/, as of revision ${revision.slice(0, 12)}
//   of https://github.com/gpuweb/gpuweb. Copyright © 2026 World Wide Web Consortium.
//   https://www.w3.org/copyright/software-license-2023/
// </auto-generated>

using System;

namespace Broiler.Graphics.WebGpu;

${types.sort(([a], [b]) => (a < b ? -1 : 1)).map(([, text]) => text).join('\n\n')}
`;
}

function main(isCheck) {
  const { specification } = readPins();
  const source = `${root}.cache/webgpu/specification-${specification.revision.slice(0, 12)}/spec/index.bs`;
  if (!existsSync(source)) throw new Error('The specification is not here yet. Run this first: node eng/webgpu/fetch.mjs');

  const file = 'src/Broiler.Graphics.WebGpu/Enums.g.cs';
  const text = writeEnums(readFileSync(source, 'utf8'), specification.revision);
  // Git may have given the committed file the line ends of this machine.
  if (existsSync(root + file) && readFileSync(root + file, 'utf8').replaceAll('\r\n', '\n') === text) {
    console.log(`${file} is up to date.`);
  } else if (isCheck) {
    throw new Error(`${file} is not what the generator writes. Run this, and commit what changes: node eng/webgpu/generate.mjs`);
  } else {
    writeFileSync(root + file, text);
    console.log(`${file} has been written.`);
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
