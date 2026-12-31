// Textures (M3-6).

Object.assign(cases, {
  // While it draws, the layer puts a black texture where one is not complete. Nothing may be left of that.
  "drawElements: a texture that is not complete, and others that are": function (gl) {
    var it = program(gl, null, "precision mediump float; uniform sampler2D first, second; uniform samplerCube sides; void main() { gl_FragColor = vec4(texture2D(first, vec2(0.5)).r, texture2D(second, vec2(0.5)).g, textureCube(sides, vec3(1.0, 0.0, 0.0)).b, 1.0); }");
    var white = function (count) { var list = new Uint8Array(count * 4); for (var i = 0; i < list.length; i++) list[i] = 255; return list; }, result = [];
    gl.useProgram(it);
    ["first", "second", "sides"].forEach(function (name, i) { gl.uniform1i(gl.getUniformLocation(it, name), i + 1); });
    triangle(gl, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    var draw = function (label) { gl.clear(gl.COLOR_BUFFER_BIT); gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0); result.push(label + " " + pixel(gl, 3, 3).join() + " " + error(gl)); };
    draw("no textures");

    // Three texels wide, repeated: complete in OpenGL ES 3.0, and not in WebGL 1.
    gl.activeTexture(gl.TEXTURE1);
    var own = texture(gl, 3, 1, gl.RGBA, gl.UNSIGNED_BYTE, white(3));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
    gl.activeTexture(gl.TEXTURE2);
    var other = texture(gl, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, white(1));
    gl.activeTexture(gl.TEXTURE3);
    cube(gl, 1);
    gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, white(1));
    gl.activeTexture(gl.TEXTURE0);
    var free = texture(gl, 1, 1);
    draw("repeated");

    // The active unit is still the first one, for the page and for the driver.
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([51, 102, 153, 255]));
    draw("another texture has changed");
    gl.activeTexture(gl.TEXTURE1);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    draw("complete now");
    result.push(gl.getParameter(gl.TEXTURE_BINDING_2D) === own, gl.getParameter(gl.TEXTURE_BINDING_CUBE_MAP));
    gl.bindTexture(gl.TEXTURE_2D, free);
    draw("the other one");
    gl.activeTexture(gl.TEXTURE2);
    gl.bindTexture(gl.TEXTURE_2D, null);
    draw("one less");
    return result.concat(other !== own);
  },
  "activeTexture: chooses a unit": function (gl) {
    var first = texture(gl), second;
    gl.activeTexture(gl.TEXTURE0 + 7);
    second = texture(gl);
    var result = [gl.getParameter(gl.ACTIVE_TEXTURE), gl.getParameter(gl.TEXTURE_BINDING_2D) === second];
    gl.activeTexture(gl.TEXTURE0);
    return result.concat(gl.getParameter(gl.TEXTURE_BINDING_2D) === first, error(gl), each(gl, "activeTexture", { zero: [0], before: [gl.TEXTURE0 - 1], after: [gl.TEXTURE0 + gl.getParameter(gl.MAX_COMBINED_TEXTURE_IMAGE_UNITS)] }), gl.getParameter(gl.ACTIVE_TEXTURE));
  },
  "bindTexture: one target for life": function (gl) {
    var flat = texture(gl), sides = cube(gl, 1);
    return [error(gl)].concat(each(gl, "bindTexture", { "flat as cube": [gl.TEXTURE_CUBE_MAP, flat], "cube as flat": [gl.TEXTURE_2D, sides], "a wrong target": [gl.TEXTURE_CUBE_MAP_POSITIVE_X, gl.createTexture()], "a wrong target for one that has another": [0, flat], none: [gl.TEXTURE_2D, null] }),
      gl.getParameter(gl.TEXTURE_BINDING_2D), gl.getParameter(gl.TEXTURE_BINDING_CUBE_MAP) === sides);
  },
  "texParameter: every value": function (gl) {
    texture(gl);
    var result = [];
    [["TEXTURE_MIN_FILTER", ["NEAREST", "LINEAR", "NEAREST_MIPMAP_NEAREST", "LINEAR_MIPMAP_NEAREST", "NEAREST_MIPMAP_LINEAR", "LINEAR_MIPMAP_LINEAR"]], ["TEXTURE_MAG_FILTER", ["NEAREST", "LINEAR"]],
      ["TEXTURE_WRAP_S", ["CLAMP_TO_EDGE", "MIRRORED_REPEAT", "REPEAT"]], ["TEXTURE_WRAP_T", ["CLAMP_TO_EDGE", "MIRRORED_REPEAT", "REPEAT"]]].forEach(function (it) {
      result.push(gl.getTexParameter(gl.TEXTURE_2D, gl[it[0]]) === { TEXTURE_MIN_FILTER: gl.NEAREST_MIPMAP_LINEAR, TEXTURE_MAG_FILTER: gl.LINEAR, TEXTURE_WRAP_S: gl.REPEAT, TEXTURE_WRAP_T: gl.REPEAT }[it[0]]);
      it[1].forEach(function (value, index) { gl[index % 2 ? "texParameterf" : "texParameteri"](gl.TEXTURE_2D, gl[it[0]], gl[value]); result.push(gl.getTexParameter(gl.TEXTURE_2D, gl[it[0]]) === gl[value]); });
    });
    return result.concat(error(gl));
  },
  "texParameter: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D, F = gl.TEXTURE_MIN_FILTER, list = { target: [0, F, gl.LINEAR], "no texture": [T, F, gl.LINEAR], "no texture and name": [T, 0, 0] }, asked = { target: [0, F], "no texture": [T, F], "no texture and name": [T, 0] };
    var result = [].concat(each(gl, "texParameteri", list), each(gl, "texParameterf", list), each(gl, "getTexParameter", asked));
    texture(gl);
    list = { name: [T, 0, gl.LINEAR], value: [T, F, gl.REPEAT], side: [gl.TEXTURE_CUBE_MAP_POSITIVE_X, F, gl.LINEAR], "smaller versions for large ones": [T, gl.TEXTURE_MAG_FILTER, gl.LINEAR_MIPMAP_LINEAR], wrap: [T, gl.TEXTURE_WRAP_S, gl.LINEAR], "of an extension": [T, 0x84FE, 1], "OpenGL ES 3": [T, 0x813D, 1] };
    return result.concat(each(gl, "texParameteri", list), each(gl, "texParameterf", list), each(gl, "texParameterf", { none: [T, F, NaN], "a filter and a bit": [T, F, 9728.6] }), gl.getTexParameter(T, F), each(gl, "texParameterf", { "a filter less a bit": [T, F, 9727.6], "exactly between": [T, F, 9728.5] }), gl.getTexParameter(T, F), each(gl, "texParameterf", { "a wrap mode and a bit": [T, gl.TEXTURE_WRAP_S, 33071.4] }), each(gl, "getTexParameter", { name: [T, 0], "of an extension": [T, 0x84FE], "OpenGL ES 3": [T, 0x813D] }));
  },

  // ---- images --------------------------------------------------------------------------------------------

  // Which formats a framebuffer can draw into, and what a shader sees of each.
  "texImage2D: every format": function (gl) {
    painter(gl);
    var bytes = new Uint8Array([51, 102, 153, 204, 0, 0, 0, 0]);
    return [["ALPHA", "UNSIGNED_BYTE", bytes], ["LUMINANCE", "UNSIGNED_BYTE", bytes], ["LUMINANCE_ALPHA", "UNSIGNED_BYTE", bytes], ["RGB", "UNSIGNED_BYTE", bytes], ["RGBA", "UNSIGNED_BYTE", bytes],
      ["RGB", "UNSIGNED_SHORT_5_6_5", new Uint16Array([0xF81F])], ["RGBA", "UNSIGNED_SHORT_4_4_4_4", new Uint16Array([0x369C])], ["RGBA", "UNSIGNED_SHORT_5_5_5_1", new Uint16Array([0xF83F])]].map(function (it) {
      var own = texture(gl, 1, 1, gl[it[0]], gl[it[1]], it[2]);
      sharp(gl);
      var seen = drawn(gl);
      framebuffer(gl, own);
      var state = status(gl);
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      return it[0] + " " + it[1] + " " + seen + " " + state;
    });
  },
  "texImage2D: without pixels everything is zero": function (gl) {
    // Something else was in that memory before.
    var junk = new Uint8Array(64 * 64 * 4);
    for (var i = 0; i < junk.length; i++) junk[i] = 255;
    for (i = 0; i < 10; i++) gl.deleteTexture(texture(gl, 64, 64, gl.RGBA, gl.UNSIGNED_BYTE, junk));
    return [["RGBA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"], ["RGBA", "UNSIGNED_SHORT_5_5_5_1"]].map(function (it) {
      framebuffer(gl, texture(gl, 64, 64, gl[it[0]], gl[it[1]]));
      return [[0, 0], [63, 63], [17, 40]].map(function (at) { return pixel(gl, at[0], at[1]).join(); }).join(" ") + " " + error(gl);
    });
  },
  "texImage2D: a new image takes the place of the old one": function (gl) {
    painter(gl);
    var own = texture(gl, 2, 2, gl.LUMINANCE, gl.UNSIGNED_BYTE, new Uint8Array([51, 51, 0, 0, 51, 51]));
    sharp(gl);
    var result = [drawn(gl)];
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([102, 153, 204, 255]));
    result.push(drawn(gl));
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    result.push(drawn(gl));
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    return result.concat(drawn(gl), gl.isTexture(own));
  },
  "texImage2D: rows with gaps, and the last row first": function (gl) {
    var data = new Uint8Array(40), result = [];
    for (var i = 0; i < data.length; i++) data[i] = i + 1;
    framebuffer(gl, texture(gl, 3, 2, gl.RGB));
    [1, 2, 4, 8].forEach(function (alignment) {
      [false, true].forEach(function (isFlipped) {
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, alignment);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, isFlipped);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB, 3, 2, 0, gl.RGB, gl.UNSIGNED_BYTE, data);
        result.push(alignment + " " + isFlipped + " " + pixels(gl, 3, 2) + " " + error(gl));
        // Behind the last row there is no gap.
        var length = Math.ceil(9 / alignment) * alignment + 9;
        [length, length - 1].forEach(function (size) { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB, 3, 2, 0, gl.RGB, gl.UNSIGNED_BYTE, data.subarray(0, size)); result.push(error(gl)); });
      });
    });
    return result;
  },
  "texImage2D: colours that are multiplied with alpha": function (gl) {
    painter(gl);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    var result = [["RGBA", "UNSIGNED_BYTE", new Uint8Array([255, 128, 3, 128])], ["RGBA", "UNSIGNED_BYTE", new Uint8Array([255, 128, 3, 0])], ["RGB", "UNSIGNED_BYTE", new Uint8Array([255, 128, 3])], ["LUMINANCE_ALPHA", "UNSIGNED_BYTE", new Uint8Array([200, 100])],
      ["ALPHA", "UNSIGNED_BYTE", new Uint8Array([100])], ["LUMINANCE", "UNSIGNED_BYTE", new Uint8Array([100])], ["RGBA", "UNSIGNED_SHORT_4_4_4_4", new Uint16Array([0xF857])], ["RGBA", "UNSIGNED_SHORT_5_5_5_1", new Uint16Array([0xFFFE])],
      ["RGBA", "UNSIGNED_SHORT_5_5_5_1", new Uint16Array([0xFFFF])], ["RGB", "UNSIGNED_SHORT_5_6_5", new Uint16Array([0xFFFF])]].map(function (it) {
      texture(gl, 1, 1, gl[it[0]], gl[it[1]], it[2]);
      sharp(gl);
      return it[0] + " " + drawn(gl);
    });
    // Both at once, and only a part of the image.
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    framebuffer(gl, texture(gl, 1, 3));
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 1, 1, 2, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([100, 100, 100, 51, 200, 200, 200, 102]));
    return result.concat(pixels(gl, 1, 3), error(gl));
  },
  "texImage2D: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D, A = gl.RGBA, B = gl.UNSIGNED_BYTE, large = gl.getParameter(gl.MAX_TEXTURE_SIZE);
    var result = each(gl, "texImage2D", { "no texture": [T, 0, A, 1, 1, 0, A, B, null], "no texture and target": [0, 0, A, 1, 1, 0, A, B, null], "no texture and level": [T, -1, A, 1, 1, 0, A, B, null] });
    texture(gl);
    return result.concat(each(gl, "texImage2D", {
      target: [gl.TEXTURE_CUBE_MAP, 0, A, 1, 1, 0, A, B, null], "a side without a cube": [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, A, 1, 1, 0, A, B, null], "level below": [T, -1, A, 1, 1, 0, A, B, null], "level above": [T, 40, A, 1, 1, 0, A, B, null],
      "internal format": [T, 0, 1, 1, 1, 0, A, B, null], "sized format": [T, 0, 0x8058, 1, 1, 0, A, B, null], format: [T, 0, A, 1, 1, 0, 1, B, null], type: [T, 0, A, 1, 1, 0, A, 1, null], "two formats": [T, 0, gl.RGB, 1, 1, 0, A, B, null],
      "RGBA as 565": [T, 0, A, 1, 1, 0, A, gl.UNSIGNED_SHORT_5_6_5, null], "RGB as 4444": [T, 0, gl.RGB, 1, 1, 0, gl.RGB, gl.UNSIGNED_SHORT_4_4_4_4, null], "a type of an extension": [T, 0, A, 1, 1, 0, A, gl.FLOAT, null],
      "a format of an extension": [T, 0, gl.DEPTH_COMPONENT, 1, 1, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT, null], width: [T, 0, A, -1, 1, 0, A, B, null], height: [T, 0, A, 1, -1, 0, A, B, null], "too large": [T, 0, A, large + 1, 1, 0, A, B, null],
      "too large for the level": [T, 1, A, large, 1, 0, A, B, null], border: [T, 0, A, 1, 1, 1, A, B, null], "no power of two on level 1": [T, 1, A, 3, 1, 0, A, B, null], "nothing on level 1": [T, 1, A, 0, 0, 0, A, B, null], "no power of two": [T, 0, A, 3, 5, 0, A, B, null], nothing: [T, 0, A, 0, 0, 0, A, B, null],
      "shorts for bytes": [T, 0, A, 1, 1, 0, A, B, new Uint16Array(4)], "bytes for shorts": [T, 0, A, 1, 1, 0, A, gl.UNSIGNED_SHORT_4_4_4_4, new Uint8Array(4)], "with a sign": [T, 0, A, 1, 1, 0, A, B, new Int8Array(4)], clamped: [T, 0, A, 1, 1, 0, A, B, new Uint8ClampedArray(4)],
      "a DataView": [T, 0, A, 1, 1, 0, A, B, new DataView(new ArrayBuffer(4))], "too few": [T, 0, A, 1, 1, 0, A, B, new Uint8Array(3)], "more than enough": [T, 0, A, 1, 1, 0, A, B, new Uint8Array(30)], "nothing with nothing": [T, 0, A, 0, 9, 0, A, B, new Uint8Array(0)]
    }));
  },
  "texImage2D: what is wrong comes in this order": function (gl) {
    var T = gl.TEXTURE_2D, A = gl.RGBA, B = gl.UNSIGNED_BYTE, few = new Uint8Array(1), shorts = new Uint16Array(9), X = gl.TEXTURE_CUBE_MAP_POSITIVE_X;
    texture(gl);
    cube(gl, 1);
    return each(gl, "texImage2D", {
      "target, level": [0, -1, A, 1, 1, 0, A, B, null], "level, internal": [T, -1, 1, 1, 1, 0, A, B, null], "level, type": [T, -1, A, 1, 1, 0, A, 1, null], "internal, format": [T, 0, 1, 1, 1, 0, 1, B, null], "format, width": [T, 0, A, -1, 1, 0, 1, B, null], "type, width": [T, 0, A, -1, 1, 0, A, 1, null],
      "two formats, width": [T, 0, A, -1, 1, 0, gl.RGB, B, null], "two formats, border": [T, 0, A, 1, 1, 1, gl.RGB, B, null], "border, pixels": [T, 0, A, 1, 1, 1, A, B, few], "width, pixels": [T, 0, A, -1, 1, 0, A, B, shorts], "level 1, pixels": [T, 1, A, 3, 1, 0, A, B, shorts],
      "level 1, two formats": [T, 1, A, 3, 1, 0, gl.RGB, B, null], "two formats, pixels": [T, 0, A, 1, 1, 0, gl.RGB, B, shorts], "not square, pixels": [X, 0, A, 1, 2, 0, A, B, shorts], "not square, border": [X, 0, A, 1, 2, 1, A, B, null], "level 1, RGB as 4444": [T, 1, gl.RGB, 3, 3, 0, gl.RGB, gl.UNSIGNED_SHORT_4_4_4_4, null]
    });
  },
  "texImage2D: pixels have to be a view": function (gl) {
    texture(gl);
    var use = function (value) { return thrown(function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, value); }); };
    return [use(new ArrayBuffer(4)), use([1, 2, 3, 4]), use("1234"), use(undefined), use(null), thrown(function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1); }), thrown(function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE); }), error(gl)];
  },
  "texImage2D: the sides of a cube": function (gl) {
    var X = gl.TEXTURE_CUBE_MAP_POSITIVE_X, A = gl.RGBA, B = gl.UNSIGNED_BYTE, large = gl.getParameter(gl.MAX_CUBE_MAP_TEXTURE_SIZE);
    gl.bindTexture(gl.TEXTURE_CUBE_MAP, gl.createTexture());
    return each(gl, "texImage2D", { good: [X, 0, A, 2, 2, 0, A, B, null], last: [X + 5, 0, A, 2, 2, 0, A, B, null], next: [X + 6, 0, A, 2, 2, 0, A, B, null], "not square": [X, 0, A, 2, 1, 0, A, B, null], "too large": [X, 0, A, large + 1, large + 1, 0, A, B, null] });
  },
  "texSubImage2D: replaces a part": function (gl) {
    var ones = new Uint8Array(100);
    for (var i = 0; i < ones.length; i++) ones[i] = 50 + i;
    framebuffer(gl, texture(gl, 4, 3));
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 1, 1, 2, 2, gl.RGBA, gl.UNSIGNED_BYTE, ones);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 4, 3, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, ones);
    var result = [pixels(gl, 4, 3), error(gl)];
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 4, 3, gl.RGBA, gl.UNSIGNED_BYTE, ones);
    return result.concat(pixels(gl, 4, 3), error(gl));
  },
  "texSubImage2D: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D, A = gl.RGBA, B = gl.UNSIGNED_BYTE, d = new Uint8Array(64), S = gl.UNSIGNED_SHORT_4_4_4_4;
    var result = each(gl, "texSubImage2D", { "no texture": [T, 0, 0, 0, 1, 1, A, B, d] });
    texture(gl);
    result = result.concat(each(gl, "texSubImage2D", { "no image": [T, 0, 0, 0, 1, 1, A, B, d], "no image, nothing": [T, 0, 0, 0, 0, 0, A, B, d] }));
    texture(gl, 4, 4);
    return result.concat(each(gl, "texSubImage2D", {
      good: [T, 0, 0, 0, 4, 4, A, B, d], target: [0, 0, 0, 0, 1, 1, A, B, d], "level below": [T, -1, 0, 0, 1, 1, A, B, d], "no such level": [T, 1, 0, 0, 1, 1, A, B, d], format: [T, 0, 0, 0, 1, 1, 1, B, d], type: [T, 0, 0, 0, 1, 1, A, 1, d], "another format": [T, 0, 0, 0, 4, 4, gl.RGB, B, d],
      "another type": [T, 0, 0, 0, 4, 4, A, S, new Uint16Array(16)], "no pixels": [T, 0, 0, 0, 1, 1, A, B, null], x: [T, 0, -1, 0, 1, 1, A, B, d], y: [T, 0, 0, -1, 1, 1, A, B, d], width: [T, 0, 0, 0, -1, 1, A, B, d], "outside": [T, 0, 4, 0, 1, 1, A, B, d], "nothing outside": [T, 0, 5, 0, 0, 1, A, B, d], "nothing at the end": [T, 0, 4, 0, 0, 1, A, B, d],
      "beyond all numbers": [T, 0, 2147483647, 0, 1, 1, A, B, d], "too few": [T, 0, 0, 0, 4, 4, A, B, new Uint8Array(63)], "a wrong array": [T, 0, 0, 0, 1, 1, A, B, new Uint16Array(9)]
    }));
  },
  "texSubImage2D: what is wrong comes in this order": function (gl) {
    var T = gl.TEXTURE_2D, A = gl.RGBA, B = gl.UNSIGNED_BYTE, d = new Uint8Array(64), few = new Uint8Array(1), S = gl.UNSIGNED_SHORT_4_4_4_4;
    texture(gl, 4, 4);
    return each(gl, "texSubImage2D", {
      "no pixels, format": [T, 0, 0, 0, 1, 1, gl.RGB, B, null], "no pixels, outside": [T, 0, 9, 0, 1, 1, A, B, null], "no pixels, RGB as 4444": [T, 0, 0, 0, 1, 1, gl.RGB, S, null], "too few, outside": [T, 0, 9, 0, 4, 4, A, B, few], "format, outside": [T, 0, 9, 0, 1, 1, gl.RGB, B, d], "format, x": [T, 0, -9, 0, 1, 1, gl.RGB, B, d],
      "format, width": [T, 0, 0, 0, -1, 1, gl.RGB, B, d], "type, width": [T, 0, 0, 0, -1, 1, A, 1, d], "x, too few": [T, 0, -1, 0, 4, 4, A, B, few], "no such level, outside": [T, 1, 9, 9, 1, 1, A, B, d], "huge, too few": [T, 0, 0, 0, 1 << 20, 1, A, B, few]
    });
  },

  // ---- copies ----------------------------------------------------------------------------------------------

  "copyTexImage2D: what lies outside is zero": function (gl) {
    gl.clearColor(0.2, 0.4, 0.6, 0.8);
    gl.clear(gl.COLOR_BUFFER_BIT);
    painter(gl);
    return ["RGBA", "RGB", "LUMINANCE", "LUMINANCE_ALPHA", "ALPHA"].map(function (format) {
      gl.clearColor(0.2, 0.4, 0.6, 0.8);
      gl.clear(gl.COLOR_BUFFER_BIT);
      texture(gl);
      sharp(gl);
      gl.copyTexImage2D(gl.TEXTURE_2D, 0, gl[format], -1, 6, 4, 4, 0);
      var code = error(gl);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return format + " " + code + " " + [[0, 0], [2, 2], [2, 6], [7, 0]].map(function (at) { return pixel(gl, at[0], at[1]).join(); }).join(" ");
    });
  },
  "copyTexSubImage2D: what lies outside stays": function (gl) {
    var ones = new Uint8Array(64);
    for (var i = 0; i < ones.length; i++) ones[i] = 255;
    gl.clearColor(0.2, 0.4, 0.6, 0.8);
    gl.clear(gl.COLOR_BUFFER_BIT);
    painter(gl);
    return [["RGBA", 4], ["RGB", 3], ["LUMINANCE", 1], ["LUMINANCE_ALPHA", 2], ["ALPHA", 1]].map(function (format) {
      gl.clearColor(0.2, 0.4, 0.6, 0.8);
      gl.clear(gl.COLOR_BUFFER_BIT);
      texture(gl, 4, 4, gl[format[0]], gl.UNSIGNED_BYTE, ones);
      sharp(gl);
      gl.copyTexSubImage2D(gl.TEXTURE_2D, 0, 1, 1, 7, 0, 2, 2);
      var code = error(gl);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return format[0] + " " + code + " " + [[0, 0], [2, 2], [4, 2], [2, 4], [2, 6]].map(function (at) { return pixel(gl, at[0], at[1]).join(); }).join(" ");
    });
  },
  "copyTexImage2D: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D, A = gl.RGBA, X = gl.TEXTURE_CUBE_MAP_POSITIVE_X;
    var result = each(gl, "copyTexImage2D", { "no texture": [T, 0, A, 0, 0, 1, 1, 0] });
    texture(gl);
    cube(gl, 1);
    result = result.concat(each(gl, "copyTexImage2D", { good: [T, 0, A, 0, 0, 1, 1, 0], target: [0, 0, A, 0, 0, 1, 1, 0], level: [T, -1, A, 0, 0, 1, 1, 0], format: [T, 0, 0, 0, 0, 1, 1, 0], "sized format": [T, 0, gl.RGBA4, 0, 0, 1, 1, 0], "format and level": [T, -1, 0, 0, 0, 1, 1, 0],
      width: [T, 0, A, 0, 0, -1, 1, 0], "too large": [T, 0, A, 0, 0, 1 << 20, 1, 0], border: [T, 0, A, 0, 0, 1, 1, 1], "no power of two on level 1": [T, 1, A, 0, 0, 3, 1, 0], "beyond all numbers": [T, 0, A, 2147483647, 0, 1, 1, 0], nothing: [T, 0, A, 0, 0, 0, 0, 0], "not square": [X, 0, A, 0, 0, 1, 2, 0] }));
    framebuffer(gl);
    result = result.concat("not complete", each(gl, "copyTexImage2D", { good: [T, 0, A, 0, 0, 1, 1, 0], format: [T, 0, 0, 0, 0, 1, 1, 0], width: [T, 0, A, 0, 0, -1, 1, 0], "not square": [X, 0, A, 0, 0, 1, 2, 0] }));
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    result = result.concat("no colours", each(gl, "copyTexImage2D", { good: [T, 0, A, 0, 0, 1, 1, 0], "not square": [X, 0, A, 0, 0, 1, 2, 0] }));
    attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl.RGB565));
    return result.concat("no alpha", each(gl, "copyTexImage2D", { RGBA: [T, 0, A, 0, 0, 1, 1, 0], RGB: [T, 0, gl.RGB, 0, 0, 1, 1, 0], ALPHA: [T, 0, gl.ALPHA, 0, 0, 1, 1, 0], LUMINANCE: [T, 0, gl.LUMINANCE, 0, 0, 1, 1, 0], LUMINANCE_ALPHA: [T, 0, gl.LUMINANCE_ALPHA, 0, 0, 1, 1, 0] }));
  },
  "copyTexSubImage2D: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D;
    var result = each(gl, "copyTexSubImage2D", { "no texture": [T, 0, 0, 0, 0, 0, 1, 1] });
    texture(gl);
    result = result.concat(each(gl, "copyTexSubImage2D", { "no image": [T, 0, 0, 0, 0, 0, 1, 1] }));
    texture(gl, 4, 4);
    result = result.concat(each(gl, "copyTexSubImage2D", { good: [T, 0, 0, 0, 0, 0, 4, 4], target: [0, 0, 0, 0, 0, 0, 1, 1], level: [T, -1, 0, 0, 0, 0, 1, 1], "no such level": [T, 1, 0, 0, 0, 0, 1, 1], x: [T, 0, -1, 0, 0, 0, 1, 1], width: [T, 0, 0, 0, 0, 0, -1, 1], outside: [T, 0, 4, 0, 0, 0, 1, 1],
      "beyond all numbers": [T, 0, 0, 0, 2147483647, 0, 1, 1], "far below": [T, 0, 0, 0, -2147483648, 0, 1, 1], nothing: [T, 0, 4, 4, 0, 0, 0, 0] }));
    framebuffer(gl);
    result = result.concat("not complete", each(gl, "copyTexSubImage2D", { good: [T, 0, 0, 0, 0, 0, 1, 1], outside: [T, 0, 9, 0, 0, 0, 1, 1], x: [T, 0, -1, 0, 0, 0, 1, 1] }));
    attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl.RGB565));
    return result.concat("no alpha", each(gl, "copyTexSubImage2D", { good: [T, 0, 0, 0, 0, 0, 1, 1], outside: [T, 0, 9, 0, 0, 0, 1, 1] }));
  },
  // The framebuffer must not have the very image that it is copied into. Another level or another side is fine.
  "copyTexSubImage2D: into the image that is copied": function (gl) {
    var own = texture(gl, 4, 4), result = [];
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 2, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    framebuffer(gl, own);
    result = result.concat(each(gl, "copyTexSubImage2D", { same: [gl.TEXTURE_2D, 0, 0, 0, 0, 0, 1, 1], "same, outside": [gl.TEXTURE_2D, 0, 9, 0, 0, 0, 1, 1], "another level": [gl.TEXTURE_2D, 1, 0, 0, 0, 0, 1, 1] }), each(gl, "copyTexImage2D", { same: [gl.TEXTURE_2D, 0, gl.RGBA, 0, 0, 4, 4, 0], "another level": [gl.TEXTURE_2D, 1, gl.RGBA, 0, 0, 2, 2, 0] }));
    var sides = cube(gl, 4);
    framebuffer(gl);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_NEGATIVE_Y, sides, 0);
    return result.concat(each(gl, "copyTexSubImage2D", { "same side": [gl.TEXTURE_CUBE_MAP_NEGATIVE_Y, 0, 0, 0, 0, 0, 1, 1], "another side": [gl.TEXTURE_CUBE_MAP_POSITIVE_Y, 0, 0, 0, 0, 0, 1, 1] }));
  },

  "texImage2D: and all like it change nothing when they are refused": function (gl) {
    var whole = new Uint8Array(64), some = new Uint8Array(16);
    for (var i = 0; i < 16; i++) whole.set([10, 20, 30, 40], i * 4);
    var plain = framebuffer(gl, texture(gl, 4, 4, gl.RGB));
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var it = texture(gl, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, whole), reader = framebuffer(gl, it), T = gl.TEXTURE_2D, R = gl.RGBA, B = gl.UNSIGNED_BYTE;
    var see = function () { gl.bindFramebuffer(gl.FRAMEBUFFER, reader); var all = status(gl) + " " + pixels(gl, 4, 4); gl.bindFramebuffer(gl.FRAMEBUFFER, plain); return all; };
    var before = see(), ask = function (name, list) {
      return Object.keys(list).map(function (label) { gl[name].apply(gl, list[label]); return name + ", " + label + ": " + error(gl) + (see() === before ? "" : " " + see()); });
    };
    // The framebuffer to copy from has no alpha, and the texture has.
    return [before.slice(0, 24)].concat(ask("texImage2D", { "few bytes": [T, 0, R, 4, 4, 0, R, B, some], "a border": [T, 0, R, 2, 2, 1, R, B, some], "another internal format": [T, 0, gl.RGB, 2, 2, 0, R, B, some], "another array": [T, 0, R, 2, 2, 0, R, B, new Uint16Array(8)], "too wide": [T, 0, R, 1 << 20, 2, 0, R, B, null] }),
      ask("texSubImage2D", { "few bytes": [T, 0, 0, 0, 4, 4, R, B, some], "another format": [T, 0, 0, 0, 2, 2, gl.RGB, B, some], "beyond the edge": [T, 0, 3, 3, 2, 2, R, B, some], "another type": [T, 0, 0, 0, 2, 2, R, gl.UNSIGNED_SHORT_4_4_4_4, new Uint16Array(4)] }),
      ask("copyTexImage2D", { "no alpha": [T, 0, R, 0, 0, 2, 2, 0], "a border": [T, 0, gl.RGB, 0, 0, 2, 2, 1] }), ask("copyTexSubImage2D", { "no alpha": [T, 0, 0, 0, 0, 0, 2, 2], "beyond the edge": [T, 0, 3, 3, 0, 0, 2, 2] }));
  },

  // ---- smaller versions --------------------------------------------------------------------------------------

  "generateMipmap: what is wrong": function (gl) {
    var T = gl.TEXTURE_2D, ask = function () { gl.generateMipmap(T); return error(gl); };
    var result = each(gl, "generateMipmap", { "no texture": [T], target: [0], side: [gl.TEXTURE_CUBE_MAP_POSITIVE_X], "no cube": [gl.TEXTURE_CUBE_MAP] });
    texture(gl);
    result.push("no image", ask());
    [[0, 0], [1, 1], [4, 2], [3, 4], [4, 5]].forEach(function (size) { texture(gl, size[0], size[1]); result.push(size.join("x"), ask()); });
    ["ALPHA", "LUMINANCE", "LUMINANCE_ALPHA", "RGB"].forEach(function (format) { texture(gl, 4, 4, gl[format]); result.push(format, ask()); });
    [["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"], ["RGBA", "UNSIGNED_SHORT_5_5_5_1"]].forEach(function (it) { texture(gl, 4, 4, gl[it[0]], gl[it[1]]); result.push(it[1], ask()); });
    [0, 5, 6].forEach(function (count) { cube(gl, 4, count); gl.generateMipmap(gl.TEXTURE_CUBE_MAP); result.push(count + " sides", error(gl)); });
    return result;
  },
  "generateMipmap: makes the smaller versions": function (gl) {
    painter(gl);
    var data = new Uint8Array(16 * 16 * 4), result = [];
    for (var i = 0; i < data.length; i++) data[i] = 153;
    texture(gl, 16, 16, gl.RGBA, gl.UNSIGNED_BYTE, data);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
    result.push(drawn(gl));
    gl.generateMipmap(gl.TEXTURE_2D);
    result.push(drawn(gl));
    // The page can then put something else on one of the levels.
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 8, 8, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(256));
    result.push(drawn(gl));
    gl.texSubImage2D(gl.TEXTURE_2D, 4, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    result.push(error(gl));
    // One texel is the smallest, and nothing comes after it.
    gl.texSubImage2D(gl.TEXTURE_2D, 5, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    return result.concat(error(gl));
  },
  // Mesa needs help with this one.
  "generateMipmap: what is drawn into the texture later is not lost": function (gl) {
    var result = [], sides = gl.TEXTURE_CUBE_MAP_POSITIVE_X, flat = texture(gl, 8, 8), round = cube(gl, 8);
    [[gl.TEXTURE_2D, gl.TEXTURE_2D, flat], [gl.TEXTURE_CUBE_MAP, sides + 3, round]].forEach(function (it) {
      var frame = framebuffer(gl);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it[1], it[2], 0);
      [[1, 0, 0], [0, 1, 0]].forEach(function (colour) {
        gl.generateMipmap(it[0]);
        gl.clearColor(colour[0], colour[1], colour[2], 1);
        gl.clear(gl.COLOR_BUFFER_BIT);
        result.push(pixel(gl, 1, 1).join());
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
        result.push(pixel(gl, 1, 1).join() + " " + error(gl));
      });
    });
    return result;
  },
  // Without all it needs, a texture is black (OpenGL ES 2.0, 3.8.2). Drivers for later versions have other rules.
  "drawArrays: a texture that is not complete is black": function (gl) {
    painter(gl);
    var white = new Uint8Array(400), result = [];
    for (var i = 0; i < white.length; i++) white[i] = 255;
    var see = function (label) { result.push(label + " " + drawn(gl)); };
    var set = function (name, value) { gl.texParameteri(gl.TEXTURE_2D, gl[name], gl[value]); };
    see("no texture");
    texture(gl);
    see("no image");
    texture(gl, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, white);
    see("smaller versions are missing");
    set("TEXTURE_MIN_FILTER", "LINEAR");
    see("none are needed");
    texture(gl, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, white);
    see("one texel has none");
    texture(gl, 3, 5, gl.RGBA, gl.UNSIGNED_BYTE, white);
    set("TEXTURE_MIN_FILTER", "LINEAR");
    see("no power of two, repeated");
    set("TEXTURE_WRAP_S", "CLAMP_TO_EDGE");
    see("repeated in one direction");
    set("TEXTURE_WRAP_T", "MIRRORED_REPEAT");
    see("mirrored in one direction");
    set("TEXTURE_WRAP_T", "CLAMP_TO_EDGE");
    see("not repeated");
    set("TEXTURE_MIN_FILTER", "NEAREST_MIPMAP_NEAREST");
    see("with smaller versions");
    texture(gl, 2, 2, gl.RGBA, gl.UNSIGNED_BYTE, white);
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGB, 1, 1, 0, gl.RGB, gl.UNSIGNED_BYTE, white);
    see("levels with two formats");
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_SHORT_4_4_4_4, new Uint16Array([65535]));
    see("levels with two types");
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, white);
    see("levels that fit");
    gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 2, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, white);
    see("a level of a wrong size");
    return result;
  },
  "drawArrays: a cube map that is not complete is black": function (gl) {
    painter(gl, true);
    var white = new Uint8Array(400), result = [];
    for (var i = 0; i < white.length; i++) white[i] = 255;
    var see = function (label) { result.push(label + " " + drawn(gl)); };
    see("no texture");
    cube(gl, 4, 5, white);
    sharp(gl, gl.TEXTURE_CUBE_MAP);
    see("five sides");
    cube(gl, 4, 6, white);
    see("smaller versions are missing");
    gl.generateMipmap(gl.TEXTURE_CUBE_MAP);
    see("not any more");
    gl.texImage2D(gl.TEXTURE_CUBE_MAP_NEGATIVE_Z, 0, gl.RGB, 4, 4, 0, gl.RGB, gl.UNSIGNED_BYTE, white);
    see("a side with another format");
    cube(gl, 3, 6, white);
    gl.texParameteri(gl.TEXTURE_CUBE_MAP, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    see("no power of two, repeated");
    sharp(gl, gl.TEXTURE_CUBE_MAP);
    see("not repeated");
    return result;
  },
  "drawArrays: eight textures at once": function (gl) {
    var count = 8, names = [], i;
    for (i = 0; i < count; i++) names.push("texture2D(images[" + i + "], vec2(0.5))");
    var it = program(gl, null, "precision mediump float; uniform sampler2D images[" + count + "]; void main() { gl_FragColor = " + names.join(" + ") + "; }");
    gl.useProgram(it);
    triangle(gl, 0);
    var units = [];
    for (i = 0; i < count; i++) {
      gl.activeTexture(gl.TEXTURE0 + i);
      texture(gl, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([i, 1, i === 3 ? 100 : 0, 10]));
      units.push(count - 1 - i);
    }
    gl.uniform1iv(gl.getUniformLocation(it, "images"), units);
    return [drawn(gl), show(gl.getParameter(gl.ACTIVE_TEXTURE)), gl.getUniform(it, gl.getUniformLocation(it, "images[2]"))];
  },

  // ---- compressed ------------------------------------------------------------------------------------------

  "compressedTexImage2D: no format without an extension": function (gl) {
    texture(gl, 4, 4);
    var data = new Uint8Array(8);
    return [show(gl.getParameter(gl.COMPRESSED_TEXTURE_FORMATS))].concat(each(gl, "compressedTexImage2D", { format: [gl.TEXTURE_2D, 0, 0x83F0, 4, 4, 0, data], target: [0, 0, 0x83F0, 4, 4, 0, data], "format and level": [gl.TEXTURE_2D, -1, 0x83F0, 4, 4, 0, data] }),
      each(gl, "compressedTexSubImage2D", { format: [gl.TEXTURE_2D, 0, 0, 0, 4, 4, 0x83F0, data], target: [0, 0, 0, 0, 4, 4, 0x83F0, data] }));
  }
});
