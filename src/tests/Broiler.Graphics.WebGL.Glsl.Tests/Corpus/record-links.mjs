// Asks Chromium about the pairs of shaders in links.json and writes its answers next to them.
//
//   node record-links.mjs links.json
//
// Each entry is written by hand and has a name, a vertex shader and a fragment shader. This tool fills in
// whether they could be linked, the message, and the attributes and uniforms that Chromium then reports. "places" says
// where the attributes are, if there are any.
// To add a pair, add an entry and run it again. "different" says why the front end decides against Chromium
// on purpose.
//
// "bound" has places for attributes that the page asks for before it links.
//
// With "webgl": 2, the context is one of WebGL 2, and there can also be "feedback", which is "interleaved" or "separate"
// and then the names of what transform feedback is to keep. "outputs" has names of what a fragment shader gives to buffers,
// and gets the places that Chromium says they have. The answer then has the blocks of uniforms as well, with
// their sizes, and where each uniform stands in them: the offset, and the strides of arrays and matrices.

import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';

const file = process.argv[2];
if (!file) {
  console.error('usage: node record-links.mjs links.json');
  process.exit(2);
}
const { pairs } = JSON.parse(readFileSync(file, 'utf8'));
const names = new Set(pairs.map(pair => pair.name));
if (names.size !== pairs.length) throw new Error('Two pairs have the same name.');

function ask(pairs) {
  const types = { 0x1406: 'float', 0x8B50: 'vec2', 0x8B51: 'vec3', 0x8B52: 'vec4', 0x1404: 'int', 0x8B53: 'ivec2', 0x8B54: 'ivec3', 0x8B55: 'ivec4',
    0x8B56: 'bool', 0x8B57: 'bvec2', 0x8B58: 'bvec3', 0x8B59: 'bvec4', 0x8B5A: 'mat2', 0x8B5B: 'mat3', 0x8B5C: 'mat4', 0x8B5E: 'sampler2D', 0x8B60: 'samplerCube',
    0x1405: 'uint', 0x8DC6: 'uvec2', 0x8DC7: 'uvec3', 0x8DC8: 'uvec4', 0x8B65: 'mat2x3', 0x8B66: 'mat2x4', 0x8B67: 'mat3x2', 0x8B68: 'mat3x4', 0x8B69: 'mat4x2', 0x8B6A: 'mat4x3',
    0x8B5F: 'sampler3D', 0x8B62: 'sampler2DShadow', 0x8DC1: 'sampler2DArray', 0x8DC4: 'sampler2DArrayShadow', 0x8DC5: 'samplerCubeShadow', 0x8DCA: 'isampler2D', 0x8DCB: 'isampler3D',
    0x8DCC: 'isamplerCube', 0x8DCF: 'isampler2DArray', 0x8DD2: 'usampler2D', 0x8DD3: 'usampler3D', 0x8DD4: 'usamplerCube', 0x8DD7: 'usampler2DArray' };
  const contexts = {};
  return pairs.map(({ name, webgl = 1, vertex, fragment, bound = {}, feedback, outputs = {} }) => {
    const gl = contexts[webgl] ??= document.createElement('canvas').getContext(webgl === 2 ? 'webgl2' : 'webgl');
    const program = gl.createProgram();
    for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
      const shader = gl.createShader(type);
      gl.shaderSource(shader, source);
      gl.compileShader(shader);
      if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(`${name}: a shader has an error of its own: ${gl.getShaderInfoLog(shader)}`);
      gl.attachShader(program, shader);
    }

    // The program is not deleted. Chromium sometimes loses the context if that happens right after linking.
    for (const [name, place] of Object.entries(bound)) gl.bindAttribLocation(program, place, name);
    if (feedback) gl.transformFeedbackVaryings(program, feedback.slice(1), feedback[0] === 'separate' ? gl.SEPARATE_ATTRIBS : gl.INTERLEAVED_ATTRIBS);
    gl.linkProgram(program);
    const linked = gl.getProgramParameter(program, gl.LINK_STATUS);
    const list = (count, get) => linked ? Array.from({ length: gl.getProgramParameter(program, count) }, (_, i) => {
      const { name, type, size } = get.call(gl, program, i);
      return `${types[type]} ${name} ${size}`;
    }) : [];
    const answer = { linked, log: gl.getProgramInfoLog(program) ?? '', attributes: list(gl.ACTIVE_ATTRIBUTES, gl.getActiveAttrib), uniforms: list(gl.ACTIVE_UNIFORMS, gl.getActiveUniform) };
    answer.places = Object.fromEntries(answer.attributes.map(text => text.split(' ')[1]).filter(name => !name.startsWith('gl_')).sort().map(name => [name, gl.getAttribLocation(program, name)]));
    if (webgl === 2 && linked) {
      answer.outputs = Object.fromEntries(Object.keys(outputs).map(name => [name, gl.getFragDataLocation(program, name)]));
      const all = answer.uniforms.map((_, i) => i);
      const [index, offset, array, matrix, isRowMajor] = all.length ? [gl.UNIFORM_BLOCK_INDEX, gl.UNIFORM_OFFSET, gl.UNIFORM_ARRAY_STRIDE, gl.UNIFORM_MATRIX_STRIDE, gl.UNIFORM_IS_ROW_MAJOR].map(ask => gl.getActiveUniforms(program, all, ask)) : [];
      const blocks = Array.from({ length: gl.getProgramParameter(program, gl.ACTIVE_UNIFORM_BLOCKS) }, (_, i) => gl.getActiveUniformBlockName(program, i));
      for (const i of all) if (index[i] >= 0) answer.uniforms[i] += ` in ${blocks[index[i]]} at ${offset[i]} ${array[i]} ${matrix[i]}${isRowMajor[i] ? ' row_major' : ''}`;
      answer.blocks = blocks.map((name, i) => `${name} ${gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_DATA_SIZE)}${gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER) ? ' vertex' : ''}${
        gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_REFERENCED_BY_FRAGMENT_SHADER) ? ' fragment' : ''}`).sort();
      answer.kept = list(gl.TRANSFORM_FEEDBACK_VARYINGS, gl.getTransformFeedbackVarying);
    }
    answer.attributes.sort();
    answer.uniforms.sort();
    if (gl.isContextLost()) throw new Error(`${name}: Chromium has lost the context.`);
    return answer;
  });
}

const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const page = await browser.newPage();
const answers = await page.evaluate(ask, pairs);
const answered = pairs.map(({ name, webgl, vertex, fragment, bound, feedback, different }, i) => {
  const { linked, log, attributes, uniforms, places, blocks = [], kept = [], outputs = {} } = answers[i];
  return {
    name, ...webgl ? { webgl } : {}, vertex, fragment, ...bound ? { bound } : {}, ...feedback ? { feedback } : {}, linked, ...log.trim() ? { log: log.replaceAll('\0', '').trimEnd() } : {},
    ...linked ? { attributes, uniforms, ...Object.keys(places).length ? { places } : {}, ...Object.keys(outputs).length ? { outputs } : {}, ...blocks.length ? { blocks } : {}, ...kept.length ? { kept } : {} } : {}, ...different ? { different } : {},
  };
});
const chromiumVersion = browser.version();
await browser.close();

writeFileSync(file, `{\n"chromium": ${JSON.stringify(chromiumVersion)},\n"pairs": [\n${answered.map(pair => JSON.stringify(pair)).join(',\n')}\n]\n}\n`);
console.log(`${answered.length} pairs, ${answered.filter(pair => pair.linked).length} linked.`);
