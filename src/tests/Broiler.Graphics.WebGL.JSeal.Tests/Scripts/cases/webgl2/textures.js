// Textures in WebGL 2: storage that stays, a third dimension, layers, samplers, comparisons, and all formats.

var FULL = "#version 300 es\nvoid main() { gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), 0.5, 1.0); }";

function filling(gl, head, body) {
  var it = program(gl, FULL, "#version 300 es\nprecision highp float; precision highp int; precision highp sampler3D; precision highp sampler2DArray; precision highp sampler2DShadow; precision highp samplerCubeShadow; precision highp sampler2DArrayShadow; " + head + " void main() { " + body + " }");
  gl.useProgram(it);
  return it;
}

function newTexture(gl, target) { var it = gl.createTexture(); gl.bindTexture(gl[target], it); return it; }

function nearest(gl, target) { gl.texParameteri(gl[target], gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl[target], gl.TEXTURE_MAG_FILTER, gl.NEAREST); }

// Draws, and answers with an error and a pixel
function shown(gl) {
  gl.clearColor(0.4, 0.4, 0.4, 0.4);
  gl.clear(gl.COLOR_BUFFER_BIT);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  return error(gl) + " " + pixel(gl, 1, 1).join();
}

// What a shader gets from the first level of the bound flat texture: four numbers for each texel, with two digits
function texels(gl, kind, width, height) {
  var F = gl.FRAMEBUFFER, frame = gl.createFramebuffer(), colours = gl.createRenderbuffer(), all = new Uint32Array(width * height * 4), bits = new Uint32Array(1), float = new Float32Array(bits.buffer);
  filling(gl, "uniform highp " + kind + "sampler2D image; out uvec4 o;", kind + "vec4 t = texelFetch(image, ivec2(gl_FragCoord.xy), 0); o = " + (kind ? "uvec4(t)" : "floatBitsToUint(t)") + ";");
  gl.bindRenderbuffer(gl.RENDERBUFFER, colours);
  gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA32UI, width, height);
  gl.bindFramebuffer(F, frame);
  gl.framebufferRenderbuffer(F, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, colours);
  nearest(gl, "TEXTURE_2D");
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  gl.readPixels(0, 0, width, height, gl.RGBA_INTEGER, gl.UNSIGNED_INT, all);
  gl.bindFramebuffer(F, null);
  return Array.prototype.map.call(all, function (it) { bits[0] = it; return kind === "u" ? it : kind === "i" ? it | 0 : Math.round(float[0] * 50) / 50; }).join(" ");
}

var ARRAYS = { UNSIGNED_BYTE: Uint8Array, BYTE: Int8Array, UNSIGNED_SHORT: Uint16Array, SHORT: Int16Array, UNSIGNED_INT: Uint32Array, INT: Int32Array, FLOAT: Float32Array, HALF_FLOAT: Uint16Array, UNSIGNED_SHORT_4_4_4_4: Uint16Array, UNSIGNED_SHORT_5_5_5_1: Uint16Array, UNSIGNED_SHORT_5_6_5: Uint16Array,
  UNSIGNED_INT_2_10_10_10_REV: Uint32Array, UNSIGNED_INT_10F_11F_11F_REV: Uint32Array, UNSIGNED_INT_5_9_9_9_REV: Uint32Array, UNSIGNED_INT_24_8: Uint32Array };
// Texels of every type: two with up to four numbers
var NUMBERS = { UNSIGNED_BYTE: [255, 51, 102, 204, 0, 153, 255, 51], BYTE: [127, -127, 0, 127, -64, 64, 127, 0], UNSIGNED_SHORT: [65535, 1, 300, 7, 0, 2, 4, 9], SHORT: [32767, -32768, 1, -2, 3, 4, 5, 6], UNSIGNED_INT: [4294967295, 1, 2, 3, 4, 5, 6, 7], INT: [-2147483648, 2147483647, 1, -1, 2, 3, 4, 5],
  FLOAT: [1, -0.5, 0.25, 2, 0, 1, 0.5, 4], HALF_FLOAT: [0x3C00, 0xB800, 0x3400, 0x4000, 0, 0x3C00, 0x3800, 0x4400], UNSIGNED_SHORT_4_4_4_4: [0xF05A, 0x0FA5], UNSIGNED_SHORT_5_5_5_1: [0xF83F, 0x07C0], UNSIGNED_SHORT_5_6_5: [0xF81F, 0x07E0], UNSIGNED_INT_2_10_10_10_REV: [0xC00003FF, 0x3FF00000],
  UNSIGNED_INT_10F_11F_11F_REV: [0x3C0 | 0x380 << 11, 0x1E0 << 22], UNSIGNED_INT_5_9_9_9_REV: [0x80000100, 0x80020000], UNSIGNED_INT_24_8: [0xFFFFFF00, 0x80000000] };
// Every line of the tables 3.2 and 3.3 of OpenGL ES 3.0
var FORMATS = "R8 RED UNSIGNED_BYTE, R8_SNORM RED BYTE, R16F RED HALF_FLOAT, R16F RED FLOAT, R32F RED FLOAT, R8UI RED_INTEGER UNSIGNED_BYTE, R8I RED_INTEGER BYTE, R16UI RED_INTEGER UNSIGNED_SHORT, R16I RED_INTEGER SHORT, R32UI RED_INTEGER UNSIGNED_INT, R32I RED_INTEGER INT, " +
  "RG8 RG UNSIGNED_BYTE, RG8_SNORM RG BYTE, RG16F RG HALF_FLOAT, RG16F RG FLOAT, RG32F RG FLOAT, RG8UI RG_INTEGER UNSIGNED_BYTE, RG8I RG_INTEGER BYTE, RG16UI RG_INTEGER UNSIGNED_SHORT, RG16I RG_INTEGER SHORT, RG32UI RG_INTEGER UNSIGNED_INT, RG32I RG_INTEGER INT, " +
  "RGB8 RGB UNSIGNED_BYTE, SRGB8 RGB UNSIGNED_BYTE, RGB565 RGB UNSIGNED_BYTE, RGB565 RGB UNSIGNED_SHORT_5_6_5, RGB8_SNORM RGB BYTE, R11F_G11F_B10F RGB UNSIGNED_INT_10F_11F_11F_REV, R11F_G11F_B10F RGB HALF_FLOAT, R11F_G11F_B10F RGB FLOAT, RGB9_E5 RGB UNSIGNED_INT_5_9_9_9_REV, RGB9_E5 RGB HALF_FLOAT, RGB9_E5 RGB FLOAT, RGB16F RGB HALF_FLOAT, RGB16F RGB FLOAT, RGB32F RGB FLOAT, " +
  "RGB8UI RGB_INTEGER UNSIGNED_BYTE, RGB8I RGB_INTEGER BYTE, RGB16UI RGB_INTEGER UNSIGNED_SHORT, RGB16I RGB_INTEGER SHORT, RGB32UI RGB_INTEGER UNSIGNED_INT, RGB32I RGB_INTEGER INT, RGBA8 RGBA UNSIGNED_BYTE, SRGB8_ALPHA8 RGBA UNSIGNED_BYTE, RGBA8_SNORM RGBA BYTE, RGB5_A1 RGBA UNSIGNED_BYTE, RGB5_A1 RGBA UNSIGNED_SHORT_5_5_5_1, RGB5_A1 RGBA UNSIGNED_INT_2_10_10_10_REV, " +
  "RGBA4 RGBA UNSIGNED_BYTE, RGBA4 RGBA UNSIGNED_SHORT_4_4_4_4, RGB10_A2 RGBA UNSIGNED_INT_2_10_10_10_REV, RGBA16F RGBA HALF_FLOAT, RGBA16F RGBA FLOAT, RGBA32F RGBA FLOAT, RGBA8UI RGBA_INTEGER UNSIGNED_BYTE, RGBA8I RGBA_INTEGER BYTE, RGB10_A2UI RGBA_INTEGER UNSIGNED_INT_2_10_10_10_REV, RGBA16UI RGBA_INTEGER UNSIGNED_SHORT, RGBA16I RGBA_INTEGER SHORT, RGBA32I RGBA_INTEGER INT, RGBA32UI RGBA_INTEGER UNSIGNED_INT, " +
  "DEPTH_COMPONENT16 DEPTH_COMPONENT UNSIGNED_SHORT, DEPTH_COMPONENT16 DEPTH_COMPONENT UNSIGNED_INT, DEPTH_COMPONENT24 DEPTH_COMPONENT UNSIGNED_INT, DEPTH_COMPONENT32F DEPTH_COMPONENT FLOAT, DEPTH24_STENCIL8 DEPTH_STENCIL UNSIGNED_INT_24_8, " +
  "RGBA RGBA UNSIGNED_BYTE, RGBA RGBA UNSIGNED_SHORT_4_4_4_4, RGBA RGBA UNSIGNED_SHORT_5_5_5_1, RGB RGB UNSIGNED_BYTE, RGB RGB UNSIGNED_SHORT_5_6_5, LUMINANCE_ALPHA LUMINANCE_ALPHA UNSIGNED_BYTE, LUMINANCE LUMINANCE UNSIGNED_BYTE, ALPHA ALPHA UNSIGNED_BYTE";
// Every line of the table of formats that an image can become (4.7.6)
var PICTURES = "RGB RGB UNSIGNED_BYTE, RGB RGB UNSIGNED_SHORT_5_6_5, RGBA RGBA UNSIGNED_BYTE, RGBA RGBA UNSIGNED_SHORT_4_4_4_4, RGBA RGBA UNSIGNED_SHORT_5_5_5_1, LUMINANCE_ALPHA LUMINANCE_ALPHA UNSIGNED_BYTE, LUMINANCE LUMINANCE UNSIGNED_BYTE, ALPHA ALPHA UNSIGNED_BYTE, " +
  "R8 RED UNSIGNED_BYTE, R16F RED HALF_FLOAT, R16F RED FLOAT, R32F RED FLOAT, R8UI RED_INTEGER UNSIGNED_BYTE, RG8 RG UNSIGNED_BYTE, RG16F RG HALF_FLOAT, RG16F RG FLOAT, RG32F RG FLOAT, RG8UI RG_INTEGER UNSIGNED_BYTE, " +
  "RGB8 RGB UNSIGNED_BYTE, SRGB8 RGB UNSIGNED_BYTE, RGB565 RGB UNSIGNED_BYTE, RGB565 RGB UNSIGNED_SHORT_5_6_5, R11F_G11F_B10F RGB UNSIGNED_INT_10F_11F_11F_REV, R11F_G11F_B10F RGB HALF_FLOAT, R11F_G11F_B10F RGB FLOAT, RGB9_E5 RGB HALF_FLOAT, RGB9_E5 RGB FLOAT, RGB16F RGB HALF_FLOAT, RGB16F RGB FLOAT, RGB32F RGB FLOAT, RGB8UI RGB_INTEGER UNSIGNED_BYTE, " +
  "RGBA8 RGBA UNSIGNED_BYTE, SRGB8_ALPHA8 RGBA UNSIGNED_BYTE, RGB5_A1 RGBA UNSIGNED_BYTE, RGB5_A1 RGBA UNSIGNED_SHORT_5_5_5_1, RGB10_A2 RGBA UNSIGNED_INT_2_10_10_10_REV, RGBA4 RGBA UNSIGNED_BYTE, RGBA4 RGBA UNSIGNED_SHORT_4_4_4_4, RGBA16F RGBA HALF_FLOAT, RGBA16F RGBA FLOAT, RGBA32F RGBA FLOAT, RGBA8UI RGBA_INTEGER UNSIGNED_BYTE";
function kindOf(name) { return /UI$/.test(name) ? "u" : /\dI$/.test(name) ? "i" : ""; }
function everyFormat(action) { return FORMATS.split(", ").map(function (line) { var it = line.split(" "); return line + ": " + action(it[0], it[1], it[2]); }); }

Object.assign(cases, {
  "texImage2D: every format": function (gl) {
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    return everyFormat(function (internal, format, type) { newTexture(gl, "TEXTURE_2D"); gl.texImage2D(gl.TEXTURE_2D, 0, gl[internal], 2, 1, 0, gl[format], gl[type], new ARRAYS[type](NUMBERS[type])); return error(gl) + " " + texels(gl, kindOf(internal), 2, 1) + " " + error(gl); });
  },
  // Drivers make five or four bits of eight in two ways, and these numbers are the same for both, also times their alpha.
  "texImage2D: an image in every format": function (gl) {
    var colours = imageData(2, 2, [50, 101, 121, 205, 255, 130, 65, 128, 18, 20, 33, 0, 198, 100, 50, 255]);
    return PICTURES.split(", ").map(function (line) {
      var it = line.split(" ");
      return line + ": " + [[0, 0], [1, 0], [0, 1]].map(function (flags) {
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, flags[0]);
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, flags[1]);
        newTexture(gl, "TEXTURE_2D");
        gl.texImage2D(gl.TEXTURE_2D, 0, gl[it[0]], gl[it[1]], gl[it[2]], colours);
        return error(gl) + " " + texels(gl, kindOf(it[0]), 2, 2);
      }).join(" | ");
    });
  },
  // Chromium ends its process for whole numbers with a sign, and for those of 32 bits. C# has a test for them.
  // Where a colour has its own number, nothing gets lost. In a packed one, it is a byte first.
  "texImage2D: images that are multiplied with alpha": function (gl) {
    gl.getExtension("EXT_color_buffer_float");
    var T = gl.TEXTURE_2D, result = [];
    framebuffer(gl);
    [["RGBA16F", "RGBA", "HALF_FLOAT"], ["RGBA32F", "RGBA", "FLOAT"], ["R11F_G11F_B10F", "RGB", "UNSIGNED_INT_10F_11F_11F_REV"]].forEach(function (it) {
      result.push(it[0] + ": " + [[3, 200, 2, 1], [200, 100, 50, 2], [255, 128, 7, 100], [1, 2, 4, 0]].map(function (colour) {
        return [false, true].map(function (multiplies) {
          var all = new Float32Array(4);
          gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, multiplies);
          gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, newTexture(gl, "TEXTURE_2D"), 0);
          gl.texImage2D(T, 0, gl[it[0]], gl[it[1]], gl[it[2]], imageData(1, 1, colour));
          gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.FLOAT, all);
          return Array.prototype.map.call(all, function (number) { return Number(number.toPrecision(4)); }).join(" ");
        }).join(" / ");
      }).join(", ") + " " + error(gl));
    });
    return result;
  },
  "texImage2D: arrays whose colours are multiplied with alpha": function (gl) {
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    return ("RGBA8 RGBA UNSIGNED_BYTE, RGB10_A2 RGBA UNSIGNED_INT_2_10_10_10_REV, RGBA4 RGBA UNSIGNED_SHORT_4_4_4_4, RGB5_A1 RGBA UNSIGNED_SHORT_5_5_5_1, RGBA16F RGBA HALF_FLOAT, RGBA16F RGBA FLOAT, RGBA32F RGBA FLOAT, RGBA8UI RGBA_INTEGER UNSIGNED_BYTE, " +
      "RGBA16UI RGBA_INTEGER UNSIGNED_SHORT, RGB10_A2UI RGBA_INTEGER UNSIGNED_INT_2_10_10_10_REV, LUMINANCE_ALPHA LUMINANCE_ALPHA UNSIGNED_BYTE, RG8 RG UNSIGNED_BYTE, RGB8 RGB UNSIGNED_BYTE").split(", ").map(function (line) {
      var it = line.split(" "), some = it[2] === "UNSIGNED_INT_2_10_10_10_REV" ? [0x80000000 + 1023 + (512 << 10) + (30 << 20), 0x40000000 + 301 + (1023 << 10) + (91 << 20)] : NUMBERS[it[2]];
      newTexture(gl, "TEXTURE_2D");
      gl.texImage2D(gl.TEXTURE_2D, 0, gl[it[0]], 2, 1, 0, gl[it[1]], gl[it[2]], new ARRAYS[it[2]](some));
      return line + ": " + error(gl) + " " + texels(gl, kindOf(it[0]), 2, 1);
    });
  },
  "texImage2D: texels that begin later in an array": function (gl) {
    var T = gl.TEXTURE_2D, L = gl.TEXTURE_2D_ARRAY;
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    newTexture(gl, "TEXTURE_2D_ARRAY");
    return ["RGBA8 RGBA UNSIGNED_BYTE 4", "RGB565 RGB UNSIGNED_SHORT_5_6_5 1", "RGBA16I RGBA_INTEGER SHORT 4", "RGB10_A2 RGBA UNSIGNED_INT_2_10_10_10_REV 1", "RGBA32F RGBA FLOAT 4"].map(function (line) {
      var it = line.split(" "), internal = gl[it[0]], format = gl[it[1]], type = gl[it[2]], one = Number(it[3]), result = [];
      var later = new ARRAYS[it[2]]([1, 1, 1].concat(NUMBERS[it[2]].slice(0, 2 * one))), play = function (name, args) { gl[name].apply(gl, args); result.push(name + " " + error(gl)); };
      newTexture(gl, "TEXTURE_2D");
      play("texImage2D", [T, 0, internal, 2, 1, 0, format, type, later, 3]);
      result.push(texels(gl, kindOf(it[0]), 2, 1));
      play("texImage2D", [T, 0, internal, 2, 1, 0, format, type, later, 4]);
      play("texImage2D", [T, 0, internal, 2, 1, 0, format, type, later, 3 + 2 * one]);
      play("texImage2D", [T, 0, internal, 2, 1, 0, format, type, later, 4294967296]);
      play("texSubImage2D", [T, 0, 1, 0, 1, 1, format, type, later, 3]);
      result.push(texels(gl, kindOf(it[0]), 2, 1));
      play("texSubImage2D", [T, 0, 0, 0, 1, 1, format, type, later, 4 + one]);
      play("texImage3D", [L, 0, internal, 1, 1, 2, 0, format, type, later, 3]);
      play("texImage3D", [L, 0, internal, 1, 1, 2, 0, format, type, later, 4]);
      play("texSubImage3D", [L, 0, 0, 0, 1, 1, 1, 1, format, type, later, 3 + one]);
      play("texSubImage3D", [L, 0, 0, 0, 1, 1, 1, 1, format, type, later, 4 + one]);
      return line + ": " + result.join(", ");
    });
  },
  // New texels are zero, and depths are 1, also if the storage stays.
  "texStorage2D: every format, and new texels": function (gl) {
    var seen = {};
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    return everyFormat(function (internal, format, type) {
      newTexture(gl, "TEXTURE_2D");
      gl.texStorage2D(gl.TEXTURE_2D, 2, gl[internal], 2, 2);
      var first = error(gl);
      if (first !== "ok") return first;
      var fresh = texels(gl, kindOf(internal), 2, 2);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 1, 2, 1, gl[format], gl[type], new ARRAYS[type](NUMBERS[type]));
      return first + " " + fresh + " " + error(gl) + " " + texels(gl, kindOf(internal), 2, 2);
    });
  },
  // Levels from before are gone, also those that the new storage does not have.
  "texStorage2D: in the place of other levels": function (gl) {
    var T = gl.TEXTURE_2D, it = newTexture(gl, "TEXTURE_2D"), result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.texImage2D(T, 0, gl.RGBA8, 8, 8, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.generateMipmap(T);
    gl.texSubImage2D(T, 1, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    say("a level of the image");
    gl.texStorage2D(T, 1, gl.RGBA8, 2, 2);
    say("new storage");
    gl.texSubImage2D(T, 1, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    say("the same level");
    gl.copyTexSubImage2D(T, 1, 0, 0, 0, 0, 1, 1);
    say("a copy into it");
    gl.texSubImage2D(T, 0, 2, 2, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    say("a part that was there");
    gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
    return result.concat([0, 1].map(function (level) { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, it, level); return "level " + level + ": " + status(gl) + " " + error(gl); }));
  },
  // Many pages draw with one texel until the real picture is there. Mesa would go on showing that.
  "texStorage2D: in the place of an image that was drawn": function (gl) {
    var result = [], kinds = { TEXTURE_2D: ["sampler2D", "vec2(0.5)"], TEXTURE_CUBE_MAP: ["samplerCube", "vec3(1, 0, 0)"], TEXTURE_3D: ["sampler3D", "vec3(0.5)"], TEXTURE_2D_ARRAY: ["sampler2DArray", "vec3(0.5)"] };
    var all = function (number, value) { return new Uint8Array(number * 4).fill(value); };
    Object.keys(kinds).forEach(function (target) {
      var T = gl[target], isVolume = /3D|ARRAY/.test(target), sides = target === "TEXTURE_CUBE_MAP" ? [0, 1, 2, 3, 4, 5].map(function (i) { return gl.TEXTURE_CUBE_MAP_POSITIVE_X + i; }) : [T];
      filling(gl, "uniform highp " + kinds[target][0] + " image; out vec4 o;", "o = texture(image, " + kinds[target][1] + "); o.a = float(textureSize(image, 0).x) / 255.0;");
      ["LINEAR", "LINEAR_MIPMAP_LINEAR"].forEach(function (filter) {
        newTexture(gl, target);
        gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl[filter]);
        sides.forEach(function (side) { if (isVolume) gl.texImage3D(side, 0, gl.RGBA, 1, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, all(1, 9)); else gl.texImage2D(side, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, all(1, 9)); });
        var line = target + " " + filter + ": " + shown(gl);
        if (isVolume) gl.texStorage3D(T, 3, gl.RGBA8, 4, 4, 4); else gl.texStorage2D(T, 3, gl.RGBA8, 4, 4);
        line += ", empty " + shown(gl);
        sides.forEach(function (side) { if (isVolume) gl.texSubImage3D(side, 0, 0, 0, 0, 4, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, all(64, 200)); else gl.texSubImage2D(side, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, all(16, 200)); });
        gl.generateMipmap(T);
        result.push(line + ", then " + shown(gl));
      });
    });
    return result;
  },
  "texStorage2D: what stays": function (gl) {
    var T = gl.TEXTURE_2D, result = [], say = function (label) { result.push(label + ": " + error(gl)); }, names = ["TEXTURE_IMMUTABLE_FORMAT", "TEXTURE_IMMUTABLE_LEVELS", "TEXTURE_BASE_LEVEL", "TEXTURE_MAX_LEVEL"], ask = function () { return names.map(function (name) { return gl.getTexParameter(T, gl[name]); }).join(); };
    newTexture(gl, "TEXTURE_2D");
    result.push(ask());
    gl.texStorage2D(T, 3, gl.RGBA8, 8, 4);
    result.push(ask());
    gl.texImage2D(T, 0, gl.RGBA8, 8, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    say("texImage2D");
    gl.copyTexImage2D(T, 0, gl.RGBA, 0, 0, 8, 4, 0);
    say("copyTexImage2D");
    gl.texStorage2D(T, 3, gl.RGBA8, 8, 4);
    say("texStorage2D");
    gl.texSubImage2D(T, 2, 0, 0, 2, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(8));
    say("the third level");
    gl.texSubImage2D(T, 3, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(8));
    say("the fourth level");
    gl.generateMipmap(T);
    say("generateMipmap");
    gl.copyTexSubImage2D(T, 0, 0, 0, 0, 0, 8, 4);
    say("copyTexSubImage2D");
    return result;
  },
  // Each level has a colour of its own.
  "texParameteri: base level, greatest level and least detail": function (gl) {
    var T = gl.TEXTURE_2D, result = [], fill = function (level, size) { var all = new Uint8Array(size * size * 4); for (var i = 0; i < all.length; i += 4) { all[i] = 50 * (level + 1); all[i + 3] = 255; } return all; };
    var it = filling(gl, "uniform sampler2D image; uniform float lod; out vec4 o;", "o = textureLod(image, vec2(0.5), lod);"), at = gl.getUniformLocation(it, "lod");
    [false, true].forEach(function (isFixed) {
      newTexture(gl, "TEXTURE_2D");
      if (isFixed) gl.texStorage2D(T, 4, gl.RGBA8, 8, 8);
      for (var level = 0; level < 4; level++) if (isFixed) gl.texSubImage2D(T, level, 0, 0, 8 >> level, 8 >> level, gl.RGBA, gl.UNSIGNED_BYTE, fill(level, 8 >> level)); else gl.texImage2D(T, level, gl.RGBA, 8 >> level, 8 >> level, 0, gl.RGBA, gl.UNSIGNED_BYTE, fill(level, 8 >> level));
      gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
      gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
      var play = function (label, settings) {
        for (var name in settings) gl.texParameterf(T, gl[name], settings[name]);
        result.push((isFixed ? "fixed, " : "") + label + ": " + [-1, 0, 1, 2, 5].map(function (lod) { gl.uniform1f(at, lod); var found = shown(gl).split(" "); return found[0] === "ok" ? found[1].split(",")[0] : found.join(" "); }).join());
      };
      play("as it is", {});
      play("from 1", { TEXTURE_BASE_LEVEL: 1 });
      play("from 1 to 2", { TEXTURE_MAX_LEVEL: 2 });
      play("from 2 to 1", { TEXTURE_BASE_LEVEL: 2, TEXTURE_MAX_LEVEL: 1 });
      play("from 9", { TEXTURE_BASE_LEVEL: 9, TEXTURE_MAX_LEVEL: 1000 });
      play("from 1 again", { TEXTURE_BASE_LEVEL: 1 });
      play("from 7, where there is nothing", { TEXTURE_BASE_LEVEL: 7 });
      play("at least 1.6", { TEXTURE_BASE_LEVEL: 0, TEXTURE_MIN_LOD: 1.6 });
      play("at most 0.4", { TEXTURE_MIN_LOD: -1000, TEXTURE_MAX_LOD: 0.4 });
      play("at most 1.6", { TEXTURE_MAX_LOD: 1.6 });
    });
    // Each level can have a format of its own, and the first one counts.
    newTexture(gl, "TEXTURE_2D");
    nearest(gl, "TEXTURE_2D");
    [["RGBA", [10, 20, 30, 40]], ["LUMINANCE_ALPHA", [50, 60]], ["ALPHA", [70]], ["RGB", [80, 90, 100]]].forEach(function (it, level) { gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1); gl.texImage2D(T, level, gl[it[0]], 1, 1, 0, gl[it[0]], gl.UNSIGNED_BYTE, new Uint8Array(it[1])); });
    return result.concat([0, 1, 2, 3, 0, 2].map(function (level) { gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, level); return "level " + level + " in a format of its own: " + shown(gl); }));
  },
  "texParameteri: another last level can make a texture complete": function (gl) {
    var T = gl.TEXTURE_2D, result = [], beyond = Math.round(Math.log2(gl.getParameter(gl.MAX_TEXTURE_SIZE))) + 1, play = function (label) { result.push(label + ": " + shown(gl)); };
    filling(gl, "uniform sampler2D image; out vec4 o;", "o = textureLod(image, vec2(0.5), 1.0);");
    newTexture(gl, "TEXTURE_2D");
    gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
    [8, 4].forEach(function (side, level) { gl.texImage2D(T, level, gl.RGBA, side, side, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(side * side * 4).fill(100 + level)); });
    play("two levels of four");
    gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 1);
    play("up to the second");
    gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 2);
    play("up to the third");
    gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 0);
    play("only the first");
    [beyond, beyond + 1, 1].forEach(function (level, i) { gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 1000); gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, level); play(["from one after the last possible level", "from the next one", "from the second"][i]); });
    return result;
  },
  // The levels are red, green and blue. In the end, there are three letters for the levels that can be drawn into. Chromium
  // also takes the first one if it lies beyond the last. That is wrong (OpenGL ES 3.0, 4.4.4.1), so the case does not ask.
  "texParameteri: every first and every last level": function (gl) {
    var T = gl.TEXTURE_2D, result = [], frame = gl.createFramebuffer(), colours = [[255, 0, 0, 255], [0, 255, 0, 255], [0, 0, 255, 255]];
    filling(gl, "uniform sampler2D image; out vec4 o;", "o = texture(image, vec2(0.5));");
    ["NEAREST", "NEAREST_MIPMAP_NEAREST"].forEach(function (filter) {
      [false, true].forEach(function (isFixed) {
        [0, 1, 2, 3, 2147483647].forEach(function (first) {
          result.push(filter + (isFixed ? ", fixed storage, from " : ", from ") + first + ": " + [0, 1, 2, 3, 2147483647].map(function (last) {
            var own = newTexture(gl, "TEXTURE_2D");
            if (isFixed) gl.texStorage2D(T, 3, gl.RGBA8, 4, 4);
            colours.forEach(function (colour, level) {
              var side = 4 >> level, all = new Uint8Array(side * side * 4).map(function (_, i) { return colour[i % 4]; });
              if (isFixed) gl.texSubImage2D(T, level, 0, 0, side, side, gl.RGBA, gl.UNSIGNED_BYTE, all); else gl.texImage2D(T, level, gl.RGBA8, side, side, 0, gl.RGBA, gl.UNSIGNED_BYTE, all);
            });
            nearest(gl, "TEXTURE_2D");
            gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl[filter]);
            gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, last);
            gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, first);
            var line = "to " + last + " " + shown(gl) + " ";
            gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
            if (first <= last || isFixed) colours.forEach(function (_, level) { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, own, level); line += gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE ? "rgb"[level] : "-"; });
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
            gl.generateMipmap(T);
            return line + " " + error(gl) + " " + gl.getTexParameter(T, gl.TEXTURE_BASE_LEVEL) + " " + gl.getTexParameter(T, gl.TEXTURE_MAX_LEVEL);
          }).join(", "));
        });
      });
    });
    return result;
  },
  "texParameteri: what getTexParameter says": function (gl) {
    var T = gl.TEXTURE_2D, result = [], names = ["TEXTURE_WRAP_R", "TEXTURE_COMPARE_MODE", "TEXTURE_COMPARE_FUNC", "TEXTURE_BASE_LEVEL", "TEXTURE_MAX_LEVEL", "TEXTURE_MIN_LOD", "TEXTURE_MAX_LOD"];
    newTexture(gl, "TEXTURE_2D");
    var say = function (label) { result.push(label + ": " + names.map(function (name) { return gl.getTexParameter(T, gl[name]); }).join() + " " + error(gl)); };
    say("at first");
    var values = { TEXTURE_WRAP_R: gl.MIRRORED_REPEAT, TEXTURE_COMPARE_MODE: gl.COMPARE_REF_TO_TEXTURE, TEXTURE_COMPARE_FUNC: gl.NOTEQUAL, TEXTURE_BASE_LEVEL: 3, TEXTURE_MAX_LEVEL: 2147483647, TEXTURE_MIN_LOD: -7, TEXTURE_MAX_LOD: 12 };
    Object.keys(values).forEach(function (name) { gl.texParameteri(T, gl[name], values[name]); });
    say("whole numbers");
    Object.keys(values).forEach(function (name) { gl.texParameterf(T, gl[name], name.indexOf("LOD") > 0 ? 0.25 : name.indexOf("LEVEL") > 0 ? 2.5 : values[name]); });
    say("fractions");
    ["TEXTURE_BASE_LEVEL", "TEXTURE_MAX_LEVEL"].forEach(function (name) { [-1, -0.4, -0.6].forEach(function (value) { gl.texParameterf(T, gl[name], value); result.push(name + " " + value + " " + error(gl) + " " + gl.getTexParameter(T, gl[name])); }); });
    return result;
  },

  // ---- a third dimension --------------------------------------------------------------------------
  "texImage3D: slices and layers": function (gl) {
    var result = [], all = new Uint8Array(2 * 2 * 3 * 4);
    for (var i = 0; i < 12; i++) { all[i * 4] = 20 * i; all[i * 4 + 1] = 255 - 20 * i; all[i * 4 + 3] = 255; }
    [["TEXTURE_3D", "sampler3D"], ["TEXTURE_2D_ARRAY", "sampler2DArray"]].forEach(function (pair) {
      var T = gl[pair[0]], it = filling(gl, "uniform " + pair[1] + " image; uniform ivec3 at; out vec4 o;", "o = texelFetch(image, at, 0);"), at = gl.getUniformLocation(it, "at");
      newTexture(gl, pair[0]);
      nearest(gl, pair[0]);
      gl.texImage3D(T, 0, gl.RGBA, 2, 2, 3, 0, gl.RGBA, gl.UNSIGNED_BYTE, all);
      var see = function (label) { var line = []; for (var z = 0; z < 3; z++) for (var y = 0; y < 2; y++) for (var x = 0; x < 2; x++) { gl.uniform3i(at, x, y, z); line.push(shown(gl).split(" ")[1].split(",")[0]); } result.push(pair[0] + " " + label + ": " + line.join(" ") + " " + error(gl)); };
      see("all");
      gl.texSubImage3D(T, 0, 1, 0, 1, 1, 2, 2, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(16).fill(255));
      see("a part");
      gl.texSubImage3D(T, 0, 0, 1, 2, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([9, 9, 9, 9, 7, 7, 7, 7]), 4);
      see("with an offset");
      gl.clearColor(1, 0, 0, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.copyTexSubImage3D(T, 0, 0, 0, 0, 7, 7, 2, 2);
      see("from the framebuffer");
      gl.texImage3D(T, 0, gl.RGBA, 2, 2, 3, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
      see("empty");
    });
    return result;
  },
  // Rows and images can have gaps, and something can come before them (6.36).
  "texImage3D: how texels lie in memory": function (gl) {
    var result = [], T = gl.TEXTURE_3D, all = new Uint8Array(200).map(function (_, i) { return i; }), it = filling(gl, "uniform highp usampler3D image; uniform ivec3 at; out vec4 o;", "o = vec4(float(texelFetch(image, at, 0).r) / 255.0, 0, 0, 1);"), at = gl.getUniformLocation(it, "at");
    newTexture(gl, "TEXTURE_3D");
    nearest(gl, "TEXTURE_3D");
    var play = function (label, settings, width, height, depth) {
      for (var name in settings) gl.pixelStorei(gl["UNPACK_" + name], settings[name]);
      gl.texImage3D(T, 0, gl.R8UI, 3, 2, 2, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, null);
      gl.texImage3D(T, 0, gl.R8UI, width || 3, height || 2, depth || 2, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, all);
      var line = [error(gl)];
      for (var z = 0; z < 2; z++) for (var y = 0; y < 2; y++) for (var x = 0; x < 3; x++) { gl.uniform3i(at, x, y, z); gl.drawArrays(gl.TRIANGLES, 0, 3); line.push(pixel(gl, 0, 0)[0]); }
      result.push(label + ": " + line.join(" "));
      for (name in settings) gl.pixelStorei(gl["UNPACK_" + name], name === "ALIGNMENT" ? 4 : 0);
    };
    play("alignment 4", {});
    play("alignment 1", { ALIGNMENT: 1 });
    play("alignment 8", { ALIGNMENT: 8 });
    play("long rows", { ROW_LENGTH: 6, ALIGNMENT: 1 });
    play("high images", { IMAGE_HEIGHT: 5, ALIGNMENT: 1 });
    play("skip everything", { SKIP_PIXELS: 2, SKIP_ROWS: 1, SKIP_IMAGES: 1, ROW_LENGTH: 5, IMAGE_HEIGHT: 3, ALIGNMENT: 2 });
    play("skip an image", { SKIP_IMAGES: 2 });
    play("rows too short", { ROW_LENGTH: 2 });
    play("skip too much of a row", { SKIP_PIXELS: 1 });
    play("skip too many rows", { SKIP_ROWS: 2, IMAGE_HEIGHT: 3 });
    play("images too low", { IMAGE_HEIGHT: 1 });
    return result;
  },
  "texImage2D: how texels lie in memory": function (gl) {
    var result = [], T = gl.TEXTURE_2D, all = new Uint8Array(200).map(function (_, i) { return i; }), play = function (label, settings) {
      for (var name in settings) gl.pixelStorei(gl[name.indexOf("WEBGL") > 0 ? name : "UNPACK_" + name], settings[name]);
      newTexture(gl, "TEXTURE_2D");
      gl.texImage2D(T, 0, gl.R8UI, 3, 2, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, all);
      var first = error(gl);
      for (name in settings) gl.pixelStorei(gl[name.indexOf("WEBGL") > 0 ? name : "UNPACK_" + name], name === "ALIGNMENT" ? 4 : 0);
      result.push(label + ": " + first + (first === "ok" ? " " + texels(gl, "u", 3, 2).split(" ").filter(function (_, i) { return i % 4 === 0; }).join(" ") : ""));
    };
    play("as it is", {});
    play("long rows", { ROW_LENGTH: 7 });
    play("skipped", { ROW_LENGTH: 7, SKIP_PIXELS: 2, SKIP_ROWS: 1 });
    play("images do not count", { SKIP_IMAGES: 3, IMAGE_HEIGHT: 9 });
    play("upside down", { UNPACK_FLIP_Y_WEBGL: 1 });
    play("upside down with gaps", { UNPACK_FLIP_Y_WEBGL: 1, ROW_LENGTH: 7, SKIP_ROWS: 2 });
    play("short rows", { ROW_LENGTH: 2 });
    return result;
  },
  "texSubImage2D: a part of an image": function (gl) {
    var result = [], T = gl.TEXTURE_2D, bytes = [];
    for (var i = 0; i < 16; i++) bytes.push(i * 16, 255 - i * 16, 51, 255);
    var source = imageData(4, 4, bytes), play = function (label, settings, width, height) {
      for (var name in settings) gl.pixelStorei(gl[name.indexOf("WEBGL") > 0 ? name : "UNPACK_" + name], settings[name]);
      newTexture(gl, "TEXTURE_2D");
      gl.texImage2D(T, 0, gl.R8UI, width, height, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, source);
      var first = error(gl);
      for (name in settings) gl.pixelStorei(gl[name.indexOf("WEBGL") > 0 ? name : "UNPACK_" + name], 0);
      result.push(label + ": " + first + (first === "ok" ? " " + texels(gl, "u", width, height).split(" ").filter(function (_, i) { return i % 4 === 0; }).join(" ") : ""));
    };
    play("the corner", {}, 2, 3);
    play("skipped", { SKIP_PIXELS: 1, SKIP_ROWS: 2 }, 3, 2);
    play("the row length does not count", { ROW_LENGTH: 1, SKIP_PIXELS: 1 }, 3, 2);
    play("upside down", { UNPACK_FLIP_Y_WEBGL: 1 }, 2, 3);
    play("upside down and skipped", { UNPACK_FLIP_Y_WEBGL: 1, SKIP_ROWS: 1 }, 2, 3);
    play("too much", { SKIP_ROWS: 2 }, 2, 3);
    play("too wide", {}, 5, 1);
    return result;
  },
  "texImage3D: layers from under each other": function (gl) {
    var result = [], T = gl.TEXTURE_2D_ARRAY, bytes = [];
    for (var i = 0; i < 24; i++) bytes.push(i * 10, 0, 0, 255);
    var source = imageData(2, 12, bytes), it = filling(gl, "uniform sampler2DArray image; uniform ivec3 at; out vec4 o;", "o = texelFetch(image, at, 0);"), at = gl.getUniformLocation(it, "at"), play = function (label, settings, width, height, depth) {
      for (var name in settings) gl.pixelStorei(gl["UNPACK_" + name], settings[name]);
      newTexture(gl, "TEXTURE_2D_ARRAY");
      nearest(gl, "TEXTURE_2D_ARRAY");
      gl.texImage3D(T, 0, gl.RGBA, width, height, depth, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
      var line = [error(gl)];
      for (var z = 0; z < depth && line[0] === "ok"; z++) for (var y = 0; y < height; y++) for (var x = 0; x < width; x++) { gl.uniform3i(at, x, y, z); gl.drawArrays(gl.TRIANGLES, 0, 3); line.push(pixel(gl, 0, 0)[0]); }
      result.push(label + ": " + line.join(" "));
      for (name in settings) gl.pixelStorei(gl["UNPACK_" + name], 0);
    };
    play("three", {}, 2, 2, 3);
    play("with gaps", { IMAGE_HEIGHT: 4 }, 2, 2, 3);
    play("skipped rows and pixels", { SKIP_ROWS: 1, SKIP_PIXELS: 1 }, 1, 2, 2);
    play("too many", {}, 2, 3, 5);
    play("too many with gaps", { IMAGE_HEIGHT: 6 }, 2, 2, 3);
    return result;
  },

  // ---- buffers ------------------------------------------------------------------------------------
  "texSubImage2D: bytes for an image whose colours share two bytes": function (gl) {
    var T = gl.TEXTURE_2D, types = { RGB: ["UNSIGNED_BYTE", "UNSIGNED_SHORT_5_6_5"], RGBA: ["UNSIGNED_BYTE", "UNSIGNED_SHORT_4_4_4_4", "UNSIGNED_SHORT_5_5_5_1"] }, result = [];
    var texels = { UNSIGNED_BYTE: new Uint8Array([255, 0, 255, 255]), UNSIGNED_SHORT_5_6_5: new Uint16Array([0xF81F]), UNSIGNED_SHORT_4_4_4_4: new Uint16Array([0xF0FF]), UNSIGNED_SHORT_5_5_5_1: new Uint16Array([0xF83F]), UNSIGNED_INT_2_10_10_10_REV: new Uint32Array([0xFFF003FF]) };
    var picture = imageData(1, 1, [0, 255, 0, 255]);
    gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
    Object.keys(types).forEach(function (format) {
      types[format].forEach(function (made) {
        result.push(format + " as " + made + ": " + Object.keys(texels).map(function (type) {
          var texture = newTexture(gl, "TEXTURE_2D"), line = type;
          gl.texImage2D(T, 0, gl[format], 3, 3, 0, gl[format], gl[made], null);
          gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, texture, 0);
          gl.texSubImage2D(T, 0, 1, 1, 1, 1, gl[format], gl[type], texels[type]);
          line += " " + error(gl) + " " + pixel(gl, 1, 1).join() + " " + pixel(gl, 2, 1).join();
          gl.texSubImage2D(T, 0, 2, 2, gl[format], gl[type], picture);
          return line + ", an image " + error(gl) + " " + pixel(gl, 2, 2).join();
        }).join("; "));
      });
    });
    return result;
  },
  "texSubImage2D: from a buffer": function (gl) {
    var result = [], T = gl.TEXTURE_2D, P = gl.PIXEL_UNPACK_BUFFER;
    gl.bindBuffer(P, gl.createBuffer());
    gl.bufferData(P, new Uint8Array(64).map(function (_, i) { return i; }), gl.STREAM_DRAW);
    var play = function (label, settings, internal, format, type, offset, kind) {
      for (var name in settings) gl.pixelStorei(gl["UNPACK_" + name], settings[name]);
      newTexture(gl, "TEXTURE_2D");
      gl.texImage2D(T, 0, gl[internal], 2, 2, 0, gl[format], gl[type], offset);
      var first = error(gl);
      result.push(label + ": " + first + (first === "ok" ? " " + texels(gl, kind, 2, 2) : ""));
      for (name in settings) gl.pixelStorei(gl["UNPACK_" + name], name === "ALIGNMENT" ? 4 : 0);
    };
    play("bytes", {}, "RG8UI", "RG_INTEGER", "UNSIGNED_BYTE", 0, "u");
    play("from 5", { ALIGNMENT: 1 }, "RG8UI", "RG_INTEGER", "UNSIGNED_BYTE", 5, "u");
    play("with gaps", { ROW_LENGTH: 5, SKIP_PIXELS: 1, SKIP_ROWS: 1 }, "R8UI", "RED_INTEGER", "UNSIGNED_BYTE", 1, "u");
    play("numbers of two bytes", {}, "R16UI", "RED_INTEGER", "UNSIGNED_SHORT", 6, "u");
    play("numbers of two bytes at an odd place", {}, "R16UI", "RED_INTEGER", "UNSIGNED_SHORT", 7, "u");
    play("the end", {}, "RGBA8UI", "RGBA_INTEGER", "UNSIGNED_BYTE", 48, "u");
    play("beyond the end", {}, "RGBA8UI", "RGBA_INTEGER", "UNSIGNED_BYTE", 49, "u");
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    play("upside down", {}, "R8UI", "RED_INTEGER", "UNSIGNED_BYTE", 0, "u");
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.texImage2D(T, 0, gl.R8UI, 2, 2, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, 0);
    gl.texSubImage2D(T, 0, 1, 1, 1, 1, gl.RED_INTEGER, gl.UNSIGNED_BYTE, 60);
    result.push("a part: " + error(gl) + " " + texels(gl, "u", 2, 2));
    gl.texSubImage2D(T, 0, 1, 1, 1, 1, gl.RED_INTEGER, gl.UNSIGNED_BYTE, new Uint8Array(1));
    result.push("an array while the buffer is bound: " + error(gl));
    gl.bindBuffer(P, null);
    gl.texSubImage2D(T, 0, 1, 1, 1, 1, gl.RED_INTEGER, gl.UNSIGNED_BYTE, 0);
    return result.concat("no buffer: " + error(gl));
  },

  // ---- samplers -----------------------------------------------------------------------------------
  "bindSampler: the last unit, and the one after it": function (gl) {
    var most = gl.getParameter(gl.MAX_COMBINED_TEXTURE_IMAGE_UNITS), it = gl.createSampler();
    return [0, most - 1, most, most + 1, 4294967295].map(function (unit) { gl.bindSampler(unit, it); return error(gl); });
  },
  "samplers: settings that count instead of those of the texture": function (gl) {
    var T = gl.TEXTURE_2D, result = [], it = filling(gl, "uniform sampler2D image; uniform vec2 at; out vec4 o;", "o = texture(image, at);"), at = gl.getUniformLocation(it, "at"), own = gl.createSampler();
    gl.uniform2f(at, 1.25, 0.25);
    newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(T, 0, gl.RGBA, 2, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]));
    result.push("not complete: " + shown(gl));
    nearest(gl, "TEXTURE_2D");
    result.push("its own: " + shown(gl));
    gl.bindSampler(0, own);
    result.push("a new sampler, " + gl.isSampler(own) + ": " + shown(gl));
    gl.samplerParameteri(own, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.samplerParameteri(own, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    result.push("nearest: " + shown(gl));
    gl.samplerParameteri(own, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    result.push("clamped: " + shown(gl), gl.getParameter(gl.SAMPLER_BINDING) === own, gl.getTexParameter(T, gl.TEXTURE_WRAP_S) === gl.REPEAT);
    gl.bindSampler(1, own);
    gl.bindSampler(0, null);
    result.push("without: " + shown(gl));
    gl.activeTexture(gl.TEXTURE1);
    result.push(gl.getParameter(gl.SAMPLER_BINDING) === own);
    gl.deleteSampler(own);
    return result.concat(gl.getParameter(gl.SAMPLER_BINDING), gl.isSampler(own), error(gl));
  },
  // The greatest numbers that an area can have without an end beyond all numbers
  "copyTexImage2D: from far outside": function (gl) {
    var T = gl.TEXTURE_2D, most = 2147483647;
    newTexture(gl, "TEXTURE_2D");
    return [[most - 4, 0], [most - 3, 0], [0, most - 4], [0, most - 3], [-most, -most], [-most - 1, 0]].map(function (at) {
      gl.copyTexImage2D(T, 0, gl.RGBA, at[0], at[1], 4, 4, 0);
      var first = error(gl);
      gl.texStorage2D(T, 1, gl.RGBA8, 4, 4);
      error(gl);
      gl.copyTexSubImage2D(T, 0, 0, 0, at[0], at[1], 4, 4);
      var second = error(gl);
      newTexture(gl, "TEXTURE_2D");
      return at.join() + ": " + first + " " + second;
    });
  },
  "samplers: how much detail there is at least, and at most": function (gl) {
    var T = gl.TEXTURE_2D, result = [], far = gl.getUniformLocation(filling(gl, "uniform sampler2D image; uniform float far; out vec4 o;", "o = textureLod(image, vec2(0.5), far);"), "far"), own = gl.createSampler();
    newTexture(gl, "TEXTURE_2D");
    [[0, 0, 0, 255], [200, 0, 0, 255], [0, 200, 0, 255]].forEach(function (colour, level) { gl.texImage2D(T, level, gl.RGBA, 4 >> level, 4 >> level, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(repeat(colour.join() + ",", 16 >> 2 * level).split(",").slice(0, -1).map(Number))); });
    gl.bindSampler(0, own);
    gl.samplerParameteri(own, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_LINEAR);
    gl.samplerParameteri(own, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    [["a new sampler"], ["at least 1", "MIN", 1], ["at least a half", "MIN", 0.5], ["at least less than nothing", "MIN", -1000], ["at most 1", "MAX", 1], ["at most one and a half", "MAX", 1.5], ["at most nothing", "MAX", 0]].forEach(function (it) {
      if (it[1]) gl.samplerParameterf(own, gl["TEXTURE_" + it[1] + "_LOD"], it[2]);
      result.push(it[0] + ": " + [0, 1, 2].map(function (level) { gl.uniform1f(far, level); return shown(gl); }).join(" "));
    });
    return result;
  },
  "samplerParameteri: what getSamplerParameter says": function (gl) {
    var own = gl.createSampler(), result = [], names = ["TEXTURE_MIN_FILTER", "TEXTURE_MAG_FILTER", "TEXTURE_WRAP_S", "TEXTURE_WRAP_T", "TEXTURE_WRAP_R", "TEXTURE_MIN_LOD", "TEXTURE_MAX_LOD", "TEXTURE_COMPARE_MODE", "TEXTURE_COMPARE_FUNC"];
    var say = function (label) { result.push(label + ": " + names.map(function (name) { return gl.getSamplerParameter(own, gl[name]); }).join() + " " + error(gl)); };
    say("at first");
    var values = { TEXTURE_MIN_FILTER: gl.LINEAR, TEXTURE_MAG_FILTER: gl.NEAREST, TEXTURE_WRAP_S: gl.CLAMP_TO_EDGE, TEXTURE_WRAP_T: gl.MIRRORED_REPEAT, TEXTURE_WRAP_R: gl.CLAMP_TO_EDGE, TEXTURE_MIN_LOD: 1, TEXTURE_MAX_LOD: 2, TEXTURE_COMPARE_MODE: gl.COMPARE_REF_TO_TEXTURE, TEXTURE_COMPARE_FUNC: gl.GREATER };
    Object.keys(values).forEach(function (name) { gl.samplerParameteri(own, gl[name], values[name]); });
    say("whole numbers");
    gl.samplerParameterf(own, gl.TEXTURE_MIN_LOD, -0.5);
    gl.samplerParameterf(own, gl.TEXTURE_MAX_LOD, 1e9);
    say("fractions");
    return result;
  },
  "samplerParameteri: samplers of another context, and one that is gone": function (gl) {
    var own = gl.createSampler(), gone = gl.createSampler(), foreign = newContext().createSampler();
    gl.deleteSampler(gone);
    return [own, foreign, gone].map(function (it) {
      var line = [];
      gl.samplerParameteri(it, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); line.push(error(gl));
      gl.samplerParameterf(it, gl.TEXTURE_MIN_LOD, 1); line.push(error(gl));
      line.push(gl.getSamplerParameter(it, gl.TEXTURE_MIN_LOD), error(gl));
      return line.join(" ");
    });
  },
  "samplerParameterf: EXT_texture_filter_anisotropic": function (gl) {
    var own = gl.createSampler(), A = 0x84FE, result = [], play = function (name, value) { gl[name](own, A, value); var first = error(gl); result.push(name + " " + value + ": " + first + " " + gl.getSamplerParameter(own, A) + " " + error(gl)); };
    play("samplerParameterf", 2);
    gl.getExtension("EXT_texture_filter_anisotropic");
    play("samplerParameterf", 2);
    play("samplerParameteri", 4);
    play("samplerParameterf", 0.5);
    play("samplerParameteri", 0);
    play("samplerParameterf", NaN);
    gl.samplerParameterf(own, A, 1000);
    return result.concat(error(gl), gl.getSamplerParameter(own, A) >= 2);
  },
  "samplers: one texture twice, each time in another way": function (gl) {
    var T = gl.TEXTURE_2D, it = filling(gl, "uniform sampler2D a, b; out vec4 o;", "o = vec4(texture(a, vec2(0.5)).r, texture(b, vec2(0.5)).r, 0, 1);"), sharp = gl.createSampler(), smooth = gl.createSampler(), own = newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(T, 0, gl.R8, 2, 1, 0, gl.RED, gl.UNSIGNED_BYTE, new Uint8Array([0, 204]));
    gl.uniform1i(gl.getUniformLocation(it, "b"), 1);
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(T, own);
    [[sharp, gl.NEAREST], [smooth, gl.LINEAR]].forEach(function (pair, i) { gl.samplerParameteri(pair[0], gl.TEXTURE_MIN_FILTER, pair[1]); gl.samplerParameteri(pair[0], gl.TEXTURE_MAG_FILTER, pair[1]); gl.bindSampler(i, pair[0]); });
    var result = [shown(gl), error(gl)];
    // For one of them, the smaller versions are missing.
    gl.samplerParameteri(smooth, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_NEAREST);
    result.push("the second is not complete: " + shown(gl));
    gl.bindSampler(0, smooth);
    gl.bindSampler(1, sharp);
    result.push("the first is not complete: " + shown(gl));
    gl.bindSampler(0, sharp);
    return result.concat("both are: " + shown(gl));
  },

  // ---- comparisons --------------------------------------------------------------------------------
  "comparisons of depths": function (gl) {
    var T = gl.TEXTURE_2D, result = [], it = filling(gl, "uniform sampler2DShadow image; uniform float ref; out vec4 o;", "o = vec4(texture(image, vec3(0.5, 0.5, ref)), 0, 0, 1);"), at = gl.getUniformLocation(it, "ref");
    newTexture(gl, "TEXTURE_2D");
    nearest(gl, "TEXTURE_2D");
    gl.texImage2D(T, 0, gl.DEPTH_COMPONENT32F, 1, 1, 0, gl.DEPTH_COMPONENT, gl.FLOAT, new Float32Array([0.5]));
    gl.uniform1f(at, 0.5);
    result.push("without a comparison: " + shown(gl));
    gl.texParameteri(T, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
    ["LEQUAL", "GEQUAL", "LESS", "GREATER", "EQUAL", "NOTEQUAL", "ALWAYS", "NEVER"].forEach(function (name) {
      gl.texParameteri(T, gl.TEXTURE_COMPARE_FUNC, gl[name]);
      result.push(name + ": " + [0.25, 0.5, 0.75].map(function (ref) { gl.uniform1f(at, ref); return shown(gl).split(",")[0]; }).join(", "));
    });
    // Smooth results are up to the driver, but allowed (6.44).
    gl.texParameteri(T, gl.TEXTURE_COMPARE_FUNC, gl.LEQUAL);
    gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.uniform1f(at, 0.25);
    result.push("smooth: " + shown(gl));
    filling(gl, "uniform sampler2D image; out vec4 o;", "o = vec4(texture(image, vec2(0.5)).rgb, 1);");
    result.push("a plain sampler for a comparison: " + shown(gl));
    gl.texParameteri(T, gl.TEXTURE_COMPARE_MODE, gl.NONE);
    result.push("smooth depths: " + shown(gl));
    nearest(gl, "TEXTURE_2D");
    return result.concat("depths: " + shown(gl));
  },
  "comparisons: a sampler object decides": function (gl) {
    var T = gl.TEXTURE_2D, own = gl.createSampler(), result = [];
    filling(gl, "uniform sampler2DShadow image; out vec4 o;", "o = vec4(texture(image, vec3(0.5, 0.5, 0.25)), 0, 0, 1);");
    newTexture(gl, "TEXTURE_2D");
    nearest(gl, "TEXTURE_2D");
    gl.texImage2D(T, 0, gl.DEPTH_COMPONENT16, 1, 1, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT, new Uint16Array([32768]));
    gl.bindSampler(0, own);
    gl.samplerParameteri(own, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.samplerParameteri(own, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    result.push(shown(gl));
    gl.samplerParameteri(own, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
    result.push(shown(gl));
    gl.texParameteri(T, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
    gl.samplerParameteri(own, gl.TEXTURE_COMPARE_MODE, gl.NONE);
    return result.concat(shown(gl));
  },

  // ---- textures that are not complete --------------------------------------------------------------
  "completeness: sizes, levels and filters": function (gl) {
    var T = gl.TEXTURE_2D, result = [];
    filling(gl, "uniform sampler2D image; out vec4 o;", "o = texture(image, vec2(0.5));");
    var image = function (level, width, height, internal, format, type) { gl.texImage2D(T, level, gl[internal || "RGBA"], width, height, 0, gl[format || "RGBA"], gl[type || "UNSIGNED_BYTE"], format ? null : new Uint8Array(width * height * 4).fill(255)); };
    var play = function (label, min, define) { newTexture(gl, "TEXTURE_2D"); define(); gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl[min]); result.push(label + ": " + shown(gl)); };
    play("no image", "NEAREST", function () {});
    play("3 x 5", "LINEAR", function () { image(0, 3, 5); });
    play("3 x 5, levels missing", "NEAREST_MIPMAP_NEAREST", function () { image(0, 3, 5); });
    play("3 x 5, all levels", "LINEAR_MIPMAP_LINEAR", function () { image(0, 3, 5); image(1, 1, 2); image(2, 1, 1); });
    play("3 x 5, the last level is missing", "LINEAR_MIPMAP_LINEAR", function () { image(0, 3, 5); image(1, 1, 2); });
    play("3 x 5, a wrong level", "LINEAR_MIPMAP_LINEAR", function () { image(0, 3, 5); image(1, 2, 2); image(2, 1, 1); });
    play("a level with another format", "LINEAR_MIPMAP_LINEAR", function () { image(0, 2, 1); image(1, 1, 1, "RGB", "RGB"); });
    play("a level with a size in its name", "LINEAR_MIPMAP_LINEAR", function () { image(0, 2, 1); gl.texImage2D(T, 1, gl.RGBA8, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4).fill(255)); });
    play("only level 1, and it is the first", "LINEAR", function () { image(1, 4, 4); gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, 1); });
    play("no more than the first", "NEAREST_MIPMAP_NEAREST", function () { image(0, 4, 4); gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 0); });
    play("the greatest level is too low", "NEAREST", function () { image(0, 4, 4); gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, 2); gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 1); });
    play("repeated", "LINEAR", function () { image(0, 3, 3); gl.texParameteri(T, gl.TEXTURE_WRAP_S, gl.REPEAT); });
    play("floats, mixed", "LINEAR", function () { gl.texImage2D(T, 0, gl.RGBA32F, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float32Array([1, 1, 1, 1])); });
    play("halves, mixed", "LINEAR", function () { gl.texImage2D(T, 0, gl.RGBA16F, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float32Array([1, 1, 1, 1])); });
    gl.getExtension("OES_texture_float_linear");
    play("floats, mixed with the extension", "LINEAR", function () { gl.texImage2D(T, 0, gl.RGBA32F, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float32Array([1, 1, 1, 1])); });
    play("depths, mixed", "LINEAR", function () { image(0, 1, 1, "DEPTH_COMPONENT16", "DEPTH_COMPONENT", "UNSIGNED_SHORT"); });
    filling(gl, "uniform highp usampler2D image; out vec4 o;", "uvec4 t = texture(image, vec2(0.5)); o = vec4(float(t.r) / 2.0, 0, 0, 1);");
    var ones = function () { gl.texImage2D(T, 0, gl.RGBA8UI, 1, 1, 0, gl.RGBA_INTEGER, gl.UNSIGNED_BYTE, new Uint8Array([2, 1, 1, 1])); };
    play("whole numbers, mixed", "LINEAR", ones);
    play("whole numbers", "NEAREST", function () { ones(); gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.NEAREST); });
    return result.concat("nothing for whole numbers: " + (gl.bindTexture(T, null), shown(gl)));
  },
  // Every kind of sampler sees black, and alpha is 1 (OpenGL ES 3.0, 3.9.2.1). In Chromium, it is 0 for whole numbers, and a
  // comparison does not always give 0.
  "completeness: every kind of sampler without a texture": function (gl) {
    var kinds = { sampler2D: "vec2(0)", sampler3D: "vec3(0)", samplerCube: "vec3(1)", sampler2DArray: "vec3(0)" }, result = [];
    Object.keys(kinds).forEach(function (name) { ["", "i", "u"].forEach(function (kind) { filling(gl, "uniform highp " + kind + name + " image; out vec4 o;", "o = vec4(texture(image, " + kinds[name] + "));" + (kind ? " o.a = 1.0;" : "")); result.push(kind + name + ": " + shown(gl)); }); });
    [["sampler2DShadow", "vec3(0)"], ["samplerCubeShadow", "vec4(1)"], ["sampler2DArrayShadow", "vec4(0)"]].forEach(function (it) { filling(gl, "uniform highp " + it[0] + " image; out vec4 o;", "o = vec4(0.0 * texture(image, " + it[1] + "), 0, 0, 1);"); result.push(it[0] + ": " + shown(gl)); });
    return result;
  },

  // ---- smaller versions ---------------------------------------------------------------------------
  "generateMipmap: every format": function (gl) { var seen = {}; return everyFormat(function (internal, format, type) { newTexture(gl, "TEXTURE_2D"); gl.texImage2D(gl.TEXTURE_2D, 0, gl[internal], 4, 2, 0, gl[format], gl[type], null); gl.generateMipmap(gl.TEXTURE_2D); return error(gl); }); },
  // Mesa has to guess what level 0 would be like. If a side is one texel long, it cannot, and would make nothing at all.
  "generateMipmap: from a later level": function (gl) {
    var result = [], kinds = { TEXTURE_2D: ["sampler2D", "vec2(0.1)", "ivec3(textureSize(image, lod), 1)"], TEXTURE_3D: ["sampler3D", "vec3(0.1)", "textureSize(image, lod)"], TEXTURE_2D_ARRAY: ["sampler2DArray", "vec3(0.1, 0.1, 0.0)", "textureSize(image, lod)"] };
    [["TEXTURE_2D", 4, 1, 1], ["TEXTURE_2D", 1, 4, 1], ["TEXTURE_2D", 4, 2, 1], ["TEXTURE_2D", 2, 2, 1], ["TEXTURE_2D", 1, 1, 1], ["TEXTURE_3D", 4, 4, 1], ["TEXTURE_3D", 1, 1, 4], ["TEXTURE_3D", 2, 4, 2], ["TEXTURE_2D_ARRAY", 4, 1, 2], ["TEXTURE_2D_ARRAY", 1, 2, 3]].forEach(function (it) {
      var target = it[0], T = gl[target], w = it[1], h = it[2], d = it[3], texels = new Uint8Array(w * h * d * 4).map(function (_, i) { return [0, 80, 160, 240][(i >> 2) % 4]; });
      var at = gl.getUniformLocation(filling(gl, "uniform highp " + kinds[target][0] + " image; uniform int lod; out vec4 o;", "o = vec4(textureLod(image, " + kinds[target][1] + ", float(lod)).r, vec3(" + kinds[target][2] + ") / 255.0);"), "lod");
      [1, 3].forEach(function (level) {
        // With three dimensions and something else on level 0, nothing helps.
        (target === "TEXTURE_3D" && Math.min(w, h, d) === 1 ? [false] : [false, true]).forEach(function (hasWhole) {
          newTexture(gl, target);
          gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
          gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
          gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, level);
          var define = function (level, w, h, d, texels) { if (target === "TEXTURE_2D") gl.texImage2D(T, level, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, texels); else gl.texImage3D(T, level, gl.RGBA8, w, h, d, 0, gl.RGBA, gl.UNSIGNED_BYTE, texels); };
          if (hasWhole) define(0, 3, 3, 3, new Uint8Array(108).fill(7));
          define(level, w, h, d, texels);
          gl.generateMipmap(T);
          var line = it.join(" ") + " on level " + level + (hasWhole ? " and another one before" : "") + ": " + error(gl) + " " + [0, 1, 2].filter(function (lod) { return Math.max(w, h, target === "TEXTURE_3D" ? d : 1) >> lod; }).map(function (lod) { gl.uniform1i(at, lod); return shown(gl); }).join(" | ");
          gl.texParameteri(T, gl.TEXTURE_BASE_LEVEL, 0);
          gl.texParameteri(T, gl.TEXTURE_MAX_LEVEL, 0);
          gl.uniform1i(at, 0);
          result.push(line + ", level 0 " + shown(gl));
        });
      });
    });
    return result;
  },
  "generateMipmap: sizes, layers and levels": function (gl) {
    var result = [], it = filling(gl, "uniform sampler2DArray image; uniform vec3 at; out vec4 o;", "o = textureLod(image, vec3(0.5, 0.5, at.x), at.y);"), at = gl.getUniformLocation(it, "at"), T = gl.TEXTURE_2D_ARRAY;
    newTexture(gl, "TEXTURE_2D_ARRAY");
    gl.texImage3D(T, 0, gl.RGBA, 5, 3, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(5 * 3 * 2 * 4).map(function (_, i) { return i < 60 ? 100 : 200; }));
    gl.generateMipmap(T);
    result.push(error(gl));
    [[0, 2], [1, 2], [1, 1]].forEach(function (pair) { gl.uniform3f(at, pair[0], pair[1], 0); result.push(pair.join() + " " + shown(gl)); });
    gl.texSubImage3D(T, 2, 0, 0, 1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    result.push("the last level: " + error(gl));
    gl.texSubImage3D(T, 2, 0, 0, 0, 2, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(8));
    result.push("too wide: " + error(gl));
    // Only from the first level on, and not beyond the greatest one
    var F = gl.TEXTURE_2D;
    newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(F, 0, gl.RGBA, 8, 8, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.texImage2D(F, 1, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64).fill(255));
    gl.texParameteri(F, gl.TEXTURE_BASE_LEVEL, 1);
    gl.texParameteri(F, gl.TEXTURE_MAX_LEVEL, 2);
    gl.generateMipmap(F);
    result.push(error(gl));
    [2, 3].forEach(function (level) { gl.texSubImage2D(F, level, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4)); result.push("level " + level + " " + error(gl)); });
    gl.texParameteri(F, gl.TEXTURE_BASE_LEVEL, 5);
    gl.generateMipmap(F);
    result.push("no first level: " + error(gl));
    newTexture(gl, "TEXTURE_3D");
    gl.texImage3D(gl.TEXTURE_3D, 0, gl.RGBA, 4, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.generateMipmap(gl.TEXTURE_3D);
    result.push(error(gl));
    [[2, 2], [2, 3], [1, 1], [1, 2]].forEach(function (pair) { gl.texSubImage3D(gl.TEXTURE_3D, pair[0] === 2 ? 1 : 2, 0, 0, pair[1] - 1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4)); result.push(pair.join() + " " + error(gl)); });
    return result;
  },

  // ---- copies -------------------------------------------------------------------------------------
  "copyTexImage2D and copyTexSubImage2D: which formats can become which": function (gl) {
    var sources = ["RGBA8", "RGB8", "RGB565", "RGBA4", "RGB5_A1", "RGB10_A2", "SRGB8_ALPHA8", "R8", "RG8", "R8I", "RG16UI", "RGBA32I", "RGBA8UI"], targets = ["RGBA", "RGB", "LUMINANCE", "ALPHA", "LUMINANCE_ALPHA"].concat(sources, "SRGB8", "R8_SNORM", "RGBA16F", "RGB9_E5", "DEPTH_COMPONENT16", "RGB8UI"), T = gl.TEXTURE_2D, result = [];
    var layouts = {};
    FORMATS.split(", ").forEach(function (line) { var it = line.split(" "); layouts[it[0]] = layouts[it[0]] || it; });
    sources.forEach(function (source) {
      framebuffer(gl, renderbuffer(gl, gl[source]));
      var line = [[], []];
      targets.forEach(function (target) {
        newTexture(gl, "TEXTURE_2D");
        gl.copyTexImage2D(T, 0, gl[target], 0, 0, 4, 4, 0);
        line[0].push(target + " " + error(gl));
        newTexture(gl, "TEXTURE_2D");
        gl.texImage2D(T, 0, gl[target], 4, 4, 0, gl[layouts[target][1]], gl[layouts[target][2]], null);
        gl.copyTexSubImage2D(T, 0, 0, 0, 0, 0, 4, 4);
        line[1].push(target + " " + error(gl));
      });
      result.push(source + ": " + line[0].join(", "), source + ", a part: " + line[1].join(", "));
    });
    return result;
  },

  // ---- compressed ---------------------------------------------------------------------------------
  "compressed textures: layers, buffers and fixed storage": function (gl) {
    gl.getExtension("WEBGL_compressed_texture_s3tc");
    var result = [], T = gl.TEXTURE_2D_ARRAY, red = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0], green = [0xE0, 0x07, 0xE0, 0x07, 0, 0, 0, 0], it = filling(gl, "uniform sampler2DArray image; uniform float z; out vec4 o;", "o = texture(image, vec3(0.5, 0.5, z));"), at = gl.getUniformLocation(it, "z");
    var see = function (label) { var first = error(gl); result.push(label + ": " + first + " " + [0, 1].map(function (z) { gl.uniform1f(at, z); return shown(gl); }).join(", ")); };
    newTexture(gl, "TEXTURE_2D_ARRAY");
    nearest(gl, "TEXTURE_2D_ARRAY");
    gl.compressedTexImage3D(T, 0, 0x83F0, 4, 4, 2, 0, new Uint8Array(red.concat(green)));
    see("two layers");
    gl.compressedTexSubImage3D(T, 0, 0, 0, 1, 4, 4, 1, 0x83F0, new Uint8Array([9].concat(red, 9)), 1, 8);
    see("a layer with an offset");
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, gl.createBuffer());
    gl.bufferData(gl.PIXEL_UNPACK_BUFFER, new Uint8Array(red.concat(green)), gl.STATIC_DRAW);
    gl.compressedTexSubImage3D(T, 0, 0, 0, 0, 4, 4, 1, 0x83F0, 8, 8);
    see("a layer from a buffer");
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, null);
    newTexture(gl, "TEXTURE_2D_ARRAY");
    nearest(gl, "TEXTURE_2D_ARRAY");
    gl.texStorage3D(T, 1, 0x83F0, 4, 4, 2);
    see("new");
    gl.compressedTexSubImage3D(T, 0, 0, 0, 1, 4, 4, 1, 0x83F0, new Uint8Array(green));
    see("fixed");
    gl.compressedTexImage3D(T, 0, 0x83F0, 4, 4, 2, 0, new Uint8Array(16));
    result.push("fixed already: " + error(gl));
    gl.generateMipmap(T);
    return result.concat("generateMipmap: " + error(gl));
  },
  "compressed textures: blocks from a buffer": function (gl) {
    gl.getExtension("WEBGL_compressed_texture_s3tc");
    var result = [], T = gl.TEXTURE_2D, L = gl.TEXTURE_2D_ARRAY, red = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0], green = [0xE0, 0x07, 0xE0, 0x07, 0, 0, 0, 0], buffer = gl.createBuffer(), it = filling(gl, "uniform sampler2D image; uniform sampler2DArray layers; uniform vec3 at; out vec4 o;", "o = at.z < 0.0 ? texture(image, at.xy) : texture(layers, at);"), at = gl.getUniformLocation(it, "at");
    gl.uniform1i(gl.getUniformLocation(it, "layers"), 1);
    var see = function (label, places) { var first = error(gl); result.push(label + ": " + first + " " + places.map(function (place) { gl.uniform3f(at, place[0], place[1], place[2]); return shown(gl); }).join(", ")); };
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, buffer);
    gl.bufferData(gl.PIXEL_UNPACK_BUFFER, new Uint8Array([9].concat(red, green)), gl.STATIC_DRAW);
    newTexture(gl, "TEXTURE_2D");
    nearest(gl, "TEXTURE_2D");
    gl.compressedTexImage2D(T, 0, 0x83F0, 8, 4, 0, 16, 1);
    see("two blocks", [[0.25, 0.5, -1], [0.75, 0.5, -1]]);
    gl.compressedTexSubImage2D(T, 0, 4, 0, 4, 4, 0x83F0, 8, 1);
    see("another second one", [[0.25, 0.5, -1], [0.75, 0.5, -1]]);
    gl.activeTexture(gl.TEXTURE1);
    newTexture(gl, "TEXTURE_2D_ARRAY");
    nearest(gl, "TEXTURE_2D_ARRAY");
    gl.compressedTexImage3D(L, 0, 0x83F0, 4, 4, 2, 0, 16, 1);
    see("two layers", [[0.5, 0.5, 0], [0.5, 0.5, 1]]);
    gl.compressedTexSubImage3D(L, 0, 0, 0, 0, 4, 4, 1, 0x83F0, 8, 9);
    see("another first one", [[0.5, 0.5, 0], [0.5, 0.5, 1]]);
    return result;
  },
  // A texture of one number shows it in all colours, or only as alpha. What comes after it does not.
  "new storage for a texture that had only one number": function (gl) {
    gl.getExtension("WEBGL_compressed_texture_s3tc");
    filling(gl, "uniform sampler2D image; out vec4 o;", "o = texture(image, vec2(0.5));");
    var T = gl.TEXTURE_2D, result = [], ways = {
      texStorage2D: function () { gl.texStorage2D(T, 1, gl.RGBA8, 1, 1); gl.texSubImage2D(T, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([51, 102, 153, 204])); },
      texImage2D: function () { gl.texImage2D(T, 0, gl.RGBA8, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([51, 102, 153, 204])); },
      compressedTexImage2D: function () { gl.compressedTexImage2D(T, 0, 0x83F0, 4, 4, 0, new Uint8Array([0xE0, 0x07, 0xE0, 0x07, 0, 0, 0, 0])); },
      copyTexImage2D: function () { gl.clearColor(0.2, 0.4, 0.6, 0.8); gl.clear(gl.COLOR_BUFFER_BIT); gl.copyTexImage2D(T, 0, gl.RGBA, 0, 0, 1, 1, 0); }
    };
    ["LUMINANCE", "ALPHA"].forEach(function (format) {
      Object.keys(ways).forEach(function (name) {
        newTexture(gl, "TEXTURE_2D");
        nearest(gl, "TEXTURE_2D");
        gl.texImage2D(T, 0, gl[format], 1, 1, 0, gl[format], gl.UNSIGNED_BYTE, new Uint8Array([128]));
        var before = shown(gl);
        ways[name]();
        result.push(format + ", " + name + ": " + before + " and then " + error(gl) + " " + shown(gl));
      });
    });
    return result;
  },

  // ---- reading and drawing at once -----------------------------------------------------------------
  // A page may read from one level while it draws into another, but not from the same one.
  "drawing into a texture that the shader reads": function (gl) {
    var T = gl.TEXTURE_2D, own = newTexture(gl, "TEXTURE_2D"), it = filling(gl, "uniform sampler2D image; uniform sampler2DArray layers; uniform bool second; out vec4 o;", "o = second ? texture(layers, vec3(0.5, 0.5, 1)) : texture(image, vec2(0.5));"), result = [];
    gl.uniform1i(gl.getUniformLocation(it, "layers"), 1);
    gl.texStorage2D(T, 2, gl.RGBA8, 8, 8);
    framebuffer(gl);
    var play = function (label, settings, level) { for (var name in settings) gl.texParameteri(T, gl[name], settings[name]); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, own, level); gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + ": " + error(gl)); };
    play("the same level", { TEXTURE_MIN_FILTER: gl.NEAREST }, 0);
    play("level 1, and only level 0 is read", {}, 1);
    play("level 1, and all are read", { TEXTURE_MIN_FILTER: gl.NEAREST_MIPMAP_NEAREST }, 1);
    play("level 1, and the greatest is 0", { TEXTURE_MAX_LEVEL: 0 }, 1);
    play("level 0, and the first is 1", { TEXTURE_MAX_LEVEL: 1, TEXTURE_BASE_LEVEL: 1 }, 0);
    play("level 1, and the first is 1", {}, 1);
    gl.bindTexture(T, null);
    gl.activeTexture(gl.TEXTURE1);
    var layers = newTexture(gl, "TEXTURE_2D_ARRAY");
    nearest(gl, "TEXTURE_2D_ARRAY");
    gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, 8, 8, 2);
    gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, layers, 0, 0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat("another layer: " + error(gl));
  },
  // A shader needs the right kind of sampler (6.22).
  "drawing: kinds of samplers": function (gl) {
    var T = gl.TEXTURE_2D, result = [], samplers = ["sampler2D", "isampler2D", "usampler2D", "sampler2DShadow"], images = { RGBA8: ["RGBA", "UNSIGNED_BYTE"], R8_SNORM: ["RED", "BYTE"], RGBA16F: ["RGBA", "FLOAT"], SRGB8: ["RGB", "UNSIGNED_BYTE"], RGBA8I: ["RGBA_INTEGER", "BYTE"], R32UI: ["RED_INTEGER", "UNSIGNED_INT"], DEPTH_COMPONENT16: ["DEPTH_COMPONENT", "UNSIGNED_SHORT"], DEPTH24_STENCIL8: ["DEPTH_STENCIL", "UNSIGNED_INT_24_8"] };
    samplers.forEach(function (sampler) {
      filling(gl, "uniform highp " + sampler + " image; out vec4 o;", "o = vec4(texture(image, " + (/Shadow/.test(sampler) ? "vec3(0)" : "vec2(0)") + "));");
      result.push(sampler + ": " + Object.keys(images).map(function (name) {
        newTexture(gl, "TEXTURE_2D");
        nearest(gl, "TEXTURE_2D");
        gl.texImage2D(T, 0, gl[name], 1, 1, 0, gl[images[name][0]], gl[images[name][1]], null);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        var line = name + " " + error(gl);
        gl.texParameteri(T, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        return line + " " + error(gl);
      }).join(", "));
    });
    // The same for other targets, with fewer formats.
    var targets = { "3D": ["TEXTURE_3D", "vec3(0)"], "2DArray": ["TEXTURE_2D_ARRAY", "vec3(0)"], "Cube": ["TEXTURE_CUBE_MAP", "vec3(1)"], "2DArrayShadow": ["TEXTURE_2D_ARRAY", "vec4(0)"], "CubeShadow": ["TEXTURE_CUBE_MAP", "vec4(1)"] };
    Object.keys(targets).forEach(function (kind) {
      var target = targets[kind][0], isCube = target === "TEXTURE_CUBE_MAP";
      (/Shadow/.test(kind) ? [""] : ["", "i", "u"]).forEach(function (numbers) {
        filling(gl, "uniform highp " + numbers + "sampler" + kind + " image; out vec4 o;", "o = vec4(texture(image, " + targets[kind][1] + "));");
        result.push(numbers + "sampler" + kind + ": " + ["RGBA8", "RGBA8I", "R32UI", "DEPTH_COMPONENT16"].filter(function (name) { return kind !== "3D" || name !== "DEPTH_COMPONENT16"; }).map(function (name) {
          newTexture(gl, target);
          nearest(gl, target);
          if (isCube) gl.texStorage2D(gl[target], 1, gl[name], 1, 1); else gl.texStorage3D(gl[target], 1, gl[name], 1, 1, 1);
          gl.drawArrays(gl.TRIANGLES, 0, 3);
          var line = name + " " + error(gl);
          gl.texParameteri(gl[target], gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
          gl.drawArrays(gl.TRIANGLES, 0, 3);
          return line + " " + error(gl);
        }).join(", "));
      });
    });
    filling(gl, "uniform highp sampler2DShadow image; out vec4 o;", "o = vec4(texture(image, vec3(0)));");
    // A texture that is not complete is checked as well.
    newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(T, 0, gl.RGBA8, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push("not complete: " + error(gl));
    gl.drawArrays(gl.TRIANGLES, 0, 0);
    return result.concat("no vertices: " + error(gl));
  },
  "bindTexture: one target for life": function (gl) {
    var targets = ["TEXTURE_2D", "TEXTURE_CUBE_MAP", "TEXTURE_3D", "TEXTURE_2D_ARRAY"], result = [];
    targets.forEach(function (first) { var it = newTexture(gl, first); result.push(first + ": " + targets.map(function (second) { gl.bindTexture(gl[second], it); return second + " " + error(gl); }).join(", ") + " " + (gl.getParameter(gl[first.replace("TEXTURE_", "TEXTURE_BINDING_")]) === it)); });
    return result;
  }
});
