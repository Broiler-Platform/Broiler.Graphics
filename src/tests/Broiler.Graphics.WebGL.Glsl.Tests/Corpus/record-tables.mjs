// Records complete tables from Chromium: which types every operator, constructor and built-in function
// takes and gives, and what constant expressions come to.
//
//   node record-tables.mjs tables.json
//
// Chromium names the line of every error. So a shader with a thousand statements, one on each line,
// answers a thousand questions. The type of a result is found by giving it to a variable of each type.
// Values of constants are read from the SPIR-V code that Chromium makes, which WEBGL_debug_shaders shows.

import { writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const file = process.argv[2];
if (!file) {
  console.error('usage: node record-tables.mjs tables.json');
  process.exit(2);
}

// All pairs of the first list and all longer combinations of the second one are tried.
const types = ['float', 'int', 'bool', 'vec2', 'vec3', 'vec4', 'ivec2', 'ivec3', 'ivec4', 'bvec2', 'bvec3', 'bvec4', 'mat2', 'mat3', 'mat4',
  'sampler2D', 'samplerCube', 'Plain', 'WithArray', 'array', 'void'];
const fewTypes = ['float', 'int', 'bool', 'vec2', 'vec3', 'vec4', 'mat2', 'sampler2D', 'samplerCube', 'Plain'];
const operators = ['+', '-', '*', '/', '<', '>', '<=', '>=', '==', '!=', '&&', '||', '^^', '=', '+=', '-=', '*=', '/='];
const constructors = types.slice(0, 15).concat('Plain', 'WithArray');
const functions = ['radians', 'degrees', 'sin', 'cos', 'tan', 'asin', 'acos', 'atan', 'pow', 'exp', 'log', 'exp2', 'log2', 'sqrt', 'inversesqrt',
  'abs', 'sign', 'floor', 'ceil', 'fract', 'mod', 'min', 'max', 'clamp', 'mix', 'step', 'smoothstep',
  'length', 'distance', 'dot', 'cross', 'normalize', 'faceforward', 'reflect', 'refract', 'matrixCompMult',
  'lessThan', 'lessThanEqual', 'greaterThan', 'greaterThanEqual', 'equal', 'notEqual', 'any', 'all', 'not',
  'texture2D', 'texture2DProj', 'textureCube', 'texture2DLod', 'texture2DProjLod', 'textureCubeLod', 'dFdx', 'dFdy', 'fwidth',
  'texture2DLodEXT', 'texture2DProjLodEXT', 'textureCubeLodEXT', 'texture2DGradEXT', 'texture2DProjGradEXT', 'textureCubeGradEXT',
  // These exist only in other versions of the language.
  'round', 'trunc', 'isnan', 'modf', 'sinh', 'transpose', 'inverse', 'outerProduct', 'texture', 'textureLod', 'texelFetch', 'shadow2D', 'ftransform', 'noise1'];

const plain = types.slice(0, 15).concat('Plain', 'WithArray');
const globals = 'uniform sampler2D x_sampler2D, y_sampler2D; uniform samplerCube x_samplerCube, y_samplerCube; '
  + 'struct Plain { float a; }; struct WithArray { float a[2]; }; void nothing() { }\n'
  + `void main() { ${plain.map(type => `${type} x_${type}, y_${type};`).join(' ')} float x_array[2], y_array[2];\n`;
const frames = {
  vertex: { extensions: [], before: globals, after: '\ngl_Position = vec4(0.0); }' },
  fragment: {
    extensions: ['OES_standard_derivatives', 'EXT_shader_texture_lod'],
    before: '#extension GL_OES_standard_derivatives : enable\n#extension GL_EXT_shader_texture_lod : enable\nprecision mediump float; ' + globals,
    after: '\ngl_FragColor = vec4(0.0); }',
  },
};

const operand = (type, side) => type === 'void' ? 'nothing()' : `${side}_${type}`;
const call = (name, list) => `${name}(${list.map(type => operand(type, 'x')).join(', ')})`;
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
        const gl = document.createElement('canvas').getContext('webgl');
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
  const vector = type === 'int' ? 'ivec4' : 'vec4';
  const results = [];
  for (let at = 0; at < expressions.length; at += 800) {
    const part = expressions.slice(at, at + 800);
    while (part.length % 4) part.push('v.x');
    const lines = [];
    for (let i = 0; i < part.length; i += 4) for (let k = 0; k < 4; k++) lines.push(`v = ${vector}(${part[i + k]});`);
    const code = await page.evaluate(source => {
      const gl = globalThis.plainContext ??= document.createElement('canvas').getContext('webgl');
      const shader = gl.createShader(gl.FRAGMENT_SHADER);
      gl.shaderSource(shader, source);
      gl.compileShader(shader);
      if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(shader));
      return gl.getExtension('WEBGL_debug_shaders').getTranslatedShaderSource(shader);
    }, `precision highp float; precision highp int;\nvoid main() { ${vector} v;\n${lines.join('\n')}\ngl_FragColor = vec4(v); }`);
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
    // The first store clears gl_FragColor and the last one sets it.
    const found = stored.slice(-lines.length - 1, -1);
    if (found.length !== lines.length) throw new Error('The code does not store every value.');
    results.push(...found.slice(0, Math.min(800, expressions.length - at)));
  }
  expressions.forEach((text, i) => { if (results[i] === null) throw new Error(`${text} is not constant in Chromium.`); });
  return Object.fromEntries(expressions.map((text, i) => [text, type === 'int' ? results[i] | 0 : results[i].toString(16).padStart(8, '0')]));
}

function wholeNumbers() {
  const some = ['0', '1', '-1', '2', '7', '-7', '65536', '46341', '2147483647', '(-2147483647-1)'];
  const all = some.flatMap(a => some.flatMap(b => ['+', '-', '*', '/'].map(sign => `${a} ${sign} ${b}`)));
  const floats = ['0.0', '0.99999999', '2.9', '-2.9', '-0.5', '2147483520.0', '2147483647.0', '-2147483648.0', '1e10', '-1e10', '1.0/0.0', '-1.0/0.0', '0.0/0.0'];
  all.push(...floats.map(x => `int(${x})`), ...floats.map(x => `int(bool(${x}))`));
  for (const sign of ['<', '>', '<=', '>=', '==', '!=']) {
    for (const [a, b] of [['1', '2'], ['2', '2'], ['-1', '1'], ['0.0', '-0.0'], ['1.5', '0.5'], ['0.0/0.0', '0.0/0.0']]) all.push(`int(${a} ${sign} ${b})`);
  }
  for (const sign of ['&&', '||', '^^']) for (const a of ['true', 'false']) for (const b of ['true', 'false']) all.push(`int(${a} ${sign} ${b})`);
  for (const name of ['lessThan', 'lessThanEqual', 'greaterThan', 'greaterThanEqual', 'equal', 'notEqual']) {
    for (const vector of ['vec2(1.0, 2.0), vec2(2.0, 1.0)', 'ivec2(3, -3), ivec2(3, 3)']) for (const i of [0, 1]) all.push(`int(${name}(${vector})[${i}])`);
  }
  all.push('2147483648', '4294967295', '4294967296', '99999999999', '0xffffffff', '0x1ffffffff', '-2147483648', '017', '0x1F', '00', '-(-2147483647-1)', '+3', '(1, 2)',
    'true ? 5 : 6', 'false ? 5 : 6', 'int(true)', 'int(!true)', 'ivec2(3, 4).y', 'ivec3(1, 2, 3)[2]', 'ivec3(1, 2, 3).zx.x', '(ivec2(1, 2) * 3).y', '(3 - ivec2(1, 2)).y', 'ivec3(1, vec2(2.7, true)).y',
    'int(vec2(1.0) == vec2(1.0))', 'int(mat2(1.0) == mat2(1.0, 0.0, 0.0, 1.0))', 'int(mat2(1.0) != mat2(2.0))', 'int(any(bvec2(true, false)))', 'int(all(bvec2(true, false)))', 'int(not(bvec2(true, false)).y)',
    'int(any(equal(bvec2(true, false), bvec2(false, true))))', 'int(notEqual(bvec2(true, false), bvec2(false, false)).x)', 'gl_MaxVertexAttribs', 'gl_MaxVertexUniformVectors', 'gl_MaxVaryingVectors',
    'gl_MaxVertexTextureImageUnits', 'gl_MaxCombinedTextureImageUnits', 'gl_MaxTextureImageUnits', 'gl_MaxFragmentUniformVectors', 'gl_MaxDrawBuffers');
  return all;
}

function floatingPointNumbers() {
  const some = ['0.0', '1.0', '-1.0', '0.5', '-2.5', '3.7', '100.0', '0.001'];
  const all = ['radians', 'degrees', 'sin', 'cos', 'tan', 'asin', 'acos', 'atan', 'exp', 'log', 'exp2', 'log2', 'sqrt', 'inversesqrt', 'abs', 'sign', 'floor', 'ceil', 'fract', 'length', 'normalize']
    .flatMap(name => some.map(x => `${name}(${x})`));
  const few = ['0.0', '1.0', '-2.5', '3.7', '0.25'];
  for (const name of ['atan', 'pow', 'mod', 'min', 'max', 'step', 'distance', 'dot', 'reflect']) for (const a of few) for (const b of few) all.push(`${name}(${a}, ${b})`);
  for (const name of ['clamp', 'mix', 'smoothstep', 'faceforward', 'refract']) for (const a of ['0.0', '1.0', '-0.5']) for (const b of ['0.0', '1.0', '-0.5']) for (const c of ['0.25', '0.0', '2.0']) all.push(`${name}(${a}, ${b}, ${c})`);
  for (const sign of ['+', '-', '*', '/']) for (const a of [...few, '1e38']) for (const b of [...few, '1e-38']) all.push(`${a} ${sign} ${b}`);
  all.push('1e39', '-1e39', '1e-46', '1e-40', '3.4028234e38', '3.4028236e38', '16777216.0 + 1.0', '0.1 + 0.2', '1.', '.5', '1.e2', '5e-1', '1E+2', 'float(3)', 'float(-3)', 'float(true)', 'float(false)', 'float(16777217)', 'float(2147483647)', 'float(4294967295)',
    'min(1.0, 0.0/0.0)', 'max(1.0, 0.0/0.0)', 'max(0.0/0.0, 1.0)', 'atan(0.0, -1.0)', 'pow(-1.0, 2.0)', '-(1.0)', '(1.0, 2.0)', 'true ? 1.0 : 2.0',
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
for (const stage of ['vertex', 'fragment']) {
  const calls = functions.flatMap(name => [0, 1, 2].flatMap(length => combinations(types, length)).concat(combinations(fewTypes, 3), name.endsWith('GradEXT') ? combinations(fewTypes, 4) : []).map(list => [name, list]));
  functionTable[stage] = await typed(stage, calls.map(([name, list]) => [`${name}(${list.join(', ')})`, call(name, list)]));
  console.log(`${stage}: ${functionTable[stage].length} of ${calls.length} calls are allowed.`);
}
console.log(`${operatorTable.length} pairs for operators, ${constructorTable.length} of ${makers.length} constructors.`);
const constants = { int: await values('int', wholeNumbers()), float: await values('float', floatingPointNumbers()) };
console.log(`${Object.keys(constants.int).length} whole and ${Object.keys(constants.float).length} floating point numbers.`);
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
"functionNames": ${JSON.stringify(functions)},
"vertexFunctions": ${list(functionTable.vertex)},
"fragmentFunctions": ${list(functionTable.fragment)},
"wholeNumbers": ${map(constants.int)},
"floatingPointNumbers": ${map(constants.float)}
}
`);
