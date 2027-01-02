// Vertex arrays, drawing several times at once, attributes with whole numbers, and indices that begin a new strip.

// A program for WebGL 2 in use
function use(gl, vertex, fragment) {
  var it = program(gl, "#version 300 es\n" + vertex, "#version 300 es\nprecision highp float; precision highp int; " + (fragment || "out vec4 colour; void main() { colour = vec4(1.0); }"));
  gl.useProgram(it);
  return it;
}

function list(gl, index, size, numbers) {
  var it = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, it);
  gl.bufferData(gl.ARRAY_BUFFER, numbers, gl.STATIC_DRAW);
  gl.enableVertexAttribArray(index);
  gl.vertexAttribPointer(index, size, gl.FLOAT, false, 0, 0);
  return it;
}

// One character for each pixel: a dot if it is as it was
function picture(gl, size) {
  var all = new Uint8Array(size * size * 4), lines = [];
  gl.readPixels(0, 0, size, size, gl.RGBA, gl.UNSIGNED_BYTE, all);
  for (var y = size - 1; y >= 0; y--) { var line = ""; for (var x = 0; x < size; x++) { var i = (y * size + x) * 4; line += all[i + 3] === 0 ? "." : Math.round((all[i] * 9) / 255); } lines.push(line); }
  return lines;
}

function empty(gl) { gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); }

// Draws a point for each vertex in the row of its instance. What a shader makes of an attribute is the brightness.
var ROWS = "void main() { gl_Position = vec4((float(gl_VertexID) + 0.5) / 4.0 - 1.0, (float(gl_InstanceID) + 0.5) / 4.0 - 1.0, 0.0, 1.0); gl_PointSize = 1.0; shade = value(); }";
var SHADE = "in float shade; out vec4 colour; void main() { colour = vec4(shade, 0.0, 0.0, 1.0); }";

Object.assign(cases, {
  // ---- vertex arrays ------------------------------------------------------------------------------
  "createVertexArray: what belongs to one": function (gl) {
    var first = gl.createVertexArray(), second = gl.createVertexArray(), result = [gl.isVertexArray(first), gl.getParameter(gl.VERTEX_ARRAY_BINDING)], one = gl.createBuffer(), indices = gl.createBuffer();
    var say = function (label) {
      var bound = gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING), own = gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING);
      result.push(label + ": " + [gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_ENABLED), own === one ? "one" : own, gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_SIZE), gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_TYPE), gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_STRIDE), gl.getVertexAttribOffset(1, gl.VERTEX_ATTRIB_ARRAY_POINTER),
        gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_DIVISOR), gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_INTEGER), gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_NORMALIZED), bound === indices ? "indices" : bound, show(gl.getVertexAttrib(1, gl.CURRENT_VERTEX_ATTRIB)), gl.getParameter(gl.ARRAY_BUFFER_BINDING) === one].join(" ") + " " + error(gl));
    };
    gl.bindVertexArray(first);
    result.push(gl.isVertexArray(first), gl.getParameter(gl.VERTEX_ARRAY_BINDING) === first);
    gl.bindBuffer(gl.ARRAY_BUFFER, one);
    gl.enableVertexAttribArray(1);
    gl.vertexAttribIPointer(1, 3, gl.SHORT, 8, 2);
    gl.vertexAttribDivisor(1, 5);
    gl.vertexAttrib4f(1, 1, 2, 3, 4);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    say("first");
    gl.bindVertexArray(second);
    say("second");
    gl.bindVertexArray(null);
    say("none");
    gl.bindVertexArray(first);
    say("first again");
    gl.deleteVertexArray(first);
    say("deleted");
    return result.concat(gl.isVertexArray(first), gl.getParameter(gl.VERTEX_ARRAY_BINDING), error(gl));
  },
  "deleteBuffer: a vertex array that is not bound keeps it": function (gl) {
    use(gl, "in vec2 p; void main() { gl_Position = vec4(p, 0.0, 1.0); }");
    var array = gl.createVertexArray(), result = [];
    gl.bindVertexArray(array);
    var it = list(gl, 0, 2, new Float32Array([-1, -1, 3, -1, -1, 3])), indices = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    gl.deleteBuffer(it);
    gl.deleteBuffer(indices);
    result.push(gl.isBuffer(it), gl.isBuffer(indices));
    gl.bindVertexArray(array);
    result.push(gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING) === it, gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING) === indices);
    empty(gl);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(error(gl) + " " + pixel(gl, 1, 1));
    empty(gl);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0);
    return result.concat(error(gl) + " " + pixel(gl, 1, 1), error(gl));
  },

  // ---- whole numbers ------------------------------------------------------------------------------
  "vertexAttribI4i and the like: the value that all vertices get": function (gl) {
    var result = [], say = function (label) { result.push(label + ": " + show(gl.getVertexAttrib(2, gl.CURRENT_VERTEX_ATTRIB)) + " " + error(gl)); };
    say("at first");
    gl.vertexAttribI4i(2, 1, -2, 2147483647, -2147483648);
    say("signed");
    gl.vertexAttribI4ui(2, 1, 4294967295, 2147483648, 0);
    say("unsigned");
    gl.vertexAttribI4iv(2, [5, 6, 7, 8, 9]);
    say("a list");
    gl.vertexAttribI4iv(2, new Int32Array([-5, 6, -7, 8]));
    say("an array");
    gl.vertexAttribI4uiv(2, [5, 6, 7, 8]);
    say("a list without signs");
    gl.vertexAttribI4uiv(2, new Uint32Array([5, 6, 7, 4294967295]));
    say("an array without signs");
    gl.vertexAttrib2f(2, 0.5, 1.5);
    say("fractions");
    return result;
  },
  "vertexAttribI4i and the like: what a shader gets": function (gl) {
    var it = use(gl, "in ivec4 i; in uvec4 u; flat out ivec4 a; flat out uvec4 b; void main() { a = i; b = u; gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 8.0; }",
      "flat in ivec4 a; flat in uvec4 b; out vec4 o; void main() { o = vec4(a == ivec4(1, -2, 2147483647, -5), b == uvec4(1u, 4294967295u, 2147483648u, 7u), 0, 1); }"), i = gl.getAttribLocation(it, "i"), u = gl.getAttribLocation(it, "u");
    var drawn = function (label) { gl.clear(gl.COLOR_BUFFER_BIT); gl.drawArrays(gl.POINTS, 0, 1); return label + ": " + error(gl) + " " + pixel(gl, 4, 4); }, result = [];
    gl.vertexAttribI4i(i, 1, -2, 2147483647, -5);
    gl.vertexAttribI4ui(u, 1, 4294967295, 2147483648, 7);
    result.push(drawn("numbers"));
    gl.vertexAttribI4i(i, 0, 0, 0, 0);
    gl.vertexAttribI4ui(u, 0, 0, 0, 0);
    result.push(drawn("zeros"));
    gl.vertexAttribI4iv(i, [1, -2, 2147483647, -5]);
    gl.vertexAttribI4uiv(u, [1, 4294967295, 2147483648, 7]);
    return result.concat(drawn("lists"));
  },
  // Both sides of an attribute have to have the same kind of numbers (6.31).
  "vertexAttribI4i and the like: too few numbers, and no such attribute": function (gl) {
    var none = gl.getParameter(gl.MAX_VERTEX_ATTRIBS);
    return ["vertexAttribI4i", "vertexAttribI4ui", "vertexAttribI4iv", "vertexAttribI4uiv"].map(function (name) {
      var args = /v$/.test(name) ? [[1, 2, 3, 4]] : [1, 2, 3, 4], line = [0, none - 1, none, -1].map(function (index) { gl[name].apply(gl, [index].concat(args)); return error(gl); });
      if (/v$/.test(name)) [[], [1, 2, 3], [1, 2, 3, 4, 5]].forEach(function (list) { gl[name](0, list); line.push(error(gl)); });
      return name + " " + line.join(" ");
    });
  },
  "drawing: kinds of attributes": function (gl) {
    var types = { vec4: "a.x", ivec4: "float(a.x) / 2.0", uvec4: "float(a.x) / 2.0", float: "a", int: "float(a) / 2.0", uint: "float(a) / 2.0", mat2: "a[1].x" }, result = [], data = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, data);
    gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(256).fill(1), gl.STATIC_DRAW);
    Object.keys(types).forEach(function (type) {
      use(gl, "layout(location = 1) in " + type + " a; out float shade; float value() { return " + types[type] + "; } " + ROWS, SHADE);
      var line = [], play = function (label) { empty(gl); gl.drawArrays(gl.POINTS, 0, 1); line.push(label + " " + error(gl)); };
      gl.disableVertexAttribArray(1);
      gl.disableVertexAttribArray(2);
      gl.vertexAttrib4f(1, 1, 1, 1, 1);
      gl.vertexAttrib4f(2, 1, 1, 1, 1);
      play("float");
      gl.vertexAttribI4i(1, 1, 1, 1, 1);
      play("signed");
      gl.vertexAttribI4ui(1, 1, 1, 1, 1);
      play("unsigned");
      gl.enableVertexAttribArray(1);
      gl.vertexAttribPointer(1, 2, gl.FLOAT, false, 0, 0);
      play("list of floats");
      gl.vertexAttribPointer(1, 2, gl.INT, false, 0, 0);
      play("list of numbers that become floats");
      ["BYTE", "SHORT", "INT"].forEach(function (name) { gl.vertexAttribIPointer(1, 2, gl[name], 0, 0); play(name); });
      ["UNSIGNED_BYTE", "UNSIGNED_SHORT", "UNSIGNED_INT"].forEach(function (name) { gl.vertexAttribIPointer(1, 2, gl[name], 0, 0); play(name); });
      result.push(type + ": " + line.join(", "));
    });
    return result;
  },
  "drawing: kinds of attributes that nobody reads": function (gl) {
    use(gl, "in vec2 p; void main() { gl_Position = vec4(p, 0.0, 1.0); }");
    list(gl, 0, 2, new Float32Array([-1, -1, 3, -1, -1, 3]));
    gl.vertexAttribI4i(5, 1, 2, 3, 4);
    var result = [drawn(gl)];
    gl.enableVertexAttribArray(5);
    gl.vertexAttribIPointer(5, 1, gl.BYTE, 0, 0);
    return result.concat(drawn(gl));
  },
  "vertexAttribIPointer: every type": function (gl) {
    var result = [], bytes = new Uint8Array(64), view = new DataView(bytes.buffer), types = { BYTE: [1, "setInt8", -3], UNSIGNED_BYTE: [1, "setUint8", 253], SHORT: [2, "setInt16", -300], UNSIGNED_SHORT: [2, "setUint16", 65000], INT: [4, "setInt32", -70000], UNSIGNED_INT: [4, "setUint32", 4000000000] };
    Object.keys(types).forEach(function (name) {
      var it = types[name], isSigned = name.indexOf("UNSIGNED") < 0;
      for (var i = 0; i < 4; i++) view[it[1]](i * it[0], it[2] + i, true);
      use(gl, "layout(location = 0) in " + (isSigned ? "ivec4" : "uvec4") + " a; out float shade; float value() { return a == " + (isSigned ? "ivec4" : "uvec4") + "(" + [0, 1, 2, 3].map(function (k) { return it[2] + k + (isSigned ? "" : "u"); }).join() + ") ? 1.0 : 0.4; } " + ROWS, SHADE);
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ARRAY_BUFFER, bytes, gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0);
      gl.vertexAttribIPointer(0, 4, gl[name], 0, 0);
      empty(gl);
      gl.drawArrays(gl.POINTS, 0, 1);
      result.push(name + " " + pixel(gl, 0, 0) + " " + error(gl) + " " + gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_INTEGER));
    });
    return result;
  },
  // A shorter list is filled up with 0, 0 and 1.
  "vertexAttribIPointer: fewer numbers than the shader wants": function (gl) {
    use(gl, "layout(location = 0) in ivec4 a; out float shade; float value() { return float(a.x * 8 + a.y * 4 + a.z * 2 + a.w) / 15.0; } " + ROWS, SHADE);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Int16Array([1, 1, 1, 1]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    return [1, 2, 3, 4].map(function (size) { gl.vertexAttribIPointer(0, size, gl.SHORT, 0, 0); empty(gl); gl.drawArrays(gl.POINTS, 0, 1); return size + " " + pixel(gl, 0, 0) + " " + error(gl); });
  },
  "vertexAttribPointer: packed numbers and halves": function (gl) {
    var result = [], play = function (name, size, isNormalized, data, wanted) {
      use(gl, "layout(location = 0) in vec4 a; uniform vec4 wanted; out float shade; float value() { return all(lessThan(abs(a - wanted), vec4(0.01))) ? 1.0 : 0.4; } " + ROWS, SHADE);
      gl.uniform4fv(gl.getUniformLocation(gl.getParameter(gl.CURRENT_PROGRAM), "wanted"), wanted);
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
      gl.enableVertexAttribArray(0);
      gl.vertexAttribPointer(0, size, gl[name], isNormalized, 0, 0);
      empty(gl);
      gl.drawArrays(gl.POINTS, 0, 1);
      result.push(name + " " + isNormalized + " " + pixel(gl, 0, 0) + " " + error(gl));
    };
    // 1023, 512, 0 and 2
    play("UNSIGNED_INT_2_10_10_10_REV", 4, false, new Uint32Array([0x80080000 + 1023 + (0 << 20)]), [1023, 512, 0, 2]);
    play("UNSIGNED_INT_2_10_10_10_REV", 4, true, new Uint32Array([0x80080000 + 1023]), [1, 0.5, 0, 0.666]);
    // 511, -512, 1 and -2
    play("INT_2_10_10_10_REV", 4, false, new Uint32Array([(2 << 30 | 1 << 20 | 512 << 10 | 511) >>> 0]), [511, -512, 1, -2]);
    play("INT_2_10_10_10_REV", 4, true, new Uint32Array([(2 << 30 | 0 << 20 | 512 << 10 | 511) >>> 0]), [1, -1, 0, -1]);
    play("HALF_FLOAT", 3, false, new Uint16Array([0x3C00, 0xC000, 0x3800]), [1, -2, 0.5, 1]);
    play("INT", 2, false, new Int32Array([-3, 7]), [-3, 7, 0, 1]);
    play("INT", 2, true, new Int32Array([-2147483647, 2147483647]), [-1, 1, 0, 1]);
    play("UNSIGNED_INT", 2, true, new Uint32Array([4294967295, 2147483648]), [1, 0.5, 0, 1]);
    return result;
  },

  // ---- several instances --------------------------------------------------------------------------
  "drawArraysInstanced: divisors": function (gl) {
    use(gl, "layout(location = 0) in float a; layout(location = 1) in float b; out float shade; float value() { return a + b; } " + ROWS, SHADE);
    list(gl, 0, 1, new Float32Array([0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7]));
    list(gl, 1, 1, new Float32Array([0, 0.2, 0.4, 0.1]));
    var result = [], play = function (label, divisor, other, first, count, instances) {
      gl.vertexAttribDivisor(0, divisor);
      gl.vertexAttribDivisor(1, other);
      empty(gl);
      gl.drawArraysInstanced(gl.POINTS, first, count, instances);
      result.push(label + ": " + error(gl) + " " + picture(gl, 8).join("/"));
    };
    play("one for each instance", 0, 1, 0, 8, 4);
    play("one for two instances", 0, 2, 0, 8, 8);
    play("one for a thousand", 0, 1000, 2, 4, 4);
    // WebGL 1 wants one attribute that changes with every vertex. WebGL 2 does not.
    play("none for each vertex", 1, 2, 0, 4, 4);
    gl.vertexAttribDivisor(0, 0);
    gl.vertexAttribDivisor(1, 1);
    gl.drawArraysInstanced(gl.POINTS, 0, 4, 5);
    result.push("too many instances: " + outside(gl));
    gl.drawArraysInstanced(gl.POINTS, 2, 7, 1);
    return result.concat("too many vertices: " + outside(gl));
  },
  "drawArrays: a divisor without instances": function (gl) {
    use(gl, "layout(location = 0) in float a; out float shade; float value() { return a; } " + ROWS, SHADE);
    list(gl, 0, 1, new Float32Array([1, 0]));
    gl.vertexAttribDivisor(0, 1);
    empty(gl);
    gl.drawArrays(gl.POINTS, 0, 4);
    return [error(gl)].concat(picture(gl, 8)[7]);
  },
  "drawElementsInstanced: indices and instances": function (gl) {
    use(gl, "layout(location = 0) in float a; layout(location = 1) in float b; out float shade; float value() { return a + b; } " + ROWS, SHADE);
    list(gl, 0, 1, new Float32Array([0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7]));
    list(gl, 1, 1, new Float32Array([0, 0.2, 0.4, 0.1]));
    gl.vertexAttribDivisor(1, 1);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([7, 5, 3, 1, 0, 2]), gl.STATIC_DRAW);
    empty(gl);
    gl.drawElementsInstanced(gl.POINTS, 4, gl.UNSIGNED_SHORT, 2, 3);
    return [error(gl)].concat(picture(gl, 8));
  },
  "drawing: numbers of the vertex and of the instance": function (gl) {
    use(gl, "out float shade; float value() { return float(gl_VertexID * 2 + gl_InstanceID) / 18.0; } " + ROWS, SHADE);
    empty(gl);
    gl.drawArraysInstanced(gl.POINTS, 3, 4, 2);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 2, 7]), gl.STATIC_DRAW);
    var result = [error(gl)].concat(picture(gl, 8));
    empty(gl);
    gl.drawElements(gl.POINTS, 3, gl.UNSIGNED_BYTE, 0);
    return result.concat(error(gl), picture(gl, 8)[7]);
  },
  "vertexAttribDivisor: every attribute has one": function (gl) {
    var most = gl.getParameter(gl.MAX_VERTEX_ATTRIBS);
    gl.vertexAttribDivisor(most - 1, 2147483647);
    return [gl.getVertexAttrib(most - 1, gl.VERTEX_ATTRIB_ARRAY_DIVISOR), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_DIVISOR), error(gl)];
  },

  // ---- indices ------------------------------------------------------------------------------------
  "drawRangeElements: draws like drawElements": function (gl) {
    use(gl, "layout(location = 0) in float a; out float shade; float value() { return a; } " + ROWS, SHADE);
    list(gl, 0, 1, new Float32Array([0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7]));
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([1, 3, 5, 7]), gl.STATIC_DRAW);
    empty(gl);
    gl.drawRangeElements(gl.POINTS, 1, 7, 4, gl.UNSIGNED_SHORT, 0);
    return [error(gl), picture(gl, 8)[7]];
  },
  // The greatest number of a type is no index, but begins a new strip. A page cannot change that (6.18).
  "drawElements: indices that begin a new strip": function (gl) {
    use(gl, "layout(location = 0) in vec2 p; void main() { gl_Position = vec4(p / 4.0 - 1.0, 0.0, 1.0); gl_PointSize = 1.0; }");
    // Two squares with four corners each, and something in between
    list(gl, 0, 2, new Float32Array([0, 0, 2, 0, 0, 2, 2, 2, 5, 5, 7, 5, 5, 7, 7, 7]));
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    var result = [], types = { UNSIGNED_BYTE: [Uint8Array, 255], UNSIGNED_SHORT: [Uint16Array, 65535], UNSIGNED_INT: [Uint32Array, 4294967295] };
    Object.keys(types).forEach(function (name) {
      var stop = types[name][1];
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new types[name][0]([0, 1, 2, 3, stop, 4, 5, 6, 7]), gl.STATIC_DRAW);
      ["TRIANGLE_STRIP", "TRIANGLE_FAN", "LINE_STRIP", "POINTS"].forEach(function (mode) {
        empty(gl);
        gl.drawElements(gl[mode], 9, gl[name], 0);
        result.push(name + " " + mode + " " + error(gl) + " " + picture(gl, 8).join("/"));
      });
    });
    // With nothing but these, nothing is drawn, and with one missing vertex, the rest is checked.
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([255, 255, 255, 255, 0, 1, 2, 99]), gl.STATIC_DRAW);
    empty(gl);
    gl.drawElements(gl.TRIANGLE_STRIP, 4, gl.UNSIGNED_BYTE, 0);
    result.push("only these " + error(gl) + " " + pixel(gl, 1, 1));
    gl.drawElements(gl.TRIANGLE_STRIP, 4, gl.UNSIGNED_BYTE, 4);
    return result.concat("a vertex that is not there " + outside(gl, true), gl.isEnabled(gl.BLEND));
  },
  "drawElements: a large index": function (gl) {
    ready(gl);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array([0, 1, 4294967294]), gl.STATIC_DRAW);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_INT, 0);
    return [outside(gl, true), gl.getParameter(gl.MAX_ELEMENT_INDEX) >= 16777215];
  },
  // Two attributes in one place are a mistake in shaders of version 3.00 (6.17).
  "linkProgram: two attributes in one place": function (gl) {
    var link = function (vertex, fragment, places) {
      var it = gl.createProgram();
      gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, vertex));
      gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, fragment));
      for (var name in places) gl.bindAttribLocation(it, places[name], name);
      gl.linkProgram(it);
      return gl.getProgramParameter(it, gl.LINK_STATUS) + " " + error(gl);
    };
    var three = "#version 300 es\nprecision mediump float; out vec4 colour; void main() { colour = vec4(1); }", one = "void main() {}";
    return [
      link("#version 300 es\nlayout(location = 0) in vec4 a; layout(location = 0) in vec4 b; void main() { gl_Position = a + b; }", three, {}),
      link("#version 300 es\nin vec4 a; in vec4 b; void main() { gl_Position = a + b; }", three, { a: 1, b: 1 }),
      link("#version 300 es\nin vec4 a; in vec4 b; void main() { gl_Position = a; }", three, { a: 1, b: 1 }),
      link("#version 300 es\nlayout(location = 0) in mat2 a; layout(location = 1) in vec4 b; void main() { gl_Position = a[0].xxxx + b; }", three, {}),
      link("#version 300 es\nlayout(location = 2) in vec4 a; in vec4 b; void main() { gl_Position = a + b; }", three, { a: 5, b: 5 }),
      link("attribute vec4 a; attribute vec4 b; void main() { gl_Position = a + b; }", one, { a: 1, b: 1 })
    ];
  },
  "getVertexAttrib: names of WebGL 2": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    var say = function () { return ["VERTEX_ATTRIB_ARRAY_INTEGER", "VERTEX_ATTRIB_ARRAY_DIVISOR", "VERTEX_ATTRIB_ARRAY_NORMALIZED", "VERTEX_ATTRIB_ARRAY_TYPE"].map(function (name) { return gl.getVertexAttrib(0, gl[name]); }).join() + " " + error(gl); }, result = [say()];
    gl.vertexAttribPointer(0, 2, gl.BYTE, true, 0, 0);
    result.push(say());
    gl.vertexAttribIPointer(0, 2, gl.UNSIGNED_INT, 0, 0);
    result.push(say());
    gl.vertexAttribPointer(0, 4, gl.INT_2_10_10_10_REV, false, 0, 0);
    return result.concat(say());
  }
});
