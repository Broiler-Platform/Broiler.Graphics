// Uniforms without a sign, matrices that are not square, lists of which a part counts, and blocks of uniforms in buffers.

var FULL = "#version 300 es\nvoid main() { gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), 0.0, 1.0); }";

// A program in use that fills everything. The colour is what "main" makes of the uniforms.
function filling(gl, head, body) {
  var it = program(gl, FULL, "#version 300 es\nprecision highp float; precision highp int; out vec4 colour; " + head + " void main() { " + body + " }");
  gl.useProgram(it);
  return it;
}

// Green if something is right, and red if not
function right(gl, head, condition, set) {
  var it = filling(gl, head, "colour = " + condition + " ? vec4(0, 1, 0, 1) : vec4(1, 0, 0, 1);");
  set(it, function (name) { return gl.getUniformLocation(it, name); });
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  var found = pixel(gl, 1, 1).join();
  return (found === "0,255,0,255" ? "right" : found === "255,0,0,255" ? "wrong" : found) + " " + error(gl);
}

function block(gl, place, data) {
  var it = gl.createBuffer();
  gl.bindBuffer(gl.UNIFORM_BUFFER, it);
  gl.bufferData(gl.UNIFORM_BUFFER, data, gl.STATIC_DRAW);
  gl.bindBufferBase(gl.UNIFORM_BUFFER, place, it);
  return it;
}

var SIZES = { "2x3": 6, "2x4": 8, "3x2": 6, "3x4": 12, "4x2": 8, "4x3": 12, "2": 4, "3": 9, "4": 16 };

function count(length, first) { var list = []; for (var i = 0; i < length; i++) list.push((first === undefined ? 1 : first) + i); return list; }

Object.assign(cases, {
  "uniform1ui and the like: numbers without a sign": function (gl) {
    return [
      right(gl, "uniform uint a; uniform uvec2 b; uniform uvec3 c; uniform uvec4 d;", "a == 4294967295u && b == uvec2(1u, 2u) && c == uvec3(3u, 4u, 5u) && d == uvec4(6u, 7u, 8u, 4000000000u)", function (it, at) {
        gl.uniform1ui(at("a"), 4294967295); gl.uniform2ui(at("b"), 1, 2); gl.uniform3ui(at("c"), 3, 4, 5); gl.uniform4ui(at("d"), 6, 7, 8, 4000000000);
      }),
      right(gl, "uniform uint a[2]; uniform uvec2 b[2]; uniform uvec3 c[2]; uniform uvec4 d[2];", "a[1] == 2u && b[1] == uvec2(3u, 4u) && c[1] == uvec3(4u, 5u, 6u) && d[0] == uvec4(1u, 2u, 3u, 4u) && d[1] == uvec4(5u, 6u, 7u, 8u)", function (it, at) {
        gl.uniform1uiv(at("a"), count(2)); gl.uniform2uiv(at("b"), new Uint32Array(count(4))); gl.uniform3uiv(at("c[0]"), count(6)); gl.uniform4uiv(at("d"), count(8));
      }),
      right(gl, "uniform bool a; uniform bvec3 b; uniform bvec2 c;", "a && b == bvec3(true, false, true) && c == bvec2(false, true)", function (it, at) { gl.uniform1ui(at("a"), 7); gl.uniform3ui(at("b"), 1, 0, 2); gl.uniform2uiv(at("c"), [0, 5]); })
    ];
  },
  "uniform: the kind of a number has to be right": function (gl) {
    var it = filling(gl, "uniform float f; uniform int i; uniform uint u; uniform bool b; uniform uvec2 u2; uniform usampler2D s;", "colour = vec4(f + float(i) + float(u) + float(b) + float(u2.x) + float(texture(s, vec2(0)).x));"), at = {}, result = [];
    ["f", "i", "u", "b", "u2", "s"].forEach(function (name) { at[name] = gl.getUniformLocation(it, name); });
    Object.keys(at).forEach(function (name) {
      var line = [], play = function (operation, value) { gl[operation](at[name], value); line.push(operation + " " + error(gl)); };
      play("uniform1f", 1); play("uniform1i", 1); play("uniform1ui", 1); play("uniform1fv", [1]); play("uniform1iv", [1]); play("uniform1uiv", [1]);
      result.push(name + ": " + line.join(", "));
    });
    return result;
  },
  "uniformMatrix: every shape": function (gl) {
    return Object.keys(SIZES).map(function (shape) {
      var columns = Number(shape[0]), rows = Number(shape[2] || shape[0]), size = SIZES[shape], wanted = [], turned = [];
      for (var c = 0; c < columns; c++) for (var r = 0; r < rows; r++) { wanted.push("a[" + c + "][" + r + "] == " + (c * rows + r + 1) + ".0"); turned.push("b[1][" + c + "][" + r + "] == " + (r * columns + c + 1) + ".0"); }
      return shape + ": " + right(gl, "uniform mat" + shape + " a; uniform mat" + shape + " b[2];", wanted.concat(turned).join(" && "), function (it, at) {
        gl["uniformMatrix" + shape + "fv"](at("a"), false, count(size));
        gl["uniformMatrix" + shape + "fv"](at("b"), true, count(size, 50).concat(count(size)));
      });
    });
  },
  "uniform: a part of a list": function (gl) {
    var all = count(12), result = [right(gl, "uniform vec2 a[2]; uniform ivec2 b[2]; uniform uvec2 c[2]; uniform mat2 d; uniform mat2x3 e;",
      "a[0] == vec2(3, 4) && a[1] == vec2(5, 6) && b[0] == ivec2(11, 12) && b[1] == ivec2(0) && c[1] == uvec2(2u, 3u) && d == mat2(4, 5, 6, 7) && e == mat2x3(1, 3, 5, 2, 4, 6)", function (it, at) {
        gl.uniform2fv(at("a"), all, 2, 4); gl.uniform2iv(at("b"), new Int32Array(all), 10); gl.uniform2uiv(at("c[1]"), new Uint32Array(all), 1, 2); gl.uniformMatrix2fv(at("d"), false, new Float32Array(all), 3, 4); gl.uniformMatrix2x3fv(at("e"), true, all, 0, 6);
      })];
    // What goes beyond the end of an array is ignored.
    result.push(right(gl, "uniform uvec2 a[3]; uniform uint b; uniform uvec4 c[2]; uniform uvec3 d[2];", "a[0] == uvec2(0) && a[1] == uvec2(0) && a[2] == uvec2(1u, 2u) && b == 0u && c[1] == uvec4(1u, 2u, 3u, 4u) && d[1] == uvec3(4u, 5u, 6u)", function (it, at) {
      gl.uniform2uiv(at("a[2]"), all); gl.uniform4uiv(at("c[1]"), new Uint32Array(all)); gl.uniform3uiv(at("d"), all);
    }));
    return result;
  },
  "getUniform: what it was set to": function (gl) {
    var it = filling(gl, "uniform uint a; uniform uvec3 b[2]; uniform mat2x3 c; uniform mat4x2 d[2]; uniform bvec2 e; uniform sampler3D f; uniform highp usampler2DArray g; layout(row_major) uniform B { uint h; mat2x3 i; vec2 j[2]; };",
      "colour = vec4(float(a + b[1].x) + c[0].x + d[1][0].x + float(e.x) + texture(f, vec3(0)).x + float(texture(g, vec3(0)).x) + float(h) + i[0].x + j[1].x);"), result = [];
    var say = function (name) { var at = gl.getUniformLocation(it, name); result.push(name + " " + (at ? show(gl.getUniform(it, at)) : "no location") + " " + error(gl)); };
    gl.uniform1ui(gl.getUniformLocation(it, "a"), 4294967295);
    gl.uniform3uiv(gl.getUniformLocation(it, "b"), count(6));
    gl.uniformMatrix2x3fv(gl.getUniformLocation(it, "c"), true, count(6));
    gl.uniformMatrix4x2fv(gl.getUniformLocation(it, "d"), false, count(16));
    gl.uniform2ui(gl.getUniformLocation(it, "e"), 0, 9);
    gl.uniform1i(gl.getUniformLocation(it, "f"), 3);
    ["a", "b", "b[1]", "c", "d", "d[1]", "e", "f", "g", "h", "i", "j"].forEach(say);
    return result;
  },

  // ---- blocks -------------------------------------------------------------------------------------
  "uniform blocks: where everything is": function (gl) {
    var it = filling(gl, "struct S { float x; vec3 y; }; layout(std140) uniform A { float a; vec3 b; mat3 c; float d[3]; S e[2]; ivec2 f; }; layout(std140, row_major) uniform B { mat2x3 g; layout(column_major) mat2x3 h; uvec4 i; } own; uniform float j; uniform C { bool k; mat4 l; };",
      "colour = vec4(a + b.x + c[0].x + d[1] + e[1].y.z + float(f.x) + own.g[0].x + own.h[0].x + float(own.i.x) + j + float(k) + l[0].x);"), result = [];
    var total = gl.getProgramParameter(it, gl.ACTIVE_UNIFORMS), all = count(total, 0), names = all.map(function (i) { return gl.getActiveUniform(it, i).name; }), order = names.slice().sort();
    var ask = function (name) { return gl.getActiveUniforms(it, all, gl[name]); };
    var table = { type: ask("UNIFORM_TYPE"), size: ask("UNIFORM_SIZE"), block: ask("UNIFORM_BLOCK_INDEX"), offset: ask("UNIFORM_OFFSET"), stride: ask("UNIFORM_ARRAY_STRIDE"), matrix: ask("UNIFORM_MATRIX_STRIDE"), rows: ask("UNIFORM_IS_ROW_MAJOR") };
    order.forEach(function (name) {
      var i = names.indexOf(name), of = table.block[i] === -1 ? "none" : gl.getActiveUniformBlockName(it, table.block[i]);
      result.push(name + ": type " + table.type[i] + ", " + table.size[i] + ", block " + of + ", at " + table.offset[i] + ", " + table.stride[i] + ", " + table.matrix[i] + ", " + table.rows[i] + ", location " + gl.getUniformLocation(it, name) + " " + error(gl));
    });
    return result.concat(Array.isArray(table.type), typeof table.rows[0], typeof table.offset[0], show(gl.getUniformIndices(it, ["j", "a", "B.g", "own.g", "d", "d[0]", "d[1]", "nothing", "e[1].x"]).map(function (i) { return i === gl.INVALID_INDEX ? "none" : names[i]; })));
  },
  "uniform blocks: getActiveUniformBlockParameter": function (gl) {
    var vertex = "#version 300 es\nlayout(std140) uniform A { vec4 a; float b[2]; }; uniform Both { vec2 c; }; void main() { gl_Position = a + b[1] + c.xyxy; }";
    var it = program(gl, vertex, "#version 300 es\nprecision highp float; uniform Both { vec2 c; }; uniform Many { vec4 d; } many[2]; uniform Unused { vec4 e; }; out vec4 colour; void main() { colour = c.xyxy + many[0].d + many[1].d; }"), result = [];
    var total = gl.getProgramParameter(it, gl.ACTIVE_UNIFORM_BLOCKS), names = count(total, 0).map(function (i) { return gl.getActiveUniformBlockName(it, i); });
    names.slice().sort().forEach(function (name) {
      var i = names.indexOf(name), ask = function (what) { return gl.getActiveUniformBlockParameter(it, i, gl[what]); }, indices = ask("UNIFORM_BLOCK_ACTIVE_UNIFORM_INDICES");
      result.push(name + ": " + (gl.getUniformBlockIndex(it, name) === i) + ", " + ask("UNIFORM_BLOCK_BINDING") + ", " + ask("UNIFORM_BLOCK_DATA_SIZE") + ", " + ask("UNIFORM_BLOCK_ACTIVE_UNIFORMS") + ", " + Object.prototype.toString.call(indices) + " " + Array.prototype.map.call(indices, function (k) { return gl.getActiveUniform(it, k).name; }).sort().join(" ") + ", " +
        ask("UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER") + ", " + ask("UNIFORM_BLOCK_REFERENCED_BY_FRAGMENT_SHADER") + " " + error(gl));
    });
    return result.concat(["A", "Many", "Many[0]", "Many[2]", "many[0]", "c", "nothing", "gl_A"].map(function (name) { var i = gl.getUniformBlockIndex(it, name); return name + " " + (i === gl.INVALID_INDEX ? "none" : "one") + " " + error(gl); }), error(gl));
  },
  "uniform blocks: numbers come from buffers": function (gl) {
    var head = "layout(std140) uniform A { float a; vec3 b; mat2 c; float d[2]; }; layout(std140) uniform B { uvec4 e; } two[2];";
    return [right(gl, head, "a == 1.0 && b == vec3(5, 6, 7) && c == mat2(9, 10, 13, 14) && d[0] == 17.0 && d[1] == 21.0 && two[0].e == uvec4(1u, 2u, 3u, 4u) && two[1].e.w == 9u", function (it) {
      gl.uniformBlockBinding(it, gl.getUniformBlockIndex(it, "A"), 4);
      gl.uniformBlockBinding(it, gl.getUniformBlockIndex(it, "B[0]"), 7);
      gl.uniformBlockBinding(it, gl.getUniformBlockIndex(it, "B[1]"), 7 + 1);
      block(gl, 4, new Float32Array(count(24)));
      var second = block(gl, 7, new Uint32Array(1024)), step = gl.getParameter(gl.UNIFORM_BUFFER_OFFSET_ALIGNMENT);
      gl.bufferSubData(gl.UNIFORM_BUFFER, 0, new Uint32Array([1, 2, 3, 4]));
      gl.bufferSubData(gl.UNIFORM_BUFFER, step, new Uint32Array([6, 7, 8, 9]));
      gl.bindBufferRange(gl.UNIFORM_BUFFER, 8, second, step, 16);
    })];
  },
  "uniform blocks: row by row": function (gl) {
    return [right(gl, "layout(std140, row_major) uniform A { mat2x3 a; mat3 b[2]; };", "a == mat2x3(1, 5, 9, 2, 6, 10) && b[1][2] == vec3(27, 31, 35)", function () { block(gl, 0, new Float32Array(count(36))); })];
  },
  // Every block needs a buffer that has all of it (6.7).
  "uniform blocks: buffers that are not enough": function (gl) {
    var it = filling(gl, "layout(std140) uniform A { vec4 a[4]; }; uniform Unused { vec4 b; };", "colour = a[3];"), index = gl.getUniformBlockIndex(it, "A"), result = [], play = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + ": " + error(gl)); };
    gl.uniformBlockBinding(it, gl.getUniformBlockIndex(it, "Unused"), 5);
    play("nothing");
    var own = block(gl, 0, 64);
    play("one without the other");
    block(gl, 5, 16);
    play("both");
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 0, own, 0, 48);
    play("a short range");
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 0, own, 0, 1000);
    play("a long range");
    block(gl, 0, 256 + 48);
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 0, gl.getParameter(gl.UNIFORM_BUFFER_BINDING), 256, 64);
    play("a range that begins too late");
    gl.bufferData(gl.UNIFORM_BUFFER, 256 + 64, gl.STATIC_DRAW);
    play("a range that just fits");
    gl.bindBuffer(gl.UNIFORM_BUFFER, own);
    gl.bufferData(gl.UNIFORM_BUFFER, 60, gl.STATIC_DRAW);
    play("a buffer that got shorter");
    gl.bufferData(gl.UNIFORM_BUFFER, 64, gl.STATIC_DRAW);
    play("and longer");
    gl.uniformBlockBinding(it, index, 1);
    play("another place");
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 1, own);
    play("with a buffer");
    gl.deleteBuffer(own);
    play("deleted");
    gl.drawArrays(gl.TRIANGLES, 0, 0);
    return result.concat("no vertices: " + error(gl));
  },
  "uniformBlockBinding: stays until the program is linked again": function (gl) {
    var it = filling(gl, "uniform A { vec4 a; };", "colour = a;"), ask = function () { return gl.getActiveUniformBlockParameter(it, 0, gl.UNIFORM_BLOCK_BINDING); }, result = [ask()], most = gl.getParameter(gl.MAX_UNIFORM_BUFFER_BINDINGS);
    gl.uniformBlockBinding(it, 0, most - 1);
    result.push(ask() === most - 1, error(gl));
    gl.uniformBlockBinding(it, 0, most);
    result.push(ask() === most - 1, error(gl));
    gl.linkProgram(it);
    return result.concat(ask(), error(gl));
  },
  "getActiveUniforms: lists": function (gl) {
    var it = filling(gl, "uniform float a; uniform vec2 b[3];", "colour = vec4(a, b[1], 1);"), result = [];
    [[], [0], [1, 0, 1], [2], [0, 4294967295], new Uint32Array([1])].forEach(function (all) { var found = gl.getActiveUniforms(it, all, gl.UNIFORM_SIZE); result.push((found === null ? "null" : Array.isArray(found) + " " + found.length) + " " + error(gl)); });
    return result.concat(show(gl.getUniformIndices(it, [])), error(gl));
  },
  "getFragDataLocation: where the colours go": function (gl) {
    var it = program(gl, FULL, "#version 300 es\nprecision highp float; layout(location = 2) out vec4 two; layout(location = 0) out vec4 zero; layout(location = 3) out vec4 more[2]; void main() { two = zero = more[0] = more[1] = vec4(1); }");
    return ["two", "zero", "more", "more[0]", "more[1]", "more[2]", "nothing", "gl_FragColor", ""].map(function (name) { return name + " " + gl.getFragDataLocation(it, name) + " " + error(gl); })
      .concat(["gl_FragColor", "gl_FragData"].map(function (name) { return gl.getFragDataLocation(program(gl), name) + " " + error(gl); }));
  },
  // With a program that is not linked, none of these has an answer (6.20). Chromium answers getUniformIndices and
  // getUniformBlockIndex without an error.
  "questions about a program that is not linked": function (gl) {
    var it = program(gl, FULL, "#version 300 es\nprecision highp float; in float missing; uniform A { vec4 a; }; out vec4 colour; void main() { colour = a * missing; }");
    return [gl.getProgramParameter(it, gl.LINK_STATUS), gl.getProgramParameter(it, gl.ACTIVE_UNIFORM_BLOCKS), gl.getActiveUniformBlockName(it, 0), error(gl), gl.getActiveUniformBlockParameter(it, 0, gl.UNIFORM_BLOCK_BINDING), error(gl),
      gl.getFragDataLocation(it, "colour"), error(gl), gl.uniformBlockBinding(it, 0, 0), error(gl), gl.getTransformFeedbackVarying(it, 0), error(gl)];
  },
  // As long as a program has nothing to capture, the mode is INTERLEAVED_ATTRIBS (OpenGL ES 3.0, table 6.25), and 0 in Chromium.
  "getProgramParameter: names of WebGL 2": function (gl) {
    var it = filling(gl, "uniform A { vec4 a; }; uniform B { vec4 b; };", "colour = a + b;");
    return ["ACTIVE_UNIFORM_BLOCKS", "TRANSFORM_FEEDBACK_VARYINGS", "ACTIVE_ATTRIBUTES", "ACTIVE_UNIFORMS"].map(function (name) { return name + " " + gl.getProgramParameter(it, gl[name]) + " " + error(gl); });
  },
  "uniform: wrong locations and lists, for every function": function (gl) {
    var source = "#version 300 es\nprecision mediump float; uniform uint a; uniform uvec2 b; uniform uvec3 c; uniform uvec4 d; uniform mat2x3 e; uniform mat2x4 f; uniform mat3x2 g; uniform mat3x4 h; uniform mat4x2 i; uniform mat4x3 j; out vec4 o; void main() { o = vec4(float(a + b.x + c.x + d.x) + e[0][0] + f[0][0] + g[0][0] + h[0][0] + i[0][0] + j[0][0]); }";
    var vertex = "#version 300 es\nvoid main() { gl_Position = vec4(0); }", it = program(gl, vertex, source), other = program(gl, vertex, source), names = { a: ["1ui", "1uiv", 1], b: ["2ui", "2uiv", 2], c: ["3ui", "3uiv", 3], d: ["4ui", "4uiv", 4], e: ["Matrix2x3fv", 6], f: ["Matrix2x4fv", 8], g: ["Matrix3x2fv", 6], h: ["Matrix3x4fv", 12], i: ["Matrix4x2fv", 8], j: ["Matrix4x3fv", 12] }, list = function (length) { var all = []; while (all.length < length) all.push(1); return all; };
    gl.useProgram(it);
    return Object.keys(names).map(function (name) {
      var wrong = gl.getUniformLocation(it, name === "a" ? "b" : "a"), line, all = names[name].slice(0, -1).map(function (end) {
        var length = names[name][names[name].length - 1], args = /^Matrix/.test(end) ? [false, list(length)] : /v$/.test(end) ? [list(length)] : list(length);
        line = [gl.getUniformLocation(it, name), gl.getUniformLocation(other, name), wrong, null].map(function (at) { gl["uniform" + end].apply(gl, [at].concat(args)); return " " + error(gl); }).join("");
        if (/v$/.test(end)) [0, length + 1].forEach(function (size) { args[args.length - 1] = list(size); gl["uniform" + end].apply(gl, [gl.getUniformLocation(it, name)].concat(args)); line += " " + error(gl); });
        return end + line;
      });
      return all.join(", ");
    });
  },
  "questions about a program of another context, and about one that is gone": function (gl) {
    var vertex = "#version 300 es\nuniform B { vec4 b; }; out vec4 v; void main() { gl_Position = v = b; }", fragment = "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1); }", other = newContext(), foreign = program(other, vertex, fragment), gone = program(gl, vertex, fragment), own = program(gl, vertex, fragment);
    gl.deleteProgram(gone);
    var calls = { getFragDataLocation: ["o"], getUniformIndices: [["b"]], getUniformBlockIndex: ["B"], getActiveUniforms: [[0], gl.UNIFORM_TYPE], getActiveUniformBlockParameter: [0, gl.UNIFORM_BLOCK_BINDING], getActiveUniformBlockName: [0], uniformBlockBinding: [0, 0], getTransformFeedbackVarying: [0], transformFeedbackVaryings: [["v"], gl.INTERLEAVED_ATTRIBS] };
    return Object.keys(calls).map(function (name) { return name + ": " + [own, foreign, gone].map(function (it) { return show(gl[name].apply(gl, [it].concat(calls[name]))) + " " + error(gl); }).join(", "); });
  }
});
