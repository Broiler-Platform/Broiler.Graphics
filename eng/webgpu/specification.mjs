// Reads what generate.mjs needs out of the source of the WebGPU specification: interfaces, and the tables of limits, features, texture
// formats and vertex formats. Whatever does not look as expected is an error, so that a newer revision cannot slip through half
// understood.

export const only = (matches, what) => {
  if (matches.length !== 1) throw new Error(`Expected one ${what} in the specification, and found ${matches.length}.`);
  return matches[0];
};

export function readIdl(specification) {
  return [...specification.matchAll(/^<script type=idl>\n(.*?)^<\/script>/gms)].map(([, block]) => block).join('\n');
}

function readBody(idl, kind, name) {
  const [, body] = only([...idl.matchAll(new RegExp(`^${kind} ${name} \\{\\n(.*?)^\\};`, 'gms'))], `${kind} ${name}`);
  return body.replace(/\/\/.*/g, '');
}

export function readEnum(idl, name) {
  return [...readBody(idl, 'enum', name).matchAll(/"([^"]*)"/g)].map(([, value]) => value);
}

export function readFlags(idl, name) {
  return [...readBody(idl, 'namespace', name).matchAll(/const GPUFlagsConstant (\w+)\s*=\s*(0x[0-9A-Fa-f]+);/g)]
    .map(([, flag, value]) => [flag, value]);
}

// The rows of the first table after a heading.
export function readTable(specification, heading) {
  return readFirstTable(specification.slice(only([...specification.matchAll(new RegExp(`^#+ ${heading} #`, 'gm'))], `heading "${heading}"`).index));
}

// The rows of the first table in a text, each a list of cells without their tags. A cell that covers several places is repeated in each
// of them, so that every row has all of its columns.
export function readFirstTable(text) {
  const table = text.match(/<table\b.*?<\/table>/s)?.[0].replace(/<!--.*?-->/gs, '') ?? '';
  const grid = [];
  for (const [y, [, row]] of [...table.matchAll(/<tr\b[^>]*>(.*?)(?=<tr\b|<\/table>)/gs)].entries()) {
    let x = 0;
    for (const [, attributes, content] of row.matchAll(/<t[dh]\b([^>]*)>(.*?)(?=<t[dh]\b|$)/gs)) {
      const span = name => Number(attributes.match(new RegExp(`\\b${name}=(\\d+)`))?.[1] ?? 1);
      const cell = content.replace(/<[^>]*>/g, ' ').replace(/\s+/g, ' ').trim();
      while (grid[y]?.[x] !== undefined) x++;
      for (let down = 0; down < span('rowspan'); down++) {
        for (let right = 0; right < span('colspan'); right++) (grid[y + down] ??= [])[x + right] = cell;
      }
    }
  }
  return grid;
}

// {{GPUTextureFormat/"r8unorm"}} is a link to a value of an enum. The quotes are optional.
const link = type => `\\{\\{${type}/"?([^"}]+)"?\\}\\}`;
const readLink = (cell, type) => cell.match(new RegExp(`^${link(type)}$`))?.[1];

// When something is so: 'always', 'never', or with the feature that is named.
export function readCondition(cell) {
  if (/^&check(mark)?;$/.test(cell)) return 'always';
  if (cell === '' || cell === '&cross;') return 'never';
  const feature = cell.match(new RegExp(`^If ${link('GPUFeatureName')} is enabled$`))?.[1];
  if (!feature) throw new Error(`This is no condition: ${cell}`);
  return feature;
}

export function readLimits(specification) {
  const limits = readTable(specification, 'Limits')
    .filter(([, type]) => /^\{\{GPUSize\d+\}\}$/.test(type))
    .map(([name, type, kind, value]) => ({
      name,
      bits: Number(type.match(/\d+/)[0]),
      isAlignment: { '[=limit class/maximum=]': false, '[=limit class/alignment=]': true }[kind],
      default: Number(value.match(/^\d+/)?.[0]),
    }));
  const attributes = [...readBody(readIdl(specification), 'interface', 'GPUSupportedLimits').matchAll(/readonly attribute unsigned long(?: long)? (\w+);/g)];
  if (attributes.map(([, name]) => name).join() !== limits.map(({ name }) => name).join()) {
    throw new Error('The table of limits is not that of the interface GPUSupportedLimits.');
  }
  const odd = limits.find(limit => limit.isAlignment === undefined || Number.isNaN(limit.default));
  if (odd) throw new Error(`The table of limits says something else than expected about ${odd.name}.`);
  return limits;
}

export function readFeatures(specification) {
  const required = new Map(readTable(specification, 'Feature Dependencies').slice(1).map(([feature, list]) =>
    [readLink(feature, 'GPUFeatureName'), [...list.matchAll(new RegExp(link('GPUFeatureName'), 'g'))].map(([, name]) => name)]));
  const features = readEnum(readIdl(specification), 'GPUFeatureName').map(name => ({ name, requires: required.get(name) ?? [] }));
  if (features.filter(({ requires }) => requires.length > 0).length !== required.size) {
    throw new Error('The table of dependencies names something that is no feature.');
  }
  return features;
}

// The feature index says for some features which formats they bring.
function readFormatsOfFeatures(specification) {
  const formats = new Map();
  for (const [, feature, section] of specification.matchAll(/^<h3 id=[\w-]+ data-dfn-type=enum-value data-dfn-for=GPUFeatureName>`"([\w-]+)"`(.*?)(?=^<h3 |^# )/gms)) {
    const list = section.match(/^New \{\{GPUTextureFormat\}\} enum values:\n\n((?:- .*\n)+)/m)?.[1] ?? '';
    for (const [, format] of list.matchAll(new RegExp(link('GPUTextureFormat'), 'g'))) formats.set(format, feature);
  }
  return formats;
}

// The channels are in the name: rg16float has two, rg11b10ufloat three, and etc2-rgb8a1unorm four.
export function countComponents(name) {
  if (name.startsWith('astc-')) return 4;
  const channels = name.replace(/^(bc\d+h?|etc2|eac)-/, '').match(/^(?:[rgba]+\d+)+|^[rgba]+(?=-)/)?.[0];
  if (!channels) throw new Error(`Cannot tell the channels of ${name}.`);
  return channels.replace(/\d/g, '').length;
}

export function readFormats(specification) {
  const say = sentence => {
    if (!specification.replace(/\s+/g, ' ').includes(sentence)) throw new Error(`The specification no longer says: ${sentence}`);
  };
  // What a shader gets from a texture: the type, and when it may be filtered as well.
  const readSamples = cell => {
    const types = new Map([...cell.matchAll(new RegExp(`${link('GPUTextureSampleType')}(?: if ${link('GPUFeatureName')} is enabled)?`, 'g'))]
      .map(([, type, feature]) => [type, feature ?? 'always']));
    const filterable = types.get('float') ?? 'never';
    types.delete('float');
    const sampleType = types.has('depth') && types.size === 2 && types.has('unfilterable-float') ? 'depth'
      : only([...types], `sample type in "${cell}"`)[0];
    return { sampleType, filterable };
  };
  const never = Object.fromEntries(['render', 'blend', 'multisample', 'resolve', 'writeOnly', 'readOnly', 'readWrite', 'in3D'].map(use => [use, 'never']));
  const readFormat = cell => readLink(cell, 'GPUTextureFormat');
  const formats = new Map();
  const add = (name, format) => {
    if (formats.has(name)) throw new Error(`${name} is in two tables.`);
    formats.set(name, { name, blockWidth: 1, blockHeight: 1, ...never, ...format });
  };

  say('All [$Validate texture format required features|supported$] plain color formats support usages {{GPUTextureUsage/COPY_SRC}}, ' +
    '{{GPUTextureUsage/COPY_DST}}, and {{GPUTextureUsage/TEXTURE_BINDING}}, and dimension {{GPUTextureDimension/"3d"}}.');
  let alignment;
  for (const row of readTable(specification, 'Plain color formats')) {
    // The rows between say how the ones below them are aligned.
    alignment = Number(row[0].match(/\((\d)-byte \[=render target component alignment=\]\)/)?.[1] ?? alignment);
    const name = readFormat(row[0]);
    if (!name) continue;
    const [, feature, samples, render, blend, multisample, resolve, writeOnly, readOnly, readWrite, bytes, cost] = row;
    add(name, {
      feature: readLink(feature, 'GPUFeatureName'),
      color: { ...readSamples(samples), bytes: Number(bytes), copySource: 'always', copyDestination: 'always', components: countComponents(name) },
      ...Object.fromEntries(Object.entries({ render, blend, multisample, resolve, writeOnly, readOnly, readWrite }).map(([use, cell]) => [use, readCondition(cell)])),
      in3D: 'always',
      memory: Number(bytes),
      renderCost: Number(cost),
      renderAlignment: alignment,
    });
  }

  say('All of these formats are [=filterable=]. None of these formats are [=renderable=] or support multisampling.');
  for (const [format, bytes, samples, block, in3D, feature] of readTable(specification, 'Packed formats')) {
    const name = readFormat(format);
    if (!name) continue;
    const [, blockWidth, blockHeight] = block.match(/^(\d+) &times; (\d+)$/).map(Number);
    add(name, {
      feature: readLink(feature, 'GPUFeatureName'),
      blockWidth,
      blockHeight,
      color: { ...readSamples(samples), bytes: Number(bytes), copySource: 'always', copyDestination: 'always', components: countComponents(name) },
      in3D: readCondition(in3D),
      memory: Number(bytes),
    });
  }

  say('All [=depth-or-stencil formats=] support the {{GPUTextureUsage/COPY_SRC}}, {{GPUTextureUsage/COPY_DST}}, ' +
    '{{GPUTextureUsage/TEXTURE_BINDING}}, and {{GPUTextureUsage/RENDER_ATTACHMENT}} usages. All of these formats support multisampling.');
  for (const [format, memory, aspect, samples, copySource, copyDestination, bytes, aspectFormat] of readTable(specification, 'Depth-stencil formats')) {
    const name = readFormat(format);
    if (!name) continue;
    // Where the table gives a range, the most counts.
    if (!formats.has(name)) add(name, { render: 'always', multisample: 'always', memory: Number(memory.match(/\d+$/)[0]) });
    formats.get(name)[aspect] = {
      ...readSamples(samples), bytes: Number(bytes) || 0, format: readFormat(aspectFormat),
      copySource: readCondition(copySource), copyDestination: readCondition(copyDestination),
    };
  }

  const names = readEnum(readIdl(specification), 'GPUTextureFormat');
  const missing = names.filter(name => !formats.has(name)), unknown = [...formats.keys()].filter(name => !names.includes(name));
  if (missing.length + unknown.length > 0) throw new Error(`These formats are in the tables or in the enum, but not in both: ${[...missing, ...unknown].join(', ')}`);

  const features = readFormatsOfFeatures(specification);
  for (const format of formats.values()) {
    if (format.feature && features.has(format.name) && features.get(format.name) !== format.feature) {
      throw new Error(`The specification names two features for ${format.name}.`);
    }
    format.feature ??= features.get(format.name);
    format.linear = names.includes(`${format.name}-srgb`) || !format.name.endsWith('-srgb') ? format.name : format.name.slice(0, -'-srgb'.length);
  }
  return names.map(name => formats.get(name));
}

// What a shader can take each vertex format for, and how many bytes a value has.
export function readVertexFormats(specification) {
  // The name of a format begins with its type, and a table of its own says what that means for a shader.
  const types = readTable(specification, 'Vertex Formats').slice(1)
    .map(([prefix, , scalars]) => [prefix.match(/^`([a-z]+)`$/)?.[1], [...scalars.matchAll(/`(\w+)`/g)].map(([, scalar]) => scalar)]);
  const names = readEnum(readIdl(specification), 'GPUVertexFormat');
  const formats = readFirstTable(specification.slice(specification.indexOf('\nenum GPUVertexFormat {'))).slice(1).map(([name, , , bytes]) => ({
    name: name.replaceAll('"', ''),
    scalars: types.find(([prefix]) => name.match(/[a-z]+/)?.[0] === prefix)?.[1],
    bytes: Number(bytes),
  }));
  const odd = formats.find(({ scalars, bytes }) => !scalars?.length || !(bytes > 0));
  if (odd) throw new Error(`The table of vertex formats says something else than expected about ${odd.name}.`);
  if (formats.map(({ name }) => name).join() !== names.join()) throw new Error('The table of vertex formats is not that of the enum GPUVertexFormat.');
  return formats;
}
