// Shaders, programs and uniforms (M3-8).

var EVERY_UNIFORM = "precision mediump float; uniform float f; uniform vec2 f2; uniform vec3 f3; uniform vec4 f4; uniform int i; uniform ivec2 i2; uniform ivec3 i3; uniform ivec4 i4; uniform bool b; uniform bvec2 b2; uniform bvec3 b3; uniform bvec4 b4;" +
  "uniform mat2 m2; uniform mat3 m3; uniform mat4 m4; uniform sampler2D s; uniform samplerCube c; uniform float fa[3]; uniform vec2 va[2]; uniform sampler2D sa[2]; uniform bool ba[2]; uniform mat2 ma[2]; struct T { float x; vec2 y[2]; }; uniform T t; uniform T ta[2];" +
  "void main() { float r = f + f2.x + f3.x + f4.x + float(i) + float(i2.x) + float(i3.x) + float(i4.x) + float(b) + float(b2.x) + float(b3.x) + float(b4.x) + m2[0].x + m3[0].x + m4[0].x + texture2D(s, f2).x + textureCube(c, f3).x + fa[0] + fa[1] + fa[2] + va[0].x + va[1].x" +
  " + texture2D(sa[0], f2).x + texture2D(sa[1], f2).x + float(ba[0]) + float(ba[1]) + ma[0][0].x + ma[1][0].x + t.x + t.y[0].x + t.y[1].x + ta[0].x + ta[1].y[1].x; gl_FragColor = vec4(r); }";

// A program in use that has a uniform of every type.
function everything(gl) {
  var it = program(gl, null, EVERY_UNIFORM);
  gl.useProgram(it);
  it.at = function (name) { return gl.getUniformLocation(it, name); };
  it.value = function (name) { return show(gl.getUniform(it, it.at(name))); };
  return it;
}

Object.assign(cases, {
  // ---- shaders and programs ------------------------------------------------------------------------------

  "getShaderSource: what the page wrote": function (gl) {
    var it = gl.createShader(gl.VERTEX_SHADER), result = [gl.getShaderSource(it)];
    gl.shaderSource(it, "// \u00fc is no letter for shaders\nvoid main() { }");
    gl.compileShader(it);
    return result.concat(gl.getShaderSource(it), error(gl), each(gl, "getShaderSource", { "of another context": [newContext().createShader(gl.VERTEX_SHADER)] }), thrown(function () { gl.getShaderSource(null); }));
  },
  "getShaderPrecisionFormat: what every implementation has": function (gl) {
    var result = [];
    [gl.VERTEX_SHADER, gl.FRAGMENT_SHADER].forEach(function (type) {
      ["LOW_FLOAT", "MEDIUM_FLOAT", "HIGH_FLOAT", "LOW_INT", "MEDIUM_INT", "HIGH_INT"].forEach(function (name) {
        var it = gl.getShaderPrecisionFormat(type, gl[name]), least = { LOW_FLOAT: [1, 8], MEDIUM_FLOAT: [14, 10], HIGH_FLOAT: [62, 16], LOW_INT: [8, 0], MEDIUM_INT: [10, 0], HIGH_INT: [16, 0] }[name];
        result.push(it instanceof WebGLShaderPrecisionFormat && it.rangeMin >= least[0] && it.rangeMax >= least[0] && it.precision >= least[1]);
      });
    });
    return result.concat(error(gl), each(gl, "getShaderPrecisionFormat", { type: [0, gl.LOW_FLOAT], precision: [gl.VERTEX_SHADER, 0], both: [0, 0] }), Object.keys(WebGLShaderPrecisionFormat.prototype).join());
  },
  "getAttachedShaders: the vertex shader comes first": function (gl) {
    var it = gl.createProgram(), vertex = gl.createShader(gl.VERTEX_SHADER), fragment = gl.createShader(gl.FRAGMENT_SHADER), result = [gl.getAttachedShaders(it).length];
    gl.attachShader(it, fragment);
    result.push(gl.getAttachedShaders(it)[0] === fragment);
    gl.attachShader(it, vertex);
    var both = gl.getAttachedShaders(it);
    return result.concat(Array.isArray(both), both.length, both[0] === vertex, both[1] === fragment, error(gl), each(gl, "getAttachedShaders", { "of another context": [newContext().createProgram()] }), thrown(function () { gl.getAttachedShaders(null); }));
  },
  "detachShader: a program that is linked stays as it is": function (gl) {
    var it = ready(gl), vertex = gl.getAttachedShaders(it)[0], fragment = gl.getAttachedShaders(it)[1], other = gl.createShader(gl.VERTEX_SHADER);
    var result = each(gl, "detachShader", { "not attached": [it, other], "of another context": [it, newContext().createShader(gl.VERTEX_SHADER)], good: [it, vertex], again: [it, vertex] });
    gl.detachShader(it, fragment);
    result.push(gl.getAttachedShaders(it).length, gl.getProgramParameter(it, gl.LINK_STATUS), drawn(gl));
    gl.linkProgram(it);
    return result.concat(gl.getProgramParameter(it, gl.LINK_STATUS), error(gl), thrown(function () { gl.detachShader(it, null); }));
  },
  "deleteProgram: and deleteShader, and then every operation": function (gl) {
    var good = ready(gl), vertex = gl.getAttachedShaders(good)[0], at = gl.getUniformLocation(good, "colour"), result = [];
    var gone = function () { var it = program(gl); gl.deleteProgram(it); return it; }, goneShader = function () { var it = shader(gl, gl.VERTEX_SHADER, VERTEX); gl.deleteShader(it); return it; };
    var calls = [["attachShader", gone(), vertex], ["attachShader", good, goneShader()], ["bindAttribLocation", gone(), 0, "a"], ["bindAttribLocation", gone(), 0, "gl_a"], ["compileShader", goneShader()], ["deleteProgram", gone()], ["deleteShader", goneShader()], ["detachShader", gone(), vertex], ["detachShader", good, goneShader()], ["getActiveAttrib", gone(), 0], ["getActiveUniform", gone(), 0],
      ["getAttachedShaders", gone()], ["getAttribLocation", gone(), "position"], ["getProgramInfoLog", gone()], ["getProgramParameter", gone(), gl.LINK_STATUS], ["getProgramParameter", gone(), 0], ["getShaderInfoLog", goneShader()], ["getShaderParameter", goneShader(), gl.SHADER_TYPE], ["getShaderParameter", goneShader(), 0], ["getShaderSource", goneShader()], ["getUniform", gone(), at],
      ["getUniformLocation", gone(), "colour"], ["linkProgram", gone()], ["shaderSource", goneShader(), ""], ["useProgram", gone()], ["validateProgram", gone()], ["isProgram", gone()], ["isShader", goneShader()]];
    calls.forEach(function (call) { var answer = gl[call[0]].apply(gl, call.slice(1)); result.push(call[0] + " " + show(answer) + " " + error(gl)); });
    return result.concat(drawn(gl));
  },
  "bindAttribLocation: counts from the next link on": function (gl) {
    var source = "attribute vec4 a; attribute vec4 b; attribute mat3 m; attribute float unused; void main() { gl_Position = a + b + vec4(m[0], 1.0); }", result = [];
    var link = function (label, bindings) {
      var it = gl.createProgram();
      gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, source));
      gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, FRAGMENT));
      Object.keys(bindings).forEach(function (name) { gl.bindAttribLocation(it, bindings[name], name); });
      gl.linkProgram(it);
      result.push(label + ": " + gl.getProgramParameter(it, gl.LINK_STATUS) + " " + ["a", "b", "m", "unused"].map(function (name) { return gl.getAttribLocation(it, name); }).join() + " " + error(gl));
      return it;
    };
    var last = gl.getParameter(gl.MAX_VERTEX_ATTRIBS) - 1;
    link("nothing", {});
    link("one", { a: 3 });
    link("two", { a: 1, b: 0 });
    link("a matrix takes three", { m: 0 });
    link("a matrix at the end", { m: last - 2 });
    link("a matrix beyond the end", { m: last - 1 });
    // OpenGL ES lets two attributes share a place, and WebGL does not (6.31).
    link("two at one place", { a: 2, b: 2 });
    link("one inside of the matrix", { m: 0, a: 2 });
    link("with one that is not used", { a: 2, unused: 2 });
    link("with one that does not exist", { nothing: 0 });
    var it = program(gl), before = gl.getAttribLocation(it, "position");
    gl.bindAttribLocation(it, 5, "position");
    result.push(before, gl.getAttribLocation(it, "position"));
    gl.linkProgram(it);
    return result.concat(gl.getAttribLocation(it, "position"), error(gl));
  },
  // A matrix takes a place for each column, and the values of a column come from its own attribute.
  "bindAttribLocation: matrices of two and four columns": function (gl) {
    var source = "attribute vec4 position; attribute mat2 two; attribute mat4 four; varying vec4 v; void main() { gl_Position = position; v = vec4(two[0].x, two[1].y, four[2].z, four[3].w); }";
    var link = function (places) {
      var it = gl.createProgram();
      gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, source));
      gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }"));
      ["position", "two", "four"].forEach(function (name, i) { gl.bindAttribLocation(it, places[i], name); });
      gl.linkProgram(it);
      return it;
    };
    var last = gl.getParameter(gl.MAX_VERTEX_ATTRIBS) - 1;
    var result = [[0, 1, 3], [6, 0, 2], [0, 2, 1], [0, 4, 1], [2, 1, 3], [6, 0, 3], [1, 2, last - 3], [1, 2, last - 2], [1, last - 1, 2], [1, last, 2]].map(function (places) {
      var it = link(places);
      return places.map(function (place) { return place > 9 ? "last" + (place - last || "") : place; }).join() + " " + gl.getProgramParameter(it, gl.LINK_STATUS) + " " + ["position", "two", "four"].map(function (name, i) { return gl.getAttribLocation(it, name) === places[i]; }).join() + " " + error(gl);
    });
    gl.useProgram(link([0, 1, 3]));
    triangle(gl, 0);
    gl.vertexAttrib2f(1, 0.2, 0.9);
    gl.vertexAttrib2f(2, 0.9, 0.4);
    gl.vertexAttrib4f(5, 0.9, 0.9, 0.6, 0.9);
    gl.vertexAttrib4f(6, 0.9, 0.9, 0.9, 0.8);
    return result.concat(drawn(gl));
  },
  "bindAttribLocation: what is wrong": function (gl) {
    var it = gl.createProgram(), many = gl.getParameter(gl.MAX_VERTEX_ATTRIBS);
    return each(gl, "bindAttribLocation", { good: [it, 0, "a"], index: [it, many, "a"], gl_: [it, 0, "gl_a"], webgl_: [it, 0, "webgl_a"], _webgl_: [it, 0, "_webgl_a"], "index and gl_": [it, many, "gl_a"], character: [it, 0, "\u00fc"], tab: [it, 0, "a\tb"], "end of a line": [it, 0, "a\r\n"], bell: [it, 0, "a\u0007"], quote: [it, 0, "a'"], "index and character": [it, many, "\u00fc"],
      long: [it, 0, repeat("a", 257)], "long enough": [it, 0, repeat("a", 256)], empty: [it, 0, ""], "of another context": [newContext().createProgram(), 0, "a"] });
  },
  "getActiveAttrib: every attribute": function (gl) {
    var it = program(gl, "attribute float f; attribute vec2 f2; attribute vec3 f3; attribute vec4 f4; attribute mat2 m2; attribute mat3 m3; attribute float unused; void main() { gl_Position = f4 + vec4(f3, f) + vec4(f2, m2[0]) + vec4(m3[0], 1.0); }"), list = [];
    for (var i = 0; i < gl.getProgramParameter(it, gl.ACTIVE_ATTRIBUTES); i++) { var one = gl.getActiveAttrib(it, i); list.push(one.name + " " + one.type + " " + one.size + " " + (one instanceof WebGLActiveInfo)); }
    return list.sort().concat(error(gl), each(gl, "getActiveAttrib", { "too far": [it, i], negative: [it, -1], "not linked": [gl.createProgram(), 0], "of another context": [program(newContext()), 0] }), Object.keys(WebGLActiveInfo.prototype).join());
  },
  "getActiveUniform: every uniform": function (gl) {
    var it = everything(gl), list = [];
    for (var i = 0; i < gl.getProgramParameter(it, gl.ACTIVE_UNIFORMS); i++) { var one = gl.getActiveUniform(it, i); list.push(one.name + " " + one.type + " " + one.size); }
    // The order is up to the implementation. With some graphics cards, Chromium puts those with fewer bits first.
    return list.sort().concat(error(gl), each(gl, "getActiveUniform", { "too far": [it, i], negative: [it, -1], "not linked": [gl.createProgram(), 0], "of another context": [program(newContext()), 0] }));
  },
  "validateProgram: linked or not": function (gl) {
    var it = gl.createProgram(), read = function () { gl.validateProgram(it); return gl.getProgramParameter(it, gl.VALIDATE_STATUS) + " " + (gl.getProgramInfoLog(it).length > 0) + " " + error(gl); };
    var result = [read()];
    gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, VERTEX));
    gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, FRAGMENT));
    gl.linkProgram(it);
    result.push(gl.getProgramParameter(it, gl.VALIDATE_STATUS), read());
    framebuffer(gl);
    return result.concat(read(), each(gl, "validateProgram", { "of another context": [newContext().createProgram()] }), thrown(function () { gl.validateProgram(null); }));
  },

  // ---- uniforms --------------------------------------------------------------------------------------------

  "uniform: which function goes with which type": function (gl) {
    var it = everything(gl), one = [1], two = [1, 2], three = [1, 2, 3], four = [1, 2, 3, 4], nine = [1, 2, 3, 4, 5, 6, 7, 8, 9], sixteen = nine.concat(nine).slice(0, 16);
    var calls = { "1f": one, "2f": two, "3f": three, "4f": four, "1i": one, "2i": two, "3i": three, "4i": four, "1fv": [one], "2fv": [two], "3fv": [three], "4fv": [four], "1iv": [one], "2iv": [two], "3iv": [three], "4iv": [four], Matrix2fv: [false, four], Matrix3fv: [false, nine], Matrix4fv: [false, sixteen] };
    return ["f", "f2", "f3", "f4", "i", "i2", "i3", "i4", "b", "b2", "b3", "b4", "m2", "m3", "m4", "s", "c", "fa", "fa[1]", "va", "sa", "ba", "ma", "t.x", "ta[1].y"].map(function (name) {
      var good = [], bad = {};
      Object.keys(calls).forEach(function (call) {
        gl["uniform" + call].apply(gl, [it.at(name)].concat(calls[call]));
        var code = error(gl);
        if (code === "ok") good.push(call);
        else bad[code] = (bad[code] || 0) + 1;
      });
      return name + ": " + good.join() + " " + JSON.stringify(bad) + " " + it.value(name);
    });
  },
  "uniform: whole arrays and parts of them": function (gl) {
    var it = everything(gl), read = function () { return [0, 1, 2].map(function (i) { return it.value("fa[" + i + "]"); }).join(); }, result = [read()];
    gl.uniform1fv(it.at("fa"), [1, 2, 3]);
    result.push(read());
    gl.uniform1fv(it.at("fa[1]"), [4, 5, 6, 7]);
    result.push(read());
    gl.uniform1f(it.at("fa[2]"), 8);
    result.push(read());
    gl.uniform2fv(it.at("va"), new Float32Array([1, 2, 3, 4]));
    result.push(it.value("va[0]"), it.value("va[1]"));
    gl.uniform2f(it.at("va[1]"), 5, 6);
    result.push(it.value("va[0]"), it.value("va[1]"));
    gl.uniform2fv(it.at("va[1]"), [7, 8, 9, 10]);
    result.push(it.value("va[0]"), it.value("va[1]"));
    gl.uniform1iv(it.at("sa"), [3, 2, 1]);
    result.push(it.value("sa[0]"), it.value("sa[1]"));
    gl.uniform1iv(it.at("sa[1]"), [4, 5]);
    result.push(it.value("sa[0]"), it.value("sa[1]"));
    gl.uniform1i(it.at("ba[1]"), 1);
    result.push(it.value("ba[0]"), it.value("ba[1]"));
    gl.uniformMatrix2fv(it.at("ma[0]"), false, [1, 2, 3, 4, 5, 6, 7, 8]);
    result.push(it.value("ma[0]"), it.value("ma[1]"));
    gl.uniformMatrix2fv(it.at("ma[1]"), false, [9, 10, 11, 12, 13, 14, 15, 16]);
    return result.concat(it.value("ma[0]"), it.value("ma[1]"), error(gl));
  },
  "uniform: vectors of whole numbers in arrays": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform ivec2 two[3]; uniform bvec3 three[2]; void main() { gl_FragColor = vec4(two[0] + two[1] * 2 + two[2] * 3, vec2(three[0]) + vec2(three[1])) * 0.05; }"), result = [];
    var at = function (name) { return gl.getUniformLocation(it, name); }, read = function () { result.push(["two[0]", "two[1]", "two[2]", "three[0]", "three[1]"].map(function (name) { return show(gl.getUniform(it, at(name))); }).join(" ") + " " + error(gl)); };
    gl.useProgram(it);
    triangle(gl, 0);
    gl.uniform2iv(at("two"), [1, 2, 3, 4, 5, 6, 7, 8]);
    read();
    gl.uniform2iv(at("two[1]"), [9, 10, 11, 12, 13, 14]);
    read();
    gl.uniform2i(at("two[2]"), 0, 1);
    gl.uniform3iv(at("three[1]"), [0, 7, 0, 1, 1, 1]);
    gl.uniform3fv(at("three"), [0.5, 0, 0]);
    read();
    return result.concat(drawn(gl));
  },
  "uniform: true and false": function (gl) {
    var it = everything(gl);
    return [0, 0.5, -1, NaN].map(function (value) { gl.uniform1f(it.at("b"), value); return it.value("b"); }).concat([0, 7].map(function (value) { gl.uniform1i(it.at("b"), value); return it.value("b"); }),
      (gl.uniform3f(it.at("b3"), 0, 2, 0), it.value("b3")), (gl.uniform2iv(it.at("b2"), [1, 0]), it.value("b2")), error(gl));
  },
  "uniform: how many numbers": function (gl) {
    var it = everything(gl);
    return [].concat(
      each(gl, "uniform1fv", { none: [it.at("f"), []], two: [it.at("f"), [1, 2]], array: [it.at("fa"), [1, 2]], "wrong type": [it.at("i"), []] }), each(gl, "uniform2fv", { one: [it.at("f2"), [1]], three: [it.at("f2"), [1, 2, 3]], four: [it.at("f2"), [1, 2, 3, 4]], array: [it.at("va"), [1, 2, 3]], "wrong type": [it.at("f"), [1, 2, 3, 4]] }),
      each(gl, "uniform3fv", { two: [it.at("f3"), [1, 2]] }), each(gl, "uniform4fv", { five: [it.at("f4"), [1, 2, 3, 4, 5]] }), each(gl, "uniform1iv", { none: [it.at("i"), []], two: [it.at("i"), [1, 2]] }), each(gl, "uniform2iv", { one: [it.at("i2"), [1]] }), each(gl, "uniform3iv", { four: [it.at("i3"), [1, 2, 3, 4]] }), each(gl, "uniform4iv", { three: [it.at("i4"), [1, 2, 3]] }),
      each(gl, "uniformMatrix2fv", { three: [it.at("m2"), false, [1, 2, 3]], eight: [it.at("m2"), false, [1, 2, 3, 4, 5, 6, 7, 8]], transposed: [it.at("m2"), true, [1, 2, 3, 4]], "wrong type, transposed": [it.at("f"), true, [1, 2, 3, 4]] }), each(gl, "uniformMatrix3fv", { eight: [it.at("m3"), false, [1, 2, 3, 4, 5, 6, 7, 8]], transposed: [it.at("m3"), true, []] }),
      each(gl, "uniformMatrix4fv", { four: [it.at("m4"), false, [1, 2, 3, 4]], transposed: [it.at("m4"), 1, []] }));
  },
  "uniform: texture units": function (gl) {
    var it = everything(gl), many = gl.getParameter(gl.MAX_COMBINED_TEXTURE_IMAGE_UNITS);
    return [].concat(each(gl, "uniform1i", { last: [it.at("s"), many - 1], next: [it.at("s"), many], negative: [it.at("s"), -1] }), each(gl, "uniform1iv", { "one of two": [it.at("sa"), [1, many]], "beyond the array": [it.at("sa"), [1, 2, many]], "two for one": [it.at("s"), [1, many]] }), it.value("sa[0]"), it.value("s") === String(many - 1));
  },
  "uniform: locations that are of no use": function (gl) {
    var it = everything(gl), other = program(gl, null, EVERY_UNIFORM), foreign = gl.getUniformLocation(other, "f"), old = it.at("f"), stranger = newContext(), far = stranger.getUniformLocation(program(stranger), "colour");
    var result = [].concat(each(gl, "uniform1f", { none: [null, 1], "of another program": [foreign, 1], "of another context": [far, 1] }), each(gl, "uniform1fv", { "none, no numbers": [null, []], "of another program, no numbers": [foreign, []] }), each(gl, "uniformMatrix2fv", { "none, transposed": [null, true, []], "of another program, transposed": [foreign, true, []] }),
      each(gl, "getUniform", { "of another program": [it, foreign], "of another context": [it, far] }));
    gl.linkProgram(it);
    result = result.concat("linked again", each(gl, "uniform1f", { old: [old, 1], "new": [it.at("f"), 1] }), each(gl, "uniform1fv", { "old, no numbers": [old, []] }), each(gl, "getUniform", { old: [it, old] }));
    gl.useProgram(null);
    return result.concat("no program", each(gl, "uniform1f", { good: [it.at("f"), 2], none: [null, 1] }), it.value("f"), thrown(function () { gl.uniform1f({}, 1); }), thrown(function () { gl.getUniform(it, null); }), thrown(function () { gl.uniform1fv(null, null); }), thrown(function () { gl.uniform1fv(null, 1); }));
  },
  "uniform: every kind reaches the shader": function (gl) {
    var see = function (declaration, expression, set) {
      var it = program(gl, null, "precision mediump float; uniform " + declaration + "; void main() { gl_FragColor = " + expression + "; }");
      gl.useProgram(it);
      triangle(gl, 0);
      set(gl.getUniformLocation(it, "u"), it);
      return declaration + " " + drawn(gl);
    };
    return [
      see("float u", "vec4(u)", function (at) { gl.uniform1f(at, 0.2); }), see("vec2 u", "u.xyxy", function (at) { gl.uniform2f(at, 0.2, 0.4); }), see("vec3 u", "u.xyzx", function (at) { gl.uniform3fv(at, [0.2, 0.4, 0.6]); }), see("vec4 u", "u", function (at) { gl.uniform4fv(at, [0.2, 0.4, 0.6, 0.8]); }),
      see("int u", "vec4(u) * 0.2", function (at) { gl.uniform1i(at, 3); }), see("ivec2 u", "vec4(u, u) * 0.2", function (at) { gl.uniform2i(at, 1, 2); }), see("ivec3 u", "vec4(u, 1) * 0.2", function (at) { gl.uniform3iv(at, [1, 2, 3]); }), see("ivec4 u", "vec4(u) * 0.2", function (at) { gl.uniform4i(at, 1, 2, 3, 4); }),
      see("bool u", "vec4(u ? 0.2 : 0.4)", function (at) { gl.uniform1i(at, 1); }), see("bvec4 u", "vec4(u) * 0.2", function (at) { gl.uniform4f(at, 1, 0, 1, 0); }),
      see("mat2 u", "vec4(u * vec2(1.0, 0.0), u * vec2(0.0, 1.0))", function (at) { gl.uniformMatrix2fv(at, false, [0.2, 0.4, 0.6, 0.8]); }), see("mat3 u", "vec4(u * vec3(0.0, 1.0, 0.0), 1.0)", function (at) { gl.uniformMatrix3fv(at, false, [0, 0, 0, 0.2, 0.4, 0.6, 0, 0, 0]); }),
      see("mat4 u", "u * vec4(0.0, 0.0, 1.0, 0.0)", function (at) { gl.uniformMatrix4fv(at, false, [0, 0, 0, 0, 0, 0, 0, 0, 0.2, 0.4, 0.6, 0.8, 0, 0, 0, 0]); }), see("vec4 u[3]", "u[1]", function (at) { gl.uniform4fv(at, [0, 0, 0, 0, 0.2, 0.4, 0.6, 0.8, 0, 0, 0, 0]); }),
      see("vec4 u[3]", "u[2]", function (at, it) { gl.uniform4f(gl.getUniformLocation(it, "u[2]"), 0.2, 0.4, 0.6, 0.8); })
    ];
  },
  // Each program keeps its values when another one is in use.
  "uniform: a call that is refused changes nothing": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform vec4 one, many[2]; uniform int whole; uniform mat2 turn; uniform sampler2D image; void main() { gl_FragColor = one + many[0] + many[1] + vec4(turn[0], turn[1]) * float(whole) + texture2D(image, one.xy); }"), nine = [9, 9, 9, 9, 9, 9, 9, 9];
    var at = function (name) { return gl.getUniformLocation(it, name); };
    var see = function () { return ["one", "many[0]", "many[1]", "whole", "turn", "image"].map(function (name) { return show(gl.getUniform(it, at(name))); }).join(" "); };
    gl.useProgram(it);
    gl.uniform4f(at("one"), 1, 2, 3, 4);
    gl.uniform4fv(at("many"), [1, 2, 3, 4, 5, 6, 7, 8]);
    gl.uniform1i(at("whole"), 5);
    gl.uniformMatrix2fv(at("turn"), false, [1, 2, 3, 4]);
    gl.uniform1i(at("image"), 3);
    var before = see(), calls = {
      "two values for one": function () { gl.uniform4fv(at("one"), nine); },
      "one and a half": function () { gl.uniform4fv(at("many"), nine.slice(2)); },
      "too short a vector": function () { gl.uniform3f(at("one"), 9, 9, 9); },
      "a number for a vector": function () { gl.uniform1f(at("one"), 9); },
      "a real number for a whole one": function () { gl.uniform1f(at("whole"), 9); },
      "two whole numbers for one": function () { gl.uniform1iv(at("whole"), [9, 9]); },
      "a vector for a matrix": function () { gl.uniform4f(at("turn"), 9, 9, 9, 9); },
      "two matrices for one": function () { gl.uniformMatrix2fv(at("turn"), false, nine); },
      "a transposed matrix": function () { gl.uniformMatrix2fv(at("turn"), true, [9, 9, 9, 9]); },
      "a texture unit that is not there": function () { gl.uniform1i(at("image"), 1000); },
      "two texture units for one": function () { gl.uniform1iv(at("image"), [2, 2]); },
      "a real number for a texture unit": function () { gl.uniform1f(at("image"), 2); }
    };
    return [before].concat(Object.keys(calls).map(function (label) { calls[label](); return label + ": " + error(gl) + (see() === before ? "" : " " + see()); }));
  },
  "uniform: values stay with their program": function (gl) {
    var first = ready(gl), second = program(gl), at = gl.getUniformLocation(second, "colour");
    gl.useProgram(second);
    gl.uniform4f(at, 0, 1, 0, 1);
    var result = [drawn(gl)];
    gl.useProgram(first);
    result.push(drawn(gl));
    gl.linkProgram(second);
    gl.useProgram(second);
    return result.concat(drawn(gl), show(gl.getUniform(second, gl.getUniformLocation(second, "colour"))));
  },
  // Nobody promises more than 16 bits for mediump and lowp, and Mesa takes no more. But on PCs, browsers always calculate
  // with 32, and pages count on that: for noise, and for large numbers in textures, because samplers are lowp if nothing else
  // is said.
  "drawing: numbers have 32 bits, whatever a shader asks for": function (gl) {
    gl.getExtension("OES_texture_float");
    texture(gl, 1, 1);
    gl.texImage2D(gl.TEXTURE_2D, 0, isWebGL2 ? gl.RGBA32F : gl.RGBA, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float32Array([4096.25, 0, 0, 1]));
    sharp(gl);
    var result = ["lowp", "mediump", "highp"].map(function (precision) {
      var it = program(gl, "attribute vec4 position; attribute float large; varying " + precision + " float far; void main() { far = large; gl_Position = position; }",
        "precision " + precision + " float; precision " + precision + " int; uniform float many; uniform int whole; uniform sampler2D image; varying float far;" +
        "void main() { float more = many * 2.0; int twice = whole * 2; gl_FragColor = vec4(fract(more), fract(far), fract(texture2D(image, vec2(0.5)).r), twice / 1000 == 140 ? 1.0 : 0.0); }");
      gl.useProgram(it);
      triangle(gl, gl.getAttribLocation(it, "position"));
      var large = gl.getAttribLocation(it, "large");
      gl.disableVertexAttribArray(large);
      gl.vertexAttrib1f(large, 8192.25);
      gl.uniform1f(gl.getUniformLocation(it, "many"), 4096.125);
      gl.uniform1i(gl.getUniformLocation(it, "whole"), 70000);
      return precision + " " + drawn(gl);
    });

    // Every pixel gets another number. How many there are depends on the graphics card only a little.
    gl.useProgram(program(gl, null, "precision mediump float; float noise(vec2 at) { return fract(sin(dot(at, vec2(12.9898, 78.233))) * 43758.5453); } void main() { gl_FragColor = vec4(noise(gl_FragCoord.xy)); }"));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var seen = {};
    for (var i = 0; i < 64; i++) seen[pixel(gl, i % 8, i >> 3)[0]] = true;
    return result.concat(Object.keys(seen).length > 30, error(gl));
  },
  // Mesa reads from an accidental address for the first of these, and divides with the processor, which stops the
  // process for the second one. Neither may reach it (M4-11).
  "drawing: coordinates that are no number": function (gl) {
    var texel = new Uint8Array([10, 20, 30, 255]), result = [];
    ready(gl);
    ["texture2D(image, vec2(none / none))", "texture2DProj(image, vec3(none))", "texture2DProj(image, vec4(none), 1.0)", "textureCube(sky, vec3(none / none))"].forEach(function (read) {
      ["mediump", "highp"].forEach(function (precision) {
        var it = program(gl, null, "precision " + precision + " float; uniform sampler2D image; uniform samplerCube sky; void main() { float none = 0.0; gl_FragColor = " + read + "; }");
        gl.useProgram(it);
        gl.uniform1i(gl.getUniformLocation(it, "sky"), 1);
        [gl.NEAREST, gl.LINEAR].forEach(function (filter) {
          [gl.REPEAT, gl.CLAMP_TO_EDGE, gl.MIRRORED_REPEAT].forEach(function (wrap) {
            [gl.TEXTURE_2D, gl.TEXTURE_CUBE_MAP].forEach(function (target, unit) {
              gl.activeTexture(gl.TEXTURE0 + unit);
              if (unit) cube(gl, 1, 6, texel); else texture(gl, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, texel);
              gl.texParameteri(target, gl.TEXTURE_MIN_FILTER, filter);
              gl.texParameteri(target, gl.TEXTURE_MAG_FILTER, filter);
              gl.texParameteri(target, gl.TEXTURE_WRAP_S, wrap);
              gl.texParameteri(target, gl.TEXTURE_WRAP_T, wrap);
            });
            gl.clear(gl.COLOR_BUFFER_BIT);
            gl.drawArrays(gl.TRIANGLES, 0, 3);
            result.push(pixel(gl, 1, 1).join());
          });
        });
      });
    });
    return result.concat(error(gl), gl.isContextLost());
  },
  "drawing: the smallest whole number divided by minus one, and by zero": function (gl) {
    ready(gl);
    return ["least / minus", "least / (minus + 1)", "(least = least / minus)", "(least /= minus)", "(ivec2(least) / minus).y", "least * k / (k - 2)"].map(function (divide) {
      var it = program(gl, null, "precision mediump float; uniform highp int k; void main() { highp int least = -2147483647 - 1, minus = -1, result = " + divide + "; gl_FragColor = vec4(0.0, 1.0, result == 7 ? 1.0 : 0.0, 1.0); }");
      gl.useProgram(it);
      gl.uniform1i(gl.getUniformLocation(it, "k"), 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return divide + ": " + pixel(gl, 1, 1) + " " + error(gl);
    }).concat(gl.isContextLost());
  }
});
