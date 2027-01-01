// Two mistakes in one call, for the operations that WebGL 2 adds. See mistakes.js for those of WebGL 1.

// A buffer with some bytes that is bound somewhere
function buffer(gl, target, size) {
  var it = gl.createBuffer();
  gl.bindBuffer(gl[target], it);
  if (size !== undefined) gl.bufferData(gl[target], size, gl.STATIC_DRAW);
  return it;
}

// Binds something for a while. What was there before comes back.
function bound(gl, bind, target, object, before) {
  return function () { gl[bind](gl[target], object); return function () { gl[bind](gl[target], before || null); }; };
}

// Does something for a while, and then something else.
function during(action, after) { return function () { action(); return after; }; }

function lost(gl) { var it = gl.createBuffer(); gl.deleteBuffer(it); return it; }

// A texture with an image for each target
function textures2(gl) {
  gl.getExtension("WEBGL_compressed_texture_s3tc");
  var it = { flat: texture(gl, 4, 4), cube: cube(gl, 4), volume: gl.createTexture(), layers: gl.createTexture() };
  [["TEXTURE_3D", it.volume], ["TEXTURE_2D_ARRAY", it.layers]].forEach(function (pair) {
    gl.bindTexture(gl[pair[0]], pair[1]);
    gl.texImage3D(gl[pair[0]], 0, gl.RGBA, 4, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
  });
  return it;
}

// For operations that fix the storage of a texture. That works only once, so each call gets new textures, or none.
function stores(gl, name, target, good, mistakes) {
  var kind = "new", own = Object.create(null);
  ["TEXTURE_2D", "TEXTURE_3D", "TEXTURE_2D_ARRAY", "TEXTURE_CUBE_MAP", "TEXTURE_CUBE_MAP_POSITIVE_X", "RGBA", "DEPTH_COMPONENT16"].forEach(function (it) { own[it] = gl[it]; });
  own.getError = function () { return gl.getError(); };
  own[name] = function () {
    ["TEXTURE_2D", "TEXTURE_3D", "TEXTURE_2D_ARRAY", "TEXTURE_CUBE_MAP"].forEach(function (it) { gl.bindTexture(gl[it], kind === "none" ? null : gl.createTexture()); });
    if (kind === "fixed") gl[name].apply(gl, good);
    gl[name].apply(gl, arguments);
  };
  var change = function (to) { return function () { kind = to; return function () { kind = "new"; }; }; };
  gl.getExtension("WEBGL_compressed_texture_s3tc");
  return combine(own, name, good, Object.assign({ "no texture": change("none"), "fixed already": change("fixed") }, mistakes));
}

function renderbufferWith(gl, format, samples, width) {
  var it = gl.createRenderbuffer();
  gl.bindRenderbuffer(gl.RENDERBUFFER, it);
  gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples || 0, gl[format], width || 8, width || 8);
  return it;
}

// A framebuffer for reading or for drawing, with renderbuffers in some places
function framebufferWith(gl, target, parts) {
  var it = gl.createFramebuffer();
  gl.bindFramebuffer(gl[target], it);
  for (var place in parts) gl.framebufferRenderbuffer(gl[target], gl[place], gl.RENDERBUFFER, parts[place]);
  return it;
}

var PLAIN = ["#version 300 es\nin vec4 position; out vec4 shade; void main() { gl_Position = position; gl_PointSize = 1.0; shade = position; }", "#version 300 es\nprecision mediump float; in vec4 shade; out vec4 colour; void main() { colour = shade; }"];

// A program in use whose vertex shader has something to capture
function capturing(gl, names, mode) {
  var it = gl.createProgram();
  gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, PLAIN[0]));
  gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, PLAIN[1]));
  gl.transformFeedbackVaryings(it, names || ["shade"], mode || gl.INTERLEAVED_ATTRIBS);
  gl.linkProgram(it);
  gl.useProgram(it);
  return it;
}

Object.assign(cases, {
  // ---- buffers ----------------------------------------------------------------------------------
  "copyBufferSubData: two mistakes": function (gl) {
    var from = buffer(gl, "COPY_READ_BUFFER", 64), to = buffer(gl, "COPY_WRITE_BUFFER", 32), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 64);
    return combine(gl, "copyBufferSubData", [gl.COPY_READ_BUFFER, gl.COPY_WRITE_BUFFER, 0, 0, 8], {
      "read target": { 0: 1 }, "nothing at the read target": { 0: "UNIFORM_BUFFER" }, "write target": { 1: 1 }, "nothing at the write target": { 1: "UNIFORM_BUFFER" }, "read from -1": { 2: -1 }, "read from 60": { 2: 60 }, "read from far": { 2: Math.pow(2, 40) }, "write to -1": { 3: -1 }, "write to 30": { 3: 30 },
      "size -1": { 4: -1 }, "size 0": { 4: 0 }, "size 40": { 4: 40 }, "far size": { 4: Math.pow(2, 40) }, "from indices": bound(gl, "bindBuffer", "COPY_READ_BUFFER", indices, from), "to indices": bound(gl, "bindBuffer", "COPY_WRITE_BUFFER", indices, to), "the same buffer": bound(gl, "bindBuffer", "COPY_WRITE_BUFFER", from, to)
    });
  },
  "getBufferSubData: two mistakes": function (gl) {
    buffer(gl, "ARRAY_BUFFER", 16);
    return combine(gl, "getBufferSubData", [gl.ARRAY_BUFFER, 0, new Uint16Array(4), 0, 0], {
      target: { 0: 1 }, "nothing bound": { 0: "UNIFORM_BUFFER" }, "from -1": { 1: -1 }, "from 12": { 1: 12 }, "from 17": { 1: 17 }, "from far": { 1: Math.pow(2, 40) }, "a long array": { 2: new Uint8Array(20) }, "no room": { 2: new Uint8Array(0) }, "to 3": { 3: 3 }, "to 4": { 3: 4 }, "to 9": { 3: 9 }, "length 2": { 4: 2 }, "length 5": { 4: 5 }
    });
  },
  "bufferData: a part of an array and two mistakes": function (gl) {
    buffer(gl, "ARRAY_BUFFER", 16);
    return combine(gl, "bufferData", [gl.ARRAY_BUFFER, new Uint16Array(4), gl.STATIC_DRAW, 0, 0], {
      target: { 0: 1 }, "nothing bound": { 0: "UNIFORM_BUFFER" }, usage: { 2: 1 }, "from 4": { 3: 4 }, "from 5": { 3: 5 }, "length 4": { 4: 4 }, "length 5": { 4: 5 }, "another array": { 1: new Uint8Array(0) }
    });
  },
  "bufferSubData: a part of an array and two mistakes": function (gl) {
    buffer(gl, "ARRAY_BUFFER", 16);
    return combine(gl, "bufferSubData", [gl.ARRAY_BUFFER, 0, new Uint16Array(4), 0, 0], {
      target: { 0: 1 }, "nothing bound": { 0: "UNIFORM_BUFFER" }, "at -1": { 1: -1 }, "at 10": { 1: 10 }, "at 20": { 1: 20 }, "at far": { 1: Math.pow(2, 40) }, "from 3": { 3: 3 }, "from 4": { 3: 4 }, "from 5": { 3: 5 }, "length 4": { 4: 4 }, "length 5": { 4: 5 }, "a long array": { 2: new Uint8Array(20) }
    });
  },
  "bindBuffer: two mistakes": function (gl) {
    var own = buffer(gl, "ARRAY_BUFFER", 16), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 16), other = newContext().createBuffer();
    return combine(gl, "bindBuffer", [gl.UNIFORM_BUFFER, own], { target: { 0: 1 }, "for indices": { 0: "ELEMENT_ARRAY_BUFFER" }, "for copying": { 0: "COPY_READ_BUFFER" }, indices: { 1: indices }, "another context": { 1: other }, deleted: { 1: lost(gl) }, none: { 1: null } });
  },
  "bindBufferBase: two mistakes": function (gl) {
    var own = buffer(gl, "ARRAY_BUFFER", 16), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 16), other = newContext().createBuffer();
    return combine(gl, "bindBufferBase", [gl.UNIFORM_BUFFER, 0, own], { target: { 0: 1 }, "another target": { 0: "ARRAY_BUFFER" }, "for captures": { 0: "TRANSFORM_FEEDBACK_BUFFER" }, "index 5": { 1: 5 }, "index 1000": { 1: 1000 }, indices: { 2: indices }, "another context": { 2: other }, deleted: { 2: lost(gl) }, none: { 2: null }, new: { 2: gl.createBuffer() } });
  },
  "bindBufferRange: two mistakes": function (gl) {
    var own = buffer(gl, "ARRAY_BUFFER", 16), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 16), other = newContext().createBuffer();
    return combine(gl, "bindBufferRange", [gl.UNIFORM_BUFFER, 0, own, 0, 16], {
      target: { 0: 1 }, "for captures": { 0: "TRANSFORM_FEEDBACK_BUFFER" }, "index 1000": { 1: 1000 }, indices: { 2: indices }, "another context": { 2: other }, deleted: { 2: lost(gl) }, none: { 2: null }, "at -1": { 3: -1 }, "at 2": { 3: 2 }, "at 1024": { 3: 1024 }, "at far": { 3: Math.pow(2, 40) }, "size -1": { 4: -1 }, "size 0": { 4: 0 }, "size 3": { 4: 3 }, "far size": { 4: Math.pow(2, 40) }
    });
  },
  "getIndexedParameter: two mistakes": function (gl) { return combine(gl, "getIndexedParameter", [gl.UNIFORM_BUFFER_BINDING, 0], { target: { 0: 1 }, "another name": { 0: "UNIFORM_BUFFER" }, "for captures": { 0: "TRANSFORM_FEEDBACK_BUFFER_BINDING" }, "index 5": { 1: 5 }, "index 1000": { 1: 1000 } }); },

  // ---- vertices ---------------------------------------------------------------------------------
  // Without a buffer, Chromium does not look at the other arguments. The specification says nothing of the kind.
  "vertexAttribIPointer: two mistakes": function (gl) {
    buffer(gl, "ARRAY_BUFFER", 64);
    return combine(gl, "vertexAttribIPointer", [0, 4, gl.INT, 0, 0], {
      "index 1000": { 0: 1000 }, "size 0": { 1: 0 }, "size 5": { 1: 5 }, type: { 2: 1 }, "type float": { 2: "FLOAT" }, "stride -1": { 3: -1 }, "stride 6": { 3: 6 }, "stride 256": { 3: 256 }, "offset -4": { 4: -4 }, "offset 2": { 4: 2 }, "offset 4": { 4: 4 }
    });
  },
  "vertexAttribPointer: packed numbers and two mistakes": function (gl) {
    buffer(gl, "ARRAY_BUFFER", 64);
    return combine(gl, "vertexAttribPointer", [0, 4, gl.INT_2_10_10_10_REV, false, 0, 0], {
      "index 1000": { 0: 1000 }, "size 0": { 1: 0 }, "size 3": { 1: 3 }, "size 5": { 1: 5 }, type: { 2: 1 }, "no sign": { 2: "UNSIGNED_INT_2_10_10_10_REV" }, "whole numbers": { 2: "INT" }, halves: { 2: "HALF_FLOAT" }, "stride 6": { 4: 6 }, "stride 256": { 4: 256 }, "offset 2": { 5: 2 }, "offset 4": { 5: 4 }
    });
  },
  "vertexAttribI4iv: two mistakes": function (gl) { return combine(gl, "vertexAttribI4iv", [0, [1, 2, 3, 4]], { "index 1000": { 0: 1000 }, three: { 1: [1, 2, 3] }, none: { 1: [] }, five: { 1: [1, 2, 3, 4, 5] }, "an array": { 1: new Int32Array(2) } }); },
  "vertexAttribDivisor: two mistakes": function (gl) { return combine(gl, "vertexAttribDivisor", [0, 1], { "index 1000": { 0: 1000 }, "divisor -1": { 1: -1 } }); },
  "drawArraysInstanced: two mistakes": function (gl) {
    var own = ready(gl), old = program(gl);
    return combine(gl, "drawArraysInstanced", [gl.TRIANGLES, 0, 3, 1], {
      mode: { 0: 7 }, "first -1": { 1: -1 }, "count -1": { 2: -1 }, "no vertices": { 2: 0 }, "instances -1": { 3: -1 }, "no instances": { 3: 0 }, "no program": during(function () { gl.useProgram(null); }, function () { gl.useProgram(own); }), "not complete": drawInto(gl),
      "no buffer": during(function () { gl.enableVertexAttribArray(1); }, function () { gl.disableVertexAttribArray(1); }), "no colour": during(function () { gl.useProgram(old); }, function () { gl.useProgram(own); })
    });
  },
  "drawElementsInstanced: two mistakes": function (gl) {
    var own = ready(gl), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 64);
    return combine(gl, "drawElementsInstanced", [gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0, 1], {
      mode: { 0: 7 }, "count -1": { 1: -1 }, "no vertices": { 1: 0 }, "count 99": { 1: 99 }, type: { 2: 1 }, "type int": { 2: "UNSIGNED_INT" }, "offset -2": { 3: -2 }, "offset 1": { 3: 1 }, "offset 1000": { 3: 1000 }, "instances -1": { 4: -1 }, "no instances": { 4: 0 },
      "no program": during(function () { gl.useProgram(null); }, function () { gl.useProgram(own); }), "not complete": drawInto(gl), "no indices": unbind(gl, "bindBuffer", "ELEMENT_ARRAY_BUFFER", indices)
    });
  },
  "drawRangeElements: two mistakes": function (gl) {
    var own = ready(gl), indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", 64);
    return combine(gl, "drawRangeElements", [gl.TRIANGLES, 0, 2, 3, gl.UNSIGNED_SHORT, 0], {
      mode: { 0: 7 }, "from 5": { 1: 5 }, "to 0": { 2: 0 }, "count -1": { 3: -1 }, "no vertices": { 3: 0 }, "count 99": { 3: 99 }, type: { 4: 1 }, "type int": { 4: "UNSIGNED_INT" }, "offset -2": { 5: -2 }, "offset 1": { 5: 1 }, "offset 1000": { 5: 1000 },
      "no program": during(function () { gl.useProgram(null); }, function () { gl.useProgram(own); }), "not complete": drawInto(gl), "no indices": unbind(gl, "bindBuffer", "ELEMENT_ARRAY_BUFFER", indices)
    });
  },

  // ---- textures ---------------------------------------------------------------------------------
  "texStorage2D: two mistakes": function (gl) {
    return stores(gl, "texStorage2D", gl.TEXTURE_2D, [gl.TEXTURE_2D, 1, gl.RGBA8, 8, 8], {
      target: { 0: 1 }, "a side": { 0: "TEXTURE_CUBE_MAP_POSITIVE_X" }, "a cube": { 0: "TEXTURE_CUBE_MAP" }, "three dimensions": { 0: "TEXTURE_3D" }, "no level": { 1: 0 }, "level -1": { 1: -1 }, "5 levels": { 1: 5 }, "99 levels": { 1: 99 }, format: { 2: 1 }, "no size in its name": { 2: "RGBA" }, "depths": { 2: "DEPTH_COMPONENT16" }, blocks: { 2: 0x83F3 },
      "no width": { 3: 0 }, "width -1": { 3: -1 }, "width 7": { 3: 7 }, wide: { 3: 1 << 20 }, "no height": { 4: 0 }, "height 6": { 4: 6 }
    });
  },
  "texStorage3D: two mistakes": function (gl) {
    return stores(gl, "texStorage3D", gl.TEXTURE_2D_ARRAY, [gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, 8, 8, 4], {
      target: { 0: 1 }, "two dimensions": { 0: "TEXTURE_2D" }, "three dimensions": { 0: "TEXTURE_3D" }, "no level": { 1: 0 }, "5 levels": { 1: 5 }, "99 levels": { 1: 99 }, format: { 2: 1 }, "no size in its name": { 2: "RGBA" }, "depths": { 2: "DEPTH_COMPONENT16" }, blocks: { 2: 0x83F3 },
      "no width": { 3: 0 }, "width 7": { 3: 7 }, wide: { 3: 1 << 20 }, "height -1": { 4: -1 }, "height 6": { 4: 6 }, "no depth": { 5: 0 }, deep: { 5: 1 << 20 }
    });
  },
  "texImage3D: two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, unpack = gl.createBuffer(), fixed = gl.createTexture();
    gl.bindTexture(T, fixed);
    gl.texStorage3D(T, 1, gl.RGBA8, 4, 4, 4);
    gl.bindTexture(T, all.volume);
    return combine(gl, "texImage3D", [T, 0, gl.RGBA, 4, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(256)], {
      target: { 0: 1 }, "two dimensions": { 0: "TEXTURE_2D" }, layers: { 0: "TEXTURE_2D_ARRAY" }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "internal depth": { 2: "DEPTH_COMPONENT16" }, "internal blocks": { 2: 0x83F3 }, "width -1": { 3: -1 }, "no width": { 3: 0 }, wide: { 3: 1 << 20 }, "height 5": { 4: 5 }, "depth -1": { 5: -1 }, "no depth": { 5: 0 }, deep: { 5: 1 << 20 },
      border: { 6: 1 }, format: { 7: 1 }, "format RGB": { 7: "RGB" }, "format depth": { 7: "DEPTH_COMPONENT" }, type: { 8: 1 }, "type 565": { 8: "UNSIGNED_SHORT_5_6_5" }, "few bytes": { 9: new Uint8Array(5) }, shorts: { 9: new Uint16Array(256) }, "no texels": { 9: null }, "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); }),
      fixed: during(function () { gl.bindTexture(T, fixed); }, function () { gl.bindTexture(T, all.volume); }), "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); }), flipped: during(function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true); }, function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); })
    });
  },
  "texImage3D: depths for layers and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D_ARRAY;
    return combine(gl, "texImage3D", [T, 0, gl.DEPTH_COMPONENT16, 4, 4, 4, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT, null], {
      "three dimensions": { 0: "TEXTURE_3D" }, "level 1": { 1: 1 }, "internal RGBA": { 2: "RGBA" }, "internal 24": { 2: "DEPTH_COMPONENT24" }, "with stencil": { 2: "DEPTH24_STENCIL8" }, "width 5": { 3: 5 }, wide: { 3: 1 << 20 }, "4000 layers": { 5: 4000 }, "format RGBA": { 7: "RGBA" }, "type byte": { 8: "UNSIGNED_BYTE" }, texels: { 9: new Uint16Array(64) }, bytes: { 9: new Uint8Array(64) }
    });
  },
  "texImage3D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 256);
    return combine(gl, "texImage3D", [T, 0, gl.RGBA, 4, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, 0], {
      target: { 0: 1 }, "level -1": { 1: -1 }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "width -1": { 3: -1 }, "no width": { 3: 0 }, "height 5": { 4: 5 }, deep: { 5: 1 << 20 }, format: { 7: 1 }, type: { 8: 1 }, "type 4444": { 8: "UNSIGNED_SHORT_4_4_4_4" }, "offset -1": { 9: -1 }, "offset 1": { 9: 1 }, "offset 4": { 9: 4 }, "offset 256": { 9: 256 }, "offset far": { 9: Math.pow(2, 40) },
      "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack), flipped: during(function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true); }, function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); }), "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); })
    });
  },
  "texImage3D: a part of an array and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, unpack = gl.createBuffer();
    return combine(gl, "texImage3D", [T, 0, gl.RGBA, 4, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(300), 0], {
      target: { 0: 1 }, "level -1": { 1: -1 }, internal: { 2: 1 }, "width -1": { 3: -1 }, type: { 8: 1 }, shorts: { 9: new Uint16Array(300) }, "offset 44": { 10: 44 }, "offset 45": { 10: 45 }, "offset 300": { 10: 300 }, "offset 301": { 10: 301 }, "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); })
    });
  },
  // For an image, Chromium 159 crashes if the width is negative, has no memory if it is 0, and does not look at the border.
  "texImage3D: an image and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, unpack = gl.createBuffer();
    return combine(gl, "texImage3D", [T, 0, gl.RGBA, 2, 2, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, imageData(2, 4, new Array(32).fill(7))], {
      target: { 0: 1 }, "level -1": { 1: -1 }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "width 3": { 3: 3 }, "height 5": { 4: 5 }, "2 layers": { 5: 2 }, "3 layers": { 5: 3 }, format: { 7: 1 }, type: { 8: 1 }, "type byte": { 8: "BYTE" },
      broken: { 9: image("broken") }, "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); }), "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); })
    });
  },
  "texSubImage3D: two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, unpack = gl.createBuffer(), empty = gl.createTexture();
    return combine(gl, "texSubImage3D", [T, 0, 0, 0, 0, 4, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(256)], {
      target: { 0: 1 }, "two dimensions": { 0: "TEXTURE_2D" }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 1": { 2: 1 }, "y far": { 3: 0x7FFFFFFF }, "z -1": { 4: -1 }, "z 1": { 4: 1 }, "width -1": { 5: -1 }, "no width": { 5: 0 }, wide: { 5: 1 << 20 }, "depth 5": { 7: 5 }, format: { 8: 1 }, "format RGB": { 8: "RGB" }, type: { 9: 1 }, "type 4444": { 9: "UNSIGNED_SHORT_4_4_4_4" },
      "few bytes": { 10: new Uint8Array(5) }, shorts: { 10: new Uint16Array(256) }, "no texels": { 10: null }, "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); }), "no image": during(function () { gl.bindTexture(T, empty); }, function () { gl.bindTexture(T, all.volume); }),
      "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); }), multiplied: during(function () { gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true); }, function () { gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false); })
    });
  },
  "texSubImage3D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D_ARRAY, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 256);
    return combine(gl, "texSubImage3D", [T, 0, 0, 0, 0, 4, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, 0], {
      "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 1": { 2: 1 }, "z 1": { 4: 1 }, "width -1": { 5: -1 }, format: { 8: 1 }, "type 4444": { 9: "UNSIGNED_SHORT_4_4_4_4" }, "offset -1": { 10: -1 }, "offset 1": { 10: 1 }, "offset far": { 10: Math.pow(2, 40) }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack)
    });
  },
  "copyTexSubImage3D: two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D, empty = gl.createTexture();
    return combine(gl, "copyTexSubImage3D", [T, 0, 0, 0, 0, 0, 0, 4, 4], {
      target: { 0: 1 }, "two dimensions": { 0: "TEXTURE_2D" }, "level -1": { 1: -1 }, "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 1": { 2: 1 }, "z -1": { 4: -1 }, "z 4": { 4: 4 }, "from far": { 5: 0x7FFFFFFF }, "width -1": { 7: -1 }, "no width": { 7: 0 }, "height 5": { 8: 5 }, "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); }),
      "no image": during(function () { gl.bindTexture(T, empty); }, function () { gl.bindTexture(T, all.volume); }), "not complete": drawInto(gl), "whole numbers": drawInto(gl, function () { return renderbufferWith(gl, "RGBA8I"); }), "four samples": drawInto(gl, function () { return renderbufferWith(gl, "RGBA8", 4); })
    });
  },
  "compressedTexImage3D: two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D_ARRAY, unpack = gl.createBuffer();
    return combine(gl, "compressedTexImage3D", [T, 0, 0x83F3, 4, 4, 2, 0, new Uint8Array(32), 0, 0], {
      target: { 0: 1 }, "three dimensions": { 0: "TEXTURE_3D" }, "level -1": { 1: -1 }, "level 1": { 1: 1 }, internal: { 2: 1 }, "internal RGBA8": { 2: "RGBA8" }, "width -1": { 3: -1 }, "width 3": { 3: 3 }, wide: { 3: 1 << 20 }, "depth -1": { 5: -1 }, "no layers": { 5: 0 }, border: { 6: 1 }, "few bytes": { 7: new Uint8Array(20) }, "offset 1": { 8: 1 }, "offset 33": { 8: 33 }, "length 16": { 9: 16 }, "length 40": { 9: 40 },
      "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); }), "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.layers); })
    });
  },
  // From a buffer, Chromium gives another error for a negative offset than the specification wants (4.7.6), and it cuts an
  // offset to 32 bits.
  "compressedTexImage3D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D_ARRAY, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 64);
    return combine(gl, "compressedTexImage3D", [T, 0, 0x83F3, 4, 4, 2, 0, 32, 0], {
      "level 1": { 1: 1 }, internal: { 2: 1 }, "width 3": { 3: 3 }, "no layers": { 5: 0 }, border: { 6: 1 }, "size -1": { 7: -1 }, "size 16": { 7: 16 }, "size 80": { 7: 80 }, "offset 1": { 8: 1 }, "offset 40": { 8: 40 }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack)
    });
  },
  "compressedTexSubImage3D: two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D_ARRAY, blocks = gl.createTexture();
    gl.bindTexture(T, blocks);
    gl.compressedTexImage3D(T, 0, 0x83F3, 8, 8, 2, 0, new Uint8Array(128));
    return combine(gl, "compressedTexSubImage3D", [T, 0, 0, 0, 0, 4, 4, 1, 0x83F3, new Uint8Array(16), 0, 0], {
      target: { 0: 1 }, "three dimensions": { 0: "TEXTURE_3D" }, "level 1": { 1: 1 }, "x -4": { 2: -4 }, "x 2": { 2: 2 }, "x 8": { 2: 8 }, "z -1": { 4: -1 }, "z 2": { 4: 2 }, "width 2": { 5: 2 }, "width -4": { 5: -4 }, "no layers": { 7: 0 }, format: { 8: 1 }, "format DXT1": { 8: 0x83F0 }, "format RGBA8": { 8: "RGBA8" }, "few bytes": { 9: new Uint8Array(8) }, "offset 1": { 10: 1 }, "length 8": { 11: 8 },
      "not compressed": during(function () { gl.bindTexture(T, all.layers); }, function () { gl.bindTexture(T, blocks); }), "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, blocks); })
    });
  },
  "texImage2D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 64);
    return combine(gl, "texImage2D", [T, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, 0], {
      target: { 0: 1 }, "level -1": { 1: -1 }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "width -1": { 3: -1 }, "no width": { 3: 0 }, "height 5": { 4: 5 }, border: { 5: 1 }, format: { 6: 1 }, type: { 7: 1 }, "type 4444": { 7: "UNSIGNED_SHORT_4_4_4_4" }, "offset -1": { 8: -1 }, "offset 1": { 8: 1 }, "offset far": { 8: Math.pow(2, 40) }, "texels of an array": { 8: new Uint8Array(64) }, "no texels": { 8: null }, "an image": { 8: image("colours") },
      "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack), flipped: during(function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true); }, function () { gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); }), "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.flat); })
    });
  },
  "texSubImage2D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 64);
    return combine(gl, "texSubImage2D", [T, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, 0], {
      "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 1": { 2: 1 }, "width -1": { 4: -1 }, "no width": { 4: 0 }, format: { 6: 1 }, "type 4444": { 7: "UNSIGNED_SHORT_4_4_4_4" }, "offset -1": { 8: -1 }, "offset 1": { 8: 1 }, "offset far": { 8: Math.pow(2, 40) }, "texels of an array": { 8: new Uint8Array(64) }, "no texels": { 8: null }, "an image": { 8: image("colours") }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack)
    });
  },
  "compressedTexImage2D: a part, a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 64), part;
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null);
    part = combine(gl, "compressedTexImage2D", [T, 0, 0x83F3, 4, 4, 0, new Uint8Array(20), 0, 16], { internal: { 2: 1 }, "width 3": { 3: 3 }, border: { 5: 1 }, "offset 4": { 7: 4 }, "offset 5": { 7: 5 }, "offset 21": { 7: 21 }, "length 0": { 8: 0 }, "length 8": { 8: 8 }, "length 99": { 8: 99 }, "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack); }, function () { gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null); }) });
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, unpack);
    return part.concat(combine(gl, "compressedTexImage2D", [T, 0, 0x83F3, 4, 4, 0, 16, 0], { internal: { 2: 1 }, "width 3": { 3: 3 }, border: { 5: 1 }, "size -1": { 6: -1 }, "size 8": { 6: 8 }, "size 80": { 6: 80 }, "offset 1": { 7: 1 }, "offset 50": { 7: 50 }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack) }));
  },
  "compressedTexSubImage2D: a buffer and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_2D, unpack = buffer(gl, "PIXEL_UNPACK_BUFFER", 64);
    texture(gl);
    gl.compressedTexImage2D(T, 0, 0x83F3, 8, 8, 0, 64, 0);
    return combine(gl, "compressedTexSubImage2D", [T, 0, 0, 0, 4, 4, 0x83F3, 16, 0], { "x 2": { 2: 2 }, "x 8": { 2: 8 }, "width 2": { 4: 2 }, format: { 6: 1 }, "format DXT1": { 6: 0x83F0 }, "size -1": { 7: -1 }, "size 8": { 7: 8 }, "size 80": { 7: 80 }, "offset 50": { 8: 50 }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_UNPACK_BUFFER", unpack) });
  },
  "texParameteri: names of WebGL 2 and two mistakes": function (gl) {
    var all = textures2(gl), T = gl.TEXTURE_3D;
    return combine(gl, "texParameteri", [T, gl.TEXTURE_BASE_LEVEL, 0], {
      target: { 0: 1 }, "no texture": during(function () { gl.bindTexture(T, null); }, function () { gl.bindTexture(T, all.volume); }), "greatest level": { 1: "TEXTURE_MAX_LEVEL" }, "third direction": { 1: "TEXTURE_WRAP_R" }, comparison: { 1: "TEXTURE_COMPARE_FUNC" }, "least detail": { 1: "TEXTURE_MIN_LOD" }, fixed: { 1: "TEXTURE_IMMUTABLE_FORMAT" }, "level -1": { 2: -1 }, "level 5": { 2: 5 }, repeat: { 2: "REPEAT" }
    });
  },
  "samplerParameteri: two mistakes": function (gl) {
    var own = gl.createSampler(), other = newContext().createSampler(), dead = gl.createSampler();
    gl.deleteSampler(dead);
    return combine(gl, "samplerParameteri", [own, gl.TEXTURE_WRAP_S, gl.REPEAT], { "another context": { 0: other }, deleted: { 0: dead }, name: { 1: 1 }, filter: { 1: "TEXTURE_MAG_FILTER" }, "base level": { 1: "TEXTURE_BASE_LEVEL" }, "least detail": { 1: "TEXTURE_MIN_LOD" }, value: { 2: 1 } });
  },
  "bindSampler: two mistakes": function (gl) {
    var own = gl.createSampler(), other = newContext().createSampler(), dead = gl.createSampler();
    gl.deleteSampler(dead);
    return combine(gl, "bindSampler", [0, own], { "unit 1000": { 0: 1000 }, "a name for a unit": { 0: "TEXTURE0" }, "another context": { 1: other }, deleted: { 1: dead }, none: { 1: null } });
  },

  // ---- framebuffers -----------------------------------------------------------------------------
  "framebufferTextureLayer: two mistakes": function (gl) {
    var all = textures2(gl), own = framebuffer(gl), other = newContext().createTexture(), dead = gl.createTexture();
    gl.deleteTexture(dead);
    return combine(gl, "framebufferTextureLayer", [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, all.layers, 0, 0], {
      target: { 0: 1 }, place: { 1: 1 }, "ninth colour": { 1: 0x8CE8 }, flat: { 2: all.flat }, "a cube": { 2: all.cube }, "three dimensions": { 2: all.volume }, never: { 2: gl.createTexture() }, "another context": { 2: other }, deleted: { 2: dead }, none: { 2: null }, "level -1": { 3: -1 }, "level 99": { 3: 99 }, "layer -1": { 4: -1 }, "layer 9": { 4: 9 }, "layer 9999": { 4: 9999 },
      "no framebuffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); })
    });
  },
  "renderbufferStorageMultisample: two mistakes": function (gl) {
    var own = renderbuffer(gl);
    return combine(gl, "renderbufferStorageMultisample", [gl.RENDERBUFFER, 1, gl.RGBA8, 8, 8], {
      target: { 0: 1 }, "samples -1": { 1: -1 }, "no samples": { 1: 0 }, "99 samples": { 1: 99 }, format: { 2: 1 }, "no size in its name": { 2: "RGBA" }, "whole numbers": { 2: "RGBA8I" }, "only for textures": { 2: "RGB9_E5" }, "depths and stencil": { 2: "DEPTH_STENCIL" }, "width -1": { 3: -1 }, "no width": { 3: 0 }, wide: { 3: 1 << 20 }, "height -1": { 4: -1 },
      "no renderbuffer": during(function () { gl.bindRenderbuffer(gl.RENDERBUFFER, null); }, function () { gl.bindRenderbuffer(gl.RENDERBUFFER, own); })
    });
  },
  "getInternalformatParameter: two mistakes": function (gl) { return combine(gl, "getInternalformatParameter", [gl.RENDERBUFFER, gl.RGBA8, gl.SAMPLES], { target: { 0: 1 }, format: { 1: 1 }, "depths and stencil": { 1: "DEPTH_STENCIL" }, name: { 2: 1 } }); },
  "readBuffer: two mistakes": function (gl) {
    framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8") });
    return combine(gl, "readBuffer", [gl.COLOR_ATTACHMENT0], { name: { 0: 1 }, back: { 0: "BACK" }, none: { 0: "NONE" }, "nothing there": { 0: "COLOR_ATTACHMENT1" }, "ninth colour": { 0: 0x8CE8 }, "drawing buffer": during(function () { var own = gl.getParameter(gl.FRAMEBUFFER_BINDING); gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.own = own; }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, gl.own); }) });
  },
  "blitFramebuffer: two mistakes": function (gl) {
    var colours = renderbufferWith(gl, "RGBA8"), others = renderbufferWith(gl, "RGBA8"), depth = renderbufferWith(gl, "DEPTH24_STENCIL8"), other = renderbufferWith(gl, "DEPTH24_STENCIL8");
    var from = framebufferWith(gl, "READ_FRAMEBUFFER", { COLOR_ATTACHMENT0: colours, DEPTH_STENCIL_ATTACHMENT: depth }), to = framebufferWith(gl, "DRAW_FRAMEBUFFER", { COLOR_ATTACHMENT0: others, DEPTH_STENCIL_ATTACHMENT: other });
    var back = function () { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to); };
    var source = function (parts) { return during(function () { framebufferWith(gl, "READ_FRAMEBUFFER", parts); }, back); }, aim = function (parts) { return during(function () { framebufferWith(gl, "DRAW_FRAMEBUFFER", parts); }, back); };
    return combine(gl, "blitFramebuffer", [0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST], {
      "another area": { 6: 4 }, "turned over": { 4: 8, 6: 0 }, "far": { 0: -2147483648 }, mask: { 8: 1 }, "no mask": { 8: 0 }, depths: { 8: gl.DEPTH_BUFFER_BIT }, stencil: { 8: gl.STENCIL_BUFFER_BIT }, everything: { 8: gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT }, filter: { 9: 1 }, "filter LINEAR": { 9: "LINEAR" },
      "read nothing": source({}), "read a side too many": source({ COLOR_ATTACHMENT0: colours, COLOR_ATTACHMENT1: renderbufferWith(gl, "RGBA8", 0, 4) }), "read bytes of RGB": source({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGB8") }), "read whole numbers": source({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8I") }), "read four samples": source({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8", 4) }),
      "read four samples of RGB": source({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGB8", 4) }), "read only depths": source({ DEPTH_ATTACHMENT: renderbufferWith(gl, "DEPTH_COMPONENT24") }), "read no buffer": during(function () { gl.readBuffer(gl.NONE); }, function () { gl.readBuffer(gl.COLOR_ATTACHMENT0); }),
      "draw into nothing": aim({}), "draw into whole numbers": aim({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8UI") }), "draw into four samples": aim({ COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8", 4) }), "draw into the same image": aim({ COLOR_ATTACHMENT0: colours, DEPTH_STENCIL_ATTACHMENT: depth }), "draw into other depths": aim({ COLOR_ATTACHMENT0: others, DEPTH_ATTACHMENT: renderbufferWith(gl, "DEPTH_COMPONENT16") }),
      "draw into no buffer": during(function () { gl.drawBuffers([gl.NONE]); }, function () { gl.drawBuffers([gl.COLOR_ATTACHMENT0]); }), "the same framebuffer": during(function () { gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, from); }, back), "into the drawing buffer": during(function () { gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null); }, back), "from the drawing buffer": during(function () { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null); }, back)
    });
  },
  "invalidateSubFramebuffer: two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8") });
    return combine(gl, "invalidateSubFramebuffer", [gl.FRAMEBUFFER, [gl.COLOR_ATTACHMENT0], 0, 0, 8, 8], {
      target: { 0: 1 }, place: { 1: [1] }, "nothing there": { 1: [gl.COLOR_ATTACHMENT1, gl.DEPTH_ATTACHMENT] }, "ninth colour": { 1: [0x8CE8] }, "names of the drawing buffer": { 1: [gl.COLOR] }, "no list": { 1: [] }, "x -1": { 2: -1 }, "width -1": { 4: -1 }, wide: { 4: 1 << 20 }, "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); })
    });
  },
  "clearBufferfv: two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8") }), whole = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8I") });
    gl.bindFramebuffer(gl.FRAMEBUFFER, own);
    return combine(gl, "clearBufferfv", [gl.COLOR, 0, [0, 0, 0, 0], 0], {
      buffer: { 0: 1 }, depths: { 0: "DEPTH" }, stencil: { 0: "STENCIL" }, both: { 0: "DEPTH_STENCIL" }, "buffer -1": { 1: -1 }, "buffer 1": { 1: 1 }, "buffer 8": { 1: 8 }, three: { 2: [1, 2, 3] }, none: { 2: [] }, "offset 1": { 3: 1 }, "offset 9": { 3: 9 }, "whole numbers": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, whole); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }),
      "not complete": during(function () { framebuffer(gl); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }), "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }), "draw buffer NONE": during(function () { gl.drawBuffers([gl.NONE]); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); gl.drawBuffers([gl.COLOR_ATTACHMENT0]); })
    });
  },
  "clearBufferiv: two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8I"), DEPTH_STENCIL_ATTACHMENT: renderbufferWith(gl, "DEPTH24_STENCIL8") });
    return combine(gl, "clearBufferiv", [gl.COLOR, 0, [0, 0, 0, 0], 0], { buffer: { 0: 1 }, depths: { 0: "DEPTH" }, stencil: { 0: "STENCIL" }, "buffer 1": { 1: 1 }, "buffer 8": { 1: 8 }, three: { 2: [1, 2, 3] }, none: { 2: [] }, "offset 4": { 3: 4 }, "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }) });
  },
  "clearBufferuiv: two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8UI") });
    return combine(gl, "clearBufferuiv", [gl.COLOR, 0, [0, 0, 0, 0], 0], { buffer: { 0: 1 }, depths: { 0: "DEPTH" }, stencil: { 0: "STENCIL" }, "buffer 1": { 1: 1 }, "buffer 8": { 1: 8 }, three: { 2: [1, 2, 3] }, "offset 1": { 3: 1 }, "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }) });
  },
  "clearBufferfi: two mistakes": function (gl) { return combine(gl, "clearBufferfi", [gl.DEPTH_STENCIL, 0, 1, 0], { buffer: { 0: 1 }, depths: { 0: "DEPTH" }, "buffer 1": { 1: 1 }, "buffer 8": { 1: 8 }, "not complete": drawInto(gl) }); },
  "clear: whole numbers and two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8I") });
    return combine(gl, "clear", [gl.COLOR_BUFFER_BIT], { mask: { 0: 1 }, depths: { 0: "DEPTH_BUFFER_BIT" }, "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }), "not complete": during(function () { framebuffer(gl); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }) });
  },
  "drawBuffers: two mistakes": function (gl) {
    var own = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8") }), C = gl.COLOR_ATTACHMENT0;
    return combine(gl, "drawBuffers", [[C]], { name: { 0: [1] }, "a name behind": { 0: [C + 1, 1] }, back: { 0: [gl.BACK] }, "wrong place": { 0: [C + 1] }, "nine": { 0: new Array(9).fill(0) }, "nine with a name": { 0: [0, 0, 0, 0, 0, 0, 0, 0, 1] }, none: { 0: [] }, two: { 0: [C, C + 1] }, "drawing buffer": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }, function () { gl.bindFramebuffer(gl.FRAMEBUFFER, own); }) });
  },
  "readPixels: a buffer and two mistakes": function (gl) {
    var pack = buffer(gl, "PIXEL_PACK_BUFFER", 64), whole = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8I") }), samples = framebufferWith(gl, "FRAMEBUFFER", { COLOR_ATTACHMENT0: renderbufferWith(gl, "RGBA8", 4) });
    var back = function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); };
    back();
    return combine(gl, "readPixels", [0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, 0], {
      "x far": { 0: 0x7FFFFFFF }, "width -1": { 2: -1 }, "no width": { 2: 0 }, "width 5": { 2: 5 }, format: { 4: 1 }, "format RGB": { 4: "RGB" }, "whole format": { 4: "RGBA_INTEGER" }, type: { 5: 1 }, "type 4444": { 5: "UNSIGNED_SHORT_4_4_4_4" }, "type int": { 5: "INT" }, "offset -1": { 6: -1 }, "offset 1": { 6: 1 }, "offset 64": { 6: 64 }, "offset 65": { 6: 65 }, "offset far": { 6: Math.pow(2, 40) },
      "an array": { 6: new Uint8Array(64) }, nothing: { 6: null }, "no buffer": unbind(gl, "bindBuffer", "PIXEL_PACK_BUFFER", pack), "not complete": drawInto(gl), "whole numbers": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, whole); }, back), "four samples": during(function () { gl.bindFramebuffer(gl.FRAMEBUFFER, samples); }, back), "no read buffer": during(function () { gl.readBuffer(gl.NONE); }, function () { back(); gl.readBuffer(gl.BACK); })
    });
  },
  "readPixels: a part of an array and two mistakes": function (gl) {
    var pack = buffer(gl, "PIXEL_PACK_BUFFER", 64);
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    return combine(gl, "readPixels", [0, 0, 2, 2, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(20), 0], {
      "width -1": { 2: -1 }, format: { 4: 1 }, "format RGB": { 4: "RGB" }, type: { 5: 1 }, shorts: { 6: new Uint16Array(20) }, clamped: { 6: new Uint8ClampedArray(20) }, "offset 4": { 7: 4 }, "offset 5": { 7: 5 }, "offset 20": { 7: 20 }, "offset 21": { 7: 21 }, "not complete": drawInto(gl), "a buffer": during(function () { gl.bindBuffer(gl.PIXEL_PACK_BUFFER, pack); }, function () { gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null); }),
      "skip one": during(function () { gl.pixelStorei(gl.PACK_SKIP_PIXELS, 1); }, function () { gl.pixelStorei(gl.PACK_SKIP_PIXELS, 0); }), "short rows": during(function () { gl.pixelStorei(gl.PACK_ROW_LENGTH, 1); }, function () { gl.pixelStorei(gl.PACK_ROW_LENGTH, 0); })
    });
  },

  // ---- programs, queries, fences and transform feedback -----------------------------------------
  "uniformBlockBinding: two mistakes": function (gl) {
    var own = program(gl, "#version 300 es\nuniform B { vec4 a; }; void main() { gl_Position = a; }", PLAIN[1].replace("in vec4 shade;", "const vec4 shade = vec4(1);")), other = newContext().createProgram(), dead = gl.createProgram();
    gl.deleteProgram(dead);
    var mistakes = { "another context": { 0: other }, deleted: { 0: dead }, "not linked": { 0: gl.createProgram() }, "block 1": { 1: 1 }, "no block": { 1: gl.INVALID_INDEX } };
    return combine(gl, "uniformBlockBinding", [own, 0, 1], Object.assign({ "place 1000": { 2: 1000 } }, mistakes)).concat(combine(gl, "getActiveUniformBlockParameter", [own, 0, gl.UNIFORM_BLOCK_BINDING], Object.assign({ name: { 2: 1 } }, mistakes)),
      combine(gl, "getActiveUniformBlockName", [own, 0], mistakes), combine(gl, "getActiveUniforms", [own, [0], gl.UNIFORM_TYPE], { "another context": { 0: other }, deleted: { 0: dead }, "uniform 9": { 1: [0, 9] }, "no uniform": { 1: [] }, name: { 2: 1 } }));
  },
  "transformFeedbackVaryings: two mistakes": function (gl) {
    var own = capturing(gl), other = newContext().createProgram(), dead = gl.createProgram(), five = ["a", "b", "c", "d", "e"];
    gl.deleteProgram(dead);
    gl.useProgram(null);
    return combine(gl, "transformFeedbackVaryings", [own, ["shade"], gl.SEPARATE_ATTRIBS], { "another context": { 0: other }, deleted: { 0: dead }, "not linked": { 0: gl.createProgram() }, five: { 1: five }, none: { 1: [] }, "a word that is taken": { 1: ["webgl_x"] }, mode: { 2: 1 }, together: { 2: "INTERLEAVED_ATTRIBS" } })
      .concat(combine(gl, "getTransformFeedbackVarying", [own, 0], { "another context": { 0: other }, deleted: { 0: dead }, "not linked": { 0: gl.createProgram() }, "number 1": { 1: 1 } }));
  },
  "beginTransformFeedback: two mistakes": function (gl) {
    var own = capturing(gl), plain = program(gl, PLAIN[0], PLAIN[1]), room = buffer(gl, "ARRAY_BUFFER", 256);
    gl.bindBuffer(gl.ARRAY_BUFFER, null);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, room);
    var play = gl.beginTransformFeedback, stop = function (after) { return function () { gl.endTransformFeedback(); while (gl.getError()); if (after) after(); }; };
    return combine({ begin: function (mode) { gl.beginTransformFeedback(mode); gl.code = gl.getError(); gl.endTransformFeedback(); while (gl.getError()); }, getError: function () { var it = gl.code; gl.code = 0; return it; }, POINTS: gl.POINTS }, "begin", [gl.POINTS], {
      mode: { 0: 7 }, "lines in strips": { 0: gl.LINE_STRIP }, "no program": during(function () { gl.useProgram(null); }, function () { gl.useProgram(own); }), "nothing to capture": during(function () { gl.useProgram(plain); }, function () { gl.useProgram(own); }), "no buffer": during(function () { gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, null); }, function () { gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, room); }),
      "a second role": during(function () { gl.bindBuffer(gl.ARRAY_BUFFER, room); }, function () { gl.bindBuffer(gl.ARRAY_BUFFER, null); }), "no room": during(function () { gl.bindBufferRange(gl.TRANSFORM_FEEDBACK_BUFFER, 0, room, 0, 4); }, function () { gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, room); })
    });
  },
  "beginQuery: two mistakes": function (gl) {
    var own = gl.createQuery(), other = newContext().createQuery(), dead = gl.createQuery(), used = gl.createQuery(), active = gl.createQuery();
    gl.deleteQuery(dead);
    gl.beginQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, used);
    gl.endQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN);
    return combine({ begin: function (target, query) { gl.beginQuery(target, query); gl.code = gl.getError(); gl.endQuery(target); while (gl.getError()); }, getError: function () { var it = gl.code; gl.code = 0; return it; }, TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN: gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, ANY_SAMPLES_PASSED_CONSERVATIVE: gl.ANY_SAMPLES_PASSED_CONSERVATIVE }, "begin", [gl.ANY_SAMPLES_PASSED, own], {
      target: { 0: 1 }, "another target": { 0: "ANY_SAMPLES_PASSED_CONSERVATIVE" }, "a third target": { 0: "TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN" }, "another context": { 1: other }, deleted: { 1: dead }, "used for something else": { 1: used }, "one is active": during(function () { gl.beginQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE, active); }, function () { gl.endQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE); while (gl.getError()); })
    });
  },
  "getQueryParameter: two mistakes": function (gl) {
    var own = gl.createQuery(), other = newContext().createQuery(), dead = gl.createQuery(), active = gl.createQuery();
    gl.deleteQuery(dead);
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, own);
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, active);
    return combine(gl, "getQueryParameter", [own, gl.QUERY_RESULT_AVAILABLE], { "another context": { 0: other }, deleted: { 0: dead }, active: { 0: active }, never: { 0: gl.createQuery() }, name: { 1: 1 } }).concat(combine(gl, "getQuery", [gl.ANY_SAMPLES_PASSED, gl.CURRENT_QUERY], { target: { 0: 1 }, name: { 1: 1 } }));
  },
  "clientWaitSync: two mistakes": function (gl) {
    var own = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), other = newContext(), far = other.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), dead = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), sync = { "another context": { 0: far }, deleted: { 0: dead } };
    gl.deleteSync(dead);
    return combine(gl, "clientWaitSync", [own, 0, 0], Object.assign({ flags: { 1: 2 }, flush: { 1: 1 }, "a while": { 2: 1e9 }, "for ever": { 2: -1 } }, sync)).concat(combine(gl, "waitSync", [own, 0, -1], Object.assign({ flags: { 1: 1 }, "no time": { 2: 0 }, "a while": { 2: 1e9 } }, sync)),
      combine(gl, "getSyncParameter", [own, gl.SYNC_STATUS], Object.assign({ name: { 1: 1 } }, sync)), combine(gl, "fenceSync", [gl.SYNC_GPU_COMMANDS_COMPLETE, 0], { condition: { 0: 1 }, flags: { 1: 1 } }));
  },
  "bindVertexArray and the like: two mistakes": function (gl) {
    var far = newContext(), names = { VertexArray: [], Sampler: [], Query: [], TransformFeedback: [] }, result = [];
    Object.keys(names).forEach(function (name) {
      var own = gl["create" + name](), other = far["create" + name](), dead = gl["create" + name]();
      gl["delete" + name](dead);
      result = result.concat(name, combine(gl, "delete" + name, [gl["create" + name]()], { "another context": { 0: other }, deleted: { 0: dead }, none: { 0: null } }), combine(gl, "is" + name, [own], { "another context": { 0: other }, deleted: { 0: dead }, none: { 0: null } }));
    });
    var array = gl.createVertexArray(), feedback = gl.createTransformFeedback(), dead = gl.createVertexArray(), gone = gl.createTransformFeedback();
    gl.deleteVertexArray(dead);
    gl.deleteTransformFeedback(gone);
    return result.concat(combine(gl, "bindVertexArray", [array], { "another context": { 0: far.createVertexArray() }, deleted: { 0: dead }, none: { 0: null } }), combine(gl, "bindTransformFeedback", [gl.TRANSFORM_FEEDBACK, feedback], { target: { 0: 1 }, "another context": { 1: far.createTransformFeedback() }, deleted: { 1: gone }, none: { 1: null } }));
  }
});
