// Two mistakes in one call. WebGL does not say which of the errors a page gets, but pages may have been written with
// one browser. So the checks have the order of Chromium's.

// Tries every mistake alone and with every other one. A mistake replaces arguments, by their index, or it changes the
// state and gives back a function that puts it right again. Texts are names of constants.
function combine(gl, name, good, mistakes) {
  var labels = Object.keys(mistakes);
  var play = function (list) {
    var args = good.slice(), undo = [], taken = {};
    for (var i = 0; i < list.length; i++) {
      var it = mistakes[list[i]];
      if (typeof it === "function") { undo.push(it()); continue; }
      for (var index in it) {
        if (taken[index]) return null;
        taken[index] = true;
        args[index] = typeof it[index] === "string" ? gl[it[index]] : it[index];
      }
    }
    gl[name].apply(gl, args);
    var code = error(gl);
    undo.forEach(function (back) { back(); });
    return code + (gl.getError() ? " and one more" : "");
  };
  return ["good: " + play([])].concat(labels.map(function (first, i) {
    var line = [first + ": " + play([first])];
    labels.slice(i + 1).forEach(function (second) { var code = play([first, second]); if (code) line.push(second + " " + code); });
    return line.join(", ");
  }));
}

// Mistakes in the state, for a while.
function unbind(gl, bind, target, object) { return function () { gl[bind](gl[target], null); return function () { gl[bind](gl[target], object); }; }; }
function drawInto(gl, own) {
  return function () { framebuffer(gl, own && own()); return function () { gl.bindFramebuffer(gl.FRAMEBUFFER, null); }; };
}
function other(gl, bound, format) { return function () { var it = texture(gl, 8, 8, format); gl.bindTexture(gl.TEXTURE_2D, bound); return it; }; }

// A texture with every extension that brings formats.
function colours(gl) {
  ["OES_texture_float", "WEBGL_depth_texture", "WEBGL_compressed_texture_s3tc"].forEach(function (name) { gl.getExtension(name); });
  return texture(gl, 4, 4);
}

Object.assign(cases, {
  "texImage2D: two mistakes": function (gl) {
    var own = colours(gl);
    return combine(gl, "texImage2D", [gl.TEXTURE_2D, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64)], {
      target: { 0: 1 }, "another target": { 0: "TEXTURE_CUBE_MAP" }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "width -1": { 3: -1 }, "wide": { 3: 1 << 20 }, "width 3": { 3: 3 }, "height -1": { 4: -1 }, border: { 5: 1 },
      format: { 6: 1 }, "format RGB": { 6: "RGB" }, "format depth": { 6: "DEPTH_COMPONENT" }, type: { 7: 1 }, "type 565": { 7: "UNSIGNED_SHORT_5_6_5" }, "type float": { 7: "FLOAT" }, "few bytes": { 8: new Uint8Array(5) }, shorts: { 8: new Uint16Array(64) }, "no texels": { 8: null }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own)
    });
  },
  "texSubImage2D: two mistakes": function (gl) {
    var own = colours(gl);
    return combine(gl, "texSubImage2D", [gl.TEXTURE_2D, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64)], {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 2": { 2: 2 }, "x far": { 2: 0x7FFFFFFF }, "y -1": { 3: -1 }, "y far": { 3: 0x7FFFFFFF }, "width -1": { 4: -1 }, "wide": { 4: 1 << 20 }, "width 5": { 4: 5 }, "height -1": { 5: -1 }, format: { 6: 1 }, "format RGB": { 6: "RGB" }, type: { 7: 1 },
      "type 565": { 7: "UNSIGNED_SHORT_5_6_5" }, "type 4444": { 7: "UNSIGNED_SHORT_4_4_4_4" }, "type float": { 7: "FLOAT" }, "few bytes": { 8: new Uint8Array(5) }, shorts: { 8: new Uint16Array(64) }, "no texels": { 8: null }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own)
    });
  },
  "copyTexImage2D: two mistakes": function (gl) {
    var own = colours(gl);
    return combine(gl, "copyTexImage2D", [gl.TEXTURE_2D, 0, gl.RGBA, 0, 0, 4, 4, 0], {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, internal: { 2: 1 }, "internal depth": { 2: "DEPTH_COMPONENT" }, "x far": { 3: 0x7FFFFFFF }, "y far": { 4: 0x7FFFFFFF }, "width -1": { 5: -1 }, "wide": { 5: 1 << 20 }, "width 3": { 5: 3 }, "height -1": { 6: -1 }, "high": { 6: 1 << 20 }, border: { 7: 1 },
      "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own), "not complete": drawInto(gl), "without alpha": drawInto(gl, other(gl, own, gl.RGB)), "the texture itself": drawInto(gl, function () { return own; })
    });
  },
  "copyTexSubImage2D: two mistakes": function (gl) {
    var own = colours(gl);
    return combine(gl, "copyTexSubImage2D", [gl.TEXTURE_2D, 0, 0, 0, 0, 0, 4, 4], {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 2": { 2: 2 }, "x far": { 2: 0x7FFFFFFF }, "y -1": { 3: -1 }, "y far": { 3: 0x7FFFFFFF }, "from far": { 4: 0x7FFFFFFF }, "from far above": { 5: 0x7FFFFFFF }, "width -1": { 6: -1 }, "wide": { 6: 1 << 20 }, "height -1": { 7: -1 }, "height 5": { 7: 5 },
      "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own), "not complete": drawInto(gl), "without alpha": drawInto(gl, other(gl, own, gl.RGB)), "the texture itself": drawInto(gl, function () { return own; })
    });
  },
  "compressedTexImage2D: two mistakes": function (gl) {
    var own = colours(gl);
    return combine(gl, "compressedTexImage2D", [gl.TEXTURE_2D, 0, 0x83F1, 4, 4, 0, new Uint8Array(8)], {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, internal: { 2: 1 }, "width -1": { 3: -1 }, "wide": { 3: 1 << 20 }, "width 3": { 3: 3 }, "height -1": { 4: -1 }, border: { 5: 1 }, "few bytes": { 6: new Uint8Array(5) }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own)
    });
  },
  "renderbufferStorage: two mistakes": function (gl) {
    var own = renderbuffer(gl);
    return combine(gl, "renderbufferStorage", [gl.RENDERBUFFER, gl.RGBA4, 4, 4], { target: { 0: 1 }, format: { 1: 1 }, "width -1": { 2: -1 }, "wide": { 2: 1 << 20 }, "height -1": { 3: -1 }, "high": { 3: 1 << 20 }, "no renderbuffer": unbind(gl, "bindRenderbuffer", "RENDERBUFFER", own) });
  },
  "framebufferTexture2D: two mistakes": function (gl) {
    var side = cube(gl, 4), own = texture(gl, 4, 4), frame = framebuffer(gl);
    return combine(gl, "framebufferTexture2D", [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, own, 0], {
      target: { 0: 1 }, attachment: { 1: 1 }, "attachment 1": { 1: 0x8CE1 }, "kind of texture": { 2: 1 }, "a side": { 2: "TEXTURE_CUBE_MAP_POSITIVE_X" }, "all sides": { 2: "TEXTURE_CUBE_MAP" }, "a cube": { 3: side }, "level 1": { 4: 1 }, "level -1": { 4: -1 }, "no framebuffer": unbind(gl, "bindFramebuffer", "FRAMEBUFFER", frame)
    });
  },
  "framebufferRenderbuffer: two mistakes": function (gl) {
    var own = renderbuffer(gl, gl.RGBA4), frame = framebuffer(gl);
    return combine(gl, "framebufferRenderbuffer", [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, own], { target: { 0: 1 }, attachment: { 1: 1 }, "attachment 1": { 1: 0x8CE1 }, "kind of renderbuffer": { 2: 1 }, none: { 3: null }, "no framebuffer": unbind(gl, "bindFramebuffer", "FRAMEBUFFER", frame) });
  },
  "bufferData: two mistakes": function (gl) {
    var own = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, own);
    return combine(gl, "bufferData", [gl.ARRAY_BUFFER, 4, gl.STATIC_DRAW], { target: { 0: 1 }, "no indices": { 0: "ELEMENT_ARRAY_BUFFER" }, "size -1": { 1: -1 }, "no data": { 1: null }, usage: { 2: 1 }, "no buffer": unbind(gl, "bindBuffer", "ARRAY_BUFFER", own) });
  },
  "bufferSubData: two mistakes": function (gl) {
    var own = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, own);
    gl.bufferData(gl.ARRAY_BUFFER, 8, gl.STATIC_DRAW);
    return combine(gl, "bufferSubData", [gl.ARRAY_BUFFER, 0, new Uint8Array(4)], {
      target: { 0: 1 }, "no indices": { 0: "ELEMENT_ARRAY_BUFFER" }, "offset -1": { 1: -1 }, "offset 5": { 1: 5 }, "offset far": { 1: 1e12 }, "many bytes": { 2: new Uint8Array(9) }, "no bytes": { 2: new Uint8Array(0) }, "no buffer": unbind(gl, "bindBuffer", "ARRAY_BUFFER", own)
    });
  },
  // Without a buffer, Chromium does not look at the other arguments as long as the offset is 0.
  "vertexAttribPointer: two mistakes": function (gl) {
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    return combine(gl, "vertexAttribPointer", [0, 4, gl.FLOAT, false, 0, 0], {
      index: { 0: 999 }, "size 0": { 1: 0 }, "size 5": { 1: 5 }, type: { 2: 1 }, "type int": { 2: "INT" }, "stride -1": { 4: -1 }, "stride 256": { 4: 256 }, "stride 3": { 4: 3 }, "offset -1": { 5: -1 }, "offset 2": { 5: 2 }, "offset far": { 5: 1e12 }
    });
  },
  "drawElements: two mistakes": function (gl) {
    var it = ready(gl), own = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, own);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array([0, 1, 2]), gl.STATIC_DRAW);
    return combine(gl, "drawElements", [gl.TRIANGLES, 3, gl.UNSIGNED_SHORT, 0], {
      mode: { 0: 99 }, "count -1": { 1: -1 }, "count 0": { 1: 0 }, "count 9": { 1: 9 }, type: { 2: 1 }, "type int": { 2: "UNSIGNED_INT" }, "offset -1": { 3: -1 }, "offset 1": { 3: 1 }, "offset far": { 3: 1e12 }, "not complete": drawInto(gl), "no indices": unbind(gl, "bindBuffer", "ELEMENT_ARRAY_BUFFER", own),
      "no program": function () { gl.useProgram(null); return function () { gl.useProgram(it); }; },
      "two stencil masks": function () { gl.stencilMaskSeparate(gl.FRONT, 1); gl.enable(gl.STENCIL_TEST); return function () { gl.stencilMask(-1); gl.disable(gl.STENCIL_TEST); }; }
    });
  },
  // Without OES_texture_float, because Chromium allows FLOAT here as soon as a page asks for it.
  "readPixels: two mistakes": function (gl) {
    return combine(gl, "readPixels", [0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64)], {
      "x far": { 0: 0x7FFFFFFF }, "y far": { 1: 0x7FFFFFFF }, "width -1": { 2: -1 }, "height -1": { 3: -1 }, format: { 4: 1 }, "format RGB": { 4: "RGB" }, "format depth": { 4: "DEPTH_COMPONENT" }, type: { 5: 1 }, "type 565": { 5: "UNSIGNED_SHORT_5_6_5" }, "type float": { 5: "FLOAT" }, "few bytes": { 6: new Uint8Array(5) }, shorts: { 6: new Uint16Array(64) },
      "no array": { 6: null }, "not complete": drawInto(gl)
    });
  }
});
