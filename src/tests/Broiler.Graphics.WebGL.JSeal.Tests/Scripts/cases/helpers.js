// What the cases in this folder share. Each of them gets a context of its own with 8 x 8 pixels, a depth buffer and a
// stencil buffer, and answers with a list of plain values. The same files run in Chromium, whose answers are next to
// them, and through the binding on both engines.
//
// Whoever runs them says with isWebGL2 which version of WebGL all contexts have, and supplies two functions.
// newContext(attributes, width, height) gives another context. outside(gl, isIndexed) says "allowed" if a draw that needs
// vertices outside their buffer was answered as this implementation should: WebGL leaves it open whether it is an error or
// the driver makes something up (6.6), and Chromium does the latter.

var cases = {};

var VERTEX = "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 1.0; }";
var FRAGMENT = "precision mediump float; uniform vec4 colour; void main() { gl_FragColor = colour; }";

function shader(gl, type, source) {
  var result = gl.createShader(type);
  gl.shaderSource(result, source);
  gl.compileShader(result);
  return result;
}

function program(gl, vertex, fragment) {
  var result = gl.createProgram();
  gl.attachShader(result, shader(gl, gl.VERTEX_SHADER, vertex || VERTEX));
  gl.attachShader(result, shader(gl, gl.FRAGMENT_SHADER, fragment || FRAGMENT));
  gl.linkProgram(result);
  return result;
}

// A program in use, and a buffer with a triangle that covers everything.
function ready(gl) {
  var result = program(gl);
  gl.useProgram(result);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  var position = gl.getAttribLocation(result, "position");
  gl.enableVertexAttribArray(position);
  gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 0, 0);
  gl.uniform4f(gl.getUniformLocation(result, "colour"), 1, 0, 0, 1);
  return result;
}

function pixel(gl, x, y) {
  var pixels = new Uint8Array(4);
  gl.readPixels(x, y, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
  return [pixels[0], pixels[1], pixels[2], pixels[3]];
}

function thrown(action) {
  try {
    action();
    return "nothing";
  } catch (error) {
    return error instanceof TypeError ? "TypeError" : String(error && error.name);
  }
}

function repeat(text, count) {
  var result = "";
  for (var i = 0; i < count; i++) result += text;
  return result;
}

// The name of the oldest error, or "ok". Takes only that one.
function error(gl) {
  var it = gl.getError();
  var names = { 0: "ok", 1280: "ENUM", 1281: "VALUE", 1282: "OPERATION", 1285: "MEMORY", 1286: "FRAMEBUFFER", 37442: "LOST" };
  return names[it] || String(it);
}

// Calls an operation once for each list of arguments and says what came of it.
function each(gl, name, list) {
  return Object.keys(list).map(function (label) {
    var answer = gl[name].apply(gl, list[label]);
    return label + ": " + (answer === undefined ? "" : show(answer) + " ") + error(gl);
  });
}

function show(value) {
  if (value === null || typeof value !== "object") return String(value);
  var kind = Object.prototype.toString.call(value).slice(8, -1);
  return value.length === undefined ? kind : kind + "(" + Array.prototype.join.call(value) + ")";
}

// A new texture that is bound, with an image unless there is no size.
function texture(gl, width, height, format, type, pixels) {
  var it = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D, it);
  if (width !== undefined) gl.texImage2D(gl.TEXTURE_2D, 0, format || gl.RGBA, width, height, 0, format || gl.RGBA, type || gl.UNSIGNED_BYTE, pixels || null);
  return it;
}

// The same for depths. In WebGL 2, the format has to say how many bits there are.
function depths(gl, width, height) {
  var it = texture(gl);
  gl.texImage2D(gl.TEXTURE_2D, 0, isWebGL2 ? gl.DEPTH_COMPONENT16 : gl.DEPTH_COMPONENT, width, height, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT, null);
  return it;
}

function cube(gl, side, sides, pixels) {
  var it = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_CUBE_MAP, it);
  for (var i = 0; i < (sides === undefined ? 6 : sides); i++) gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X + i, 0, gl.RGBA, side, side, 0, gl.RGBA, gl.UNSIGNED_BYTE, pixels || null);
  return it;
}

function renderbuffer(gl, format, width, height) {
  var it = gl.createRenderbuffer();
  gl.bindRenderbuffer(gl.RENDERBUFFER, it);
  if (format) gl.renderbufferStorage(gl.RENDERBUFFER, format, width || 8, height || 8);
  return it;
}

// A new framebuffer that is bound, with a texture or a renderbuffer for its colours if there is one.
function framebuffer(gl, colours) {
  var it = gl.createFramebuffer();
  gl.bindFramebuffer(gl.FRAMEBUFFER, it);
  if (colours) attach(gl, gl.COLOR_ATTACHMENT0, colours);
  return it;
}

function attach(gl, place, what) {
  if (what instanceof WebGLTexture) gl.framebufferTexture2D(gl.FRAMEBUFFER, place, gl.TEXTURE_2D, what, 0);
  else gl.framebufferRenderbuffer(gl.FRAMEBUFFER, place, gl.RENDERBUFFER, what);
}

function status(gl) {
  var names = { 36053: "complete", 36054: "attachment", 36055: "missing", 36057: "dimensions", 36061: "unsupported" };
  return names[gl.checkFramebufferStatus(gl.FRAMEBUFFER)];
}

function pixels(gl, width, height) {
  var list = new Uint8Array(width * height * 4);
  gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, list);
  return Array.prototype.join.call(list);
}

// A program in use that fills everything with a texture, and shows it as it is.
function painter(gl, isCube) {
  var it = program(gl, "attribute vec4 position; varying vec2 at; void main() { gl_Position = position; at = position.xy * 0.5 + 0.5; }", isCube
    ? "precision mediump float; varying vec2 at; uniform samplerCube image; void main() { gl_FragColor = textureCube(image, vec3(1.0, at * 0.1)); }"
    : "precision mediump float; varying vec2 at; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, at); }");
  gl.useProgram(it);
  triangle(gl, 0);
  return it;
}

// A buffer with a triangle that covers everything, for a vertex attribute.
function triangle(gl, index) {
  var it = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, it);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(index);
  gl.vertexAttribPointer(index, 2, gl.FLOAT, false, 0, 0);
  return it;
}

// Draws everything on a grey ground, and answers with the error and with a pixel.
function drawn(gl) {
  gl.clearColor(0.4, 0.4, 0.4, 0.4);
  gl.clear(gl.COLOR_BUFFER_BIT);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  return error(gl) + " " + pixel(gl, 1, 1).join();
}

// Filters that need no smaller versions of an image, and no sides that are powers of two.
function sharp(gl, target) {
  target = target || gl.TEXTURE_2D;
  gl.texParameteri(target, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
  gl.texParameteri(target, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
  gl.texParameteri(target, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(target, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
}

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

// Values of the wrong type for an argument (Web IDL)
var ODD = {
  "undefined": undefined, "null": null, "NaN": NaN, "'1'": "1", "'x'": "x", "true": true, "1.9": 1.9, "-1.9": -1.9, "2^32+1": 4294967297, "{}": {}, "[]": [], "[3]": [3],
  "valueOf": { valueOf: function () { return 1; } }, "toString": { toString: function () { return "2"; } }, "symbol": Symbol("it"), "bigint": BigInt(1),
  "bytes": new Uint8Array(4), "floats": new Float32Array(4), "buffer": new ArrayBuffer(4), "view": new DataView(new ArrayBuffer(4)), "function": function () {}, "set": new Set([1, 2])
};

// Calls an operation with every one of these values in place of every argument. The label is the name of the operation, and a
// remark can follow. GOOD[label](it) has arguments with which it works, and prepare(gl) makes what they need. skips(name,
// good, index, odd) says whether Chromium's answer is of no use, and can be left out.
function converted(gl, label, skips) {
  var path = label.split(" ")[0].split("."), name = path.pop(), it = prepare(gl), on = path.length ? gl.getExtension(path[0]) : gl, good, result = [];
  it.ext = on;
  good = GOOD[label](it);
  var play = function (args) {
    var answer, problem = thrown(function () { answer = on[name].apply(on, args); });
    if (problem !== "nothing") return problem + (error(gl) === "ok" ? "" : " and an error");
    // Texts such as messages are for people.
    return error(gl) + (answer === undefined ? "" : " " + (typeof answer === "object" || typeof answer === "string" ? (answer === null ? "null" : typeof answer) : answer));
  };
  result.push("good: " + play(good));
  // In Chromium, the only argument of these can be left out.
  if (good.length && !/VertexArrayOES$/.test(name)) result.push("one too few: " + play(good.slice(0, -1)), "none: " + play([]));
  result.push("one too many: " + play(good.concat(Symbol())));
  good.forEach(function (_, index) {
    var line = Object.keys(ODD).map(function (odd) {
      // Nobody needs to know here what comes of a buffer with 4 GB.
      if (odd === "2^32+1" && name === "bufferData" && index === 1) return null;
      // With 0xFFFFFFFF as the format or the type of texels, Chromium 159 crashes, or it gives an error that the
      // specification does not want.
      if (odd === "-1.9" && /^tex(Sub)?Image[23]D$/.test(name) && index > 2 && (good[index] === gl.RGBA || good[index] === gl.UNSIGNED_BYTE)) return null;
      if (skips && skips(label, good, index, odd)) return null;
      var args = good.slice();
      args[index] = ODD[odd];
      return odd + " " + play(args);
    });
    result.push(index + ": " + line.filter(Boolean).join(", "));
  });

  // Converting runs code of the page, from the first argument to the last. An exception ends it.
  var log = [], speak = function (stop) {
    return good.map(function (value, index) {
      if (typeof value !== "number" && typeof value !== "string") return value;
      var say = function () { log.push(index); if (index === stop) throw new RangeError("stop"); return value; };
      return { valueOf: say, toString: say };
    });
  };
  play(speak(-1));
  result.push("order: " + log.join());
  log = [];
  result.push("stopped: " + play(speak(good.length >> 1)) + " after " + log.join());
  log = [];
  if (!/VertexArrayOES$/.test(name)) result.push("too few are not converted: " + play(speak(-1).slice(0, -1)) + " " + log.join());
  return result;
}

function caseNames() { return Object.keys(cases).join("\n"); }

function runCase(name) {
  var answer;
  try {
    answer = cases[name](newContext());
  } catch (exception) {
    answer = ["the case itself threw", String(exception)];
  }
  return JSON.stringify(answer, function (key, value) { return value === undefined ? "undefined" : typeof value === "number" && !isFinite(value) ? String(value) : value; });
}
