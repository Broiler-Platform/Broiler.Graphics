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
  "texImage2D: two mistakes on a side of a cube": function (gl) {
    var shorts = gl.UNSIGNED_SHORT, all = new Uint16Array(64);
    colours(gl);
    cube(gl, 4);
    return combine(gl, "texImage2D", [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null], {
      "level 1": { 1: 1 }, "level 99": { 1: 99 }, "not square": { 3: 2 }, "not square on level 1": { 1: 1, 3: 2 }, wide: { 3: 1 << 20, 4: 1 << 20 }, "wide on level 1": { 1: 1, 3: 1 << 20, 4: 1 << 20 }, "three on level 1": { 1: 1, 3: 3, 4: 3 }, border: { 5: 1 },
      depths: { 2: "DEPTH_COMPONENT", 6: "DEPTH_COMPONENT", 7: shorts }, "depths with texels": { 2: "DEPTH_COMPONENT", 6: "DEPTH_COMPONENT", 7: shorts, 8: all }, "few bytes": { 8: new Uint8Array(3) }, shorts: { 8: all }, "type 565": { 7: "UNSIGNED_SHORT_5_6_5" }, "format RGB": { 6: "RGB" }
    });
  },
  // The functions for images are described in images.js.
  "texImage2D: an image and two mistakes": function (gl) {
    var own = colours(gl), good = [gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image("colours")];
    return combine(gl, "texImage2D", good, {
      target: { 0: 1 }, "another target": { 0: "TEXTURE_CUBE_MAP" }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1 and three wide": { 1: 1, 5: image("wide") }, internal: { 2: 1 }, "internal RGB": { 2: "RGB" }, "internal S3TC": { 2: 0x83F0 },
      format: { 3: 1 }, "format RGB": { 3: "RGB" }, "format depth": { 3: "DEPTH_COMPONENT" }, "all depth": { 2: "DEPTH_COMPONENT", 3: "DEPTH_COMPONENT", 4: "UNSIGNED_SHORT" }, type: { 4: 1 }, "type 565": { 4: "UNSIGNED_SHORT_5_6_5" }, "type float": { 4: "FLOAT" },
      broken: { 5: image("broken") }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own)
    });
  },
  "texSubImage2D: an image and two mistakes": function (gl) {
    var own = colours(gl), good = [gl.TEXTURE_2D, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, image("colours")];
    return combine(gl, "texSubImage2D", good, {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, "x -1": { 2: -1 }, "x 3": { 2: 3 }, "x far": { 2: 0x7FFFFFFF }, "y 3": { 3: 3 }, format: { 4: 1 }, "format RGB": { 4: "RGB" }, "format depth": { 4: "DEPTH_COMPONENT" },
      type: { 5: 1 }, "type 565": { 5: "UNSIGNED_SHORT_5_6_5" }, "type float": { 5: "FLOAT" }, broken: { 6: image("broken") }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own),
      "a depth texture": function () { var it = texture(gl, 4, 4, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT); return function () { gl.bindTexture(gl.TEXTURE_2D, own); }; }
    });
  },
  "texImage2D: an image and two mistakes on a side of a cube": function (gl) {
    colours(gl);
    cube(gl, 4);
    return combine(gl, "texImage2D", [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image("colours")], {
      "level -1": { 1: -1 }, "level 99": { 1: 99 }, "not square": { 5: image("wide") }, broken: { 5: image("broken") }, format: { 3: 1 }, "format RGB": { 3: "RGB" }, "type 565": { 4: "UNSIGNED_SHORT_5_6_5" }, "all depth": { 2: "DEPTH_COMPONENT", 3: "DEPTH_COMPONENT", 4: "UNSIGNED_SHORT" }
    });
  },
  "texSubImage2D: two mistakes on a side of a cube": function (gl) {
    var shorts = gl.UNSIGNED_SHORT, all = new Uint16Array(64);
    colours(gl);
    cube(gl, 4);
    return combine(gl, "texSubImage2D", [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64)], {
      "level 1": { 1: 1 }, "level 99": { 1: 99 }, "x -1": { 2: -1 }, "x 9": { 2: 9 }, "width -1": { 4: -1 }, wide: { 4: 1 << 20 }, high: { 5: 1 << 20 }, depths: { 6: "DEPTH_COMPONENT", 7: shorts, 8: all }, "depths, but none": { 6: "DEPTH_COMPONENT", 7: shorts, 8: null }, "no texels": { 8: null }, "few bytes": { 8: new Uint8Array(3) }, "type 565": { 7: "UNSIGNED_SHORT_5_6_5" }, "format RGB": { 6: "RGB" }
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
  "compressedTexSubImage2D: two mistakes": function (gl) {
    var plain = colours(gl), own = texture(gl, 4, 4);
    gl.compressedTexImage2D(gl.TEXTURE_2D, 0, 0x83F1, 8, 8, 0, new Uint8Array(32));
    return combine(gl, "compressedTexSubImage2D", [gl.TEXTURE_2D, 0, 4, 4, 4, 4, 0x83F1, new Uint8Array(8)], {
      target: { 0: 1 }, "level -1": { 1: -1 }, "level 99": { 1: 99 }, "level 1": { 1: 1 }, "x -4": { 2: -4 }, "x 2": { 2: 2 }, "x 8": { 2: 8 }, "y far": { 3: 0x7FFFFFFC }, "width -4": { 4: -4 }, "width 2": { 4: 2 }, "width 8": { 4: 8 }, "height -4": { 5: -4 }, format: { 6: 1 }, "another format": { 6: 0x83F3 },
      "few bytes": { 7: new Uint8Array(5) }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own), "not compressed": function () { gl.bindTexture(gl.TEXTURE_2D, plain); return function () { gl.bindTexture(gl.TEXTURE_2D, own); }; }
    });
  },
  "generateMipmap: two mistakes": function (gl) {
    var own = colours(gl), change = function (w, h, format, type) { return function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl[format], w, h, 0, gl[format], gl[type], null); return function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null); }; }; };
    return combine(gl, "generateMipmap", [gl.TEXTURE_2D], { target: { 0: 1 }, "a side": { 0: "TEXTURE_CUBE_MAP_POSITIVE_X" }, "no cube": { 0: "TEXTURE_CUBE_MAP" }, "three texels": change(3, 4, "RGBA", "UNSIGNED_BYTE"), nothing: change(0, 0, "RGBA", "UNSIGNED_BYTE"), depths: change(4, 4, "DEPTH_COMPONENT", "UNSIGNED_SHORT"), "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", own) });
  },
  "texParameteri: two mistakes": function (gl) {
    gl.getExtension("EXT_texture_filter_anisotropic");
    return combine(gl, "texParameteri", [gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT], { target: { 0: 1 }, "no cube": { 0: "TEXTURE_CUBE_MAP" }, name: { 1: 1 }, filter: { 1: "TEXTURE_MAG_FILTER" }, anisotropy: { 1: 0x84FE }, value: { 2: 1 }, "value 0": { 2: 0 }, "no texture": unbind(gl, "bindTexture", "TEXTURE_2D", texture(gl)) });
  },
  "getFramebufferAttachmentParameter: two mistakes": function (gl) {
    var frame = framebuffer(gl, texture(gl, 4, 4));
    return combine(gl, "getFramebufferAttachmentParameter", [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE], { target: { 0: 1 }, attachment: { 1: 1 }, "attachment 1": { 1: 0x8CE1 }, "nothing there": { 1: "DEPTH_ATTACHMENT" }, name: { 2: 1 }, "level": { 2: "FRAMEBUFFER_ATTACHMENT_TEXTURE_LEVEL" }, "no framebuffer": unbind(gl, "bindFramebuffer", "FRAMEBUFFER", frame) });
  },
  "bindAttribLocation: two mistakes": function (gl) {
    var gone = gl.createProgram();
    gl.deleteProgram(gone);
    return combine(gl, "bindAttribLocation", [gl.createProgram(), 0, "a"], { "a deleted program": { 0: gone }, "of another context": { 0: newContext().createProgram() }, "far index": { 1: 1000 }, reserved: { 2: "gl_a" } }).concat(combine(gl, "bindAttribLocation", [gl.createProgram(), 1000, "a\u0007"], { "a deleted program": { 0: gone } }));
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
  // Everything around a draw that can be wrong, except for vertices that do not exist, for which Chromium makes
  // something up. What it draws into has a stencil buffer, so its settings count.
  "drawArrays: two mistakes": function (gl) {
    var reading = program(gl, null, "precision mediump float; uniform sampler2D image; uniform samplerCube sides; void main() { gl_FragColor = texture2D(image, vec2(0.5)) + textureCube(sides, vec3(1.0)); }"), it = ready(gl), own = texture(gl, 8, 8), depth = renderbuffer(gl, gl.DEPTH_STENCIL), frame = framebuffer(gl, own);
    sharp(gl);
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, depth);
    gl.bindTexture(gl.TEXTURE_2D, null);
    gl.useProgram(reading);
    gl.uniform1i(gl.getUniformLocation(reading, "sides"), 1);
    var same = gl.getUniformLocation(reading, "sides");
    gl.useProgram(it);
    return combine(gl, "drawArrays", [gl.TRIANGLES, 0, 3], {
      mode: { 0: 99 }, "first -1": { 1: -1 }, "count -1": { 2: -1 }, "count 0": { 2: 0 },
      "two stencil masks": function () { gl.stencilMaskSeparate(gl.FRONT, 1); gl.enable(gl.STENCIL_TEST); return function () { gl.stencilMask(-1); gl.disable(gl.STENCIL_TEST); }; },
      "another size": function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_STENCIL, 4, 4); return function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_STENCIL, 8, 8); }; },
      "another format": function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.STENCIL_INDEX8, 8, 8); return function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_STENCIL, 8, 8); }; },
      "without stencil": function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT16, 8, 8); return function () { gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_STENCIL, 8, 8); }; },
      "no colours": function () { attach(gl, gl.COLOR_ATTACHMENT0, null); return function () { attach(gl, gl.COLOR_ATTACHMENT0, own); }; },
      "two places for depth": function () { attach(gl, gl.DEPTH_ATTACHMENT, depth); return function () { attach(gl, gl.DEPTH_ATTACHMENT, null); }; },
      "two samplers, one unit": function () { gl.useProgram(reading); gl.uniform1i(same, 0); return function () { gl.uniform1i(same, 1); gl.useProgram(it); }; },
      "its own texture": function () { gl.useProgram(reading); gl.bindTexture(gl.TEXTURE_2D, own); return function () { gl.bindTexture(gl.TEXTURE_2D, null); gl.useProgram(it); }; },
      "no buffer": function () { gl.enableVertexAttribArray(3); return function () { gl.disableVertexAttribArray(3); }; },
      "no program": function () { var before = gl.getParameter(gl.CURRENT_PROGRAM); gl.useProgram(null); return function () { gl.useProgram(before); }; }
    }).concat(gl.getParameter(gl.FRAMEBUFFER_BINDING) === frame);
  },
  "uniform4fv: two mistakes": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform vec4 one, many[2]; uniform vec3 other; void main() { gl_FragColor = one + many[0] + many[1] + other.xyzx; }"), stranger = ready(gl), old = gl.getUniformLocation(it, "one");
    gl.linkProgram(it);
    gl.useProgram(it);
    return combine(gl, "uniform4fv", [gl.getUniformLocation(it, "one"), [1, 2, 3, 4]], {
      "no location": { 0: null }, "of another program": { 0: gl.getUniformLocation(stranger, "colour") }, "from before": { 0: old }, "another type": { 0: gl.getUniformLocation(it, "other") }, "an array": { 0: gl.getUniformLocation(it, "many") }, "no numbers": { 1: [] }, "three numbers": { 1: [1, 2, 3] }, "five numbers": { 1: [1, 2, 3, 4, 5] },
      "eight numbers": { 1: [1, 2, 3, 4, 5, 6, 7, 8] }, "an array of floats": { 1: new Float32Array(5) }, "no program": function () { gl.useProgram(null); return function () { gl.useProgram(it); }; }
    });
  },
  "uniform1iv: two mistakes": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform sampler2D one, many[2]; uniform float other; void main() { gl_FragColor = texture2D(one, vec2(other)) + texture2D(many[0], vec2(0.5)) + texture2D(many[1], vec2(0.5)); }"), old = gl.getUniformLocation(it, "one");
    gl.linkProgram(it);
    gl.useProgram(it);
    return combine(gl, "uniform1iv", [gl.getUniformLocation(it, "one"), [1]], {
      "no location": { 0: null }, "from before": { 0: old }, "another type": { 0: gl.getUniformLocation(it, "other") }, "an array": { 0: gl.getUniformLocation(it, "many") }, "no numbers": { 1: [] }, "no unit": { 1: [-1] }, "no second unit": { 1: [1, 999] }, "two units": { 1: [1, 2] },
      "no program": function () { gl.useProgram(null); return function () { gl.useProgram(it); }; }
    });
  },
  "uniformMatrix2fv: two mistakes": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform mat2 one, many[2]; uniform vec4 other; void main() { gl_FragColor = vec4(one[0], many[0][0] + many[1][1]) + other; }"), stranger = ready(gl), old = gl.getUniformLocation(it, "one");
    gl.linkProgram(it);
    gl.useProgram(it);
    return combine(gl, "uniformMatrix2fv", [gl.getUniformLocation(it, "one"), false, [1, 2, 3, 4]], {
      "no location": { 0: null }, "of another program": { 0: gl.getUniformLocation(stranger, "colour") }, "from before": { 0: old }, "another type": { 0: gl.getUniformLocation(it, "other") }, "an array": { 0: gl.getUniformLocation(it, "many") }, transposed: { 1: true }, "no numbers": { 2: [] }, "three numbers": { 2: [1, 2, 3] },
      "eight numbers": { 2: [1, 2, 3, 4, 5, 6, 7, 8] }, "no program": function () { gl.useProgram(null); return function () { gl.useProgram(it); }; }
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
