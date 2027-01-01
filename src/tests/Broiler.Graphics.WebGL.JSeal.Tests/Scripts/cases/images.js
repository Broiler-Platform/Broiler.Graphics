// Images, canvases and ImageData as the source of a texture (WebGL 1.0, 5.14.8). Whoever runs these cases supplies:
//
//   imageData(width, height, bytes)   an ImageData
//   paint(width, height, bytes)       a canvas with a 2D context and these pixels
//   image(name)                       an <img>. It has one of the pictures of images.json. "foreign" comes from another
//                                     origin, "broken" is no picture, "loading" never arrives, and "empty" has no source
//
// A 2D canvas multiplies colours with alpha and back, and loses something on the way. So its pixels here are opaque. And
// drivers turn a few numbers of five bits into bytes in different ways, such as 3 into 24 or 25. None of those is here.

var COLOURS = [51, 102, 153, 204, 255, 128, 64, 128, 10, 20, 33, 0, 200, 100, 50, 255];
var OPAQUE = [51, 102, 153, 255, 255, 128, 64, 255, 10, 20, 33, 255, 200, 100, 50, 255];

// The four texels of a texture of 2 x 2, as a shader sees them. The first one is the one at the bottom left.
function quarters(gl) {
  sharp(gl);
  var code = error(gl);
  gl.clear(gl.COLOR_BUFFER_BIT);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  return code + " " + [[1, 1], [6, 1], [1, 6], [6, 6]].map(function (at) { return pixel(gl, at[0], at[1]).join(); }).join(" ");
}

// What four colours of other spaces are in sRGB, calculated from the definitions of CSS Color 4. In the second list, the
// colours were divided by an alpha of 0.6 before. Chromium leaves this to the graphics card, which has fewer digits.
var FULL = {
  "srgb": "153,0,0 0,102,0 51,102,153 153,128,51", "display-p3": "168,0,0 0,104,0 27,104,157 158,127,30",
  "srgb-linear": "203,0,0 0,170,0 124,170,203 203,188,124", "display-p3-linear": "223,0,0 0,173,0 110,171,207 207,187,114"
};
var DIVIDED = {
  "srgb": "255,0,0 0,170,0 85,170,255 255,213,85", "display-p3": "255,0,0 0,173,0 40,172,255 255,211,46",
  "srgb-linear": "255,0,0 0,213,0 156,213,255 255,236,156", "display-p3-linear": "255,0,0 0,217,0 139,215,255 255,235,144"
};

// Says "near" if no number is more than three steps away from what it should be.
function near(answer, expected) {
  var colours = answer.split(" ").slice(1), isNear = expected.split(" ").every(function (colour, i) {
    return colour.split(",").every(function (value, channel) { return Math.abs(value - colours[i].split(",")[channel]) <= 3; });
  });
  return isNear ? answer.split(" ")[0] + " near" : answer + " and not " + expected;
}

var FORMATS = [["RGBA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_BYTE"], ["LUMINANCE", "UNSIGNED_BYTE"], ["LUMINANCE_ALPHA", "UNSIGNED_BYTE"], ["ALPHA", "UNSIGNED_BYTE"],
  ["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"], ["RGBA", "UNSIGNED_SHORT_5_5_5_1"]];

// What becomes of a source in every format, with and without turning it over and multiplying with alpha.
function unpacked(gl, source, formats) {
  painter(gl);
  var T = gl.TEXTURE_2D, result = [];
  gl.bindTexture(T, gl.createTexture());
  formats.forEach(function (it) {
    [[0, 0], [1, 0], [0, 1]].forEach(function (flags) {
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, flags[0]);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, flags[1]);
      gl.texImage2D(T, 0, gl[it[0]], gl[it[0]], gl[it[1]], source);
      result.push(it[0] + " " + it[1] + (flags[0] ? " turned" : "") + (flags[1] ? " multiplied" : "") + ": " + quarters(gl));
    });
  });
  return result;
}

Object.assign(cases, {
  "texImage2D: ImageData in every format": function (gl) { return unpacked(gl, imageData(2, 2, COLOURS), FORMATS); },
  "texImage2D: an image in every format": function (gl) { return unpacked(gl, image("colours"), FORMATS); },
  "texImage2D: a canvas in every format": function (gl) { return unpacked(gl, paint(2, 2, OPAQUE), FORMATS); },
  "texImage2D: images without colours, without alpha and with a palette": function (gl) {
    return ["opaque", "grey", "greyAlpha", "palette"].reduce(function (all, name) { return all.concat([name], unpacked(gl, image(name), FORMATS.slice(0, 4))); }, []);
  },
  "texImage2D: an image in floating-point numbers": function (gl) {
    gl.getExtension("OES_texture_float");
    gl.getExtension("OES_texture_half_float");
    // A half has no name on the context itself.
    gl.HALF = 0x8D61;
    var formats = [["RGBA", "FLOAT"], ["RGB", "FLOAT"], ["LUMINANCE", "FLOAT"], ["LUMINANCE_ALPHA", "FLOAT"], ["ALPHA", "FLOAT"], ["RGBA", "HALF"], ["RGB", "HALF"], ["LUMINANCE_ALPHA", "HALF"]];
    return unpacked(gl, image("colours"), formats).concat(unpacked(gl, imageData(2, 2, COLOURS), formats));
  },
  "texImage2D: the picture decides the size": function (gl) {
    var T = gl.TEXTURE_2D, own = texture(gl);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 8);
    return [image("wide"), paint(5, 3, repeat("9", 60).split("").map(Number)), imageData(1, 4, repeat("7", 16).split("").map(Number))].map(function (source) {
      gl.texImage2D(T, 0, gl.RGB, gl.RGB, gl.UNSIGNED_BYTE, source);
      var seen = [error(gl)];
      framebuffer(gl, own);
      // A part that just fits says how large it is.
      for (var side = 1; side <= 6; side++) {
        gl.texSubImage2D(T, 0, side - 1, 0, 1, 1, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(4)); seen.push(error(gl));
        gl.texSubImage2D(T, 0, 0, side - 1, 1, 1, gl.RGB, gl.UNSIGNED_BYTE, new Uint8Array(4)); seen.push(error(gl));
      }
      return seen.join();
    });
  },
  "texImage2D: a canvas with WebGL": function (gl) {
    painter(gl);
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
    return [[{}, 0.2, 0.4, 0.2, 0.8], [{ premultipliedAlpha: false }, 1, 0.4, 0.2, 0.2], [{ alpha: false }, 1, 0.4, 0.2, 0.6]].map(function (it) {
      var other = newContext(it[0], 2, 2);
      other.clearColor(it[1], it[2], it[3], it[4]);
      other.clear(other.COLOR_BUFFER_BIT);
      return [0, 1].map(function (multiplies) {
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, multiplies);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, other.canvas);
        return quarters(gl);
      }).join(" | ");
    });
  },
  "texImage2D: other colour spaces": function (gl) {
    painter(gl);
    var T = gl.TEXTURE_2D, result = [], more = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 1, 2, 3, 255];
    gl.bindTexture(T, gl.createTexture());
    ["srgb", "srgb-linear", "display-p3", "display-p3-linear"].forEach(function (space) {
      gl.unpackColorSpace = space;
      [OPAQUE, more, COLOURS].forEach(function (bytes) {
        gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, imageData(2, 2, bytes));
        result.push(gl.unpackColorSpace + ": " + quarters(gl));
      });
    });
    return result;
  },
  "texImage2D: a canvas with another colour space": function (gl) {
    painter(gl);
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
    return [[{}, 1, FULL], [{}, 0.6, DIVIDED], [{ alpha: false }, 0.6, FULL], [{ premultipliedAlpha: false }, 0.6, FULL]].reduce(function (result, it) {
      var other = newContext(it[0], 2, 2), fill = function () {
        other.enable(other.SCISSOR_TEST);
        [[0.2, 0.4, 0.6], [0.6, 0.5, 0.2], [0.6, 0, 0], [0, 0.4, 0]].forEach(function (colour, i) {
          other.scissor(i % 2, i >> 1, 1, 1);
          other.clearColor(colour[0], colour[1], colour[2], it[1]);
          other.clear(other.COLOR_BUFFER_BIT);
        });
      };
      Object.keys(it[2]).forEach(function (space) {
        // A change empties the drawing buffer. What is drawn into it then stays as it is, and only looks different.
        fill();
        other.drawingBufferColorSpace = space;
        var line = space + " " + pixel(other, 0, 0).join() + " " + error(other);
        fill();
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, other.canvas);
        result.push(line + " " + pixel(other, 0, 0).join() + " | " + near(quarters(gl), it[2][space]));
      });
      return result;
    }, []);
  },
  "another colour space while a framebuffer of the page is bound": function (gl) {
    var own = texture(gl, 4, 4), result = [];
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var it = framebuffer(gl, own);
    gl.clearColor(0.2, 0.4, 0.6, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawingBufferColorSpace = "display-p3";
    result.push("its own " + pixel(gl, 1, 1).join() + " " + error(gl));
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    result.push("the other " + pixel(gl, 1, 1).join() + " " + error(gl));

    // Without an attachment, nobody can clear it.
    gl.bindFramebuffer(gl.FRAMEBUFFER, it);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, null, 0);
    gl.drawingBufferColorSpace = "srgb";
    return result.concat(error(gl));
  },
  "texImage2D: the sides of a cube from images": function (gl) {
    var it = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_CUBE_MAP, it);
    var codes = [];
    for (var i = 0; i < 6; i++) { gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X + i, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, i % 2 ? image("colours") : imageData(2, 2, COLOURS)); codes.push(error(gl)); }
    gl.texImage2D(gl.TEXTURE_CUBE_MAP_NEGATIVE_X, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image("wide"));
    codes.push("not a square " + error(gl));
    gl.texImage2D(gl.TEXTURE_CUBE_MAP, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image("colours"));
    return codes.concat("no side " + error(gl));
  },
  "texSubImage2D: a part from images": function (gl) {
    painter(gl);
    var T = gl.TEXTURE_2D, sources = { data: imageData(2, 2, COLOURS), image: image("colours"), canvas: paint(2, 2, OPAQUE) };
    return Object.keys(sources).map(function (name) {
      texture(gl, 4, 4);
      gl.texSubImage2D(T, 0, 1, 2, gl.RGBA, gl.UNSIGNED_BYTE, sources[name]);
      var code = error(gl);
      sharp(gl);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return name + " " + code + " " + [[1, 1], [3, 5], [5, 5], [3, 7], [5, 7], [7, 7]].map(function (at) { return pixel(gl, at[0], at[1]).join(); }).join(" ");
    });
  },
  "texSubImage2D: a part from images that is wrong": function (gl) {
    var T = gl.TEXTURE_2D, U = gl.UNSIGNED_BYTE, source = image("colours");
    texture(gl, 4, 4);
    var result = each(gl, "texSubImage2D", {
      fits: [T, 0, 2, 2, gl.RGBA, U, source], "too far right": [T, 0, 3, 0, gl.RGBA, U, source], "too far up": [T, 0, 0, 3, gl.RGBA, U, source], "left of it": [T, 0, -1, 0, gl.RGBA, U, source],
      "another format": [T, 0, 0, 0, gl.RGB, U, source], "another type": [T, 0, 0, 0, gl.RGBA, gl.UNSIGNED_SHORT_4_4_4_4, source], "no image there": [T, 1, 0, 0, gl.RGBA, U, source],
      "level -1": [T, -1, 0, 0, gl.RGBA, U, source], "no such target": [1, 0, 0, 0, gl.RGBA, U, source], "no such format": [T, 0, 0, 0, 1, U, source], "no such type": [T, 0, 0, 0, gl.RGBA, 1, source],
      broken: [T, 0, 0, 0, gl.RGBA, U, image("broken")], empty: [T, 0, 0, 0, gl.RGBA, U, image("empty")], loading: [T, 0, 0, 0, gl.RGBA, U, image("loading")],
    });
    gl.bindTexture(T, null);
    return result.concat(each(gl, "texSubImage2D", { "no texture": [T, 0, 0, 0, gl.RGBA, U, source], "no texture, and broken": [T, 0, 0, 0, gl.RGBA, U, image("broken")] }));
  },
  "texImage2D: images that are wrong": function (gl) {
    var T = gl.TEXTURE_2D, U = gl.UNSIGNED_BYTE, source = image("colours");
    gl.getExtension("WEBGL_depth_texture");
    gl.getExtension("WEBGL_compressed_texture_s3tc");
    texture(gl);
    var result = each(gl, "texImage2D", {
      good: [T, 0, gl.RGBA, gl.RGBA, U, source], "level 1": [T, 1, gl.RGBA, gl.RGBA, U, source], "level 1 of a wide one": [T, 1, gl.RGBA, gl.RGBA, U, image("wide")], "level -1": [T, -1, gl.RGBA, gl.RGBA, U, source], "level 99": [T, 99, gl.RGBA, gl.RGBA, U, source],
      "no such target": [1, 0, gl.RGBA, gl.RGBA, U, source], "no such internal format": [T, 0, 1, gl.RGBA, U, source], "another internal format": [T, 0, gl.RGB, gl.RGBA, U, source], "no such format": [T, 0, gl.RGBA, 1, U, source],
      "no such type": [T, 0, gl.RGBA, gl.RGBA, 1, source], "a type that does not go with it": [T, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_SHORT_5_6_5, source], "a type without its extension": [T, 0, gl.RGBA, gl.RGBA, gl.FLOAT, source],
      depths: [T, 0, gl.DEPTH_COMPONENT, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT, source], "compressed": [T, 0, 0x83F0, 0x83F0, U, source],
      broken: [T, 0, gl.RGBA, gl.RGBA, U, image("broken")], empty: [T, 0, gl.RGBA, gl.RGBA, U, image("empty")], loading: [T, 0, gl.RGBA, gl.RGBA, U, image("loading")],
      "a canvas without an area": [T, 0, gl.RGBA, gl.RGBA, U, paint(0, 0, [])], "a canvas without a height": [T, 0, gl.RGBA, gl.RGBA, U, paint(4, 0, [])],
      "broken, and no such target": [1, 0, gl.RGBA, gl.RGBA, U, image("broken")], "broken, and no such format": [T, 0, gl.RGBA, 1, U, image("broken")],
    });
    gl.bindTexture(T, null);
    return result.concat(each(gl, "texImage2D", { "no texture": [T, 0, gl.RGBA, gl.RGBA, U, source], "no texture, and broken": [T, 0, gl.RGBA, gl.RGBA, U, image("broken")] }));
  },
  "texImage2D: what is no image": function (gl) {
    var T = gl.TEXTURE_2D, U = gl.UNSIGNED_BYTE;
    texture(gl);
    var use = function (value) { return thrown(function () { gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, U, value); }) + " " + error(gl); };
    var part = function (value) { return thrown(function () { gl.texSubImage2D(T, 0, 0, 0, gl.RGBA, U, value); }) + " " + error(gl); };
    return [null, undefined, 1, "colours", {}, [], new Uint8Array(16), new ArrayBuffer(16), gl, gl.createTexture(), function () {}, { width: 1, height: 1, data: new Uint8ClampedArray(4) }].map(function (value) { return use(value) + ", " + part(value); });
  },
  "texImage2D: pixels of another origin": function (gl) {
    var T = gl.TEXTURE_2D, U = gl.UNSIGNED_BYTE;
    texture(gl, 2, 2);
    var it = image("foreign");
    return [
      thrown(function () { gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, U, it); }), thrown(function () { gl.texSubImage2D(T, 0, 0, 0, gl.RGBA, U, it); }),
      // It comes before everything else that is wrong.
      thrown(function () { gl.texImage2D(1, -1, 1, 1, 1, it); }), thrown(function () { gl.bindTexture(T, null); gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, U, it); }), error(gl),
    ];
  },
  "texImage2D: images in a lost context": function (gl) {
    var T = gl.TEXTURE_2D, U = gl.UNSIGNED_BYTE;
    texture(gl, 2, 2);
    gl.getExtension("WEBGL_lose_context").loseContext();
    var result = [error(gl)];
    [image("colours"), image("broken"), image("foreign"), imageData(2, 2, COLOURS), {}].forEach(function (value) { result.push(thrown(function () { gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, U, value); }) + " " + error(gl)); });
    return result;
  },
});
