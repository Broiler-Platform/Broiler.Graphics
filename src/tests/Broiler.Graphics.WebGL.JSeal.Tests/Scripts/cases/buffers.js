// Buffers for vertices and indices, vertex attributes, and drawing from them (M3-4, M3-5).

Object.assign(cases, {
  // ---- buffers -------------------------------------------------------------------------------------------

  // A buffer holds vertices or indices, and never changes from one to the other (6.1).
  "bindBuffer: one target for life": function (gl) {
    var vertices = gl.createBuffer(), indices = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, vertices);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    return [error(gl)].concat(each(gl, "bindBuffer", { "vertices as indices": [gl.ELEMENT_ARRAY_BUFFER, vertices], "indices as vertices": [gl.ARRAY_BUFFER, indices], "a wrong target": [gl.TEXTURE_2D, vertices] }),
      gl.getParameter(gl.ARRAY_BUFFER_BINDING) === vertices, gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING) === indices);
  },
  "bufferSubData: replaces a part": function (gl) {
    ready(gl);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([9, 9, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.bufferSubData(gl.ARRAY_BUFFER, 0, new Float32Array([-1, -1]));
    var result = [drawn(gl)];
    gl.bufferSubData(gl.ARRAY_BUFFER, 8, new Float32Array([0, 9, 9, 0]).subarray(1, 2));
    gl.bufferSubData(gl.ARRAY_BUFFER, 8, new Float32Array([3]).buffer);
    gl.bufferSubData(gl.ARRAY_BUFFER, 24, new Uint8Array(0));
    return result.concat(error(gl), drawn(gl));
  },
  "bufferSubData: what is wrong": function (gl) {
    var data = new Uint8Array(8), list = { good: [gl.ARRAY_BUFFER, 0, data], end: [gl.ARRAY_BUFFER, 1, data], negative: [gl.ARRAY_BUFFER, -1, data], far: [gl.ARRAY_BUFFER, 4294967296, data], target: [0, 0, data], "target and offset": [0, -1, data] };
    var result = each(gl, "bufferSubData", list);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    result.push("empty", error(gl));
    result = result.concat(each(gl, "bufferSubData", list));
    gl.bufferData(gl.ARRAY_BUFFER, 8, gl.STATIC_DRAW);
    return result.concat(each(gl, "bufferSubData", list), thrown(function () { gl.bufferSubData(gl.ARRAY_BUFFER, 0, null); }), thrown(function () { gl.bufferSubData(gl.ARRAY_BUFFER, 0, 8); }), error(gl));
  },
  "bufferData: with a size, everything is zero": function (gl) {
    var it = program(gl, "attribute vec4 a; varying vec4 v; attribute vec2 position; void main() { gl_Position = vec4(position, 0.0, 1.0); v = a; }", "precision mediump float; varying vec4 v; void main() { gl_FragColor = v + vec4(0.2); }");
    gl.useProgram(it);
    triangle(gl, gl.getAttribLocation(it, "position"));
    // Something else was in that memory before.
    var junk = new Uint8Array(65536);
    for (var i = 0; i < junk.length; i++) junk[i] = 255;
    for (i = 0; i < 20; i++) { var old = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, old); gl.bufferData(gl.ARRAY_BUFFER, junk, gl.STATIC_DRAW); gl.deleteBuffer(old); }
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, 65536, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(gl.getAttribLocation(it, "a"));
    gl.vertexAttribPointer(gl.getAttribLocation(it, "a"), 4, gl.UNSIGNED_BYTE, true, 0, 65524);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 4, 4).join(), error(gl)];
  },
  "getBufferParameter: size and usage": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    var list = { size: [gl.ARRAY_BUFFER, gl.BUFFER_SIZE], usage: [gl.ARRAY_BUFFER, gl.BUFFER_USAGE] }, result = each(gl, "getBufferParameter", list);
    gl.bufferData(gl.ARRAY_BUFFER, 100, gl.DYNAMIC_DRAW);
    result = result.concat(each(gl, "getBufferParameter", list));
    gl.bufferData(gl.ARRAY_BUFFER, new Uint16Array(7), gl.STREAM_DRAW);
    return result.concat(each(gl, "getBufferParameter", list), each(gl, "getBufferParameter", { target: [0, gl.BUFFER_SIZE], name: [gl.ARRAY_BUFFER, 0], both: [0, 0] }));
  },
  "getBufferParameter: no buffer": function (gl) {
    // Chromium answers 0 and not null here.
    gl.getBufferParameter(gl.ELEMENT_ARRAY_BUFFER, gl.BUFFER_SIZE);
    return [error(gl)];
  },

  // ---- vertex attributes -----------------------------------------------------------------------------------

  "getVertexAttrib: at the beginning": function (gl) {
    var names = ["VERTEX_ATTRIB_ARRAY_BUFFER_BINDING", "VERTEX_ATTRIB_ARRAY_ENABLED", "VERTEX_ATTRIB_ARRAY_SIZE", "VERTEX_ATTRIB_ARRAY_STRIDE", "VERTEX_ATTRIB_ARRAY_TYPE", "VERTEX_ATTRIB_ARRAY_NORMALIZED", "CURRENT_VERTEX_ATTRIB"];
    return names.map(function (name) { return name + " " + show(gl.getVertexAttrib(3, gl[name])); }).concat(gl.getVertexAttribOffset(3, gl.VERTEX_ATTRIB_ARRAY_POINTER), error(gl));
  },
  "getVertexAttrib: what vertexAttribPointer has set": function (gl) {
    var it = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    gl.vertexAttribPointer(2, 3, gl.SHORT, true, 10, 12);
    gl.enableVertexAttribArray(2);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    return [gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING) === it, gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_ENABLED), gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_SIZE), gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_STRIDE),
      gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_TYPE), gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_NORMALIZED), gl.getVertexAttribOffset(2, gl.VERTEX_ATTRIB_ARRAY_POINTER), error(gl)];
  },
  "getVertexAttrib: what is wrong": function (gl) {
    return [].concat(each(gl, "getVertexAttrib", { index: [1000, gl.CURRENT_VERTEX_ATTRIB], name: [0, 0], both: [1000, 0], divisor: [0, 0x88FE], pointer: [0, gl.VERTEX_ATTRIB_ARRAY_POINTER] }),
      each(gl, "getVertexAttribOffset", { index: [1000, gl.VERTEX_ATTRIB_ARRAY_POINTER], name: [0, 0], both: [1000, 0] }));
  },
  "vertexAttrib: fills up with 0, 0 and 1": function (gl) {
    var read = function () { return show(gl.getVertexAttrib(1, gl.CURRENT_VERTEX_ATTRIB)); }, result = [];
    gl.vertexAttrib4f(1, 1, 2, 3, 4);
    result.push(read());
    gl.vertexAttrib3f(1, 5, 6, 7);
    result.push(read());
    gl.vertexAttrib2f(1, 8, 9);
    result.push(read());
    gl.vertexAttrib1f(1, 10);
    result.push(read());
    gl.vertexAttrib4fv(1, [1, 2, 3, 4, 5]);
    result.push(read());
    gl.vertexAttrib3fv(1, new Float32Array([5, 6, 7]));
    result.push(read());
    gl.vertexAttrib2fv(1, new Set([8, 9]));
    result.push(read());
    gl.vertexAttrib1fv(1, new Float64Array([0.5, 4]));
    return result.concat(read(), error(gl));
  },
  "vertexAttrib: what is wrong": function (gl) {
    return [].concat(each(gl, "vertexAttrib1f", { index: [1000, 1] }), each(gl, "vertexAttrib2f", { index: [1000, 1, 1] }), each(gl, "vertexAttrib3f", { index: [1000, 1, 1, 1] }), each(gl, "vertexAttrib4f", { index: [1000, 1, 1, 1, 1] }),
      each(gl, "vertexAttrib1fv", { index: [1000, [1]], short: [0, []] }), each(gl, "vertexAttrib2fv", { index: [1000, [1, 2]], short: [0, [1]] }), each(gl, "vertexAttrib3fv", { index: [1000, [1, 2, 3]], short: [0, [1, 2]] }),
      each(gl, "vertexAttrib4fv", { index: [1000, [1, 2, 3, 4]], short: [0, [1, 2, 3]], both: [1000, []] }));
  },
  "vertexAttrib: a list is anything that one can walk through": function (gl) {
    var log = [], list = {}, broken = {};
    list[Symbol.iterator] = function () {
      var next = 0;
      return { next: function () { next++; log.push("next"); return next < 5 ? { done: false, value: { valueOf: function () { log.push(next); return next; } } } : { done: true }; }, return: function () { log.push("return"); return {}; } };
    };
    broken[Symbol.iterator] = function () { return { next: function () { return { done: false, value: { valueOf: function () { throw new RangeError("mine"); } } }; }, return: function () { log.push("return"); return {}; } }; };
    gl.vertexAttrib4fv(0, list);
    var result = [show(gl.getVertexAttrib(0, gl.CURRENT_VERTEX_ATTRIB)), log.join(" ")];
    log = [];
    result.push(thrown(function () { gl.vertexAttrib4fv(0, broken); }), log.join(" "));
    [null, undefined, 1, "1234", {}, true].forEach(function (value) { result.push(thrown(function () { gl.vertexAttrib4fv(0, value); })); });
    result.push(thrown(function () { gl.vertexAttrib4fv(0, [1, 2, 3, Symbol()]); }), thrown(function () { gl.vertexAttrib4fv(0, new DataView(new ArrayBuffer(16))); }));
    gl.vertexAttrib4fv(0, ["1", null, undefined, true]);
    return result.concat(show(gl.getVertexAttrib(0, gl.CURRENT_VERTEX_ATTRIB)), error(gl));
  },
  "vertexAttrib: all vertices get it if the attribute is off": function (gl) {
    var it = program(gl, "attribute vec2 position; attribute vec4 a; varying vec4 v; void main() { gl_Position = vec4(position, 0.0, 1.0); v = a; }", "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }");
    var a = gl.getAttribLocation(it, "a"), result = [];
    gl.useProgram(it);
    triangle(gl, gl.getAttribLocation(it, "position"));
    result.push(drawn(gl));
    gl.vertexAttrib3f(a, 0.2, 0.4, 0.6);
    result.push(drawn(gl));
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array([255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255]), gl.STATIC_DRAW);
    gl.vertexAttribPointer(a, 4, gl.UNSIGNED_BYTE, true, 0, 0);
    gl.enableVertexAttribArray(a);
    result.push(drawn(gl));
    gl.disableVertexAttribArray(a);
    return result.concat(drawn(gl), show(gl.getVertexAttrib(a, gl.CURRENT_VERTEX_ATTRIB)));
  },
  "disableVertexAttribArray: a wrong index": function (gl) { return each(gl, "disableVertexAttribArray", { good: [0], index: [1000], last: [gl.getParameter(gl.MAX_VERTEX_ATTRIBS) - 1], next: [gl.getParameter(gl.MAX_VERTEX_ATTRIBS)] }); },
  "vertexAttribPointer: every type": function (gl) {
    var it = program(gl, "attribute vec2 position; attribute vec4 a; varying vec4 v; void main() { gl_Position = vec4(position, 0.0, 1.0); v = a; }", "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }");
    var a = gl.getAttribLocation(it, "a");
    gl.useProgram(it);
    triangle(gl, gl.getAttribLocation(it, "position"));
    gl.enableVertexAttribArray(a);
    return [["BYTE", Int8Array, 127], ["UNSIGNED_BYTE", Uint8Array, 255], ["SHORT", Int16Array, 32767], ["UNSIGNED_SHORT", Uint16Array, 65535], ["FLOAT", Float32Array, 1]].map(function (type) {
      return [1, 2, 3, 4].map(function (size) {
        var list = new type[1](12);
        for (var i = 0; i < 12; i++) list[i] = type[2];
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, list, gl.STATIC_DRAW);
        gl.vertexAttribPointer(a, size, gl[type[0]], true, 0, 0);
        return drawn(gl);
      }).join(" ");
    });
  },
  "vertexAttribPointer: with gaps and an offset": function (gl) {
    ready(gl);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([9, 9, -1, -1, 9, 3, -1, 9, -1, 3]), gl.STATIC_DRAW);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 12, 8);
    return [drawn(gl)];
  },

  // ---- drawing with indices ----------------------------------------------------------------------------------

  "drawElements: every type and an offset": function (gl) {
    ready(gl);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([9, 9, -1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    return [["UNSIGNED_BYTE", Uint8Array], ["UNSIGNED_SHORT", Uint16Array]].map(function (type) {
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new type[1]([0, 1, 2, 3]), gl.STATIC_DRAW);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.drawElements(gl.TRIANGLES, 3, gl[type[0]], type[1].BYTES_PER_ELEMENT);
      return pixel(gl, 4, 4).join() + " " + error(gl);
    });
  },
  "drawElements: indices that change": function (gl) {
    ready(gl);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([0, 0, 0]), gl.STATIC_DRAW);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0);
    var result = [pixel(gl, 4, 4).join()];
    gl.bufferSubData(gl.ELEMENT_ARRAY_BUFFER, 2, new Uint16Array([1, 2]));
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0);
    return result.concat(pixel(gl, 4, 4).join(), error(gl));
  },
  "drawElements: what is wrong": function (gl) {
    ready(gl);
    var T = gl.TRIANGLES, S = gl.UNSIGNED_SHORT, result = each(gl, "drawElements", { "no buffer": [T, 3, S, 0], "no buffer, nothing to draw": [T, 0, S, 0] });
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    result = result.concat(each(gl, "drawElements", { "empty buffer": [T, 3, S, 0], "nothing to draw": [T, 0, S, 0] }));
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([0, 1, 2, 0]), gl.STATIC_DRAW);
    return result.concat(each(gl, "drawElements", {
      good: [T, 3, S, 0], mode: [7, 3, S, 0], type: [T, 3, gl.FLOAT, 0], "type of an extension": [T, 3, gl.UNSIGNED_INT, 0], count: [T, -1, S, 0], offset: [T, 3, S, -2], "too many": [T, 5, S, 0], "too far": [T, 3, S, 4], "just fits": [T, 3, S, 2], "half an index": [T, 3, S, 1],
      "far away": [T, 3, S, 4294967296], "nothing, far away": [T, 0, S, 100], "nothing, half an index": [T, 0, S, 1], "count and type": [T, -1, 0, 0], "count and mode": [9, -1, S, 0], "mode and type": [9, 3, 0, 0], "mode and half": [9, 3, S, 1], "type and offset": [T, 3, 0, -1]
    }));
  },
  "drawElements: without a program": function (gl) {
    return each(gl, "drawElements", { all: [gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0], mode: [9, 3, gl.UNSIGNED_SHORT, 0], count: [gl.TRIANGLES, -1, gl.UNSIGNED_SHORT, 0], offset: [gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, -1], uint: [gl.TRIANGLES, 3, gl.UNSIGNED_INT, 0] });
  },
  // Without the extension for larger indices, 65535 is an index like any other.
  "drawElements: the greatest index": function (gl) {
    ready(gl);
    var list = new Float32Array(65536 * 2);
    list.set([-1, -1, 3, -1]);
    list.set([-1, 3], 65535 * 2);
    gl.bufferData(gl.ARRAY_BUFFER, list, gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([0, 1, 65535]), gl.STATIC_DRAW);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0);
    return [pixel(gl, 4, 4).join(), error(gl)];
  },
  "drawArrays: every mode": function (gl) {
    var it = ready(gl), result = [];
    var draw = function (mode, list) {
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(list), gl.STATIC_DRAW);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.drawArrays(gl[mode], 0, list.length / 2);
      var count = 0, all = new Uint8Array(256);
      gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, all);
      for (var i = 0; i < 256; i += 4) if (all[i]) count++;
      result.push(mode + " " + count + " " + error(gl));
    };
    draw("POINTS", [0.125, 0.125, -0.625, 0.375]);
    draw("LINES", [-0.875, 0.125, 1.5, 0.125]);
    draw("LINE_STRIP", [-1.5, 0.125, 1.5, 0.125]);
    draw("LINE_LOOP", [-1.5, 0.125, 1.5, 0.125]);
    draw("TRIANGLES", [-1, -1, 3, -1, -1, 3]);
    draw("TRIANGLE_STRIP", [-1, -1, 1, -1, -1, 0, 1, 0]);
    draw("TRIANGLE_FAN", [-1, -1, 0, -1, 0, 1, -1, 1]);
    return result;
  },
  "drawArrays: a point has the size that the shader sets": function (gl) {
    var it = program(gl, "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 4.0; }");
    gl.useProgram(it);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 1, 1, 1, 1);
    gl.vertexAttrib4f(0, 0, 0, 0, 1);
    gl.drawArrays(gl.POINTS, 0, 1);
    return [[1, 4], [2, 2], [5, 5], [6, 4], [4, 6]].map(function (at) { return pixel(gl, at[0], at[1])[0]; }).concat(error(gl));
  },

  // ---- conditions ----------------------------------------------------------------------------------------------

  // The front and the back of a triangle share the reference value and the masks (6.12).
  "drawArrays: stencil values that differ between front and back": function (gl) {
    ready(gl);
    var draw = function (label, change) { change(); gl.drawArrays(gl.TRIANGLES, 0, 3); return label + " " + error(gl); };
    return [
      draw("mask, but no test", function () { gl.stencilMaskSeparate(gl.FRONT, 1); }), draw("mask", function () { gl.enable(gl.STENCIL_TEST); }), draw("bits beyond the buffer", function () { gl.stencilMaskSeparate(gl.FRONT, 0xFF); }),
      draw("reference", function () { gl.stencilFuncSeparate(gl.FRONT, gl.ALWAYS, 1, 0xFF); }), draw("both too large", function () { gl.stencilFuncSeparate(gl.FRONT, gl.ALWAYS, 256, 0xFF); gl.stencilFuncSeparate(gl.BACK, gl.ALWAYS, 300, 0xFF); }),
      draw("both negative", function () { gl.stencilFuncSeparate(gl.FRONT, gl.ALWAYS, 0, 0xFF); gl.stencilFuncSeparate(gl.BACK, gl.ALWAYS, -3, 0xFF); }), draw("value mask", function () { gl.stencilFuncSeparate(gl.BACK, gl.ALWAYS, 0, 0x0F); }),
      draw("without a stencil buffer", function () { framebuffer(gl, texture(gl, 8, 8)); }), draw("with one", function () { attach(gl, gl.STENCIL_ATTACHMENT, renderbuffer(gl, gl.STENCIL_INDEX8)); })
    ];
  },
  "drawArrays: samplers of two types on one unit": function (gl) {
    var it = program(gl, "attribute vec4 position; void main() { gl_Position = position; }", "precision mediump float; uniform sampler2D a; uniform samplerCube b; void main() { gl_FragColor = texture2D(a, vec2(0.5)) + textureCube(b, vec3(1.0)); }");
    gl.useProgram(it);
    triangle(gl, 0);
    var draw = function () { gl.drawArrays(gl.TRIANGLES, 0, 3); gl.validateProgram(it); return error(gl) + " " + gl.getProgramParameter(it, gl.VALIDATE_STATUS); }, result = [draw()];
    gl.uniform1i(gl.getUniformLocation(it, "b"), 1);
    result.push(draw());
    gl.uniform1i(gl.getUniformLocation(it, "a"), 1);
    return result.concat(draw());
  },
  // A program must not read from what it draws into (6.27).
  "drawArrays: into a texture that the program reads from": function (gl) {
    var it = painter(gl), image = gl.getUniformLocation(it, "image"), own = texture(gl, 8, 8), result = [];
    sharp(gl);
    framebuffer(gl, own);
    var draw = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + " " + error(gl)); };
    draw("same unit");
    gl.uniform1i(image, 1);
    draw("another unit");
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(gl.TEXTURE_2D, own);
    draw("bound there too");
    gl.colorMask(false, false, false, false);
    draw("with all colours masked");
    gl.colorMask(true, true, true, true);
    gl.drawArrays(gl.TRIANGLES, 0, 0);
    result.push("nothing to draw " + error(gl));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    draw("a texture that is not complete");
    sharp(gl);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    draw("into the drawing buffer");
    gl.clear(gl.COLOR_BUFFER_BIT);
    return result.concat(error(gl));
  },
  "drawArrays: what is wrong comes in this order": function (gl) {
    ready(gl);
    gl.enableVertexAttribArray(5);
    var result = each(gl, "drawArrays", { "no buffer for an attribute": [9, -1, 3] });
    gl.disableVertexAttribArray(5);
    framebuffer(gl);
    result = result.concat(each(gl, "drawArrays", { "not complete and a negative number": [9, -1, 3], "not complete and mode": [9, 0, 3], "not complete, nothing to draw": [gl.TRIANGLES, 0, 0] }));
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return result.concat(each(gl, "drawArrays", { "mode, nothing to draw": [9, 0, 0], "nothing to draw, far away": [gl.TRIANGLES, 2147483647, 0] }));
  }
});
