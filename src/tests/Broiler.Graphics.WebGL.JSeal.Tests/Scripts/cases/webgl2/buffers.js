// Buffers in WebGL 2: more places for them, copying, reading, and what a buffer may be used for.

// A new buffer at a target. The data can also be a number of bytes.
function filled(gl, target, data) {
  var it = gl.createBuffer();
  gl.bindBuffer(gl[target], it);
  gl.bufferData(gl[target], data, gl.STATIC_DRAW);
  return it;
}

function bytesOf(gl, target, count, offset) {
  var list = new Uint8Array(count);
  gl.getBufferSubData(gl[target], offset || 0, list);
  return Array.prototype.join.call(list);
}

var TARGETS = { ARRAY_BUFFER: "ARRAY_BUFFER_BINDING", ELEMENT_ARRAY_BUFFER: "ELEMENT_ARRAY_BUFFER_BINDING", COPY_READ_BUFFER: "COPY_READ_BUFFER_BINDING", COPY_WRITE_BUFFER: "COPY_WRITE_BUFFER_BINDING", PIXEL_PACK_BUFFER: "PIXEL_PACK_BUFFER_BINDING", PIXEL_UNPACK_BUFFER: "PIXEL_UNPACK_BUFFER_BINDING",
  TRANSFORM_FEEDBACK_BUFFER: "TRANSFORM_FEEDBACK_BUFFER_BINDING", UNIFORM_BUFFER: "UNIFORM_BUFFER_BINDING" };

Object.assign(cases, {
  "bindBuffer: every target has its own": function (gl) {
    var names = Object.keys(TARGETS), own = names.map(function (name) { return filled(gl, name, 4); });
    var result = names.map(function (name, i) { return name + " " + (gl.getParameter(gl[TARGETS[name]]) === own[i]) + " " + gl.getBufferParameter(gl[name], gl.BUFFER_SIZE); });
    names.forEach(function (name) { gl.bindBuffer(gl[name], null); });
    return result.concat(names.map(function (name) { return gl.getParameter(gl[TARGETS[name]]); }), error(gl));
  },
  // A buffer with indices is for nothing else, except for copying (6.1).
  "bindBuffer: indices and everything else": function (gl) {
    var names = Object.keys(TARGETS), result = [];
    names.forEach(function (first) {
      names.forEach(function (second) {
        var it = gl.createBuffer();
        gl.bindBuffer(gl[first], it);
        gl.bindBuffer(gl[second], null);
        gl.bindBuffer(gl[second], it);
        var problem = error(gl);
        if (problem !== "ok") result.push(first + " and " + second + " " + problem + " " + (gl.getParameter(gl[TARGETS[second]]) === it));
        gl.bindBuffer(gl[first], null);
        gl.bindBuffer(gl[second], null);
      });
    });
    return result;
  },
  "bufferData: every usage": function (gl) {
    gl.bindBuffer(gl.UNIFORM_BUFFER, gl.createBuffer());
    return ["STREAM_DRAW", "STREAM_READ", "STREAM_COPY", "STATIC_DRAW", "STATIC_READ", "STATIC_COPY", "DYNAMIC_DRAW", "DYNAMIC_READ", "DYNAMIC_COPY"].map(function (name) {
      gl.bufferData(gl.UNIFORM_BUFFER, 8, gl[name]);
      return name + " " + (gl.getBufferParameter(gl.UNIFORM_BUFFER, gl.BUFFER_USAGE) === gl[name]) + " " + error(gl);
    });
  },
  "bufferData: a part of every kind of array": function (gl) {
    var result = [], from = [1, 2, 3, 4, 5, 6, 7, 8];
    [Int8Array, Uint8Array, Uint8ClampedArray, Int16Array, Uint16Array, Int32Array, Uint32Array, Float32Array, Float64Array].forEach(function (Type) {
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ARRAY_BUFFER, new Type(from), gl.STATIC_DRAW, 2, 3);
      var size = gl.getBufferParameter(gl.ARRAY_BUFFER, gl.BUFFER_SIZE), list = new Type(3);
      gl.getBufferSubData(gl.ARRAY_BUFFER, 0, list);
      gl.bufferSubData(gl.ARRAY_BUFFER, Type.BYTES_PER_ELEMENT, new Type(from), 6);
      var after = new Type(5);
      gl.getBufferSubData(gl.ARRAY_BUFFER, 0, after, 1, 3);
      result.push(size + " " + show(list) + " " + show(after) + " " + error(gl));
    });
    var view = new DataView(new Uint8Array(from).buffer, 1, 6);
    gl.bufferData(gl.ARRAY_BUFFER, view, gl.STATIC_DRAW, 1, 4);
    result.push("view " + bytesOf(gl, "ARRAY_BUFFER", 4) + " " + error(gl));
    // An array that shows only the end of its buffer
    gl.bufferData(gl.ARRAY_BUFFER, new Uint16Array(new Uint16Array(from).buffer, 4, 5), gl.STATIC_DRAW, 1);
    return result.concat("end " + bytesOf(gl, "ARRAY_BUFFER", 8) + " " + error(gl));
  },
  "bufferSubData: what does not fit changes nothing": function (gl) {
    filled(gl, "ARRAY_BUFFER", new Uint8Array([1, 2, 3, 4]));
    var all = new Uint8Array([9, 9, 9, 9, 9, 9]), result = [];
    [[0, 1, 5], [1, 0, 4], [3, 4, 2], [4, 0, 1], [0, 7, 0], [0, 0, 7], [4, 6, 0], [3, 5, 1]].forEach(function (it) { gl.bufferSubData(gl.ARRAY_BUFFER, it[0], all, it[1], it[2]); result.push(it.join() + ": " + error(gl) + " " + bytesOf(gl, "ARRAY_BUFFER", 4)); });
    return result;
  },
  "copyBufferSubData: between buffers and within one": function (gl) {
    var from = filled(gl, "COPY_READ_BUFFER", new Uint8Array([1, 2, 3, 4, 5, 6, 7, 8])), to = filled(gl, "COPY_WRITE_BUFFER", 8), result = [];
    gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.COPY_WRITE_BUFFER, 2, 1, 4);
    result.push(bytesOf(gl, "COPY_WRITE_BUFFER", 8) + " " + error(gl));
    gl.bindBuffer(gl.COPY_WRITE_BUFFER, from);
    [[0, 4, 4], [0, 4, 5], [4, 1, 3], [4, 1, 4], [0, 0, 8], [0, 0, 0], [8, 8, 0], [8, 0, 1]].forEach(function (it) { gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.COPY_WRITE_BUFFER, it[0], it[1], it[2]); result.push(it.join() + ": " + error(gl) + " " + bytesOf(gl, "COPY_READ_BUFFER", 8)); });
    gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.COPY_READ_BUFFER, 0, 6, 2);
    return result.concat(bytesOf(gl, "COPY_READ_BUFFER", 8) + " " + error(gl));
  },
  // A copy of indices still has to be checked before drawing.
  "copyBufferSubData: indices": function (gl) {
    ready(gl);
    var from = filled(gl, "ELEMENT_ARRAY_BUFFER", new Uint8Array([0, 1, 2, 0, 1, 99])), to = filled(gl, "ELEMENT_ARRAY_BUFFER", new Uint8Array([7, 7, 7])), result = [];
    gl.bindBuffer(gl.COPY_READ_BUFFER, from);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0);
    result.push("before: " + outside(gl, true));
    gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.ELEMENT_ARRAY_BUFFER, 0, 0, 3);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0);
    result.push("good: " + error(gl) + " " + pixel(gl, 1, 1));
    gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl.ELEMENT_ARRAY_BUFFER, 3, 0, 3);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0);
    return result.concat("bad: " + outside(gl, true), bytesOf(gl, "ELEMENT_ARRAY_BUFFER", 3), error(gl));
  },
  "getBufferSubData: into every kind of array": function (gl) {
    var result = [];
    filled(gl, "ARRAY_BUFFER", new Uint8Array([0, 0, 128, 63, 0, 0, 0, 192, 1, 0, 0, 0, 255, 255, 255, 255]));
    [Int8Array, Uint8Array, Uint8ClampedArray, Int16Array, Uint16Array, Int32Array, Uint32Array, Float32Array, Float64Array].forEach(function (Type) {
      var list = new Type(16 / Type.BYTES_PER_ELEMENT);
      gl.getBufferSubData(gl.ARRAY_BUFFER, 0, list);
      result.push((Type === Float64Array ? list.length : show(list)) + " " + error(gl));
    });
    var bytes = new Uint8Array(8), view = new DataView(bytes.buffer, 2, 5);
    gl.getBufferSubData(gl.ARRAY_BUFFER, 2, view, 1, 2);
    result.push(show(bytes) + " " + error(gl));
    gl.getBufferSubData(gl.ARRAY_BUFFER, 12, new Uint8Array(bytes.buffer, 6), 0);
    result.push(show(bytes) + " " + error(gl));
    // What goes wrong may write nothing (4.7.3), but Chromium writes zeros. So nobody looks here.
    gl.getBufferSubData(gl.ARRAY_BUFFER, 12, bytes);
    return result.concat(error(gl));
  },
  "getBufferSubData: indices": function (gl) {
    filled(gl, "ELEMENT_ARRAY_BUFFER", new Uint16Array([1, 2, 3]));
    var list = new Uint16Array(3);
    gl.getBufferSubData(gl.ELEMENT_ARRAY_BUFFER, 0, list);
    return [show(list), error(gl)];
  },
  "bindBufferBase and bindBufferRange: what getIndexedParameter says": function (gl) {
    var it = filled(gl, "UNIFORM_BUFFER", 1024), other = filled(gl, "ARRAY_BUFFER", 64), result = [];
    var places = function (label) {
      [0, 1, 2].forEach(function (i) {
        var found = gl.getIndexedParameter(gl.UNIFORM_BUFFER_BINDING, i);
        result.push(label + " " + i + ": " + (found === it ? "it" : found === other ? "other" : found) + " " + gl.getIndexedParameter(gl.UNIFORM_BUFFER_START, i) + " " + gl.getIndexedParameter(gl.UNIFORM_BUFFER_SIZE, i) + " " + error(gl));
      });
      var generic = gl.getParameter(gl.UNIFORM_BUFFER_BINDING);
      result.push(label + ", generic: " + (generic === it ? "it" : generic === other ? "other" : generic));
    };
    places("at first");
    gl.bindBuffer(gl.UNIFORM_BUFFER, null);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, it);
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 1, other, 0, 32);
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 2, it, 256, 16);
    places("bound");
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 2, null, 256, 16);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, null);
    places("without two");
    gl.deleteBuffer(other);
    places("deleted");
    // The range can be longer than the buffer. That only matters when it is used.
    gl.bindBufferRange(gl.UNIFORM_BUFFER, 2, it, 512, 4096);
    places("too long");
    gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 1, it, 4, 8);
    ["TRANSFORM_FEEDBACK_BUFFER_BINDING", "TRANSFORM_FEEDBACK_BUFFER_START", "TRANSFORM_FEEDBACK_BUFFER_SIZE"].forEach(function (name) { [0, 1].forEach(function (i) { var found = gl.getIndexedParameter(gl[name], i); result.push(name + " " + i + " " + (found === it ? "it" : found)); }); });
    return result.concat(gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING) === it, error(gl));
  },
  // Chromium remembers which kind of buffer it is, and even the place, although it has refused the call.
  "bindBufferBase and bindBufferRange: refused calls do not count": function (gl) {
    var calls = { "no size": ["bindBufferRange", 0, 0, 0], "an odd offset": ["bindBufferRange", 0, 3, 8], "no such place": ["bindBufferRange", 999, 0, 8], "no such place, all of it": ["bindBufferBase", 999] };
    return Object.keys(calls).map(function (label) {
      var it = gl.createBuffer(), call = calls[label];
      gl[call[0]].apply(gl, [gl.UNIFORM_BUFFER, call[1], it].concat(call.slice(2)));
      return label + ": " + error(gl) + " " + gl.isBuffer(it);
    });
  },
  "deleteBuffer: takes it out of all places": function (gl) {
    var it = filled(gl, "ARRAY_BUFFER", 1024), names = Object.keys(TARGETS).filter(function (name) { return name !== "ELEMENT_ARRAY_BUFFER"; }), result = [];
    names.forEach(function (name) { gl.bindBuffer(gl[name], it); });
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 3, it);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, it);
    gl.enableVertexAttribArray(2);
    gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 0, 0);
    gl.deleteBuffer(it);
    names.forEach(function (name) { result.push(name + " " + gl.getParameter(gl[TARGETS[name]])); });
    return result.concat(gl.getIndexedParameter(gl.UNIFORM_BUFFER_BINDING, 3), gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 1), gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING), gl.getVertexAttrib(2, gl.VERTEX_ATTRIB_ARRAY_ENABLED), error(gl));
  },
  // A buffer that transform feedback can write into is of no use for anything else, as long as it is bound for both (6.3).
  "a buffer with two roles": function (gl) {
    var it = filled(gl, "ARRAY_BUFFER", new Float32Array(64)), plain = filled(gl, "COPY_READ_BUFFER", 256), result = [], all = new Uint8Array(4);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, it);
    var play = function (label, action) { action(); result.push(label + ": " + error(gl)); };
    var uses = {
      bufferData: function (target) { gl.bufferData(gl[target], 256, gl.STATIC_DRAW); }, bufferSubData: function (target) { gl.bufferSubData(gl[target], 0, all); }, getBufferSubData: function (target) { gl.getBufferSubData(gl[target], 0, all); },
      "copy from": function (target) { gl.copyBufferSubData(gl[target], gl.COPY_READ_BUFFER, 0, 0, 4); }, "copy to": function (target) { gl.copyBufferSubData(gl.COPY_READ_BUFFER, gl[target], 0, 0, 4); }, getBufferParameter: function (target) { gl.getBufferParameter(gl[target], gl.BUFFER_SIZE); }
    };
    Object.keys(uses).forEach(function (name) { play(name + ", only for captures", function () { uses[name]("TRANSFORM_FEEDBACK_BUFFER"); }); });
    ["ARRAY_BUFFER", "COPY_WRITE_BUFFER", "UNIFORM_BUFFER", "PIXEL_PACK_BUFFER"].forEach(function (target) {
      gl.bindBuffer(gl[target], it);
      Object.keys(uses).forEach(function (name) { play(name + " at " + target, function () { uses[name](target); }); });
      play("at the other target", function () { gl.bufferSubData(gl.TRANSFORM_FEEDBACK_BUFFER, 0, all); });
      gl.bindBuffer(gl[target], null);
    });
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, it);
    play("readPixels", function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0); });
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    texture(gl, 1, 1);
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, it);
    play("texSubImage2D", function () { gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0); });
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null);
    // Another object of transform feedback has other buffers.
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, gl.createTransformFeedback());
    play("with another object", function () { gl.bufferSubData(gl.ARRAY_BUFFER, 0, all); });
    gl.bindBuffer(gl.TRANSFORM_FEEDBACK_BUFFER, it);
    play("the general place does not count", function () { gl.bufferSubData(gl.ARRAY_BUFFER, 0, all); });
    gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, null);
    return result.concat(gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING) === it, gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0) === it, error(gl));
  },
  "drawing with a buffer that has two roles": function (gl) {
    var it = ready(gl), position = gl.getParameter(gl.ARRAY_BUFFER_BINDING), result = [];
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, position);
    result.push("vertices: " + drawn(gl));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, null);
    result.push("without: " + drawn(gl));
    // An attribute that the program does not read, and one that is switched off
    var other = filled(gl, "ARRAY_BUFFER", new Float32Array(16));
    gl.vertexAttribPointer(3, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 1, other);
    result.push("switched off: " + drawn(gl));
    gl.enableVertexAttribArray(3);
    result.push("not read: " + drawn(gl));
    gl.disableVertexAttribArray(3);
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 2, other);
    return result.concat("uniforms that are not read: " + drawn(gl));
  }
});
