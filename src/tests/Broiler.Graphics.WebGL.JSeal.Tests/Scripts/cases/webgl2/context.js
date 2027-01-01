// What a context for WebGL 2 has at the beginning, and what is left of it when it is lost.

Object.assign(cases, {
  "getParameter: everything that is new, at the beginning": function (gl) {
    var names = ["COPY_READ_BUFFER_BINDING", "COPY_WRITE_BUFFER_BINDING", "DRAW_BUFFER0", "DRAW_FRAMEBUFFER_BINDING", "READ_FRAMEBUFFER_BINDING", "FRAGMENT_SHADER_DERIVATIVE_HINT", "PACK_ROW_LENGTH", "PACK_SKIP_PIXELS", "PACK_SKIP_ROWS", "PIXEL_PACK_BUFFER_BINDING", "PIXEL_UNPACK_BUFFER_BINDING", "RASTERIZER_DISCARD", "READ_BUFFER",
      "SAMPLER_BINDING", "TEXTURE_BINDING_2D_ARRAY", "TEXTURE_BINDING_3D", "TRANSFORM_FEEDBACK_ACTIVE", "TRANSFORM_FEEDBACK_BINDING", "TRANSFORM_FEEDBACK_BUFFER_BINDING", "TRANSFORM_FEEDBACK_PAUSED", "UNIFORM_BUFFER_BINDING", "UNPACK_IMAGE_HEIGHT", "UNPACK_ROW_LENGTH", "UNPACK_SKIP_IMAGES", "UNPACK_SKIP_PIXELS", "UNPACK_SKIP_ROWS", "VERTEX_ARRAY_BINDING",
      "VERSION", "SHADING_LANGUAGE_VERSION", "STENCIL_WRITEMASK", "STENCIL_BACK_VALUE_MASK", "SAMPLES", "SAMPLE_BUFFERS", "IMPLEMENTATION_COLOR_READ_FORMAT", "IMPLEMENTATION_COLOR_READ_TYPE"];
    // Who made it stands in brackets.
    return names.map(function (name) { return name + " " + show(gl.getParameter(gl[name])).replace(/ \(.*\)/, "") + " " + error(gl); });
  },
  // The least that OpenGL ES 3.0 asks for (tables 6.28 to 6.35)
  "getParameter: the least that every implementation has": function (gl) {
    var least = { MAX_3D_TEXTURE_SIZE: 256, MAX_ARRAY_TEXTURE_LAYERS: 256, MAX_TEXTURE_SIZE: 2048, MAX_CUBE_MAP_TEXTURE_SIZE: 2048, MAX_RENDERBUFFER_SIZE: 2048, MAX_TEXTURE_LOD_BIAS: 2, MAX_DRAW_BUFFERS: 4, MAX_COLOR_ATTACHMENTS: 4, MAX_SAMPLES: 4, MAX_ELEMENT_INDEX: 16777215, MAX_ELEMENTS_INDICES: 1, MAX_ELEMENTS_VERTICES: 1, MAX_SERVER_WAIT_TIMEOUT: 0, MAX_CLIENT_WAIT_TIMEOUT_WEBGL: 0,
      MAX_VERTEX_ATTRIBS: 16, MAX_VERTEX_UNIFORM_COMPONENTS: 1024, MAX_VERTEX_UNIFORM_VECTORS: 256, MAX_VERTEX_UNIFORM_BLOCKS: 12, MAX_VERTEX_OUTPUT_COMPONENTS: 64, MAX_VERTEX_TEXTURE_IMAGE_UNITS: 16, MAX_FRAGMENT_UNIFORM_COMPONENTS: 896, MAX_FRAGMENT_UNIFORM_VECTORS: 224, MAX_FRAGMENT_UNIFORM_BLOCKS: 12, MAX_FRAGMENT_INPUT_COMPONENTS: 60, MAX_TEXTURE_IMAGE_UNITS: 16, MAX_PROGRAM_TEXEL_OFFSET: 7,
      MAX_UNIFORM_BUFFER_BINDINGS: 24, MAX_UNIFORM_BLOCK_SIZE: 16384, MAX_COMBINED_UNIFORM_BLOCKS: 24, MAX_COMBINED_VERTEX_UNIFORM_COMPONENTS: 50176, MAX_COMBINED_FRAGMENT_UNIFORM_COMPONENTS: 50048, MAX_VARYING_COMPONENTS: 60, MAX_VARYING_VECTORS: 15, MAX_COMBINED_TEXTURE_IMAGE_UNITS: 32, MAX_TRANSFORM_FEEDBACK_INTERLEAVED_COMPONENTS: 64, MAX_TRANSFORM_FEEDBACK_SEPARATE_ATTRIBS: 4, MAX_TRANSFORM_FEEDBACK_SEPARATE_COMPONENTS: 4 };
    var result = Object.keys(least).map(function (name) { var it = gl.getParameter(gl[name]); return name + " " + typeof it + " " + (it >= least[name]); });
    return result.concat(gl.getParameter(gl.MIN_PROGRAM_TEXEL_OFFSET) <= -8, gl.getParameter(gl.UNIFORM_BUFFER_OFFSET_ALIGNMENT) <= 256, error(gl));
  },
  "getParameter: limits that belong together": function (gl) {
    var ask = function (name) { return gl.getParameter(gl[name]); }, size = ask("MAX_UNIFORM_BLOCK_SIZE");
    return [ask("MAX_VERTEX_UNIFORM_COMPONENTS") === 4 * ask("MAX_VERTEX_UNIFORM_VECTORS"), ask("MAX_FRAGMENT_UNIFORM_COMPONENTS") === 4 * ask("MAX_FRAGMENT_UNIFORM_VECTORS"), ask("MAX_VARYING_COMPONENTS") === 4 * ask("MAX_VARYING_VECTORS"),
      ask("MAX_COMBINED_VERTEX_UNIFORM_COMPONENTS") >= ask("MAX_VERTEX_UNIFORM_BLOCKS") * size / 4 + ask("MAX_VERTEX_UNIFORM_COMPONENTS"), ask("MAX_COMBINED_FRAGMENT_UNIFORM_COMPONENTS") >= ask("MAX_FRAGMENT_UNIFORM_BLOCKS") * size / 4 + ask("MAX_FRAGMENT_UNIFORM_COMPONENTS"), ask("MAX_COLOR_ATTACHMENTS") === ask("MAX_DRAW_BUFFERS"), ask("MAX_COMBINED_UNIFORM_BLOCKS") <= ask("MAX_UNIFORM_BUFFER_BINDINGS")];
  },
  "extensions: what is part of WebGL 2 has none": function (gl) {
    return ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_frag_depth", "EXT_shader_texture_lod", "OES_element_index_uint", "OES_standard_derivatives", "OES_texture_float", "OES_texture_half_float", "OES_vertex_array_object", "WEBGL_depth_texture", "WEBGL_draw_buffers", "EXT_sRGB"].map(function (name) { return name + " " + gl.getExtension(name) + " " + (gl.getSupportedExtensions().indexOf(name) >= 0); });
  },
  "objects: each kind has its own": function (gl) {
    return ["Query", "Sampler", "TransformFeedback", "VertexArray"].map(function (name) {
      var it = gl["create" + name](), kind = "WebGL" + name + (name === "VertexArray" ? "Object" : ""), line = [show(it), it instanceof globalThis[kind], it instanceof WebGLObject, gl["is" + name](it), gl["is" + name](null), thrown(function () { gl["is" + name]({}); }), thrown(function () { new globalThis[kind](); })];
      gl["delete" + name](it);
      gl["delete" + name](it);
      gl["delete" + name](null);
      return name + ": " + line.concat(gl["is" + name](it), error(gl)).join(" ");
    }).concat((function () { var it = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), line = [show(it), it instanceof WebGLSync, gl.isSync(it), gl.isSync(null)]; gl.deleteSync(it); gl.deleteSync(it); gl.deleteSync(null); return "Sync: " + line.concat(gl.isSync(it), error(gl)).join(" "); })());
  },
  "objects: of another context, and after they are deleted": function (gl) {
    var other = newContext(), kinds = { Query: function (gl, it) { gl.beginQuery(gl.ANY_SAMPLES_PASSED, it); gl.endQuery(gl.ANY_SAMPLES_PASSED); }, Sampler: function (gl, it) { gl.bindSampler(0, it); }, TransformFeedback: function (gl, it) { gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, it); }, VertexArray: function (gl, it) { gl.bindVertexArray(it); } };
    return Object.keys(kinds).map(function (name) {
      var use = kinds[name], foreign = other["create" + name](), own = gl["create" + name](), line = [], all = function () { var first = error(gl); while (gl.getError()); return first; };
      use(other, foreign);
      line.push("is " + gl["is" + name](foreign) + " " + all());
      use(gl, foreign);
      line.push("use " + all());
      gl["delete" + name](foreign);
      line.push("delete " + all(), other["is" + name](foreign));
      use(gl, own);
      line.push("its own " + gl["is" + name](own) + " " + all());
      gl["delete" + name](own);
      use(gl, own);
      line.push("deleted " + gl["is" + name](own) + " " + all());
      return name + ": " + line.join(", ");
    });
  },
  "objects: a fence of another context, and after it is deleted": function (gl) {
    var foreign = newContext().fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), gone = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
    gl.deleteSync(gone);
    return [foreign, gone].map(function (it) {
      var line = [gl.isSync(it), error(gl), gl.clientWaitSync(it, 0, 0) === gl.WAIT_FAILED, error(gl), gl.getSyncParameter(it, gl.SYNC_STATUS), error(gl)];
      gl.waitSync(it, 0, -1); line.push(error(gl));
      gl.deleteSync(it); line.push(error(gl));
      return line.join(" ");
    });
  },
  "loseContext: every operation has its answer": function (gl) {
    var it = program(gl, "#version 300 es\nlayout(std140) uniform B { vec4 b; }; out vec4 c; void main() { c = b; gl_Position = b; }", "#version 300 es\nprecision mediump float; uniform uint u; out vec4 o; void main() { o = vec4(u); }"), at = gl.getUniformLocation(it, "u"), A = gl.ARRAY_BUFFER, T = gl.TEXTURE_3D, F = gl.FRAMEBUFFER, list = new Uint8Array(4), ints = new Int32Array(4), X = 0x83F0;
    var own = { buffer: gl.createBuffer(), texture: gl.createTexture(), query: gl.createQuery(), sampler: gl.createSampler(), sync: gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), feedback: gl.createTransformFeedback(), array: gl.createVertexArray() };
    gl.bindBuffer(A, own.buffer);
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, own.query);
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    var calls = {
      copyBufferSubData: [0, 0, -1, 0, 0], getBufferSubData: [A, 0, list], blitFramebuffer: [0, 0, 0, 0, 0, 0, 0, 0, -1, 0], framebufferTextureLayer: [F, 0, own.texture, 0, 0], invalidateFramebuffer: [0, [1]], invalidateSubFramebuffer: [0, [1], 0, 0, -1, 0], readBuffer: [0], getInternalformatParameter: [gl.RENDERBUFFER, gl.RGBA8, gl.SAMPLES], renderbufferStorageMultisample: [0, -1, 0, 1, 1],
      texStorage2D: [0, 0, 0, 0, 0], texStorage3D: [0, 0, 0, 0, 0, 0], texImage3D: [T, 0, 0, 1, 1, 1, 0, 0, 0, null], texSubImage3D: [T, 0, 0, 0, 0, 1, 1, 1, 0, 0, null], copyTexSubImage3D: [T, 0, 0, 0, 0, 0, 0, 1, 1], compressedTexImage3D: [T, 0, X, 4, 4, 1, 0, list], compressedTexSubImage3D: [T, 0, 0, 0, 0, 4, 4, 1, X, list], getFragDataLocation: [it, "o"],
      uniform1ui: [at, 1], uniform2ui: [at, 1, 1], uniform3ui: [at, 1, 1, 1], uniform4ui: [at, 1, 1, 1, 1], uniform1uiv: [at, []], uniform2uiv: [at, []], uniform3uiv: [at, []], uniform4uiv: [at, []], uniformMatrix3x2fv: [at, 0, []], uniformMatrix4x2fv: [at, 0, []], uniformMatrix2x3fv: [at, 0, []], uniformMatrix4x3fv: [at, 0, []], uniformMatrix2x4fv: [at, 0, []], uniformMatrix3x4fv: [at, 0, []],
      vertexAttribI4i: [99, 0, 0, 0, 0], vertexAttribI4iv: [99, []], vertexAttribI4ui: [99, 0, 0, 0, 0], vertexAttribI4uiv: [99, []], vertexAttribIPointer: [99, 0, 0, 0, 0], vertexAttribDivisor: [99, 0], drawArraysInstanced: [9, 0, 0, 0], drawElementsInstanced: [9, 0, 0, 0, 0], drawRangeElements: [9, 1, 0, 0, 0, 0], drawBuffers: [[1, 2]], clearBufferfv: [0, 0, []], clearBufferiv: [0, 0, []], clearBufferuiv: [0, 0, []], clearBufferfi: [0, 0, 0, 0],
      createQuery: [], deleteQuery: [own.query], isQuery: [own.query], beginQuery: [0, own.query], endQuery: [0], getQuery: [gl.ANY_SAMPLES_PASSED, gl.CURRENT_QUERY], getQueryParameter: [own.query, gl.QUERY_RESULT_AVAILABLE], createSampler: [], deleteSampler: [own.sampler], isSampler: [own.sampler], bindSampler: [99, own.sampler], samplerParameteri: [own.sampler, 0, 0], samplerParameterf: [own.sampler, 0, 0], getSamplerParameter: [own.sampler, gl.TEXTURE_WRAP_S],
      isSync: [own.sync], deleteSync: [own.sync], clientWaitSync: [own.sync, 0, 0], waitSync: [own.sync, 1, 0], getSyncParameter: [own.sync, gl.SYNC_STATUS], createTransformFeedback: [], deleteTransformFeedback: [own.feedback], isTransformFeedback: [own.feedback], bindTransformFeedback: [0, own.feedback], beginTransformFeedback: [99], endTransformFeedback: [], transformFeedbackVaryings: [it, ["c"], 0],
      getTransformFeedbackVarying: [it, 0], pauseTransformFeedback: [], resumeTransformFeedback: [], bindBufferBase: [0, 0, own.buffer], bindBufferRange: [0, 0, own.buffer, 0, 0], getIndexedParameter: [gl.UNIFORM_BUFFER_BINDING, 0], getUniformIndices: [it, ["u"]], getActiveUniforms: [it, [0], gl.UNIFORM_TYPE], getUniformBlockIndex: [it, "B"], getActiveUniformBlockParameter: [it, 0, gl.UNIFORM_BLOCK_BINDING],
      getActiveUniformBlockName: [it, 0], uniformBlockBinding: [it, 99, 0], createVertexArray: [], deleteVertexArray: [own.array], isVertexArray: [own.array], bindVertexArray: [own.array]
    };
    // What both versions have is in context.js one folder above. Chromium makes a fence even now, although it can be null.
    var missing = Object.getOwnPropertyNames(WebGL2RenderingContext.prototype).filter(function (name) {
      return typeof Object.getOwnPropertyDescriptor(WebGL2RenderingContext.prototype, name).value === "function" && !(name in calls) && !(name in WebGLRenderingContext.prototype) && ["texElementSubImage2D", "fenceSync"].indexOf(name) < 0;
    });
    gl.getExtension("WEBGL_lose_context").loseContext();
    gl.getError();
    return [Object.keys(calls).length, missing.join(), show(list)].concat(Object.keys(calls).map(function (name) {
      var answer = gl[name].apply(gl, calls[name]);
      return name + " " + show(answer) + " " + error(gl);
    }));
  }
});
