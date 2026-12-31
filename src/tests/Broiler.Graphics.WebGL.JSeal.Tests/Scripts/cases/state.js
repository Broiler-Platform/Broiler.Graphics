// What a page sets in a context, and what it reads back (M3-2, M3-9).

Object.assign(cases, {
  "stencilMask: only some of the bits are written": function (gl) {
    ready(gl);
    gl.enable(gl.STENCIL_TEST);
    // Which value the stencil buffer has now.
    var find = function () {
      for (var i = 0; i < 256; i++) {
        gl.stencilFunc(gl.EQUAL, i, 0xFF);
        gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        if (pixel(gl, 3, 3)[3]) return i.toString(16);
      }
    };
    var write = function (value) { gl.stencilFunc(gl.ALWAYS, value, 0xFF); gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE); gl.drawArrays(gl.TRIANGLES, 0, 3); };
    var result = [find()];
    gl.stencilMask(0x0F);
    write(0x55);
    result.push("lower half " + find());
    gl.stencilMaskSeparate(gl.FRONT, 0xF0);
    gl.stencilMaskSeparate(gl.BACK, 0xF0);
    write(0xAA);
    result.push("upper half " + find());

    // Clearing keeps to the mask of the front.
    gl.disable(gl.STENCIL_TEST);
    gl.stencilMaskSeparate(gl.FRONT, 0x42);
    gl.clearStencil(0xFF);
    gl.clear(gl.STENCIL_BUFFER_BIT);
    gl.stencilMask(0xFF);
    gl.enable(gl.STENCIL_TEST);
    result.push("two bits " + find());
    gl.stencilMaskSeparate(gl.FRONT_AND_BACK, 0);
    write(0);
    return result.concat("none " + find(), error(gl));
  },
  "scissor: everything at the beginning": function (gl) {
    gl.enable(gl.SCISSOR_TEST);
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    return [pixel(gl, 0, 0).join(), pixel(gl, 7, 7).join(), show(gl.getParameter(gl.SCISSOR_BOX)), error(gl)];
  },
  "getParameter: everything at the beginning": function (gl) {
    // Limits and names differ from one implementation to the next.
    var own = ["ALIASED_LINE_WIDTH_RANGE", "ALIASED_POINT_SIZE_RANGE", "MAX_COMBINED_TEXTURE_IMAGE_UNITS", "MAX_CUBE_MAP_TEXTURE_SIZE", "MAX_FRAGMENT_UNIFORM_VECTORS", "MAX_RENDERBUFFER_SIZE",
      "MAX_TEXTURE_IMAGE_UNITS", "MAX_TEXTURE_SIZE", "MAX_VARYING_VECTORS", "MAX_VERTEX_TEXTURE_IMAGE_UNITS", "MAX_VERTEX_UNIFORM_VECTORS", "MAX_VIEWPORT_DIMS", "SUBPIXEL_BITS", "VENDOR", "RENDERER",
      "VERSION", "SHADING_LANGUAGE_VERSION"];
    var result = [];
    Object.keys(WebGLRenderingContext.prototype).sort().forEach(function (name) {
      if (typeof WebGLRenderingContext[name] !== "number") return;
      var answer = gl.getParameter(gl[name]), code = error(gl);
      if (code === "ok") result.push(name + " " + (own.indexOf(name) >= 0 ? typeof answer + (answer.length > 2 || answer.length === undefined ? "" : " " + show(answer).split("(")[0]) : show(answer)));
    });
    return result;
  },
  "getParameter: the least that every implementation has": function (gl) {
    return [gl.getParameter(gl.MAX_VERTEX_ATTRIBS) >= 8, gl.getParameter(gl.MAX_VERTEX_UNIFORM_VECTORS) >= 128, gl.getParameter(gl.MAX_VARYING_VECTORS) >= 8, gl.getParameter(gl.MAX_COMBINED_TEXTURE_IMAGE_UNITS) >= 8,
      gl.getParameter(gl.MAX_VERTEX_TEXTURE_IMAGE_UNITS) >= 0, gl.getParameter(gl.MAX_TEXTURE_IMAGE_UNITS) >= 8, gl.getParameter(gl.MAX_FRAGMENT_UNIFORM_VECTORS) >= 16, gl.getParameter(gl.MAX_CUBE_MAP_TEXTURE_SIZE) >= 16,
      gl.getParameter(gl.MAX_RENDERBUFFER_SIZE) >= 1, gl.getParameter(gl.MAX_TEXTURE_SIZE) >= 64, gl.getParameter(gl.ALIASED_LINE_WIDTH_RANGE)[1] >= 1, gl.getParameter(gl.ALIASED_POINT_SIZE_RANGE)[1] >= 1,
      gl.getParameter(gl.VERSION).indexOf("WebGL 1.0"), gl.getParameter(gl.SHADING_LANGUAGE_VERSION).indexOf("WebGL GLSL ES 1.0"), gl.getParameter(gl.SUBPIXEL_BITS) >= 4];
  },
  "getParameter: a wrong name": function (gl) {
    return each(gl, "getParameter", { zero: [0], one: [1], extensions: [0x1F03], constant: [gl.TRIANGLE_FAN], "a framebuffer's": [0x8CA8], "OpenGL ES 3": [0x821B] });
  },
  // A page can change the array that it gets, and nothing else changes with it.
  "getParameter: arrays are copies": function (gl) {
    gl.viewport(1, 2, 3, 4);
    var first = gl.getParameter(gl.VIEWPORT);
    first[0] = 99;
    return [show(gl.getParameter(gl.VIEWPORT)), first === gl.getParameter(gl.VIEWPORT), Array.isArray(gl.getParameter(gl.COLOR_WRITEMASK))];
  },
  "getParameter: the same object each time": function (gl) {
    var it = gl.createBuffer();
    it.mine = "still here";
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    return [gl.getParameter(gl.ARRAY_BUFFER_BINDING) === it, gl.getParameter(gl.ARRAY_BUFFER_BINDING).mine];
  },

  "enable: every capability": function (gl) {
    var result = [];
    ["BLEND", "CULL_FACE", "DEPTH_TEST", "DITHER", "POLYGON_OFFSET_FILL", "SAMPLE_ALPHA_TO_COVERAGE", "SAMPLE_COVERAGE", "SCISSOR_TEST", "STENCIL_TEST"].forEach(function (name) {
      var before = gl.isEnabled(gl[name]);
      gl.enable(gl[name]);
      var on = gl.isEnabled(gl[name]), too = gl.getParameter(gl[name]);
      gl.disable(gl[name]);
      result.push([name, before, on, too, gl.isEnabled(gl[name])].join(" "));
    });
    return result.concat(error(gl));
  },
  "enable: a wrong name": function (gl) {
    var bad = { zero: [0], "a type": [gl.FLOAT], texture: [gl.TEXTURE_2D], "OpenGL ES 3": [0x8D69] };
    return [].concat(each(gl, "enable", bad), each(gl, "disable", bad), each(gl, "isEnabled", bad));
  },

  "blendColor: is kept between 0 and 1": function (gl) {
    gl.blendColor(0.25, -1, 2, NaN);
    return [show(gl.getParameter(gl.BLEND_COLOR)), error(gl)];
  },
  "clearColor: is kept as it is": function (gl) {
    gl.clearColor(0.25, -1, 2, NaN);
    return [show(gl.getParameter(gl.COLOR_CLEAR_VALUE)), error(gl)];
  },
  "clearDepth: is kept between 0 and 1": function (gl) {
    return [0.5, -1, 2, NaN].map(function (value) { gl.clearDepth(value); return gl.getParameter(gl.DEPTH_CLEAR_VALUE); }).concat(error(gl));
  },
  "clearStencil: any number": function (gl) {
    return [5, -1, 1000].map(function (value) { gl.clearStencil(value); return gl.getParameter(gl.STENCIL_CLEAR_VALUE); }).concat(error(gl));
  },
  "blendEquation: every one": function (gl) {
    return ["FUNC_ADD", "FUNC_SUBTRACT", "FUNC_REVERSE_SUBTRACT"].map(function (name) {
      gl.blendEquation(gl[name]);
      return [name, gl.getParameter(gl.BLEND_EQUATION_RGB) === gl[name], gl.getParameter(gl.BLEND_EQUATION_ALPHA) === gl[name]].join(" ");
    }).concat(each(gl, "blendEquation", { min: [0x8007], max: [0x8008], zero: [0] }));
  },
  "blendEquationSeparate: one for colours and one for alpha": function (gl) {
    gl.blendEquationSeparate(gl.FUNC_SUBTRACT, gl.FUNC_REVERSE_SUBTRACT);
    return [gl.getParameter(gl.BLEND_EQUATION_RGB), gl.getParameter(gl.BLEND_EQUATION_ALPHA)].concat(each(gl, "blendEquationSeparate", { first: [0, gl.FUNC_ADD], second: [gl.FUNC_ADD, 0], min: [0x8007, gl.FUNC_ADD] }),
      gl.getParameter(gl.BLEND_EQUATION_RGB));
  },
  "blendFunc: sets all four": function (gl) {
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    return ["BLEND_SRC_RGB", "BLEND_DST_RGB", "BLEND_SRC_ALPHA", "BLEND_DST_ALPHA"].map(function (name) { return gl.getParameter(gl[name]); }).concat(
      each(gl, "blendFunc", { source: [0x500, gl.ONE], target: [gl.ONE, 0x500], "saturate as target": [gl.ONE, gl.SRC_ALPHA_SATURATE], "saturate as source": [gl.SRC_ALPHA_SATURATE, gl.ONE] }));
  },
  // Some interfaces below OpenGL have one constant for both (6.15).
  "blendFunc: constant colour with constant alpha": function (gl) {
    var colours = [gl.CONSTANT_COLOR, gl.ONE_MINUS_CONSTANT_COLOR], alphas = [gl.CONSTANT_ALPHA, gl.ONE_MINUS_CONSTANT_ALPHA], result = [];
    colours.forEach(function (colour) {
      alphas.forEach(function (alpha) {
        gl.blendFunc(colour, alpha);
        result.push(error(gl));
        gl.blendFunc(alpha, colour);
        result.push(error(gl));
      });
      gl.blendFunc(colour, colour);
      result.push(error(gl));
    });
    gl.blendFunc(gl.CONSTANT_COLOR, 0x500);
    return result.concat(error(gl), gl.getParameter(gl.BLEND_SRC_RGB), gl.getParameter(gl.BLEND_DST_RGB));
  },
  "blendFuncSeparate: four factors": function (gl) {
    gl.blendFuncSeparate(gl.ONE, gl.ZERO, gl.DST_COLOR, gl.SRC_COLOR);
    return ["BLEND_SRC_RGB", "BLEND_DST_RGB", "BLEND_SRC_ALPHA", "BLEND_DST_ALPHA"].map(function (name) { return gl.getParameter(gl[name]); }).concat(each(gl, "blendFuncSeparate", {
      first: [0x500, 1, 1, 1], second: [1, 0x500, 1, 1], third: [1, 1, 0x500, 1], fourth: [1, 1, 1, 0x500], "constants for colours": [gl.CONSTANT_COLOR, gl.CONSTANT_ALPHA, 1, 1],
      "constants for alpha": [1, 1, gl.CONSTANT_COLOR, gl.CONSTANT_ALPHA], "constants across": [gl.CONSTANT_COLOR, 1, 1, gl.CONSTANT_ALPHA], "constants and a wrong one": [gl.CONSTANT_COLOR, gl.CONSTANT_ALPHA, 0x500, 1]
    }));
  },
  "colorMask: takes anything for true or false": function (gl) {
    gl.colorMask(false, 1, "", {});
    return [show(gl.getParameter(gl.COLOR_WRITEMASK)), error(gl)];
  },
  "depthMask: on and off": function (gl) {
    gl.depthMask(0);
    var off = gl.getParameter(gl.DEPTH_WRITEMASK);
    gl.depthMask(true);
    return [off, gl.getParameter(gl.DEPTH_WRITEMASK), error(gl)];
  },
  "cullFace: every side": function (gl) {
    return ["FRONT", "FRONT_AND_BACK", "BACK"].map(function (name) { gl.cullFace(gl[name]); return gl.getParameter(gl.CULL_FACE_MODE) === gl[name]; }).concat(each(gl, "cullFace", { zero: [0], left: [0x0406] }));
  },
  "frontFace: both ways round": function (gl) {
    return ["CW", "CCW"].map(function (name) { gl.frontFace(gl[name]); return gl.getParameter(gl.FRONT_FACE) === gl[name]; }).concat(each(gl, "frontFace", { front: [gl.FRONT] }));
  },
  "depthFunc: every comparison": function (gl) {
    return ["NEVER", "LESS", "EQUAL", "LEQUAL", "GREATER", "NOTEQUAL", "GEQUAL", "ALWAYS"].map(function (name) { gl.depthFunc(gl[name]); return gl.getParameter(gl.DEPTH_FUNC) === gl[name]; })
      .concat(each(gl, "depthFunc", { before: [0x01FF], after: [0x0208] }));
  },
  // The near plane must not lie behind the far one (6.14).
  "depthRange: near and far": function (gl) {
    var result = [[0.25, 0.75], [-1, 2], [0.5, 0.5], [NaN, 0.5]].map(function (range) { gl.depthRange(range[0], range[1]); return error(gl) + " " + show(gl.getParameter(gl.DEPTH_RANGE)); });
    return result.concat(each(gl, "depthRange", { behind: [0.5, 0.25], "behind and too large": [3, 2] }), show(gl.getParameter(gl.DEPTH_RANGE)));
  },
  "hint: for mipmaps": function (gl) {
    return ["FASTEST", "NICEST", "DONT_CARE"].map(function (name) { gl.hint(gl.GENERATE_MIPMAP_HINT, gl[name]); return gl.getParameter(gl.GENERATE_MIPMAP_HINT) === gl[name]; })
      .concat(each(gl, "hint", { target: [0, gl.NICEST], mode: [gl.GENERATE_MIPMAP_HINT, 0], "of an extension": [0x8B8B, gl.NICEST] }));
  },
  // It has to be a number above 0 (6.30).
  "lineWidth: any width above 0": function (gl) {
    return [2, 0.5, Infinity].map(function (width) { gl.lineWidth(width); return String(gl.getParameter(gl.LINE_WIDTH)); }).concat(each(gl, "lineWidth", { zero: [0], negative: [-1], none: [NaN] }), String(gl.getParameter(gl.LINE_WIDTH)));
  },
  "polygonOffset: two numbers": function (gl) {
    gl.polygonOffset(1.5, -2);
    return [gl.getParameter(gl.POLYGON_OFFSET_FACTOR), gl.getParameter(gl.POLYGON_OFFSET_UNITS), error(gl)];
  },
  "sampleCoverage: is kept between 0 and 1": function (gl) {
    return [[0.5, true], [2, false], [-1, true]].map(function (it) { gl.sampleCoverage(it[0], it[1]); return gl.getParameter(gl.SAMPLE_COVERAGE_VALUE) + " " + gl.getParameter(gl.SAMPLE_COVERAGE_INVERT); }).concat(error(gl));
  },
  "pixelStorei: every parameter": function (gl) {
    var result = [];
    [1, 2, 4, 8].forEach(function (value) {
      gl.pixelStorei(gl.PACK_ALIGNMENT, value);
      gl.pixelStorei(gl.UNPACK_ALIGNMENT, value);
      result.push(gl.getParameter(gl.PACK_ALIGNMENT) + " " + gl.getParameter(gl.UNPACK_ALIGNMENT));
    });
    [1, 0, -5, true].forEach(function (value) {
      gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, value);
      gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, value);
      result.push(gl.getParameter(gl.UNPACK_FLIP_Y_WEBGL) + " " + gl.getParameter(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL));
    });
    [gl.NONE, gl.BROWSER_DEFAULT_WEBGL].forEach(function (value) {
      gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, value);
      result.push(gl.getParameter(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL) === value);
    });
    return result.concat(error(gl), each(gl, "pixelStorei", { name: [0, 1], "row length": [0x0CF2, 1], pack: [gl.PACK_ALIGNMENT, 3], unpack: [gl.UNPACK_ALIGNMENT, 0], colours: [gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, 5] }));
  },
  "scissor: a box": function (gl) {
    gl.scissor(-1, 2, 30000, 0);
    return [show(gl.getParameter(gl.SCISSOR_BOX)), error(gl)].concat(each(gl, "scissor", { width: [0, 0, -1, 1], height: [0, 0, 1, -1] }), show(gl.getParameter(gl.SCISSOR_BOX)));
  },
  "viewport: a box": function (gl) {
    gl.viewport(-1, 2, 30, 0);
    return [show(gl.getParameter(gl.VIEWPORT)), error(gl)].concat(each(gl, "viewport", { width: [0, 0, -1, 1], height: [0, 0, 1, -1] }), show(gl.getParameter(gl.VIEWPORT)));
  },
  "viewport: no larger than the driver allows": function (gl) {
    gl.viewport(0, 0, 2147483647, 2147483647);
    var box = gl.getParameter(gl.VIEWPORT), limit = gl.getParameter(gl.MAX_VIEWPORT_DIMS);
    return [box[2] === limit[0], box[3] === limit[1], error(gl)];
  },
  "stencilFunc: both sides": function (gl) {
    gl.stencilFunc(gl.LESS, 5, 0xF0);
    var names = ["STENCIL_FUNC", "STENCIL_REF", "STENCIL_VALUE_MASK", "STENCIL_BACK_FUNC", "STENCIL_BACK_REF", "STENCIL_BACK_VALUE_MASK"];
    var read = function () { return names.map(function (name) { return gl.getParameter(gl[name]); }).join(); };
    var result = [read()];
    gl.stencilFuncSeparate(gl.BACK, gl.GREATER, 6, -1);
    result.push(read());
    gl.stencilFunc(gl.ALWAYS, -5, 0);
    result.push(read());
    gl.stencilFunc(gl.ALWAYS, 1000, 0);
    return result.concat(read(), error(gl), each(gl, "stencilFunc", { func: [0, 0, 0] }), each(gl, "stencilFuncSeparate", { face: [0, gl.ALWAYS, 0, 0], func: [gl.FRONT, 0, 0, 0] }));
  },
  "stencilMask: both sides": function (gl) {
    gl.stencilMask(0x0F);
    var result = [gl.getParameter(gl.STENCIL_WRITEMASK), gl.getParameter(gl.STENCIL_BACK_WRITEMASK)];
    gl.stencilMaskSeparate(gl.FRONT, -1);
    return result.concat(gl.getParameter(gl.STENCIL_WRITEMASK), gl.getParameter(gl.STENCIL_BACK_WRITEMASK), error(gl), each(gl, "stencilMaskSeparate", { face: [0, 0] }));
  },
  "stencilOp: both sides": function (gl) {
    var names = ["STENCIL_FAIL", "STENCIL_PASS_DEPTH_FAIL", "STENCIL_PASS_DEPTH_PASS", "STENCIL_BACK_FAIL", "STENCIL_BACK_PASS_DEPTH_FAIL", "STENCIL_BACK_PASS_DEPTH_PASS"];
    var read = function () { return names.map(function (name) { return gl.getParameter(gl[name]); }).join(); };
    gl.stencilOp(gl.ZERO, gl.INCR, gl.DECR_WRAP);
    var result = [read()];
    gl.stencilOpSeparate(gl.BACK, gl.REPLACE, gl.INVERT, gl.INCR_WRAP);
    return result.concat(read(), error(gl), each(gl, "stencilOp", { first: [1, 0, 0], second: [0, 1, 0], third: [0, 0, 1] }), each(gl, "stencilOpSeparate", { face: [0, 0, 0, 0], action: [gl.FRONT, 0, 0, 1] }), read());
  },
  "flush: and finish": function (gl) { return [gl.flush(), gl.finish(), error(gl)]; },

  // ---- what it does to pixels --------------------------------------------------------------------------------

  "blendFunc: mixes what is there with what comes": function (gl) {
    var it = ready(gl), location = gl.getUniformLocation(it, "colour"), result = [];
    var mix = function (label, change) {
      gl.disable(gl.BLEND);
      gl.uniform4f(location, 0.4, 0.4, 0.4, 0.4);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.enable(gl.BLEND);
      change();
      gl.uniform4f(location, 0.2, 0.6, 1, 0.8);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      result.push(label + " " + pixel(gl, 4, 4).join());
    };
    gl.blendColor(0.6, 0.6, 0.6, 0.2);
    mix("add", function () { gl.blendFunc(gl.ONE, gl.ONE); });
    mix("subtract", function () { gl.blendEquation(gl.FUNC_SUBTRACT); });
    mix("the other way", function () { gl.blendEquation(gl.FUNC_REVERSE_SUBTRACT); });
    mix("keep", function () { gl.blendEquation(gl.FUNC_ADD); gl.blendFunc(gl.ZERO, gl.ONE); });
    mix("constant", function () { gl.blendFunc(gl.CONSTANT_COLOR, gl.ZERO); });
    mix("separate", function () { gl.blendFuncSeparate(gl.ZERO, gl.ONE, gl.ONE, gl.ZERO); });
    return result.concat(error(gl));
  },
  "colorMask: keeps some channels": function (gl) {
    gl.clearColor(1, 1, 1, 1);
    gl.colorMask(true, false, true, false);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var cleared = pixel(gl, 4, 4).join();
    var it = ready(gl);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 0.2, 0.4, 0.6);
    gl.colorMask(false, true, false, true);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return [cleared, pixel(gl, 4, 4).join(), error(gl)];
  },
  "scissor: nothing outside of the box changes": function (gl) {
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(2, 3, 2, 1);
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    return [[1, 3], [2, 3], [3, 3], [4, 3], [2, 2], [2, 4]].map(function (at) { return pixel(gl, at[0], at[1])[0]; }).concat(error(gl));
  },
  "cullFace: leaves out one side": function (gl) {
    ready(gl);
    gl.enable(gl.CULL_FACE);
    return ["BACK", "FRONT", "FRONT_AND_BACK"].map(function (name) {
      return ["CCW", "CW"].map(function (way) {
        gl.cullFace(gl[name]);
        gl.frontFace(gl[way]);
        return drawn(gl);
      }).join(" ");
    });
  },
  "depthFunc: what lies behind stays away": function (gl) {
    var it = ready(gl), location = gl.getUniformLocation(it, "colour"), result = [];
    gl.enable(gl.DEPTH_TEST);
    ["NEVER", "LESS", "EQUAL", "LEQUAL", "GREATER", "NOTEQUAL", "GEQUAL", "ALWAYS"].forEach(function (name) {
      gl.depthFunc(gl[name]);
      result.push(name + [0.2, 0.5, 0.8].map(function (depth) {
        gl.clearDepth(0.5);
        gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
        gl.depthRange(depth, depth);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        return pixel(gl, 4, 4)[0];
      }).join(" "));
    });
    gl.depthMask(false);
    gl.clearDepth(0.1);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.depthMask(true);
    gl.depthFunc(gl.LESS);
    gl.depthRange(0.3, 0.3);
    gl.uniform4f(location, 0, 1, 0, 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat("the mask holds for clear too", pixel(gl, 4, 4).join(), error(gl));
  },
  "stencilOp: counts and compares": function (gl) {
    var it = ready(gl), location = gl.getUniformLocation(it, "colour"), result = [];
    var count = function (action, start) {
      gl.clearStencil(start);
      gl.clear(gl.STENCIL_BUFFER_BIT | gl.COLOR_BUFFER_BIT);
      gl.stencilFunc(gl.ALWAYS, 7, 0xFF);
      gl.stencilOp(gl.KEEP, gl.KEEP, gl[action]);
      gl.uniform4f(location, 0, 0, 0, 0);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.stencilOp(gl.KEEP, gl.KEEP, gl.KEEP);
      gl.uniform4f(location, 1, 1, 1, 1);
      for (var value = 0; value < 256; value++) {
        gl.stencilFunc(gl.EQUAL, value, 0xFF);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        if (pixel(gl, 4, 4)[0] === 255) return action + " of " + start + " is " + value;
      }
      return action + " is lost";
    };
    gl.enable(gl.STENCIL_TEST);
    [["KEEP", 5], ["ZERO", 5], ["REPLACE", 5], ["INCR", 5], ["INCR", 255], ["INCR_WRAP", 255], ["DECR", 5], ["DECR", 0], ["DECR_WRAP", 0], ["INVERT", 5]].forEach(function (it) { result.push(count(it[0], it[1])); });
    return result.concat(error(gl));
  },
  "polygonOffset: moves a surface away": function (gl) {
    ready(gl);
    gl.enable(gl.DEPTH_TEST);
    gl.enable(gl.POLYGON_OFFSET_FILL);
    gl.depthFunc(gl.LESS);
    return [[0, 0], [0, -100], [0, 100]].map(function (offset) {
      gl.polygonOffset(0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
      gl.colorMask(false, false, false, false);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.colorMask(true, true, true, true);
      gl.polygonOffset(offset[0], offset[1]);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      return pixel(gl, 4, 4)[0];
    }).concat(error(gl));
  }
});
