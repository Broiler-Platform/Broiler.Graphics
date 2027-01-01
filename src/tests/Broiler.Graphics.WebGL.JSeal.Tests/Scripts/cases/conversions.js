// What becomes of arguments that have the wrong type (Web IDL). Every operation gets every one of these values in place
// of every argument. Some of them throw, and others turn into a number or a text that may be an error of WebGL.

var ODD = {
  "undefined": undefined, "null": null, "NaN": NaN, "'1'": "1", "'x'": "x", "true": true, "1.9": 1.9, "-1.9": -1.9, "2^32+1": 4294967297, "{}": {}, "[]": [], "[3]": [3],
  "valueOf": { valueOf: function () { return 1; } }, "toString": { toString: function () { return "2"; } }, "symbol": Symbol("it"), "bigint": BigInt(1),
  "bytes": new Uint8Array(4), "floats": new Float32Array(4), "buffer": new ArrayBuffer(4), "view": new DataView(new ArrayBuffer(4)), "function": function () {}, "set": new Set([1, 2])
};

// Everything that an operation can need, in a state in which each of them works.
function prepare(gl) {
  var it = { gl: gl }, T = gl.TEXTURE_2D;
  it.program = program(gl, "attribute vec4 position; void main() { gl_Position = position; }",
    "precision mediump float; uniform float f1; uniform vec2 f2; uniform vec3 f3; uniform vec4 f4; uniform int i1; uniform ivec2 i2; uniform ivec3 i3; uniform ivec4 i4; uniform mat2 m2; uniform mat3 m3; uniform mat4 m4; " +
    "void main() { gl_FragColor = f4 + vec4(f1 + f2.x + f3.x + float(i1 + i2.x + i3.x + i4.x) + m2[0].x + m3[0].x + m4[0].x); }");
  gl.useProgram(it.program);
  it.shader = gl.getAttachedShaders(it.program)[0];
  it.free = gl.createProgram();
  it.loose = shader(gl, gl.VERTEX_SHADER, VERTEX);
  it.at = {};
  ["f1", "f2", "f3", "f4", "i1", "i2", "i3", "i4", "m2", "m3", "m4"].forEach(function (name) { it.at[name] = gl.getUniformLocation(it.program, name); });
  it.buffer = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, it.buffer);
  gl.bufferData(gl.ARRAY_BUFFER, 4000, gl.STATIC_DRAW);
  gl.bindAttribLocation(it.program, 0, "position");
  gl.linkProgram(it.program);
  gl.useProgram(it.program);
  Object.keys(it.at).forEach(function (name) { it.at[name] = gl.getUniformLocation(it.program, name); });
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, 4000, gl.STATIC_DRAW);
  it.texture = texture(gl, 8, 8);
  it.renderbuffer = renderbuffer(gl, gl.RGBA4);
  it.framebuffer = framebuffer(gl, it.renderbuffer);
  it.data = imageData(1, 1, [1, 2, 3, 4]);
  return it;
}

// Arguments with which each operation works, in the order of the definition.
var GOOD = {
  getContextAttributes: function () { return []; }, isContextLost: function () { return []; }, getSupportedExtensions: function () { return []; }, getExtension: function () { return ["OES_texture_float"]; },
  drawingBufferStorage: function (it) { return [it.gl.RGBA8, 8, 8]; }, activeTexture: function (it) { return [it.gl.TEXTURE0]; }, attachShader: function (it) { return [it.free, it.loose]; },
  bindAttribLocation: function (it) { return [it.program, 1, "position"]; }, bindBuffer: function (it) { return [it.gl.ARRAY_BUFFER, it.buffer]; }, bindFramebuffer: function (it) { return [it.gl.FRAMEBUFFER, it.framebuffer]; },
  bindRenderbuffer: function (it) { return [it.gl.RENDERBUFFER, it.renderbuffer]; }, bindTexture: function (it) { return [it.gl.TEXTURE_2D, it.texture]; }, blendColor: function () { return [0, 0, 0, 0]; },
  blendEquation: function (it) { return [it.gl.FUNC_ADD]; }, blendEquationSeparate: function (it) { return [it.gl.FUNC_ADD, it.gl.FUNC_ADD]; }, blendFunc: function (it) { return [it.gl.ONE, it.gl.ONE]; },
  blendFuncSeparate: function (it) { return [it.gl.ONE, it.gl.ONE, it.gl.ONE, it.gl.ONE]; }, checkFramebufferStatus: function (it) { return [it.gl.FRAMEBUFFER]; }, clear: function (it) { return [it.gl.COLOR_BUFFER_BIT]; },
  clearColor: function () { return [0, 0, 0, 0]; }, clearDepth: function () { return [1]; }, clearStencil: function () { return [0]; }, colorMask: function () { return [true, true, true, true]; }, compileShader: function (it) { return [it.loose]; },
  copyTexImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, 0, 0, 4, 4, 0]; }, copyTexSubImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 0, 0, 4, 4]; },
  createBuffer: function () { return []; }, createFramebuffer: function () { return []; }, createProgram: function () { return []; }, createRenderbuffer: function () { return []; }, createShader: function (it) { return [it.gl.VERTEX_SHADER]; },
  createTexture: function () { return []; }, cullFace: function (it) { return [it.gl.BACK]; }, deleteBuffer: function (it) { return [it.gl.createBuffer()]; }, deleteFramebuffer: function (it) { return [it.gl.createFramebuffer()]; },
  deleteProgram: function (it) { return [it.gl.createProgram()]; }, deleteRenderbuffer: function (it) { return [it.gl.createRenderbuffer()]; }, deleteShader: function (it) { return [it.loose]; }, deleteTexture: function (it) { return [it.gl.createTexture()]; },
  depthFunc: function (it) { return [it.gl.LESS]; }, depthMask: function () { return [true]; }, depthRange: function () { return [0, 1]; }, detachShader: function (it) { return [it.program, it.shader]; }, disable: function (it) { return [it.gl.BLEND]; },
  disableVertexAttribArray: function () { return [1]; }, drawArrays: function (it) { return [it.gl.TRIANGLES, 0, 3]; }, drawElements: function (it) { return [it.gl.TRIANGLES, 3, it.gl.UNSIGNED_SHORT, 0]; }, enable: function (it) { return [it.gl.BLEND]; },
  enableVertexAttribArray: function () { return [0]; }, finish: function () { return []; }, flush: function () { return []; }, framebufferRenderbuffer: function (it) { return [it.gl.FRAMEBUFFER, it.gl.COLOR_ATTACHMENT0, it.gl.RENDERBUFFER, it.renderbuffer]; },
  framebufferTexture2D: function (it) { return [it.gl.FRAMEBUFFER, it.gl.COLOR_ATTACHMENT0, it.gl.TEXTURE_2D, it.texture, 0]; }, frontFace: function (it) { return [it.gl.CCW]; }, generateMipmap: function (it) { return [it.gl.TEXTURE_2D]; },
  getActiveAttrib: function (it) { return [it.program, 0]; }, getActiveUniform: function (it) { return [it.program, 0]; }, getAttachedShaders: function (it) { return [it.program]; }, getAttribLocation: function (it) { return [it.program, "position"]; },
  getBufferParameter: function (it) { return [it.gl.ARRAY_BUFFER, it.gl.BUFFER_SIZE]; }, getParameter: function (it) { return [it.gl.VIEWPORT]; }, getError: function () { return []; },
  getFramebufferAttachmentParameter: function (it) { return [it.gl.FRAMEBUFFER, it.gl.COLOR_ATTACHMENT0, it.gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE]; }, getProgramParameter: function (it) { return [it.program, it.gl.LINK_STATUS]; },
  getProgramInfoLog: function (it) { return [it.program]; }, getRenderbufferParameter: function (it) { return [it.gl.RENDERBUFFER, it.gl.RENDERBUFFER_WIDTH]; }, getShaderParameter: function (it) { return [it.shader, it.gl.COMPILE_STATUS]; },
  getShaderPrecisionFormat: function (it) { return [it.gl.VERTEX_SHADER, it.gl.HIGH_FLOAT]; }, getShaderInfoLog: function (it) { return [it.shader]; }, getShaderSource: function (it) { return [it.shader]; }, getTexParameter: function (it) { return [it.gl.TEXTURE_2D, it.gl.TEXTURE_MAG_FILTER]; },
  getUniform: function (it) { return [it.program, it.at.f4]; }, getUniformLocation: function (it) { return [it.program, "f1"]; }, getVertexAttrib: function (it) { return [0, it.gl.VERTEX_ATTRIB_ARRAY_SIZE]; },
  getVertexAttribOffset: function (it) { return [0, it.gl.VERTEX_ATTRIB_ARRAY_POINTER]; }, hint: function (it) { return [it.gl.GENERATE_MIPMAP_HINT, it.gl.FASTEST]; }, isBuffer: function (it) { return [it.buffer]; }, isEnabled: function (it) { return [it.gl.BLEND]; },
  isFramebuffer: function (it) { return [it.framebuffer]; }, isProgram: function (it) { return [it.program]; }, isRenderbuffer: function (it) { return [it.renderbuffer]; }, isShader: function (it) { return [it.shader]; }, isTexture: function (it) { return [it.texture]; },
  lineWidth: function () { return [1]; }, linkProgram: function (it) { return [it.free]; }, pixelStorei: function (it) { return [it.gl.PACK_ALIGNMENT, 4]; }, polygonOffset: function () { return [0, 0]; },
  renderbufferStorage: function (it) { return [it.gl.RENDERBUFFER, it.gl.RGBA4, 4, 4]; }, sampleCoverage: function () { return [1, false]; }, scissor: function () { return [0, 0, 8, 8]; }, shaderSource: function (it) { return [it.loose, "void main() {}"]; },
  stencilFunc: function (it) { return [it.gl.ALWAYS, 0, 255]; }, stencilFuncSeparate: function (it) { return [it.gl.FRONT, it.gl.ALWAYS, 0, 255]; }, stencilMask: function () { return [255]; }, stencilMaskSeparate: function (it) { return [it.gl.FRONT, 255]; },
  stencilOp: function (it) { return [it.gl.KEEP, it.gl.KEEP, it.gl.KEEP]; }, stencilOpSeparate: function (it) { return [it.gl.FRONT, it.gl.KEEP, it.gl.KEEP, it.gl.KEEP]; }, texParameterf: function (it) { return [it.gl.TEXTURE_2D, it.gl.TEXTURE_MAG_FILTER, it.gl.NEAREST]; },
  texParameteri: function (it) { return [it.gl.TEXTURE_2D, it.gl.TEXTURE_MAG_FILTER, it.gl.NEAREST]; }, uniform1f: function (it) { return [it.at.f1, 1]; }, uniform2f: function (it) { return [it.at.f2, 1, 2]; }, uniform3f: function (it) { return [it.at.f3, 1, 2, 3]; },
  uniform4f: function (it) { return [it.at.f4, 1, 2, 3, 4]; }, uniform1i: function (it) { return [it.at.i1, 1]; }, uniform2i: function (it) { return [it.at.i2, 1, 2]; }, uniform3i: function (it) { return [it.at.i3, 1, 2, 3]; }, uniform4i: function (it) { return [it.at.i4, 1, 2, 3, 4]; },
  useProgram: function (it) { return [it.program]; }, validateProgram: function (it) { return [it.program]; }, vertexAttrib1f: function () { return [1, 1]; }, vertexAttrib2f: function () { return [1, 1, 2]; }, vertexAttrib3f: function () { return [1, 1, 2, 3]; },
  vertexAttrib4f: function () { return [1, 1, 2, 3, 4]; }, vertexAttrib1fv: function () { return [1, [1]]; }, vertexAttrib2fv: function () { return [1, [1, 2]]; }, vertexAttrib3fv: function () { return [1, [1, 2, 3]]; }, vertexAttrib4fv: function () { return [1, [1, 2, 3, 4]]; },
  vertexAttribPointer: function (it) { return [0, 2, it.gl.FLOAT, false, 0, 0]; }, viewport: function () { return [0, 0, 8, 8]; }, bufferData: function (it) { return [it.gl.ARRAY_BUFFER, 4000, it.gl.STATIC_DRAW]; },
  bufferSubData: function (it) { return [it.gl.ARRAY_BUFFER, 0, new Uint8Array(4)]; }, compressedTexImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, 0x83F0, 4, 4, 0, new Uint8Array(8)]; },
  compressedTexSubImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 4, 4, 0x83F0, new Uint8Array(8)]; }, readPixels: function (it) { return [0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64)]; },
  texImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64)]; }, "texImage2D from an image": function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  texSubImage2D: function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64)]; }, "texSubImage2D from an image": function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  uniform1fv: function (it) { return [it.at.f1, [1]]; }, uniform2fv: function (it) { return [it.at.f2, [1, 2]]; }, uniform3fv: function (it) { return [it.at.f3, [1, 2, 3]]; }, uniform4fv: function (it) { return [it.at.f4, [1, 2, 3, 4]]; },
  uniform1iv: function (it) { return [it.at.i1, [1]]; }, uniform2iv: function (it) { return [it.at.i2, [1, 2]]; }, uniform3iv: function (it) { return [it.at.i3, [1, 2, 3]]; }, uniform4iv: function (it) { return [it.at.i4, [1, 2, 3, 4]]; },
  uniformMatrix2fv: function (it) { return [it.at.m2, false, [1, 2, 3, 4]]; }, uniformMatrix3fv: function (it) { return [it.at.m3, false, [1, 2, 3, 4, 5, 6, 7, 8, 9]]; }, uniformMatrix4fv: function (it) { return [it.at.m4, false, new Float32Array(16)]; },
  "ANGLE_instanced_arrays.drawArraysInstancedANGLE": function (it) { return [it.gl.TRIANGLES, 0, 3, 1]; }, "ANGLE_instanced_arrays.drawElementsInstancedANGLE": function (it) { return [it.gl.TRIANGLES, 3, it.gl.UNSIGNED_SHORT, 0, 1]; },
  "ANGLE_instanced_arrays.vertexAttribDivisorANGLE": function () { return [1, 1]; }, "OES_vertex_array_object.createVertexArrayOES": function () { return []; }, "OES_vertex_array_object.deleteVertexArrayOES": function (it) { return [it.ext.createVertexArrayOES()]; },
  "OES_vertex_array_object.isVertexArrayOES": function (it) { return [it.ext.createVertexArrayOES()]; }, "OES_vertex_array_object.bindVertexArrayOES": function () { return [null]; }, "WEBGL_draw_buffers.drawBuffersWEBGL": function (it) { return [[it.gl.COLOR_ATTACHMENT0]]; },
  "WEBGL_debug_shaders.getTranslatedShaderSource": function (it) { return [it.shader]; }
};

function converted(gl, label) {
  var path = label.split(" ")[0].split("."), name = path.pop(), it = prepare(gl), on = path.length ? gl.getExtension(path[0]) : gl, good, result = [];
  it.ext = on;
  good = GOOD[label](it);
  var play = function (args) {
    var answer, problem = thrown(function () { answer = on[name].apply(on, args); });
    if (problem !== "nothing") return problem + (error(gl) === "ok" ? "" : " and an error");
    // Texts such as messages are for people.
    return error(gl) + (answer === undefined ? "" : " " + (typeof answer === "object" || typeof answer === "string" ? (answer === null ? "null" : typeof answer) : answer));
  };
  result.push("good: " + play(good));
  // In Chromium, the only argument of these can be left out.
  if (good.length && !/VertexArrayOES$/.test(name)) result.push("one too few: " + play(good.slice(0, -1)), "none: " + play([]));
  result.push("one too many: " + play(good.concat(Symbol())));
  good.forEach(function (_, index) {
    var line = Object.keys(ODD).map(function (odd) {
      // Nobody needs to know here what comes of a buffer with 4 GB.
      if (odd === "2^32+1" && name === "bufferData" && index === 1) return null;
      // With 0xFFFFFFFF as the format or the type of texels, Chromium 159 crashes, or it gives an error that the
      // specification does not want.
      if (odd === "-1.9" && /^tex(Sub)?Image2D$/.test(name) && index > 2 && (good[index] === gl.RGBA || good[index] === gl.UNSIGNED_BYTE)) return null;
      var args = good.slice();
      args[index] = ODD[odd];
      return odd + " " + play(args);
    });
    result.push(index + ": " + line.filter(Boolean).join(", "));
  });

  // Converting runs code of the page, from the first argument to the last. An exception ends it.
  var log = [], speak = function (stop) {
    return good.map(function (value, index) {
      if (typeof value !== "number" && typeof value !== "string") return value;
      var say = function () { log.push(index); if (index === stop) throw new RangeError("stop"); return value; };
      return { valueOf: say, toString: say };
    });
  };
  play(speak(-1));
  result.push("order: " + log.join());
  log = [];
  result.push("stopped: " + play(speak(good.length >> 1)) + " after " + log.join());
  log = [];
  if (!/VertexArrayOES$/.test(name)) result.push("too few are not converted: " + play(speak(-1).slice(0, -1)) + " " + log.join());
  return result;
}

Object.keys(GOOD).forEach(function (label) { cases["arguments: " + label] = function (gl) { return converted(gl, label); }; });

// What can stand for a list of numbers. Each entry is made anew, because walking through some of them uses them up.
// Chromium reads arrays by their indices, even if the page has given them another iterator. Web IDL does not want that,
// so there is another test for it, in ConversionTests.cs.
var LISTS = {
  "array": function () { return [1, 2, 3, 4]; }, "halves": function () { return [1.5, -1.5, 2.9, -0.5]; }, "texts": function () { return ["1", " 2 ", "0x3", ""]; }, "others": function () { return [null, undefined, true, [4]]; },
  "objects": function () { return [{ valueOf: function () { return 1; } }, { toString: function () { return "2"; } }, {}, new Date(4)]; }, "too large": function () { return [4294967297, -4294967297, 1e300, Infinity]; }, "with a sign": function () { return [2147483648, 4294967295, -2147483649, 4294967296.5]; },
  "holes": function () { var it = [1, , 3]; it.length = 4; return it; }, "symbol": function () { return [1, 2, 3, Symbol()]; }, "bigint": function () { return [1, 2, 3, BigInt(4)]; },
  "exact floats": function () { return new Float32Array([1, 2, 3, 4.5]); }, "exact integers": function () { return new Int32Array([1, 2, 3, -4]); }, "doubles": function () { return new Float64Array([1, 2, 3, 4.5]); }, "bytes": function () { return new Uint8ClampedArray([1, 2, 3, 400]); },
  "part": function () { return new Float32Array([0, 1, 2, 3, 4, 5]).subarray(1, 5); }, "detached": function () { var it = new Float32Array(4); structuredCloneOf(it.buffer); return it; }, "buffer": function () { return new ArrayBuffer(16); }, "view": function () { return new DataView(new ArrayBuffer(16)); },
  "set": function () { return new Set([1, 2, 3, 4, 4]); }, "map": function () { return new Map([[1, 2], [3, 4], [5, 6], [7, 8]]); }, "text": function () { return "1234"; }, "text object": function () { return new String("1234"); },
  "arguments": function () { return (function () { return arguments; })(1, 2, 3, 4); }, "generator": function () { return (function* () { yield 1; yield "2"; yield* [3, 4]; })(); }, "used up": function () { var it = [1, 2, 3, 4].values(); it.next(); return it; },
  "like an array": function () { return { length: 4, 0: 1, 1: 2, 2: 3, 3: 4 }; }, "class": function () { return new (class extends Array {})(1, 2, 3, 4); }, "proxy": function () { return new Proxy([1, 2, 3, 4], {}); },
  "null as iterator": function () { var it = {}; it[Symbol.iterator] = null; return it; }, "number as iterator": function () { var it = {}; it[Symbol.iterator] = 5; return it; }, "iterator is no object": function () { return walk(function () { return 5; }); },
  "no next": function () { return walk(function () { return {}; }); }, "step is no object": function () { return walk(function () { return { next: function () { return 5; } }; }); }, "done at once": function () { return walk(function () { return { next: function () { return { done: 1, value: 5 }; } }; }); },
  "steps without values": function () { var i = 0; return walk(function () { return { next: function () { return { done: i++ === 4 }; } }; }); }, "iterator throws": function () { return walk(function () { throw new RangeError("mine"); }); },
  "next throws": function () { return walk(function () { return { next: function () { throw new RangeError("mine"); } }; }); }, "done throws": function () { return walk(function () { return { next: function () { return { get done() { throw new RangeError("mine"); } }; } }; }); },
  "shrinks": function () { var it = [1, { valueOf: function () { it.length = 2; return 2; } }, 3, 4]; return it; }, "grows": function () { var it = [1, 2, 3, { valueOf: function () { it.push(5); return 4; } }]; return it; }, "changes": function () { var it = [{ valueOf: function () { it[3] = 40; return 1; } }, 2, 3, 4]; return it; },
  "empty": function () { return []; }, "five": function () { return [1, 2, 3, 4, 5]; }, "eight": function () { return [1, 2, 3, 4, 5, 6, 7, 8]; }, "function": function () { return function () {}; }, "number": function () { return 4; }, "null": function () { return null; }, "undefined": function () { }
};

function walk(begin) { var it = {}; it[Symbol.iterator] = begin; return it; }

// Takes the memory away from a buffer.
function structuredCloneOf(buffer) { return typeof structuredClone === "function" ? structuredClone(buffer, { transfer: [buffer] }) : buffer.transfer(); }

function listed(gl, name, at, before) {
  var it = prepare(gl);
  return Object.keys(LISTS).map(function (label) {
    gl.useProgram(it.program);
    gl.uniform4f(it.at.f4, 9, 9, 9, 9);
    gl.uniform4i(it.at.i4, 9, 9, 9, 9);
    var problem = thrown(function () { gl[name].apply(gl, [it.at[at]].concat(before, [LISTS[label]()])); });
    return label + ": " + (problem === "nothing" ? error(gl) : problem) + " " + show(gl.getUniform(it.program, it.at[at]));
  });
}

cases["lists of floats"] = function (gl) { return listed(gl, "uniform4fv", "f4", []); };
cases["lists of integers"] = function (gl) { return listed(gl, "uniform4iv", "i4", []); };
cases["lists for a matrix"] = function (gl) { return listed(gl, "uniformMatrix2fv", "m2", [false]); };
cases["lists for an attribute"] = function (gl) {
  return Object.keys(LISTS).map(function (label) {
    gl.vertexAttrib4f(1, 9, 9, 9, 9);
    var problem = thrown(function () { gl.vertexAttrib4fv(1, LISTS[label]()); });
    return label + ": " + (problem === "nothing" ? error(gl) : problem) + " " + show(gl.getVertexAttrib(1, gl.CURRENT_VERTEX_ATTRIB));
  });
};
cases["lists of constants"] = function (gl) {
  var ext = gl.getExtension("WEBGL_draw_buffers");
  return Object.keys(LISTS).map(function (label) {
    var problem = thrown(function () { ext.drawBuffersWEBGL(LISTS[label]()); });
    return label + ": " + (problem === "nothing" ? error(gl) : problem);
  });
};

cases["the steps of a list"] = function (gl) {
  var it = prepare(gl), log = [], number = function (value) { return { valueOf: function () { log.push("convert " + value); if (value === 3) throw new RangeError("mine"); return value; } }; };
  var steps = function (values) {
    var i = 0;
    return walk(function () {
      log.push("begin");
      return {
        get next() { log.push("get next"); return function () { log.push("next"); return i === values.length ? { done: true } : { value: values[i++] }; }; },
        return: function () { log.push("return"); return {}; }
      };
    });
  };
  log.push(thrown(function () { gl.uniform2fv(it.at.f2, steps([number(1), number(2)])); }), error(gl));
  log.push(thrown(function () { gl.uniform2fv(it.at.f2, steps([number(1), number(3), number(2)])); }), error(gl));
  log.push(thrown(function () { gl.uniform2fv({ valueOf: function () { log.push("location"); } }, steps([number(1), number(2)])); }), error(gl));
  log.push(thrown(function () { gl.uniformMatrix2fv(it.at.m2, { valueOf: function () { log.push("never"); } }, steps([1, 2, 3, 4])); }), error(gl));
  return log;
};

cases["attributes"] = function (gl) {
  var result = [], values = ["display-p3", "srgb", "display-p3", "sRGB", "display-p3", "", null, undefined, 5, { toString: function () { return "srgb"; } }, Symbol(), ["display-p3"], "display-p3\u0000"];
  ["drawingBufferColorSpace", "unpackColorSpace"].forEach(function (name) {
    values.forEach(function (value) { var problem = thrown(function () { gl[name] = value; }); result.push((problem === "nothing" ? error(gl) : problem) + " " + gl[name]); });
    gl[name] = "srgb";
  });
  ["canvas", "drawingBufferWidth", "drawingBufferHeight"].forEach(function (name) {
    var before = gl[name];
    gl[name] = 5;
    result.push(name + " " + (gl[name] === before) + " " + thrown(function () { "use strict"; gl[name] = 5; }));
  });
  return result.concat(error(gl));
};

cases["on the wrong object"] = function (gl) {
  var it = prepare(gl), info = gl.getActiveUniform(it.program, 0), format = gl.getShaderPrecisionFormat(gl.VERTEX_SHADER, gl.HIGH_FLOAT), arrays = gl.getExtension("OES_vertex_array_object"), instances = gl.getExtension("ANGLE_instanced_arrays");
  var others = { "nothing": undefined, "null": null, "number": 1, "object": {}, "prototype": WebGLRenderingContext.prototype, "buffer": it.buffer, "heir": Object.create(gl), "info": info, "array extension": arrays, "instance extension": instances, "function": function () {} }, result = [];
  var getter = function (from, name) { return Object.getOwnPropertyDescriptor(from, name).get; }, setter = function (from, name) { return Object.getOwnPropertyDescriptor(from, name).set; };
  var functions = {
    "method": gl.getError, "attribute": getter(WebGLRenderingContext.prototype, "drawingBufferWidth"), "getter": getter(WebGLRenderingContext.prototype, "unpackColorSpace"), "setter": setter(WebGLRenderingContext.prototype, "unpackColorSpace"),
    "size": getter(WebGLActiveInfo.prototype, "size"), "precision": getter(WebGLShaderPrecisionFormat.prototype, "precision"), "extension": arrays.createVertexArrayOES, "other extension": instances.vertexAttribDivisorANGLE
  };
  Object.keys(functions).forEach(function (name) {
    result.push(name + ": " + Object.keys(others).map(function (label) { return label + " " + thrown(function () { functions[name].call(others[label], 0, 0); }); }).join(", "));
  });
  // The object comes first, even before the number of arguments.
  result.push(thrown(function () { gl.bindBuffer.call({}); }), thrown(function () { gl.bindBuffer.call({}, { valueOf: function () { result.push("never"); } }, null); }), error(gl));
  return result;
};

// Half of a pair of surrogates is no character, but a page can write one. In a name, it is an error. Chromium only looks
// at the lower eight bits of each character there, so this does not ask it.
cases["halves of characters"] = function (gl) {
  var codes = function (text) { return text === null ? "null" : text.split("").map(function (it) { return it.charCodeAt(0).toString(16); }).join(" "); };
  var it = gl.createShader(gl.VERTEX_SHADER), result = [];
  ["// \ud83d\ude00", "// \ud83d", "// \ude00\ud83d.", "\u0000", ""].forEach(function (text) { gl.shaderSource(it, text); result.push(error(gl) + " " + codes(gl.getShaderSource(it))); });
  return result.concat(gl.getExtension("OES_texture_float\ud83d") === null);
};
