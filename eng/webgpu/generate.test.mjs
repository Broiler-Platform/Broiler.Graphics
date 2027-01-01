import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import test from 'node:test';
import { toIdentifier, writeEnum, writeFiles, writeVertexFormats } from './generate.mjs';
import { countComponents, readCondition, readEnum, readFeatures, readFlags, readFormats, readIdl, readLimits, readTable, readVertexFormats } from './specification.mjs';

// A specification as small as it can be: written like the real one, with a few entries of each kind.
const specification = `Some text about \`enum GPUFeatureName\`.

### Limits ### {#limits}

<table class=data>
    <thead>
        <tr><th>Limit name <th>Type <th>[=Limit class=] <th>[=limit/Default=] <th>[=limit/Compatibility Mode Default=]
    </thead>

    <tr><td><dfn>maxTextureDimension1D</dfn>
        <td>{{GPUSize32}} <td>[=limit class/maximum=] <td>8192 <td>4096
    <tr class=row-continuation><td colspan=5>
        The maximum allowed value for the {{GPUTextureDescriptor/size}}.

    <tr><td><dfn>maxBufferSize</dfn>
        <td>{{GPUSize64}} <td>[=limit class/maximum=] <td colspan=2>268435456 bytes (256 MiB)
    <tr><td><dfn>minUniformBufferOffsetAlignment</dfn>
        <td>{{GPUSize32}} <td>[=limit class/alignment=] <td colspan=2>256 bytes
</table>

<script type=idl>
[Exposed=(Window, Worker), SecureContext]
interface GPUSupportedLimits {
    readonly attribute unsigned long maxTextureDimension1D;
    readonly attribute unsigned long long maxBufferSize;
    readonly attribute unsigned long minUniformBufferOffsetAlignment;
};
</script>

#### Feature Dependencies #### {#feature-dependencies}

<table class=data>
    <thead>
        <tr><th>This feature... <th>requires these features and their dependencies.
    </thead>
    <tr><td>{{GPUFeatureName/"sliced-3d"}}
        <td>
            - {{GPUFeatureName/"compression"}}
            - {{GPUFeatureName/"depth-more"}}
</table>

<script type=idl>
enum GPUFeatureName {
    // the first ones
    "compression",
    "sliced-3d", // "not-a-feature"
    "depth-more",
    "float-filterable",
};
</script>

<script type=idl>
[Exposed=(Window, Worker), SecureContext]
namespace GPUTextureUsage {
    const GPUFlagsConstant COPY_SRC        = 0x01;
    const GPUFlagsConstant TEXTURE_BINDING = 0x04;
};
</script>

<script type=idl>
enum GPUTextureFormat {
    "r8unorm",
    "rg32float",
    "bc1-rgba-unorm",
    "bc1-rgba-unorm-srgb",
    "depth32float-stencil8",
};
</script>

# Feature Index # {#feature-index}

<h3 id=depth-more data-dfn-type=enum-value data-dfn-for=GPUFeatureName>\`"depth-more"\`
</h3>

New {{GPUTextureFormat}} enum values:

- {{GPUTextureFormat/"depth32float-stencil8"}}

<h3 id=dom-gpufeaturename-sliced-3d data-dfn-type=enum-value data-dfn-for=GPUFeatureName>\`"sliced-3d"\`
</h3>

### Plain color formats ### {#plain-color-formats}

All [$Validate texture format required features|supported$] plain color formats support usages
{{GPUTextureUsage/COPY_SRC}}, {{GPUTextureUsage/COPY_DST}}, and
{{GPUTextureUsage/TEXTURE_BINDING}}, and dimension {{GPUTextureDimension/"3d"}}.

<table class=data>
    <thead class=stickyheader>
        <tr>
            <th rowspan=2>Format
            <th colspan=3>{{GPUTextureUsage/STORAGE_BINDING}}
        <tr>
            <th class=vertical><span>{{GPUStorageTextureAccess/"write-only"}}</span>
    </thead>
    <tr><th colspan=12>8 bits per component (1-byte [=render target component alignment=])
    <tr>
        <td>{{GPUTextureFormat/r8unorm}}
        <td>
        <td>{{GPUTextureSampleType/"float"}},<br/>{{GPUTextureSampleType/"unfilterable-float"}}
        <td>&checkmark;
        <td>&checkmark;
        <td>&checkmark;
        <td><!-- Metal -->
        <td colspan=2>If {{GPUFeatureName/"sliced-3d"}} is enabled
        <td>
        <td colspan=2>1
    <tr><th colspan=12>32 bits per component (4-byte [=render target component alignment=])
    <tr>
        <td>{{GPUTextureFormat/rg32float}}
        <td>{{GPUFeatureName/"float-filterable"}}
        <td>
            <p>{{GPUTextureSampleType/"float"}} if {{GPUFeatureName/"float-filterable"}} is enabled
            <p>{{GPUTextureSampleType/"unfilterable-float"}}
        <td>&checkmark;
        <td>
        <td>
        <td>
        <td>
        <td>
        <td>
        <td>8
        <td>12
</table>

### Depth-stencil formats ### {#depth-formats}

All [=depth-or-stencil formats=] support the {{GPUTextureUsage/COPY_SRC}}, {{GPUTextureUsage/COPY_DST}},
{{GPUTextureUsage/TEXTURE_BINDING}}, and {{GPUTextureUsage/RENDER_ATTACHMENT}} usages.
All of these formats support multisampling.

<table class=data>
    <tr>
        <td rowspan=2 style="white-space: nowrap">{{GPUTextureFormat/depth32float-stencil8}}
        <td rowspan=2>5 &minus; 8
        <td>depth
        <td>{{GPUTextureSampleType/"depth"}}, {{GPUTextureSampleType/"unfilterable-float"}}
        <td>&checkmark;
        <td>&cross;
        <td>4
        <td>{{GPUTextureFormat/depth32float}}
    <tr>
        <td>stencil
        <td>{{GPUTextureSampleType/"uint"}}
        <td colspan=2>&cross;
        <td>&ndash;
        <td>{{GPUTextureFormat/stencil8}}
</table>

### Packed formats ### {#packed-formats}

All of these formats are [=filterable=].
None of these formats are [=renderable=] or support multisampling.

<table class=data>
    <tr>
        <td>{{GPUTextureFormat/bc1-rgba-unorm}}
        <td rowspan=2>8
        <td rowspan=2>{{GPUTextureSampleType/"float"}},<br/>{{GPUTextureSampleType/"unfilterable-float"}}
        <td rowspan=2>4 &times; 4
        <td rowspan=2>If {{GPUFeatureName/"sliced-3d"}} is enabled
        <td rowspan=2>{{GPUFeatureName/compression}}
    <tr>
        <td>{{GPUTextureFormat/bc1-rgba-unorm-srgb}}
</table>

#### Vertex Formats #### {#vertex-formats}

<table class=data>
    <thead>
        <tr><th>Vertex format prefix <th>Vertex data type <th>Compatible WGSL types
    </thead>
    <tr><td>\`uint\` <td>unsigned int <td>\`u32\`
    <tr><td>\`unorm\` <td>unsigned normalized <td rowspan=2>\`f16\`, \`f32\`
    <tr><td>\`float\` <td>floating point
</table>

<table class=data>
    <tr><td>uint8 <td>an example, and not the table that counts
</table>

<script type=idl>
enum GPUVertexFormat {
    "uint8",
    "unorm10-10-10-2",
    "float32x3",
};
</script>

<table class=data>
    <thead>
        <tr><th>Vertex format <th>Data type <th>Components <th><dfn abstract-op for=GPUVertexFormat>byteSize</dfn> <th>Example WGSL type
    </thead>
    <tr><td><dfn>"uint8"</dfn> <td>unsigned int <td>1 <td>1 <td><code>u32</code>
    <tr><td><dfn>"unorm10-10-10-2"</dfn> <td>unsigned normalized <td>4 <td>4 <td><code>vec4&lt;f32&gt;</code>
    <tr><td><dfn>"float32x3"</dfn> <td>float <td>3 <td>12 <td><code>vec3&lt;f32&gt;</code>
</table>
`;

function change(from, to) {
  assert.equal(specification.split(from).length, 2, from);
  return specification.replace(from, to);
}

test('a name in C# can be told from the name in the specification', () => {
  for (const [name, identifier] of Object.entries({
    'zero': 'Zero',
    'one-minus-src1-alpha': 'OneMinusSrc1Alpha',
    'COPY_SRC': 'CopySrc',
    'ALL': 'All',
    '2d': 'D2',
    '2d-array': 'D2Array',
    'r8unorm': 'R8Unorm',
    'bgra8unorm-srgb': 'Bgra8UnormSrgb',
    'rg11b10ufloat': 'Rg11b10Ufloat',
    'depth24plus-stencil8': 'Depth24PlusStencil8',
    'depth32float-stencil8': 'Depth32FloatStencil8',
    'bc6h-rgb-ufloat': 'Bc6hRgbUfloat',
    'etc2-rgb8a1unorm-srgb': 'Etc2Rgb8a1UnormSrgb',
    'astc-10x10-unorm': 'Astc10x10Unorm',
    'float32x3': 'Float32x3',
    'uint16': 'Uint16',
    'unorm10-10-10-2': 'Unorm10_10_10_2',
    'unorm8x4-bgra': 'Unorm8x4Bgra',
  })) {
    assert.equal(toIdentifier(name), identifier);
  }
});

test('enums and flags are read as they stand, without their comments', () => {
  const idl = readIdl(specification);
  assert.deepEqual(readEnum(idl, 'GPUFeatureName'), ['compression', 'sliced-3d', 'depth-more', 'float-filterable']);
  assert.deepEqual(readFlags(idl, 'GPUTextureUsage'), [['COPY_SRC', '0x01'], ['TEXTURE_BINDING', '0x04']]);
});

test('a table is read with every cell in each place that it covers', () => {
  assert.deepEqual(readTable(`### Fruit ### {#fruit}

<table>
    <thead><tr><th rowspan=2>Name <th colspan=2 class=wide>Colors</thead>
    <tr><th>first <th><span>second</span>
    <tr><td>apple <!-- the usual one --> <td>red <td rowspan=2>green<br/>or yellow
    <tr><td>pear <td>
    <tr><td colspan=3>and so on
</table>

<table><tr><td>another one</table>
`, 'Fruit'), [
    ['Name', 'Colors', 'Colors'],
    ['Name', 'first', 'second'],
    ['apple', 'red', 'green or yellow'],
    ['pear', '', 'green or yellow'],
    ['and so on', 'and so on', 'and so on'],
  ]);
  assert.throws(() => readTable('### Fruit ### {#fruit}', 'Vegetables'), /Expected one heading "Vegetables"/);
});

test('a condition is always, never or a feature, and anything else is an error', () => {
  assert.equal(readCondition('&checkmark;'), 'always');
  assert.equal(readCondition('&check;'), 'always');
  assert.equal(readCondition(''), 'never');
  assert.equal(readCondition('&cross;'), 'never');
  assert.equal(readCondition('If {{GPUFeatureName/"sliced-3d"}} is enabled'), 'sliced-3d');
  assert.throws(() => readCondition('If {{GPUFeatureName/"sliced-3d"}} is not enabled'), /This is no condition/);
  assert.throws(() => readCondition('sometimes'), /This is no condition/);
});

test('limits are read with their size, kind and default, and are those of the interface', () => {
  assert.deepEqual(readLimits(specification), [
    { name: 'maxTextureDimension1D', bits: 32, isAlignment: false, default: 8192 },
    { name: 'maxBufferSize', bits: 64, isAlignment: false, default: 268435456 },
    { name: 'minUniformBufferOffsetAlignment', bits: 32, isAlignment: true, default: 256 },
  ]);
  assert.throws(() => readLimits(change('attribute unsigned long long maxBufferSize;', 'attribute unsigned long long maxSize;')), /not that of the interface/);
  assert.throws(() => readLimits(change('[=limit class/alignment=]', '[=limit class/minimum=]')), /something else than expected about minUniformBufferOffsetAlignment/);
  assert.throws(() => readLimits(change('<td>8192', '<td>none')), /something else than expected about maxTextureDimension1D/);
});

test('features are read with what they require', () => {
  assert.deepEqual(readFeatures(specification), [
    { name: 'compression', requires: [] },
    { name: 'sliced-3d', requires: ['compression', 'depth-more'] },
    { name: 'depth-more', requires: [] },
    { name: 'float-filterable', requires: [] },
  ]);
  assert.throws(() => readFeatures(change('<tr><td>{{GPUFeatureName/"sliced-3d"}}', '<tr><td>{{GPUFeatureName/"sliced"}}')), /something that is no feature/);
});

test('texture formats are read from all three tables', () => {
  const never = { render: 'never', blend: 'never', multisample: 'never', resolve: 'never', writeOnly: 'never', readOnly: 'never', readWrite: 'never', in3D: 'never' };
  const color = { sampleType: 'unfilterable-float', filterable: 'always', copySource: 'always', copyDestination: 'always' };
  const compressed = {
    ...never, blockWidth: 4, blockHeight: 4, feature: 'compression', memory: 8, in3D: 'sliced-3d', linear: 'bc1-rgba-unorm', color: { ...color, bytes: 8, components: 4 },
  };
  assert.deepEqual(readFormats(specification), [
    {
      ...never, name: 'r8unorm', linear: 'r8unorm', feature: undefined, blockWidth: 1, blockHeight: 1, memory: 1, color: { ...color, bytes: 1, components: 1 },
      render: 'always', blend: 'always', multisample: 'always', writeOnly: 'sliced-3d', readOnly: 'sliced-3d', in3D: 'always', renderCost: 1, renderAlignment: 1,
    },
    {
      ...never, name: 'rg32float', linear: 'rg32float', feature: 'float-filterable', blockWidth: 1, blockHeight: 1, memory: 8,
      color: { ...color, filterable: 'float-filterable', bytes: 8, components: 2 }, render: 'always', in3D: 'always', renderCost: 12, renderAlignment: 4,
    },
    { ...compressed, name: 'bc1-rgba-unorm' },
    { ...compressed, name: 'bc1-rgba-unorm-srgb' },
    {
      ...never, name: 'depth32float-stencil8', linear: 'depth32float-stencil8', feature: 'depth-more', blockWidth: 1, blockHeight: 1, memory: 8, render: 'always', multisample: 'always',
      depth: { sampleType: 'depth', filterable: 'never', bytes: 4, format: 'depth32float', copySource: 'always', copyDestination: 'never' },
      stencil: { sampleType: 'uint', filterable: 'never', bytes: 0, format: 'stencil8', copySource: 'never', copyDestination: 'never' },
    },
  ]);
});

test('formats that are not as expected are an error', () => {
  for (const [from, to, message] of [
    ['    "rg32float",\n', '', /in both: rg32float/],
    ['    "r8unorm",\n', '    "r8unorm",\n    "r8snorm",\n', /in both: r8snorm/],
    ['{{GPUTextureFormat/bc1-rgba-unorm-srgb}}', '{{GPUTextureFormat/r8unorm}}', /r8unorm is in two tables/],
    ['None of these formats are [=renderable=]', 'Some of these formats are [=renderable=]', /no longer says: All of these formats are \[=filterable=\]/],
    ['All of these formats support multisampling.', 'Most of these formats support multisampling.', /no longer says: All \[=depth-or-stencil formats=\]/],
    ['<td>{{GPUTextureSampleType/"uint"}}', '<td>{{GPUTextureSampleType/"uint"}}, {{GPUTextureSampleType/"sint"}}', /Expected one sample type/],
    ['- {{GPUTextureFormat/"depth32float-stencil8"}}', '- {{GPUTextureFormat/"bc1-rgba-unorm"}}', /two features for bc1-rgba-unorm/],
  ]) {
    assert.throws(() => readFormats(change(from, to)), message);
  }
});

test('channels are counted by the name of a format', () => {
  for (const [name, components] of Object.entries({
    'r8unorm': 1, 'rg16float': 2, 'rgba8unorm-srgb': 4, 'bgra8unorm': 4, 'rgb10a2uint': 4, 'rg11b10ufloat': 3, 'rgb9e5ufloat': 3,
    'bc1-rgba-unorm': 4, 'bc4-r-snorm': 1, 'bc5-rg-unorm': 2, 'bc6h-rgb-ufloat': 3, 'etc2-rgb8unorm': 3, 'etc2-rgb8a1unorm-srgb': 4, 'eac-r11unorm': 1, 'eac-rg11snorm': 2, 'astc-4x4-unorm': 4,
  })) {
    assert.equal(countComponents(name), components, name);
  }
  assert.throws(() => countComponents('stencil8'), /Cannot tell the channels of stencil8/);
});

test('vertex formats are read with their bytes, and with what they are to a shader', () => {
  assert.deepEqual(readVertexFormats(specification), [
    { name: 'uint8', scalars: ['u32'], bytes: 1 },
    { name: 'unorm10-10-10-2', scalars: ['f16', 'f32'], bytes: 4 },
    { name: 'float32x3', scalars: ['f16', 'f32'], bytes: 12 },
  ]);
  const [, table] = writeVertexFormats(specification).match(/\[\n(.*?)\n    \];/s);
  assert.deepEqual(table.split('\n').map(line => line.trim()), ['new(ShaderScalar.U32, 1), // uint8', 'new(ShaderScalar.F32, 4), // unorm10-10-10-2', 'new(ShaderScalar.F32, 12), // float32x3']);

  for (const [from, to, message] of [
    ['    "float32x3",\n', '', /not that of the enum GPUVertexFormat/],
    ['<td>3 <td>12', '<td>3 <td>twelve', /something else than expected about float32x3/],
    ['<tr><td>\`uint\`', '<tr><td>\`uint8\`', /something else than expected about uint8/],
  ]) {
    assert.throws(() => readVertexFormats(change(from, to)), message);
  }
  assert.throws(() => writeVertexFormats(change('<td>unsigned int <td>\`u32\`', '<td>unsigned int <td>\`u32\`, \`i32\`')), /nothing for a vertex format that is u32 or i32 to a shader/);
});

test('the notices name each file that is generated for the compiler', () => {
  const root = new URL('../../', import.meta.url), notices = readFileSync(new URL('THIRD_PARTY_NOTICES.md', root), 'utf8');
  const files = readdirSync(new URL('src/Broiler.Graphics.WebGpu.Wgsl/', root), { recursive: true }).map(file => file.replaceAll('\\', '/')).filter(file => file.endsWith('.g.cs') && !/^(bin|obj)\//.test(file));
  assert.ok(files.includes('Vocabulary.g.cs') && files.includes('Functions/BuiltInFunctions.g.cs'), files.join(', '));
  assert.deepEqual(files.filter(file => !notices.includes(`](src/Broiler.Graphics.WebGpu.Wgsl/${file})`)), []);
});

test('nothing is written if the specification has dropped something, or if two names would be one', () => {
  assert.throws(() => writeFiles({ webgpu: specification }, { specification: { revision: '0123456789abcdef' } }), /Expected one enum GPUAddressMode in the specification, and found 0\./);
  assert.throws(() => writeEnum('GPUFruit', '', [['Apple', ','], ['Pear', ','], ['Apple', ',']]), /GPUFruit would have Apple twice\./);
});
