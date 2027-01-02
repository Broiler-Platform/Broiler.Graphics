// Makes random calls to WebGL and writes down every answer. compare.mjs runs this file in Chromium and through
// the binding, and looks for differences.
//
// play(seed, count, skipped, options) makes a context with newContext(attributes) and takes the steps 0 to
// count - 1, except for the skipped ones. Images come from image(name), imageData(width, height, bytes) and paint(width,
// height, bytes), as in cases/images.js. What a step does depends on the seed and on its number, and not on the
// steps before it. So a sequence that shows a difference can be shortened by leaving out steps.
//
// The answer is a list with an entry for each step: [what was called, what came back and which errors, pixels].
// Pixels are there after steps that draw. They need not be equal, only close to each other.
//
// With random.webgl2.js, the calls are for WebGL 2.

var play = (function () {
  "use strict";

  // ---- chance --------------------------------------------------------------------------------------------

  // "mulberry32": small, fast, and the same in every engine.
  function Chance(seed) { this.state = seed | 0; }
  Chance.prototype.next = function () {
    this.state = (this.state + 0x6D2B79F5) | 0;
    var t = Math.imul(this.state ^ (this.state >>> 15), 1 | this.state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  Chance.prototype.below = function (end) { return Math.floor(this.next() * end); };
  Chance.prototype.once = function (times) { return this.below(times) === 0; };
  Chance.prototype.pick = function (list) { return list[this.below(list.length)]; };

  // ---- what the calls get --------------------------------------------------------------------------------

  // Names that one operation takes and another refuses.
  var ANY = ["ZERO", "ONE", "TRIANGLES", "SRC_ALPHA", "DEPTH_BUFFER_BIT", "FRONT", "BACK", "FRONT_AND_BACK", "BLEND", "INVALID_ENUM", "CW", "BYTE",
    "UNSIGNED_BYTE", "UNSIGNED_SHORT", "UNSIGNED_INT", "FLOAT", "ALPHA", "RGB", "RGBA", "LUMINANCE", "KEEP", "NEAREST", "LINEAR", "REPEAT", "TEXTURE_2D",
    "TEXTURE_CUBE_MAP", "TEXTURE_CUBE_MAP_NEGATIVE_Y", "ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER", "STATIC_DRAW", "FRAMEBUFFER", "RENDERBUFFER",
    "COLOR_ATTACHMENT0", "DEPTH_ATTACHMENT", "DEPTH_STENCIL_ATTACHMENT", "RGBA4", "RGB565", "DEPTH_COMPONENT16", "DEPTH_STENCIL", "DEPTH_COMPONENT",
    "UNSIGNED_SHORT_5_6_5", "VERTEX_SHADER", "CURRENT_PROGRAM", "VIEWPORT", "TEXTURE0", "TEXTURE3", "FUNC_ADD", "CONSTANT_COLOR", "STENCIL_REF"];

  // Texture coordinates are a little off, because in the middle of a pixel they would often lie exactly between two
  // texels. Then rounding would decide which one it is. Nobody can say where (0, 0, 0, 0) is, and with an empty buffer, it
  // would be there.
  function withPlace(shader) { return shader.replace(/\}$/, " if (gl_Position == vec4(0.0)) gl_Position.w = 1.0; }"); }
  var VERTEX = [
    "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 5.0; }",
    "attribute vec4 position; attribute vec4 tint; varying vec4 v; uniform vec4 move; void main() { gl_Position = position + move; v = tint; gl_PointSize = 3.0; }",
    "attribute vec4 position; varying vec2 at; uniform mat4 turn; uniform bool isTurned; void main() { gl_Position = isTurned ? turn * position : position; at = position.xy * 0.5 + 0.507; gl_PointSize = 1.0; }",
    "attribute mat2 corner; attribute float depth; varying vec2 at; void main() { gl_Position = vec4(corner[0] + corner[1], depth, 1.0); at = corner[0] * 0.5 + 0.507; gl_PointSize = 2.0; }",
    "void main() { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 30.0; }",
    "attribute vec4 position; void main() { gl_Position = position }"
  ].map(withPlace);
  var FRAGMENT = [
    "precision mediump float; uniform vec4 colour; void main() { gl_FragColor = colour; }",
    "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }",
    "precision mediump float; varying vec2 at; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, at); }",
    "precision mediump float; varying vec2 at; uniform samplerCube cube; uniform sampler2D image; uniform float share; void main() { gl_FragColor = textureCube(cube, vec3(at * 2.0 - 1.0, 1.0)) * share + texture2D(image, vec2(0.5)) * (1.0 - share); }",
    "precision mediump float; uniform vec3 list[3]; uniform ivec2 which; uniform float some[2]; void main() { gl_FragColor = vec4(list[0] + list[1] + list[2], float(which.x + which.y) * 0.1 + some[0] + some[1]); }",
    "precision mediump float; uniform sampler2D images[2]; void main() { gl_FragColor = texture2D(images[0], vec2(0.3)) + texture2D(images[1], vec2(0.7)); }",
    "#extension GL_EXT_draw_buffers : require\nprecision mediump float; uniform vec4 colour; void main() { gl_FragData[0] = colour; gl_FragData[1] = colour.wzyx; }",
    "precision mediump float; void main() { discard; }",
    "precision mediump float; void main() { gl_FragColor = vec4(nothing); }"
  ];
  // Which of them fit together.
  var PAIRS = [[0, 0], [0, 0], [0, 0], [1, 1], [1, 1], [2, 2], [2, 2], [2, 3], [3, 2], [0, 4], [0, 5], [0, 6], [4, 0], [0, 7], [0, 2], [5, 0], [0, 8]];
  var UNIFORMS = ["colour", "move", "turn", "isTurned", "image", "cube", "share", "list", "list[0]", "list[1]", "list[2]", "list[3]", "which", "some[1]", "some", "images", "images[1]", "nothing", "gl_X", "position"];
  var ATTRIBUTES = ["position", "tint", "corner", "depth", "nothing", "gl_Vertex"];
  var EXTENSIONS = ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_frag_depth", "EXT_shader_texture_lod", "EXT_texture_filter_anisotropic", "OES_element_index_uint",
    "OES_standard_derivatives", "OES_texture_float", "OES_texture_float_linear", "OES_texture_half_float", "OES_texture_half_float_linear", "OES_vertex_array_object",
    "WEBGL_compressed_texture_s3tc", "WEBGL_depth_texture", "WEBGL_draw_buffers"];

  // Corners that keep edges away from the middle of a pixel, at least the ones that are straight up or level. The
  // numbers for up are other ones than those for across, because an exact diagonal would run through the middle of
  // many pixels.
  var ACROSS = [-1.72, -1.32, -0.97, -0.67, -0.25, 0.07, 0.24, 0.68, 0.97, 1.33, 1.73];
  var UP = [-1.84, -1.42, -1.06, -0.75, -0.31, 0.02, 0.2, 0.66, 0.96, 1.33, 1.75];

  // Values that every implementation has, but not the same ones.
  var LIMITS = ["ALIASED_LINE_WIDTH_RANGE", "ALIASED_POINT_SIZE_RANGE", "MAX_COMBINED_TEXTURE_IMAGE_UNITS", "MAX_CUBE_MAP_TEXTURE_SIZE", "MAX_FRAGMENT_UNIFORM_VECTORS",
    "MAX_RENDERBUFFER_SIZE", "MAX_TEXTURE_IMAGE_UNITS", "MAX_TEXTURE_SIZE", "MAX_VARYING_VECTORS", "MAX_VERTEX_TEXTURE_IMAGE_UNITS", "MAX_VERTEX_UNIFORM_VECTORS",
    "MAX_VIEWPORT_DIMS", "SUBPIXEL_BITS", "VENDOR", "RENDERER", "VERSION", "SHADING_LANGUAGE_VERSION"];
  var PARAMETERS = ["ACTIVE_TEXTURE", "ARRAY_BUFFER_BINDING", "BLEND_COLOR", "BLEND_DST_ALPHA", "BLEND_DST_RGB", "BLEND_EQUATION_ALPHA", "BLEND_EQUATION_RGB", "BLEND_SRC_ALPHA",
    "BLEND_SRC_RGB", "COLOR_CLEAR_VALUE", "COLOR_WRITEMASK", "COMPRESSED_TEXTURE_FORMATS", "CULL_FACE_MODE", "CURRENT_PROGRAM", "DEPTH_CLEAR_VALUE", "DEPTH_FUNC", "DEPTH_RANGE",
    "DEPTH_WRITEMASK", "ELEMENT_ARRAY_BUFFER_BINDING", "FRAMEBUFFER_BINDING", "FRONT_FACE", "GENERATE_MIPMAP_HINT", "LINE_WIDTH", "PACK_ALIGNMENT", "POLYGON_OFFSET_FACTOR",
    "POLYGON_OFFSET_UNITS", "RENDERBUFFER_BINDING", "SAMPLE_COVERAGE_INVERT", "SAMPLE_COVERAGE_VALUE", "SCISSOR_BOX", "STENCIL_BACK_FAIL", "STENCIL_BACK_FUNC",
    "STENCIL_BACK_PASS_DEPTH_FAIL", "STENCIL_BACK_PASS_DEPTH_PASS", "STENCIL_BACK_REF", "STENCIL_BACK_VALUE_MASK", "STENCIL_BACK_WRITEMASK", "STENCIL_CLEAR_VALUE", "STENCIL_FAIL",
    "STENCIL_FUNC", "STENCIL_PASS_DEPTH_FAIL", "STENCIL_PASS_DEPTH_PASS", "STENCIL_REF", "STENCIL_VALUE_MASK", "STENCIL_WRITEMASK", "TEXTURE_BINDING_2D", "TEXTURE_BINDING_CUBE_MAP",
    "UNPACK_ALIGNMENT", "UNPACK_COLORSPACE_CONVERSION_WEBGL", "UNPACK_FLIP_Y_WEBGL", "UNPACK_PREMULTIPLY_ALPHA_WEBGL", "VIEWPORT", "RED_BITS", "GREEN_BITS", "BLUE_BITS", "ALPHA_BITS",
    "DEPTH_BITS", "STENCIL_BITS", "SAMPLES", "SAMPLE_BUFFERS", "IMPLEMENTATION_COLOR_READ_FORMAT", "IMPLEMENTATION_COLOR_READ_TYPE", "MAX_VERTEX_ATTRIBS"];
  var CAPABILITIES = ["BLEND", "CULL_FACE", "DEPTH_TEST", "DITHER", "POLYGON_OFFSET_FILL", "SAMPLE_ALPHA_TO_COVERAGE", "SAMPLE_COVERAGE", "SCISSOR_TEST", "STENCIL_TEST"];
  var FACTORS = ["ZERO", "ONE", "SRC_COLOR", "ONE_MINUS_SRC_COLOR", "DST_COLOR", "ONE_MINUS_DST_COLOR", "SRC_ALPHA", "ONE_MINUS_SRC_ALPHA", "DST_ALPHA", "ONE_MINUS_DST_ALPHA",
    "CONSTANT_COLOR", "ONE_MINUS_CONSTANT_COLOR", "CONSTANT_ALPHA", "ONE_MINUS_CONSTANT_ALPHA", "SRC_ALPHA_SATURATE"];
  var COMPARISONS = ["NEVER", "LESS", "EQUAL", "LEQUAL", "GREATER", "NOTEQUAL", "GEQUAL", "ALWAYS"];
  var ACTIONS = ["KEEP", "ZERO", "REPLACE", "INCR", "INCR_WRAP", "DECR", "DECR_WRAP", "INVERT"];
  var SIDES = ["TEXTURE_CUBE_MAP_POSITIVE_X", "TEXTURE_CUBE_MAP_NEGATIVE_X", "TEXTURE_CUBE_MAP_POSITIVE_Y", "TEXTURE_CUBE_MAP_NEGATIVE_Y", "TEXTURE_CUBE_MAP_POSITIVE_Z", "TEXTURE_CUBE_MAP_NEGATIVE_Z"];
  var COLOUR_FORMATS = ["ALPHA", "RGB", "RGBA", "LUMINANCE", "LUMINANCE_ALPHA"];
  var RENDER_FORMATS = ["RGBA4", "RGB565", "RGB5_A1", "DEPTH_COMPONENT16", "STENCIL_INDEX8", "DEPTH_STENCIL"];
  var PLACES = ["COLOR_ATTACHMENT0", "DEPTH_ATTACHMENT", "STENCIL_ATTACHMENT", "DEPTH_STENCIL_ATTACHMENT"];

  // ---- one sequence ----------------------------------------------------------------------------------------

  function Player(seed, options) {
    this.seed = seed;
    this.options = options || {};
    var chance = new Chance(seed);
    this.attributes = {
      alpha: !chance.once(4), depth: !chance.once(4), stencil: !chance.once(3), antialias: false, premultipliedAlpha: true, preserveDrawingBuffer: true
    };
    this.gl = newContext(this.attributes);
    // Objects have fixed places, so that leaving out a step does not move the others.
    this.buffers = []; this.textures = []; this.framebuffers = []; this.renderbuffers = []; this.programs = []; this.shaders = []; this.locations = []; this.arrays = [];
    this.samplers = []; this.feedbacks = []; this.queries = [];
    this.extensions = {};
    this.source = null;
    var own = play.parts.forWebGL2;
    this.scenes = own ? own.scenes : scenes;
    this.steps = own ? own.steps : STEPS;
    this.kinds = ["buffers", "textures", "framebuffers", "renderbuffers", "programs", "shaders", "locations", "arrays"].concat(own ? own.kinds : []);
    this.vertex = own ? own.vertex : VERTEX;
    this.fragment = own ? own.fragment : FRAGMENT;
    this.total = this.steps.reduce(function (sum, step) { return sum + step[0]; }, 0);
    // Whether both sides have to come to the same pixels.
    this.isExact = true;
  }

  Player.prototype.takeStep = function (index) {
    var chance = this.chance = new Chance(Math.imul(this.seed, 0x9E3779B1) ^ Math.imul(index + 1, 0x85EBCA6B));
    this.calls = [];
    this.answers = [];
    this.hasDrawn = false;
    this.read = null;
    var sum = 0, i;
    if (index < 6 && !chance.once(5)) this.scenes[chance.below(this.scenes.length)].call(this, chance);
    else {
      var number = chance.below(this.total);
      for (i = 0; sum + this.steps[i][0] <= number; i++) sum += this.steps[i][0];
      this.steps[i][1].call(this, chance);
    }
    return [this.calls.join("; "), this.answers.join("; "), !this.isExact ? null : this.read ? this.read : this.hasDrawn ? this.picture() : null];
  };

  // Calls something and writes down the call, the answer and the errors.
  Player.prototype.call = function (target, name, args) {
    var gl = this.gl, text = [], answer, error, errors = [];
    for (var i = 0; i < args.length; i++) text.push(this.show(args[i], name, i));
    this.calls.push((target === gl ? "gl" : "ext") + "." + name + "(" + text.join(", ") + ")");
    try { answer = target[name].apply(target, args); } catch (exception) { errors.push(exception instanceof TypeError ? "TypeError" : String(exception)); }
    while ((error = gl.getError()) !== 0 && errors.length < 9) errors.push(ERRORS[error] || error);
    this.answers.push((answer === undefined ? "" : this.show(answer, name, -1)) + (errors.length ? " " + errors.join("+") : ""));
    return answer;
  };
  // With the hint FASTEST, Chromium makes smaller versions of an image without mixing any texels, so they look different.
  Player.prototype.gl_ = function (name) {
    if (name === "generateMipmap") this.gl.hint(this.gl.GENERATE_MIPMAP_HINT, this.gl.DONT_CARE);
    return this.call(this.gl, name, Array.prototype.slice.call(arguments, 1));
  };

  var ERRORS = { 0x500: "INVALID_ENUM", 0x501: "INVALID_VALUE", 0x502: "INVALID_OPERATION", 0x505: "OUT_OF_MEMORY", 0x506: "INVALID_FRAMEBUFFER_OPERATION", 0x9242: "CONTEXT_LOST_WEBGL" };

  // Objects by their place, numbers with a name by that, and lists with what is in them.
  Player.prototype.show = function (value, name, index) {
    if (this.vertex.indexOf(value) >= 0) return "VERTEX[" + this.vertex.indexOf(value) + "]";
    if (this.fragment.indexOf(value) >= 0) return "FRAGMENT[" + this.fragment.indexOf(value) + "]" + (value.indexOf("discard") >= 0 ? " that only discards" : "");
    if (this.source && value === this.source.it) return this.source.text;
    if (value === null || value === undefined || typeof value === "boolean" || typeof value === "string") return JSON.stringify(value === undefined ? "undefined" : value);
    if (typeof value === "number") return Object.is(value, -0) ? "0" : Math.abs(value) < 1e9 && value !== Math.floor(value) ? String(Math.round(value * 1e4) / 1e4) : String(value);
    for (var k = 0; k < this.kinds.length; k++) {
      var place = this[this.kinds[k]].indexOf(value);
      if (place >= 0) return this.kinds[k] + "[" + place + "]";
    }
    if (Array.isArray(value) || ArrayBuffer.isView(value)) {
      var parts = [];
      for (var i = 0; i < value.length && i < 24; i++) parts.push(this.show(value[i]));
      return (Array.isArray(value) ? "" : Object.prototype.toString.call(value).slice(8, -1)) + "[" + parts.join(",") + (value.length > 24 ? ",..." + value.length : "") + "]";
    }
    if (value.size !== undefined && value.type !== undefined) return "{" + value.name + "," + value.type + "," + value.size + "}";
    // The objects of extensions have other names in every browser.
    var kind = Object.prototype.toString.call(value);
    return kind.indexOf("[object WebGL") === 0 && name !== "getExtension" ? kind : "[object]";
  };

  // How far a colour may be off: one step of what the framebuffer keeps, and a little for mixing texels.
  Player.prototype.tolerance = function () {
    var gl = this.gl, bits = gl.getParameter(gl.BLUE_BITS);
    return bits === 4 ? 18 : bits === 5 ? 9 : 8;
  };

  // The colours of the framebuffer, or nothing if it has none. This is no step of its own and leaves no trace.
  Player.prototype.picture = function () {
    var gl = this.gl;
    if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE || gl.getParameter(gl.RED_BITS) === 0) { gl.getError(); return null; }
    var alignment = gl.getParameter(gl.PACK_ALIGNMENT), pixels = new Uint8Array(256);
    gl.pixelStorei(gl.PACK_ALIGNMENT, 4);
    gl.readPixels(0, 0, 8, 8, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
    gl.pixelStorei(gl.PACK_ALIGNMENT, alignment);
    var error = gl.getError(), result = [this.tolerance()];
    for (var i = 0; i < 256; i++) result.push(pixels[i]);
    return error ? [error] : result;
  };

  // A number by one of the names, now and then by a wrong one.
  Player.prototype.name = function (names) {
    var name = this.chance.once(25) ? this.chance.pick(ANY) : this.chance.pick(names);
    return typeof name === "number" ? name : this.gl[name];
  };
  Player.prototype.small = function () { return this.chance.pick([0, 0, 0, 1, 1, 2, 3, 4, 5, 8, -1]); };
  Player.prototype.side = function () { return this.chance.once(40) ? this.chance.pick([-1, 1 << 20, 0]) : this.chance.pick([1, 2, 2, 4, 4, 4, 8, 8, 3, 5]); };
  Player.prototype.part = function () { return this.chance.pick([0, 0.2, 0.4, 0.45, 0.6, 0.8, 1, 1, 1.5, -0.5]); };
  Player.prototype.colour = function () { return this.chance.pick([0, 51, 102, 153, 204, 255]) / 255; };
  Player.prototype.isTrue = function () { return this.chance.once(2); };
  Player.prototype.object = function (kind) { return this.chance.once(12) ? null : this[kind][this.chance.below(SLOTS[kind])] || null; };
  Player.prototype.ext = function (name) { return this.extensions[name]; };

  // Texels for an image, of one colour or of several.
  Player.prototype.texels = function (width, height, format, type) {
    var gl = this.gl, chance = this.chance, i;
    if (chance.once(5)) return null;
    var channels = { 6406: 1, 6407: 3, 6408: 4, 6409: 1, 6410: 2 }[format] || 4;
    var area = Math.max(width, 0) * Math.max(height, 0);
    if (area > 4096) area = 16;
    var alignment = 8, count = (Math.ceil(Math.max(width, 0) * channels / alignment) * alignment * Math.max(height, 0)) || 0;
    if (count > 65536) count = 64;
    if (chance.once(20)) count = chance.below(count + 1);
    var list, one = [chance.below(6) * 51, chance.below(6) * 51, chance.below(6) * 51, chance.pick([255, 255, 204, 102, 0])], isPlain = chance.once(2);
    if (type === gl.UNSIGNED_BYTE) {
      list = chance.once(30) ? new Uint16Array(count) : chance.once(9) ? new Uint8ClampedArray(count) : new Uint8Array(count);
      for (i = 0; i < count; i++) list[i] = isPlain ? one[channels === 4 ? i % 4 : channels === 3 ? i % 3 : i % 2] : chance.below(256);
    } else if (type === gl.FLOAT) {
      list = new Float32Array(count);
      for (i = 0; i < count; i++) list[i] = one[i % 4] / 255;
    } else if (type === 0x8D61) {
      list = chance.once(20) ? new Float32Array(count) : new Uint16Array(count);
      for (i = 0; i < count; i++) list[i] = chance.pick([0, 0x3800, 0x3C00, 0x3400]);
    } else {
      list = chance.once(30) ? new Uint8Array(count) : new Uint16Array(count);
      for (i = 0; i < count; i++) list[i] = chance.below(65536);
    }
    return list;
  };
  // An <img>, an ImageData or a canvas. The canvas is opaque, because it multiplies its pixels with alpha and back.
  Player.prototype.image = function () {
    var chance = this.chance, width = chance.pick([1, 2, 2, 4, 4, 4, 8, 3, 5]), height = chance.once(3) ? chance.pick([1, 2, 4, 3]) : width, isOpaque = chance.once(2), bytes = [], name;
    if (chance.once(3)) {
      name = chance.once(8) ? chance.pick(["broken", "loading", "empty"]) : chance.pick(["colours", "colours", "opaque", "grey", "greyAlpha", "palette", "wide"]);
      this.source = { it: image(name), text: "image(" + name + ")" };
    } else {
      var one = [chance.below(6) * 51, chance.below(6) * 51, chance.below(6) * 51], isPlain = chance.once(2);
      for (var i = 0; i < width * height; i++) bytes.push(isPlain ? one[0] : chance.below(256), isPlain ? one[1] : chance.below(256), isPlain ? one[2] : chance.below(256), isOpaque ? 255 : chance.pick([255, 204, 102, 0]));
      this.source = { it: (isOpaque ? paint : imageData)(width, height, bytes), text: (isOpaque ? "paint(" : "imageData(") + width + ", " + height + ", [" + bytes.slice(0, 16).join() + (bytes.length > 16 ? ",..." : "") + "])" };
    }
    return this.source.it;
  };
  Player.prototype.formatAndType = function () {
    var gl = this.gl, chance = this.chance;
    var pair = chance.pick([["RGBA", "UNSIGNED_BYTE"], ["RGBA", "UNSIGNED_BYTE"], ["RGBA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_BYTE"], ["ALPHA", "UNSIGNED_BYTE"], ["LUMINANCE", "UNSIGNED_BYTE"],
      ["LUMINANCE_ALPHA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"], ["RGBA", "UNSIGNED_SHORT_5_5_5_1"], ["RGBA", "FLOAT"], ["LUMINANCE", "FLOAT"],
      ["RGB", "FLOAT"], ["RGBA", 0x8D61], ["ALPHA", 0x8D61], ["DEPTH_COMPONENT", "UNSIGNED_SHORT"], ["DEPTH_COMPONENT", "UNSIGNED_INT"], ["DEPTH_STENCIL", 0x84FA]]);
    var format = gl[pair[0]], type = typeof pair[1] === "number" ? pair[1] : gl[pair[1]];
    if (chance.once(40)) format = this.name(COLOUR_FORMATS);
    if (chance.once(40)) type = this.name(["UNSIGNED_BYTE", "FLOAT", "UNSIGNED_SHORT_5_6_5"]);
    return [format, type];
  };
  Player.prototype.target = function () { return this.name(this.chance.once(3) ? SIDES : ["TEXTURE_2D"]); };

  // ---- steps -----------------------------------------------------------------------------------------------

  var SLOTS = { buffers: 4, textures: 5, framebuffers: 3, renderbuffers: 4, programs: 4, shaders: 4, locations: 8, arrays: 2 };

  function makeProgram(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.programs), pair = chance.pick(PAIRS), result = this.gl_("createProgram"), k;
    this.programs[slot] = result;
    for (k = 0; k < 2; k++) {
      var it = this.gl_("createShader", k ? gl.FRAGMENT_SHADER : gl.VERTEX_SHADER);
      this.gl_("shaderSource", it, k ? FRAGMENT[pair[1]] : VERTEX[pair[0]]);
      this.gl_("compileShader", it);
      this.gl_("getShaderParameter", it, gl.COMPILE_STATUS);
      this.gl_("attachShader", result, it);
      if (chance.once(3)) this.gl_("deleteShader", it);
      this.shaders[slot] = it;
    }
    if (chance.once(4)) this.gl_("bindAttribLocation", result, chance.below(5), chance.pick(ATTRIBUTES));
    this.gl_("linkProgram", result);
    this.gl_("getProgramParameter", result, gl.LINK_STATUS);
    if (!chance.once(4)) this.gl_("useProgram", result);
    if (!chance.once(4)) for (k = 0; k < 3; k++) {
      var name = chance.pick(UNIFORMS);
      this.locations[k] = this.gl_("getUniformLocation", result, name);
    }
    for (k = 0; k < 3; k++) {
      var colour = gl.getUniformLocation(result, ["colour", "tint", "image"][k]);
      if (gl.getError() === 0 && colour && k === 0 && !chance.once(6) && gl.getParameter(gl.CURRENT_PROGRAM) === result) this.gl_("uniform4f", this.locations[7] = colour, this.colour(), this.colour(), this.colour(), this.colour());
    }
  }

  function makeVertices(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.buffers), size = chance.pick([2, 2, 3, 4]), count = chance.pick([3, 4, 6, 9]), list = [], i;
    for (i = 0; i < count * size; i++) list.push(i % size < 2 ? chance.pick(i % size ? UP : ACROSS) : i % size === 2 ? chance.pick([0, 0.5, -0.5]) : 1);
    this.buffers[slot] = this.gl_("createBuffer");
    this.gl_("bindBuffer", gl.ARRAY_BUFFER, this.buffers[slot]);
    this.gl_("bufferData", gl.ARRAY_BUFFER, new Float32Array(list), this.name(["STATIC_DRAW"]));
    this.gl_("enableVertexAttribArray", 0);
    this.gl_("vertexAttribPointer", 0, size, gl.FLOAT, false, 0, 0);
  }

  function makeIndices(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.buffers), list = [], i;
    for (i = 0; i < 12; i++) list.push(chance.below(3));
    this.buffers[slot] = this.gl_("createBuffer");
    this.gl_("bindBuffer", gl.ELEMENT_ARRAY_BUFFER, this.buffers[slot]);
    this.gl_("bufferData", gl.ELEMENT_ARRAY_BUFFER, chance.once(2) ? new Uint8Array(list) : chance.once(4) ? new Uint32Array(list) : new Uint16Array(list), gl.STATIC_DRAW);
  }

  // Sets both filters to the same kind. One is for a texture that is drawn smaller than it is, and the other one for
  // larger. Close to its own size, the implementation decides which one it takes, and then the pixels would differ.
  function setFilters(player, target, filter) {
    player.gl_("texParameteri", target, player.gl.TEXTURE_MIN_FILTER, filter);
    player.gl_("texParameteri", target, player.gl.TEXTURE_MAG_FILTER, filter);
  }

  function makeTexture(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.textures), isCube = chance.once(4), target = isCube ? gl.TEXTURE_CUBE_MAP : gl.TEXTURE_2D, side = chance.pick([1, 2, 4, 4, 8, 3]), pair = this.formatAndType(), i;
    this.textures[slot] = this.gl_("createTexture");
    this.gl_("activeTexture", gl.TEXTURE0 + chance.below(3));
    this.gl_("bindTexture", target, this.textures[slot]);
    for (i = 0; i < (isCube ? 6 : 1); i++)
      this.gl_("texImage2D", isCube ? gl.TEXTURE_CUBE_MAP_POSITIVE_X + i : target, 0, pair[0], side, side, 0, pair[0], pair[1], this.texels(side, side, pair[0], pair[1]));
    if (!chance.once(4)) setFilters(this, target, chance.once(3) ? gl.LINEAR : gl.NEAREST);
    if (chance.once(2)) { this.gl_("texParameteri", target, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); this.gl_("texParameteri", target, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); }
    if (chance.once(5)) this.gl_("generateMipmap", target);
  }

  function makeFramebuffer(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.framebuffers), side = chance.pick([4, 8, 8, 5]);
    this.framebuffers[slot] = this.gl_("createFramebuffer");
    this.gl_("bindFramebuffer", gl.FRAMEBUFFER, this.framebuffers[slot]);
    if (chance.once(2)) {
      var t = chance.below(SLOTS.textures), pair = chance.pick([["RGBA", "UNSIGNED_BYTE"], ["RGBA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"]]);
      this.textures[t] = this.gl_("createTexture");
      this.gl_("bindTexture", gl.TEXTURE_2D, this.textures[t]);
      this.gl_("texImage2D", gl.TEXTURE_2D, 0, gl[pair[0]], side, side, 0, gl[pair[0]], gl[pair[1]], null);
      setFilters(this, gl.TEXTURE_2D, gl.NEAREST);
      this.gl_("framebufferTexture2D", gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, this.textures[t], 0);
      if (chance.once(2)) this.gl_("bindTexture", gl.TEXTURE_2D, null);
    } else {
      var r = chance.below(SLOTS.renderbuffers);
      this.renderbuffers[r] = this.gl_("createRenderbuffer");
      this.gl_("bindRenderbuffer", gl.RENDERBUFFER, this.renderbuffers[r]);
      this.gl_("renderbufferStorage", gl.RENDERBUFFER, gl[chance.pick(["RGBA4", "RGB565", "RGB5_A1"])], side, side);
      this.gl_("framebufferRenderbuffer", gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, this.renderbuffers[r]);
    }
    if (chance.once(2)) {
      var d = chance.below(SLOTS.renderbuffers), at = chance.pick([["DEPTH_COMPONENT16", "DEPTH_ATTACHMENT"], ["DEPTH_STENCIL", "DEPTH_STENCIL_ATTACHMENT"], ["STENCIL_INDEX8", "STENCIL_ATTACHMENT"]]);
      this.renderbuffers[d] = this.gl_("createRenderbuffer");
      this.gl_("bindRenderbuffer", gl.RENDERBUFFER, this.renderbuffers[d]);
      this.gl_("renderbufferStorage", gl.RENDERBUFFER, gl[at[0]], side, side);
      this.gl_("framebufferRenderbuffer", gl.FRAMEBUFFER, gl[at[1]], gl.RENDERBUFFER, this.renderbuffers[d]);
    }
    this.gl_("checkFramebufferStatus", gl.FRAMEBUFFER);
  }

  var scenes = [makeProgram, makeProgram, makeVertices, makeVertices, makeTexture, makeFramebuffer, makeIndices];

  function mode(player, chance) {
    var gl = player.gl, result = chance.once(12) ? player.name(["POINTS", "LINES", "LINE_LOOP", "LINE_STRIP"]) : player.name(["TRIANGLES", "TRIANGLES", "TRIANGLES", "TRIANGLE_STRIP", "TRIANGLE_FAN"]);
    // Lines differ in which pixels they cover, and points in whether they are there if the middle is outside.
    if (result <= gl.LINE_STRIP) player.isExact = false;
    return result;
  }

  function draw(player, target, name, args) {
    player.call(target, name, args);
    player.hasDrawn = true;
  }

  // Each with a weight: how often it is taken, compared with the others.
  var STEPS = [
    // Scenes
    [14, makeProgram], [14, makeVertices], [14, makeTexture], [10, makeFramebuffer], [6, makeIndices],

    // Drawing
    [60, function (chance) { draw(this, this.gl, "drawArrays", [mode(this, chance), chance.once(15) ? this.small() : 0, chance.once(8) ? this.small() : 3]); }],
    [30, function (chance) { draw(this, this.gl, "drawElements", [mode(this, chance), chance.once(8) ? this.small() : 3, this.name(["UNSIGNED_BYTE", "UNSIGNED_SHORT", "UNSIGNED_SHORT", "UNSIGNED_INT"]), chance.once(4) ? this.small() : 0]); }],
    [30, function (chance) { draw(this, this.gl, "clear", [chance.once(15) ? chance.below(65536) : chance.pick([0x4000, 0x4000, 0x4100, 0x4500, 0x100, 0x400])]); }],
    [8, function (chance) { var e = this.ext("ANGLE_instanced_arrays"); if (e) draw(this, e, "drawArraysInstancedANGLE", [mode(this, chance), 0, 3, chance.pick([0, 1, 1, 2, 3, -1])]); }],
    [8, function (chance) { var e = this.ext("ANGLE_instanced_arrays"); if (e) draw(this, e, "drawElementsInstancedANGLE", [mode(this, chance), 3, this.name(["UNSIGNED_BYTE", "UNSIGNED_SHORT"]), 0, chance.pick([0, 1, 1, 2, -1])]); }],
    [6, function (chance) { var e = this.ext("ANGLE_instanced_arrays"); if (e) this.call(e, "vertexAttribDivisorANGLE", [chance.pick([0, 1, 2, 3, 99]), chance.pick([0, 0, 1, 2])]); }],
    [16, function (chance) {
      var gl = this.gl, pair = chance.once(6) ? [this.name(["ALPHA", "RGB", "RGBA"]), this.name(["UNSIGNED_BYTE", "UNSIGNED_SHORT_5_6_5", "UNSIGNED_SHORT_4_4_4_4", "UNSIGNED_SHORT_5_5_5_1"])] : [gl.RGBA, gl.UNSIGNED_BYTE];
      var size = chance.once(12) ? chance.below(64) : 256, list = chance.once(30) ? null : pair[1] === gl.UNSIGNED_BYTE ? new Uint8Array(size) : new Uint16Array(size), width = this.side(), height = this.side();
      this.gl_("readPixels", chance.once(3) ? chance.pick([-2, 3, 7, 100]) : 0, chance.once(3) ? chance.pick([-1, 4, 7]) : 0, width, height, pair[0], pair[1], list);
      if (!list) return;

      // Two bytes for a pixel become a number for each colour, or a small difference would look like a large one.
      this.read = [this.tolerance()];
      for (var i = 0; i < list.length; i++) {
        var v = list[i];
        if (pair[1] === gl.UNSIGNED_SHORT_5_6_5) this.read.push((v >> 11) * 8, ((v >> 5) & 63) * 4, (v & 31) * 8);
        else if (pair[1] === gl.UNSIGNED_SHORT_4_4_4_4) this.read.push((v >> 12) * 17, ((v >> 8) & 15) * 17, ((v >> 4) & 15) * 17, (v & 15) * 17);
        else if (pair[1] === gl.UNSIGNED_SHORT_5_5_5_1) this.read.push((v >> 11) * 8, ((v >> 6) & 31) * 8, ((v >> 1) & 31) * 8, (v & 1) * 255);
        else this.read.push(v);
      }
    }],

    // State
    [30, function () { this.gl_("enable", this.name(CAPABILITIES)); }], [20, function () { this.gl_("disable", this.name(CAPABILITIES)); }], [4, function () { this.gl_("isEnabled", this.name(CAPABILITIES)); }],
    [40, function (chance) {
      var name = chance.once(30) ? chance.pick(ANY) : chance.pick(PARAMETERS), gl = this.gl;
      // OpenGL ES leaves open what the bits are if the framebuffer is not complete.
      if (/_BITS$/.test(name) && gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) return;
      if (LIMITS.indexOf(name) < 0) this.gl_("getParameter", gl[name]);
    }],
    [8, function (chance) { var name = chance.pick([0x84FF, 0x8B8B, 0x85B5, 0x8825]); if (name === 0x84FF || (name === 0x8825 && this.gl.getParameter(this.gl.FRAMEBUFFER_BINDING))) return; this.gl_("getParameter", name); }],
    [8, function () { this.gl_("blendColor", this.part(), this.part(), this.part(), this.part()); }], [6, function () { this.gl_("blendEquation", this.name(["FUNC_ADD", "FUNC_ADD", "FUNC_SUBTRACT", "FUNC_REVERSE_SUBTRACT", 0x8007, 0x8008])); }],
    [5, function () { this.gl_("blendEquationSeparate", this.name(["FUNC_ADD", "FUNC_SUBTRACT", 0x8007]), this.name(["FUNC_ADD", "FUNC_REVERSE_SUBTRACT", 0x8008])); }],
    [10, function () { this.gl_("blendFunc", this.name(FACTORS), this.name(FACTORS)); }], [8, function () { this.gl_("blendFuncSeparate", this.name(FACTORS), this.name(FACTORS), this.name(FACTORS), this.name(FACTORS)); }],
    [14, function () { this.gl_("clearColor", this.part(), this.part(), this.part(), this.part()); }], [6, function () { this.gl_("clearDepth", this.part()); }], [6, function () { this.gl_("clearStencil", this.small()); }],
    [8, function (chance) { this.gl_("colorMask", !chance.once(4), !chance.once(4), !chance.once(4), !chance.once(4)); }], [5, function () { this.gl_("cullFace", this.name(["FRONT", "BACK", "BACK", "FRONT_AND_BACK"])); }],
    [8, function () { this.gl_("depthFunc", this.name(COMPARISONS)); }], [6, function () { this.gl_("depthMask", this.isTrue()); }], [6, function () { this.gl_("depthRange", this.part(), this.part()); }], [4, function () { this.gl_("frontFace", this.name(["CW", "CCW"])); }],
    [3, function () { this.gl_("hint", this.name(["GENERATE_MIPMAP_HINT", 0x8B8B]), this.name(["FASTEST", "NICEST", "DONT_CARE"])); }], [3, function () { this.gl_("lineWidth", this.part()); }],
    [10, function (chance) { this.gl_("pixelStorei", this.name(["PACK_ALIGNMENT", "UNPACK_ALIGNMENT", "UNPACK_ALIGNMENT"]), chance.pick([1, 2, 4, 8, 8, 3])); }], [8, function (chance) { this.gl_("pixelStorei", this.name(["UNPACK_FLIP_Y_WEBGL", "UNPACK_PREMULTIPLY_ALPHA_WEBGL", "UNPACK_COLORSPACE_CONVERSION_WEBGL"]), chance.pick([0, 1, 1, 37444, 5])); }],
    [3, function () { this.gl_("polygonOffset", this.part(), this.part()); }], [3, function () { this.gl_("sampleCoverage", this.part(), this.isTrue()); }],
    [8, function () { this.gl_("stencilFunc", this.name(COMPARISONS), this.small(), this.small()); }], [5, function () { this.gl_("stencilFuncSeparate", this.name(["FRONT", "BACK", "FRONT_AND_BACK"]), this.name(COMPARISONS), this.small(), this.small()); }],
    [5, function () { this.gl_("stencilMask", this.small()); }], [4, function () { this.gl_("stencilMaskSeparate", this.name(["FRONT", "BACK", "FRONT_AND_BACK"]), this.small()); }],
    [8, function () { this.gl_("stencilOp", this.name(ACTIONS), this.name(ACTIONS), this.name(ACTIONS)); }], [4, function () { this.gl_("stencilOpSeparate", this.name(["FRONT", "BACK", "FRONT_AND_BACK"]), this.name(ACTIONS), this.name(ACTIONS), this.name(ACTIONS)); }],
    [8, function (chance) { this.gl_("scissor", this.small(), this.small(), chance.pick([8, 8, 4, 3, 0, -1]), chance.pick([8, 8, 5, 2, 0, -1])); }], [10, function (chance) { this.gl_("viewport", chance.pick([0, 0, 1, -3]), chance.pick([0, 0, 2, -1]), chance.pick([8, 8, 8, 5, 0, -1, 13]), chance.pick([8, 8, 8, 6, 0, 11])); }],

    // Buffers and vertices
    [6, function (chance) { this.buffers[chance.below(SLOTS.buffers)] = this.gl_("createBuffer"); }], [16, function () { this.gl_("bindBuffer", this.name(["ARRAY_BUFFER", "ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER"]), this.object("buffers")); }],
    [8, function (chance) { this.gl_("bufferData", this.name(["ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER"]), chance.pick([null, 0, 24, 96, 256, -1, new Uint8Array(chance.below(200)), new Uint16Array([0, 1, 2, 1]), new ArrayBuffer(48)]), this.name(["STATIC_DRAW", "DYNAMIC_DRAW", "STREAM_DRAW"])); }],
    [10, function (chance) { this.gl_("bufferSubData", this.name(["ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER"]), chance.pick([0, 0, 4, 8, 23, -1, 1000]), chance.once(2) ? new Float32Array([chance.pick(ACROSS), chance.pick(UP)]) : new Uint16Array([chance.below(3), chance.below(3)])); }],
    [4, function () { this.gl_("getBufferParameter", this.name(["ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER"]), this.name(["BUFFER_SIZE", "BUFFER_USAGE"])); }], [5, function () { this.gl_("deleteBuffer", this.object("buffers")); }], [3, function () { this.gl_("isBuffer", this.object("buffers")); }],
    [8, function (chance) { this.gl_("enableVertexAttribArray", chance.pick([0, 0, 1, 2, 99])); }], [6, function (chance) { this.gl_("disableVertexAttribArray", chance.pick([0, 1, 1, 2, 99])); }],
    [16, function (chance) {
      // Without a buffer, Chromium looks at the index and at nothing else.
      if (this.gl.getParameter(this.gl.ARRAY_BUFFER_BINDING) === null) { this.gl_("vertexAttribPointer", chance.pick([0, 1, 99]), 4, this.gl.FLOAT, false, 0, chance.pick([0, 0, 4, -4])); return; }
      this.gl_("vertexAttribPointer", chance.pick([0, 0, 1, 2, 99]), chance.pick([1, 2, 2, 3, 4, 5]), this.name(["FLOAT", "FLOAT", "FLOAT", "SHORT", "UNSIGNED_BYTE", "BYTE", "UNSIGNED_SHORT"]), this.isTrue(), chance.pick([0, 0, 0, 8, 12, 16, 3, 256, -1]), chance.pick([0, 0, 0, 4, 8, 2, 1, -4]));
    }],
    [8, function (chance) { var i = chance.pick([0, 1, 1, 2, 99]); if (chance.once(2)) this.gl_("vertexAttrib4f", i, this.colour(), this.colour(), this.colour(), this.colour()); else this.gl_("vertexAttrib" + chance.pick([1, 2, 3, 4]) + "fv", i, [this.colour(), this.colour(), this.colour(), 1].slice(0, chance.pick([4, 4, 3, 2]))); }],
    [6, function (chance) { this.gl_("getVertexAttrib", chance.pick([0, 0, 1, 99]), this.name(["VERTEX_ATTRIB_ARRAY_BUFFER_BINDING", "VERTEX_ATTRIB_ARRAY_ENABLED", "VERTEX_ATTRIB_ARRAY_SIZE", "VERTEX_ATTRIB_ARRAY_STRIDE", "VERTEX_ATTRIB_ARRAY_TYPE", "VERTEX_ATTRIB_ARRAY_NORMALIZED", "CURRENT_VERTEX_ATTRIB", 0x88FE])); }],
    [2, function (chance) { this.gl_("getVertexAttribOffset", chance.pick([0, 1, 99]), this.name(["VERTEX_ATTRIB_ARRAY_POINTER"])); }],
    [5, function (chance) { var e = this.ext("OES_vertex_array_object"); if (e) this.arrays[chance.below(2)] = this.call(e, "createVertexArrayOES", []); }], [8, function () { var e = this.ext("OES_vertex_array_object"); if (e) this.call(e, "bindVertexArrayOES", [this.object("arrays")]); }],
    [2, function () { var e = this.ext("OES_vertex_array_object"); if (e) this.call(e, "deleteVertexArrayOES", [this.object("arrays")]); }], [2, function () { var e = this.ext("OES_vertex_array_object"); if (e) this.call(e, "isVertexArrayOES", [this.object("arrays")]); }],

    // Textures
    [8, function (chance) { this.gl_("activeTexture", this.gl.TEXTURE0 + chance.pick([0, 0, 1, 1, 2, 3, 5000])); }], [16, function () { this.gl_("bindTexture", this.name(["TEXTURE_2D", "TEXTURE_2D", "TEXTURE_CUBE_MAP"]), this.object("textures")); }],
    [16, function (chance) { var pair = this.formatAndType(), width = this.side(), height = chance.once(3) ? this.side() : width; this.gl_("texImage2D", this.target(), chance.pick([0, 0, 0, 1, 2, -1]), chance.once(30) ? this.name(COLOUR_FORMATS) : pair[0], width, height, chance.once(30) ? 1 : 0, pair[0], pair[1], this.texels(width, height, pair[0], pair[1])); }],
    [16, function (chance) { var pair = this.formatAndType(), width = this.side(), height = this.side(); this.gl_("texSubImage2D", this.target(), chance.pick([0, 0, 0, 1, -1]), this.small(), this.small(), width, height, pair[0], pair[1], this.texels(width, height, pair[0], pair[1])); }],
    [10, function (chance) {
      var target = this.target(), level = chance.pick([0, 0, 0, 1, -1]), format = this.name(COLOUR_FORMATS), x = this.small(), y = this.small(), width = this.side(), height = this.side();
      // Chromium does nothing for a copy without pixels, and the old image stays. It should be one without pixels then.
      if (width !== 0 && height !== 0) this.gl_("copyTexImage2D", target, level, format, x, y, width, height, chance.once(30) ? 1 : 0);
    }],
    [14, function (chance) { var pair = this.formatAndType(); this.gl_("texImage2D", this.target(), chance.pick([0, 0, 0, 1, 2, -1]), chance.once(30) ? this.name(COLOUR_FORMATS) : pair[0], pair[0], pair[1], this.image()); }],
    [10, function (chance) { var pair = this.formatAndType(); this.gl_("texSubImage2D", this.target(), chance.pick([0, 0, 0, 1, -1]), this.small(), this.small(), pair[0], pair[1], this.image()); }],
    [3, function (chance) { var name = chance.pick(["unpackColorSpace", "unpackColorSpace", "drawingBufferColorSpace"]), value = chance.pick(["srgb", "srgb", "display-p3", "srgb-linear"]); this.calls.push("gl." + name + " = " + value); this.gl[name] = value; this.answers.push(this.gl[name]); this.hasDrawn = name[0] === "d"; }],
    [10, function (chance) { this.gl_("copyTexSubImage2D", this.target(), chance.pick([0, 0, 0, 1, -1]), this.small(), this.small(), this.small(), this.small(), this.side(), this.side()); }],
    [6, function (chance) { var side = chance.pick([4, 4, 8, 5, 2]), format = chance.pick([0x83F0, 0x83F1, 0x83F2, 0x83F3]), size = Math.ceil(side / 4) * Math.ceil(side / 4) * (format < 0x83F2 ? 8 : 16), list = new Uint8Array(chance.once(9) ? 5 : size), i; for (i = 0; i < list.length; i++) list[i] = i % 8 < 4 ? chance.below(256) : 0; this.gl_("compressedTexImage2D", this.target(), chance.pick([0, 0, 0, 1]), format, side, side, 0, list); }],
    [4, function (chance) { var format = chance.pick([0x83F0, 0x83F1, 0x83F2, 0x83F3]); this.gl_("compressedTexSubImage2D", this.target(), 0, chance.pick([0, 0, 4, 1]), chance.pick([0, 4]), 4, 4, format, new Uint8Array(chance.once(9) ? 5 : format < 0x83F2 ? 8 : 16)); }],
    [6, function () { this.gl_("generateMipmap", this.name(["TEXTURE_2D", "TEXTURE_2D", "TEXTURE_CUBE_MAP"])); }],
    [12, function (chance) {
      var gl = this.gl, target = this.name(["TEXTURE_2D", "TEXTURE_2D", "TEXTURE_CUBE_MAP"]), which = chance.below(4), name = this.name([["TEXTURE_MIN_FILTER"], ["TEXTURE_MAG_FILTER"], ["TEXTURE_WRAP_S"], ["TEXTURE_WRAP_T"]][which]);
      var value = this.name(which === 0 ? ["NEAREST", "NEAREST", "LINEAR", "NEAREST_MIPMAP_NEAREST", "LINEAR_MIPMAP_LINEAR"] : which === 1 ? ["NEAREST", "NEAREST", "LINEAR"] : ["REPEAT", "CLAMP_TO_EDGE", "CLAMP_TO_EDGE", "MIRRORED_REPEAT"]);
      if (which < 2) setFilters(this, target, value === gl.LINEAR || value === gl.LINEAR_MIPMAP_LINEAR ? gl.LINEAR : gl.NEAREST);
      this.gl_(chance.once(3) ? "texParameterf" : "texParameteri", target, name, value);
    }],
    [2, function (chance) { this.gl_("texParameterf", this.gl.TEXTURE_2D, 0x84FE, chance.pick([1, 2, 0.5])); }],
    [4, function () { this.gl_("getTexParameter", this.name(["TEXTURE_2D", "TEXTURE_CUBE_MAP"]), this.name(["TEXTURE_MIN_FILTER", "TEXTURE_MAG_FILTER", "TEXTURE_WRAP_S", "TEXTURE_WRAP_T", 0x84FE])); }],
    [4, function () {
      var gl = this.gl, active = gl.getParameter(gl.ACTIVE_TEXTURE);
      this.gl_("deleteTexture", this.object("textures"));
      // If a framebuffer still has it, Chromium goes on drawing with it, although no unit has a texture any more.
      for (var i = 0; i < 4; i++) {
        gl.activeTexture(gl.TEXTURE0 + i);
        (isWebGL2 ? ["2D", "CUBE_MAP", "3D", "2D_ARRAY"] : ["2D", "CUBE_MAP"]).forEach(function (kind) {
          if (gl.getParameter(gl["TEXTURE_BINDING_" + kind]) === null) gl.bindTexture(gl["TEXTURE_" + kind], null);
        });
      }
      gl.activeTexture(active);
    }],
    [3, function () { this.gl_("isTexture", this.object("textures")); }],

    // Framebuffers
    [14, function (chance) { this.gl_("bindFramebuffer", this.name(["FRAMEBUFFER"]), chance.once(2) ? null : this.object("framebuffers")); }], [6, function () { this.gl_("bindRenderbuffer", this.name(["RENDERBUFFER"]), this.object("renderbuffers")); }],
    [6, function () { this.gl_("checkFramebufferStatus", this.name(["FRAMEBUFFER"])); }], [10, function () { this.gl_("framebufferRenderbuffer", this.name(["FRAMEBUFFER"]), this.name(PLACES), this.name(["RENDERBUFFER"]), this.object("renderbuffers")); }],
    [10, function (chance) { this.gl_("framebufferTexture2D", this.name(["FRAMEBUFFER"]), this.name(PLACES.concat([0x8CE1])), this.target(), this.object("textures"), 0); }],
    [1, function () { var it = this.object("textures"); if (it) this.gl_("framebufferTexture2D", this.gl.FRAMEBUFFER, this.name(PLACES), this.target(), it, 1); }],
    [6, function () { this.gl_("getFramebufferAttachmentParameter", this.name(["FRAMEBUFFER"]), this.name(PLACES), this.name(["FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE", "FRAMEBUFFER_ATTACHMENT_OBJECT_NAME", "FRAMEBUFFER_ATTACHMENT_TEXTURE_LEVEL", "FRAMEBUFFER_ATTACHMENT_TEXTURE_CUBE_MAP_FACE"])); }],
    [8, function () {
      var gl = this.gl, target = this.name(["RENDERBUFFER"]), format = this.name(RENDER_FORMATS), width = this.side(), height = this.side(), R = gl.RENDERBUFFER;
      // If nothing changes, the old pixels are still there in Chromium. OpenGL ES leaves open what there is. The size has
      // to do for this question, because Chromium's answer for the format can be one that it has refused.
      if (gl.getParameter(gl.RENDERBUFFER_BINDING) && gl.getRenderbufferParameter(R, gl.RENDERBUFFER_WIDTH) === width && gl.getRenderbufferParameter(R, gl.RENDERBUFFER_HEIGHT) === height) return;
      this.gl_("renderbufferStorage", target, format, width, height);
    }],
    [4, function () { this.gl_("getRenderbufferParameter", this.name(["RENDERBUFFER"]), this.name(["RENDERBUFFER_WIDTH", "RENDERBUFFER_HEIGHT", "RENDERBUFFER_INTERNAL_FORMAT", "RENDERBUFFER_RED_SIZE", "RENDERBUFFER_GREEN_SIZE", "RENDERBUFFER_BLUE_SIZE", "RENDERBUFFER_ALPHA_SIZE", "RENDERBUFFER_DEPTH_SIZE", "RENDERBUFFER_STENCIL_SIZE"])); }],
    [3, function () {
      var gl = this.gl, it = this.object("framebuffers"), isBound = it !== null && gl.getParameter(gl.FRAMEBUFFER_BINDING) === it;
      this.gl_("deleteFramebuffer", it);
      // If it had no stencil buffer, Chromium leaves the stencil test off until something is bound.
      if (isBound) this.gl_("bindFramebuffer", gl.FRAMEBUFFER, null);
    }],
    [3, function () { this.gl_("deleteRenderbuffer", this.object("renderbuffers")); }], [2, function () { this.gl_("isFramebuffer", this.object("framebuffers")); }], [2, function () { this.gl_("isRenderbuffer", this.object("renderbuffers")); }],
    [6, function (chance) { var e = this.ext("WEBGL_draw_buffers"), C = 0x8CE0; if (e) this.call(e, "drawBuffersWEBGL", [chance.pick([[C], [C, C + 1], [0, C + 1], [0], [], [0x405], [C + 1], [C, 0]])]); }],

    // Programs
    [3, function (chance) { this.shaders[chance.below(SLOTS.shaders)] = this.gl_("createShader", this.name(["VERTEX_SHADER", "FRAGMENT_SHADER"])); }], [3, function (chance) { var it = this.object("shaders"); if (it) this.gl_("shaderSource", it, chance.pick(chance.once(2) ? VERTEX : FRAGMENT)); }],
    [3, function () { var it = this.object("shaders"); if (it) this.gl_("compileShader", it); }], [3, function () { var it = this.object("shaders"); if (it) this.gl_("getShaderParameter", it, this.name(["COMPILE_STATUS", "SHADER_TYPE", "DELETE_STATUS"])); }], [2, function () { var it = this.object("shaders"); if (it) this.gl_("getShaderSource", it); }],
    [2, function () { this.gl_("deleteShader", this.object("shaders")); }], [2, function () { this.gl_("isShader", this.object("shaders")); }], [1, function (chance) { this.programs[chance.below(SLOTS.programs)] = this.gl_("createProgram"); }],
    [3, function () { var p = this.object("programs"), it = this.object("shaders"); if (p && it) this.gl_("attachShader", p, it); }], [2, function () { var p = this.object("programs"), it = this.object("shaders"); if (p && it) this.gl_("detachShader", p, it); }],
    [3, function (chance) { var p = this.object("programs"); if (p) this.gl_("bindAttribLocation", p, chance.pick([0, 1, 2, 3, 15, 99]), chance.pick(ATTRIBUTES)); }], [4, function () { var p = this.object("programs"); if (p) this.gl_("linkProgram", p); }], [2, function () { var p = this.object("programs"); if (p) { this.gl_("validateProgram", p); this.gl_("getProgramParameter", p, this.gl.VALIDATE_STATUS); } }],
    [10, function () { this.gl_("useProgram", this.object("programs")); }], [2, function () { this.gl_("deleteProgram", this.object("programs")); }], [2, function () { this.gl_("isProgram", this.object("programs")); }], [4, function () { var p = this.object("programs"); if (p) this.gl_("getProgramParameter", p, this.name(["LINK_STATUS", "DELETE_STATUS", "ATTACHED_SHADERS", "ACTIVE_ATTRIBUTES", "ACTIVE_UNIFORMS"])); }],
    [2, function () { var p = this.object("programs"); if (p) this.gl_("getAttachedShaders", p); }], [4, function (chance) { var p = this.object("programs"); if (p) this.gl_("getAttribLocation", p, chance.pick(ATTRIBUTES)); }], [8, function (chance) { var p = this.object("programs"); if (p) this.locations[chance.below(SLOTS.locations)] = this.gl_("getUniformLocation", p, chance.pick(UNIFORMS)); }],
    [2, function (chance) { var p = this.object("programs"); if (p) this.gl_("getActiveAttrib", p, chance.pick([0, 99])); }], [2, function () { var p = this.object("programs"); if (p) this.gl_("getActiveUniform", p, 99); }],
    [10, function (chance) { var n = chance.pick([1, 2, 3, 4, 4]), args = ["uniform" + n + "f", this.object("locations")]; while (args.length < n + 2) args.push(this.colour()); this.gl_.apply(this, args); }], [8, function (chance) { var n = chance.pick([1, 1, 1, 2, 3, 4]), args = ["uniform" + n + "i", this.object("locations")]; while (args.length < n + 2) args.push(chance.pick([0, 1, 2, 2, -1, 1000])); this.gl_.apply(this, args); }],
    [8, function (chance) { var n = chance.pick([1, 2, 3, 3, 4]), list = []; while (list.length < n * chance.pick([1, 1, 2, 3])) list.push(this.colour()); this.gl_("uniform" + n + "fv", this.object("locations"), chance.once(2) ? list : new Float32Array(list)); }], [5, function (chance) { var n = chance.pick([1, 1, 2]), list = []; while (list.length < n * chance.pick([1, 1, 2])) list.push(chance.below(3)); this.gl_("uniform" + n + "iv", this.object("locations"), chance.once(2) ? list : new Int32Array(list)); }],
    [6, function (chance) { var n = chance.pick([2, 3, 4, 4]), list = [], i; for (i = 0; i < n * n; i++) list.push(i % (n + 1) === 0 ? 1 : 0); if (chance.once(9)) list.push(1); this.gl_("uniformMatrix" + n + "fv", this.object("locations"), chance.once(9), list); }],
    [6, function () { var p = this.object("programs"), l = this.object("locations"); if (p && l) this.gl_("getUniform", p, l); }],

    // Extensions
    [14, function (chance) { var name = chance.pick(EXTENSIONS); this.extensions[name] = this.gl_("getExtension", name); }], [1, function () { this.gl_("getContextAttributes"); }], [1, function () { this.gl_("isContextLost"); }], [1, function () { this.gl_("flush"); this.gl_("finish"); }]
  ];
  function play(seed, count, skipped, options) {
    var player = new Player(seed, options), trace = [], left = {};
    (skipped || []).forEach(function (index) { left[index] = true; });
    for (var index = 0; index < count; index++) {
      if (typeof stepBegins === "function") stepBegins(index);
      trace.push(left[index] ? null : player.takeStep(index));
    }
    return trace;
  }
  play.parts = { Player: Player, SLOTS: SLOTS, STEPS: STEPS, ACROSS: ACROSS, UP: UP, draw: draw, mode: mode, setFilters: setFilters, makeVertices: makeVertices, makeIndices: makeIndices, withPlace: withPlace };
  return play;
})();
