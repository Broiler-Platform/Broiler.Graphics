import assert from 'node:assert/strict';
import test from 'node:test';
import { readEnum, readFlags, readIdl, toIdentifier, writeEnum, writeEnums } from './generate.mjs';

const specification = `Some text about \`enum GPUFruit\`.

<script type=idl>
enum GPUFruit {
    // the usual ones
    "apple",
    "pear-green", // "not-a-fruit"
};
</script>

<script type=idl>
[Exposed=(Window, Worker), SecureContext]
namespace GPUJuice {
    const GPUFlagsConstant FRESH      = 0x0001;
    const GPUFlagsConstant WITH_SUGAR = 0x0200;
};
</script>
`;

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
  assert.deepEqual(readEnum(idl, 'GPUFruit'), ['apple', 'pear-green']);
  assert.deepEqual(readFlags(idl, 'GPUJuice'), [['FRESH', '0x0001'], ['WITH_SUGAR', '0x0200']]);
});

test('nothing is written if the specification has dropped something, or if two names would be one', () => {
  assert.throws(() => writeEnums(specification, '0123456789abcdef'), /The specification has no enum GPUAddressMode\./);
  assert.throws(() => writeEnum('GPUFruit', '', [['Apple', ','], ['Pear', ','], ['Apple', ',']]), /GPUFruit would have Apple twice\./);
});
