// What becomes of arguments that have the wrong type, for the operations that WebGL 2 adds, and for the forms that it adds to
// operations of WebGL 1. See conversions.js.

function prepare(gl) {
  var it = { gl: gl }, T = gl.TEXTURE_2D, L = gl.TEXTURE_2D_ARRAY;
  it.program = gl.createProgram();
  gl.attachShader(it.program, shader(gl, gl.VERTEX_SHADER, "#version 300 es\nin vec4 position; out vec4 shade; void main() { gl_Position = position; shade = position; }"));
  gl.attachShader(it.program, shader(gl, gl.FRAGMENT_SHADER, "#version 300 es\nprecision mediump float; in vec4 shade; uniform float f1; uniform vec2 f2; uniform vec3 f3; uniform vec4 f4; uniform int i1; uniform ivec2 i2; uniform ivec3 i3; uniform ivec4 i4; uniform uint u1; uniform uvec2 u2; uniform uvec3 u3; uniform uvec4 u4; " +
    "uniform mat2 m2; uniform mat3 m3; uniform mat4 m4; uniform mat2x3 m23; uniform mat2x4 m24; uniform mat3x2 m32; uniform mat3x4 m34; uniform mat4x2 m42; uniform mat4x3 m43; uniform B { vec4 b; }; out vec4 colour; " +
    "void main() { colour = shade + b + f4 + vec4(f1 + f2.x + f3.x + float(i1 + i2.x + i3.x + i4.x) + float(u1 + u2.x + u3.x + u4.x) + m2[0].x + m3[0].x + m4[0].x + m23[0].x + m24[0].x + m32[0].x + m34[0].x + m42[0].x + m43[0].x); }"));
  gl.transformFeedbackVaryings(it.program, ["shade"], gl.INTERLEAVED_ATTRIBS);
  gl.bindAttribLocation(it.program, 0, "position");
  gl.linkProgram(it.program);
  gl.useProgram(it.program);
  it.at = {};
  ["f1", "f2", "f3", "f4", "i1", "i2", "i3", "i4", "u1", "u2", "u3", "u4", "m2", "m3", "m4", "m23", "m24", "m32", "m34", "m42", "m43"].forEach(function (name) { it.at[name] = gl.getUniformLocation(it.program, name); });
  it.buffer = gl.createBuffer();
  gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, it.buffer);
  gl.bufferData(gl.UNIFORM_BUFFER, 4000, gl.STATIC_DRAW);
  gl.bindBuffer(gl.ARRAY_BUFFER, it.buffer);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  ["COPY_READ_BUFFER", "COPY_WRITE_BUFFER", "ELEMENT_ARRAY_BUFFER"].forEach(function (target) { gl.bindBuffer(gl[target], gl.createBuffer()); gl.bufferData(gl[target], 4000, gl.STATIC_DRAW); });
  it.captures = gl.createBuffer();
  gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, it.captures);
  gl.bufferData(gl.TRANSFORM_FEEDBACK_BUFFER, 4000, gl.STATIC_DRAW);
  it.texture = texture(gl, 8, 8);
  it.layers = gl.createTexture();
  gl.bindTexture(L, it.layers);
  gl.texImage3D(L, 0, gl.RGBA, 8, 8, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
  it.data = imageData(1, 1, [1, 2, 3, 4]);
  it.query = gl.createQuery();
  gl.beginQuery(gl.ANY_SAMPLES_PASSED, it.query);
  gl.endQuery(gl.ANY_SAMPLES_PASSED);
  ["createSampler", "createVertexArray", "createTransformFeedback"].forEach(function (name) { it[name] = gl[name](); });
  it.sync = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
  return it;
}

// Binds buffers for texels first
function withBuffer(target, good) { return function (it) { it.gl.bindBuffer(it.gl[target], it.gl.createBuffer()); it.gl.bufferData(it.gl[target], 4000, it.gl.STATIC_DRAW); return good(it); }; }

var GOOD = {
  copyBufferSubData: function (it) { return [it.gl.COPY_READ_BUFFER, it.gl.COPY_WRITE_BUFFER, 0, 0, 4]; }, getBufferSubData: function (it) { return [it.gl.ARRAY_BUFFER, 0, new Uint8Array(8), 0, 4]; },
  "bufferData with a part": function (it) { return [it.gl.ARRAY_BUFFER, new Uint8Array(4000), it.gl.STATIC_DRAW, 0, 0]; }, "bufferSubData with a part": function (it) { return [it.gl.ARRAY_BUFFER, 0, new Uint8Array(8), 1, 2]; },
  blitFramebuffer: function (it) { framebuffer(it.gl, it.texture); it.gl.bindFramebuffer(it.gl.DRAW_FRAMEBUFFER, null); return [0, 0, 8, 8, 0, 0, 8, 8, it.gl.COLOR_BUFFER_BIT, it.gl.NEAREST]; },
  framebufferTextureLayer: function (it) { framebuffer(it.gl); return [it.gl.FRAMEBUFFER, it.gl.COLOR_ATTACHMENT0, it.layers, 0, 0]; }, invalidateFramebuffer: function (it) { return [it.gl.FRAMEBUFFER, [it.gl.COLOR]]; },
  invalidateSubFramebuffer: function (it) { return [it.gl.FRAMEBUFFER, [it.gl.COLOR], 0, 0, 1, 1]; }, readBuffer: function (it) { return [it.gl.BACK]; }, getInternalformatParameter: function (it) { return [it.gl.RENDERBUFFER, it.gl.RGBA8, it.gl.SAMPLES]; },
  renderbufferStorageMultisample: function (it) { renderbuffer(it.gl); return [it.gl.RENDERBUFFER, 1, it.gl.RGBA8, 4, 4]; }, texStorage2D: function (it) { texture(it.gl); return [it.gl.TEXTURE_2D, 1, it.gl.RGBA8, 4, 4]; },
  texStorage3D: function (it) { it.gl.bindTexture(it.gl.TEXTURE_2D_ARRAY, it.gl.createTexture()); return [it.gl.TEXTURE_2D_ARRAY, 1, it.gl.RGBA8, 4, 4, 2]; },
  texImage3D: function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, it.gl.RGBA, 1, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64)]; }, "texImage3D with a part": function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, it.gl.RGBA, 1, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64), 4]; },
  "texImage3D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, it.gl.RGBA, 1, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, 4]; }),
  "texImage3D from an image": function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, it.gl.RGBA, 1, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  texSubImage3D: function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 1, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64)]; }, "texSubImage3D with a part": function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 1, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64), 4]; },
  "texSubImage3D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 1, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, 4]; }), "texSubImage3D from an image": function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 1, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  copyTexSubImage3D: function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 0, 0, 1, 1]; },
  compressedTexImage3D: function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0x83F0, 4, 4, 1, 0, new Uint8Array(8), 0, 0]; }, "compressedTexImage3D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0x83F0, 4, 4, 1, 0, 8, 0]; }),
  compressedTexSubImage3D: function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 4, 4, 1, 0x83F0, new Uint8Array(8), 0, 0]; }, "compressedTexSubImage3D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D_ARRAY, 0, 0, 0, 0, 4, 4, 1, 0x83F0, 8, 0]; }),
  "texImage2D with a part": function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64), 4]; }, "texImage2D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, 4]; }),
  "texImage2D from a part of an image": function (it) { return [it.gl.TEXTURE_2D, 0, it.gl.RGBA, 1, 1, 0, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  "texSubImage2D with a part": function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64), 4]; }, "texSubImage2D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, 4]; }),
  "texSubImage2D from a part of an image": function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, it.data]; },
  "compressedTexImage2D with a part": function (it) { return [it.gl.TEXTURE_2D, 0, 0x83F0, 4, 4, 0, new Uint8Array(8), 0, 0]; }, "compressedTexImage2D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D, 0, 0x83F0, 4, 4, 0, 8, 0]; }),
  "compressedTexSubImage2D with a part": function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 4, 4, 0x83F0, new Uint8Array(8), 0, 0]; }, "compressedTexSubImage2D from a buffer": withBuffer("PIXEL_UNPACK_BUFFER", function (it) { return [it.gl.TEXTURE_2D, 0, 0, 0, 4, 4, 0x83F0, 8, 0]; }),
  "readPixels into a part": function (it) { return [0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, new Uint8Array(64), 4]; }, "readPixels into a buffer": withBuffer("PIXEL_PACK_BUFFER", function (it) { return [0, 0, 1, 1, it.gl.RGBA, it.gl.UNSIGNED_BYTE, 4]; }),
  getFragDataLocation: function (it) { return [it.program, "colour"]; }, uniform1ui: function (it) { return [it.at.u1, 1]; }, uniform2ui: function (it) { return [it.at.u2, 1, 2]; }, uniform3ui: function (it) { return [it.at.u3, 1, 2, 3]; }, uniform4ui: function (it) { return [it.at.u4, 1, 2, 3, 4]; },
  uniform1uiv: function (it) { return [it.at.u1, [1], 0, 0]; }, uniform2uiv: function (it) { return [it.at.u2, [1, 2], 0, 0]; }, uniform3uiv: function (it) { return [it.at.u3, [1, 2, 3], 0, 0]; }, uniform4uiv: function (it) { return [it.at.u4, [1, 2, 3, 4], 0, 0]; },
  "uniform1fv with a part": function (it) { return [it.at.f1, [1], 0, 0]; }, "uniform2fv with a part": function (it) { return [it.at.f2, [1, 2], 0, 0]; }, "uniform3fv with a part": function (it) { return [it.at.f3, [1, 2, 3], 0, 0]; }, "uniform4fv with a part": function (it) { return [it.at.f4, [1, 2, 3, 4], 0, 0]; },
  "uniform1iv with a part": function (it) { return [it.at.i1, [1], 0, 0]; }, "uniform2iv with a part": function (it) { return [it.at.i2, [1, 2], 0, 0]; }, "uniform3iv with a part": function (it) { return [it.at.i3, [1, 2, 3], 0, 0]; }, "uniform4iv with a part": function (it) { return [it.at.i4, [1, 2, 3, 4], 0, 0]; },
  "uniformMatrix2fv with a part": function (it) { return [it.at.m2, false, new Float32Array(5), 1, 4]; }, "uniformMatrix3fv with a part": function (it) { return [it.at.m3, false, new Float32Array(10), 1, 9]; }, "uniformMatrix4fv with a part": function (it) { return [it.at.m4, true, new Float32Array(17), 1, 16]; },
  uniformMatrix2x3fv: function (it) { return [it.at.m23, false, new Float32Array(6), 0, 0]; }, uniformMatrix2x4fv: function (it) { return [it.at.m24, false, new Float32Array(8), 0, 0]; }, uniformMatrix3x2fv: function (it) { return [it.at.m32, false, new Float32Array(6), 0, 0]; },
  uniformMatrix3x4fv: function (it) { return [it.at.m34, false, new Float32Array(12), 0, 0]; }, uniformMatrix4x2fv: function (it) { return [it.at.m42, false, new Float32Array(8), 0, 0]; }, uniformMatrix4x3fv: function (it) { return [it.at.m43, false, new Float32Array(12), 0, 0]; },
  vertexAttribI4i: function () { return [1, 1, 2, 3, 4]; }, vertexAttribI4iv: function () { return [1, [1, 2, 3, 4]]; }, vertexAttribI4ui: function () { return [1, 1, 2, 3, 4]; }, vertexAttribI4uiv: function () { return [1, [1, 2, 3, 4]]; }, vertexAttribIPointer: function (it) { return [1, 2, it.gl.INT, 0, 0]; },
  vertexAttribDivisor: function () { return [1, 1]; }, drawArraysInstanced: function (it) { return [it.gl.TRIANGLES, 0, 3, 1]; }, drawElementsInstanced: function (it) { return [it.gl.TRIANGLES, 3, it.gl.UNSIGNED_SHORT, 0, 1]; }, drawRangeElements: function (it) { return [it.gl.TRIANGLES, 0, 2, 3, it.gl.UNSIGNED_SHORT, 0]; },
  drawBuffers: function (it) { return [[it.gl.BACK]]; }, clearBufferfv: function (it) { return [it.gl.COLOR, 0, [0, 0, 0, 0], 0]; }, clearBufferiv: function (it) { return [it.gl.STENCIL, 0, [0], 0]; },
  clearBufferuiv: function (it) { framebuffer(it.gl, renderbuffer(it.gl, it.gl.RGBA8UI)); return [it.gl.COLOR, 0, [0, 0, 0, 0], 0]; }, clearBufferfi: function (it) { return [it.gl.DEPTH_STENCIL, 0, 1, 0]; },
  createQuery: function () { return []; }, deleteQuery: function (it) { return [it.gl.createQuery()]; }, isQuery: function (it) { return [it.query]; }, beginQuery: function (it) { return [it.gl.ANY_SAMPLES_PASSED, it.query]; }, endQuery: function (it) { return [it.gl.ANY_SAMPLES_PASSED]; },
  getQuery: function (it) { return [it.gl.ANY_SAMPLES_PASSED, it.gl.CURRENT_QUERY]; }, getQueryParameter: function (it) { return [it.query, it.gl.QUERY_RESULT]; }, createSampler: function () { return []; }, deleteSampler: function (it) { return [it.gl.createSampler()]; }, isSampler: function (it) { return [it.createSampler]; },
  bindSampler: function (it) { return [0, it.createSampler]; }, samplerParameteri: function (it) { return [it.createSampler, it.gl.TEXTURE_MAG_FILTER, it.gl.NEAREST]; }, samplerParameterf: function (it) { return [it.createSampler, it.gl.TEXTURE_MIN_LOD, 1]; }, getSamplerParameter: function (it) { return [it.createSampler, it.gl.TEXTURE_MAG_FILTER]; },
  fenceSync: function (it) { return [it.gl.SYNC_GPU_COMMANDS_COMPLETE, 0]; }, isSync: function (it) { return [it.sync]; }, deleteSync: function (it) { return [it.gl.fenceSync(it.gl.SYNC_GPU_COMMANDS_COMPLETE, 0)]; }, clientWaitSync: function (it) { return [it.sync, 0, 0]; }, waitSync: function (it) { return [it.sync, 0, -1]; },
  getSyncParameter: function (it) { return [it.sync, it.gl.SYNC_CONDITION]; }, createTransformFeedback: function () { return []; }, deleteTransformFeedback: function (it) { return [it.gl.createTransformFeedback()]; }, isTransformFeedback: function (it) { return [it.createTransformFeedback]; },
  bindTransformFeedback: function (it) { return [it.gl.TRANSFORM_FEEDBACK, it.createTransformFeedback]; }, beginTransformFeedback: function (it) { return [it.gl.POINTS]; }, endTransformFeedback: function () { return []; }, pauseTransformFeedback: function () { return []; }, resumeTransformFeedback: function () { return []; },
  transformFeedbackVaryings: function (it) { return [it.program, ["shade"], it.gl.SEPARATE_ATTRIBS]; }, getTransformFeedbackVarying: function (it) { return [it.program, 0]; }, bindBufferBase: function (it) { return [it.gl.UNIFORM_BUFFER, 1, it.buffer]; }, bindBufferRange: function (it) { return [it.gl.UNIFORM_BUFFER, 1, it.buffer, 0, 16]; },
  getIndexedParameter: function (it) { return [it.gl.UNIFORM_BUFFER_START, 0]; }, getUniformIndices: function (it) { return [it.program, ["f1"]]; }, getActiveUniforms: function (it) { return [it.program, [0], it.gl.UNIFORM_TYPE]; }, getUniformBlockIndex: function (it) { return [it.program, "B"]; },
  getActiveUniformBlockParameter: function (it) { return [it.program, 0, it.gl.UNIFORM_BLOCK_BINDING]; }, getActiveUniformBlockName: function (it) { return [it.program, 0]; }, uniformBlockBinding: function (it) { return [it.program, 0, 0]; }, createVertexArray: function () { return []; }, deleteVertexArray: function (it) { return [it.gl.createVertexArray()]; },
  isVertexArray: function (it) { return [it.createVertexArray]; }, bindVertexArray: function () { return [null]; }
};

// Where Chromium 159 goes its own way
function skips(label, good, index, odd) {
  var isImage = /(3D from an image|a part of an image)$/.test(label), isNothing = odd === "undefined" || odd === "null";
  // If a page wants a part of an image, Chromium crashes if the size is negative, has no memory if the size is 0, and does not
  // look at the border.
  return (isImage && (good[index] === 1 || (/^texImage/.test(label) && index === good.length - 4))) ||
    // It cuts the offset into an array to 32 bits.
    (odd === "2^32+1" && ArrayBuffer.isView(good[index - 1])) ||
    // Nothing is no offset, but it takes the texels from the beginning of the buffer. And where the definition says that there can
    // be nothing in place of an array, it does not agree.
    (isNothing && (/^tex(Sub)?Image3D from a buffer/.test(label) && index === good.length - 1 || /^texSubImage3D with a part/.test(label) && index === good.length - 2)) ||
    // The last place of all has no answer and no error.
    (odd === "-1.9" && label === "getIndexedParameter" && index === 1);
}

Object.keys(GOOD).forEach(function (label) { cases["arguments: " + label] = function (gl) { return converted(gl, label, skips); }; });

// An object of one version of WebGL is none of the other, whatever the names of its operations say.
cases["on the wrong object"] = function (gl) {
  var own = WebGL2RenderingContext.prototype, old = WebGLRenderingContext.prototype, buffer = gl.createBuffer(), result = [];
  ["isBuffer", "flush", "bindBuffer", "getParameter"].forEach(function (name) { result.push(name + ": " + thrown(function () { old[name].call(gl, gl.ARRAY_BUFFER, null); }) + ", " + (own[name] === old[name])); });
  return result.concat(thrown(function () { own.createSampler.call(buffer); }), thrown(function () { return gl instanceof WebGLRenderingContext ? "" : null.x; }), gl instanceof WebGL2RenderingContext, String(gl), Object.getPrototypeOf(own) === Object.prototype,
    thrown(function () { new WebGL2RenderingContext(); }), thrown(function () { new WebGLSampler(); }), String(gl.createVertexArray()), gl.createVertexArray() instanceof WebGLVertexArrayObject, gl.createQuery() instanceof WebGLObject);
};

// Lists of texts: what one can walk through, and every entry becomes a text.
cases["lists of texts"] = function (gl) {
  var it = prepare(gl), log = [], result = [];
  var lists = {
    array: ["f1", "f2"], numbers: [1, 2], mixed: ["f1", { toString: function () { return "u1"; } }, null, undefined], set: new Set(["f1", "u1"]), "own iterator": { [Symbol.iterator]: function* () { yield "u1"; yield "nothing"; } }, empty: [], holes: ["f1", , "u1"], text: "f1", "String object": new String("f1"), "no iterator": { length: 1, 0: "f1" }, number: 3, nothing: null,
    symbols: [Symbol("f1")], throws: { [Symbol.iterator]: function () { log.push("walk"); throw new RangeError("stop"); } }, "half a pair": ["\ud800"], "a typed array": new Uint8Array(2)
  };
  Object.keys(lists).forEach(function (label) {
    var found, problem = thrown(function () { found = gl.getUniformIndices(it.program, lists[label]); });
    result.push(label + ": " + (problem === "nothing" ? (found === null ? "null" : Array.isArray(found) + " " + found.map(function (x) { return x === gl.INVALID_INDEX ? "none" : typeof x; }).join()) : problem) + " " + error(gl));
  });
  return result.concat(log);
};
