// Transform feedback: what a vertex shader makes of its vertices goes into buffers.

// A program that captures. The names can also be a mistake, so the answer may be a program that is not linked.
function captures(gl, vertex, names, mode, fragment) {
  var it = gl.createProgram();
  gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, "#version 300 es\n" + vertex));
  gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, "#version 300 es\nprecision highp float; " + (fragment || "out vec4 colour; void main() { colour = vec4(1); }")));
  gl.transformFeedbackVaryings(it, names, gl[mode || "INTERLEAVED_ATTRIBS"]);
  gl.linkProgram(it);
  return it;
}

var POINTS = "out float a; out vec2 b; flat out ivec2 c; void main() { a = float(gl_VertexID) + 0.5; b = vec2(a, -a); c = ivec2(gl_VertexID, gl_InstanceID); gl_Position = vec4(a / 8.0, 0, 0, 1); gl_PointSize = 1.0; }";

// A buffer at a numbered place, full of a number that no shader writes
function room(gl, place, bytes) {
  var it = gl.createBuffer();
  gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, place, it);
  gl.bufferData(gl.TRANSFORM_FEEDBACK_BUFFER, new Float32Array(Math.ceil(bytes / 4)).fill(77), gl.DYNAMIC_READ);
  return it;
}

function numbers(gl, buffer, Type, count, offset) {
  var list = new Type(count);
  gl.bindBuffer(gl.TRANSFORM_FEEDBACK_BUFFER, buffer);
  gl.getBufferSubData(gl.TRANSFORM_FEEDBACK_BUFFER, offset || 0, list);
  return Array.prototype.join.call(list);
}

function run(gl, mode, first, count, instances) {
  gl.beginTransformFeedback(gl[mode]);
  var begun = error(gl);
  if (instances) gl.drawArraysInstanced(gl[mode], first, count, instances); else gl.drawArrays(gl[mode], first, count);
  var drawn = error(gl);
  gl.endTransformFeedback();
  return begun + " " + drawn + " " + error(gl);
}

Object.assign(cases, {
  "captures: one behind the other": function (gl) {
    var it = captures(gl, POINTS, ["b", "a", "c"]), own = room(gl, 0, 80), result = [gl.getProgramParameter(it, gl.LINK_STATUS)];
    gl.useProgram(it);
    result.push(run(gl, "POINTS", 1, 3), numbers(gl, own, Float32Array, 3), numbers(gl, own, Int32Array, 2, 12), numbers(gl, own, Float32Array, 3, 20), numbers(gl, own, Float32Array, 2, 60), error(gl));
    return result;
  },
  "captures: each in a buffer of its own": function (gl) {
    var it = captures(gl, POINTS, ["c", "a"], "SEPARATE_ATTRIBS"), one = room(gl, 0, 40), two = room(gl, 1, 40), result = [gl.getProgramParameter(it, gl.LINK_STATUS)];
    gl.useProgram(it);
    return result.concat(run(gl, "POINTS", 0, 2, 2), numbers(gl, one, Int32Array, 8), numbers(gl, two, Float32Array, 5), error(gl));
  },
  "captures: every type": function (gl) {
    var types = { float: "1.5", vec2: "vec2(1, 2)", vec3: "vec3(1, 2, 3)", vec4: "vec4(1, 2, 3, 4)", mat2: "mat2(1, 2, 3, 4)", mat3: "mat3(1, 2, 3, 4, 5, 6, 7, 8, 9)", mat2x3: "mat2x3(1, 2, 3, 4, 5, 6)", mat4x2: "mat4x2(1, 2, 3, 4, 5, 6, 7, 8)", int: "-5", ivec3: "ivec3(1, -2, 3)", uint: "4000000000u", uvec2: "uvec2(1u, 2u)" };
    return Object.keys(types).map(function (type) {
      var isInteger = /^(u|i)/.test(type), it = captures(gl, (isInteger ? "flat " : "") + "out highp " + type + " a; void main() { a = " + types[type] + "; gl_Position = vec4(0); gl_PointSize = 1.0; }", ["a", "gl_Position"]), own = room(gl, 0, 128);
      gl.useProgram(it);
      var info = gl.getTransformFeedbackVarying(it, 0), found = run(gl, "POINTS", 0, 1);
      return type + ": " + gl.getProgramParameter(it, gl.LINK_STATUS) + " " + [info.name, info.type, info.size].join() + " " + found + " " + numbers(gl, own, /^u/.test(type) ? Uint32Array : isInteger ? Int32Array : Float32Array, 3) + " " + error(gl);
    });
  },
  "captures: arrays, and what is built in": function (gl) {
    var it = captures(gl, "out vec2 a[3]; void main() { for (int i = 0; i < 3; i++) a[i] = vec2(i, 10 + i); gl_Position = vec4(1, 2, 3, 4); gl_PointSize = 5.0; }", ["a", "gl_PointSize", "gl_Position"]), own = room(gl, 0, 64), result = [];
    gl.useProgram(it);
    for (var i = 0; i < 4; i++) { var info = gl.getTransformFeedbackVarying(it, i); result.push(info ? [info.name, info.type, info.size].join() : "null " + error(gl)); }
    return result.concat(run(gl, "POINTS", 0, 1), numbers(gl, own, Float32Array, 12), error(gl));
  },
  "captures: lines and triangles": function (gl) {
    var it = captures(gl, POINTS, ["a"]), result = [];
    gl.useProgram(it);
    [["LINES", 5], ["TRIANGLES", 7], ["TRIANGLES", 2]].forEach(function (pair) { var own = room(gl, 0, 32); result.push(pair.join(" ") + ": " + run(gl, pair[0], 0, pair[1]) + " " + numbers(gl, own, Float32Array, 7)); });
    return result.concat(error(gl));
  },
  "captures: a part of a buffer": function (gl) {
    var it = captures(gl, POINTS, ["a"]), own = room(gl, 0, 40), result = [];
    gl.useProgram(it);
    gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own, 8, 12);
    result.push(run(gl, "POINTS", 0, 3), numbers(gl, own, Float32Array, 7));
    return result.concat(run(gl, "POINTS", 0, 4), numbers(gl, own, Float32Array, 7), error(gl));
  },
  "captures: several draws, pausing, and no room": function (gl) {
    var it = captures(gl, POINTS, ["a"]), own = room(gl, 0, 24), result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.useProgram(it);
    gl.beginTransformFeedback(gl.POINTS);
    gl.drawArrays(gl.POINTS, 0, 2);
    say("two");
    gl.pauseTransformFeedback();
    result.push([gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE), gl.getParameter(gl.TRANSFORM_FEEDBACK_PAUSED)].join());
    gl.drawArrays(gl.POINTS, 9, 3);
    say("paused");
    gl.resumeTransformFeedback();
    gl.drawArrays(gl.POINTS, 5, 3);
    say("three more");
    gl.drawArrays(gl.POINTS, 5, 2);
    say("no room for two");
    gl.drawArrays(gl.POINTS, 7, 1);
    say("room for one");
    gl.drawArrays(gl.POINTS, 7, 1);
    say("full");
    gl.drawArrays(gl.POINTS, 0, 0);
    say("nothing");
    gl.endTransformFeedback();
    return result.concat([gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE), gl.getParameter(gl.TRANSFORM_FEEDBACK_PAUSED)].join(), numbers(gl, own, Float32Array, 6), error(gl));
  },
  // What is left at the end and makes no whole line or triangle needs no room.
  "captures: just enough room": function (gl) {
    var result = [];
    [["mat2x3", 24], ["mat3", 36], ["mat4", 64], ["vec3", 12]].forEach(function (type) {
      var it = captures(gl, "out highp " + type[0] + " a; void main() { a = " + type[0] + "(float(gl_VertexID)); gl_Position = vec4(0); gl_PointSize = 1.0; }", ["a"]);
      gl.useProgram(it);
      [0, 1, 4].forEach(function (less) { room(gl, 0, 2 * type[1]); gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 0, gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING), 0, 2 * type[1] - less * 4); result.push(type[0] + " without " + less + ": " + run(gl, "POINTS", 0, 2)); });
    });
    gl.useProgram(captures(gl, POINTS, ["a"]));
    [["TRIANGLES", 5, 1, 3], ["TRIANGLES", 6, 1, 3], ["TRIANGLES", 6, 1, 6], ["LINES", 3, 1, 2], ["LINES", 4, 1, 2], ["LINES", 3, 2, 4], ["LINES", 3, 2, 3], ["POINTS", 3, 1, 2]].forEach(function (it) {
      room(gl, 0, 4 * it[3]);
      result.push(it.join(" ") + ": " + run(gl, it[0], 0, it[1], it[2] > 1 ? it[2] : 0));
    });
    return result;
  },
  "drawing while vertices are captured": function (gl) {
    var it = captures(gl, POINTS, ["a"]), plain = program(gl, "#version 300 es\n" + POINTS, "#version 300 es\nprecision highp float; out vec4 colour; void main() { colour = vec4(1); }"), own = room(gl, 0, 400), result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array(8), gl.STATIC_DRAW);
    gl.useProgram(it);
    gl.beginTransformFeedback(gl.TRIANGLES);
    var all = function () {
      ["POINTS", "LINES", "LINE_STRIP", "TRIANGLES", "TRIANGLE_STRIP"].forEach(function (mode) { gl.drawArrays(gl[mode], 0, 3); say("drawArrays " + mode); });
      gl.drawArraysInstanced(gl.TRIANGLES, 0, 3, 2); say("drawArraysInstanced");
      gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0); say("drawElements");
      gl.drawElementsInstanced(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0, 1); say("drawElementsInstanced");
      gl.drawRangeElements(gl.TRIANGLES, 0, 1, 3, gl.UNSIGNED_BYTE, 0); say("drawRangeElements");
      gl.drawElements(gl.TRIANGLES, 0, gl.UNSIGNED_BYTE, 0); say("drawElements with nothing");
      gl.useProgram(plain); say("useProgram");
      gl.useProgram(it); say("the same program again");
      gl.linkProgram(it); say("linkProgram");
      gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own); say("bindBufferBase");
      gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 1, own, 0, 4); say("bindBufferRange");
      gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, null); say("bindBufferBase for uniforms");
      gl.beginTransformFeedback(gl.TRIANGLES); say("beginTransformFeedback");
      gl.transformFeedbackVaryings(it, ["b"], gl.INTERLEAVED_ATTRIBS); say("transformFeedbackVaryings");
      gl.getBufferSubData(gl.TRANSFORM_FEEDBACK_BUFFER, 0, new Uint8Array(4)); say("getBufferSubData");
    };
    gl.transformFeedbackVaryings(it, ["a"], gl.INTERLEAVED_ATTRIBS);
    all();
    gl.pauseTransformFeedback();
    say("PAUSE");
    all();
    gl.pauseTransformFeedback(); say("pauseTransformFeedback");
    gl.useProgram(plain);
    gl.resumeTransformFeedback(); say("resumeTransformFeedback with another program");
    gl.useProgram(it);
    gl.resumeTransformFeedback(); say("resumeTransformFeedback");
    gl.resumeTransformFeedback(); say("and again");
    gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, null); say("bindTransformFeedback");
    gl.deleteProgram(it); say("deleteProgram");
    gl.drawArrays(gl.TRIANGLES, 0, 3); say("with a deleted program");
    gl.endTransformFeedback(); say("endTransformFeedback");
    gl.endTransformFeedback(); say("and again");
    gl.pauseTransformFeedback(); say("pause without a beginning");
    gl.resumeTransformFeedback(); say("resume without a beginning");
    return result;
  },
  // The middle of each of these points lies outside of the view, and a part of them inside. Desktop OpenGL needs two steps for
  // that, and what is captured must not show it.
  "drawing points at the edge while they are captured": function (gl) {
    var vertex = "out float a; void main() { a = float(gl_VertexID) + 10.0 * float(gl_InstanceID); gl_Position = vec4(gl_VertexID == 1 ? 1.1 : gl_VertexID == 2 ? -1.1 : 0.1, gl_VertexID == 0 ? 1.1 : 0.1 - 0.5 * float(gl_InstanceID), 0.5, 1.0); gl_PointSize = 4.0; }";
    var many = gl.getExtension("WEBGL_multi_draw"), result = [];
    function picture() {
      var all = new Uint8Array(256), rows = [], y;
      gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, all);
      for (y = 0; y < 8; y++) rows.push(Array.prototype.filter.call(all.subarray(y * 32, y * 32 + 32), function (_, i) { return i % 4 === 0; }).map(function (red) { return red ? "x" : "."; }).join(""));
      return rows.join(" ");
    }
    function play(label, names, draw) {
      var it = captures(gl, vertex, names), own = room(gl, 0, 160);
      gl.useProgram(it);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.beginTransformFeedback(gl.POINTS);
      draw();
      gl.endTransformFeedback();
      result.push(label + ": " + error(gl), picture(), numbers(gl, own, Float32Array, 30).split(",").map(function (number) { return Number(Number(number).toPrecision(4)); }).join(" "));
      gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, null);
    }
    var three = function () { gl.drawArrays(gl.POINTS, 0, 3); };
    play("with their positions", ["gl_Position", "a"], three);
    play("without", ["a"], three);
    play("with two instances", ["gl_Position", "gl_PointSize"], function () { gl.drawArraysInstanced(gl.POINTS, 0, 3, 2); });
    play("many draws", ["a", "gl_Position"], function () { many.multiDrawArraysWEBGL(gl.POINTS, [2, 0], 0, [1, 2], 0, 2); });
    play("in a part of the view", ["gl_Position", "a"], function () { gl.viewport(2, 2, 4, 4); three(); gl.viewport(0, 0, 8, 8); });
    play("with a pause", ["gl_Position", "a"], function () { gl.pauseTransformFeedback(); three(); gl.resumeTransformFeedback(); gl.drawArrays(gl.POINTS, 1, 1); });
    play("without any pixels", ["gl_Position", "a"], function () { gl.enable(gl.RASTERIZER_DISCARD); three(); gl.disable(gl.RASTERIZER_DISCARD); });
    return result;
  },
  "bindTransformFeedback: what belongs to one": function (gl) {
    var it = captures(gl, POINTS, ["a"]), first = gl.createTransformFeedback(), second = gl.createTransformFeedback(), T = gl.TRANSFORM_FEEDBACK, result = [gl.isTransformFeedback(first), gl.getParameter(gl.TRANSFORM_FEEDBACK_BINDING)], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.useProgram(it);
    gl.bindTransformFeedback(T, first);
    result.push(gl.isTransformFeedback(first), gl.getParameter(gl.TRANSFORM_FEEDBACK_BINDING) === first, gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING), gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0));
    var one = room(gl, 0, 16);
    gl.beginTransformFeedback(gl.POINTS);
    gl.drawArrays(gl.POINTS, 0, 1);
    gl.bindTransformFeedback(T, second);
    say("bind another while active");
    gl.deleteTransformFeedback(first);
    say("delete an active one");
    gl.pauseTransformFeedback();
    gl.bindTransformFeedback(T, second);
    say("bind another while paused");
    // The general place belongs to the context and not to the object (6.46).
    result.push(gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING) === one, gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0), gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE), gl.getParameter(gl.TRANSFORM_FEEDBACK_PAUSED));
    gl.linkProgram(it);
    say("link a program that a paused one needs");
    var two = room(gl, 0, 16);
    result.push("the second: " + run(gl, "POINTS", 2, 2));
    gl.bindTransformFeedback(T, first);
    result.push(gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0) === one, gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE), gl.getParameter(gl.TRANSFORM_FEEDBACK_PAUSED));
    gl.resumeTransformFeedback();
    gl.drawArrays(gl.POINTS, 7, 1);
    gl.endTransformFeedback();
    say("the first again");
    result.push(numbers(gl, one, Float32Array, 4), numbers(gl, two, Float32Array, 4));
    gl.deleteTransformFeedback(first);
    return result.concat(gl.isTransformFeedback(first), gl.getParameter(gl.TRANSFORM_FEEDBACK_BINDING), gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0), error(gl));
  },
  "beginTransformFeedback: buffers that are missing, or the same": function (gl) {
    var it = captures(gl, POINTS, ["a", "b"], "SEPARATE_ATTRIBS"), result = [], play = function (label) { gl.beginTransformFeedback(gl.POINTS); result.push(label + ": " + error(gl)); gl.endTransformFeedback(); while (gl.getError()); };
    gl.useProgram(it);
    play("no buffers");
    var own = room(gl, 0, 64);
    play("one of two");
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, own);
    play("one for both");
    gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own, 0, 16);
    gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 1, own, 32, 16);
    play("two parts of one");
    room(gl, 1, 64);
    play("two");
    gl.useProgram(captures(gl, POINTS, ["a"]));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, own);
    play("one for a place that nobody needs");
    return result;
  },
  // A buffer that is bound elsewhere cannot take vertices (6.3).
  "drawing into a buffer with two roles": function (gl) {
    var it = captures(gl, "in float i; " + POINTS.replace("gl_PointSize = 1.0;", "gl_PointSize = 1.0 + i;"), ["a"]), own = room(gl, 0, 64), other = gl.createBuffer(), result = [];
    gl.useProgram(it);
    gl.bindBuffer(gl.ARRAY_BUFFER, other);
    gl.bufferData(gl.ARRAY_BUFFER, 64, gl.STATIC_DRAW);
    var index = gl.getAttribLocation(it, "i");
    gl.enableVertexAttribArray(index);
    gl.vertexAttribPointer(index, 1, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    result.push("good: " + run(gl, "POINTS", 0, 1));
    gl.bindBuffer(gl.ARRAY_BUFFER, own);
    result.push("bound for vertices: " + run(gl, "POINTS", 0, 1));
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, own);
    result.push("bound for pixels: " + run(gl, "POINTS", 0, 1));
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, own);
    result.push("bound for a second capture: " + run(gl, "POINTS", 0, 1));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, other);
    result.push("a second one that nobody needs: " + run(gl, "POINTS", 0, 1));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, null);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, own);
    gl.bindBuffer(gl.UNIFORM_BUFFER, null);
    result.push("bound for uniforms that nobody needs: " + run(gl, "POINTS", 0, 1));
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, null);
    var array = gl.createVertexArray();
    gl.bindVertexArray(array);
    gl.bindBuffer(gl.ARRAY_BUFFER, own);
    gl.vertexAttribPointer(1, 1, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    result.push("in a vertex array, and not enabled: " + run(gl, "POINTS", 0, 1));
    gl.bindVertexArray(null);
    return result.concat("in another vertex array: " + run(gl, "POINTS", 0, 1));
  },
  "drawing with a block of uniforms that is being filled": function (gl) {
    var it = captures(gl, "layout(std140) uniform Block { float x; }; out float a; void main() { a = x + 1.0; gl_Position = vec4(0, 0, 0, 1); gl_PointSize = 8.0; }", ["a"]), own = room(gl, 0, 64), other = gl.createBuffer(), result = [];
    gl.useProgram(it);
    gl.clearColor(0, 0, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, own);
    gl.beginTransformFeedback(gl.POINTS);
    result.push("begin " + error(gl), "draw " + (gl.drawArrays(gl.POINTS, 0, 1), error(gl)), "pause " + (gl.pauseTransformFeedback(), error(gl)), "draw " + (gl.drawArrays(gl.POINTS, 0, 1), error(gl)));
    result.push(pixel(gl, 4, 4).join());
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, other);
    gl.bufferData(gl.UNIFORM_BUFFER, new Float32Array([5, 0, 0, 0]), gl.STATIC_DRAW);
    result.push("resume " + (gl.resumeTransformFeedback(), error(gl)), "draw " + (gl.drawArrays(gl.POINTS, 0, 1), error(gl)), "end " + (gl.endTransformFeedback(), error(gl)));
    return result.concat(pixel(gl, 4, 4).join(), numbers(gl, own, Float32Array, 3));
  },
  "drawing into a buffer with two roles: which mistake counts": function (gl) {
    var it = captures(gl, POINTS, ["a"]), own = room(gl, 0, 4), result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.useProgram(it);
    gl.beginTransformFeedback(gl.POINTS);
    gl.bindBuffer(gl.COPY_READ_BUFFER, own);
    gl.drawArrays(gl.POINTS, 0, 1); say("one vertex");
    gl.drawArrays(gl.POINTS, 0, 0); say("no vertex");
    gl.drawArrays(gl.POINTS, 0, -1); say("less than none");
    gl.drawArrays(gl.POINTS, 0, 5); say("no room");
    gl.drawArrays(gl.LINES, 0, 2); say("another mode");
    gl.drawArrays(99, 0, 1); say("no mode");
    gl.pauseTransformFeedback();
    gl.drawArrays(gl.POINTS, 0, 1); say("paused");
    gl.bindBuffer(gl.COPY_READ_BUFFER, null);
    gl.resumeTransformFeedback();
    gl.drawArrays(gl.LINES, 0, -1); say("less than none, and another mode");
    gl.drawArrays(gl.LINES, 0, 0); say("none, and another mode");
    gl.drawArrays(99, 0, 1); say("no mode");
    gl.drawArrays(gl.POINTS, 0, 5); say("no room");
    gl.drawArraysInstanced(gl.LINES, 0, 2, 0); say("no instances, and another mode");
    gl.drawArraysInstanced(gl.LINES, 0, 2, -1); say("less than no instances, and another mode");
    gl.drawElements(gl.POINTS, 1, gl.FLOAT, 0); say("indices of a wrong type");
    gl.drawElements(gl.POINTS, -1, gl.UNSIGNED_BYTE, 0); say("less than no indices");
    gl.drawElements(gl.POINTS, 1, gl.UNSIGNED_SHORT, 1); say("indices at an odd place");
    gl.drawElements(99, 1, gl.UNSIGNED_SHORT, 0); say("indices and no mode");
    gl.drawRangeElements(gl.POINTS, 2, 1, 1, gl.UNSIGNED_BYTE, 0); say("no range");
    gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
    gl.drawArrays(99, 0, 1); say("no framebuffer, and no mode");
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.drawArrays(gl.POINTS, 0, 1); say("good");
    gl.endTransformFeedback();
    return result.concat(error(gl));
  },
  "captures: nothing is drawn": function (gl) {
    var it = captures(gl, "out float a; void main() { a = 1.0; gl_Position = vec4(0, 0, 0, 1); gl_PointSize = 100.0; }", ["a"]), own = room(gl, 0, 4);
    gl.useProgram(it);
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.enable(gl.RASTERIZER_DISCARD);
    var result = [gl.isEnabled(gl.RASTERIZER_DISCARD), run(gl, "POINTS", 0, 1), numbers(gl, own, Float32Array, 1)];
    // Not even clearing
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(pixel(gl, 1, 1).join());
    gl.disable(gl.RASTERIZER_DISCARD);
    return result.concat(pixel(gl, 1, 1).join(), error(gl));
  },
  "linkProgram: names that cannot be captured": function (gl) {
    var vertex = "out vec4 a; out vec4 b[2]; out vec4 c, d, e; struct S { vec2 x; }; out S s; void main() { a = b[0] = b[1] = c = d = e = vec4(1); s.x = vec2(0); gl_Position = a; }", result = [], play = function (label, names, mode) {
      var it = captures(gl, vertex, names, mode);
      result.push(label + ": " + gl.getProgramParameter(it, gl.LINK_STATUS) + " " + gl.getProgramParameter(it, gl.TRANSFORM_FEEDBACK_VARYINGS) + " " + error(gl));
    };
    play("one", ["a"]);
    play("nothing", []);
    play("unknown", ["nothing"]);
    play("twice", ["a", "a"]);
    play("an element", ["b[1]"]);
    play("an array", ["b"]);
    play("an element that is not there", ["b[2]"]);
    play("an array and its element", ["b", "b[0]"]);
    play("a structure", ["s"]);
    play("a part of a structure", ["s.x"]);
    play("four places", ["a", "c", "d", "e"], "SEPARATE_ATTRIBS");
    play("an empty name", [""]);
    play("built in", ["gl_Position", "gl_PointSize"]);
    play("built in and unknown", ["gl_VertexID"]);
    play("what nobody writes", ["gl_PointSize"]);
    return result;
  },
  "linkProgram: too much to capture": function (gl) {
    var most = gl.getParameter(gl.MAX_TRANSFORM_FEEDBACK_SEPARATE_COMPONENTS), all = gl.getParameter(gl.MAX_TRANSFORM_FEEDBACK_INTERLEAVED_COMPONENTS), vertex = "out mat4 a; out mat2 b; out mat4 c, d; out vec3 e; void main() { a = c = d = mat4(1); b = mat2(1); e = vec3(1); gl_Position = vec4(1); gl_PointSize = 1.0; }";
    var links = function (names, mode) { return gl.getProgramParameter(captures(gl, vertex, names, mode), gl.LINK_STATUS); };
    return [most >= 4, all >= 64, links(["a"], "SEPARATE_ATTRIBS") === (most >= 16), links(["b"], "SEPARATE_ATTRIBS"), links(["a", "b", "c", "d"]), links(["a", "b", "c", "d", "e", "gl_Position", "gl_PointSize"]) === (all >= 60), error(gl)];
  },
  // New names count from the next time that the program is linked.
  "transformFeedbackVaryings: when it counts": function (gl) {
    var it = captures(gl, POINTS, ["a"]), result = [], say = function (label) { var info = gl.getTransformFeedbackVarying(it, 0); result.push(label + ": " + (info && info.name) + " " + gl.getProgramParameter(it, gl.TRANSFORM_FEEDBACK_VARYINGS) + " " + gl.getProgramParameter(it, gl.TRANSFORM_FEEDBACK_BUFFER_MODE) + " " + error(gl)); };
    say("linked");
    gl.transformFeedbackVaryings(it, ["b", "c"], gl.SEPARATE_ATTRIBS);
    say("other names");
    gl.linkProgram(it);
    say("linked again");
    gl.transformFeedbackVaryings(it, [], gl.INTERLEAVED_ATTRIBS);
    gl.linkProgram(it);
    return result.concat("none: " + gl.getTransformFeedbackVarying(it, 0), gl.getProgramParameter(it, gl.TRANSFORM_FEEDBACK_VARYINGS), error(gl));
  },
  // While it fills a buffer, nobody else gets at that, whatever the target, and whether its object is bound or not.
  "a buffer that is being filled": function (gl) {
    var F = gl.TRANSFORM_FEEDBACK, B = gl.TRANSFORM_FEEDBACK_BUFFER, W = gl.COPY_WRITE_BUFFER, R = gl.COPY_READ_BUFFER, P = gl.POINTS, T = gl.TEXTURE_2D, bytes = new Uint8Array(16);
    var it = captures(gl, "in vec4 place; out float a; void main() { a = place.x; gl_Position = place; gl_PointSize = 1.0; }", ["a"], "INTERLEAVED_ATTRIBS", "uniform Block { vec4 tone; }; out vec4 colour; void main() { colour = tone; }");
    gl.useProgram(it);
    var make = function (size) { var own = gl.createBuffer(); gl.bindBuffer(W, own); gl.bufferData(W, size, gl.STATIC_DRAW); gl.bindBuffer(W, null); return own; }, big = make(4096), first = make(64);
    gl.bindTexture(T, gl.createTexture());
    gl.texImage2D(T, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, big);
    gl.bindBuffer(gl.UNIFORM_BUFFER, null);
    var place = function (index, buffer) { gl.bindBuffer(gl.ARRAY_BUFFER, buffer); gl.vertexAttribPointer(index, 4, gl.FLOAT, false, 0, 0); gl.bindBuffer(gl.ARRAY_BUFFER, null); };
    place(0, big);
    gl.enableVertexAttribArray(0);
    var states = {
      "never used": function () { return function () {}; },
      "of another object": function (own) { var t = gl.createTransformFeedback(); gl.bindTransformFeedback(F, t); gl.bindBufferBase(B, 0, own); gl.bindBuffer(B, null); gl.bindTransformFeedback(F, null); return function () {}; },
      "of another object, during a pause": function (own) { var t = gl.createTransformFeedback(); gl.bindTransformFeedback(F, t); gl.bindBufferBase(B, 0, own); gl.bindBuffer(B, null); gl.beginTransformFeedback(P); gl.pauseTransformFeedback(); gl.bindTransformFeedback(F, null); return function () { gl.bindTransformFeedback(F, t); gl.endTransformFeedback(); gl.bindTransformFeedback(F, null); }; },
      "at a place": function (own) { gl.bindBufferBase(B, 0, own); gl.bindBuffer(B, null); return function () { gl.bindBufferBase(B, 0, null); }; },
      "during a pause": function (own) { gl.bindBufferBase(B, 0, own); gl.bindBuffer(B, null); gl.beginTransformFeedback(P); gl.pauseTransformFeedback(); return function () { gl.endTransformFeedback(); gl.bindBufferBase(B, 0, null); }; },
      "at work": function (own) { gl.bindBufferBase(B, 0, own); gl.bindBuffer(B, null); gl.beginTransformFeedback(P); return function () { gl.endTransformFeedback(); gl.bindBufferBase(B, 0, null); }; },
      "at work, and the program does not fill it": function (own) { gl.bindBufferBase(B, 0, first); gl.bindBufferBase(B, 1, own); gl.bindBuffer(B, null); gl.beginTransformFeedback(P); return function () { gl.endTransformFeedback(); gl.bindBufferBase(B, 0, null); gl.bindBufferBase(B, 1, null); }; }
    };
    var uses = {
      bufferData: function (target, own) { gl.bindBuffer(target, own); gl.bufferData(target, 64, gl.STATIC_DRAW); },
      bufferSubData: function (target, own) { gl.bindBuffer(target, own); gl.bufferSubData(target, 0, bytes); },
      "bufferSubData of nothing": function (target, own) { gl.bindBuffer(target, own); gl.bufferSubData(target, 0, new Uint8Array(0)); },
      getBufferSubData: function (target, own) { gl.bindBuffer(target, own); gl.getBufferSubData(target, 0, bytes); },
      "a copy from it": function (target, own) { gl.bindBuffer(R, big); gl.bindBuffer(target, own); gl.bindBuffer(gl.ARRAY_BUFFER, big); gl.copyBufferSubData(target, gl.ARRAY_BUFFER, 0, 0, 16); },
      "a copy into it": function (target, own) { gl.bindBuffer(target, own); gl.bindBuffer(gl.ARRAY_BUFFER, big); gl.copyBufferSubData(gl.ARRAY_BUFFER, target, 0, 0, 16); },
      "a copy of nothing": function (target, own) { gl.bindBuffer(target, own); gl.bindBuffer(gl.ARRAY_BUFFER, big); gl.copyBufferSubData(gl.ARRAY_BUFFER, target, 0, 0, 0); },
      "its size": function (target, own) { gl.bindBuffer(target, own); gl.getBufferParameter(target, gl.BUFFER_SIZE); }
    };
    var others = {
      readPixels: function (own) { gl.bindBuffer(gl.PIXEL_PACK_BUFFER, own); gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0); },
      texSubImage2D: function (own) { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, own); gl.texSubImage2D(T, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0); },
      "a draw": function () { gl.drawArrays(P, 0, 1); },
      "a draw with its vertices": function (own) { place(0, own); gl.drawArrays(P, 0, 1); },
      "a draw with an attribute that is off": function (own) { place(5, own); gl.drawArrays(P, 0, 1); },
      "a draw with an attribute of no program": function (own) { place(5, own); gl.enableVertexAttribArray(5); gl.drawArrays(P, 0, 1); },
      "a draw with its uniforms": function (own) { gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, own); gl.drawArrays(P, 0, 1); },
      "a draw with uniforms of no program": function (own) { gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, own); gl.drawArrays(P, 0, 1); },
      "the same place": function (own) { gl.bindBufferRange(B, 0, own, 0, 16); },
      "another object fills it": function (own) { if (gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE)) return; var t = gl.createTransformFeedback(); gl.bindTransformFeedback(F, t); gl.bindBufferBase(B, 0, own); gl.beginTransformFeedback(P); gl.drawArrays(P, 0, 1); gl.endTransformFeedback(); gl.bindTransformFeedback(F, null); }
    };
    var play = function (state, use) {
      var own = make(64), undo = states[state](own), before = error(gl);
      use(own);
      var problem = error(gl);
      [W, R, gl.ARRAY_BUFFER, gl.PIXEL_PACK_BUFFER, gl.PIXEL_UNPACK_BUFFER].forEach(function (target) { gl.bindBuffer(target, null); });
      gl.disableVertexAttribArray(5);
      place(0, big);
      place(5, big);
      gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, big);
      gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, null);
      gl.bindBuffer(gl.UNIFORM_BUFFER, null);
      undo();
      var after = error(gl);
      return (before === "ok" ? "" : before + " before ") + problem + (after === "ok" ? "" : " and " + after);
    };
    return Object.keys(states).map(function (state) {
      return state + ": " + Object.keys(uses).map(function (name) { return name + " " + play(state, function (own) { uses[name](W, own); }) + " " + play(state, function (own) { uses[name](B, own); }); })
        .concat(Object.keys(others).map(function (name) { return name + " " + play(state, others[name]); })).join(", ");
    });
  },
  "endTransformFeedback: during a pause, with another program": function (gl) {
    var make = function () { return captures(gl, POINTS, ["a"]); }, it = make(), other = make(), own = room(gl, 0, 16), P = gl.POINTS, result = [];
    gl.useProgram(it);
    gl.beginTransformFeedback(P);
    gl.drawArrays(P, 0, 2);
    gl.pauseTransformFeedback();
    gl.useProgram(other);
    gl.drawArrays(P, 2, 1);
    result.push(error(gl), (gl.resumeTransformFeedback(), error(gl)), (gl.linkProgram(it), error(gl)), (gl.linkProgram(other), error(gl)), (gl.endTransformFeedback(), error(gl)), numbers(gl, own, Float32Array, 4), (gl.linkProgram(it), error(gl)));
    // The program is gone in the meantime.
    gl.useProgram(it);
    gl.beginTransformFeedback(P);
    gl.drawArrays(P, 3, 1);
    gl.pauseTransformFeedback();
    gl.useProgram(other);
    gl.deleteProgram(it);
    gl.drawArrays(P, 2, 1);
    result.push(error(gl), (gl.resumeTransformFeedback(), error(gl)), gl.isProgram(it), (gl.endTransformFeedback(), error(gl)), numbers(gl, own, Float32Array, 4));
    return result.concat(run(gl, "POINTS", 1, 1), numbers(gl, own, Float32Array, 4));
  },
  // The layer may have to interrupt the first one for that. Nothing is to get lost.
  "linkProgram: another program that captures, in the middle of it": function (gl) {
    var it = captures(gl, POINTS, ["a"]), own = room(gl, 0, 32), P = gl.POINTS, result = [];
    gl.useProgram(it);
    gl.beginTransformFeedback(P);
    gl.drawArrays(P, 0, 2);
    var other = captures(gl, POINTS, ["b", "a"]), third = captures(gl, POINTS, ["c", "a"], "SEPARATE_ATTRIBS");
    result.push(gl.getProgramParameter(other, gl.LINK_STATUS), error(gl));
    gl.drawArrays(P, 2, 1);
    gl.pauseTransformFeedback();
    result.push(gl.getProgramParameter(third, gl.LINK_STATUS), error(gl));
    gl.resumeTransformFeedback();
    gl.drawArrays(P, 3, 2);
    gl.endTransformFeedback();
    result.push(error(gl), numbers(gl, own, Float32Array, 8));
    gl.useProgram(other);
    result.push(run(gl, "POINTS", 1, 1), numbers(gl, own, Float32Array, 4));
    gl.useProgram(third);
    room(gl, 1, 32);
    return result.concat(run(gl, "POINTS", 1, 2), numbers(gl, own, Int32Array, 4));
  },
  "deleteBuffer: while it is being filled": function (gl) {
    var it = captures(gl, POINTS, ["a"]), F = gl.TRANSFORM_FEEDBACK, B = gl.TRANSFORM_FEEDBACK_BUFFER, P = gl.POINTS, result = [], own = room(gl, 0, 16);
    gl.useProgram(it);
    gl.beginTransformFeedback(P);
    gl.drawArrays(P, 0, 1);
    gl.deleteBuffer(own);
    result.push(error(gl), gl.isBuffer(own), gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0) === null, (gl.drawArrays(P, 1, 1), error(gl)));
    gl.pauseTransformFeedback();
    result.push((gl.drawArrays(P, 1, 1), error(gl)), (gl.resumeTransformFeedback(), error(gl)), (gl.endTransformFeedback(), error(gl)), (gl.drawArrays(P, 1, 1), error(gl)));
    // One that another object has stays for it.
    var t = gl.createTransformFeedback();
    gl.bindTransformFeedback(F, t);
    own = room(gl, 0, 16);
    gl.beginTransformFeedback(P);
    gl.drawArrays(P, 0, 1);
    gl.pauseTransformFeedback();
    gl.bindTransformFeedback(F, null);
    gl.deleteBuffer(own);
    result.push(error(gl), gl.isBuffer(own));
    gl.bindTransformFeedback(F, t);
    result.push((gl.resumeTransformFeedback(), error(gl)), (gl.drawArrays(P, 1, 1), error(gl)), (gl.endTransformFeedback(), error(gl)), (gl.beginTransformFeedback(P), error(gl)));
    return result;
  }
});
