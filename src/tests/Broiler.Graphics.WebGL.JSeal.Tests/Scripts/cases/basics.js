// The interface that scripts see, and the 25 operations that a triangle needs: a case for success and one for each
// error. helpers.js has what these cases use.

Object.assign(cases, {
  // ---- the interface -----------------------------------------------------------------------------------

  "interface: a context is one": function (gl) {
    return [gl instanceof WebGLRenderingContext, Object.getPrototypeOf(gl) === WebGLRenderingContext.prototype, gl.constructor === WebGLRenderingContext,
      Object.prototype.toString.call(gl), typeof WebGLRenderingContext, WebGLRenderingContext.name, WebGLRenderingContext.length];
  },
  "interface: objects have their own": function (gl) {
    var objects = [gl.createBuffer(), gl.createProgram(), gl.createShader(gl.VERTEX_SHADER)];
    return [objects[0] instanceof WebGLBuffer, objects[1] instanceof WebGLProgram, objects[2] instanceof WebGLShader, objects[0] instanceof WebGLProgram,
      Object.prototype.toString.call(objects[0]), Object.prototype.toString.call(objects[1]), Object.prototype.toString.call(objects[2]),
      gl.getUniformLocation(program(gl), "colour") instanceof WebGLUniformLocation];
  },
  "interface: what objects have in common": function (gl) {
    var names = ["WebGLBuffer", "WebGLProgram", "WebGLShader"];
    var kinds = [WebGLBuffer, WebGLProgram, WebGLShader];
    var result = [typeof WebGLObject, gl.createBuffer() instanceof WebGLObject, typeof WebGLUniformLocation];
    kinds.forEach(function (kind, index) {
      var prototype = Object.getOwnPropertyDescriptor(kind, "prototype");
      result.push(Object.getPrototypeOf(kind) === WebGLObject, Object.getPrototypeOf(kind.prototype) === WebGLObject.prototype, kind.name === names[index], kind.length,
        kind.prototype.constructor === kind, prototype.writable, prototype.enumerable, prototype.configurable);
    });
    // The definition has got a new attribute, and this Chromium does not know it yet.
    var own = Object.getOwnPropertyNames(WebGLObject.prototype).filter(function (name) { return name !== "label"; });
    return result.concat(Object.getOwnPropertyNames(WebGLBuffer.prototype).join(), own.join());
  },
  "interface: on the global object": function (gl) {
    return ["WebGLRenderingContext", "WebGLObject", "WebGLBuffer", "WebGLProgram", "WebGLShader", "WebGLUniformLocation"].map(function (name) {
      var it = Object.getOwnPropertyDescriptor(globalThis, name);
      return name + " " + [typeof it.value, it.writable, it.enumerable, it.configurable].join();
    });
  },
  "interface: nobody can construct one": function (gl) {
    return [thrown(function () { new WebGLRenderingContext(); }), thrown(function () { WebGLRenderingContext(); }), thrown(function () { new WebGLBuffer(); }),
      thrown(function () { new WebGLProgram(); }), thrown(function () { new WebGLShader(); }), thrown(function () { new WebGLUniformLocation(); }),
      thrown(function () { new gl.clear(0); })];
  },
  "interface: a wrong receiver is refused": function (gl) {
    var clear = gl.clear;
    return [thrown(function () { clear.call({}, 0); }), thrown(function () { clear.call(null, 0); }), thrown(function () { clear(0); }),
      thrown(function () { clear.call(WebGLRenderingContext.prototype, 0); }), thrown(function () { clear.call(Object.create(gl), 0); }),
      thrown(function () { gl.getError.call(gl.createBuffer()); }), thrown(function () { return WebGLRenderingContext.prototype.drawingBufferWidth; }), gl.getError()];
  },
  "interface: constants": function (gl) {
    var own = Object.getOwnPropertyDescriptor(WebGLRenderingContext, "TRIANGLES");
    var shared = Object.getOwnPropertyDescriptor(WebGLRenderingContext.prototype, "TRIANGLES");
    gl.TRIANGLES = 17;
    return [own.value, own.writable, own.enumerable, own.configurable, shared.value, shared.writable, shared.enumerable, shared.configurable, gl.TRIANGLES,
      Object.getOwnPropertyDescriptor(gl, "TRIANGLES") === undefined];
  },
  "interface: methods": function (gl) {
    var draw = Object.getOwnPropertyDescriptor(WebGLRenderingContext.prototype, "drawArrays");
    return [draw.writable, draw.enumerable, draw.configurable, draw.value.name, draw.value.length, gl.readPixels.length, gl.bufferData.length, gl.uniform4f.length,
      gl.getError.length, gl.vertexAttribPointer.length, gl.viewport.length, gl.createShader.length, "prototype" in gl.clear];
  },
  "interface: the size": function (gl) {
    var width = Object.getOwnPropertyDescriptor(WebGLRenderingContext.prototype, "drawingBufferWidth");
    return [gl.drawingBufferWidth, gl.drawingBufferHeight, typeof width.get, typeof width.set, width.enumerable, width.configurable];
  },
  "interface: too few arguments": function (gl) {
    return [thrown(function () { gl.clear(); }), thrown(function () { gl.createShader(); }), thrown(function () { gl.drawArrays(gl.TRIANGLES, 0); }),
      thrown(function () { gl.bufferData(gl.ARRAY_BUFFER, 4); }), thrown(function () { gl.uniform4f(null, 1, 2, 3); }), thrown(function () { gl.getError(1, 2, 3); }), gl.getError()];
  },
  "interface: numbers are converted": function (gl) {
    var log = [];
    var one = function (name, value) { return { valueOf: function () { log.push(name); return value; } }; };
    gl.viewport(one("x", 1), one("y", 2), one("width", "3"), one("height", 4.9));
    var type = gl.createShader(String(gl.VERTEX_SHADER));
    gl.clear(4294967296 + gl.COLOR_BUFFER_BIT);
    gl.clear(undefined);
    return [log.join(" "), type instanceof WebGLShader, gl.getError(), thrown(function () { gl.clear({ valueOf: function () { throw new TypeError("mine"); } }); })];
  },

  "interface: numbers that are too large": function (gl) {
    var result = [];
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    // GLintptr has 64 bits, and the rest is dropped. The closest number below 2^64 is 2^64 - 2048.
    [18446744073709549568, -18446744073709549568, 18446744073709551616, 36893488147419103232, 9223372036854775808, -9223372036854775808, -9223372036854777856, 1e300, -0.9, Infinity].forEach(function (offset) {
      gl.vertexAttribPointer(0, 1, gl.FLOAT, false, 0, offset);
      result.push(gl.getError());
    });
    // GLsizei and GLint have 32, with a sign, and GLenum and GLbitfield have 32 without one.
    [4294967296, 4294967295, 2147483648, -4294967295, -4294967296.5, 1e300, -1e-300].forEach(function (width) {
      gl.viewport(0, 0, width, 1);
      result.push(gl.getError());
    });
    [4294983680, -4294950912, 16384.9, 16385, -0.5].forEach(function (mask) {
      gl.clear(mask);
      result.push(gl.getError());
    });
    return result;
  },

  // ---- errors --------------------------------------------------------------------------------------------

  "getError: nothing is wrong": function (gl) {
    return [gl.getError(), gl.getError()];
  },
  "getError: one of a kind is kept": function (gl) {
    gl.clear(1);
    gl.clear(1);
    gl.createShader(0);
    gl.clear(1);
    return [gl.getError(), gl.getError(), gl.getError()];
  },
  "getError: the first comes first": function (gl) {
    gl.createShader(0);
    gl.clear(1);
    gl.useProgram(gl.createProgram());
    return [gl.getError(), gl.getError(), gl.getError(), gl.getError()];
  },

  // ---- shaders -------------------------------------------------------------------------------------------

  "createShader: both types": function (gl) {
    var result = [];
    [gl.VERTEX_SHADER, gl.FRAGMENT_SHADER].forEach(function (type) {
      var it = gl.createShader(type);
      result.push(gl.getShaderParameter(it, gl.SHADER_TYPE) === type, gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getShaderParameter(it, gl.DELETE_STATUS),
        gl.getShaderInfoLog(it));
    });
    return result.concat(gl.getError());
  },
  "createShader: a wrong type": function (gl) {
    return [gl.createShader(gl.ARRAY_BUFFER), gl.getError(), gl.createShader(NaN), gl.getError()];
  },
  "shaderSource: anything becomes a text": function (gl) {
    var it = gl.createShader(gl.VERTEX_SHADER);
    var result = [gl.shaderSource(it, VERTEX), gl.getError()];
    gl.shaderSource(it, null);
    gl.shaderSource(it, 17);
    gl.shaderSource(it, "// \u00fc\n" + VERTEX);
    gl.compileShader(it);
    return result.concat(gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getError());
  },
  "shaderSource: no shader": function (gl) {
    return [thrown(function () { gl.shaderSource(null, VERTEX); }), thrown(function () { gl.shaderSource({}, VERTEX); }), thrown(function () { gl.shaderSource(gl.createProgram(), VERTEX); }), gl.getError()];
  },
  "shaderSource: a shader of another context": function (gl) {
    gl.shaderSource(newContext().createShader(gl.VERTEX_SHADER), VERTEX);
    return [gl.getError()];
  },
  "compileShader: a good shader": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, VERTEX);
    return [gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getShaderInfoLog(it), gl.getError()];
  },
  "compileShader: a shader with an error": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, "void main() {\n  nonsense;\n}");
    return [gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getShaderInfoLog(it).indexOf("ERROR: 0:2: 'nonsense'"), gl.getError()];
  },
  "compileShader: without a source": function (gl) {
    var it = gl.createShader(gl.FRAGMENT_SHADER);
    gl.compileShader(it);
    return [gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getShaderInfoLog(it).length > 0, gl.getError()];
  },
  "compileShader: the source counts when it is compiled": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, VERTEX);
    gl.shaderSource(it, "nonsense");
    var before = gl.getShaderParameter(it, gl.COMPILE_STATUS);
    gl.compileShader(it);
    var after = gl.getShaderParameter(it, gl.COMPILE_STATUS);
    gl.shaderSource(it, VERTEX);
    gl.compileShader(it);
    return [before, after, gl.getShaderParameter(it, gl.COMPILE_STATUS), gl.getShaderInfoLog(it), gl.getError()];
  },
  "compileShader: a shader of another context": function (gl) {
    gl.compileShader(newContext().createShader(gl.VERTEX_SHADER));
    return [gl.getError(), thrown(function () { gl.compileShader(null); })];
  },
  "getShaderParameter: a wrong name": function (gl) {
    return [gl.getShaderParameter(gl.createShader(gl.VERTEX_SHADER), gl.LINK_STATUS), gl.getError()];
  },
  "getShaderParameter: a shader of another context": function (gl) {
    return [gl.getShaderParameter(newContext().createShader(gl.VERTEX_SHADER), gl.SHADER_TYPE), gl.getError(), thrown(function () { gl.getShaderParameter(null, gl.SHADER_TYPE); })];
  },
  "getShaderInfoLog: a shader of another context": function (gl) {
    return [gl.getShaderInfoLog(newContext().createShader(gl.VERTEX_SHADER)), gl.getError(), thrown(function () { gl.getShaderInfoLog(null); })];
  },

  // ---- programs ------------------------------------------------------------------------------------------

  "createProgram: a new program": function (gl) {
    var it = gl.createProgram();
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramParameter(it, gl.DELETE_STATUS), gl.getProgramParameter(it, gl.VALIDATE_STATUS),
      gl.getProgramParameter(it, gl.ATTACHED_SHADERS), gl.getProgramParameter(it, gl.ACTIVE_ATTRIBUTES), gl.getProgramParameter(it, gl.ACTIVE_UNIFORMS),
      gl.getProgramInfoLog(it), gl.getError()];
  },
  "attachShader: one of each type": function (gl) {
    var it = gl.createProgram();
    var vertex = gl.createShader(gl.VERTEX_SHADER);
    gl.attachShader(it, vertex);
    gl.attachShader(it, gl.createShader(gl.FRAGMENT_SHADER));
    var result = [gl.getProgramParameter(it, gl.ATTACHED_SHADERS), gl.getError()];
    gl.attachShader(it, vertex);
    result.push(gl.getError());
    gl.attachShader(it, gl.createShader(gl.VERTEX_SHADER));
    return result.concat(gl.getError(), gl.getProgramParameter(it, gl.ATTACHED_SHADERS));
  },
  "attachShader: objects of another context": function (gl) {
    var other = newContext();
    gl.attachShader(other.createProgram(), gl.createShader(gl.VERTEX_SHADER));
    var first = gl.getError();
    gl.attachShader(gl.createProgram(), other.createShader(gl.VERTEX_SHADER));
    return [first, gl.getError(), thrown(function () { gl.attachShader(null, gl.createShader(gl.VERTEX_SHADER)); }), thrown(function () { gl.attachShader(gl.createProgram(), null); })];
  },
  "linkProgram: a good program": function (gl) {
    var it = program(gl);
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramInfoLog(it), gl.getProgramParameter(it, gl.ACTIVE_ATTRIBUTES),
      gl.getProgramParameter(it, gl.ACTIVE_UNIFORMS), gl.getError()];
  },
  "linkProgram: a shader is missing": function (gl) {
    var it = gl.createProgram();
    gl.linkProgram(it);
    var none = [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramInfoLog(it).length > 0, gl.getError()];
    gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, VERTEX));
    gl.linkProgram(it);
    return none.concat(gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramInfoLog(it).length > 0, gl.getError());
  },
  "linkProgram: a shader has an error": function (gl) {
    var it = program(gl, "nonsense");
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramInfoLog(it).length > 0, gl.getProgramParameter(it, gl.ACTIVE_ATTRIBUTES), gl.getError()];
  },
  "linkProgram: the shaders do not fit": function (gl) {
    var it = program(gl, "varying vec3 v; void main() { v = vec3(1); gl_Position = vec4(1); }", "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }");
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramInfoLog(it).length > 0, gl.getError()];
  },
  "linkProgram: a program in use stays usable": function (gl) {
    var it = ready(gl);
    var vertex = gl.createShader(gl.VERTEX_SHADER);
    var failed = gl.createProgram();
    gl.attachShader(failed, vertex);
    gl.linkProgram(failed);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [gl.getProgramParameter(failed, gl.LINK_STATUS), gl.getProgramParameter(it, gl.LINK_STATUS), pixel(gl, 4, 4).join(), gl.getError()];
  },
  "linkProgram: again while in use": function (gl) {
    var it = ready(gl);
    var location = gl.getUniformLocation(it, "colour");
    gl.linkProgram(it);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [gl.getProgramParameter(it, gl.LINK_STATUS), pixel(gl, 4, 4).join(), gl.getError()];
    gl.uniform4f(location, 0, 1, 0, 1);
    result.push(gl.getError());
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 0, 1, 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(pixel(gl, 4, 4).join(), gl.getError());
  },
  "linkProgram: a program in use fails to link again": function (gl) {
    var it = gl.createProgram();
    var fragment = shader(gl, gl.FRAGMENT_SHADER, FRAGMENT);
    ready(gl);
    gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, VERTEX));
    gl.attachShader(it, fragment);
    gl.linkProgram(it);
    gl.useProgram(it);
    var location = gl.getUniformLocation(it, "colour");
    gl.uniform4f(location, 0, 0, 1, 1);
    gl.shaderSource(fragment, "nonsense");
    gl.compileShader(fragment);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [pixel(gl, 4, 4).join(), gl.getError()];
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.linkProgram(it);
    result.push(gl.getProgramParameter(it, gl.LINK_STATUS), gl.getError());
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(pixel(gl, 4, 4).join(), gl.getError());
    gl.uniform4f(location, 0, 1, 0, 1);
    result.push(gl.getError(), gl.getUniformLocation(it, "colour"), gl.getError(), gl.getAttribLocation(it, "position"), gl.getError(),
      gl.getProgramParameter(it, gl.ACTIVE_ATTRIBUTES), gl.getProgramParameter(it, gl.ACTIVE_UNIFORMS));
    gl.useProgram(it);
    result.push(gl.getError());
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(pixel(gl, 4, 4).join(), gl.getError());
  },
  "linkProgram: shaders that changed since": function (gl) {
    var it = ready(gl);
    var other = gl.createProgram();
    var vertex = shader(gl, gl.VERTEX_SHADER, VERTEX);
    var fragment = shader(gl, gl.FRAGMENT_SHADER, "void main() { gl_FragColor = vec4(0, 1, 0, 1); }");
    gl.attachShader(other, vertex);
    gl.attachShader(other, fragment);
    gl.shaderSource(fragment, "void main() { gl_FragColor = vec4(0, 0, 1, 1); }");
    gl.linkProgram(other);
    gl.useProgram(other);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [pixel(gl, 4, 4).join()];
    gl.compileShader(fragment);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(pixel(gl, 4, 4).join());
    gl.linkProgram(other);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(pixel(gl, 4, 4).join(), gl.getError());
  },
  "linkProgram: a shader without a colour": function (gl) {
    ready(gl);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var it = program(gl, null, "void main() { }");
    gl.useProgram(it);
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getError()];
  },
  // The specification says that such a shader leaves the pixels alone (6.38). The tests of Khronos want an error.
  // What can be seen of a point is drawn, wherever its centre is. Desktop OpenGL goes by the centre (roadmap M3-16). The
  // answer says which columns and rows are covered.
  "drawing: points at the edge of the view": function (gl) {
    var it = program(gl, "attribute vec4 position; attribute float size; void main() { gl_Position = position; gl_PointSize = size; }", "precision mediump float; void main() { gl_FragColor = vec4(0, 1, 0, 1); }"), result = [];
    var at = gl.getAttribLocation(it, "position"), size = gl.getAttribLocation(it, "size"), instances = gl.getExtension("ANGLE_instanced_arrays"), many = gl.getExtension("WEBGL_multi_draw");
    gl.useProgram(it);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.enableVertexAttribArray(at);
    gl.vertexAttribPointer(at, 4, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0]), gl.STATIC_DRAW);
    var covered = function () {
      var all = new Uint8Array(256), columns = {}, rows = {};
      gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, all);
      for (var i = 0; i < 64; i++) if (all[i * 4 + 1]) { columns[i % 8] = 1; rows[i >> 3] = 1; }
      gl.clear(gl.COLOR_BUFFER_BIT);
      return (Object.keys(columns).join("") || "none") + "/" + (Object.keys(rows).join("") || "none");
    };
    var ways = {
      drawArrays: function () { gl.drawArrays(gl.POINTS, 0, 1); }, drawElements: function () { gl.drawElements(gl.POINTS, 1, gl.UNSIGNED_BYTE, 0); },
      instances: function () { if (instances) instances.drawArraysInstancedANGLE(gl.POINTS, 0, 1, 1); else gl.drawArraysInstanced(gl.POINTS, 0, 1, 1); },
      "many draws": function () { many.multiDrawArraysWEBGL(gl.POINTS, [0], 0, [1], 0, 1); }, "many draws with indices": function () { many.multiDrawElementsWEBGL(gl.POINTS, [1], 0, gl.UNSIGNED_BYTE, [0], 0, 1); }
    };
    // The place is in pixels from the lower left corner of the view.
    var put = function (view, x, y, pixels, z, w) { w = w || 1; gl.viewport.apply(gl, view); gl.vertexAttrib1f(size, pixels); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([(x / view[2] * 2 - 1) * w, (y / view[3] * 2 - 1) * w, (z || 0) * w, w]), gl.STATIC_DRAW); };
    [[0, 0, 8, 8], [2, 1, 4, 5], [-3, 0, 20, 8], [0, 0, 1, 1]].forEach(function (view) {
      var line = [];
      [[-2.25, 3], [-1, 3], [-0.25, 3], [0, 3], [2, 3], [view[2] - 0.5, 3], [view[2], 3], [view[2] + 1, 3], [view[2] + 2.25, 3], [3, -2], [3, view[3] + 2], [-1, -1], [view[2] + 1, view[3] + 1], [-1000, 3]].forEach(function (place) {
        put(view, place[0], place[1], 5);
        gl.drawArrays(gl.POINTS, 0, 1);
        line.push(place.join() + " " + covered());
      });
      result.push(view.join() + ": " + line.join("; ") + " " + error(gl));
    });
    Object.keys(ways).forEach(function (name) { put([0, 0, 8, 8], -1, 9, 7); ways[name](); result.push(name + " " + covered() + " " + error(gl)); });
    [[0.5, 4], [-1, 0.25], [0.99, 1], [1.01, 1], [-1.01, 1]].forEach(function (depth) { put([0, 0, 8, 8], 9, 4, 6, depth[0], depth[1]); gl.drawArrays(gl.POINTS, 0, 1); result.push("depth " + depth.join(" with w = ") + ": " + covered()); });
    // The page's own box counts as well, and it is still there afterwards.
    gl.scissor(3, 2, 2, 9);
    [[0, 0, 8, 8], [2, 1, 4, 5]].forEach(function (view) { put(view, 1, 1, 7); gl.enable(gl.SCISSOR_TEST); gl.drawArrays(gl.POINTS, 0, 1); gl.disable(gl.SCISSOR_TEST); result.push("with a box in " + view.join() + ": " + covered()); });
    gl.enable(gl.SCISSOR_TEST);
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.clearColor(0, 0, 0, 0);
    gl.disable(gl.SCISSOR_TEST);
    result.push("the box: " + covered() + " " + show(gl.getParameter(gl.SCISSOR_BOX)));
    // Afterwards, everything is as it was, for other draws and for what a page asks.
    put([1, 2, 3, 4], 0, 0, 3);
    gl.drawArrays(gl.POINTS, 0, 1);
    covered();
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 0, 1, 3, -1, 0, 1, -1, 3, 0, 1]), gl.STATIC_DRAW);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(covered(), show(gl.getParameter(gl.VIEWPORT)), error(gl));
  },
  "drawArrays: a shader without a colour": function (gl) {
    var bodies = {
      nothing: "void main() { }", discards: "void main() { discard; }", "discards sometimes": "void main() { if (gl_FragCoord.x > 3.0) discard; }", "if (false)": "void main() { if (false) gl_FragColor = vec4(1); }",
      "after return": "void main() { return; gl_FragColor = vec4(1); }", "in a function that nobody calls": "void f() { gl_FragColor = vec4(1); } void main() { }", "under a uniform": "uniform bool u; void main() { if (u) gl_FragColor = vec4(1); }",
      "only red": "void main() { gl_FragColor.r = 1.0; }", "only read": "void main() { vec4 a = gl_FragColor; }", "read and used": "void main() { if (gl_FragColor.r > 0.5) discard; }", "in a loop without rounds": "void main() { for (int i = 0; i < 0; i++) gl_FragColor = vec4(1); }",
      "out of a function": "void f(out vec4 a) { a = vec4(1); } void main() { f(gl_FragColor); }", itself: "void main() { gl_FragColor = gl_FragColor; }"
    };
    var own = framebuffer(gl, texture(gl, 8, 8)), deep = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, deep);
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    var canDraw = status(gl);
    triangle(gl, 0);
    return Object.keys(bodies).map(function (name) {
      gl.useProgram(program(gl, null, "precision mediump float; " + bodies[name]));
      var line = name + ":", go = function (label, count) { gl.drawArrays(gl.TRIANGLES, 0, count); line += " " + label + " " + error(gl) + ","; };
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      go("canvas", 3);
      go("no vertices", 0);
      gl.colorMask(false, false, false, false);
      go("masked", 3);
      gl.colorMask(false, false, true, false);
      go("only blue", 3);
      gl.colorMask(true, true, true, true);
      gl.bindFramebuffer(gl.FRAMEBUFFER, own);
      go("texture", 3);
      gl.bindFramebuffer(gl.FRAMEBUFFER, deep);
      go("depths alone", 3);
      return line;
    }).concat(canDraw);
  },
  "linkProgram: a program of another context": function (gl) {
    gl.linkProgram(newContext().createProgram());
    return [gl.getError(), thrown(function () { gl.linkProgram(null); })];
  },
  "getProgramParameter: a wrong name": function (gl) {
    return [gl.getProgramParameter(gl.createProgram(), gl.COMPILE_STATUS), gl.getError()];
  },
  "getProgramParameter: a program of another context": function (gl) {
    return [gl.getProgramParameter(newContext().createProgram(), gl.LINK_STATUS), gl.getError(), thrown(function () { gl.getProgramParameter(null, gl.LINK_STATUS); })];
  },
  "getProgramInfoLog: a program of another context": function (gl) {
    return [gl.getProgramInfoLog(newContext().createProgram()), gl.getError(), thrown(function () { gl.getProgramInfoLog(null); })];
  },
  "useProgram: a linked one, and none": function (gl) {
    gl.useProgram(program(gl));
    var first = gl.getError();
    gl.useProgram(null);
    gl.useProgram(undefined);
    return [first, gl.getError()];
  },
  "useProgram: one that is not linked": function (gl) {
    ready(gl);
    gl.useProgram(gl.createProgram());
    var first = gl.getError();
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [first, gl.getError(), pixel(gl, 4, 4).join()];
  },
  "useProgram: one of another context": function (gl) {
    gl.useProgram(newContext().createProgram());
    return [gl.getError(), thrown(function () { gl.useProgram({}); })];
  },

  // ---- locations and uniforms ----------------------------------------------------------------------------

  "getAttribLocation: names": function (gl) {
    var it = program(gl, "attribute vec4 a; attribute mat4 m; attribute float unused; void main() { gl_Position = m * a; }");
    var a = gl.getAttribLocation(it, "a");
    var m = gl.getAttribLocation(it, "m");
    return [a >= 0, m >= 0, a < m || a >= m + 4, gl.getAttribLocation(it, "unused"), gl.getAttribLocation(it, "missing"), gl.getAttribLocation(it, ""), gl.getAttribLocation(it, "a[0]"), gl.getError()];
  },
  "getAttribLocation: reserved names": function (gl) {
    var it = program(gl);
    return [gl.getAttribLocation(it, "gl_Position"), gl.getAttribLocation(it, "webgl_a"), gl.getAttribLocation(it, "_webgl_a"), gl.getError()];
  },
  "getAttribLocation: names that no shader can have": function (gl) {
    var it = program(gl);
    var result = [gl.getAttribLocation(it, "a\u00fc"), gl.getError(), gl.getAttribLocation(it, "a$"), gl.getError(), gl.getAttribLocation(it, "a b"), gl.getError()];
    return result.concat(gl.getAttribLocation(it, repeat("a", 256)), gl.getError(), gl.getAttribLocation(it, repeat("a", 257)), gl.getError());
  },
  "getAttribLocation: a program that is not linked": function (gl) {
    return [gl.getAttribLocation(gl.createProgram(), "position"), gl.getError()];
  },
  "getAttribLocation: a program of another context": function (gl) {
    return [gl.getAttribLocation(newContext().createProgram(), "position"), gl.getError(), thrown(function () { gl.getAttribLocation(null, "position"); })];
  },
  "getUniformLocation: names": function (gl) {
    var it = program(gl, null, "precision mediump float; struct S { vec4 v; float list[3]; }; uniform S s[2]; uniform vec4 one; uniform float many[3]; uniform vec4 unused;" +
      "void main() { gl_FragColor = one + s[0].v + s[1].v * s[1].list[2] + many[0] + many[1] + many[2]; }");
    return ["one", "one[0]", "many", "many[0]", "many[2]", "many[3]", "many[-1]", "many[]", "many[00]", "many[2", "s", "s[1]", "s[1].v", "s[0].list", "s[1].list[2]", "s.v", "unused", "missing", "",
      "gl_DepthRange.near", "webgl_a", "_webgl_a"].map(function (name) { return name + " " + (gl.getUniformLocation(it, name) !== null); }).concat(gl.getError());
  },
  "getUniformLocation: names that no shader can have": function (gl) {
    var it = program(gl);
    var result = [gl.getUniformLocation(it, "a\u00fc"), gl.getError(), gl.getUniformLocation(it, "a$"), gl.getError()];
    return result.concat(gl.getUniformLocation(it, repeat("a", 256)), gl.getError(), gl.getUniformLocation(it, repeat("a", 257)), gl.getError());
  },
  "getUniformLocation: a program that is not linked": function (gl) {
    return [gl.getUniformLocation(gl.createProgram(), "colour"), gl.getError()];
  },
  "getUniformLocation: a program of another context": function (gl) {
    return [gl.getUniformLocation(newContext().createProgram(), "colour"), gl.getError(), thrown(function () { gl.getUniformLocation(null, "colour"); })];
  },
  "uniform4f: a colour": function (gl) {
    var it = ready(gl);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 0.2, 1, 0.4);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 4, 4).join(), gl.getError()];
  },
  "uniform4f: elements of lists": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform vec4 many[2]; uniform bvec4 flags; void main() { gl_FragColor = flags.x && !flags.y ? many[0] + many[1] : vec4(0); }");
    gl.useProgram(it);
    gl.uniform4f(gl.getUniformLocation(it, "many[0]"), 1, 0, 0, 1);
    gl.uniform4f(gl.getUniformLocation(it, "many[1]"), 0, 0, 1, 0);
    gl.uniform4f(gl.getUniformLocation(it, "flags"), 0.5, 0, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 4, 4).join(), gl.getError()];
  },
  "uniform4f: no location": function (gl) {
    gl.uniform4f(null, 1, 2, 3, 4);
    gl.uniform4f(undefined, 1, 2, 3, 4);
    var it = ready(gl);
    gl.uniform4f(null, 1, 2, 3, 4);
    return [gl.getError(), thrown(function () { gl.uniform4f({}, 1, 2, 3, 4); }), thrown(function () { gl.uniform4f(0, 1, 2, 3, 4); }), gl.getError()];
  },
  "uniform4f: no program in use": function (gl) {
    gl.uniform4f(gl.getUniformLocation(program(gl), "colour"), 1, 0, 0, 1);
    return [gl.getError()];
  },
  "uniform4f: a location of another program": function (gl) {
    ready(gl);
    gl.uniform4f(gl.getUniformLocation(program(gl), "colour"), 1, 0, 0, 1);
    return [gl.getError()];
  },
  "uniform4f: a location of another context": function (gl) {
    ready(gl);
    var other = newContext();
    gl.uniform4f(other.getUniformLocation(program(other), "colour"), 1, 0, 0, 1);
    return [gl.getError()];
  },
  "uniform4f: other types": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform vec3 a; uniform ivec4 b; uniform mat2 c; uniform float d; uniform sampler2D e; uniform bvec4 f; uniform bool g;" +
      "void main() { gl_FragColor = vec4(a, d) + vec4(b) + vec4(c[0], c[1]) + texture2D(e, a.xy) + vec4(f) + float(g); }");
    gl.useProgram(it);
    return ["a", "b", "c", "d", "e", "f", "g"].map(function (name) { gl.uniform4f(gl.getUniformLocation(it, name), 1, 2, 3, 4); return name + " " + gl.getError(); });
  },

  // ---- buffers -------------------------------------------------------------------------------------------

  "bindBuffer: both targets, and none": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, undefined);
    return [gl.getError()];
  },
  "bindBuffer: a wrong target": function (gl) {
    gl.bindBuffer(gl.TEXTURE_2D, gl.createBuffer());
    var first = gl.getError();
    gl.bindBuffer(gl.TEXTURE_2D, null);
    return [first, gl.getError()];
  },
  "bindBuffer: a buffer keeps its first target": function (gl) {
    var it = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, it);
    var first = gl.getError();
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    return [first, gl.getError()];
  },
  "bindBuffer: a buffer of another context": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, newContext().createBuffer());
    return [gl.getError(), thrown(function () { gl.bindBuffer(gl.ARRAY_BUFFER, {}); }), thrown(function () { gl.bindBuffer(gl.ARRAY_BUFFER, 0); })];
  },
  "bufferData: sizes": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    return [16, 0, NaN, "16", true, 2.9, -1, {}].map(function (size) { gl.bufferData(gl.ARRAY_BUFFER, size, gl.STATIC_DRAW); return gl.getError(); });
  },
  "bufferData: data": function (gl) {
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    return [new ArrayBuffer(8), new Uint8Array(3), new Float32Array(2), new DataView(new ArrayBuffer(8), 2, 3), new Uint8Array(0), null, undefined].map(function (data) {
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, data, gl.DYNAMIC_DRAW);
      return gl.getError();
    });
  },
  "bufferData: part of a buffer": function (gl) {
    ready(gl);
    var numbers = new Float32Array([9, 9, -1, -1, 3, -1, -1, 3, 9]);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(numbers.buffer, 8, 6), gl.STREAM_DRAW);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 7, 7).join(), gl.getError()];
  },
  "bufferData: detached and resizable buffers": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    var resizable = new ArrayBuffer(8, { maxByteLength: 16 });
    var array = new Uint8Array(8), view = new DataView(new ArrayBuffer(8), 2), buffer = new ArrayBuffer(8);
    [array.buffer, view.buffer, buffer].forEach(function (it) { it.transfer(); });
    return [resizable, new Uint8Array(resizable), array, view, buffer].map(function (data) {
      var store = thrown(function () { gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW); }) + " " + gl.getError();
      return store + ", " + thrown(function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, data); }) + " " + gl.getError();
    });
  },
  "bufferData: what is copied stays": function (gl) {
    ready(gl);
    var numbers = new Float32Array([-1, -1, 3, -1, -1, 3]);
    gl.bufferData(gl.ARRAY_BUFFER, numbers, gl.STATIC_DRAW);
    for (var i = 0; i < 6; i++) numbers[i] = 0;
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 7, 7).join(), gl.getError()];
  },
  "bufferData: new memory is zero": function (gl) {
    ready(gl);
    var it = program(gl, "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 2.0; }");
    gl.useProgram(it);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 1, 0, 1);
    gl.bufferData(gl.ARRAY_BUFFER, 24, gl.STATIC_DRAW);
    gl.drawArrays(gl.POINTS, 0, 3);
    return [pixel(gl, 3, 3).join(), pixel(gl, 4, 4).join(), pixel(gl, 0, 0).join(), gl.getError()];
  },
  "bufferData: no buffer, a wrong target, a wrong use": function (gl) {
    gl.bufferData(gl.ARRAY_BUFFER, 4, gl.STATIC_DRAW);
    var result = [gl.getError()];
    gl.bufferData(gl.TEXTURE_2D, 4, gl.STATIC_DRAW);
    result.push(gl.getError());
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, 4, gl.FLOAT);
    result.push(gl.getError());
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(4), 0x88E1); // STREAM_READ, which only WebGL 2 has
    result.push(gl.getError());
    gl.bufferData(gl.TEXTURE_2D, null, gl.FLOAT);
    return result.concat(gl.getError(), gl.getError());
  },

  // ---- vertices ------------------------------------------------------------------------------------------

  "enableVertexAttribArray: indices": function (gl) {
    return [0, 7, 8, 1000, -1, NaN].map(function (index) { gl.enableVertexAttribArray(index); return index === 8 ? "depends" : gl.getError(); });
  },
  "vertexAttribPointer: sizes and types": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    var result = [];
    [0, 1, 4, 5, -1].forEach(function (size) { gl.vertexAttribPointer(0, size, gl.FLOAT, false, 0, 0); result.push(gl.getError()); });
    [gl.BYTE, gl.UNSIGNED_BYTE, gl.SHORT, gl.UNSIGNED_SHORT, gl.FLOAT, gl.INT, gl.UNSIGNED_INT, 0x140C, 0x140B, 0].forEach(function (type) {
      gl.vertexAttribPointer(0, 2, type, true, 0, 0);
      result.push(gl.getError());
    });
    return result;
  },
  "vertexAttribPointer: strides and offsets": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    return [[0, 0], [255, 0], [256, 0], [-1, 0], [8, 4], [6, 0], [8, 2], [0, -4], [0, 4294967296], [0, NaN], [8, 4.9]].map(function (pair) {
      gl.vertexAttribPointer(1, 1, pair[0] === 255 ? gl.BYTE : gl.FLOAT, false, pair[0], pair[1]);
      return pair.join() + " " + gl.getError();
    });
  },
  "vertexAttribPointer: no buffer": function (gl) {
    gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 0, 0);
    var first = gl.getError();
    gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 0, 16);
    return [first, gl.getError()];
  },
  "vertexAttribPointer: a wrong index": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.vertexAttribPointer(1000, 4, gl.FLOAT, false, 0, 0);
    return [gl.getError()];
  },
  "vertexAttribPointer: several mistakes at once": function (gl) {
    var result = [];
    var one = function (values) {
      gl.vertexAttribPointer(values[0], values[1], values[2], false, values[3], values[4]);
      result.push(gl.getError(), gl.getError());
    };
    // Without a buffer and with the offset 0, Chromium looks at nothing but the index. That is not a rule.
    var tries = [[1000, 5, 0, -1, -1], [0, 5, 0, -1, -1], [0, 4, 0, -1, -1], [0, 4, gl.FLOAT, -1, -1], [0, 4, gl.FLOAT, 6, 2], [0, 4, gl.FLOAT, 8, 2],
      [0, 4, 0, 0, 2], [0, 4, gl.FLOAT, 257, 2], [0, 4, 0, 0, 4294967296], [1000, 4, 0, 0, 4294967296]];
    tries.forEach(one);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    tries.forEach(one);
    [[0, 5, 0, 0, 0], [0, 4, 0, -1, 0], [0, 4, 0, 256, 0], [0, 5, gl.FLOAT, 6, 0], [0, 4, gl.FLOAT, 257, 0]].forEach(one);
    return result;
  },

  // ---- drawing -------------------------------------------------------------------------------------------

  "viewport: where a triangle goes": function (gl) {
    ready(gl);
    gl.viewport(2, 1, 3, 4);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 2, 1).join(), pixel(gl, 4, 4).join(), pixel(gl, 1, 1).join(), pixel(gl, 5, 1).join(), pixel(gl, 2, 0).join(), pixel(gl, 2, 5).join(), gl.getError()];
  },
  "viewport: sizes": function (gl) {
    return [[0, 0, 0, 0], [-5, -5, 20, 20], [0, 0, -1, 1], [0, 0, 1, -1], [0, 0, 2147483647, 2147483647], [0, 0, 2147483648, 1]].map(function (box) {
      gl.viewport(box[0], box[1], box[2], box[3]);
      return gl.getError();
    });
  },
  "clearColor: values": function (gl) {
    return [[0.2, 0.4, 0.6, 0.8], [-1, 2, 0, 1], [NaN, 1, 1, 1], [Infinity, -Infinity, 0.5, 1]].map(function (colour, index) {
      gl.clearColor(colour[0], colour[1], colour[2], colour[3]);
      gl.clear(gl.COLOR_BUFFER_BIT);
      var got = pixel(gl, 0, 0);
      return (index === 3 ? [got[0], got[1], got[3]] : got).join() + " " + gl.getError();
    });
  },
  "clear: which buffers": function (gl) {
    var result = [0, gl.COLOR_BUFFER_BIT, gl.DEPTH_BUFFER_BIT, gl.STENCIL_BUFFER_BIT, gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT, 1, 0x8000, gl.COLOR_BUFFER_BIT | 1, -1];
    gl.clearColor(1, 1, 1, 1);
    return result.map(function (mask) { gl.clear(mask); return gl.getError(); }).concat(pixel(gl, 0, 0).join());
  },
  "clear: a new context is empty": function (gl) {
    return [pixel(gl, 0, 0).join(), pixel(gl, 7, 7).join(), gl.getError()];
  },
  "drawArrays: a triangle": function (gl) {
    var it = ready(gl);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1]), gl.STATIC_DRAW);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [pixel(gl, 0, 0).join(), pixel(gl, 6, 0).join(), pixel(gl, 0, 6).join(), pixel(gl, 7, 7).join(), pixel(gl, 5, 5).join(), gl.getError()];
  },
  "drawArrays: every mode": function (gl) {
    ready(gl);
    return [gl.POINTS, gl.LINES, gl.LINE_LOOP, gl.LINE_STRIP, gl.TRIANGLES, gl.TRIANGLE_STRIP, gl.TRIANGLE_FAN, 7, -1].map(function (mode) {
      gl.drawArrays(mode, 0, 3);
      return gl.getError();
    });
  },
  "drawArrays: first and count": function (gl) {
    ready(gl);
    return [[0, 0], [0, 1], [1, 2], [3, 0], [-1, 3], [0, -1], [-1, 0], [1000, 0], [2147483647, 0], [4294967295, 1], [0, 4294967295]].map(function (range) {
      gl.drawArrays(gl.POINTS, range[0], range[1]);
      return range.join() + " " + gl.getError();
    });
  },
  "drawArrays: vertices outside the buffer": function (gl) {
    ready(gl);
    return [[0, 4], [3, 1], [2, 2], [1000, 1], [2147483647, 1]].map(function (range) {
      gl.drawArrays(gl.POINTS, range[0], range[1]);
      return range.join() + " " + outside(gl);
    });
  },
  "drawArrays: no program": function (gl) {
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [gl.getError()];
    gl.drawArrays(gl.TRIANGLES, 0, 0);
    result.push(gl.getError());
    gl.drawArrays(99, 0, 3);
    result.push(gl.getError());
    gl.drawArrays(gl.TRIANGLES, -1, 3);
    return result.concat(gl.getError());
  },
  "drawArrays: a list without a buffer": function (gl) {
    ready(gl);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    return [[gl.TRIANGLES, 0, 3], [gl.TRIANGLES, 0, 0], [99, 0, 3], [gl.TRIANGLES, -1, 3], [gl.TRIANGLES, 0, -1]].map(function (values) {
      gl.drawArrays(values[0], values[1], values[2]);
      return gl.getError();
    });
  },
  "drawArrays: several mistakes at once": function (gl) {
    ready(gl);
    return [[99, -1, 3], [99, 0, -1], [99, 0, 0], [99, 0, 4]].map(function (values) {
      gl.drawArrays(values[0], values[1], values[2]);
      return gl.getError();
    });
  },
  "drawArrays: a list that the program does not use": function (gl) {
    ready(gl);
    gl.enableVertexAttribArray(5);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [gl.getError()];
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.vertexAttribPointer(5, 4, gl.FLOAT, false, 0, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(gl.getError(), pixel(gl, 4, 4).join());
  },
  "drawArrays: strides and offsets at the end of a buffer": function (gl) {
    ready(gl);
    var draw = function (values) {
      gl.vertexAttribPointer(0, values[0], gl.FLOAT, false, values[1], values[2]);
      gl.drawArrays(gl.POINTS, 0, values[3]);
    };
    // The buffer has 24 bytes.
    var inside = [[2, 8, 0, 3], [2, 12, 0, 2], [2, 12, 4, 2], [2, 16, 0, 2], [2, 16, 8, 1], [4, 0, 0, 1], [1, 20, 0, 2]].map(function (values) {
      draw(values);
      return values.join() + " " + gl.getError();
    });
    return inside.concat([[2, 8, 4, 3], [4, 0, 0, 2], [1, 20, 4, 2], [2, 12, 4, 3]].map(function (values) {
      draw(values);
      return values.join() + " " + outside(gl);
    }));
  },
  "drawArrays: a list that is off has one value": function (gl) {
    var it = program(gl, "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 64.0; }");
    gl.useProgram(it);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 1, 0, 1);
    gl.drawArrays(gl.POINTS, 0, 1);
    return [pixel(gl, 0, 0).join(), gl.getError()];
  },
  "drawArrays: bytes and shorts": function (gl) {
    ready(gl);
    gl.bufferData(gl.ARRAY_BUFFER, new Int8Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.vertexAttribPointer(0, 2, gl.BYTE, false, 0, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var first = pixel(gl, 7, 7).join();
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.bufferData(gl.ARRAY_BUFFER, new Int16Array([-32767, -32767, 32767, -32767, -32767, 32767]), gl.STATIC_DRAW);
    gl.vertexAttribPointer(0, 2, gl.SHORT, true, 4, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [first, pixel(gl, 0, 0).join(), pixel(gl, 7, 7).join(), gl.getError()];
  },

  // ---- reading -------------------------------------------------------------------------------------------

  "readPixels: a box": function (gl) {
    ready(gl);
    gl.viewport(0, 0, 2, 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var pixels = new Uint8Array(3 * 2 * 4);
    gl.readPixels(0, 0, 3, 2, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
    return [Array.prototype.slice.call(pixels).join(), gl.getError()];
  },
  "readPixels: what lies outside stays": function (gl) {
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    return [[-1, -1, 2, 2], [7, 7, 2, 2], [-5, 0, 2, 2], [8, 0, 2, 2], [0, -5, 2, 2], [0, 8, 2, 2], [-2147483648, 0, 2, 2], [2147483647, 0, 2, 2], [0, 2147483647, 2, 2],
      [0, -2147483648, 2, 2]].map(function (box) {
      var pixels = new Uint8Array(2 * 2 * 4);
      for (var i = 0; i < 16; i++) pixels[i] = 7;
      gl.readPixels(box[0], box[1], box[2], box[3], gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return Array.prototype.slice.call(pixels).join() + " " + gl.getError();
    });
  },
  "readPixels: sizes": function (gl) {
    var pixels = new Uint8Array(16);
    return [[0, 0], [0, 5], [-1, 1], [1, -1], [2, 2], [2, 3], [5, 1], [4, 1], [65536, 65536], [2147483647, 2147483647]].map(function (size) {
      gl.readPixels(0, 0, size[0], size[1], gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return size.join() + " " + gl.getError();
    });
  },
  "readPixels: formats and types": function (gl) {
    var pixels = new Uint8Array(64);
    return [[gl.RGBA, gl.UNSIGNED_BYTE], [gl.RGB, gl.FLOAT], [gl.ALPHA, gl.UNSIGNED_BYTE], [gl.RGBA, gl.FLOAT], [gl.RGBA, gl.UNSIGNED_SHORT_4_4_4_4], [gl.LUMINANCE, gl.UNSIGNED_BYTE],
      [gl.DEPTH_COMPONENT, gl.UNSIGNED_BYTE], [0, gl.UNSIGNED_BYTE], [gl.RGBA, 0], [0x8D99, gl.UNSIGNED_BYTE], [gl.RGBA, gl.INT]].map(function (pair) {
      gl.readPixels(0, 0, 1, 1, pair[0], pair[1], pixels);
      return pair.join() + " " + gl.getError();
    });
  },
  "readPixels: where to": function (gl) {
    var result = [null, new Uint8Array(4), new Uint8ClampedArray(4), new Int8Array(4), new Uint16Array(2), new Float32Array(1), new DataView(new ArrayBuffer(4)), new Uint8Array(new ArrayBuffer(9), 5), new Uint8Array(3)].map(function (pixels) {
      gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
      return gl.getError();
    });
    return result.concat(thrown(function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new ArrayBuffer(4)); }), thrown(function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, [0, 0, 0, 0]); }),
      thrown(function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE); }));
  },
  "readPixels: into part of a buffer": function (gl) {
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var all = new Uint8Array(12);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(all.buffer, 4, 6));
    return [Array.prototype.slice.call(all).join(), gl.getError()];
  },
  "readPixels: several mistakes at once": function (gl) {
    var result = [];
    [[-1, 1, 0, 0, null], [1, 1, 0, 0, null], [-1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Float32Array(9)], [1, 1, gl.RGB, gl.UNSIGNED_BYTE, new Float32Array(9)], [-1, 1, 0, 0, new Uint8Array(9)],
      [9, 9, gl.RGBA, gl.FLOAT, new Uint8Array(1)], [1, 1, 0, 0, new Uint8Array(9)], [1, 1, 0, gl.FLOAT, new Uint8Array(9)], [-1, 1, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(9)],
      [9, 9, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(1)], [1, 1, gl.RGB, gl.UNSIGNED_SHORT_5_6_5, new Uint16Array(9)], [-1, 1, gl.RGB, gl.UNSIGNED_SHORT_5_6_5, new Uint16Array(9)],
      [65536, 65536, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(1)], [30000, 30000, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(1)], [-1, 1, gl.RGBA, gl.UNSIGNED_BYTE, null]].forEach(function (values) {
      gl.readPixels(0, 0, values[0], values[1], values[2], values[3], values[4]);
      result.push(gl.getError(), gl.getError());
    });
    return result;
  }
});
