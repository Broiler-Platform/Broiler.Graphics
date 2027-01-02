// Framebuffers in WebGL 2: several colours, several samples, layers, one framebuffer for reading and one for drawing, and
// colours that are whole numbers.

var FULL = "#version 300 es\nvoid main() { gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), 0.5, 1.0); }";

function filling(gl, head, body, vertex) {
  var it = program(gl, vertex || FULL, "#version 300 es\nprecision highp float; precision highp int; " + head + " void main() { " + body + " }");
  gl.useProgram(it);
  return it;
}

function store(gl, format, samples, width, height) {
  var it = gl.createRenderbuffer();
  gl.bindRenderbuffer(gl.RENDERBUFFER, it);
  gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples || 0, gl[format], width || 8, height || width || 8);
  return it;
}

// A framebuffer with renderbuffers in some places, bound to a target
function frame(gl, parts, target) {
  var it = gl.createFramebuffer(), F = gl[target || "FRAMEBUFFER"];
  gl.bindFramebuffer(F, it);
  Object.keys(parts).forEach(function (place) { gl.framebufferRenderbuffer(F, place in gl ? gl[place] : gl.COLOR_ATTACHMENT0 + Number(place), gl.RENDERBUFFER, parts[place]); });
  return it;
}

function colours(gl, number) { var list = []; for (var i = 0; i < number; i++) list.push(gl.COLOR_ATTACHMENT0 + i); return list; }

// Pixels of one kind, with a new array of the right type
function read(gl, x, y, width, height, format, type, Type, numbers) {
  var all = new Type(width * height * numbers);
  gl.readPixels(x, y, width, height, gl[format], gl[type], all);
  return Array.prototype.join.call(all);
}

// A small picture: one character for each pixel
function picture(gl, size) {
  var all = new Uint8Array(size * size * 4), lines = [], names = { "0,0,0,0": ".", "255,0,0,255": "r", "0,255,0,255": "g", "0,0,255,255": "b", "255,255,255,255": "w", "0,0,0,255": "k" };
  gl.readPixels(0, 0, size, size, gl.RGBA, gl.UNSIGNED_BYTE, all);
  for (var y = size - 1; y >= 0; y--) { var line = ""; for (var x = 0; x < size; x++) line += names[all.subarray((y * size + x) * 4, (y * size + x) * 4 + 4).join()] || "?"; lines.push(line); }
  return lines.join("/");
}

// Four squares in four colours
function squares(gl, size) {
  var half = size / 2;
  gl.enable(gl.SCISSOR_TEST);
  [[0, 0, 1, 0, 0], [half, 0, 0, 1, 0], [0, half, 0, 0, 1], [half, half, 1, 1, 1]].forEach(function (it) { gl.scissor(it[0], it[1], half, half); gl.clearColor(it[2], it[3], it[4], 1); gl.clear(gl.COLOR_BUFFER_BIT); });
  gl.disable(gl.SCISSOR_TEST);
}

Object.assign(cases, {
  // ---- several colours ----------------------------------------------------------------------------
  "drawBuffers: each output goes to its own": function (gl) {
    frame(gl, { 0: store(gl, "RGBA8"), 1: store(gl, "RGBA8"), 2: store(gl, "RGBA8"), 3: store(gl, "RGBA8") });
    filling(gl, "layout(location = 0) out vec4 a; layout(location = 2) out vec4 c; layout(location = 3) out vec4 d;", "a = vec4(1, 0, 0, 1); c = vec4(0, 1, 0, 1); d = vec4(0, 0, 1, 1);");
    var C = gl.COLOR_ATTACHMENT0, result = [], all = function (label) { result.push(label + ": " + error(gl) + " " + [0, 1, 2, 3].map(function (i) { gl.readBuffer(C + i); return pixel(gl, 1, 1).join(); }).join(" ")); };
    gl.drawBuffers(colours(gl, 4));
    gl.clearColor(0.2, 0.2, 0.2, 0.2);
    gl.clear(gl.COLOR_BUFFER_BIT);
    all("cleared");
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    all("one has no output");
    gl.drawBuffers([C, gl.NONE, gl.NONE, C + 3]);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    all("two");
    gl.drawBuffers([gl.NONE, gl.NONE, C + 2]);
    gl.clearColor(0.4, 0.4, 0.4, 0.4);
    gl.clear(gl.COLOR_BUFFER_BIT);
    all("only the third is cleared");
    return result.concat(gl.getParameter(gl.DRAW_BUFFER0), gl.getParameter(gl.DRAW_BUFFER2) === C + 2, gl.getParameter(gl.DRAW_BUFFER3), gl.getParameter(gl.READ_BUFFER) === C + 3);
  },
  // Where there is a colour and no output, drawing is a mistake (6.4). Without a colour, and with a mask, it is not.
  "drawing: outputs and colours that do not fit together": function (gl) {
    var C = gl.COLOR_ATTACHMENT0, formats = { nothing: null, RGBA8: 1, RGBA8I: 1, RGBA8UI: 1 }, outputs = { none: ["", ""], "a float": ["out vec4 a;", "a = vec4(1);"], "a signed one": ["out ivec4 a;", "a = ivec4(1);"], "an unsigned one": ["out uvec4 a;", "a = uvec4(1);"], "a float for 1": ["layout(location = 1) out vec4 a;", "a = vec4(1);"] }, result = [];
    Object.keys(outputs).forEach(function (output) {
      filling(gl, outputs[output][0], outputs[output][1]);
      var line = [], play = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); line.push(label + " " + error(gl)); };
      Object.keys(formats).forEach(function (format) {
        frame(gl, format === "nothing" ? { DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16") } : { 0: store(gl, format) });
        play(format);
      });
      gl.colorMask(false, false, false, false);
      play("with a mask");
      gl.colorMask(false, false, false, true);
      play("with a mask for three");
      gl.colorMask(true, true, true, true);
      gl.drawBuffers([gl.NONE]);
      play("draw buffer NONE");
      gl.drawBuffers([C]);
      gl.enable(gl.RASTERIZER_DISCARD);
      play("nothing is drawn");
      gl.disable(gl.RASTERIZER_DISCARD);
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      play("drawing buffer");
      gl.drawBuffers([gl.NONE]);
      play("drawing buffer NONE");
      gl.drawBuffers([gl.BACK]);
      result.push(output + ": " + line.join(", "));
    });
    return result;
  },
  "drawBuffers: shaders of WebGL 1": function (gl) {
    frame(gl, { 0: store(gl, "RGBA8"), 1: store(gl, "RGBA8") });
    gl.drawBuffers(colours(gl, 2));
    ready(gl);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = ["one output: " + error(gl)];
    gl.drawBuffers([gl.COLOR_ATTACHMENT0]);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat("one buffer: " + error(gl) + " " + pixel(gl, 1, 1));
  },
  "the drawing buffer: NONE": function (gl) {
    filling(gl, "out vec4 a;", "a = vec4(1, 0, 0, 1);");
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawBuffers([gl.NONE]);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.clearColor(0, 0, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.clearBufferfv(gl.COLOR, 0, [0, 0, 1, 1]);
    var result = [error(gl), pixel(gl, 1, 1), gl.getParameter(gl.DRAW_BUFFER0)];
    gl.drawBuffers([gl.BACK]);
    gl.readBuffer(gl.NONE);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    result.push(error(gl), gl.getParameter(gl.READ_BUFFER));
    gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_FORMAT);
    result.push(error(gl));
    texture(gl, 8, 8);
    gl.copyTexSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 0, 0, 1, 1);
    result.push(error(gl));
    gl.readBuffer(gl.BACK);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(error(gl), pixel(gl, 1, 1), gl.getParameter(gl.READ_BUFFER) === gl.BACK);
  },

  // ---- clearing -----------------------------------------------------------------------------------
  "clearBuffer: one at a time": function (gl) {
    frame(gl, { 0: store(gl, "RGBA8"), 1: store(gl, "RGBA8I"), 2: store(gl, "RGBA8UI"), 3: store(gl, "RG16UI"), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") });
    gl.drawBuffers(colours(gl, 4));
    var C = gl.COLOR_ATTACHMENT0, result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.clearBufferfv(gl.COLOR, 0, [9, 1, 0, 0.5, 1], 1);
    say("floats");
    gl.clearBufferiv(gl.COLOR, 1, new Int32Array([1, -2, 127, -128]));
    say("signed");
    gl.clearBufferuiv(gl.COLOR, 2, [0, 0, 1, 2, 3, 255], 2);
    say("unsigned");
    gl.clearBufferuiv(gl.COLOR, 3, [1, 65535, 3, 4]);
    say("two numbers");
    result.push(pixel(gl, 3, 3).join());
    gl.readBuffer(C + 1);
    result.push(read(gl, 3, 3, 1, 1, "RGBA_INTEGER", "INT", Int32Array, 4) + " " + error(gl));
    gl.readBuffer(C + 2);
    result.push(read(gl, 3, 3, 1, 1, "RGBA_INTEGER", "UNSIGNED_INT", Uint32Array, 4) + " " + error(gl));
    gl.readBuffer(C + 3);
    result.push(read(gl, 3, 3, 1, 1, "RGBA_INTEGER", "UNSIGNED_INT", Uint32Array, 4) + " " + error(gl));
    [["clearBufferiv", 0], ["clearBufferuiv", 0], ["clearBufferfv", 1], ["clearBufferuiv", 1], ["clearBufferfv", 2], ["clearBufferiv", 3]].forEach(function (it) { gl[it[0]](gl.COLOR, it[1], [0, 0, 0, 0]); say(it.join(" ")); });
    gl.clear(gl.COLOR_BUFFER_BIT);
    say("clear");
    gl.clear(gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
    say("clear only depths");
    gl.drawBuffers([C]);
    gl.clear(gl.COLOR_BUFFER_BIT);
    say("clear with one draw buffer");
    gl.clearBufferiv(gl.COLOR, 1, [0, 0, 0, 0]);
    gl.clearBufferfv(gl.COLOR, 1, [0, 0, 0, 0]);
    say("a draw buffer with NONE");
    gl.readBuffer(C + 1);
    return result.concat(read(gl, 3, 3, 1, 1, "RGBA_INTEGER", "INT", Int32Array, 4) + " " + error(gl));
  },
  "clearBuffer: a framebuffer that is not complete": function (gl) {
    framebuffer(gl);
    var result = [], play = function (name, args) { gl[name].apply(gl, args); result.push(name + " " + error(gl)); };
    play("clearBufferfv", [gl.COLOR, 0, [0, 0, 0, 0]]);
    play("clearBufferfv", [gl.DEPTH, 0, [0]]);
    play("clearBufferiv", [gl.COLOR, 0, [0, 0, 0, 0]]);
    play("clearBufferiv", [gl.STENCIL, 0, [0]]);
    play("clearBufferuiv", [gl.COLOR, 0, [0, 0, 0, 0]]);
    play("clearBufferfi", [gl.DEPTH_STENCIL, 0, 0, 0]);
    // Which mistake counts
    play("clearBufferfv", [gl.COLOR, 99, [0, 0, 0, 0]]);
    play("clearBufferfv", [gl.COLOR, 0, [0]]);
    play("clearBufferfv", [gl.STENCIL, 0, [0]]);
    return result;
  },
  "clearBuffer: depths, stencil values, masks and boxes": function (gl) {
    filling(gl, "out vec4 a;", "a = vec4(0, 1, 0, 1);");
    var result = [], show = function (label) { gl.clearColor(1, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT); gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + ": " + error(gl) + " " + picture(gl, 8)); };
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(false);
    gl.clearBufferfv(gl.DEPTH, 0, [0.5]);
    show("the mask keeps the depths");
    gl.depthMask(true);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 4, 8);
    gl.clearBufferfv(gl.DEPTH, 0, [0.25]);
    gl.disable(gl.SCISSOR_TEST);
    gl.depthMask(false);
    show("nearer on the left");
    gl.disable(gl.DEPTH_TEST);
    gl.enable(gl.STENCIL_TEST);
    gl.stencilFunc(gl.EQUAL, 3, 255);
    gl.stencilMask(0xFE);
    gl.clearBufferiv(gl.STENCIL, 0, [7]);
    show("the mask keeps a bit of the stencil");
    gl.stencilMask(0xFF);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 8, 4);
    gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 1, 3);
    gl.disable(gl.SCISSOR_TEST);
    show("both, below");
    gl.disable(gl.STENCIL_TEST);
    gl.colorMask(true, false, true, false);
    gl.clearBufferfv(gl.COLOR, 0, [0, 1, 1, 0]);
    return result.concat(pixel(gl, 1, 1).join(), error(gl));
  },

  // ---- layers and samples -------------------------------------------------------------------------
  "framebufferTextureLayer: draws into one layer": function (gl) {
    var result = [];
    filling(gl, "uniform vec4 c; out vec4 a;", "a = c;");
    ["TEXTURE_2D_ARRAY", "TEXTURE_3D"].forEach(function (name) {
      var T = gl[name], it = gl.createTexture();
      gl.bindTexture(T, it);
      gl.texStorage3D(T, 2, gl.RGBA8, 4, 4, 4);
      framebuffer(gl);
      for (var layer = 0; layer < 4; layer++) { gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it, 0, layer); gl.uniform4f(gl.getUniformLocation(gl.getParameter(gl.CURRENT_PROGRAM), "c"), layer & 1, layer >> 1, 1, 1); gl.drawArrays(gl.TRIANGLES, 0, 3); }
      gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it, 1, 1);
      gl.clearColor(0, 1, 1, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      for (layer = 0; layer < 4; layer++) { gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it, 0, layer); result.push(name + " " + layer + " " + pixel(gl, 1, 1).join()); }
      [0, 1].forEach(function (layer) { gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it, 1, layer); result.push(name + " small " + layer + " " + pixel(gl, 1, 1).join()); });
      result.push(["OBJECT_TYPE", "TEXTURE_LEVEL", "TEXTURE_LAYER", "TEXTURE_CUBE_MAP_FACE"].map(function (what) { return gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl["FRAMEBUFFER_ATTACHMENT_" + what]); }).join() + " " + error(gl));
      // Which layers there can be does not depend on the texture.
      var most = gl.getParameter(name === "TEXTURE_3D" ? gl.MAX_3D_TEXTURE_SIZE : gl.MAX_ARRAY_TEXTURE_LAYERS);
      [most - 1, most, 4].forEach(function (layer, i) { gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, it, 0, layer); result.push(name + " " + ["the last", "one too many", "one that is not there"][i] + ": " + error(gl) + " " + status(gl)); });
      gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, null, 9, 9);
      result.push(name + " none: " + error(gl) + " " + status(gl) + " " + gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE));
    });
    return result;
  },
  "renderbufferStorageMultisample: as many as there are": function (gl) {
    var result = [], most = gl.getParameter(gl.MAX_SAMPLES), R = gl.RENDERBUFFER;
    gl.bindRenderbuffer(R, gl.createRenderbuffer());
    var counts = Array.prototype.slice.call(gl.getInternalformatParameter(R, gl.RGBA8, gl.SAMPLES)).concat(0);
    [0, 1, 2, 3, 4, most, most + 1].forEach(function (samples) { gl.renderbufferStorageMultisample(R, samples, gl.RGBA8, 4, 4); var found = gl.getRenderbufferParameter(R, gl.RENDERBUFFER_SAMPLES); result.push(error(gl) + " " + (found >= Math.min(samples, most)) + " " + (counts.indexOf(found) >= 0)); });
    gl.renderbufferStorage(R, gl.RGBA8, 4, 4);
    return result.concat(gl.getRenderbufferParameter(R, gl.RENDERBUFFER_SAMPLES), error(gl));
  },
  "getInternalformatParameter: every format": function (gl) {
    return ["RGBA8", "RGB8", "SRGB8_ALPHA8", "RGB10_A2", "RGBA4", "RGB565", "RGB5_A1", "R8", "RG8", "R8I", "R16UI", "RG32I", "RGBA32UI", "RGB10_A2UI", "DEPTH_COMPONENT16", "DEPTH_COMPONENT24", "DEPTH_COMPONENT32F", "DEPTH24_STENCIL8", "DEPTH32F_STENCIL8", "STENCIL_INDEX8", "RGBA", "RGB", "RGB9_E5", "R8_SNORM", "RGBA16F", "DEPTH_STENCIL", "LUMINANCE"].map(function (name) {
      var found = gl.getInternalformatParameter(gl.RENDERBUFFER, gl[name], gl.SAMPLES), list = found && Array.prototype.slice.call(found);
      return name + " " + (found === null ? "null" : Object.prototype.toString.call(found) + " " + (list.length > 0 && list[0] >= (/^(R8|RG8|RGB?A?\d|S|D)/.test(name) ? 4 : 1) ? "some" : list.length) + " " + list.every(function (it, i) { return i === 0 || it < list[i - 1]; })) + " " + error(gl);
    });
  },
  "checkFramebufferStatus: samples": function (gl) {
    var result = [], play = function (label, parts) { frame(gl, parts); var names = { 36053: "complete", 36182: "multisample" }, found = gl.checkFramebufferStatus(gl.FRAMEBUFFER); result.push(label + ": " + (names[found] || found) + " " + gl.getParameter(gl.SAMPLES) + " " + gl.getParameter(gl.SAMPLE_BUFFERS) + " " + error(gl)); };
    play("four and four", { 0: store(gl, "RGBA8", 4), DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16", 4) });
    play("four and none", { 0: store(gl, "RGBA8", 4), DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16") });
    play("none and four", { 0: store(gl, "RGBA8"), 1: store(gl, "RGBA8", 4) });
    play("other formats", { 0: store(gl, "RGBA8"), 1: store(gl, "RGB565"), 2: store(gl, "RGBA32UI") });
    return result;
  },

  // ---- blits --------------------------------------------------------------------------------------
  "blitFramebuffer: samples become pixels": function (gl) {
    var from = frame(gl, { 0: store(gl, "RGBA8", 4) }), to = frame(gl, { 0: store(gl, "RGBA8") });
    gl.bindFramebuffer(gl.FRAMEBUFFER, from);
    filling(gl, "out vec4 a;", "a = vec4(1);", "#version 300 es\nvoid main() { gl_Position = vec4(gl_VertexID == 1 ? 1.1 : -1.1, gl_VertexID == 2 ? 1.1 : -1.1, 0, 1); }");
    gl.clearColor(0, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    var result = ["readPixels: " + error(gl)];
    texture(gl, 8, 8);
    gl.copyTexSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 0, 0, 1, 1);
    result.push("copyTexSubImage2D: " + error(gl));
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to);
    gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
    var edge = pixel(gl, 4, 3)[0];
    return result.concat(error(gl), pixel(gl, 0, 0).join(), pixel(gl, 7, 7).join(), edge > 0 && edge < 255);
  },
  "blitFramebuffer: areas": function (gl) {
    var from = frame(gl, { 0: store(gl, "RGBA8") }), result = [];
    squares(gl, 8);
    var to = frame(gl, { 0: store(gl, "RGBA8") });
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
    var play = function (label, area, filter) {
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.blitFramebuffer.apply(gl, area.concat(gl.COLOR_BUFFER_BIT, gl[filter || "NEAREST"]));
      var problem = error(gl);
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
      result.push(label + ": " + problem + " " + picture(gl, 8));
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
    };
    play("as it is", [0, 0, 8, 8, 0, 0, 8, 8]);
    play("smaller", [0, 0, 8, 8, 2, 2, 6, 6]);
    play("a part, larger", [2, 2, 6, 6, 0, 0, 8, 8]);
    play("from right to left", [8, 0, 0, 8, 0, 0, 8, 8]);
    play("upside down", [0, 0, 8, 8, 0, 8, 8, 0]);
    play("both ways twice", [8, 8, 0, 0, 8, 8, 0, 0]);
    play("beyond the edge of the source", [-4, 0, 4, 8, 0, 0, 8, 8]);
    play("beyond the edge of the target", [0, 0, 8, 8, 4, 4, 12, 12]);
    play("nothing", [0, 0, 0, 8, 0, 0, 8, 8]);
    play("mixed, as it is", [0, 0, 8, 8, 0, 0, 8, 8], "LINEAR");
    play("beyond the edge, both ways", [-2, 10, 6, 2, 1, 1, 7, 6]);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 8, 3);
    play("in a box", [0, 0, 8, 8, 0, 0, 8, 8]);
    gl.disable(gl.SCISSOR_TEST);
    gl.colorMask(true, false, true, true);
    play("a mask does not matter", [0, 0, 8, 8, 0, 0, 8, 8]);
    return result;
  },
  // Where a pixel's centre comes from outside, nothing changes, also if colours are mixed.
  "blitFramebuffer: mixed colours at the edge": function (gl) {
    var from = frame(gl, { 0: store(gl, "RGBA8") }), to = frame(gl, { 0: store(gl, "RGBA8") }), result = [];
    gl.bindFramebuffer(gl.FRAMEBUFFER, from);
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to);
    [[-2, -2, 4, 4, 2, 2, 10, 10], [-2, -2, 4, 4, 3, 3, 10, 10], [-2, -2, 4, 4, 10, 10, 2, 2], [-2, -2, 4, 4, 10, 10, 3, 3], [4, 4, 12, 12, 0, 0, 5, 5], [-4, 0, 12, 8, 0, 0, 8, 8], [-9, -9, -1, -1, 0, 0, 8, 8], [0, 0, 8, 8, -3, -3, 5, 5], [-1, -1, 9, 9, 0, 0, 8, 8], [12, 0, -4, 8, 8, 8, 0, 0]].forEach(function (area) {
      ["NEAREST", "LINEAR"].forEach(function (filter) {
        gl.clearColor(0, 0, 0, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
        gl.blitFramebuffer.apply(gl, area.concat(gl.COLOR_BUFFER_BIT, gl[filter]));
        var problem = error(gl);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
        result.push(area.join() + " " + filter + ": " + problem + " " + picture(gl, 8));
      });
    });
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(5, 1, 2, 9);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
    gl.blitFramebuffer(-2, -2, 4, 4, 2, 2, 10, 10, gl.COLOR_BUFFER_BIT, gl.LINEAR);
    gl.disable(gl.SCISSOR_TEST);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, to);
    return result.concat(picture(gl, 8), Array.prototype.join.call(gl.getParameter(gl.SCISSOR_BOX)), error(gl));
  },
  "blitFramebuffer: to and from the drawing buffer": function (gl) {
    var result = [], own = frame(gl, { 0: store(gl, "RGBA8"), 1: store(gl, "RGBA8") });
    squares(gl, 8);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
    result.push(error(gl) + " " + picture(gl, 8));
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, own);
    gl.drawBuffers([gl.NONE, gl.COLOR_ATTACHMENT1]);
    gl.blitFramebuffer(0, 0, 8, 8, 8, 0, 0, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, own);
    gl.readBuffer(gl.COLOR_ATTACHMENT1);
    return result.concat(error(gl) + " " + picture(gl, 8));
  },
  // The drawing buffer can have several samples without the page knowing.
  "blitFramebuffer: from a drawing buffer with smooth edges": function (gl) {
    var smooth = newContext({ antialias: true }), result = [], own = (function (gl) { return frame(gl, { 0: store(gl, "RGBA8"), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") }); })(smooth), G = smooth;
    G.bindFramebuffer(G.FRAMEBUFFER, null);
    squares(G, 8);
    result.push(picture(G, 8));
    G.bindFramebuffer(G.DRAW_FRAMEBUFFER, own);
    G.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, G.COLOR_BUFFER_BIT, G.NEAREST);
    result.push(error(G));
    G.bindFramebuffer(G.READ_FRAMEBUFFER, own);
    result.push(picture(G, 8));
    G.bindFramebuffer(G.READ_FRAMEBUFFER, null);
    G.blitFramebuffer(0, 0, 8, 8, 0, 0, 4, 4, G.COLOR_BUFFER_BIT, G.NEAREST);
    return result.concat(G.getParameter(G.SAMPLES) > 0 ? error(G) : "no samples", G.getContextAttributes().antialias);
  },
  "blitFramebuffer: depths and stencil values": function (gl) {
    var from = frame(gl, { 0: store(gl, "RGBA8"), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") }), result = [];
    gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 0.25, 3);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(4, 0, 4, 8);
    gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 0.75, 5);
    gl.disable(gl.SCISSOR_TEST);
    var to = frame(gl, { 0: store(gl, "RGBA8"), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") });
    gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 1, 0);
    filling(gl, "out vec4 a;", "a = vec4(0, 1, 0, 1);");
    gl.stencilFunc(gl.EQUAL, 3, 255);
    var show = function (label) {
      var problem = error(gl);
      gl.bindFramebuffer(gl.FRAMEBUFFER, to);
      gl.depthMask(false);
      ["DEPTH_TEST", "STENCIL_TEST"].forEach(function (test) { gl.clearColor(1, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT); gl.enable(gl[test]); gl.drawArrays(gl.TRIANGLES, 0, 3); gl.disable(gl[test]); result.push(label + ", " + test + ": " + problem + " " + picture(gl, 8)); });
      gl.depthMask(true);
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
    };
    show("at first");
    gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.DEPTH_BUFFER_BIT, gl.NEAREST);
    show("depths");
    gl.blitFramebuffer(0, 0, 8, 8, 8, 0, 0, 8, gl.STENCIL_BUFFER_BIT, gl.NEAREST);
    show("stencil values, turned");
    gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT | gl.COLOR_BUFFER_BIT, gl.NEAREST);
    show("everything");
    return result;
  },
  "blitFramebuffer: depths and stencil values with several samples": function (gl) {
    var from = frame(gl, { 0: store(gl, "RGBA8", 4), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8", 4) }), result = [];
    gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 0.25, 3);
    var to = frame(gl, { 0: store(gl, "RGBA8"), DEPTH_STENCIL_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") }), other = frame(gl, { DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16") });
    var areas = { same: [0, 0, 8, 8, 0, 0, 8, 8], part: [2, 2, 6, 5, 2, 2, 6, 5], moved: [0, 0, 4, 4, 2, 2, 6, 6], smaller: [0, 0, 8, 8, 0, 0, 4, 4], "turned here": [0, 0, 8, 8, 8, 0, 0, 8], "turned there, too": [8, 0, 0, 8, 8, 0, 0, 8], "too large": [-2, 0, 20, 3, -2, 0, 20, 3] };
    filling(gl, "out vec4 a;", "a = vec4(0, 1, 0, 1);");
    gl.stencilFunc(gl.EQUAL, 3, 255);
    [["DEPTH_BUFFER_BIT", "DEPTH_TEST"], ["STENCIL_BUFFER_BIT", "STENCIL_TEST"]].forEach(function (it) {
      Object.keys(areas).forEach(function (name) {
        gl.bindFramebuffer(gl.FRAMEBUFFER, to);
        gl.clearBufferfi(gl.DEPTH_STENCIL, 0, 1, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
        gl.blitFramebuffer.apply(gl, areas[name].concat(gl[it[0]], gl.NEAREST));
        var problem = error(gl);
        gl.bindFramebuffer(gl.FRAMEBUFFER, to);
        gl.enable(gl[it[1]]);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        gl.disable(gl[it[1]]);
        result.push(it[0] + ", " + name + ": " + problem + " " + picture(gl, 8));
      });
      gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, other);
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
      gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl[it[0]], gl.NEAREST);
      result.push(it[0] + ", another format: " + error(gl));
    });
    return result;
  },
  // Whoever asks for one of the two, gets a drawing buffer that counts as if it had both. Nobody knows what would be in the
  // other one, so this only looks at the errors.
  "blitFramebuffer: depths and stencil values of the drawing buffer": function () {
    var kinds = [["DEPTH_COMPONENT16", "DEPTH_ATTACHMENT"], ["DEPTH_COMPONENT24", "DEPTH_ATTACHMENT"], ["DEPTH_COMPONENT32F", "DEPTH_ATTACHMENT"], ["STENCIL_INDEX8", "STENCIL_ATTACHMENT"], ["DEPTH24_STENCIL8", "DEPTH_STENCIL_ATTACHMENT"],
      ["DEPTH24_STENCIL8", "DEPTH_ATTACHMENT"], ["DEPTH24_STENCIL8", "STENCIL_ATTACHMENT"], ["DEPTH32F_STENCIL8", "DEPTH_STENCIL_ATTACHMENT"]], result = [];
    [[false, false], [true, false], [false, true], [true, true]].forEach(function (asked) {
      var gl = newContext({ depth: asked[0], stencil: asked[1], antialias: false });
      kinds.forEach(function (kind) {
        var parts = {}, answers = [];
        parts[kind[1]] = store(gl, kind[0]);
        var own = frame(gl, parts);
        [["depths", gl.DEPTH_BUFFER_BIT], ["stencil", gl.STENCIL_BUFFER_BIT], ["both", gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT]].forEach(function (what) {
          [[null, own], [own, null]].forEach(function (way) {
            gl.bindFramebuffer(gl.READ_FRAMEBUFFER, way[0]);
            gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, way[1]);
            gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, what[1], gl.NEAREST);
            answers.push(what[0] + (way[0] ? " into it " : " from it ") + error(gl));
          });
        });
        result.push("depth " + asked[0] + ", stencil " + asked[1] + ", " + kind.join(" at ") + ": " + answers.join(", "));
      });
    });
    return result;
  },
  // The depths of a context that has asked for nothing but depths, which most of them do.
  "blitFramebuffer: depths from the drawing buffer and back": function () {
    var gl = newContext({ depth: true, stencil: false, antialias: false }), result = [], own = frame(gl, { 0: store(gl, "RGBA8"), DEPTH_ATTACHMENT: store(gl, "DEPTH24_STENCIL8") });
    var show = function (label) { gl.depthMask(false); gl.enable(gl.DEPTH_TEST); gl.clearColor(1, 0, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT); gl.drawArrays(gl.TRIANGLES, 0, 3); gl.disable(gl.DEPTH_TEST); gl.depthMask(true); result.push(label + ": " + error(gl) + " " + picture(gl, 8)); };
    var copy = function (from, to) { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, to); gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.DEPTH_BUFFER_BIT, gl.NEAREST); };
    filling(gl, "out vec4 a;", "a = vec4(0, 1, 0, 1);");
    gl.clearBufferfv(gl.DEPTH, 0, [0.25]);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(2, 0, 3, 8);
    gl.clearDepth(0.125);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    gl.disable(gl.SCISSOR_TEST);
    show("drawing buffer");
    gl.bindFramebuffer(gl.FRAMEBUFFER, own);
    show("own framebuffer");
    copy(null, own);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, own);
    show("after the copy");
    gl.clearBufferfv(gl.DEPTH, 0, [0.25]);
    copy(own, null);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
    show("and back");
    // A stencil that nobody has asked for lets everything through.
    gl.enable(gl.STENCIL_TEST);
    gl.stencilFunc(gl.NEVER, 1, 255);
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat("stencil: " + error(gl) + " " + picture(gl, 8), gl.getParameter(gl.DEPTH_BITS), gl.getParameter(gl.STENCIL_BITS));
  },
  // Bits for what only one side has do nothing, and the area still has to be one that numbers can describe.
  "blitFramebuffer: depths or stencil values on one side": function (gl) {
    var M = 2147483647, C = gl.COLOR_BUFFER_BIT, D = gl.DEPTH_BUFFER_BIT, S = gl.STENCIL_BUFFER_BIT, kinds = {}, result = [];
    [["none"], ["depth", "DEPTH_COMPONENT24", "DEPTH_ATTACHMENT"], ["stencil", "STENCIL_INDEX8", "STENCIL_ATTACHMENT"], ["both", "DEPTH24_STENCIL8", "DEPTH_STENCIL_ATTACHMENT"]].forEach(function (it) {
      kinds[it[0]] = gl.createFramebuffer();
      gl.bindFramebuffer(gl.FRAMEBUFFER, kinds[it[0]]);
      attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl.RGBA8));
      if (it[1]) attach(gl, gl[it[2]], renderbuffer(gl, gl[it[1]]));
    });
    Object.keys(kinds).forEach(function (from) {
      Object.keys(kinds).forEach(function (to) {
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, kinds[from]);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, kinds[to]);
        result.push(from + " to " + to + ": " + [["colours", C], ["depths", D], ["stencil", S], ["depths and stencil", D | S]].map(function (bits) {
          return bits[0] + " " + [[0, 0, 8, 8, 0, 0, 8, 8], [0, 0, 8, 8, 0, 0, M, M], [-5, -5, M, M, 0, 0, 8, 8], [0, 0, 8, 8, -M, 0, M, 8], [3, 3, 3, 3, 0, 0, 8, 8]].map(function (area) { gl.blitFramebuffer.apply(gl, area.concat(bits[1], gl.NEAREST)); return error(gl); }).join() +
            (gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 4, 4, bits[1], gl.LINEAR), ", mixed " + error(gl));
        }).join("; "));
      });
    });
    return result;
  },
  "blitFramebuffer: one format into another": function (gl) {
    var names = ["RGBA8", "RGB8", "RGB565", "RGBA4", "RGB5_A1", "RGB10_A2", "SRGB8_ALPHA8", "R8", "RG8", "RGBA8I", "RG16I", "RGBA8UI", "R32UI"], result = [];
    names.forEach(function (source) {
      var from = frame(gl, { 0: store(gl, source) }), isSigned = /I$/.test(source) && !/UI$/.test(source), isUnsigned = /UI$/.test(source);
      if (isSigned) gl.clearBufferiv(gl.COLOR, 0, [1, -2, 3, 4]); else if (isUnsigned) gl.clearBufferuiv(gl.COLOR, 0, [1, 2, 3, 4]); else { gl.clearColor(1, 0, 1, 0); gl.clear(gl.COLOR_BUFFER_BIT); }
      result.push(source + ": " + names.map(function (target) {
        frame(gl, { 0: store(gl, target) }, "DRAW_FRAMEBUFFER");
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
        gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST);
        var problem = error(gl);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING));
        return target + " " + (problem !== "ok" ? problem : isSigned ? read(gl, 1, 1, 1, 1, "RGBA_INTEGER", "INT", Int32Array, 4) : isUnsigned ? read(gl, 1, 1, 1, 1, "RGBA_INTEGER", "UNSIGNED_INT", Uint32Array, 4) : pixel(gl, 1, 1).join());
      }).join(", "));
    });
    return result;
  },
  "blitFramebuffer: between bytes and floats": function (gl) {
    var result = [], names = ["RGBA8", "RGB10_A2", "RGBA16F", "R11F_G11F_B10F", "RGBA32F", "RGBA8I"];
    ["EXT_color_buffer_half_float", "EXT_color_buffer_float"].forEach(function (extension) {
      gl.getExtension(extension);
      names.forEach(function (source) {
        result.push(extension + ", " + source + ": " + names.map(function (target) {
          // Chromium has no error for this.
          if (/half/.test(extension) && source === "RGBA16F" && target === "RGBA8I") return "-";
          var from = frame(gl, { 0: store(gl, source) }), to = frame(gl, { 0: store(gl, target) });
          error(gl);
          gl.bindFramebuffer(gl.READ_FRAMEBUFFER, from);
          gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST);
          return target + " " + error(gl);
        }).join(", "));
      });
      // The drawing buffer has bytes.
      gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
      names.forEach(function (target) { frame(gl, { 0: store(gl, target) }, "DRAW_FRAMEBUFFER"); error(gl); gl.blitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, gl.COLOR_BUFFER_BIT, gl.NEAREST); result.push("the drawing buffer into " + target + ": " + error(gl)); });
    });
    return result;
  },

  // ---- two framebuffers at once -------------------------------------------------------------------
  // To make room for all levels, Mesa moves a texture. Whoever reads from a framebuffer with it has to look at the new place.
  "framebuffers: the memory of a texture moves": function (gl) {
    var T = gl.TEXTURE_2D, F = gl.FRAMEBUFFER, result = [], lod = gl.getUniformLocation(filling(gl, "uniform sampler2D image; uniform float lod; out vec4 o;", "o = textureLod(image, vec2(0.5), lod);"), "lod");
    var image = function (level, size, value) { gl.texImage2D(T, level, gl.RGBA, size, size, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(size * size * 4).fill(value)); }, other = frame(gl, { 0: store(gl, "RGBA8") });
    var moves = {
      generateMipmap: function () { gl.generateMipmap(T); },
      "a draw with other levels": function () {
        var drawn = gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING);
        image(1, 2, 50);
        image(2, 1, 50);
        gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, other);
        gl.uniform1f(lod, 1);
        gl.drawArrays(gl.TRIANGLES, 0, 3);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, drawn);
      }
    };
    Object.keys(moves).forEach(function (how) {
      ["READ_FRAMEBUFFER", "DRAW_FRAMEBUFFER", "FRAMEBUFFER", "nothing"].forEach(function (role) {
        ["readPixels", "blitFramebuffer", "copyTexImage2D"].forEach(function (way) {
          var it = gl.createTexture(), own = gl.createFramebuffer();
          gl.bindTexture(T, it);
          gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
          image(0, 4, 100);
          gl.bindFramebuffer(F, own);
          gl.framebufferTexture2D(F, gl.COLOR_ATTACHMENT0, T, it, 0);
          pixel(gl, 0, 0);
          gl.bindFramebuffer(F, null);
          if (role !== "nothing") gl.bindFramebuffer(gl[role], own);
          moves[how]();
          gl.texSubImage2D(T, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(64).fill(200));
          if (role !== "READ_FRAMEBUFFER") gl.bindFramebuffer(gl.READ_FRAMEBUFFER, own);
          if (way === "blitFramebuffer") {
            gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, other);
            gl.blitFramebuffer(0, 0, 4, 4, 0, 0, 4, 4, gl.COLOR_BUFFER_BIT, gl.NEAREST);
            gl.bindFramebuffer(gl.READ_FRAMEBUFFER, other);
          } else if (way === "copyTexImage2D") {
            var copy = gl.createTexture();
            gl.bindTexture(T, copy);
            gl.copyTexImage2D(T, 0, gl.RGBA, 0, 0, 4, 4, 0);
            frame(gl, {});
            gl.framebufferTexture2D(F, gl.COLOR_ATTACHMENT0, T, copy, 0);
          }
          result.push(how + ", bound as " + role + ", " + way + ": " + error(gl) + " " + pixel(gl, 1, 1).join());
          gl.bindFramebuffer(F, null);
        });
      });
    });
    return result;
  },
  "deleteFramebuffer: one that is only drawn into, or only read from": function (gl) {
    var F = gl.FRAMEBUFFER;
    return ["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER", "FRAMEBUFFER"].map(function (role) {
      var it = gl.createFramebuffer(), other = gl.createFramebuffer(), name = function (found) { return found === it ? "it" : found === other ? "the other" : found; };
      gl.bindFramebuffer(F, other);
      gl.bindFramebuffer(gl[role], it);
      gl.deleteFramebuffer(it);
      var line = role + ": " + name(gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING)) + ", " + name(gl.getParameter(gl.READ_FRAMEBUFFER_BINDING)) + " " + error(gl);
      gl.clear(gl.COLOR_BUFFER_BIT);
      line += ", clear " + error(gl);
      gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
      return line + ", readPixels " + error(gl);
    });
  },
  "framebufferTexture2D: a texture that was never bound": function (gl) {
    frame(gl, {});
    return ["TEXTURE_2D", "TEXTURE_CUBE_MAP_POSITIVE_X", "TEXTURE_CUBE_MAP", "TEXTURE_3D", "RGBA"].map(function (target) {
      return target + ": " + [0, -1, 99].map(function (level) { gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl[target], gl.createTexture(), level); return error(gl); }).join(" ");
    });
  },
  "bindFramebuffer: one for reading and one for drawing": function (gl) {
    var one = frame(gl, { 0: store(gl, "RGBA8") }), two = frame(gl, { 0: store(gl, "RGBA8") }), result = [], name = function (it) { return it === one ? "one" : it === two ? "two" : it; };
    var say = function (label) { result.push(label + ": " + [name(gl.getParameter(gl.FRAMEBUFFER_BINDING)), name(gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING)), name(gl.getParameter(gl.READ_FRAMEBUFFER_BINDING)), gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE, gl.checkFramebufferStatus(gl.READ_FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE].join(" ") + " " + error(gl)); };
    say("both");
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, one);
    say("read from one");
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(pixel(gl, 1, 1).join());
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    say("draw into the drawing buffer");
    gl.framebufferRenderbuffer(gl.READ_FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, null);
    say("nothing to read");
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    result.push("readPixels " + error(gl));
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push("clear " + error(gl));
    gl.framebufferRenderbuffer(gl.DRAW_FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, null);
    result.push("the drawing buffer has no places " + error(gl));
    gl.deleteFramebuffer(one);
    say("deleted");
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, two);
    return result.concat(pixel(gl, 1, 1).join(), error(gl));
  },
  // What is deleted leaves the framebuffers that are bound, also the one that is only read from, and no others.
  "bindFramebuffer: images that are deleted": function (gl) {
    var result = [], places = ["COLOR_ATTACHMENT0", "DEPTH_ATTACHMENT"], make = { Texture: function () { var it = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, it); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, 8, 8); return it; }, Renderbuffer: function () { return store(gl, "RGBA8"); } };
    Object.keys(make).forEach(function (kind) {
      [["READ_FRAMEBUFFER", "DRAW_FRAMEBUFFER"], ["DRAW_FRAMEBUFFER", "READ_FRAMEBUFFER"], ["READ_FRAMEBUFFER", null], ["FRAMEBUFFER", null], [null, "FRAMEBUFFER"]].forEach(function (targets) {
        var it = make[kind](), own = frame(gl, { DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16") }), other = frame(gl, { 0: store(gl, "RGBA8") });
        gl.bindFramebuffer(gl.FRAMEBUFFER, own);
        if (kind === "Texture") gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, it, 0); else gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, it);
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        if (targets[1]) gl.bindFramebuffer(gl[targets[1]], other);
        if (targets[0]) gl.bindFramebuffer(gl[targets[0]], own);
        gl["delete" + kind](it);
        gl.bindFramebuffer(gl.FRAMEBUFFER, own);
        result.push(kind + " at " + targets[0] + ": " + error(gl) + " " + status(gl) + " " + places.map(function (place) { return gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl[place], gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE); }).join());
      });
    });
    return result;
  },
  "framebufferRenderbuffer: depths and stencil values in one": function (gl) {
    var both = store(gl, "DEPTH24_STENCIL8"), depth = store(gl, "DEPTH_COMPONENT16"), F = gl.FRAMEBUFFER, D = gl.DEPTH_ATTACHMENT, S = gl.STENCIL_ATTACHMENT, B = gl.DEPTH_STENCIL_ATTACHMENT, result = [];
    frame(gl, { 0: store(gl, "RGBA8") });
    var say = function (label) { result.push(label + ": " + [D, S, B].map(function (place) { var it = gl.getFramebufferAttachmentParameter(F, place, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME); return (it === both ? "both" : it === depth ? "depth" : it) + " " + error(gl); }).join(", ") + " " + status(gl)); };
    gl.framebufferRenderbuffer(F, B, gl.RENDERBUFFER, both);
    say("both");
    gl.framebufferRenderbuffer(F, D, gl.RENDERBUFFER, depth);
    say("another depth");
    gl.framebufferRenderbuffer(F, D, gl.RENDERBUFFER, null);
    say("no depth");
    gl.framebufferRenderbuffer(F, D, gl.RENDERBUFFER, both);
    say("the same again");
    gl.framebufferRenderbuffer(F, B, gl.RENDERBUFFER, null);
    say("nothing");
    return result;
  },
  // All parts have to have the same size, which OpenGL ES 3.0 does not want (6.27), and no image can take two outputs (6.34).
  "checkFramebufferStatus: sizes, and an image twice": function (gl) {
    var result = [], play = function (label, parts) { frame(gl, parts); result.push(label + ": " + status(gl) + " " + error(gl)); }, one = store(gl, "RGBA8"), T = gl.TEXTURE_2D_ARRAY, layers = gl.createTexture();
    play("two sizes", { 0: one, 1: store(gl, "RGBA8", 0, 4) });
    play("a smaller depth", { 0: one, DEPTH_ATTACHMENT: store(gl, "DEPTH_COMPONENT16", 0, 8, 4) });
    play("twice", { 0: one, 1: one });
    gl.bindTexture(T, layers);
    gl.texStorage3D(T, 2, gl.RGBA8, 8, 8, 2);
    framebuffer(gl);
    gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, layers, 0, 0);
    gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT1, layers, 0, 1);
    result.push("two layers: " + status(gl));
    gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT1, layers, 0, 0);
    result.push("one layer twice: " + status(gl));
    return result.concat(error(gl));
  },
  "getFramebufferAttachmentParameter: every kind of image": function (gl) {
    var result = [], F = gl.FRAMEBUFFER, names = ["OBJECT_TYPE", "RED_SIZE", "GREEN_SIZE", "BLUE_SIZE", "ALPHA_SIZE", "DEPTH_SIZE", "STENCIL_SIZE", "COMPONENT_TYPE", "COLOR_ENCODING", "TEXTURE_LEVEL", "TEXTURE_LAYER"];
    // Where depths and stencil values share an image, Chromium says what the depths are made of.
    var say = function (label, place) { result.push(label + ": " + names.map(function (name) { if (name === "COMPONENT_TYPE" && /8 STENCIL/.test(label)) return "-"; var found = gl.getFramebufferAttachmentParameter(F, gl[place], gl["FRAMEBUFFER_ATTACHMENT_" + name]), problem = error(gl); return problem === "ok" ? found : problem; }).join()); };
    ["BACK", "DEPTH", "STENCIL", "COLOR_ATTACHMENT0", "DEPTH_ATTACHMENT", "FRONT"].forEach(function (place) { say("drawing buffer " + place, place); });
    ["RGBA8", "RGB8", "SRGB8_ALPHA8", "RGB10_A2", "RGB10_A2UI", "R8", "RG16I", "RGBA32UI", "RGB565"].forEach(function (format) { frame(gl, { 0: store(gl, format) }); say(format, "COLOR_ATTACHMENT0"); });
    ["DEPTH_COMPONENT16", "DEPTH_COMPONENT32F"].forEach(function (format) { frame(gl, { DEPTH_ATTACHMENT: store(gl, format) }); say(format, "DEPTH_ATTACHMENT"); });
    ["DEPTH24_STENCIL8", "DEPTH32F_STENCIL8"].forEach(function (format) { frame(gl, { DEPTH_STENCIL_ATTACHMENT: store(gl, format) }); ["DEPTH_ATTACHMENT", "STENCIL_ATTACHMENT", "DEPTH_STENCIL_ATTACHMENT"].forEach(function (place) { say(format + " " + place, place); }); });
    frame(gl, { STENCIL_ATTACHMENT: store(gl, "STENCIL_INDEX8") });
    say("STENCIL_INDEX8", "STENCIL_ATTACHMENT");
    ["COLOR_ATTACHMENT0", "DEPTH_ATTACHMENT"].forEach(function (place) { var wrong = {}; wrong[place] = store(gl, "STENCIL_INDEX8"); frame(gl, wrong); say("STENCIL_INDEX8 as " + place, place); });
    ["DEPTH_COMPONENT32F", "RGBA8I"].forEach(function (format) { frame(gl, { STENCIL_ATTACHMENT: store(gl, format) }); say(format + " as a stencil", "STENCIL_ATTACHMENT"); });
    say("nothing", "COLOR_ATTACHMENT0");
    F = gl.READ_FRAMEBUFFER;
    gl.bindFramebuffer(F, null);
    say("the one for reading", "BACK");
    return result;
  },

  // ---- reading ------------------------------------------------------------------------------------
  "readPixels: every format that can be drawn into": function (gl) {
    var result = [], kinds = { RGBA8: "f", RGB8: "f", RGB565: "f", RGBA4: "f", RGB5_A1: "f", RGB10_A2: "f", SRGB8_ALPHA8: "f", R8: "f", RG8: "f", R8I: "i", R8UI: "u", R16I: "i", R16UI: "u", R32I: "i", R32UI: "u", RG8I: "i", RG8UI: "u", RG16I: "i", RG16UI: "u", RG32I: "i", RG32UI: "u", RGBA8I: "i", RGBA8UI: "u", RGBA16I: "i", RGBA16UI: "u", RGBA32I: "i", RGBA32UI: "u", RGB10_A2UI: "u" };
    var arrays = { 5120: Int8Array, 5121: Uint8Array, 5122: Int16Array, 5123: Uint16Array, 5124: Int32Array, 5125: Uint32Array, 32819: Uint16Array, 32820: Uint16Array, 33635: Uint16Array, 33640: Uint32Array };
    Object.keys(kinds).forEach(function (name) {
      var kind = kinds[name], isSmall = /8/.test(name);
      frame(gl, { 0: store(gl, name, 0, 3, 2) });
      gl.enable(gl.SCISSOR_TEST);
      for (var x = 0; x < 3; x++) {
        gl.scissor(x, 0, 1, 2);
        // Drivers do not round colours with ten bits alike.
        if (kind === "f") gl.clearBufferfv(gl.COLOR, 0, name === "RGB10_A2" ? [1, 0, 1, x / 3] : [1, 0.6, 0.2, x / 3]); else if (kind === "i") gl.clearBufferiv(gl.COLOR, 0, [-x, 100, isSmall ? -128 : -30000, 5]); else gl.clearBufferuiv(gl.COLOR, 0, [x, 200, isSmall ? 255 : 1000, 2]);
      }
      gl.disable(gl.SCISSOR_TEST);
      var format = gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_FORMAT), type = gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_TYPE), usual = kind === "f" ? read(gl, 0, 0, 3, 1, "RGBA", "UNSIGNED_BYTE", Uint8Array, 4) : kind === "i" ? read(gl, 0, 0, 3, 1, "RGBA_INTEGER", "INT", Int32Array, 4) : read(gl, 0, 0, 3, 1, "RGBA_INTEGER", "UNSIGNED_INT", Uint32Array, 4);
      var first = error(gl), own = new arrays[type](24);
      gl.pixelStorei(gl.PACK_ALIGNMENT, 1);
      gl.readPixels(0, 0, 3, 2, format, type, own);
      result.push(name + ": " + usual + " " + first + "; " + format + " " + type + " " + Array.prototype.join.call(own) + " " + error(gl));
    });
    return result;
  },
  "readPixels: gaps, and pixels outside": function (gl) {
    var result = [];
    frame(gl, { 0: store(gl, "RG8UI", 0, 3, 3) });
    gl.clearBufferuiv(gl.COLOR, 0, [1, 2, 0, 0]);
    var play = function (label, settings, x, y, width, height, offset) {
      var all = new Uint8Array(48).fill(9);
      for (var name in settings) gl.pixelStorei(gl["PACK_" + name], settings[name]);
      if (offset === undefined) gl.readPixels(x, y, width, height, gl.RG_INTEGER, gl.UNSIGNED_BYTE, all); else gl.readPixels(x, y, width, height, gl.RG_INTEGER, gl.UNSIGNED_BYTE, all, offset);
      result.push(label + ": " + error(gl) + " " + Array.prototype.join.call(all, ""));
      for (name in settings) gl.pixelStorei(gl["PACK_" + name], name === "ALIGNMENT" ? 4 : 0);
    };
    play("alignment 4", {}, 0, 0, 3, 2);
    play("alignment 1", { ALIGNMENT: 1 }, 0, 0, 3, 2);
    play("alignment 8", { ALIGNMENT: 8 }, 0, 0, 3, 3);
    play("long rows", { ROW_LENGTH: 5 }, 0, 0, 3, 2);
    play("skip a row", { SKIP_ROWS: 1 }, 0, 0, 3, 2);
    play("skip pixels", { SKIP_PIXELS: 2, ROW_LENGTH: 5 }, 0, 0, 3, 2);
    play("from 5", {}, 0, 0, 3, 2, 5);
    play("partly outside", {}, -1, 1, 3, 3);
    play("partly outside, with gaps", { ROW_LENGTH: 4, SKIP_PIXELS: 1, SKIP_ROWS: 1, ALIGNMENT: 2 }, 2, -1, 2, 3, 3);
    play("all outside", {}, 5, 5, 2, 2);
    play("no room", { SKIP_ROWS: 9 }, 0, 0, 3, 2);
    return result;
  },
  "readPixels: into a buffer": function (gl) {
    var result = [], P = gl.PIXEL_PACK_BUFFER, play = function (label, settings, area, format, type, offset) {
      gl.bindBuffer(P, gl.createBuffer());
      gl.bufferData(P, new Uint8Array(48).fill(9), gl.STREAM_READ);
      // The last buffer that was written is another one, and it stays as it is.
      gl.bindBuffer(gl.COPY_WRITE_BUFFER, gl.createBuffer());
      gl.bufferData(gl.COPY_WRITE_BUFFER, new Uint8Array(48).fill(7), gl.STREAM_READ);
      for (var name in settings) gl.pixelStorei(gl["PACK_" + name], settings[name]);
      gl.readPixels(area[0], area[1], area[2], area[3], gl[format], gl[type], offset);
      var all = new Uint8Array(48), others = new Uint8Array(48);
      gl.getBufferSubData(P, 0, all);
      gl.getBufferSubData(gl.COPY_WRITE_BUFFER, 0, others);
      result.push(label + ": " + error(gl) + " " + Array.prototype.join.call(all) + (others.every(function (it) { return it === 7; }) ? "" : ", and something in the other buffer"));
      for (name in settings) gl.pixelStorei(gl["PACK_" + name], name === "ALIGNMENT" ? 4 : 0);
    };
    squares(gl, 8);
    play("bytes", {}, [3, 3, 2, 2], "RGBA", "UNSIGNED_BYTE", 4);
    play("partly outside", { ROW_LENGTH: 3, SKIP_PIXELS: 1 }, [-1, 7, 2, 2], "RGBA", "UNSIGNED_BYTE", 0);
    frame(gl, { 0: store(gl, "RG8UI", 0, 3, 3) });
    gl.clearBufferuiv(gl.COLOR, 0, [1, 2, 0, 0]);
    play("two numbers", {}, [0, 0, 3, 2], "RG_INTEGER", "UNSIGNED_BYTE", 1);
    play("two numbers with gaps", { SKIP_ROWS: 1, ALIGNMENT: 8 }, [0, 0, 3, 3], "RG_INTEGER", "UNSIGNED_BYTE", 2);
    play("four numbers", {}, [0, 0, 2, 1], "RGBA_INTEGER", "UNSIGNED_INT", 8);
    play("too far", {}, [0, 0, 2, 1], "RGBA_INTEGER", "UNSIGNED_INT", 20);
    frame(gl, { 0: store(gl, "RGB10_A2", 0, 2, 2) });
    gl.clearColor(1, 0, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    play("packed", {}, [0, 0, 2, 2], "RGBA", "UNSIGNED_INT_2_10_10_10_REV", 4);
    play("an odd place", {}, [0, 0, 2, 2], "RGBA", "UNSIGNED_INT_2_10_10_10_REV", 2);
    frame(gl, { 0: store(gl, "RGBA4", 0, 2, 2) });
    gl.clear(gl.COLOR_BUFFER_BIT);
    play("four bits", {}, [0, 0, 2, 2], "RGBA", "UNSIGNED_SHORT_4_4_4_4", 2);
    return result;
  },

  // ---- invalidating -------------------------------------------------------------------------------
  "invalidateFramebuffer: what is allowed": function (gl) {
    var result = [], F = gl.FRAMEBUFFER, play = function (label, list) { gl.invalidateFramebuffer(F, list); var first = error(gl); gl.invalidateSubFramebuffer(F, list, 1, 1, 2, 2); result.push(label + ": " + first + " " + error(gl)); };
    play("colour, depth and stencil", [gl.COLOR, gl.DEPTH, gl.STENCIL]);
    play("nothing", []);
    play("an attachment", [gl.COLOR_ATTACHMENT0]);
    frame(gl, { 0: store(gl, "RGBA8") });
    play("its own", [gl.COLOR_ATTACHMENT0]);
    play("what is not there", [gl.COLOR_ATTACHMENT5, gl.DEPTH_ATTACHMENT, gl.DEPTH_STENCIL_ATTACHMENT]);
    play("names of the drawing buffer", [gl.COLOR]);
    play("more than there can be", [gl.COLOR_ATTACHMENT0 + gl.getParameter(gl.MAX_COLOR_ATTACHMENTS)]);
    play("something else", [gl.RGBA]);
    play("something else after its own", [gl.COLOR_ATTACHMENT0, gl.RGBA]);
    play("too many after its own", [gl.COLOR_ATTACHMENT0, gl.COLOR_ATTACHMENT0 + gl.getParameter(gl.MAX_COLOR_ATTACHMENTS)]);
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.invalidateSubFramebuffer(F, [gl.COLOR_ATTACHMENT0], 0, 0, 2, 2);
    return result.concat(pixel(gl, 5, 5).join(), error(gl));
  }
});
