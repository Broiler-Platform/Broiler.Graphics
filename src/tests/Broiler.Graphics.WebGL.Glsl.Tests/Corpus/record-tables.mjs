// Records complete tables from Chromium: which types every operator, constructor and built-in function
// takes and gives, and what constant expressions come to.
//
//   node record-tables.mjs <1 or 2> tables.json
//
// The number is the version of WebGL: 1 is for GLSL ES 1.00, and 2 for GLSL ES 3.00.
//
// Chromium names the line of every error. So a shader with a thousand statements, one on each line,
// answers a thousand questions. The type of a result is found by giving it to a variable of each type.
// Values of constants are read from the SPIR-V code that Chromium makes, which WEBGL_debug_shaders shows.

import { writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const [webgl, file] = process.argv.slice(2);
if (!['1', '2'].includes(webgl) || !file) {
  console.error('usage: node record-tables.mjs <1 or 2> tables.json');
  process.exit(2);
}
const isEs300 = webgl === '2';

// All pairs of the first list and all longer combinations of the second one are tried.
const samplers = !isEs300 ? ['sampler2D', 'samplerCube'] : ['sampler2D', 'samplerCube', 'sampler3D', 'sampler2DArray', 'sampler2DShadow', 'samplerCubeShadow', 'sampler2DArrayShadow',
  'isampler2D', 'isamplerCube', 'isampler3D', 'isampler2DArray', 'usampler2D', 'usamplerCube', 'usampler3D', 'usampler2DArray'];
const numbers = !isEs300
  ? ['float', 'int', 'bool', 'vec2', 'vec3', 'vec4', 'ivec2', 'ivec3', 'ivec4', 'bvec2', 'bvec3', 'bvec4', 'mat2', 'mat3', 'mat4']
  : ['float', 'int', 'uint', 'bool', 'vec2', 'vec3', 'vec4', 'ivec2', 'ivec3', 'ivec4', 'uvec2', 'uvec3', 'uvec4', 'bvec2', 'bvec3', 'bvec4',
    'mat2', 'mat3', 'mat4', 'mat2x3', 'mat2x4', 'mat3x2', 'mat3x4', 'mat4x2', 'mat4x3'];
const types = [...numbers, ...samplers, 'Plain', 'WithArray', 'array', 'void'];
const fewTypes = isEs300 ? ['float', 'uint', 'bool', 'vec2', 'ivec3', 'vec4', 'mat2', 'mat3x2', 'sampler2D', 'Plain'] : ['float', 'int', 'bool', 'vec2', 'vec3', 'vec4', 'mat2', 'sampler2D', 'samplerCube', 'Plain'];
const operators = ['+', '-', '*', '/', '<', '>', '<=', '>=', '==', '!=', '&&', '||', '^^', '=', '+=', '-=', '*=', '/=',
  ...isEs300 ? ['%', '<<', '>>', '&', '|', '^', '%=', '<<=', '>>=', '&=', '|=', '^='] : []];
const constructors = [...numbers, 'Plain', 'WithArray'];

// For GLSL ES 3.00, the functions as the specification lists them (8.1 to 8.9), because there are too many combinations to
// try all. F, I, U and B stand for a number or a vector of that kind, M for a matrix, and g for nothing, i or u.
const listed = `
F radians(F) | F degrees(F) | F sin(F) | F cos(F) | F tan(F) | F asin(F) | F acos(F) | F atan(F, F) | F atan(F) | F sinh(F) | F cosh(F) | F tanh(F) | F asinh(F) | F acosh(F) | F atanh(F)
F pow(F, F) | F exp(F) | F log(F) | F exp2(F) | F log2(F) | F sqrt(F) | F inversesqrt(F)
F abs(F) | I abs(I) | F sign(F) | I sign(I) | F floor(F) | F trunc(F) | F round(F) | F roundEven(F) | F ceil(F) | F fract(F) | F mod(F, float) | F mod(F, F) | F modf(F, F)
F min(F, F) | F min(F, float) | I min(I, I) | I min(I, int) | U min(U, U) | U min(U, uint) | F max(F, F) | F max(F, float) | I max(I, I) | I max(I, int) | U max(U, U) | U max(U, uint)
F clamp(F, F, F) | F clamp(F, float, float) | I clamp(I, I, I) | I clamp(I, int, int) | U clamp(U, U, U) | U clamp(U, uint, uint) | F mix(F, F, F) | F mix(F, F, float) | F mix(F, F, B)
F step(F, F) | F step(float, F) | F smoothstep(F, F, F) | F smoothstep(float, float, F) | B isnan(F) | B isinf(F)
I floatBitsToInt(F) | U floatBitsToUint(F) | F intBitsToFloat(I) | F uintBitsToFloat(U)
uint packSnorm2x16(vec2) | vec2 unpackSnorm2x16(uint) | uint packUnorm2x16(vec2) | vec2 unpackUnorm2x16(uint) | uint packHalf2x16(vec2) | vec2 unpackHalf2x16(uint)
float length(F) | float distance(F, F) | float dot(F, F) | vec3 cross(vec3, vec3) | F normalize(F) | F faceforward(F, F, F) | F reflect(F, F) | F refract(F, F, float)
M matrixCompMult(M, M) | M outerProduct(F, F) | M transpose(M) | float determinant(M) | M inverse(M)
B lessThan(F, F) | B lessThan(I, I) | B lessThan(U, U) | B lessThanEqual(F, F) | B greaterThan(F, F) | B greaterThanEqual(F, F) | B equal(F, F) | B equal(I, I) | B equal(U, U) | B equal(B, B) | B notEqual(F, F) | B notEqual(U, U) | bool any(B) | bool all(B) | B not(B)
ivec2 textureSize(gsampler2D, int) | ivec3 textureSize(gsampler3D, int) | ivec2 textureSize(gsamplerCube, int) | ivec2 textureSize(sampler2DShadow, int) | ivec2 textureSize(samplerCubeShadow, int) | ivec3 textureSize(gsampler2DArray, int) | ivec3 textureSize(sampler2DArrayShadow, int)
gvec4 texture(gsampler2D, vec2, float) | gvec4 texture(gsampler3D, vec3, float) | gvec4 texture(gsamplerCube, vec3, float) | float texture(sampler2DShadow, vec3, float) | float texture(samplerCubeShadow, vec4, float) | gvec4 texture(gsampler2DArray, vec3, float) | float texture(sampler2DArrayShadow, vec4)
gvec4 textureProj(gsampler2D, vec3, float) | gvec4 textureProj(gsampler2D, vec4, float) | gvec4 textureProj(gsampler3D, vec4, float) | float textureProj(sampler2DShadow, vec4, float)
gvec4 textureLod(gsampler2D, vec2, float) | gvec4 textureLod(gsampler3D, vec3, float) | gvec4 textureLod(gsamplerCube, vec3, float) | float textureLod(sampler2DShadow, vec3, float) | gvec4 textureLod(gsampler2DArray, vec3, float)
gvec4 textureOffset(gsampler2D, vec2, ivec2, float) | gvec4 textureOffset(gsampler3D, vec3, ivec3, float) | float textureOffset(sampler2DShadow, vec3, ivec2, float) | gvec4 textureOffset(gsampler2DArray, vec3, ivec2, float)
gvec4 texelFetch(gsampler2D, ivec2, int) | gvec4 texelFetch(gsampler3D, ivec3, int) | gvec4 texelFetch(gsampler2DArray, ivec3, int)
gvec4 texelFetchOffset(gsampler2D, ivec2, int, ivec2) | gvec4 texelFetchOffset(gsampler3D, ivec3, int, ivec3) | gvec4 texelFetchOffset(gsampler2DArray, ivec3, int, ivec2)
gvec4 textureProjOffset(gsampler2D, vec3, ivec2, float) | gvec4 textureProjOffset(gsampler2D, vec4, ivec2, float) | gvec4 textureProjOffset(gsampler3D, vec4, ivec3, float) | float textureProjOffset(sampler2DShadow, vec4, ivec2, float)
gvec4 textureLodOffset(gsampler2D, vec2, float, ivec2) | gvec4 textureLodOffset(gsampler3D, vec3, float, ivec3) | float textureLodOffset(sampler2DShadow, vec3, float, ivec2) | gvec4 textureLodOffset(gsampler2DArray, vec3, float, ivec2)
gvec4 textureProjLod(gsampler2D, vec3, float) | gvec4 textureProjLod(gsampler2D, vec4, float) | gvec4 textureProjLod(gsampler3D, vec4, float) | float textureProjLod(sampler2DShadow, vec4, float)
gvec4 textureProjLodOffset(gsampler2D, vec3, float, ivec2) | gvec4 textureProjLodOffset(gsampler2D, vec4, float, ivec2) | gvec4 textureProjLodOffset(gsampler3D, vec4, float, ivec3) | float textureProjLodOffset(sampler2DShadow, vec4, float, ivec2)
gvec4 textureGrad(gsampler2D, vec2, vec2, vec2) | gvec4 textureGrad(gsampler3D, vec3, vec3, vec3) | gvec4 textureGrad(gsamplerCube, vec3, vec3, vec3) | float textureGrad(sampler2DShadow, vec3, vec2, vec2) | float textureGrad(samplerCubeShadow, vec4, vec3, vec3) | gvec4 textureGrad(gsampler2DArray, vec3, vec2, vec2) | float textureGrad(sampler2DArrayShadow, vec4, vec2, vec2)
gvec4 textureGradOffset(gsampler2D, vec2, vec2, vec2, ivec2) | gvec4 textureGradOffset(gsampler3D, vec3, vec3, vec3, ivec3) | float textureGradOffset(sampler2DShadow, vec3, vec2, vec2, ivec2) | gvec4 textureGradOffset(gsampler2DArray, vec3, vec2, vec2, ivec2) | float textureGradOffset(sampler2DArrayShadow, vec4, vec2, vec2, ivec2)
gvec4 textureProjGrad(gsampler2D, vec3, vec2, vec2) | gvec4 textureProjGrad(gsampler2D, vec4, vec2, vec2) | gvec4 textureProjGrad(gsampler3D, vec4, vec3, vec3) | float textureProjGrad(sampler2DShadow, vec4, vec2, vec2)
gvec4 textureProjGradOffset(gsampler2D, vec3, vec2, vec2, ivec2) | gvec4 textureProjGradOffset(gsampler2D, vec4, vec2, vec2, ivec2) | gvec4 textureProjGradOffset(gsampler3D, vec4, vec3, vec3, ivec3) | float textureProjGradOffset(sampler2DShadow, vec4, vec2, vec2, ivec2)
F dFdx(F) | F dFdy(F) | F fwidth(F)`.trim().split(/\s*[|\n]\s*/).map(text => text.match(/^\w+ (\w+)\((.*)\)$/).slice(1)).map(([name, list]) => [name, list.split(', ')]);

// These exist only in other versions of the language, so GLSL ES 3.00 must not have them.
const unknown = ['texture2D', 'texture2DProj', 'textureCube', 'texture2DLod', 'texture2DLodEXT', 'texture3D', 'shadow2D', 'ftransform', 'noise1', 'fma', 'ldexp', 'frexp', 'bitCount', 'findLSB',
  'bitfieldExtract', 'packUnorm4x8', 'textureGather', 'textureQueryLod', 'textureQueryLevels', 'dFdxFine', 'dFdxCoarse', 'interpolateAtCentroid', 'imageLoad', 'barrier', 'memoryBarrier', 'EmitVertex'];
const functions = isEs300 ? [] : ['radians', 'degrees', 'sin', 'cos', 'tan', 'asin', 'acos', 'atan', 'pow', 'exp', 'log', 'exp2', 'log2', 'sqrt', 'inversesqrt',
  'abs', 'sign', 'floor', 'ceil', 'fract', 'mod', 'min', 'max', 'clamp', 'mix', 'step', 'smoothstep',
  'length', 'distance', 'dot', 'cross', 'normalize', 'faceforward', 'reflect', 'refract', 'matrixCompMult',
  'lessThan', 'lessThanEqual', 'greaterThan', 'greaterThanEqual', 'equal', 'notEqual', 'any', 'all', 'not',
  'texture2D', 'texture2DProj', 'textureCube', 'texture2DLod', 'texture2DProjLod', 'textureCubeLod', 'dFdx', 'dFdy', 'fwidth',
  'texture2DLodEXT', 'texture2DProjLodEXT', 'textureCubeLodEXT', 'texture2DGradEXT', 'texture2DProjGradEXT', 'textureCubeGradEXT',
  // These exist only in other versions of the language.
  'round', 'trunc', 'isnan', 'modf', 'sinh', 'transpose', 'inverse', 'outerProduct', 'texture', 'textureLod', 'texelFetch', 'shadow2D', 'ftransform', 'noise1'];

const plain = [...numbers, 'Plain', 'WithArray'];
const globals = samplers.map(type => `uniform ${isEs300 ? 'highp ' : ''}${type} x_${type}, y_${type}; `).join('')
  + 'struct Plain { float a; }; struct WithArray { float a[2]; }; void nothing() { }\n'
  + `void main() { ${plain.map(type => `${type} x_${type}, y_${type};`).join(' ')} float x_array[2], y_array[2];\n`;
const frames = isEs300 ? {
  vertex: { extensions: [], before: '#version 300 es\n' + globals, after: '\ngl_Position = vec4(0.0); }' },
  fragment: { extensions: [], before: '#version 300 es\nprecision mediump float; out vec4 color; ' + globals, after: '\ncolor = vec4(0.0); }' },
} : {
  vertex: { extensions: [], before: globals, after: '\ngl_Position = vec4(0.0); }' },
  fragment: {
    extensions: ['OES_standard_derivatives', 'EXT_shader_texture_lod'],
    before: '#extension GL_OES_standard_derivatives : enable\n#extension GL_EXT_shader_texture_lod : enable\nprecision mediump float; ' + globals,
    after: '\ngl_FragColor = vec4(0.0); }',
  },
};

const operand = (type, side) => type === 'void' ? 'nothing()' : `${side}_${type}`;
const call = (name, list) => `${name}(${list.map((type, i) => isOffset(name, i) && /^ivec/.test(type) ? `${type}(1)` : operand(type, 'x')).join(', ')})`;
/** An offset has to be constant. It is the last argument, except for the two functions that can have a bias after it. */
const isOffset = (name, i) => /Offset$/.test(name) && i === (/^texture(Proj)?Offset$/.test(name) ? 2 : /Grad/.test(name) ? 4 : 3);
const combinations = (list, length) => length === 0 ? [[]] : combinations(list, length - 1).flatMap(start => list.map(type => [...start, type]));

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const page = await browser.newPage();

/** For each line, whether Chromium has no error on it. */
async function allowed(stage, lines) {
  const { extensions, before, after } = frames[stage];
  const answers = [];
  for (let at = 0; at < lines.length; at += 1000) {
    answers.push(...await page.evaluate(({ stage, extensions, before, after, part }) => {
      const contexts = globalThis.contexts ??= new Map();
      if (!contexts.has(stage)) {
        const gl = document.createElement('canvas').getContext(before.startsWith('#version 300') ? 'webgl2' : 'webgl');
        for (const name of extensions) if (!gl.getExtension(name)) throw new Error(`This Chromium does not have ${name}.`);
        contexts.set(stage, gl);
      }
      const gl = contexts.get(stage);
      const shader = gl.createShader(stage === 'vertex' ? gl.VERTEX_SHADER : gl.FRAGMENT_SHADER);
      gl.shaderSource(shader, before + part.join('\n') + after);
      gl.compileShader(shader);
      const log = gl.getShaderInfoLog(shader) ?? '';
      const first = before.split('\n').length;
      const good = part.map(() => true);
      for (const [, line, message] of log.matchAll(/^ERROR: 0:(\d+): (.*)/gm)) {
        if (/syntax error/.test(message) || good[line - first] === undefined) throw new Error(`Unexpected: ${message}`);
        good[line - first] = false;
      }
      if (gl.getShaderParameter(shader, gl.COMPILE_STATUS) !== good.every(x => x)) throw new Error(`The lines do not explain the verdict: ${log.slice(0, 500)}`);
      gl.deleteShader(shader);
      return good;
    }, { stage, extensions, before, after, part: lines.slice(at, at + 1000) }));
  }
  return answers;
}

/** The expressions that are allowed, each with the type of its value. */
async function typed(stage, expressions) {
  const good = await allowed(stage, expressions.map(([, text]) => text + ';'));
  const kept = expressions.filter((_, i) => good[i]);
  const fits = await allowed(stage, kept.flatMap(([, text]) => plain.map(type => `{ ${type} r = (${text}); }`)));
  return kept.map(([name], i) => {
    const found = plain.filter((_, k) => fits[i * plain.length + k]);
    // A structure with an array cannot be given to a variable, so no type fits there.
    if (found.length > 1) throw new Error(`${name} has more than one type.`);
    return `${name} = ${found[0] ?? '?'}`;
  });
}

/** What constant expressions come to, as 32 bits each. */
async function values(type, expressions) {
  const vector = { int: 'ivec4', uint: 'uvec4', float: 'vec4' }[type];
  const results = [];
  for (let at = 0; at < expressions.length; at += 800) {
    const part = expressions.slice(at, at + 800);
    while (part.length % 4) part.push('v.x');
    const lines = [];
    for (let i = 0; i < part.length; i += 4) for (let k = 0; k < 4; k++) lines.push(`v = ${vector}(${part[i + k]});`);
    const code = await page.evaluate(source => {
      const gl = globalThis.plainContext ??= document.createElement('canvas').getContext(source.startsWith('#version 300') ? 'webgl2' : 'webgl');
      const shader = gl.createShader(gl.FRAGMENT_SHADER);
      gl.shaderSource(shader, source);
      gl.compileShader(shader);
      if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(shader));
      return gl.getExtension('WEBGL_debug_shaders').getTranslatedShaderSource(shader);
    }, isEs300
      ? `#version 300 es\nprecision highp float; precision highp int; out vec4 color;\nvoid main() { ${vector} v;\n${lines.join('\n')}\ncolor = vec4(v); }`
      : `precision highp float; precision highp int;\nvoid main() { ${vector} v;\n${lines.join('\n')}\ngl_FragColor = vec4(v); }`);
    const words = code.match(/0x[0-9A-F]{8}/g).map(Number);
    if (words[0] !== 0x07230203) throw new Error('This Chromium does not make SPIR-V code. Run it with SwiftShader or another Vulkan driver.');
    const constants = new Map();
    const stored = [];
    for (let i = 5; i < words.length && words[i] >>> 16; i += words[i] >>> 16) {
      const rest = words.slice(i + 1, i + (words[i] >>> 16));
      switch (words[i] & 0xffff) {
        case 43: constants.set(rest[1], rest[2]); break; // OpConstant: type, result, value
        case 44: constants.set(rest[1], constants.get(rest[2])); break; // OpConstantComposite, whose parts are all the same here
        case 46: constants.set(rest[1], 0); break; // OpConstantNull
        case 62: stored.push(constants.get(rest[1]) ?? null); break; // OpStore: where, what
      }
    }
    // The first store clears the colour and the last one sets it.
    const found = stored.slice(-lines.length - 1, -1);
    if (found.length !== lines.length) throw new Error('The code does not store every value.');
    results.push(...found.slice(0, Math.min(800, expressions.length - at)));
  }
  expressions.forEach((text, i) => { if (results[i] === null) throw new Error(`${text} is not constant in Chromium.`); });
  return Object.fromEntries(expressions.map((text, i) => [text, type === 'int' ? results[i] | 0 : type === 'uint' ? results[i] : results[i].toString(16).padStart(8, '0')]));
}

function wholeNumbers() {
  const some = ['0', '1', '-1', '2', '7', '-7', '65536', '46341', '2147483647', '(-2147483647-1)'];
  const all = some.flatMap(a => some.flatMap(b => ['+', '-', '*', '/', ...isEs300 ? ['%', '&', '|', '^'] : []].map(sign => `${a} ${sign} ${b}`)));
  const floats = ['0.0', '0.99999999', '2.9', '-2.9', '-0.5', '2147483520.0', '2147483647.0', '-2147483648.0', '1e10', '-1e10', '1.0/0.0', '-1.0/0.0', '0.0/0.0'];
  all.push(...floats.map(x => `int(${x})`), ...floats.map(x => `int(bool(${x}))`));
  for (const sign of ['<', '>', '<=', '>=', '==', '!=']) {
    for (const [a, b] of [['1', '2'], ['2', '2'], ['-1', '1'], ['0.0', '-0.0'], ['1.5', '0.5'], ['0.0/0.0', '0.0/0.0']]) all.push(`int(${a} ${sign} ${b})`);
  }
  for (const sign of ['&&', '||', '^^']) for (const a of ['true', 'false']) for (const b of ['true', 'false']) all.push(`int(${a} ${sign} ${b})`);
  for (const name of ['lessThan', 'lessThanEqual', 'greaterThan', 'greaterThanEqual', 'equal', 'notEqual']) {
    for (const vector of ['vec2(1.0, 2.0), vec2(2.0, 1.0)', 'ivec2(3, -3), ivec2(3, 3)']) for (const i of [0, 1]) all.push(`int(${name}(${vector})[${i}])`);
  }
  if (isEs300) {
    for (const a of some) for (const b of ['0', '1', '5', '31', '32', '40', '-1', '3u', '33u']) all.push(`${a} << ${b}`, `${a} >> ${b}`);
    all.push(...some.map(a => `~${a}`), ...some.flatMap(a => [`abs(${a})`, `sign(${a})`]), ...floats.map(x => `floatBitsToInt(${x})`), ...floats.flatMap(x => [`int(isnan(${x}))`, `int(isinf(${x}))`]));
    for (const a of ['0', '1', '5', '-3']) for (const b of ['0', '1', '-2']) for (const c of ['0', '3', '-1']) all.push(`clamp(${a}, ${b}, ${c})`);
    for (const a of some) all.push(`min(${a}, 2)`, `max(${a}, 2)`);
    all.push('int(4294967295u)', 'int(3000000000u)', 'int(7u)', 'int[](1, 2, 3)[1]', 'int[](1, 2, 3).length()', 'int[2](4, 5)[1u]', 'ivec2[](ivec2(1, 2), ivec2(3, 4))[1].y', 'max(ivec2(1, 5), ivec2(2, 3)).y', 'max(ivec2(1, 5), 3).x',
      'clamp(ivec2(1, 9), 2, 5).y', 'clamp(ivec2(1, 9), ivec2(2), ivec2(5)).x', '(ivec2(7, 9) % 4).y', '(7 % ivec2(4, 5)).y', '(ivec2(1, 2) << 3u).y', '(ivec2(1, 2) << uvec2(3, 4)).y', '(ivec2(-16, 32) >> ivec2(2, 3)).x',
      '(ivec2(7, 9) & 3).y', '(3 | ivec2(4, 8)).y', '(ivec2(7, 9) ^ ivec2(1, 2)).y', '(~ivec2(1, 2)).y', '(-ivec2(1, 2)).y', 'int(float[](1.0, 2.0) == float[](1.0, 2.0))', 'int(float[](1.0, 2.0) == float[](1.0, 3.0))',
      'int(mat2x3(1.0) == mat2x3(1.0))', 'int(uvec2(1u, 2u) == uvec2(1u, 2u))', 'int(lessThan(uvec2(1u, 4294967295u), uvec2(2u, 1u)).y)', 'int(1u < 4294967295u)', 'int(equal(uvec2(1u, 2u), uvec2(1u, 3u)).x)', 'ivec2(4294967295u, 1).x', 'ivec3(uvec2(1u, 2u), 3).y');
  } else {
    all.push('4294967296', '99999999999', '0x1ffffffff', '(1, 2)', 'gl_MaxVaryingVectors');
  }

  all.push('2147483648', '4294967295', '0xffffffff', '-2147483648', '017', '0x1F', '00', '-(-2147483647-1)', '+3',
    'true ? 5 : 6', 'false ? 5 : 6', 'int(true)', 'int(!true)', 'ivec2(3, 4).y', 'ivec3(1, 2, 3)[2]', 'ivec3(1, 2, 3).zx.x', '(ivec2(1, 2) * 3).y', '(3 - ivec2(1, 2)).y', 'ivec3(1, vec2(2.7, true)).y',
    'int(vec2(1.0) == vec2(1.0))', 'int(mat2(1.0) == mat2(1.0, 0.0, 0.0, 1.0))', 'int(mat2(1.0) != mat2(2.0))', 'int(any(bvec2(true, false)))', 'int(all(bvec2(true, false)))', 'int(not(bvec2(true, false)).y)',
    'int(any(equal(bvec2(true, false), bvec2(false, true))))', 'int(notEqual(bvec2(true, false), bvec2(false, false)).x)', 'gl_MaxVertexAttribs', 'gl_MaxVertexUniformVectors',
    'gl_MaxVertexTextureImageUnits', 'gl_MaxCombinedTextureImageUnits', 'gl_MaxTextureImageUnits', 'gl_MaxFragmentUniformVectors', 'gl_MaxDrawBuffers',
    ...isEs300 ? ['gl_MaxVertexOutputVectors', 'gl_MaxFragmentInputVectors', 'gl_MinProgramTexelOffset', 'gl_MaxProgramTexelOffset'] : []);
  return all;
}

/** Numbers without a sign, which GLSL ES 1.00 does not have. */
function naturalNumbers() {
  const some = ['0u', '1u', '2u', '7u', '46341u', '65536u', '2147483648u', '4294967295u'];
  const all = some.flatMap(a => some.flatMap(b => ['+', '-', '*', '/', '%', '&', '|', '^'].map(sign => `${a} ${sign} ${b}`)));
  for (const a of some) for (const b of ['0u', '1', '5u', '31u', '32u', '40', '-1']) all.push(`${a} << ${b}`, `${a} >> ${b}`);
  all.push(...some.flatMap(a => [`-${a}`, `~${a}`, `min(${a}, 7u)`, `max(${a}, 7u)`, `clamp(${a}, 2u, 65536u)`]), 'clamp(5u, 7u, 3u)');
  const floats = ['0.0', '0.99999999', '2.9', '-2.9', '-0.5', '2147483647.0', '3000000000.0', '4294967040.0', '4294967295.0', '1e10', '-1e10', '1.0/0.0', '-1.0/0.0', '0.0/0.0', '1.0', '-0.0'];
  all.push(...floats.flatMap(x => [`uint(${x})`, `floatBitsToUint(${x})`]), 'uint(-1)', 'uint(5)', 'uint(true)', 'uint(-2147483647-1)', 'uvec2(-1, 1.5).x', 'uvec2(-1, 1.5).y', 'uvec3(1u, ivec2(2, -3)).z', '0xFFu', '017u', '2147483648u', '(1u + uvec2(2u, 3u)).y',
    'uint[](1u, 2u)[1]', 'max(uvec2(1u, 5u), 3u).x', '(uvec2(7u, 9u) % 4u).y', '(uvec2(1u, 2u) << 3).y');
  for (const name of ['packSnorm2x16', 'packUnorm2x16', 'packHalf2x16']) for (const x of ['0.0, 1.0', '0.5, -0.5', '-1.0, 2.0', '0.25, 0.75', '1e-5, 65504.0', '1e6, 0.1']) all.push(`${name}(vec2(${x}))`);
  return all;
}

/** Every element of matrices of every size. It is easy to get one of them wrong, and Mesa has done it with mat4x2(7.0). */
function elementsOfMatrices() {
  const all = [], sizes = [2, 3, 4], pairs = sizes.flatMap(columns => sizes.filter(rows => isEs300 || rows === columns).map(rows => [columns, rows]));
  const count = (type, length, first) => `${type}(${Array.from({ length }, (_, i) => `${first + i}.0`).join(', ')})`;
  const nameOf = (columns, rows) => columns === rows ? `mat${rows}` : `mat${columns}x${rows}`, matrix = (columns, rows, first = 1) => count(nameOf(columns, rows), columns * rows, first);
  const add = (columns, rows, text) => { for (let i = 0; i < columns; i++) for (let j = 0; j < rows; j++) all.push(`${text}[${i}][${j}]`); };
  for (const [columns, rows] of pairs) {
    const own = matrix(columns, rows);
    for (const text of [`${nameOf(columns, rows)}(7.0)`, `(${own} + 1.0)`, `(${own} / ${matrix(columns, rows, 3)})`, `(-${own})`, `matrixCompMult(${own}, ${matrix(columns, rows, 3)})`]) add(columns, rows, text);
    for (const [otherColumns, otherRows] of pairs) {
      add(columns, rows, `${nameOf(columns, rows)}(${matrix(otherColumns, otherRows)})`);
      if (otherColumns === columns) add(columns, rows, `(${matrix(otherRows, rows)} * ${matrix(columns, otherRows, 3)})`);
    }
    for (let j = 0; j < rows; j++) all.push(`(${own} * ${count(`vec${columns}`, columns, 2)})[${j}]`);
    for (let i = 0; i < columns; i++) all.push(`(${count(`vec${rows}`, rows, 2)} * ${own})[${i}]`);
    if (!isEs300) continue;
    add(rows, columns, `transpose(${own})`);
    add(columns, rows, `outerProduct(${count(`vec${rows}`, rows, 1)}, ${count(`vec${columns}`, columns, 5)})`);
  }
  return [...new Set(all)];
}

function floatingPointNumbers() {
  const some = ['0.0', '1.0', '-1.0', '0.5', '-2.5', '3.7', '100.0', '0.001'];
  const all = ['radians', 'degrees', 'sin', 'cos', 'tan', 'asin', 'acos', 'atan', 'exp', 'log', 'exp2', 'log2', 'sqrt', 'inversesqrt', 'abs', 'sign', 'floor', 'ceil', 'fract', 'length', 'normalize']
    .flatMap(name => some.map(x => `${name}(${x})`));
  if (isEs300) {
    all.push(...['sinh', 'cosh', 'tanh', 'asinh', 'acosh', 'atanh', 'trunc', 'round', 'roundEven', 'dFdx'].flatMap(name => [...some, '1.5', '2.5', '-0.5', '-1.5', '0.2'].map(x => `${name}(${x})`)));
    all.push('mix(1.0, 2.0, true)', 'mix(1.0, 2.0, false)', 'mix(vec2(1.0, 2.0), vec2(3.0, 4.0), bvec2(true, false)).y', 'intBitsToFloat(1065353216)', 'intBitsToFloat(-1082130432)', 'uintBitsToFloat(1073741824u)', 'float(4294967295u)', 'float(3000000000u)', 'vec2(7u, 1).x',
      ...['unpackSnorm2x16', 'unpackUnorm2x16', 'unpackHalf2x16'].flatMap(name => ['0u', '4294967295u', '2147516415u', '1006649344u', '65535u'].flatMap(x => [`${name}(${x}).x`, `${name}(${x}).y`])),
      'determinant(mat2(1.0, 2.0, 3.0, 5.0))', 'determinant(mat3(2.0, 1.0, 0.0, 1.0, 3.0, 1.0, 0.0, 1.0, 4.0))', 'determinant(mat4(2.0, 1.0, 0.0, 0.0, 1.0, 3.0, 1.0, 0.0, 0.0, 1.0, 4.0, 1.0, 0.0, 0.0, 1.0, 5.0))',
      'inverse(mat2(1.0, 2.0, 3.0, 5.0))[0][1]', 'inverse(mat2(1.0, 2.0, 3.0, 5.0))[1][0]', 'inverse(mat3(2.0, 1.0, 0.0, 1.0, 3.0, 1.0, 0.0, 1.0, 4.0))[2][0]', 'inverse(mat3(2.0, 1.0, 5.0, 1.0, 3.0, 1.0, 0.0, 1.0, 4.0))[0][2]',
      'inverse(mat4(2.0, 1.0, 0.0, 0.0, 1.0, 3.0, 1.0, 0.0, 7.0, 1.0, 4.0, 1.0, 0.0, 0.0, 1.0, 5.0))[3][1]', 'inverse(mat4(2.0, 1.0, 0.0, 0.0, 1.0, 3.0, 1.0, 0.0, 7.0, 1.0, 4.0, 1.0, 0.0, 0.0, 1.0, 5.0))[0][2]', 'inverse(mat2(1.0, 2.0, 2.0, 4.0))[0][0]',
      'transpose(mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0))[2][0]', 'transpose(mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0))[0][1]', 'outerProduct(vec2(1.0, 2.0), vec3(3.0, 4.0, 5.0))[2][1]', 'outerProduct(vec3(1.0, 2.0, 7.0), vec2(3.0, 4.0))[1][2]',
      '(mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0) * mat3x2(1.0, 2.0, 3.0, 4.0, 5.0, 6.0))[2][1]', '(mat3x2(1.0, 2.0, 3.0, 4.0, 5.0, 6.0) * vec3(1.0, 2.0, 3.0)).y', '(vec2(1.0, 2.0) * mat3x2(1.0, 2.0, 3.0, 4.0, 5.0, 6.0)).z',
      'mat2x3(7.0)[1][1]', 'mat2x3(7.0)[1][2]', 'mat4x3(mat2x4(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0))[1][2]', 'mat4x3(mat2x4(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0))[2][2]', 'mat3x2(vec3(1.0, 2.0, 3.0), vec3(4.0, 5.0, 6.0))[1][1]',
      'matrixCompMult(mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0), mat2x3(2.0))[1][1]', 'float[](1.0, 2.5)[1]', 'vec2[](vec2(1.0, 2.0), vec2(3.0, 4.0))[1].x', '1.5f', '(vec3(1.0, 2.0, 3.0) * 2.0).z', 'min(vec2(1.0, 5.0), 3.0).y');
  }

  const few = ['0.0', '1.0', '-2.5', '3.7', '0.25'];
  for (const name of ['atan', 'pow', 'mod', 'min', 'max', 'step', 'distance', 'dot', 'reflect']) for (const a of few) for (const b of few) all.push(`${name}(${a}, ${b})`);
  for (const name of ['clamp', 'mix', 'smoothstep', 'faceforward', 'refract']) for (const a of ['0.0', '1.0', '-0.5']) for (const b of ['0.0', '1.0', '-0.5']) for (const c of ['0.25', '0.0', '2.0']) all.push(`${name}(${a}, ${b}, ${c})`);
  for (const sign of ['+', '-', '*', '/']) for (const a of [...few, '1e38']) for (const b of [...few, '1e-38']) all.push(`${a} ${sign} ${b}`);
  all.push('1e39', '-1e39', '1e-46', '1e-40', '3.4028234e38', '3.4028236e38', '16777216.0 + 1.0', '0.1 + 0.2', '1.', '.5', '1.e2', '5e-1', '1E+2', 'float(3)', 'float(-3)', 'float(true)', 'float(false)', 'float(16777217)', 'float(2147483647)', 'float(4294967295)',
    'min(1.0, 0.0/0.0)', 'max(1.0, 0.0/0.0)', 'max(0.0/0.0, 1.0)', 'atan(0.0, -1.0)', 'pow(-1.0, 2.0)', '-(1.0)', ...isEs300 ? [] : ['(1.0, 2.0)'], 'true ? 1.0 : 2.0',
    'vec4(1.0, 2.0, 3.0, 4.0).w', 'vec4(1.0, 2.0, 3.0, 4.0).bgr.x', 'vec4(1.0, vec2(2.0, 3.0), 4)[2]', 'vec2(vec4(1.0, 2.0, 3.0, 4.0)).y', 'vec4(mat2(1.0, 2.0, 3.0, 4.0)).w', 'float(vec3(5.0, 6.0, 7.0))',
    'mat2(7.0)[0][1]', 'mat2(7.0)[1][1]', 'mat3(mat2(1.0, 2.0, 3.0, 4.0))[1][0]', 'mat3(mat2(1.0, 2.0, 3.0, 4.0))[2][2]', 'mat3(mat2(1.0, 2.0, 3.0, 4.0))[2][1]', 'mat2(mat3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0))[1][1]',
    '(mat2(1.0, 2.0, 3.0, 4.0) * vec2(5.0, 6.0)).x', '(mat2(1.0, 2.0, 3.0, 4.0) * vec2(5.0, 6.0)).y', '(vec2(5.0, 6.0) * mat2(1.0, 2.0, 3.0, 4.0)).x', '(vec2(5.0, 6.0) * mat2(1.0, 2.0, 3.0, 4.0)).y',
    '(mat2(1.0, 2.0, 3.0, 4.0) * mat2(5.0, 6.0, 7.0, 8.0))[0][1]', '(mat2(1.0, 2.0, 3.0, 4.0) * mat2(5.0, 6.0, 7.0, 8.0))[1][0]', '(mat2(1.0) + 1.0)[0][1]', '(1.0 - mat2(1.0))[0][1]', '(mat2(8.0) / mat2(2.0, 1.0, 1.0, 4.0))[1][1]',
    'matrixCompMult(mat2(1.0, 2.0, 3.0, 4.0), mat2(5.0, 6.0, 7.0, 8.0))[1][0]', '(vec2(1.0, 2.0) * vec2(3.0, 4.0)).y', '(2.0 * vec2(3.0, 4.0)).y', '(vec2(3.0, 4.0) / 2.0).y', '(-vec2(3.0, 4.0)).y',
    'length(vec2(3.0, 4.0))', 'distance(vec2(1.0), vec2(4.0, 5.0))', 'dot(vec3(1.0, 2.0, 3.0), vec3(4.0, 5.0, 6.0))', 'cross(vec3(1.0, 2.0, 3.0), vec3(4.0, 5.0, 6.0)).x', 'cross(vec3(1.0, 2.0, 3.0), vec3(4.0, 5.0, 7.0)).y', 'cross(vec3(1.0, 2.0, 3.0), vec3(4.0, 5.0, 7.0)).z',
    'normalize(vec2(3.0, 4.0)).x', 'normalize(vec2(0.0)).x', 'reflect(vec2(1.0, -1.0), vec2(0.0, 1.0)).y', 'refract(vec2(0.6, -0.8), vec2(0.0, 1.0), 0.5).x', 'refract(vec2(0.6, -0.8), vec2(0.0, 1.0), 0.5).y', 'faceforward(vec2(1.0), vec2(1.0), vec2(-1.0)).x',
    'mod(vec2(5.0, -5.0), 3.0).y', 'clamp(vec2(5.0, -5.0), -1.0, 3.0).x', 'mix(vec2(1.0, 2.0), vec2(3.0, 4.0), 0.5).y', 'mix(vec2(1.0, 2.0), vec2(3.0, 4.0), vec2(0.0, 1.0)).y', 'step(1.0, vec2(0.5, 1.5)).y', 'smoothstep(0.0, 1.0, vec2(0.25, 0.5)).x', 'max(vec2(1.0, 5.0), 3.0).x');
  return all;
}

const operatorTable = await typed('fragment', operators.flatMap(sign => types.flatMap(a => types.map(b => [`${a} ${sign} ${b}`, `${operand(a, 'x')} ${sign} ${operand(b, 'y')}`]))));
const makers = constructors.flatMap(name => [0, 1, 2].flatMap(length => combinations(types, length)).concat(combinations(fewTypes, 3)).map(list => [name, list]));
const made = await allowed('fragment', makers.map(([name, list]) => call(name, list) + ';'));
const constructorTable = makers.filter((_, i) => made[i]).map(([name, list]) => `${name}(${list.join(', ')})`);
const functionTable = {};

/** For GLSL ES 3.00: everything on the list, and everything that is different from something allowed in one argument. */
async function listedCalls(stage) {
  const kinds = { F: ['float', 'vec2', 'vec3', 'vec4'], I: ['int', 'ivec2', 'ivec3', 'ivec4'], U: ['uint', 'uvec2', 'uvec3', 'uvec4'], B: ['bool', 'bvec2', 'bvec3', 'bvec4'], M: numbers.filter(type => /^mat/.test(type)) };
  const asked = new Set(), good = new Map();
  let next = [];
  const add = (name, list) => { const text = `${name}(${list.join(', ')})`; if (!asked.has(text)) { asked.add(text); next.push([name, list]); } };
  for (const [name, list] of listed) {
    for (const size of [0, 1, 2, 3]) for (const g of ['', 'i', 'u']) add(name, list.map(type => kinds[type]?.[size] ?? type.replace(/^g/, g)));
    for (const matrix of kinds.M) if (list.includes('M')) add(name, list.map(type => type === 'M' ? matrix : type));
    for (const a of kinds.F) for (const b of kinds.F) if (name === 'outerProduct') add(name, [a, b]);
  }
  for (const name of unknown) for (const list of [[], ['float'], ['sampler2D', 'vec2'], ['int'], ['vec2', 'vec2', 'vec2']]) add(name, list);
  while (next.length) {
    const part = next, answers = await allowed(stage, part.map(([name, list]) => call(name, list) + ';'));
    next = [];
    part.forEach(([name, list], i) => {
      if (!answers[i]) return;
      good.set(`${name}(${list.join(', ')})`, [name, list]);
      add(name, list.slice(0, -1));
      for (const type of types) { add(name, [...list, type]); list.forEach((_, k) => add(name, list.with(k, type))); }
    });
  }
  console.log(`${stage}: ${good.size} of ${asked.size} calls are allowed.`);
  return typed(stage, [...good].sort(([a], [b]) => a < b ? -1 : 1).map(([text, [name, list]]) => [text, call(name, list)]));
}

for (const stage of ['vertex', 'fragment']) {
  if (isEs300) {
    functionTable[stage] = await listedCalls(stage);
    continue;
  }

  const calls = functions.flatMap(name => [0, 1, 2].flatMap(length => combinations(types, length)).concat(combinations(fewTypes, 3), name.endsWith('GradEXT') ? combinations(fewTypes, 4) : []).map(list => [name, list]));
  functionTable[stage] = await typed(stage, calls.map(([name, list]) => [`${name}(${list.join(', ')})`, call(name, list)]));
  console.log(`${stage}: ${functionTable[stage].length} of ${calls.length} calls are allowed.`);
}
console.log(`${operatorTable.length} pairs for operators, ${constructorTable.length} of ${makers.length} constructors.`);
const constants = { int: await values('int', wholeNumbers()), float: await values('float', [...floatingPointNumbers(), ...elementsOfMatrices()]), uint: isEs300 ? await values('uint', naturalNumbers()) : {} };
console.log(`${Object.keys(constants.int).length + Object.keys(constants.uint).length} whole and ${Object.keys(constants.float).length} floating point numbers.`);
const chromiumVersion = browser.version();
await browser.close();

const list = items => `[\n${items.map(item => JSON.stringify(item)).join(',\n')}\n]`;
const map = items => `{\n${Object.entries(items).map(([name, value]) => `${JSON.stringify(name)}: ${JSON.stringify(value)}`).join(',\n')}\n}`;
writeFileSync(file, `{
"chromium": ${JSON.stringify(chromiumVersion)},
"types": ${JSON.stringify(types)},
"fewTypes": ${JSON.stringify(fewTypes)},
"frames": ${map(frames)},
"operatorNames": ${JSON.stringify(operators)},
"operators": ${list(operatorTable)},
"constructorNames": ${JSON.stringify(constructors)},
"constructors": ${list(constructorTable)},
"functionNames": ${JSON.stringify(isEs300 ? unknown : functions)},
"vertexFunctions": ${list(functionTable.vertex)},
"fragmentFunctions": ${list(functionTable.fragment)},
"wholeNumbers": ${map(constants.int)},${isEs300 ? `
"naturalNumbers": ${map(constants.uint)},` : ''}
"floatingPointNumbers": ${map(constants.float)}
}
`);
