// Asks Chromium and the front end about the same shaders, and compares the answers. compare.mjs and
// compare-pieces.mjs use it.
//
// It needs a Node.js that finds Playwright, the test project built in the Release configuration, and Mesa for a
// third opinion about drawings.

import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

// ---- what may differ ----------------------------------------------------------------------------------------

const LOST = 'Chromium loses its context, because its driver cannot build some programs. Or it does not get to see the shader.';
const WRONG = 'Chromium makes a mistake with our text. From the page\'s it draws what Mesa does from ours.';

// What our side refuses, or what only Chromium does, on purpose. Corpus/README.md has the reasons. "ours" and "theirs"
// are for the first error of the side that refuses. Where there are two sections of the specification, the second is for
// GLSL ES 3.00.
const ALLOWED = [
  { why: 'Names may contain two underscores in a row (WebGL 1.0, 6.44; 3.8).', theirs: /two consecutive underscores/ },
  { why: 'An #extension directive counts for the whole shader, wherever it stands (WebGL 1.0, 6.35).', theirs: /./, when: it => it.theirs.log?.includes('extension directive should occur before') },
  { why: 'A vertex shader can index its uniforms with any whole number (GLSL ES 1.00, Appendix A, 5).', theirs: /Index expression can(not| only) contain/, when: it => it.ours.stage === 'Vertex' },
  { why: 'Only a constant expression is refused as a negative index (GLSL ES 1.00, 4.1.9 and 5.10).', theirs: /index expression is negative/, when: it => hasCommaInIndex(it.ours.text) },
  { why: 'Only a variable or a part of one can be written to (GLSL ES 1.00, 5.8; 5.8).', ours: /can only write to a variable or a part of one/ },
  { why: 'A swizzle that names a component twice cannot be written to (GLSL ES 1.00, 5.5 and 5.8; 5.5 and 5.8).', ours: /where a component comes twice/ },
  { why: 'Arrays and samplers cannot be part of an expression with commas (GLSL ES 1.00, 4.1.7 and 5.9; 4.1.7).', ours: /cannot be part of an expression with commas/ },
  { why: 'A sampler cannot come out of a function (GLSL ES 1.00, 4.1.7; 4.1.7).', ours: /a sampler cannot come out of a function/ },
  { why: 'void is only for empty lists and results (GLSL ES 1.00, 4.1.1; 4.1.1).', ours: /a parameter cannot be of type 'void'|there is no array of 'void'/ },
  { why: 'There can be several names after invariant (GLSL ES 1.00, 4.6.1; 4.6.1).', theirs: /',' : syntax error/, when: it => /\binvariant\s+\w+\s*,/.test(it.ours.text) },
  { why: 'No name of a shader\'s own may start with gl_ (GLSL ES 1.00, 3.8; 3.9).', ours: /'gl_(Position|PointSize)' : names that start with gl_/ },
  { why: 'It goes over a limit of the front end.', ours: /nested (too deeply|more than)|too large (for a|together)|size of an array is too large|too much work for a driver/ },
  { why: 'Commas do not make a constant expression, and a variable outside of functions needs one (GLSL ES 3.00, 4.3 and 4.3.3).', ours: /outside of functions, an initial value has to be constant/, when: it => hasComma(it.ours.text) },
  { why: 'The driver would never come back from such a loop.', ours: /this loop never ends/, when: it => /\bwhile\s*\(/.test(it.ours.text) },
  { why: 'A uniform in a block has no location (GLSL ES 3.00, 4.3.8.3).', ours: /is no layout for a block of uniforms/ },
  { why: 'Nothing goes in or out of a block of uniforms (GLSL ES 3.00, 4.3.7).', ours: /only a layout and the word uniform can stand before/, when: it => /\b(flat|smooth|centroid)\s+(in|out)\b/.test(it.ours.text) },
  { why: 'For a constant, dFdx gives the constant 0 (GLSL ES 3.00, 4.3.3).', theirs: /must be constant expressions|assigning non-constant to/, when: it => /\b(dFd[xy]|fwidth)\b/.test(it.ours.text) },
  { why: 'What a call or an assignment gives is not constant, and neither is its length (GLSL ES 3.00, 4.3.3 and 5.9).', ours: /the value of a constant has to be constant itself/, when: it => /\)\s*\.\s*length\s*\(/.test(it.ours.text) },
  { why: 'A structure can have a name that means something in a layout (GLSL ES 3.00, 4.3.8).', theirs: /'(location|std140|shared|packed|row_major|column_major)' : syntax error/ },
  { why: 'Only structures with an array in them cannot be chosen from (WebGL 2.0, 6.26).', theirs: /ternary operator is not allowed for structures/ },
  { why: 'An array that comes out of a function needs a size, also where the function is only declared (GLSL ES 3.00, 6.1).', ours: /array needs a size here/, when: it => /\w\s*\[\s*\]\s*\w+\s*\(/.test(it.ours.text) },
  { why: 'The order of the fields is part of the type, also for samplers (GLSL ES 1.00, 4.2.4).', ours: /has a field '\w+' in the vertex shader where it has '\w+' in the fragment shader/, when: it => it.ours.text.includes('sampler') },
  { why: 'Only the declaration counts for what is invariant (GLSL ES 1.00, 4.6.4).', theirs: /can only be declared invariant if and only if/ },
  { why: 'Uniforms fill the gaps that others leave (GLSL ES 1.00, Appendix A, 7; WebGL 1.0, 6.26).', theirs: /uniforms count exceeds/ },
  { why: 'gl_PointSize takes up no room for varyings (GLSL ES 1.00, Appendix A, 7).', theirs: /^Could not pack varying/, when: it => it.fitsWithoutPointSize },
  { why: 'Blocks match if their uniforms have the same layout, wherever the shader says so (GLSL ES 3.00, 4.3.7).', theirs: /^Matrix Packings of uniform block '\w+' differ/ },
  { why: 'row_major has to be the same in both shaders, also where there is no matrix (WebGL 2.0, 6.28).', ours: /is row_major in only one of the shaders/ },
  { why: 'Varyings take no more room in a structure than outside, and long arrays of any type come first (GLSL ES 3.00, 11).', theirs: /^Could not pack varying/, when: it => it.webgl === 2 },
  { why: LOST, what: 'Chromium loses the context' },
  { why: 'Chromium makes a mistake with the page\'s text. From ours it draws the same as Mesa does from both.', what: 'another colour', when: it => it.mesa && it.mesa[0] === it.mesa[1] && it.theirs.ours.colours === it.mesa[0] },
  { why: WRONG, what: 'another colour', when: it => it.mesa?.[1] === it.theirs.page.colours },
  { why: 'Both drivers make mistakes with the page\'s text, each another one. From ours they draw the same.', what: 'another colour', when: it => it.mesa?.[1] === it.theirs.ours.colours && disagreeAboutPage(it) },
];

// Whether Mesa and Chromium draw different things from the page's text, wherever Chromium draws something else from ours.
function disagreeAboutPage(it) {
  const [chromium, mesa, ours] = [it.theirs.page.colours, it.mesa[0], it.theirs.ours.colours].map(colours => colours.split(' '));
  return /^\d/.test(mesa[0]) && chromium.every((colour, i) => colour === ours[i] || colour !== mesa[i]);
}

// The commas between the arguments of a function are no operators, so this takes out all calls, from the inside.
function withoutCalls(text) {
  for (let before; before !== text;) {
    before = text;
    text = text.replace(/\w\s*\([^()]*\)/g, 'x');
  }
  return text;
}

// Whether an index has a comma in it that is an operator, as in list[(i, -1)]. An expression with one is not constant. An
// index can have others in it, so this goes from the inside to the outside.
function hasCommaInIndex(text) {
  for (let before; before !== text;) {
    before = text;
    if ([...text.matchAll(/\[([^[\]]*)\]/g)].some(([, index]) => withoutCalls(index).includes(','))) return true;
    text = text.replace(/\[[^[\]]*\]/g, '');
  }
  return false;
}

const hasComma = text => /\([^()]*,/.test(withoutCalls(text));

// When it links, Chromium also mentions how varyings differ that nothing reads, as in "Types of varying 'a' differ
// between VERTEX and FRAGMENT shaders." That alone is no error. For those that are read, another line follows.
// Warnings do not count either.
const isRemark = line => /^WARNING: |^[A-Z][\w -]*s of varying '.* differ between /.test(line);
const firstError = log => (/^ERROR: .*$/m.exec(log)?.[0] ?? log.trim().split('\n').find((line, i, all) => !isRemark(line) || i === all.length - 1)).trim();

/** Why a difference is all right, if it is. */
export function whyAllowed(it) {
  if (!it.difference) return null;
  const { what } = it.difference, mine = what.startsWith('only our side') ? firstError(it.ours.log) : '', other = what.startsWith('only Chromium') ? firstError(it.theirs.log ?? it.theirs.page.log) : '';
  return ALLOWED.find(rule => (rule.ours ? rule.ours.test(mine) : rule.theirs ? rule.theirs.test(other) : rule.what === what) && (rule.when?.(it) ?? true))?.why;
}

// ---- the two sides ------------------------------------------------------------------------------------------

// Nobody waits longer than this, in milliseconds. A shader that gets shorter can lose what ends its loops, and a driver
// that draws it never comes back. All answers together take a few seconds.
const PATIENCE = 60_000;

/** What comes out of it, or undefined if it takes too long. */
async function inTime(promise) {
  let timer;
  try {
    return await Promise.race([promise, new Promise(resolve => { timer = setTimeout(resolve, PATIENCE); })]);
  } finally {
    clearTimeout(timer);
  }
}

// Runs in the page. It gets questions of one kind and answers all of them. Those with "sets" are to be drawn. Each of
// these is a list of uniforms: the name in the page's shader, the name in ours, the kind and the numbers.
function answer(questions) {
  window.contexts ??= {};
  const open = (kind, extensions = []) => {
    const key = [kind, ...extensions].join();
    if (!contexts[key]) {
      const gl = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext(kind, { preserveDrawingBuffer: true, antialias: false });
      if (!gl) throw new Error('no context');
      contexts[key] = gl;
      for (const name of extensions) gl.getExtension(name);

      // Three textures of one texel: red, green and blue.
      for (let i = 0; i < 3; i++) {
        gl.activeTexture(gl.TEXTURE0 + i);
        gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([i === 0 ? 255 : 0, i === 1 ? 255 : 0, i === 2 ? 255 : 0, 255]));
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      }
    }
    return contexts[key];
  };
  const types = { 0x1406: 'float', 0x8B50: 'vec2', 0x8B51: 'vec3', 0x8B52: 'vec4', 0x1404: 'int', 0x8B53: 'ivec2', 0x8B54: 'ivec3', 0x8B55: 'ivec4',
    0x8B56: 'bool', 0x8B57: 'bvec2', 0x8B58: 'bvec3', 0x8B59: 'bvec4', 0x8B5A: 'mat2', 0x8B5B: 'mat3', 0x8B5C: 'mat4', 0x8B5E: 'sampler2D', 0x8B60: 'samplerCube',
    0x1405: 'uint', 0x8DC6: 'uvec2', 0x8DC7: 'uvec3', 0x8DC8: 'uvec4', 0x8B65: 'mat2x3', 0x8B66: 'mat2x4', 0x8B67: 'mat3x2', 0x8B68: 'mat3x4', 0x8B69: 'mat4x2', 0x8B6A: 'mat4x3',
    0x8B5F: 'sampler3D', 0x8B62: 'sampler2DShadow', 0x8DC1: 'sampler2DArray', 0x8DC4: 'sampler2DArrayShadow', 0x8DC5: 'samplerCubeShadow', 0x8DCA: 'isampler2D', 0x8DCB: 'isampler3D',
    0x8DCC: 'isamplerCube', 0x8DCF: 'isampler2DArray', 0x8DD2: 'usampler2D', 0x8DD3: 'usampler3D', 0x8DD4: 'usamplerCube', 0x8DD7: 'usampler2DArray' };
  const compile = (gl, stage, source) => {
    const shader = gl.createShader(stage === 'Vertex' ? gl.VERTEX_SHADER : gl.FRAGMENT_SHADER);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    return { shader, accepted: gl.getShaderParameter(shader, gl.COMPILE_STATUS), log: (gl.getShaderInfoLog(shader) ?? '').replaceAll('\0', '') };
  };
  const link = (gl, vertex, fragment) => {
    const parts = [compile(gl, 'Vertex', vertex), compile(gl, 'Fragment', fragment)];
    const result = { program: gl.createProgram(), compiled: parts.some(it => it.accepted === null) ? null : parts.every(it => it.accepted), accepted: false, log: parts.map(it => it.log).join('') };
    if (result.compiled) {
      for (const it of parts) gl.attachShader(result.program, it.shader);
      gl.linkProgram(result.program);
      result.accepted = gl.getProgramParameter(result.program, gl.LINK_STATUS);
      result.log += gl.getProgramInfoLog(result.program) ?? '';
    }
    for (const it of parts) gl.deleteShader(it.shader);
    return result;
  };
  const setBlock = (gl, program, name, bytes) => {
    const index = gl.getUniformBlockIndex(program, name), buffers = gl.buffersOfBlocks ??= {};
    if (index === gl.INVALID_INDEX) return;
    gl.bindBufferBase(gl.UNIFORM_BUFFER, index, buffers[index] ??= gl.createBuffer());
    gl.bufferData(gl.UNIFORM_BUFFER, new Uint8Array(bytes), gl.DYNAMIC_DRAW);
    gl.uniformBlockBinding(program, index, index);
  };
  const draw = (gl, vertex, fragment, isOurs, sets) => {
    const { program, accepted, log } = link(gl, vertex, fragment);
    if (!accepted) return { accepted, log };
    gl.useProgram(program);
    const colours = sets.map(set => {
      for (const [pageName, ourName, kind, numbers] of set) {
        const name = isOurs ? ourName : pageName, at = kind === 'Block' ? null : gl.getUniformLocation(program, name);
        if (kind === 'Block') setBlock(gl, program, name, numbers);
        else if (kind.startsWith('Matrix')) gl[`uniform${kind}`](at, false, numbers);
        else gl[`uniform${kind}`](at, numbers);
      }
      gl.clearColor(0, 0, 1, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.drawArrays(gl.POINTS, 0, 1);
      const colour = new Uint8Array(4);
      gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, colour);
      return colour.join();
    });
    gl.useProgram(null);
    gl.deleteProgram(program);
    return { colours: colours.join(' ') };
  };

  const answers = [];
  for (const it of questions) {
    // After it has lost a context, Chromium may give no other one for a while.
    const own = it.webgl === 2 ? 'webgl2' : 'webgl';
    try {
      for (const kind of it.sets ? [own, 'webgl2'] : [own]) open(kind, it.extensions);
    } catch {
      return [...answers, { isLost: true }];
    }

    if (it.kind === 'Words') {
      const { shader, accepted, log } = compile(open(own, it.extensions), it.stage, it.text);
      open(own, it.extensions).deleteShader(shader);
      answers.push({ accepted, log });
    } else if (it.kind === 'Linking') {
      const gl = open(own), { program, compiled, accepted, log } = link(gl, it.vertex, it.fragment);
      const list = (count, get) => accepted ? Array.from({ length: gl.getProgramParameter(program, count) }, (_, i) => get.call(gl, program, i)).map(it => `${types[it.type]} ${it.name} ${it.size}`) : [];
      const attributes = list(gl.ACTIVE_ATTRIBUTES, gl.getActiveAttrib).sort(), uniforms = list(gl.ACTIVE_UNIFORMS, gl.getActiveUniform), blocks = [];
      if (accepted && own === 'webgl2') {
        // Where the blocks are, and the uniforms in them, as in Corpus/record-links.mjs.
        const all = uniforms.map((_, i) => i), ask = what => all.length ? gl.getActiveUniforms(program, all, what) : [];
        const index = ask(gl.UNIFORM_BLOCK_INDEX), offset = ask(gl.UNIFORM_OFFSET), array = ask(gl.UNIFORM_ARRAY_STRIDE), matrix = ask(gl.UNIFORM_MATRIX_STRIDE), isRowMajor = ask(gl.UNIFORM_IS_ROW_MAJOR);
        const names = Array.from({ length: gl.getProgramParameter(program, gl.ACTIVE_UNIFORM_BLOCKS) }, (_, i) => gl.getActiveUniformBlockName(program, i));
        for (const i of all) if (index[i] >= 0) uniforms[i] += ` in ${names[index[i]]} at ${offset[i]} ${array[i]} ${matrix[i]}${isRowMajor[i] ? ' row_major' : ''}`;
        names.forEach((name, i) => blocks.push(`${name} ${gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_DATA_SIZE)}${gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER) ? ' vertex' : ''}${
          gl.getActiveUniformBlockParameter(program, i, gl.UNIFORM_BLOCK_REFERENCED_BY_FRAGMENT_SHADER) ? ' fragment' : ''}`));
      }
      answers.push({ compiled, accepted, log, attributes, uniforms: uniforms.sort(), blocks: blocks.sort() });
      // The program is not deleted. Chromium sometimes loses the context if that happens right after linking.
    } else {
      answers.push({ page: draw(open(own), it.vertex, it.fragment, false, it.sets), ours: it.ours && draw(open('webgl2'), it.ours.vertex, it.ours.fragment, true, it.sets) });
    }

    // Chromium can lose a context at any time, and may tell so later. Then its answers are null, or it refuses something and
    // does not say why. Nothing here can be believed any more, and this one has to be asked again.
    const hasNoReason = it => it.accepted === false && !/^(?!WARNING: )./m.test(it.log);
    const last = answers.at(-1), hasNull = [last, last.page, last.ours].some(it => it && (it.accepted === null || it.compiled === null || hasNoReason(it)));
    if (hasNull || Object.values(contexts).some(gl => gl.isContextLost())) return [...answers.slice(0, -1), { isLost: true }];
  }
  return answers;
}

const { chromium } = createRequire(import.meta.url)('playwright');
let browser = null, page = null, asked = 0;

/** Some shaders need more memory than there is, and then there is no page any more that could answer. */
function ignoreCrash(error) {
  if (!/crashed|closed/.test(error.message)) throw error;
}

// An array of this size makes Chromium take all memory there is, before it can say that this is too large. Then the system
// ends it, or something else. So it does not get to see these.
const isTooLarge = it => /\[\s*4294967295u\s*\]/i.test(it.text ?? it.vertex + it.fragment);

async function askChromium(all) {
  const answers = all.map(it => isTooLarge(it) ? { isLost: true } : null), some = await askBrowser(all.filter(it => !isTooLarge(it)));
  return answers.map(it => it ?? some.shift());
}

async function askBrowser(questions) {
  const answers = [];
  let most = questions.length;
  while (answers.length < questions.length) {
    // Now and then a new browser, because the old one keeps a few things for every program.
    const isNew = !page || asked > 3000;
    if (isNew) {
      await browser?.close();
      browser = await chromium.launch({ args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
      page = await browser.newPage();
      asked = 0;
    }

    const next = questions.slice(answers.length, answers.length + most), some = await inTime(page.evaluate(answer, next).catch(ignoreCrash));
    if (!some) {
      // One of them never ends, or takes all memory. Asked one by one, the others get their answers.
      page = null;
      if (next.length === 1) answers.push({ isEndless: true });
      most = 1;
      continue;
    }

    asked += some.length;
    if (some.at(-1).isLost) {
      // If it is the first question for a new browser that does it, it is the shader and not what came before.
      page = null;
      if (some.length > 1 || !isNew) some.pop();
    }
    answers.push(...some);
  }
  return answers;
}

async function openBroiler(app, setsZeros) {
  const env = { ...process.env, LIBGL_ALWAYS_SOFTWARE: '1', ...setsZeros ? { glsl_zero_init: 'true' } : {} };
  let child, lines;
  const start = async () => {
    child = spawn('dotnet', [fileURLToPath(new URL(app, import.meta.url)), 'answer'], { stdio: ['pipe', 'pipe', 'inherit'], env });
    child.stdin.on('error', () => {});
    lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    for (let line = await lines.next(); line.value !== 'ready'; line = await lines.next()) if (line.done) throw new Error('Our side does not start.');
  };
  await start();
  return {
    ask: async questions => {
      const answers = [];
      while (answers.length < questions.length) {
        for (const it of questions.slice(answers.length)) child.stdin.write(`${JSON.stringify(it)}\n`);
        while (answers.length < questions.length) {
          const line = await inTime(lines.next());
          if (line && !line.done) {
            answers.push(JSON.parse(line.value));
            continue;
          }

          // It has died from this question, or it never ends. The others get a new process.
          answers.push({ exception: line ? 'The process has ended.' : 'It takes too long.', text: questions[answers.length].text ?? '', extensions: [] });
          child.kill('SIGKILL');
          await start();
          break;
        }
      }
      return answers;
    },
    close: () => child.stdin.end('\n'),
  };
}

// ---- comparing ----------------------------------------------------------------------------------------------

const BETWEEN = '\n//---- the fragment shader ----\n';
const isDrawn = kind => kind === 'Drawing' || kind === 'Unset';

// What differs, or null. "what" stays the same for a shorter shader that shows the same thing.
function compare(kind, ours, theirs) {
  if (ours.exception) return { what: 'our side throws', details: ours.exception };
  if (theirs.isLost) return { what: 'Chromium loses the context', details: '' };
  if (theirs.isEndless) return { what: 'Chromium takes too long, or too much memory', details: '' };
  if (isDrawn(kind)) {
    if (!ours.accepted) return { what: `only our side refuses: ${general(firstError(ours.log))}`, details: ours.log };
    if (!theirs.page.colours) return { what: `only Chromium refuses: ${general(firstError(theirs.page.log))}`, details: theirs.page.log };
    if (!theirs.ours.colours) return { what: `Chromium refuses our output: ${general(firstError(theirs.ours.log))}`, details: theirs.ours.log };

    // All random shaders draw something between green and yellow. When a shorter one does not, it has lost what makes it valid.
    return theirs.page.colours === theirs.ours.colours || !/^(\d+,255,0,255 ?)+$/.test(theirs.page.colours) ? null : { what: 'another colour', details: `${theirs.page.colours} from the page's shader, ${theirs.ours.colours} from ours` };
  }

  // An error in one of the two shaders is a matter for the other kinds.
  if (kind === 'Linking' && (!ours.compiled || !theirs.compiled))
    return ours.compiled === theirs.compiled ? null : { what: `only ${ours.compiled ? 'Chromium' : 'our side'} refuses a shader: ${general(firstError((ours.compiled ? theirs : ours).log))}`, details: `Chromium: ${theirs.log}\nours: ${ours.log}` };
  if (ours.accepted !== theirs.accepted)
    return { what: `only ${ours.accepted ? 'Chromium' : 'our side'} refuses: ${general(firstError((ours.accepted ? theirs : ours).log))}`, details: `Chromium: ${theirs.log.trim() || 'fine'}\nours: ${ours.log.trim() || 'fine'}` };
  if (kind !== 'Linking' || !ours.accepted) return null;
  for (const list of ['attributes', 'uniforms', 'blocks'])
    if (ours[list].join() !== theirs[list].join()) return { what: `other ${list}`, details: `Chromium: ${theirs[list].join(', ')}\nours: ${ours[list].join(', ')}` };
  return null;
}

// A message without the names, numbers and places in it.
const general = message => message.replace(/^ERROR: \S+ /, '').replace(/'[^']*'/g, '…').replace(/ \(symbol id \d+\)/g, '').replace(/\d+/g, 'N').slice(0, 160);

async function ask(broiler, questions) {
  const ours = await broiler.ask(questions);
  const theirs = await askChromium(questions.map(({ kind, webgl }, i) => {
    const { text, stage, extensions, accepted, vertex, fragment, sets = [] } = ours[i];
    if (kind === 'Words') return { kind, webgl, text, stage, extensions };
    const [first, second = ''] = text.split(BETWEEN);
    return { kind, webgl, vertex: first, fragment: second, ...isDrawn(kind) ? { sets, ours: accepted ? { vertex, fragment } : null } : {} };
  }));
  const results = questions.map(({ kind, webgl }, i) => ({ webgl, ours: ours[i], theirs: theirs[i], difference: compare(kind, ours[i], theirs[i]) }));

  for (const [i, it] of results.entries()) {
    // If Chromium finds no room for a varying, is that only because it counts gl_PointSize?
    if (questions[i].kind === 'Linking' && /Could not pack varying/.test(it.difference?.what)) {
      const [vertex, fragment] = it.ours.text.replaceAll('gl_PointSize', 'gl_Position.x').split(BETWEEN);
      it.fitsWithoutPointSize = (await askChromium([{ kind: 'Linking', webgl: questions[i].webgl, vertex, fragment }]))[0].accepted;
    }

    // With two different colours, a third one says who is right.
    it.mesa = it.ours.mesa;
    if (it.difference?.what === 'another colour') it.mesa ??= (await broiler.ask([{ ...questions[i], text: it.ours.text, draws: true }]))[0].mesa;

    // In the end it only matters whether a driver draws from ours what a browser draws from the page's shader.
    if (!it.difference && it.mesa && it.mesa[1] !== it.theirs.page.colours)
      it.difference = { what: 'Mesa draws something else from ours', details: `${it.theirs.page.colours} in Chromium, ${it.mesa[1]} on Mesa` };
  }
  return results;
}

/**
 * Starts both sides. ask gets questions like { kind: 'Words', number: 7 }, or with a changed text
 * { kind: 'Words', number: 7, text }, or about any shader { kind: 'Words', stage: 'Vertex', text }. With webgl: 2, they
 * are for WebGL 2, and with draws: true, Mesa has to draw the same as well. For each question it answers what the two
 * sides say, and the difference if there is one.
 *
 * With setsZeros, Mesa gives all variables a zero at first. It then draws the page's text as WebGL wants it. But if our
 * text forgets one, that does not show.
 */
export async function openBothSides(app = '../bin/Release/net10.0/Broiler.Graphics.WebGL.Glsl.Tests.dll', setsZeros = true) {
  const broiler = await openBroiler(app, setsZeros);
  return {
    ask: questions => ask(broiler, questions),
    close: async () => {
      await browser?.close();
      broiler.close();
    },
  };
}

/** Writes down how often each reason was needed. Answers whether that is all right. */
export function summarize(explained, all, drawn = 0) {
  for (const [why, times] of explained) console.log(`  ${times} times: ${why}`);

  // It is about one in a thousand. If it were all of them, nothing would have been compared.
  const lost = explained.get(LOST) ?? 0, isLostTooOften = lost > Math.max(10, all / 100);
  if (isLostTooOften) console.log(`Chromium has lost its context for ${lost} of ${all} shaders, which is too often for a comparison.`);

  // This was about one in 13,000. If it were more, something in our text would bring Chromium to its mistake, and other
  // drivers could make the same one.
  const wrong = explained.get(WRONG) ?? 0, isWrongTooOften = wrong > Math.max(10, drawn / 1000);
  if (isWrongTooOften) console.log(`Chromium has drawn our text of ${wrong} out of ${drawn} programs wrongly, which is too often for a coincidence.`);
  return !isLostTooOften && !isWrongTooOften;
}
