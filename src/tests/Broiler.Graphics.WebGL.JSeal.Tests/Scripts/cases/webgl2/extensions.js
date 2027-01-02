// Extensions that only WebGL 2 has, and what the others do there that they do not in WebGL 1 (M8-11).

var FULL = "#version 300 es\nvoid main() { gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), 0.5, 1.0); }";

function filling(gl, head, body) {
  var it = program(gl, FULL, "#version 300 es\nprecision highp float; precision highp int; precision highp sampler3D; precision highp sampler2DArray; " + head + " void main() { " + body + " }");
  gl.useProgram(it);
  return it;
}

var FLOATS = { R16F: ["RED", "HALF_FLOAT"], RG16F: ["RG", "HALF_FLOAT"], RGB16F: ["RGB", "HALF_FLOAT"], RGBA16F: ["RGBA", "HALF_FLOAT"], R32F: ["RED", "FLOAT"], RG32F: ["RG", "FLOAT"], RGB32F: ["RGB", "FLOAT"], RGBA32F: ["RGBA", "FLOAT"], R11F_G11F_B10F: ["RGB", "UNSIGNED_INT_10F_11F_11F_REV"], RGB9_E5: ["RGB", "UNSIGNED_INT_5_9_9_9_REV"] };
var OTHERS = { RGBA8: ["RGBA", "UNSIGNED_BYTE"], RGB8: ["RGB", "UNSIGNED_BYTE"], R8: ["RED", "UNSIGNED_BYTE"], RGBA: ["RGBA", "UNSIGNED_BYTE"], RGB: ["RGB", "UNSIGNED_BYTE"], LUMINANCE: ["LUMINANCE", "UNSIGNED_BYTE"], RGB10_A2: ["RGBA", "UNSIGNED_INT_2_10_10_10_REV"], SRGB8_ALPHA8: ["RGBA", "UNSIGNED_BYTE"], RGBA8_SNORM: ["RGBA", "BYTE"], RGBA8I: ["RGBA_INTEGER", "BYTE"] };
var LAYOUTS = Object.assign({}, FLOATS, OTHERS);

function textureOf(gl, name, size) {
  var it = gl.createTexture(), T = gl.TEXTURE_2D;
  gl.bindTexture(T, it);
  gl.texImage2D(T, 0, gl[name], size || 4, size || 4, 0, gl[LAYOUTS[name][0]], gl[LAYOUTS[name][1]], null);
  gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
  gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  return it;
}

function floats(gl, x, y) {
  var it = new Float32Array(4);
  gl.readPixels(x, y, 1, 1, gl.RGBA, gl.FLOAT, it);
  return Array.prototype.map.call(it, function (v) { return Math.round(v * 1000) / 1000; }).join();
}

Object.assign(cases, {
  // ---- colours with floating-point numbers ----------------------------------------------------------
  "EXT_color_buffer_float: what becomes possible with every format": function (gl) {
    var result = [], see = function (label) {
      Object.keys(FLOATS).forEach(function (name) {
        var own = textureOf(gl, name), line = [error(gl)], R = gl.RENDERBUFFER;
        framebuffer(gl, own);
        line.push(status(gl), "generateMipmap " + (gl.generateMipmap(gl.TEXTURE_2D), error(gl)));
        gl.bindRenderbuffer(R, gl.createRenderbuffer());
        gl.renderbufferStorage(R, gl[name], 4, 4);
        line.push("renderbuffer " + error(gl));
        gl.renderbufferStorageMultisample(R, 4, gl[name], 4, 4);
        var samples = gl.getInternalformatParameter(R, gl[name], gl.SAMPLES);
        line.push("with samples " + error(gl), samples && samples.length > 0 && samples[0] >= 4);
        gl.getError();
        if (status(gl) === "complete") {
          gl.clearBufferfv(gl.COLOR, 0, [-1.5, 2.25, 0.5, 7]);
          line.push(error(gl), floats(gl, 1, 1), gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_FORMAT) + "/" + gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_TYPE), [gl.RED_BITS, gl.GREEN_BITS, gl.ALPHA_BITS].map(function (bits) { return gl.getParameter(bits); }).join("/"));
          var type = FLOATS[name][1], all = type === "FLOAT" ? new Float32Array(4) : type === "HALF_FLOAT" ? new Uint16Array(4) : new Uint32Array(4);
          gl.readPixels(1, 1, 1, 1, gl[FLOATS[name][0]], gl[type], all);
          line.push(show(all), error(gl));
          gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
          line.push("bytes " + error(gl));
          gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.HALF_FLOAT, new Uint16Array(4));
          line.push("halves " + error(gl), gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE) === gl.FLOAT);
        }
        result.push(label + name + ": " + line.join(", "));
      });
    };
    see("without, ");
    gl.getExtension("EXT_color_buffer_half_float");
    see("halves, ");
    gl.getExtension("EXT_color_buffer_float");
    see("floats, ");
    gl.getExtension("OES_texture_float_linear");
    see("mixed, ");
    return result;
  },
  // A framebuffer that was not complete becomes so without being touched.
  "getExtension: framebuffers that wait for it": function (gl) {
    framebuffer(gl, textureOf(gl, "RGBA32F"));
    var result = [status(gl), (gl.clear(gl.COLOR_BUFFER_BIT), error(gl))];
    gl.getExtension("EXT_color_buffer_float");
    return result.concat(status(gl), (gl.clear(gl.COLOR_BUFFER_BIT), error(gl)));
  },
  "EXT_color_buffer_float: which formats can become which": function (gl) {
    gl.getExtension("EXT_color_buffer_float");
    var T = gl.TEXTURE_2D;
    return ["RGBA16F", "RG16F", "R32F", "RGBA32F", "R11F_G11F_B10F", "RGBA8"].map(function (source) {
      framebuffer(gl, textureOf(gl, source));
      return source + ": " + Object.keys(LAYOUTS).map(function (target) {
        gl.bindTexture(T, gl.createTexture());
        gl.copyTexImage2D(T, 0, gl[target], 0, 0, 4, 4, 0);
        var first = error(gl);
        textureOf(gl, target);
        gl.copyTexSubImage2D(T, 0, 0, 0, 0, 0, 4, 4);
        return target + " " + first + " " + error(gl);
      }).join(", ");
    });
  },
  "EXT_color_buffer_float: blits": function (gl) {
    gl.getExtension("EXT_color_buffer_float");
    var names = ["RGBA16F", "R32F", "RGBA32F", "R11F_G11F_B10F", "RGBA8", "RGBA8I"];
    return names.map(function (source) {
      var from = framebuffer(gl, textureOf(gl, source));
      if (source === "RGBA8I") gl.clearBufferiv(gl.COLOR, 0, [1, 2, 3, 4]); else gl.clearBufferfv(gl.COLOR, 0, [0.5, 2, 0.25, 1]);
      return source + ": " + names.map(function (target) {
        var to = framebuffer(gl, textureOf(gl, target));
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
        gl.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, gl.COLOR_BUFFER_BIT, gl.NEAREST);
        var problem = error(gl);
        gl.blitFramebuffer(0, 0, 4, 4, 0, 0, 2, 2, gl.COLOR_BUFFER_BIT, gl.LINEAR);
        var mixed = error(gl);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
        return target + " " + problem + " " + mixed + (problem === "ok" && /F/.test(target) ? " " + floats(gl, 3, 3) : "");
      }).join(", ");
    });
  },
  "EXT_color_buffer_float: several samples": function (gl) {
    gl.getExtension("EXT_color_buffer_float");
    var R = gl.RENDERBUFFER, own = gl.createRenderbuffer(), to = framebuffer(gl, textureOf(gl, "RGBA32F"));
    gl.bindRenderbuffer(R, own);
    gl.renderbufferStorageMultisample(R, 4, gl.RGBA32F, 4, 4);
    framebuffer(gl, own);
    gl.clearBufferfv(gl.COLOR, 0, [5, -5, 0.5, 1]);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to);
    gl.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    var result = [status(gl), error(gl)];
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
    return result.concat(floats(gl, 1, 1), error(gl));
  },
  "EXT_color_buffer_float: several colours, and what becomes of them": function (gl) {
    gl.getExtension("EXT_color_buffer_float");
    framebuffer(gl, textureOf(gl, "RGBA32F"));
    [["RGBA8", 1], ["R16F", 2]].forEach(function (it) { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + it[1], gl.TEXTURE_2D, textureOf(gl, it[0]), 0); });
    gl.drawBuffers([gl.COLOR_ATTACHMENT0, gl.COLOR_ATTACHMENT1, gl.COLOR_ATTACHMENT2]);
    gl.viewport(0, 0, 4, 4);
    filling(gl, "layout(location = 0) out vec4 a; layout(location = 1) out vec4 b; layout(location = 2) out vec4 c;", "a = b = c = vec4(3, -3, 0.5, 2);");
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [status(gl), error(gl), floats(gl, 1, 1)];
    gl.readBuffer(gl.COLOR_ATTACHMENT1);
    result.push(pixel(gl, 1, 1).join());
    gl.readBuffer(gl.COLOR_ATTACHMENT2);
    return result.concat(floats(gl, 1, 1), error(gl));
  },
  "drawingBufferStorage: half floats": function (gl) {
    var result = [(gl.drawingBufferStorage(gl.RGBA16F, 8, 8), error(gl)), gl.drawingBufferFormat === gl.RGBA8];
    gl.getExtension("EXT_color_buffer_float");
    gl.drawingBufferStorage(gl.RGBA16F, 6, 5);
    result.push(error(gl), gl.drawingBufferFormat === gl.RGBA16F, gl.drawingBufferWidth, gl.drawingBufferHeight, gl.getParameter(gl.RED_BITS), floats(gl, 1, 1));
    gl.clearColor(5, -1, 0.5, 2);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(floats(gl, 1, 1), (gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4)), error(gl)), gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_TYPE) === gl.HALF_FLOAT);
    [gl.SRGB8_ALPHA8, gl.RGBA32F, gl.R16F, gl.RGBA8].forEach(function (format) { gl.drawingBufferStorage(format, 4, 4); result.push(error(gl)); });
    return result.concat(pixel(gl, 1, 1).join(), error(gl));
  },

  // ---- blocks ---------------------------------------------------------------------------------------
  "compressed formats: fixed storage, layers and a third dimension": function (gl) {
    var families = { WEBGL_compressed_texture_s3tc: [0x83F0, 4, 4, 8], WEBGL_compressed_texture_s3tc_srgb: [0x8C4F, 4, 4, 16], EXT_texture_compression_bptc: [0x8E8C, 4, 4, 16], EXT_texture_compression_rgtc: [0x8DBB, 4, 4, 8], WEBGL_compressed_texture_astc: [0x93B1, 5, 4, 16] }, T = gl.TEXTURE_2D;
    return Object.keys(families).map(function (name) {
      var it = families[name], X = it[0], line = [], fresh = function (target) { gl.bindTexture(target, gl.createTexture()); }, bytes = function (width, height, depth) { return new Uint8Array(Math.ceil(width / it[1]) * Math.ceil(height / it[2]) * it[3] * depth); };
      fresh(T);
      gl.texStorage2D(T, 1, X, 8, 8);
      line.push("before " + error(gl));
      gl.getExtension(name);
      line.push([[1, 1, 1], [1, 2, 2], [1, 3, 3], [1, 4, 4], [3, 4, 4], [1, 5, 4], [2, 6, 6], [3, 12, 12], [5, 12, 12], [1, 10, 8], [1, 4, 6]].map(function (size) { fresh(T); gl.texStorage2D(T, size[0], X, size[1], size[2]); return size.join("/") + " " + error(gl); }).join(", "));
      ["TEXTURE_3D", "TEXTURE_2D_ARRAY"].forEach(function (target) {
        var V = gl[target], W = it[1] * 4;
        fresh(V);
        gl.compressedTexImage3D(V, 0, X, W, 8, 2, 0, bytes(W, 8, 2));
        line.push(target + " image " + error(gl));
        gl.compressedTexSubImage3D(V, 0, 0, 0, 1, it[1], it[2], 1, X, bytes(it[1], it[2], 1));
        line.push("a part " + error(gl));
        fresh(V);
        gl.texStorage3D(V, 1, X, W, 8, 2);
        line.push("storage " + error(gl));
        gl.compressedTexSubImage3D(V, 0, it[1], 0, 1, it[1], it[2], 1, X, bytes(it[1], it[2], 1));
        line.push("a part " + error(gl));
      });
      return name + ": " + line.join(", ");
    });
  },

  // ---- many draws -----------------------------------------------------------------------------------
  // All of them together have to fit into the buffer that captures the vertices. If they do not, nothing is captured, and the
  // next draw has all the room.
  "WEBGL_multi_draw: with transform feedback": function (gl) {
    var ext = gl.getExtension("WEBGL_multi_draw"), T = gl.TRANSFORM_FEEDBACK_BUFFER, P = gl.POINTS, U = gl.UNSIGNED_BYTE, result = [];
    var it = gl.createProgram();
    gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, "#version 300 es\n#extension GL_ANGLE_multi_draw : require\nout float number; void main() { number = float(gl_DrawID * 100 + gl_VertexID * 10 + gl_InstanceID); gl_Position = vec4(0); gl_PointSize = 1.0; }"));
    gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, "#version 300 es\nvoid main() { }"));
    gl.transformFeedbackVaryings(it, ["number"], gl.INTERLEAVED_ATTRIBS);
    gl.linkProgram(it);
    gl.useProgram(it);
    gl.bindBufferBase(T, 0, gl.createBuffer());
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    var play = function (label, draw) {
      gl.bufferData(T, 24, gl.STATIC_READ);
      gl.beginTransformFeedback(P);
      draw();
      result.push(label + ": " + error(gl));
      gl.endTransformFeedback();
      var numbers = new Float32Array(6);
      gl.getBufferSubData(T, 0, numbers);
      result.push(show(numbers));
    };
    play("six", function () { ext.multiDrawArraysWEBGL(P, [0, 5, 3], 0, [2, 1, 3], 0, 3); });
    play("seven", function () { ext.multiDrawArraysWEBGL(P, [0, 5, 3], 0, [2, 1, 4], 0, 3); });
    play("seven, and then one", function () { ext.multiDrawArraysWEBGL(P, [0, 5, 3], 0, [2, 1, 4], 0, 3); result.push(error(gl)); gl.drawArrays(P, 7, 1); });
    play("seven, and then six", function () { ext.multiDrawArraysWEBGL(P, [0, 5, 3], 0, [2, 1, 4], 0, 3); result.push(error(gl)); gl.drawArrays(P, 1, 6); });
    play("with instances", function () { ext.multiDrawArraysInstancedWEBGL(P, [1, 2], 0, [1, 2], 0, [2, 2], 0, 2); });
    play("another mode", function () { ext.multiDrawArraysWEBGL(gl.LINES, [0], 0, [2], 0, 1); });
    play("indices", function () { ext.multiDrawElementsWEBGL(P, [1], 0, U, [0], 0, 1); });
    return result.concat(error(gl));
  },

  // ---- OES_draw_buffers_indexed ---------------------------------------------------------------------
  "OES_draw_buffers_indexed: what is set, and what is wrong": function (gl) {
    var ext = gl.getExtension("OES_draw_buffers_indexed"), most = gl.getParameter(gl.MAX_DRAW_BUFFERS), result = [], B = gl.BLEND;
    var ask = function (index) { return ["BLEND_EQUATION_RGB", "BLEND_EQUATION_ALPHA", "BLEND_SRC_RGB", "BLEND_SRC_ALPHA", "BLEND_DST_RGB", "BLEND_DST_ALPHA", "COLOR_WRITEMASK"].map(function (name) { var it = gl.getIndexedParameter(gl[name], index); return show(it) + " " + error(gl); }).join(", "); };
    var first = function () { return [gl.BLEND_EQUATION_RGB, gl.BLEND_SRC_RGB, gl.BLEND_DST_RGB, gl.COLOR_WRITEMASK, B].map(function (name) { return show(gl.getParameter(name)); }).join() + " " + gl.isEnabled(B); };
    var play = function (name) { var args = Array.prototype.slice.call(arguments, 1); ext[name].apply(ext, args); result.push(name + " " + args.map(function (it) { return it === most ? "most" : it; }).join() + ": " + error(gl)); };
    result.push(ask(0), ask(most - 1), ask(most), ask(-1));
    play("enableiOES", B, 1);
    play("enableiOES", B, most);
    play("enableiOES", gl.DITHER, 0);
    play("enableiOES", gl.DITHER, most);
    play("disableiOES", B, -1);
    play("disableiOES", gl.SCISSOR_TEST, 1);
    result.push(first());
    play("enableiOES", B, 0);
    result.push(first());
    play("disableiOES", B, 0);
    result.push(first());
    play("blendEquationiOES", 1, gl.MAX);
    play("blendEquationiOES", most, gl.MAX);
    play("blendEquationiOES", 0, 7);
    play("blendEquationiOES", most, 7);
    play("blendEquationSeparateiOES", 2, gl.MIN, gl.FUNC_SUBTRACT);
    play("blendEquationSeparateiOES", 2, gl.MIN, 1);
    play("blendEquationSeparateiOES", 2, 1, gl.MIN);
    play("blendEquationSeparateiOES", most, gl.MIN, gl.MIN);
    play("blendFunciOES", 1, gl.ONE, gl.SRC_ALPHA);
    play("blendFunciOES", 1, gl.CONSTANT_COLOR, gl.CONSTANT_ALPHA);
    play("blendFunciOES", 1, gl.CONSTANT_ALPHA, gl.ONE_MINUS_CONSTANT_COLOR);
    play("blendFunciOES", most, gl.ONE, gl.ONE);
    play("blendFunciOES", 1, 7, gl.ONE);
    play("blendFunciOES", most, 7, gl.ONE);
    play("blendFuncSeparateiOES", 2, gl.ONE, gl.ZERO, gl.DST_ALPHA, gl.SRC_COLOR);
    play("blendFuncSeparateiOES", 2, gl.CONSTANT_COLOR, gl.ZERO, gl.CONSTANT_ALPHA, gl.SRC_COLOR);
    play("blendFuncSeparateiOES", 2, gl.ONE, gl.ZERO, gl.ONE, 7);
    play("blendFuncSeparateiOES", 2, gl.CONSTANT_COLOR, gl.CONSTANT_ALPHA, gl.ONE, gl.ONE);
    play("blendFuncSeparateiOES", most, gl.ONE, gl.ONE, gl.ONE, gl.ONE);
    play("colorMaskiOES", 1, true, false, true, false);
    play("colorMaskiOES", most, true, true, true, true);
    result.push(ask(1), ask(2), first());
    // Without a number, all change.
    gl.blendFunc(gl.ONE, gl.ONE);
    gl.colorMask(false, true, true, true);
    gl.blendEquation(gl.FUNC_ADD);
    result.push(ask(0), ask(1), ask(2));
    return result.concat(gl.getIndexedParameter(B, 0), error(gl), gl.getIndexedParameter(gl.BLEND_COLOR, 0), error(gl));
  },
  "OES_draw_buffers_indexed: drawing": function (gl) {
    var ext = gl.getExtension("OES_draw_buffers_indexed"), C = gl.COLOR_ATTACHMENT0, result = [];
    framebuffer(gl);
    for (var i = 0; i < 3; i++) gl.framebufferRenderbuffer(gl.FRAMEBUFFER, C + i, gl.RENDERBUFFER, renderbuffer(gl, gl.RGBA8));
    gl.drawBuffers([C, C + 1, C + 2]);
    filling(gl, "layout(location = 0) out vec4 a; layout(location = 1) out vec4 b; layout(location = 2) out vec4 c;", "a = b = c = vec4(0.2, 0.4, 0.6, 1);");
    var see = function (label) { var problem = error(gl); result.push(label + ": " + problem + " " + [0, 1, 2].map(function (i) { gl.readBuffer(C + i); return pixel(gl, 1, 1).join(); }).join(" ")); };
    gl.clearColor(0.5, 0.5, 0.5, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    ext.enableiOES(gl.BLEND, 1);
    ext.blendFunciOES(1, gl.ONE, gl.ONE);
    ext.enableiOES(gl.BLEND, 2);
    ext.blendEquationiOES(2, gl.MAX);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    see("one is replaced, one is a sum, one is the greatest");
    ext.colorMaskiOES(0, false, false, false, false);
    ext.colorMaskiOES(1, true, false, false, true);
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    see("masks count for clear");
    gl.clearBufferfv(gl.COLOR, 1, [0, 0, 0, 0]);
    see("and for clearBuffer");
    // What the layer does for itself may not change the masks.
    gl.bindRenderbuffer(gl.RENDERBUFFER, gl.createRenderbuffer());
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA8, 4, 4);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);
    see("after a new renderbuffer");
    gl.colorMask(true, true, true, true);
    gl.clear(gl.COLOR_BUFFER_BIT);
    see("all masks at once");
    gl.disable(gl.BLEND);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    see("no blending at all");
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    ext.blendEquationiOES(0, gl.FUNC_REVERSE_SUBTRACT);
    ext.blendEquationSeparateiOES(1, gl.MIN, gl.FUNC_ADD);
    ext.blendEquationiOES(2, gl.FUNC_ADD);
    ext.blendFuncSeparateiOES(2, gl.DST_ALPHA, gl.ZERO, gl.ZERO, gl.ONE);
    gl.clearColor(0.5, 0.5, 0.5, 0.5);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    see("one is taken away, one is the least with the sum of both alphas, one is multiplied with the old alpha");
    ext.blendFunciOES(2, gl.ZERO, gl.ONE);
    ext.disableiOES(gl.BLEND, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    see("one is replaced again, one is as before, one stays");
    return result;
  },
  // The constant colour for one and the constant alpha for another
  "OES_draw_buffers_indexed: constants, and outputs that are missing": function (gl) {
    var ext = gl.getExtension("OES_draw_buffers_indexed"), C = gl.COLOR_ATTACHMENT0, result = [], play = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + ": " + error(gl)); };
    framebuffer(gl);
    for (var i = 0; i < 2; i++) gl.framebufferRenderbuffer(gl.FRAMEBUFFER, C + i, gl.RENDERBUFFER, renderbuffer(gl, gl.RGBA8));
    gl.drawBuffers([C, C + 1]);
    filling(gl, "layout(location = 0) out vec4 a; layout(location = 1) out vec4 b;", "a = b = vec4(1);");
    gl.enable(gl.BLEND);
    ext.blendFunciOES(0, gl.CONSTANT_COLOR, gl.ONE);
    ext.blendFunciOES(1, gl.CONSTANT_ALPHA, gl.ONE);
    play("both");
    ext.disableiOES(gl.BLEND, 1);
    play("one does not blend");
    ext.enableiOES(gl.BLEND, 1);
    gl.drawBuffers([C]);
    play("one is not drawn into");
    gl.drawBuffers([C, C + 1]);
    ext.colorMaskiOES(1, false, false, false, false);
    play("one lets nothing through");
    ext.blendFuncSeparateiOES(0, gl.ONE, gl.ONE, gl.CONSTANT_COLOR, gl.ONE);
    play("a factor for alpha");
    gl.disable(gl.BLEND);
    filling(gl, "layout(location = 0) out vec4 a;", "a = vec4(1);");
    play("no output for one that lets nothing through");
    ext.colorMaskiOES(1, true, false, false, false);
    play("and for one that does");
    return result;
  }
});
