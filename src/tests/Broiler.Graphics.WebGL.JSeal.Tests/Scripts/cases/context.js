// The context itself: its attributes, its drawing buffer, and what is left when it is lost (M3-10, M3-11).

Object.assign(cases, {
  "getContextAttributes: what the page asked for": function (gl) {
    return [{}, { alpha: false }, { depth: false }, { stencil: true }, { depth: false, stencil: true }, { antialias: true }, { premultipliedAlpha: false }, { preserveDrawingBuffer: false }].map(function (asked) {
      var it = newContext(asked).getContextAttributes();
      return JSON.stringify(asked) + " " + ["alpha", "antialias", "depth", "premultipliedAlpha", "preserveDrawingBuffer", "stencil"].map(function (name) { return it[name]; }).join();
    });
  },
  "getContextAttributes: a copy": function (gl) {
    var it = gl.getContextAttributes();
    it.alpha = false;
    return [gl.getContextAttributes().alpha, it !== gl.getContextAttributes(), Object.getPrototypeOf(it) === Object.prototype, Object.keys(it).filter(function (name) { return name !== "xrCompatible"; }).join(), it.powerPreference, it.failIfMajorPerformanceCaveat, it.desynchronized, error(gl)];
  },
  "drawing buffer: without alpha": function (gl) {
    gl = newContext({ alpha: false });
    gl.clearColor(0.2, 0.4, 0.6, 0.8);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var result = [pixel(gl, 1, 1).join(), gl.getParameter(gl.ALPHA_BITS), gl.drawingBufferFormat, error(gl)];
    // Blending takes the alpha that is there for 1.
    ready(gl);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ZERO, gl.DST_ALPHA);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(pixel(gl, 1, 1).join());
    texture(gl);
    gl.copyTexImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 0, 0, 1, 1, 0);
    return result.concat(error(gl));
  },
  "drawing buffer: without depth and stencil": function (gl) {
    return [{ depth: false, stencil: false }, { depth: true, stencil: false }, { depth: false, stencil: true }].map(function (attributes) {
      gl = newContext(attributes);
      ready(gl);
      gl.enable(gl.DEPTH_TEST);
      gl.enable(gl.STENCIL_TEST);
      gl.depthFunc(gl.NEVER);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      var depth = pixel(gl, 1, 1).join();
      gl.depthFunc(gl.ALWAYS);
      gl.stencilFunc(gl.NEVER, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return JSON.stringify(attributes) + " " + [depth, pixel(gl, 1, 1).join(), gl.getParameter(gl.DEPTH_BITS) > 0, gl.getParameter(gl.STENCIL_BITS), error(gl)].join(" ");
    });
  },
  "drawing buffer: smooth edges": function (gl) {
    return [true, false].map(function (isSmooth) {
      gl = newContext({ antialias: isSmooth });
      ready(gl);
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1]), gl.STATIC_DRAW);
      gl.enable(gl.SCISSOR_TEST);
      gl.scissor(0, 0, 8, 7);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      var all = new Uint8Array(256), copied = new Uint8Array(256), between = 0, samples = [gl.getParameter(gl.SAMPLES) > 1, gl.getParameter(gl.SAMPLE_BUFFERS)].join(" ");
      gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, all);
      for (var i = 0; i < 256; i += 4) if (all[i] > 0 && all[i] < 255) between++;
      // A copy has the same pixels as reading, and the scissor box changes neither.
      var own = texture(gl);
      gl.copyTexImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 0, 0, 8, 8, 0);
      framebuffer(gl, own);
      gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, copied);
      return [isSmooth, between > 3, samples, gl.getParameter(gl.SAMPLES), Array.prototype.join.call(all) === Array.prototype.join.call(copied), pixel(gl, 0, 0)[0], pixel(gl, 0, 7)[0], error(gl)].join(" ");
    });
  },
  // To read from it, all samples of a pixel become one. The scissor box of the page must not get in the way.
  "drawing buffer: smooth edges and a scissor box": function (gl) {
    return [true, false].map(function (isSmooth) {
      gl = newContext({ antialias: isSmooth });
      var all = function () { var list = new Uint8Array(256), text = ""; gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, list); for (var i = 0; i < 256; i += 36) text += list[i] ? 1 : 0; return text; };
      gl.clearColor(1, 1, 1, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      var result = [isSmooth, all()];
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.enable(gl.SCISSOR_TEST);
      gl.scissor(2, 2, 3, 3);
      result.push(all());
      gl.clearColor(1, 1, 1, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      result.push(all(), gl.isEnabled(gl.SCISSOR_TEST));
      gl.disable(gl.SCISSOR_TEST);
      gl.clear(gl.COLOR_BUFFER_BIT);
      return result.concat(all(), error(gl)).join(" ");
    });
  },
  "drawing buffer: another size": function (gl) {
    return [[5, 3], [1, 1], [0, 0], [300, 2]].map(function (size) {
      gl = newContext({}, size[0], size[1]);
      return size.join("x") + " " + [gl.drawingBufferWidth, gl.drawingBufferHeight, show(gl.getParameter(gl.VIEWPORT)), show(gl.getParameter(gl.SCISSOR_BOX))].join(" ");
    });
  },
  "drawingBufferStorage: a new and empty drawing buffer": function (gl) {
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var frame = framebuffer(gl, texture(gl, 1, 1)), it = renderbuffer(gl, gl.RGBA4);
    gl.drawingBufferStorage(0x8058, 4, 5);
    var result = [error(gl), gl.drawingBufferWidth, gl.drawingBufferHeight, gl.drawingBufferFormat, show(gl.getParameter(gl.VIEWPORT)), gl.getParameter(gl.FRAMEBUFFER_BINDING) === frame, gl.getParameter(gl.RENDERBUFFER_BINDING) === it, status(gl)];

    // This goes into the page's own framebuffer, and not into the new drawing buffer.
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(pixel(gl, 0, 0).join());
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    result.push(pixel(gl, 1, 1).join());
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawingBufferStorage(0x8058, 4, 5);
    result.push(pixel(gl, 1, 1).join(), error(gl));

    // What was bound is still there, for the driver as well.
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA4, 2, 2);
    framebuffer(gl, it);
    gl.clearColor(0.2, 0.4, 0.6, 0.8);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(status(gl), pixel(gl, 1, 1).join(), gl.getRenderbufferParameter(gl.RENDERBUFFER, gl.RENDERBUFFER_WIDTH));
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
    return result.concat(pixel(gl, 3, 4).join(), error(gl));
  },
  "drawingBufferStorage: what is wrong": function (gl) {
    var large = gl.getParameter(gl.MAX_RENDERBUFFER_SIZE);
    var list = { format: [0, 4, 4], RGB8: [0x8051, 4, 4], RGBA: [gl.RGBA, 4, 4], width: [0x8058, large + 1, 4], height: [0x8058, 4, large + 1], negative: [0x8058, -1, 4], nothing: [0x8058, 0, 4], "format and width": [0, large + 1, 4], sRGB: [0x8C43, 4, 4], float: [0x881A, 4, 4] };
    var result = each(gl, "drawingBufferStorage", list).concat(gl.drawingBufferWidth, gl.drawingBufferHeight, each(gl, "drawingBufferStorage", { "as wide as possible": [0x8058, large, 1] }), gl.drawingBufferWidth === large,
      each(gl, "drawingBufferStorage", { "as high as possible": [0x8058, 1, large] }), gl.drawingBufferHeight === large);
    gl = newContext({ alpha: false });
    return result.concat("without alpha", each(gl, "drawingBufferStorage", { good: [0x8058, 4, 4], format: [0, 4, 4], width: [0x8058, large + 1, 4] }));
  },

  // ---- lost --------------------------------------------------------------------------------------------------

  "loseContext: the error comes once": function (gl) {
    var ext = gl.getExtension("WEBGL_lose_context");
    gl.enable(0);
    ext.restoreContext();
    var result = [gl.isContextLost(), error(gl), error(gl), error(gl)];
    gl.enable(0);
    ext.loseContext();
    result.push(gl.isContextLost(), error(gl), error(gl));
    gl.enable(0);
    result.push(error(gl));
    ext.loseContext();
    result.push(error(gl), error(gl));
    // It can only come back after the page has heard of the loss.
    ext.restoreContext();
    return result.concat(error(gl), gl.isContextLost());
  },
  "loseContext: every operation has its answer": function (gl) {
    var it = ready(gl), at = gl.getUniformLocation(it, "colour"), own = { buffer: gl.getParameter(gl.ARRAY_BUFFER_BINDING), frame: framebuffer(gl, texture(gl, 1, 1)), texture: texture(gl, 1, 1), renderbuffer: renderbuffer(gl, gl.RGBA4), shader: gl.getAttachedShaders(it)[0] };
    var ext = gl.getExtension("WEBGL_lose_context"), list = new Uint8Array(4), T = gl.TEXTURE_2D, F = gl.FRAMEBUFFER, R = gl.RENDERBUFFER, C = gl.COLOR_ATTACHMENT0, A = gl.ARRAY_BUFFER, X = 0x83F0;
    var calls = {
      getContextAttributes: [], isContextLost: [], getSupportedExtensions: [], getExtension: ["WEBGL_lose_context"], drawingBufferStorage: [0x8058, 1, 1], activeTexture: [0], attachShader: [it, own.shader], bindAttribLocation: [it, 0, "gl_"], bindBuffer: [0, own.buffer], bindFramebuffer: [0, own.frame],
      bindRenderbuffer: [0, own.renderbuffer], bindTexture: [0, own.texture], blendColor: [0, 0, 0, 0], blendEquation: [0], blendEquationSeparate: [0, 0], blendFunc: [2, 2], blendFuncSeparate: [2, 2, 2, 2], bufferData: [A, 1, 0], bufferSubData: [A, 0, list], checkFramebufferStatus: [F], clear: [1], clearColor: [0, 0, 0, 0],
      clearDepth: [0], clearStencil: [0], colorMask: [0, 0, 0, 0], compileShader: [own.shader], compressedTexImage2D: [T, 0, X, 4, 4, 0, list], compressedTexSubImage2D: [T, 0, 0, 0, 4, 4, X, list], copyTexImage2D: [T, 0, 0, 0, 0, 1, 1, 0], copyTexSubImage2D: [T, 0, 0, 0, 0, 0, 1, 1], createBuffer: [], createFramebuffer: [], createProgram: [],
      createRenderbuffer: [], createShader: [gl.VERTEX_SHADER], createTexture: [], cullFace: [0], deleteBuffer: [own.buffer], deleteFramebuffer: [own.frame], deleteProgram: [it], deleteRenderbuffer: [own.renderbuffer], deleteShader: [own.shader], deleteTexture: [own.texture], depthFunc: [0], depthMask: [0], depthRange: [1, 0], detachShader: [it, own.shader],
      disable: [0], disableVertexAttribArray: [99], drawArrays: [9, 0, 3], drawElements: [9, 0, 0, 0], enable: [0], enableVertexAttribArray: [99], finish: [], flush: [], framebufferRenderbuffer: [F, C, R, own.renderbuffer], framebufferTexture2D: [F, C, T, own.texture, 0], frontFace: [0], generateMipmap: [0], getActiveAttrib: [it, 0],
      getActiveUniform: [it, 0], getAttachedShaders: [it], getAttribLocation: [it, "position"], getBufferParameter: [A, gl.BUFFER_SIZE], getFramebufferAttachmentParameter: [F, C, 0], getParameter: [gl.VIEWPORT], getProgramInfoLog: [it], getProgramParameter: [it, gl.LINK_STATUS], getRenderbufferParameter: [R, 0], getShaderInfoLog: [own.shader],
      getShaderParameter: [own.shader, gl.SHADER_TYPE], getShaderPrecisionFormat: [0, 0], getShaderSource: [own.shader], getTexParameter: [T, 0], getUniform: [it, at], getUniformLocation: [it, "colour"], getVertexAttrib: [0, 0], getVertexAttribOffset: [0, 0], hint: [0, 0], isBuffer: [own.buffer], isEnabled: [gl.DITHER], isFramebuffer: [own.frame],
      isProgram: [it], isRenderbuffer: [own.renderbuffer], isShader: [own.shader], isTexture: [own.texture], lineWidth: [0], linkProgram: [it], pixelStorei: [0, 0], polygonOffset: [0, 0], readPixels: [0, 0, 1, 1, 0, 0, list], renderbufferStorage: [R, 0, 1, 1], sampleCoverage: [0, 0], scissor: [0, 0, -1, 0], shaderSource: [own.shader, ""], stencilFunc: [0, 0, 0],
      stencilFuncSeparate: [0, 0, 0, 0], stencilMask: [0], stencilMaskSeparate: [0, 0], stencilOp: [1, 1, 1], stencilOpSeparate: [0, 0, 0, 0], texImage2D: [0, 0, 0, 1, 1, 0, 0, 0, null], texParameterf: [0, 0, 0], texParameteri: [0, 0, 0], texSubImage2D: [0, 0, 0, 0, 1, 1, 0, 0, null], uniform1f: [at, 1], uniform2f: [at, 1, 1], uniform3f: [at, 1, 1, 1],
      uniform4f: [at, 1, 1, 1, 1], uniform1i: [at, 1], uniform2i: [at, 1, 1], uniform3i: [at, 1, 1, 1], uniform4i: [at, 1, 1, 1, 1], uniform1fv: [at, []], uniform2fv: [at, []], uniform3fv: [at, []], uniform4fv: [at, []], uniform1iv: [at, []], uniform2iv: [at, []], uniform3iv: [at, []], uniform4iv: [at, []], uniformMatrix2fv: [at, true, []],
      uniformMatrix3fv: [at, true, []], uniformMatrix4fv: [at, true, []], useProgram: [it], validateProgram: [it], vertexAttrib1f: [99, 0], vertexAttrib2f: [99, 0, 0], vertexAttrib3f: [99, 0, 0, 0], vertexAttrib4f: [99, 0, 0, 0, 0], vertexAttrib1fv: [99, []], vertexAttrib2fv: [99, []], vertexAttrib3fv: [99, []], vertexAttrib4fv: [99, []],
      vertexAttribPointer: [0, 0, 0, 0, 0, 0], viewport: [0, 0, -1, 0]
    };
    var missing = Object.getOwnPropertyNames(WebGLRenderingContext.prototype).filter(function (name) {
      return typeof Object.getOwnPropertyDescriptor(WebGLRenderingContext.prototype, name).value === "function" && !(name in calls) && ["constructor", "getError", "texElementSubImage2D"].indexOf(name) < 0;
    });
    ext.loseContext();
    gl.getError();
    return [Object.keys(calls).length, missing.join(), gl.drawingBufferWidth, gl.drawingBufferHeight, Array.prototype.join.call(list)].concat(Object.keys(calls).map(function (name) {
      var answer = gl[name].apply(gl, calls[name]);
      return name + " " + show(answer) + " " + error(gl);
    }));
  },
  "loseContext: arguments still have to be right": function (gl) {
    gl.getExtension("WEBGL_lose_context").loseContext();
    gl.getError();
    return [thrown(function () { gl.bindBuffer(gl.ARRAY_BUFFER, {}); }), thrown(function () { gl.clear(); }), thrown(function () { gl.useProgram(1); }), thrown(function () { gl.uniform1fv(null, 1); }), gl.createShader(0), error(gl)];
  },
  "loseContext: extensions do nothing any more": function (gl) {
    var instanced = gl.getExtension("ANGLE_instanced_arrays"), arrays = gl.getExtension("OES_vertex_array_object"), buffers = gl.getExtension("WEBGL_draw_buffers"), shaders = gl.getExtension("WEBGL_debug_shaders"), own = arrays.createVertexArrayOES();
    gl.getExtension("WEBGL_lose_context").loseContext();
    gl.getError();
    instanced.drawArraysInstancedANGLE(9, 0, 0, 0);
    instanced.drawElementsInstancedANGLE(9, 0, 0, 0, 0);
    instanced.vertexAttribDivisorANGLE(99, 0);
    arrays.bindVertexArrayOES(own);
    arrays.deleteVertexArrayOES(own);
    buffers.drawBuffersWEBGL([1]);
    return [show(arrays.createVertexArrayOES()), arrays.isVertexArrayOES(own), error(gl)];
  }
});
