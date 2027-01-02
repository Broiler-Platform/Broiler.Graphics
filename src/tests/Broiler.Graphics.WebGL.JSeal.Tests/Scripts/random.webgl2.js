// What random.js needs for WebGL 2: other shaders, formats and steps. A page loads this file behind that one. The steps of
// WebGL 1 stay, for most of them are part of WebGL 2 as well.

(function () {
  "use strict";
  var parts = play.parts, Player = parts.Player, SLOTS = parts.SLOTS, ACROSS = parts.ACROSS, UP = parts.UP, draw = parts.draw, mode = parts.mode, setFilters = parts.setFilters;
  SLOTS.samplers = 3; SLOTS.feedbacks = 2; SLOTS.queries = 3;

  // ---- what the calls get --------------------------------------------------------------------------------

  // The attributes have fixed places, and the buffer of makeVertices goes to place 0. From a texture that is not complete,
  // Chromium gets another alpha for whole numbers, so no shader looks at that.
  var HEAD = "#version 300 es\n", VERTEX = [
    HEAD + "layout(location = 0) in vec4 position; void main() { gl_Position = position; gl_PointSize = 5.0; }",
    HEAD + "layout(location = 0) in vec4 position; layout(location = 1) in vec4 tint; layout(std140) uniform Place { vec4 move; vec4 shade; }; out vec4 v; void main() { gl_Position = position + move; v = tint + shade; gl_PointSize = 3.0; }",
    HEAD + "layout(location = 0) in vec4 position; uniform mat4 turn; uniform mat3x2 shift; uniform bool isTurned; out vec2 at; void main() { gl_Position = isTurned ? turn * position : position; at = position.xy * 0.5 + 0.507 + shift[2]; gl_PointSize = 1.0; }",
    HEAD + "layout(location = 0) in vec4 position; layout(location = 2) in ivec4 whole; layout(location = 3) in uvec2 tally; flat out ivec4 w; flat out uvec2 c; void main() { gl_Position = position; w = whole; c = tally; gl_PointSize = 1.0; }",
    HEAD + "out vec2 at; flat out ivec4 w; flat out uvec2 c; void main() { vec2 corner = vec2(gl_VertexID % 3 == 1 ? 2.9 : -1.1, gl_VertexID % 3 == 2 ? 2.7 : -1.2); gl_Position = vec4(corner, float(gl_InstanceID) * 0.25 - 0.5, 1.0); at = corner * 0.5 + 0.507; w = ivec4(gl_VertexID, gl_InstanceID, 1, 2); c = uvec2(3, gl_InstanceID); gl_PointSize = 1.0; }",
    HEAD + "layout(location = 0) in vec4 position; out float a; out vec2 b; flat out ivec2 whole; void main() { a = position.x; b = position.yx * 2.0; whole = ivec2(gl_VertexID, gl_InstanceID); gl_Position = position; gl_PointSize = 1.0; }",
    HEAD + "in vec4 position; void main() { gl_Position = position }"
  ].map(parts.withPlace);
  var START = HEAD + "precision mediump float; precision mediump int; ", FRAGMENT = [
    START + "uniform vec4 colour; out vec4 o; void main() { o = colour; }",
    START + "in vec4 v; out vec4 o; void main() { o = v; }",
    START + "in vec2 at; uniform sampler2D image; out vec4 o; void main() { o = texture(image, at); }",
    START + "in vec2 at; uniform mediump sampler3D deep; uniform mediump sampler2DArray layers; out vec4 o; void main() { o = texture(deep, vec3(at, 0.3)) * 0.5 + texture(layers, vec3(at, 1.0)) * 0.5; }",
    START + "uniform mediump isampler2D wholes; out vec4 o; void main() { o = vec4(vec3(texelFetch(wholes, ivec2(0), 0).xyz) / 127.0, 1.0); }",
    START + "in vec2 at; uniform mediump usampler2D counts; out uvec4 o; void main() { o = uvec4(texture(counts, at).xyz, 1u); }",
    START + "flat in ivec4 w; flat in uvec2 c; out ivec4 o; void main() { o = w + ivec4(c, c); }",
    START + "uniform vec4 colour; layout(location = 0) out vec4 a; layout(location = 1) out vec4 b; void main() { a = colour; b = colour.wzyx; }",
    START + "uniform vec4 colour; uniform uvec3 tally; layout(location = 0) out vec4 a; layout(location = 1) out uvec4 b; void main() { a = colour; b = uvec4(tally, 7u); }",
    START + "uniform uvec3 tally; uniform uint one; uniform mat2x3 m; uniform int list[2]; out vec4 o; void main() { o = vec4(float(tally.x + tally.y + one) * 0.1, m[1].z, float(list[0] + list[1]) * 0.2, 1.0); }",
    START + "in vec2 at; uniform sampler2D image; uniform samplerCube cube; out vec4 o; void main() { o = textureLod(image, at, 1.0) * 0.5 + texture(cube, vec3(at * 2.0 - 1.0, 1.0)) * 0.5; }",
    START + "layout(std140) uniform Tones { vec4 tones[2]; int which; }; out vec4 o; void main() { o = tones[clamp(which, 0, 1)]; }",
    START + "out vec4 o; void main() { o = vec4(1); discard; }",
    START + "out vec4 o; void main() { o = vec4(nothing); }"
  ];
  var PAIRS = [[0, 0], [0, 0], [4, 0], [4, 0], [1, 1], [1, 1], [2, 2], [4, 2], [4, 3], [4, 3], [4, 4], [4, 5], [3, 6], [4, 6], [4, 7], [0, 7], [4, 8], [4, 9], [4, 10], [4, 11], [4, 11], [5, 0], [5, 0], [0, 12], [6, 0], [0, 13], [0, 1]];
  var UNIFORMS = ["colour", "move", "turn", "shift", "isTurned", "image", "deep", "layers", "wholes", "counts", "tally", "one", "m", "list", "list[0]", "list[1]", "list[2]", "cube", "tones", "tones[0]", "which", "nothing", "gl_X"];
  var ATTRIBUTES = ["position", "tint", "whole", "tally", "nothing", "gl_VertexID"], BLOCKS = ["Place", "Place", "Tones", "Tones", "nothing"];
  var EXTENSIONS = ["EXT_color_buffer_float", "EXT_color_buffer_half_float", "EXT_float_blend", "EXT_texture_filter_anisotropic", "OES_draw_buffers_indexed", "OES_texture_float_linear", "WEBGL_compressed_texture_s3tc", "WEBGL_multi_draw", "OES_texture_float"];

  // Internal formats with what goes along with them. The last one says what shaders get: fractions, or whole numbers with a
  // sign or without.
  var FORMATS = [["RGBA8", "RGBA", "UNSIGNED_BYTE", "f"], ["RGBA8", "RGBA", "UNSIGNED_BYTE", "f"], ["RGBA", "RGBA", "UNSIGNED_BYTE", "f"], ["RGB8", "RGB", "UNSIGNED_BYTE", "f"], ["R8", "RED", "UNSIGNED_BYTE", "f"], ["RG8", "RG", "UNSIGNED_BYTE", "f"],
    ["SRGB8_ALPHA8", "RGBA", "UNSIGNED_BYTE", "f"], ["RGB565", "RGB", "UNSIGNED_SHORT_5_6_5", "f"], ["RGBA4", "RGBA", "UNSIGNED_SHORT_4_4_4_4", "f"], ["RGB5_A1", "RGBA", "UNSIGNED_SHORT_5_5_5_1", "f"], ["RGB10_A2", "RGBA", "UNSIGNED_INT_2_10_10_10_REV", "f"],
    ["RGBA16F", "RGBA", "HALF_FLOAT", "f"], ["R32F", "RED", "FLOAT", "f"], ["RGBA32F", "RGBA", "FLOAT", "f"], ["R11F_G11F_B10F", "RGB", "UNSIGNED_INT_10F_11F_11F_REV", "f"], ["RGB9_E5", "RGB", "UNSIGNED_INT_5_9_9_9_REV", "f"], ["RGBA8_SNORM", "RGBA", "BYTE", "f"],
    ["RGBA8I", "RGBA_INTEGER", "BYTE", "i"], ["R16I", "RED_INTEGER", "SHORT", "i"], ["RG32I", "RG_INTEGER", "INT", "i"], ["RGBA8UI", "RGBA_INTEGER", "UNSIGNED_BYTE", "u"], ["R16UI", "RED_INTEGER", "UNSIGNED_SHORT", "u"], ["RGBA32UI", "RGBA_INTEGER", "UNSIGNED_INT", "u"],
    ["LUMINANCE", "LUMINANCE", "UNSIGNED_BYTE", "f"], ["ALPHA", "ALPHA", "UNSIGNED_BYTE", "f"]];
  var DEPTHS = [["DEPTH_COMPONENT16", "DEPTH_COMPONENT", "UNSIGNED_SHORT"], ["DEPTH_COMPONENT24", "DEPTH_COMPONENT", "UNSIGNED_INT"], ["DEPTH24_STENCIL8", "DEPTH_STENCIL", "UNSIGNED_INT_24_8"], ["DEPTH_COMPONENT32F", "DEPTH_COMPONENT", "FLOAT"]];
  var COLOURS = ["RGBA8", "RGBA8", "RGBA8", "RGB8", "R8", "RGB565", "RGBA4", "RGB10_A2", "SRGB8_ALPHA8", "RGBA8I", "RGBA8UI", "R16UI", "RGBA16F", "RGBA32F"];
  var TARGETS = ["TEXTURE_2D", "TEXTURE_2D", "TEXTURE_2D", "TEXTURE_3D", "TEXTURE_3D", "TEXTURE_2D_ARRAY", "TEXTURE_2D_ARRAY", "TEXTURE_CUBE_MAP"];
  var BUFFER_TARGETS = ["ARRAY_BUFFER", "ARRAY_BUFFER", "ELEMENT_ARRAY_BUFFER", "COPY_READ_BUFFER", "COPY_WRITE_BUFFER", "UNIFORM_BUFFER", "UNIFORM_BUFFER", "TRANSFORM_FEEDBACK_BUFFER", "PIXEL_PACK_BUFFER", "PIXEL_UNPACK_BUFFER"];
  var PARAMETERS = ["COPY_READ_BUFFER_BINDING", "COPY_WRITE_BUFFER_BINDING", "DRAW_BUFFER0", "DRAW_BUFFER1", "DRAW_FRAMEBUFFER_BINDING", "FRAGMENT_SHADER_DERIVATIVE_HINT", "PACK_ROW_LENGTH", "PACK_SKIP_PIXELS", "PACK_SKIP_ROWS",
    "PIXEL_PACK_BUFFER_BINDING", "PIXEL_UNPACK_BUFFER_BINDING", "RASTERIZER_DISCARD", "READ_BUFFER", "READ_FRAMEBUFFER_BINDING", "SAMPLER_BINDING", "TEXTURE_BINDING_2D_ARRAY", "TEXTURE_BINDING_3D", "TRANSFORM_FEEDBACK_ACTIVE",
    "TRANSFORM_FEEDBACK_BINDING", "TRANSFORM_FEEDBACK_BUFFER_BINDING", "TRANSFORM_FEEDBACK_PAUSED", "UNIFORM_BUFFER_BINDING", "UNPACK_IMAGE_HEIGHT", "UNPACK_ROW_LENGTH", "UNPACK_SKIP_IMAGES", "UNPACK_SKIP_PIXELS", "UNPACK_SKIP_ROWS", "VERTEX_ARRAY_BINDING"];
  var WRAPS = ["REPEAT", "CLAMP_TO_EDGE", "CLAMP_TO_EDGE", "MIRRORED_REPEAT"], FILTERS = ["NEAREST", "NEAREST", "LINEAR"], MODES = ["POINTS", "POINTS", "TRIANGLES", "LINES"];
  var QUERIES = ["ANY_SAMPLES_PASSED", "ANY_SAMPLES_PASSED_CONSERVATIVE", "TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN"];

  // ---- help ----------------------------------------------------------------------------------------------

  Player.prototype.numbers = function (count, type, isPlain) {
    var gl = this.gl, chance = this.chance, list, i, one = [chance.below(6) * 51, chance.below(6) * 51, chance.below(6) * 51, chance.pick([255, 255, 204, 102, 0])], halves = [0, 0x3400, 0x3800, 0x3C00];
    switch (type) {
      case gl.UNSIGNED_BYTE: list = new Uint8Array(count); for (i = 0; i < count; i++) list[i] = isPlain ? one[i % 4] : chance.below(256); return list;
      case gl.BYTE: list = new Int8Array(count); for (i = 0; i < count; i++) list[i] = isPlain ? one[i % 4] >> 1 : chance.below(256); return list;
      case gl.SHORT: list = new Int16Array(count); for (i = 0; i < count; i++) list[i] = chance.below(200) - 100; return list;
      case gl.INT: list = new Int32Array(count); for (i = 0; i < count; i++) list[i] = chance.below(200) - 100; return list;
      case gl.FLOAT: list = new Float32Array(count); for (i = 0; i < count; i++) list[i] = one[i % 4] / 255; return list;
      case gl.HALF_FLOAT: list = new Uint16Array(count); for (i = 0; i < count; i++) list[i] = chance.pick(halves); return list;
      case gl.UNSIGNED_INT: list = new Uint32Array(count); for (i = 0; i < count; i++) list[i] = chance.below(200); return list;
      case gl.UNSIGNED_INT_10F_11F_11F_REV: list = new Uint32Array(count); for (i = 0; i < count; i++) list[i] = chance.pick([0, 0x380, 0x3C0]) | chance.pick([0, 0x380, 0x3C0]) << 11 | chance.pick([0, 0x1C0, 0x1E0]) << 22; return list;
      case gl.UNSIGNED_INT_5_9_9_9_REV: list = new Uint32Array(count); for (i = 0; i < count; i++) list[i] = chance.pick([0, 64, 128, 255]) | chance.pick([0, 64, 128, 255]) << 9 | chance.pick([0, 64, 128, 255]) << 18 | 16 << 27; return list;
      case gl.UNSIGNED_INT_2_10_10_10_REV: case gl.UNSIGNED_INT_24_8: list = new Uint32Array(count); for (i = 0; i < count; i++) list[i] = chance.below(4294967296); return list;
      default: list = new Uint16Array(count); for (i = 0; i < count; i++) list[i] = chance.below(65536); return list;
    }
  };
  // How many elements a texel has.
  Player.prototype.elements = function (format, type) {
    var gl = this.gl;
    if ([gl.UNSIGNED_SHORT_5_6_5, gl.UNSIGNED_SHORT_4_4_4_4, gl.UNSIGNED_SHORT_5_5_5_1, gl.UNSIGNED_INT_2_10_10_10_REV, gl.UNSIGNED_INT_10F_11F_11F_REV, gl.UNSIGNED_INT_5_9_9_9_REV, gl.UNSIGNED_INT_24_8].indexOf(type) >= 0) return 1;
    return format === gl.RGBA || format === gl.RGBA_INTEGER ? 4 : format === gl.RGB || format === gl.RGB_INTEGER ? 3 : format === gl.RG || format === gl.RG_INTEGER || format === gl.LUMINANCE_ALPHA ? 2 : 1;
  };
  // Enough for rows that start at multiples of 8 bytes, and now and then too few or none.
  Player.prototype.block = function (width, height, depth, format, type) {
    var chance = this.chance, area = Math.max(width, 0) * Math.max(height, 0) * Math.max(depth, 0);
    if (chance.once(6)) return null;
    if (area > 2048) area = 16, width = height = 4, depth = 1;
    var count = Math.ceil(Math.max(width, 0) * this.elements(format, type) / 8) * 8 * Math.max(height, 0) * Math.max(depth, 0);
    return this.numbers(chance.once(20) ? chance.below(count + 1) : count, type, chance.once(2));
  };
  Player.prototype.format = function () {
    var gl = this.gl, chance = this.chance, it = chance.pick(chance.once(8) ? DEPTHS : FORMATS), result = [gl[it[0]], gl[it[1]], gl[it[2]]];
    if (chance.once(40)) result[1] = this.name(["RGBA", "RED", "RGBA_INTEGER", "DEPTH_COMPONENT"]);
    if (chance.once(40)) result[2] = this.name(["UNSIGNED_BYTE", "FLOAT", "HALF_FLOAT", "INT"]);
    return result;
  };
  // Asking for the bits of a framebuffer whose colours differ would be an error.
  Player.prototype.tolerance = function () { return 8; };
  Player.prototype.isVolume = function (target) { return target === this.gl.TEXTURE_3D || target === this.gl.TEXTURE_2D_ARRAY; };
  Player.prototype.depth = function () { return this.chance.pick([1, 2, 2, 3, 4, 4]); };
  // Chromium ends its whole process if it has to multiply texels of these types with their alpha. After getExtension, it
  // reads from the framebuffer that is drawn into, until both are bound again. And it forgets which colours are drawn into if
  // something about a framebuffer changes, so this says it once more.
  var call = Player.prototype.gl_;
  Player.prototype.gl_ = function (name) {
    var gl = this.gl, list = [], i, answer;
    if (/^tex(Sub)?Image2D/.test(name) && [gl.BYTE, gl.SHORT, gl.INT, gl.UNSIGNED_INT].indexOf(arguments[8]) >= 0) gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    answer = call.apply(this, arguments);
    if (!/^(framebuffer(Texture|Renderbuffer)|renderbufferStorage|(copyT|t)ex(Image|Storage|Parameter)|generateMipmap|delete(Texture|Renderbuffer)|getExtension)/.test(name)) return answer;
    if (name === "getExtension") {
      i = gl.getParameter(gl.READ_FRAMEBUFFER_BINDING);
      gl.bindFramebuffer(gl.FRAMEBUFFER, gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING));
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, i);
    }
    for (i = 0; i < 8; i++) list.push(gl.getParameter(gl.DRAW_BUFFER0 + i));
    gl.drawBuffers(gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING) === null ? [list[0]] : list);
    return answer;
  };
  Player.prototype.place = function () { return this.chance.pick([0, 0, 0, 1, 1, 2, 3, 99]); };

  // The colours of the framebuffer that is read from, whatever kind of numbers they are, in bytes or close to that.
  Player.prototype.picture = function () {
    var gl = this.gl, R = gl.READ_FRAMEBUFFER, own = gl.getParameter(gl.READ_FRAMEBUFFER_BINDING), from = gl.getParameter(gl.READ_BUFFER), names = [gl.PACK_ALIGNMENT, gl.PACK_ROW_LENGTH, gl.PACK_SKIP_PIXELS, gl.PACK_SKIP_ROWS];
    if (from === gl.NONE || gl.checkFramebufferStatus(R) !== gl.FRAMEBUFFER_COMPLETE || gl.getParameter(gl.TRANSFORM_FEEDBACK_ACTIVE) && gl.getParameter(gl.PIXEL_PACK_BUFFER_BINDING)) { gl.getError(); return null; }
    if (own && gl.getFramebufferAttachmentParameter(R, from, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE) === gl.NONE) { gl.getError(); return null; }
    var kind = gl.getFramebufferAttachmentParameter(R, from, gl.FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE), buffer = gl.getParameter(gl.PIXEL_PACK_BUFFER_BINDING), before = names.map(function (name) { return gl.getParameter(name); });
    var blue = gl.getFramebufferAttachmentParameter(R, from, gl.FRAMEBUFFER_ATTACHMENT_BLUE_SIZE), tolerance = kind === gl.INT || kind === gl.UNSIGNED_INT ? 0 : blue === 4 ? 18 : blue === 5 ? 9 : 8;
    gl.getError();
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, null);
    names.forEach(function (name, i) { gl.pixelStorei(name, i ? 0 : 4); });
    var list = kind === gl.INT ? new Int32Array(256) : kind === gl.UNSIGNED_INT ? new Uint32Array(256) : kind === gl.FLOAT ? new Float32Array(256) : new Uint8Array(256);
    gl.readPixels(0, 0, 8, 8, kind === gl.INT || kind === gl.UNSIGNED_INT ? gl.RGBA_INTEGER : gl.RGBA, kind === gl.INT ? gl.INT : kind === gl.UNSIGNED_INT ? gl.UNSIGNED_INT : kind === gl.FLOAT ? gl.FLOAT : gl.UNSIGNED_BYTE, list);
    names.forEach(function (name, i) { gl.pixelStorei(name, before[i]); });
    gl.bindBuffer(gl.PIXEL_PACK_BUFFER, buffer);
    var error = gl.getError(), result = [tolerance];
    for (var i = 0; i < 256; i++) result.push(kind === gl.FLOAT ? Math.round(Math.max(-1e6, Math.min(1e6, list[i])) * 255) : list[i]);
    return error ? [error] : result;
  };

  // ---- scenes --------------------------------------------------------------------------------------------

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
    if (pair[0] === 5) this.gl_("transformFeedbackVaryings", result, chance.pick([["a"], ["a"], ["b", "a"], ["whole"], ["gl_Position"], ["a", "nothing"], []]), this.name(["INTERLEAVED_ATTRIBS", "INTERLEAVED_ATTRIBS", "SEPARATE_ATTRIBS"]));
    this.gl_("linkProgram", result);
    this.gl_("getProgramParameter", result, gl.LINK_STATUS);
    if (!chance.once(5)) this.gl_("useProgram", result);
    for (k = 0; k < 3; k++) this.locations[k] = this.gl_("getUniformLocation", result, chance.pick(UNIFORMS));
    if (gl.getParameter(gl.CURRENT_PROGRAM) !== result) return;
    var place = function (name) { var it = gl.getUniformLocation(result, name); gl.getError(); return it; }, unit = 0, self = this;
    if ((k = place("colour"))) this.gl_("uniform4f", this.locations[7] = k, this.colour(), this.colour(), this.colour(), this.colour());
    if ((k = place("tally"))) this.gl_("uniform3ui", this.locations[6] = k, chance.below(5), chance.below(5), chance.below(300));
    // Samplers of different types need different units.
    ["image", "deep", "layers", "wholes", "counts", "cube"].forEach(function (name) { var k = place(name); if (k && !chance.once(8)) self.gl_("uniform1i", self.locations[3 + unit % 3] = k, unit++); });
    if (gl.getProgramParameter(result, gl.ACTIVE_UNIFORM_BLOCKS) > 0 && !chance.once(8)) {
      var b = chance.below(SLOTS.buffers), index = chance.pick([0, 0, 1, 3]);
      this.buffers[b] = this.gl_("createBuffer");
      this.gl_("bindBufferBase", gl.UNIFORM_BUFFER, index, this.buffers[b]);
      this.gl_("bufferData", gl.UNIFORM_BUFFER, new Float32Array([this.colour(), this.colour(), 0, 1, this.colour(), this.colour(), this.colour(), 1, 0, 0, 0, 0]), gl.DYNAMIC_DRAW);
      if (index) this.gl_("uniformBlockBinding", result, 0, index);
    }
  }

  function makeTexture(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.textures), target = gl[chance.pick(TARGETS)], isVolume = this.isVolume(target), side = chance.pick([1, 2, 4, 4, 8, 3]), depth = this.depth(), it = this.format(), i;
    this.textures[slot] = this.gl_("createTexture");
    this.gl_("activeTexture", gl.TEXTURE0 + chance.below(3));
    this.gl_("bindTexture", target, this.textures[slot]);
    if (chance.once(2)) {
      var levels = chance.pick([1, 1, 2, 3]);
      if (isVolume) { this.gl_("texStorage3D", target, levels, it[0], side, side, depth); this.gl_("texSubImage3D", target, 0, 0, 0, 0, side, side, depth, it[1], it[2], this.block(side, side, depth, it[1], it[2])); }
      else { this.gl_("texStorage2D", target, levels, it[0], side, side); this.gl_("texSubImage2D", target === gl.TEXTURE_CUBE_MAP ? gl.TEXTURE_CUBE_MAP_POSITIVE_Z : target, 0, 0, 0, side, side, it[1], it[2], this.block(side, side, 1, it[1], it[2])); }
    } else if (isVolume) this.gl_("texImage3D", target, 0, it[0], side, side, depth, 0, it[1], it[2], this.block(side, side, depth, it[1], it[2]));
    else for (i = 0; i < (target === gl.TEXTURE_CUBE_MAP ? 6 : 1); i++) this.gl_("texImage2D", target === gl.TEXTURE_CUBE_MAP ? gl.TEXTURE_CUBE_MAP_POSITIVE_X + i : target, 0, it[0], side, side, 0, it[1], it[2], this.block(side, side, 1, it[1], it[2]));
    if (!chance.once(5)) setFilters(this, target, chance.once(3) ? gl.LINEAR : gl.NEAREST);
    if (chance.once(2)) { this.gl_("texParameteri", target, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); this.gl_("texParameteri", target, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); this.gl_("texParameteri", target, gl.TEXTURE_WRAP_R, gl.CLAMP_TO_EDGE); }
    if (chance.once(5)) this.gl_("generateMipmap", target);
  }

  function makeFramebuffer(chance) {
    var gl = this.gl, slot = chance.below(SLOTS.framebuffers), side = chance.pick([4, 8, 8, 5]), count = chance.pick([1, 1, 2, 2]), samples = chance.once(8) ? 4 : 0, places = [], i;
    this.framebuffers[slot] = this.gl_("createFramebuffer");
    this.gl_("bindFramebuffer", chance.once(4) ? gl.DRAW_FRAMEBUFFER : gl.FRAMEBUFFER, this.framebuffers[slot]);
    for (i = 0; i < count; i++) {
      var format = gl[chance.pick(COLOURS)], at = gl.COLOR_ATTACHMENT0 + i, how = samples ? 2 : chance.below(3);
      if (how === 0) {
        var t = chance.below(SLOTS.textures);
        this.textures[t] = this.gl_("createTexture");
        this.gl_("bindTexture", gl.TEXTURE_2D, this.textures[t]);
        this.gl_("texStorage2D", gl.TEXTURE_2D, chance.pick([1, 1, 2]), format, side, side);
        setFilters(this, gl.TEXTURE_2D, gl.NEAREST);
        this.gl_("framebufferTexture2D", gl.DRAW_FRAMEBUFFER, at, gl.TEXTURE_2D, this.textures[t], 0);
        if (chance.once(2)) this.gl_("bindTexture", gl.TEXTURE_2D, null);
      } else if (how === 1) {
        var l = chance.below(SLOTS.textures), target = chance.once(2) ? gl.TEXTURE_3D : gl.TEXTURE_2D_ARRAY;
        this.textures[l] = this.gl_("createTexture");
        this.gl_("bindTexture", target, this.textures[l]);
        this.gl_("texStorage3D", target, 1, format, side, side, 3);
        setFilters(this, target, gl.NEAREST);
        this.gl_("framebufferTextureLayer", gl.DRAW_FRAMEBUFFER, at, this.textures[l], 0, chance.below(3));
        if (chance.once(2)) this.gl_("bindTexture", target, null);
      } else {
        var r = chance.below(SLOTS.renderbuffers);
        this.renderbuffers[r] = this.gl_("createRenderbuffer");
        this.gl_("bindRenderbuffer", gl.RENDERBUFFER, this.renderbuffers[r]);
        if (samples) { this.isExact = false; this.gl_("renderbufferStorageMultisample", gl.RENDERBUFFER, samples, format, side, side); } else this.gl_("renderbufferStorage", gl.RENDERBUFFER, format, side, side);
        this.gl_("framebufferRenderbuffer", gl.DRAW_FRAMEBUFFER, at, gl.RENDERBUFFER, this.renderbuffers[r]);
      }
      places.push(at);
    }
    if (chance.once(3)) {
      var d = chance.below(SLOTS.renderbuffers), pair = chance.pick([["DEPTH_COMPONENT16", "DEPTH_ATTACHMENT"], ["DEPTH24_STENCIL8", "DEPTH_STENCIL_ATTACHMENT"], ["DEPTH_COMPONENT32F", "DEPTH_ATTACHMENT"], ["STENCIL_INDEX8", "STENCIL_ATTACHMENT"]]);
      this.renderbuffers[d] = this.gl_("createRenderbuffer");
      this.gl_("bindRenderbuffer", gl.RENDERBUFFER, this.renderbuffers[d]);
      if (samples) this.gl_("renderbufferStorageMultisample", gl.RENDERBUFFER, samples, gl[pair[0]], side, side); else this.gl_("renderbufferStorage", gl.RENDERBUFFER, gl[pair[0]], side, side);
      this.gl_("framebufferRenderbuffer", gl.DRAW_FRAMEBUFFER, gl[pair[1]], gl.RENDERBUFFER, this.renderbuffers[d]);
    }
    if (!chance.once(5)) this.gl_("drawBuffers", places);
    this.gl_("checkFramebufferStatus", gl.DRAW_FRAMEBUFFER);
  }

  // Gives a texture that a shader has already seen something else, as pages do with a picture that comes later. Drivers keep
  // things from before, and must not show them.
  function changeTexture(chance) {
    var gl = this.gl, program = gl.getParameter(gl.CURRENT_PROGRAM), kinds = { image: "TEXTURE_2D", deep: "TEXTURE_3D", layers: "TEXTURE_2D_ARRAY", cube: "TEXTURE_CUBE_MAP" };
    var names = Object.keys(kinds).filter(function (name) { return program && gl.getUniformLocation(program, name); });
    gl.getError();
    if (!names.length) return;
    var name = chance.pick(names), target = gl[kinds[name]], isVolume = this.isVolume(target), isCube = name === "cube", self = this;
    var fill = function (level, width, height, depth, it, isPart) {
      for (var i = 0; i < (isCube ? 6 : 1); i++) {
        var side = isCube ? gl.TEXTURE_CUBE_MAP_POSITIVE_X + i : target, texels = self.block(width, height, depth, it[1], it[2]);
        if (isVolume && isPart) self.gl_("texSubImage3D", side, level, 0, 0, 0, width, height, depth, it[1], it[2], texels);
        else if (isVolume) self.gl_("texImage3D", side, level, it[0], width, height, depth, 0, it[1], it[2], texels);
        else if (isPart) self.gl_("texSubImage2D", side, level, 0, 0, width, height, it[1], it[2], texels);
        else self.gl_("texImage2D", side, level, it[0], width, height, 0, it[1], it[2], texels);
      }
    };
    var it = [gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE], width = chance.pick([1, 2, 4, 4, 8]), height = isCube || chance.once(2) ? width : chance.pick([1, 1, 2, 4]), depth = isVolume ? this.depth() : 1, level = chance.pick([0, 0, 0, 1, 2]), slot = chance.below(SLOTS.textures);
    // Mesa makes no smaller versions of a thin block whose first level is not 0, if there is something else on level 0.
    if (name === "deep" && level) { width = Math.max(width, 2); height = Math.max(height, 2); depth = 2; }
    this.gl_("activeTexture", gl.TEXTURE0 + gl.getUniform(program, gl.getUniformLocation(program, name)));
    this.textures[slot] = this.gl_("createTexture");
    this.gl_("bindTexture", target, this.textures[slot]);
    setFilters(this, target, chance.once(3) ? gl.LINEAR : gl.NEAREST);
    fill(0, 1, 1, 1, it);
    draw(this, gl, "drawArrays", [gl.TRIANGLES, 0, 3]);
    if (chance.once(2)) {
      if (isVolume) this.gl_("texStorage3D", target, chance.pick([1, 2]), it[0], width, height, depth); else this.gl_("texStorage2D", target, chance.pick([1, 2]), it[0], width, height);
      fill(level = 0, width, height, depth, it, true);
    } else {
      if (level) this.gl_("texParameteri", target, gl.TEXTURE_BASE_LEVEL, level);
      fill(level, width, height, depth, it);
    }
    if (chance.once(2)) { this.gl_("generateMipmap", target); if (chance.once(2)) this.gl_("texParameteri", target, gl.TEXTURE_BASE_LEVEL, level + 1); }
    draw(this, gl, "drawArrays", [gl.TRIANGLES, 0, 3]);
  }

  // To make room for other levels, a driver moves a texture. A framebuffer that has it must not notice.
  function moveTexture(chance) {
    var gl = this.gl, T = gl.TEXTURE_2D, F = gl.FRAMEBUFFER, slot = chance.below(SLOTS.textures), f = chance.below(SLOTS.framebuffers), side = chance.pick([4, 8]), role = this.name(["READ_FRAMEBUFFER", "READ_FRAMEBUFFER", "DRAW_FRAMEBUFFER", "FRAMEBUFFER"]), i;
    this.textures[slot] = this.gl_("createTexture");
    this.gl_("bindTexture", T, this.textures[slot]);
    setFilters(this, T, gl.NEAREST);
    this.gl_("texImage2D", T, 0, gl.RGBA8, side, side, 0, gl.RGBA, gl.UNSIGNED_BYTE, this.block(side, side, 1, gl.RGBA, gl.UNSIGNED_BYTE));
    this.framebuffers[f] = this.gl_("createFramebuffer");
    this.gl_("bindFramebuffer", F, this.framebuffers[f]);
    this.gl_("framebufferTexture2D", F, gl.COLOR_ATTACHMENT0, T, this.textures[slot], 0);
    this.picture();
    this.gl_("bindFramebuffer", F, null);
    this.gl_("bindFramebuffer", role, this.framebuffers[f]);
    if (chance.once(2)) this.gl_("generateMipmap", T);
    else {
      for (i = 1; side >> i; i++) this.gl_("texImage2D", T, i, gl.RGBA8, side >> i, side >> i, 0, gl.RGBA, gl.UNSIGNED_BYTE, this.block(side >> i, side >> i, 1, gl.RGBA, gl.UNSIGNED_BYTE));
      this.gl_("texParameteri", T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
      if (role === gl.READ_FRAMEBUFFER) draw(this, gl, "drawArrays", [gl.TRIANGLES, 0, 3]);
    }
    this.gl_("texSubImage2D", T, 0, 0, 0, side, 2, gl.RGBA, gl.UNSIGNED_BYTE, this.block(side, 2, 1, gl.RGBA, gl.UNSIGNED_BYTE));
    if (role === gl.DRAW_FRAMEBUFFER) this.gl_("bindFramebuffer", gl.READ_FRAMEBUFFER, this.framebuffers[f]);
    this.hasDrawn = true;
  }

  // Captures a few points, and looks at them.
  function capture(chance) {
    var gl = this.gl, B = gl.TRANSFORM_FEEDBACK_BUFFER, slot = chance.below(SLOTS.buffers), kind = this.name(MODES), list = new Float32Array(12), i;
    this.buffers[slot] = this.gl_("createBuffer");
    this.gl_("bindBufferBase", B, 0, this.buffers[slot]);
    this.gl_("bufferData", B, chance.pick([48, 48, 24, 8]), gl.DYNAMIC_READ);
    this.gl_("beginTransformFeedback", kind);
    if (kind !== gl.POINTS || chance.once(2)) this.isExact = this.isExact && kind === gl.TRIANGLES;
    draw(this, gl, "drawArrays", [chance.once(9) ? gl.TRIANGLES : kind, 0, 3]);
    if (!chance.once(8)) this.gl_("endTransformFeedback");
    if (gl.getBufferParameter(B, gl.BUFFER_SIZE) !== 48 || gl.getError()) return;
    this.gl_("getBufferSubData", B, 0, list);
    for (i = 0; i < 12; i++) if (!(Math.abs(list[i]) < 1e6)) list[i] = 0;
    this.calls.push("// captured");
    this.answers.push(this.show(list));
  }

  var scenes = [makeProgram, makeProgram, parts.makeVertices, parts.makeVertices, makeTexture, makeFramebuffer, parts.makeIndices];

  // ---- steps ---------------------------------------------------------------------------------------------

  function withProgram(body) { return function (chance) { var it = this.object("programs"); if (it) body.call(this, chance, it); }; }
  // The first five of the others are scenes, and the last ones are about extensions.
  var STEPS = parts.STEPS.slice(5, -4).concat([
    [16, makeProgram], [14, parts.makeVertices], [20, makeTexture], [16, makeFramebuffer], [6, parts.makeIndices], [8, capture], [12, changeTexture], [8, moveTexture],

    // Drawing
    [20, function (chance) { draw(this, this.gl, "drawArraysInstanced", [mode(this, chance), 0, 3, chance.pick([0, 1, 1, 2, 3, -1])]); }], [10, function (chance) { draw(this, this.gl, "drawElementsInstanced", [mode(this, chance), 3, this.name(["UNSIGNED_BYTE", "UNSIGNED_SHORT"]), 0, chance.pick([0, 1, 1, 2, -1])]); }],
    [6, function (chance) { draw(this, this.gl, "drawRangeElements", [mode(this, chance), chance.pick([0, 0, 1]), chance.pick([2, 2, 3, 0]), 3, this.name(["UNSIGNED_BYTE", "UNSIGNED_SHORT"]), 0]); }],
    [6, function (chance) { this.gl_("vertexAttribDivisor", chance.pick([0, 1, 2, 3, 99]), chance.pick([0, 0, 1, 2])); }],
    [8, function (chance) { var e = this.ext("WEBGL_multi_draw"); if (e) draw(this, e, "multiDrawArraysWEBGL", [mode(this, chance), [0, 0, 1], chance.pick([0, 0, 1]), [3, 3, 2], 0, chance.pick([0, 1, 2, 2, 3, -1])]); }],
    [14, function (chance) { var gl = this.gl, at = chance.pick([0, 0, 0, 1, 1, 2, 9]), v = [this.part(), this.part(), this.part(), this.part()]; draw(this, gl, "clearBufferfv", [this.name(["COLOR", "COLOR", "COLOR", "DEPTH"]), at, chance.once(9) ? v.slice(1) : v]); }],
    [8, function (chance) { draw(this, this.gl, "clearBufferiv", [this.name(["COLOR", "COLOR", "STENCIL"]), chance.pick([0, 0, 1]), [chance.below(200) - 100, chance.below(99), 3, 4]]); }], [8, function (chance) { draw(this, this.gl, "clearBufferuiv", [this.name(["COLOR"]), chance.pick([0, 0, 1]), [chance.below(200), chance.below(99), 3, 4]]); }],
    [4, function (chance) { draw(this, this.gl, "clearBufferfi", [this.name(["DEPTH_STENCIL"]), chance.pick([0, 0, 0, 1]), this.part(), this.small()]); }],
    [10, function (chance) { var gl = this.gl, C = gl.COLOR_ATTACHMENT0; this.gl_("drawBuffers", chance.pick([[C], [C, C + 1], [gl.NONE, C + 1], [gl.NONE], [gl.NONE, gl.NONE], [gl.BACK], [C + 1], [C, gl.NONE]])); }], [10, function (chance) { var gl = this.gl, C = gl.COLOR_ATTACHMENT0; this.gl_("readBuffer", chance.pick([C, C, C + 1, gl.BACK, gl.NONE, 7])); this.hasDrawn = true; }],
    [16, function (chance) {
      // Where a pixel would lie exactly between two others, each implementation takes another one.
      var gl = this.gl, size = chance.pick([8, 8, 4, 5]), scale = size === 4 ? chance.pick([1, 2]) : 1, x = chance.pick([0, 0, 1, -2]), y = chance.pick([0, 0, 2]), flips = chance.once(4);
      draw(this, gl, "blitFramebuffer", [0, 0, size, size, flips ? x + size * scale : x, y, flips ? x : x + size * scale, y + size * scale, chance.pick([0x4000, 0x4000, 0x4000, 0x100, 0x400, 0x4500, 1]), chance.once(6) ? this.name(["LINEAR"]) : gl.NEAREST]);
    }],
    [10, function (chance) {
      var gl = this.gl, it = chance.pick([["RGBA", "UNSIGNED_BYTE"], ["RGBA", "FLOAT"], ["RGBA", "HALF_FLOAT"], ["RGBA_INTEGER", "INT"], ["RGBA_INTEGER", "UNSIGNED_INT"], ["RGBA_INTEGER", "UNSIGNED_BYTE"], ["RED_INTEGER", "UNSIGNED_SHORT"], ["RGBA", "UNSIGNED_INT_2_10_10_10_REV"], ["RED", "UNSIGNED_BYTE"]]);
      if (gl.getParameter(gl.PIXEL_PACK_BUFFER_BINDING)) this.gl_("readPixels", 0, 0, chance.pick([1, 2, 4]), 1, gl[it[0]], gl[it[1]], chance.pick([0, 0, 4, 8, 3, 1000, -4])); else this.gl_("readPixels", 0, 0, chance.pick([4, 8, 3]), 4, gl[it[0]], gl[it[1]], this.numbers(chance.once(9) ? 5 : 128, gl[it[1]], true), chance.pick([0, 0, 1, 500]));
    }],

    // State
    [30, function (chance) { this.gl_("getParameter", this.gl[chance.pick(PARAMETERS)]); }], [4, function () { var name = this.chance.once(3) ? "disable" : "enable"; if (this.chance.once(3)) this.gl_(name, this.name(["RASTERIZER_DISCARD"])); else this.gl_("disable", this.gl.RASTERIZER_DISCARD); }],
    [10, function (chance) { this.gl_("pixelStorei", this.name(["PACK_ROW_LENGTH", "PACK_SKIP_PIXELS", "PACK_SKIP_ROWS", "UNPACK_ROW_LENGTH", "UNPACK_IMAGE_HEIGHT", "UNPACK_SKIP_PIXELS", "UNPACK_SKIP_ROWS", "UNPACK_SKIP_IMAGES"]), chance.pick([0, 0, 0, 0, 1, 2, 8, -1])); }],
    [8, function (chance) { this.gl_("getIndexedParameter", this.name(["UNIFORM_BUFFER_BINDING", "UNIFORM_BUFFER_SIZE", "UNIFORM_BUFFER_START", "TRANSFORM_FEEDBACK_BUFFER_BINDING", "TRANSFORM_FEEDBACK_BUFFER_SIZE", "TRANSFORM_FEEDBACK_BUFFER_START", "BLEND_EQUATION_RGB", "COLOR_WRITEMASK"]), chance.pick([0, 0, 1, 3, 99])); }],
    [8, function (chance) { var e = this.ext("OES_draw_buffers_indexed"), F = ["ONE", "ZERO", "SRC_ALPHA", "ONE_MINUS_SRC_ALPHA", "DST_COLOR", "CONSTANT_ALPHA", "CONSTANT_COLOR"]; if (!e) return; switch (chance.below(5)) { case 0: this.call(e, "enableiOES", [this.name(["BLEND"]), chance.pick([0, 1, 1, 99])]); break; case 1: this.call(e, "disableiOES", [this.gl.BLEND, chance.pick([0, 1])]); break; case 2: this.call(e, "blendFunciOES", [chance.pick([0, 1, 1]), this.name(F), this.name(F)]); break; case 3: this.call(e, "blendEquationiOES", [chance.pick([0, 1, 1]), this.name(["FUNC_ADD", "MAX", "MIN", "FUNC_SUBTRACT"])]); break; default: this.call(e, "colorMaskiOES", [chance.pick([0, 1, 1]), this.isTrue(), true, this.isTrue(), true]); } }],

    // Buffers and vertices
    [20, function () { this.gl_("bindBuffer", this.name(BUFFER_TARGETS), this.object("buffers")); }], [10, function () { this.gl_("bindBuffer", this.name(["PIXEL_PACK_BUFFER", "PIXEL_UNPACK_BUFFER", "COPY_READ_BUFFER", "COPY_WRITE_BUFFER"]), null); }], [10, function (chance) { this.gl_("bindBufferBase", this.name(["UNIFORM_BUFFER", "UNIFORM_BUFFER", "TRANSFORM_FEEDBACK_BUFFER"]), this.place(), this.object("buffers")); }],
    [6, function (chance) {
      // Chromium remembers a buffer that it has refused, and what it takes it for.
      var gl = this.gl, target = this.name(["UNIFORM_BUFFER", "TRANSFORM_FEEDBACK_BUFFER"]), place = this.place(), it = this.object("buffers");
      gl.bindBuffer(gl.COPY_WRITE_BUFFER, it);
      gl.getError();
      this.gl_("bindBufferRange", target, place, it, chance.pick([0, 0, 256, 4, 3, -1]), chance.pick([16, 32, 48, 0, 7, -1]));
      if (this.answers[this.answers.length - 1].indexOf("INVALID") < 0) return;
      gl.bindBufferBase(target, place, null);
      gl.getError();
    }],
    [8, function (chance) { var it = new Uint8Array(64).map(function (_, i) { return i; }); this.gl_("bufferData", this.name(BUFFER_TARGETS), it, this.name(["STATIC_DRAW", "STATIC_COPY", "DYNAMIC_READ"]), chance.pick([0, 0, 8, 64, 65]), chance.pick([0, 0, 16, 48, 60])); }], [6, function (chance) { this.gl_("bufferSubData", this.name(BUFFER_TARGETS), chance.pick([0, 4, 60]), new Uint16Array([1, 2, 3, 4, 5]), chance.pick([0, 1, 5, 6]), chance.pick([0, 1, 4, 9])); }],
    [8, function (chance) { this.gl_("copyBufferSubData", this.name(BUFFER_TARGETS), this.name(BUFFER_TARGETS), chance.pick([0, 0, 4, 16, -1]), chance.pick([0, 0, 8, 32]), chance.pick([0, 4, 16, 24, -1, 500])); }],
    [8, function (chance) { var list = new Uint8Array(chance.pick([8, 16, 4])); this.gl_("getBufferSubData", this.name(BUFFER_TARGETS), chance.pick([0, 0, 4, -1, 1000]), list, chance.pick([0, 0, 2, 99]), chance.pick([0, 0, 2, 99])); this.calls.push("// read"); this.answers.push(this.show(list)); }],
    [8, function (chance) { if (this.gl.getParameter(this.gl.ARRAY_BUFFER_BINDING) === null) return; this.gl_("vertexAttribIPointer", chance.pick([2, 2, 3, 3, 0, 99]), chance.pick([1, 2, 4, 4, 5]), this.name(["INT", "UNSIGNED_INT", "BYTE", "UNSIGNED_BYTE", "SHORT", "FLOAT"]), chance.pick([0, 0, 8, 3, 16]), chance.pick([0, 0, 4, 1, -4])); }],
    [6, function (chance) { var i = chance.pick([2, 2, 3, 0, 99]); if (chance.once(2)) this.gl_("vertexAttribI4i", i, chance.below(9), chance.below(9), -3, 4); else this.gl_("vertexAttribI4uiv", i, chance.once(6) ? [1, 2] : [chance.below(9), 2, 3, 4]); }],
    [5, function (chance) { this.arrays[chance.below(2)] = this.gl_("createVertexArray"); }], [8, function () { this.gl_("bindVertexArray", this.object("arrays")); }], [2, function () { this.gl_("deleteVertexArray", this.object("arrays")); }], [2, function () { this.gl_("isVertexArray", this.object("arrays")); }],

    // Textures and samplers
    [14, function () { this.gl_("bindTexture", this.name(TARGETS), this.object("textures")); }],
    [12, function (chance) { var it = this.format(), side = this.side(), height = chance.once(3) ? this.side() : side; this.gl_("texImage2D", this.target(), chance.pick([0, 0, 0, 1, 2, -1]), it[0], side, height, chance.once(30) ? 1 : 0, it[1], it[2], this.block(side, height, 1, it[1], it[2])); }],
    [12, function (chance) { var it = this.format(), side = this.side(), depth = chance.once(20) ? -1 : this.depth(); this.gl_("texImage3D", this.name(["TEXTURE_3D", "TEXTURE_2D_ARRAY"]), chance.pick([0, 0, 0, 1, -1]), it[0], side, side, depth, chance.once(30) ? 1 : 0, it[1], it[2], this.block(side, side, depth, it[1], it[2])); }],
    [12, function (chance) { var it = this.format(), side = chance.pick([1, 2, 2, 4]), depth = chance.pick([1, 1, 2]); this.gl_("texSubImage3D", this.name(["TEXTURE_3D", "TEXTURE_2D_ARRAY"]), chance.pick([0, 0, 0, 1]), this.small(), this.small(), chance.pick([0, 0, 1, -1]), side, side, depth, it[1], it[2], this.block(side, side, depth, it[1], it[2])); }],
    [6, function (chance) { var it = this.format(), side = chance.pick([1, 2, 4, 8, 3, 0]); this.gl_("texStorage2D", this.name(["TEXTURE_2D", "TEXTURE_2D", "TEXTURE_CUBE_MAP", "TEXTURE_3D"]), chance.pick([1, 1, 2, 4, 0]), it[0], side, chance.once(5) ? 1 : side); }], [6, function (chance) { var it = this.format(), side = chance.pick([1, 2, 4, 8, 3]); this.gl_("texStorage3D", this.name(["TEXTURE_3D", "TEXTURE_2D_ARRAY"]), chance.pick([1, 1, 2, 4, 0]), it[0], side, side, this.depth()); }],
    [8, function (chance) { this.gl_("copyTexSubImage3D", this.name(["TEXTURE_3D", "TEXTURE_2D_ARRAY"]), 0, this.small(), this.small(), chance.pick([0, 0, 1, 3, -1]), this.small(), this.small(), chance.pick([1, 2, 4]), chance.pick([1, 2, 4])); }],
    [8, function (chance) { var it = this.format(); if (this.gl.getParameter(this.gl.PIXEL_UNPACK_BUFFER_BINDING)) this.gl_("texSubImage2D", this.target(), 0, 0, 0, chance.pick([1, 2, 4]), 1, it[1], it[2], chance.pick([0, 0, 4, 1, 1000])); }],
    [5, function () { this.gl_("generateMipmap", this.name(TARGETS)); }],
    [12, function (chance) {
      var target = this.name(TARGETS), name = this.name(["TEXTURE_BASE_LEVEL", "TEXTURE_MAX_LEVEL", "TEXTURE_WRAP_R", "TEXTURE_MIN_LOD", "TEXTURE_MAX_LOD", "TEXTURE_COMPARE_MODE", "TEXTURE_COMPARE_FUNC"]), gl = this.gl;
      var value = name === gl.TEXTURE_WRAP_R ? this.name(WRAPS) : name === gl.TEXTURE_COMPARE_MODE ? this.name(["NONE"]) : name === gl.TEXTURE_COMPARE_FUNC ? this.name(["LEQUAL", "GREATER"]) : chance.pick([0, 0, 1, 2, -1, 1000]);
      // Chromium draws into the first level of a texture even if it lies beyond the last one, so this keeps them in order.
      if (name === gl.TEXTURE_BASE_LEVEL) value = Math.min(value, gl.getTexParameter(target, gl.TEXTURE_MAX_LEVEL) || 0);
      if (name === gl.TEXTURE_MAX_LEVEL && value >= 0) value = Math.max(value, gl.getTexParameter(target, gl.TEXTURE_BASE_LEVEL) || 0);
      gl.getError();
      this.gl_("texParameteri", target, name, value);
    }],
    [6, function () { this.gl_("getTexParameter", this.name(TARGETS), this.name(["TEXTURE_BASE_LEVEL", "TEXTURE_MAX_LEVEL", "TEXTURE_WRAP_R", "TEXTURE_MIN_LOD", "TEXTURE_MAX_LOD", "TEXTURE_COMPARE_MODE", "TEXTURE_COMPARE_FUNC", "TEXTURE_IMMUTABLE_FORMAT", "TEXTURE_IMMUTABLE_LEVELS"])); }],
    [6, function (chance) { this.samplers[chance.below(SLOTS.samplers)] = this.gl_("createSampler"); }], [10, function (chance) { this.gl_("bindSampler", chance.pick([0, 0, 1, 2, 5000]), chance.once(3) ? null : this.object("samplers")); }],
    [10, function (chance) { var it = this.object("samplers"), gl = this.gl, both = this.name(FILTERS); if (!it) return; if (chance.once(2)) { this.gl_("samplerParameteri", it, gl.TEXTURE_MIN_FILTER, both); this.gl_("samplerParameteri", it, gl.TEXTURE_MAG_FILTER, both); } else this.gl_("samplerParameteri", it, this.name(["TEXTURE_WRAP_S", "TEXTURE_WRAP_T", "TEXTURE_WRAP_R"]), this.name(WRAPS)); }],
    [4, function () { var it = this.object("samplers"); if (it) this.gl_("getSamplerParameter", it, this.name(["TEXTURE_MIN_FILTER", "TEXTURE_WRAP_S", "TEXTURE_COMPARE_FUNC", "TEXTURE_MAX_LOD"])); }], [2, function () { this.gl_("deleteSampler", this.object("samplers")); }], [2, function () { this.gl_("isSampler", this.object("samplers")); }],

    // Framebuffers
    [14, function (chance) { this.gl_("bindFramebuffer", this.name(["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER", "FRAMEBUFFER"]), chance.once(3) ? null : this.object("framebuffers")); this.hasDrawn = true; }], [6, function () { this.gl_("checkFramebufferStatus", this.name(["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER"])); }],
    [8, function (chance) { var it = this.object("textures"); this.gl_("framebufferTextureLayer", this.name(["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER"]), this.name(["COLOR_ATTACHMENT0", "COLOR_ATTACHMENT1", "DEPTH_ATTACHMENT"]), it, 0, chance.pick([0, 0, 1, 2, -1])); }],
    [6, function (chance) { this.gl_("renderbufferStorage", this.gl.RENDERBUFFER, this.name(COLOURS.concat(["DEPTH_COMPONENT24", "DEPTH32F_STENCIL8", "RGBA8_SNORM"])), chance.pick([7, 6, 9]), chance.pick([7, 6, 9])); }],
    [8, function () { this.gl_("getFramebufferAttachmentParameter", this.name(["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER"]), this.name(["COLOR_ATTACHMENT0", "COLOR_ATTACHMENT1", "DEPTH_ATTACHMENT", "STENCIL_ATTACHMENT", "BACK", "DEPTH", "STENCIL"]), this.name(["FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE", "FRAMEBUFFER_ATTACHMENT_COLOR_ENCODING", "FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE", "FRAMEBUFFER_ATTACHMENT_RED_SIZE", "FRAMEBUFFER_ATTACHMENT_ALPHA_SIZE", "FRAMEBUFFER_ATTACHMENT_TEXTURE_LAYER"])); }],

    // Programs
    [3, function (chance) { var it = this.object("shaders"); if (it) this.gl_("shaderSource", it, chance.pick(chance.once(2) ? VERTEX : FRAGMENT)); }],
    [6, withProgram(function (chance, p) { this.locations[chance.below(SLOTS.locations)] = this.gl_("getUniformLocation", p, chance.pick(UNIFORMS)); })], [4, withProgram(function (chance, p) { this.gl_("getAttribLocation", p, chance.pick(ATTRIBUTES)); })], [3, withProgram(function (chance, p) { this.gl_("getFragDataLocation", p, chance.pick(["o", "a", "b", "b[0]", "nothing"])); })],
    [5, withProgram(function (chance, p) { this.gl_("getUniformBlockIndex", p, chance.pick(BLOCKS)); })], [5, withProgram(function (chance, p) { this.gl_("uniformBlockBinding", p, chance.pick([0, 0, 0, 1]), this.place()); })],
    [4, withProgram(function (chance, p) { this.gl_("getActiveUniformBlockParameter", p, chance.pick([0, 0, 1]), this.name(["UNIFORM_BLOCK_BINDING", "UNIFORM_BLOCK_DATA_SIZE", "UNIFORM_BLOCK_ACTIVE_UNIFORMS", "UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER"])); })], [2, withProgram(function (chance, p) { this.gl_("getActiveUniformBlockName", p, chance.pick([0, 0, 1])); })],
    // Their order is up to the implementation.
    [4, withProgram(function (chance, p) { if (this.gl.getProgramParameter(p, this.gl.ACTIVE_UNIFORMS) === 1) this.gl_("getActiveUniforms", p, chance.pick([[0], [0], [99]]), this.name(["UNIFORM_TYPE", "UNIFORM_SIZE", "UNIFORM_BLOCK_INDEX", "UNIFORM_OFFSET", "UNIFORM_IS_ROW_MAJOR"])); })], [3, withProgram(function (chance, p) { if (this.gl.getProgramParameter(p, this.gl.LINK_STATUS) && this.gl.getProgramParameter(p, this.gl.ACTIVE_UNIFORMS) < 2) this.gl_("getUniformIndices", p, [chance.pick(UNIFORMS), "nothing"]).length; })],
    [4, withProgram(function (chance, p) { this.gl_("getProgramParameter", p, this.name(["ACTIVE_UNIFORM_BLOCKS", "TRANSFORM_FEEDBACK_VARYINGS"])); })], [3, withProgram(function (chance, p) { this.gl_("getTransformFeedbackVarying", p, chance.pick([0, 0, 1, 9])); })],
    [6, function (chance) { var n = chance.pick([1, 2, 3, 3, 4]), args = ["uniform" + n + "ui", this.object("locations")]; while (args.length < n + 2) args.push(chance.below(5)); this.gl_.apply(this, args); }], [5, function (chance) { var n = chance.pick([1, 3, 3]), list = []; while (list.length < n * chance.pick([1, 1, 2])) list.push(chance.below(5)); this.gl_("uniform" + n + "uiv", this.object("locations"), list, chance.pick([0, 0, 1, 9])); }],
    [6, function (chance) { var shape = chance.pick([[2, 3], [2, 3], [3, 2], [3, 2], [4, 3], [2, 4]]), list = [], i; for (i = 0; i < shape[0] * shape[1]; i++) list.push(chance.below(5) / 10); if (chance.once(9)) list.pop(); this.gl_("uniformMatrix" + shape.join("x") + "fv", this.object("locations"), this.isTrue(), list); }],

    // Transform feedback and queries. A fence that the page forgets can end WebGL in Chromium, so there are none here.
    [4, function (chance) { this.feedbacks[chance.below(2)] = this.gl_("createTransformFeedback"); }], [6, function (chance) { this.gl_("bindTransformFeedback", this.name(["TRANSFORM_FEEDBACK"]), chance.once(2) ? null : this.object("feedbacks")); }], [2, function () { this.gl_("deleteTransformFeedback", this.object("feedbacks")); }], [2, function () { this.gl_("isTransformFeedback", this.object("feedbacks")); }],
    [5, function () { this.gl_("beginTransformFeedback", this.name(MODES)); }], [14, function () { this.gl_("endTransformFeedback"); }], [4, function () { this.gl_("pauseTransformFeedback"); }], [4, function () { this.gl_("resumeTransformFeedback"); }],
    [4, function (chance) { this.queries[chance.below(SLOTS.queries)] = this.gl_("createQuery"); }], [6, function () { var it = this.object("queries"); if (it) this.gl_("beginQuery", this.name(QUERIES), it); }], [6, function () { this.gl_("endQuery", this.name(QUERIES)); }], [4, function () { this.gl_("getQuery", this.name(QUERIES), this.name(["CURRENT_QUERY"])); }],
    [4, function () { var it = this.object("queries"); if (it) this.gl_("getQueryParameter", it, this.name(["QUERY_RESULT", "QUERY_RESULT_AVAILABLE"])); }], [2, function () { this.gl_("deleteQuery", this.object("queries")); }], [2, function () { this.gl_("isQuery", this.object("queries")); }],

    // The rest
    [1, function () { this.gl_("getContextAttributes"); }], [1, function () { this.gl_("flush"); this.gl_("finish"); }],
    [14, function (chance) { var name = chance.pick(EXTENSIONS); this.extensions[name] = this.gl_("getExtension", name); }]
  ]);

  parts.forWebGL2 = { scenes: scenes, steps: STEPS, vertex: VERTEX, fragment: FRAGMENT, kinds: ["samplers", "feedbacks", "queries"] };
})();
