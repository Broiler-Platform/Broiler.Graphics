// One case for each part of section 6 of the WebGL 2.0 specification, which says what WebGL 2 does not take from OpenGL
// ES 3.0. Most of these rules have more cases in the files about their operations.

var FULL = "#version 300 es\nvoid main() { gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), 0.5, 1.0); gl_PointSize = 1.0; }";
var HEAD = "#version 300 es\nprecision highp float; precision highp int; precision highp sampler3D; precision highp sampler2DArray; ";

function filling(gl, head, body, vertex) {
  var it = program(gl, vertex || FULL, HEAD + head + " void main() { " + body + " }");
  gl.useProgram(it);
  return it;
}

function compiles(gl, type, source) { return gl.getShaderParameter(shader(gl, gl[type], source), gl.COMPILE_STATUS); }

function links(gl, vertex, fragment, prepare) {
  var it = gl.createProgram();
  gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, vertex));
  gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, fragment || HEAD + "out vec4 o; void main() { o = vec4(1); }"));
  if (prepare) prepare(it);
  gl.linkProgram(it);
  return gl.getProgramParameter(it, gl.LINK_STATUS);
}

function draw(gl) { gl.drawArrays(gl.TRIANGLES, 0, 3); return error(gl); }

function buffer(gl, target, size) { var it = gl.createBuffer(); gl.bindBuffer(gl[target], it); gl.bufferData(gl[target], size || 64, gl.STATIC_DRAW); return it; }

function absent(gl, names) { return names.filter(function (name) { return name in gl || name in WebGL2RenderingContext; }).join() || "none of them"; }

function newTexture(gl, target) { var it = gl.createTexture(); gl.bindTexture(gl[target], it); gl.texParameteri(gl[target], gl.TEXTURE_MIN_FILTER, gl.NEAREST); gl.texParameteri(gl[target], gl.TEXTURE_MAG_FILTER, gl.NEAREST); return it; }

Object.assign(cases, {
  "6.1: Buffer Object Binding": function (gl) {
    var targets = ["ARRAY_BUFFER", "COPY_READ_BUFFER", "COPY_WRITE_BUFFER", "PIXEL_PACK_BUFFER", "PIXEL_UNPACK_BUFFER", "TRANSFORM_FEEDBACK_BUFFER", "UNIFORM_BUFFER"], indices = buffer(gl, "ELEMENT_ARRAY_BUFFER");
    return ["indices: " + targets.map(function (target) { gl.bindBuffer(gl[target], indices); return error(gl); }).join(" ")].concat(targets.map(function (target) {
      var it = buffer(gl, target), line = [error(gl)];
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, it);
      line.push(error(gl));
      gl.bindBuffer(gl.COPY_READ_BUFFER, it);
      return target + ": " + line.concat(error(gl)).join(" ");
    }));
  },
  "6.2: Copying Buffers": function (gl) {
    var indices = buffer(gl, "ELEMENT_ARRAY_BUFFER", new Uint8Array([1, 2, 3, 4])), other = buffer(gl, "ARRAY_BUFFER", new Uint8Array([5, 6, 7, 8])), all = new Uint8Array(4), result = [];
    gl.copyBufferSubData(gl.ELEMENT_ARRAY_BUFFER, gl.ARRAY_BUFFER, 0, 0, 4);
    result.push(error(gl));
    gl.copyBufferSubData(gl.ARRAY_BUFFER, gl.ELEMENT_ARRAY_BUFFER, 0, 0, 4);
    result.push(error(gl));
    gl.getBufferSubData(gl.ARRAY_BUFFER, 0, all);
    return result.concat(show(all), error(gl));
  },
  "6.3: Preventing undefined behavior with Transform Feedback": function (gl) {
    var own = buffer(gl, "PIXEL_PACK_BUFFER"), result = [];
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0);
    result.push(error(gl));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0);
    result.push(error(gl));
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, null);
    // The general place does not count.
    gl.bindBuffer(gl.TRANSFORM_FEEDBACK_BUFFER, own);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, 0);
    return result.concat(error(gl));
  },
  "6.4: Draw Buffers": function (gl) {
    var result = [gl.getParameter(gl.MAX_COLOR_ATTACHMENTS) === gl.getParameter(gl.MAX_DRAW_BUFFERS)];
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.useProgram(program(gl, null, "void main() { }"));
    result.push("nothing written in GLSL ES 1.00: " + draw(gl) + " " + pixel(gl, 1, 1));
    filling(gl, "out vec4 o;", "");
    result.push("nothing written: " + draw(gl) + " " + pixel(gl, 1, 1));
    filling(gl, "out vec4 o;", "if (gl_FragCoord.x > 4.0) o = vec4(1);");
    result.push("sometimes nothing written: " + draw(gl) + " " + pixel(gl, 1, 1) + " " + pixel(gl, 6, 1));
    filling(gl, "", "");
    result.push("no output: " + draw(gl));
    gl.colorMask(false, false, false, false);
    return result.concat("no output and a mask: " + draw(gl));
  },
  "6.5: No Program Binaries": function (gl) {
    var it = program(gl), result = [absent(gl, ["getProgramBinary", "programBinary", "programParameteri", "PROGRAM_BINARY_LENGTH", "NUM_PROGRAM_BINARY_FORMATS", "PROGRAM_BINARY_FORMATS", "PROGRAM_BINARY_RETRIEVABLE_HINT"])];
    result.push(gl.getProgramParameter(it, 0x8741), error(gl), gl.getProgramParameter(it, 0x8257), error(gl));
    return result.concat(gl.getParameter(0x87FE), error(gl), gl.getParameter(0x87FF), error(gl));
  },
  "6.6: Range Checking": function (gl) {
    ready(gl);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array([0, 1, 2, 4294967295, 0, 1, 2, 4294967294]), gl.STATIC_DRAW);
    gl.drawElements(gl.TRIANGLES, 7, gl.UNSIGNED_INT, 0);
    return [gl.getParameter(gl.MAX_ELEMENT_INDEX) >= 16777215, error(gl), pixel(gl, 1, 1).join(), outside(gl, true)];
  },
  "6.7: Active Uniform Block Backing": function (gl) {
    filling(gl, "layout(std140) uniform Block { vec4 a[2]; }; out vec4 o;", "o = a[1];");
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var result = [draw(gl), pixel(gl, 1, 1).join()], own = gl.createBuffer();
    gl.bindBufferBase(gl.UNIFORM_BUFFER, 0, own);
    [16, 31, 32].forEach(function (size) { gl.bufferData(gl.UNIFORM_BUFFER, size, gl.STATIC_DRAW); result.push(draw(gl), pixel(gl, 1, 1).join()); });
    return result;
  },
  "6.8: Default Framebuffer": function (gl) { return [absent(gl, ["FRAMEBUFFER_UNDEFINED"]), status(gl), error(gl)]; },
  "6.9: String Length Queries": function (gl) {
    var it = filling(gl, "layout(std140) uniform Block { vec4 a; }; out vec4 o;", "o = a;"), result = [absent(gl, ["ACTIVE_UNIFORM_BLOCK_MAX_NAME_LENGTH", "TRANSFORM_FEEDBACK_VARYING_MAX_LENGTH", "UNIFORM_BLOCK_NAME_LENGTH", "UNIFORM_NAME_LENGTH", "ACTIVE_UNIFORM_MAX_LENGTH", "ACTIVE_ATTRIBUTE_MAX_LENGTH", "INFO_LOG_LENGTH", "SHADER_SOURCE_LENGTH"])];
    [0x8A35, 0x8C76].forEach(function (name) { result.push(gl.getProgramParameter(it, name), error(gl)); });
    return result.concat(gl.getActiveUniformBlockParameter(it, 0, 0x8A41), error(gl), gl.getActiveUniforms(it, [0], 0x8A39), error(gl));
  },
  "6.10: Invalid Clears": function (gl) {
    framebuffer(gl, renderbuffer(gl, gl.RGBA8I));
    return ["clearBufferfv", "clearBufferiv", "clearBufferuiv"].map(function (name) { gl[name](gl.COLOR, 0, [0, 0, 0, 0]); return name + " " + error(gl); }).concat(
      (gl.clear(gl.COLOR_BUFFER_BIT), "clear " + error(gl)), (gl.clear(gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT), "clear without colours " + error(gl)), (gl.clear(0), "clear nothing " + error(gl)));
  },
  "6.11: Invalid Texture Offsets": function (gl) {
    var least = gl.getParameter(gl.MIN_PROGRAM_TEXEL_OFFSET), most = gl.getParameter(gl.MAX_PROGRAM_TEXEL_OFFSET), play = function (offset) { return compiles(gl, "FRAGMENT_SHADER", HEAD + "uniform sampler2D s; out vec4 o; void main() { o = textureOffset(s, vec2(0), ivec2(0, " + offset + ")) + texelFetchOffset(s, ivec2(0), 0, ivec2(" + offset + ", 0)); }"); };
    return [play(least), play(most), play(least - 1), play(most + 1), error(gl)];
  },
  // What is outside gives zeros. Alpha may also be 1 then, as it is for a texture that is not complete. For a level that is
  // not there, Chromium takes another one.
  "6.12: Texel Fetches": function (gl) {
    var result = [], it = filling(gl, "uniform sampler2D flat_; uniform sampler2DArray layers; uniform sampler3D deep; uniform highp usampler2D whole; uniform ivec4 at; uniform int which; out vec4 o;",
      "if (which == 0) o = texelFetch(flat_, at.xy, at.w); else if (which == 1) o = texelFetch(layers, at.xyz, at.w); else if (which == 2) o = texelFetch(deep, at.xyz, at.w); else o = vec4(texelFetch(whole, at.xy, at.w)) / 255.0;");
    var at = gl.getUniformLocation(it, "at"), which = gl.getUniformLocation(it, "which"), full = function (size) { return new Uint8Array(size).fill(255); };
    ["flat_", "layers", "deep", "whole"].forEach(function (name, i) { gl.uniform1i(gl.getUniformLocation(it, name), i); });
    newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 2, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, full(16));
    gl.activeTexture(gl.TEXTURE1);
    newTexture(gl, "TEXTURE_2D_ARRAY");
    gl.texImage3D(gl.TEXTURE_2D_ARRAY, 0, gl.RGBA, 2, 2, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, full(32));
    gl.activeTexture(gl.TEXTURE2);
    newTexture(gl, "TEXTURE_3D");
    gl.texImage3D(gl.TEXTURE_3D, 0, gl.RGBA, 2, 2, 2, 0, gl.RGBA, gl.UNSIGNED_BYTE, full(32));
    gl.activeTexture(gl.TEXTURE3);
    newTexture(gl, "TEXTURE_2D");
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8UI, 2, 2, 0, gl.RGBA_INTEGER, gl.UNSIGNED_BYTE, full(16));
    for (var i = 0; i < 4; i++) {
      gl.uniform1i(which, i);
      result.push(["flat", "layers", "deep", "whole numbers"][i] + ": " + [[1, 1, 1, 0], [2, 0, 0, 0], [0, 2, 0, 0], [-1, 0, 0, 0], [0, -1, 0, 0], [99999, 99999, 0, 0], [0, 0, 2, 0], [0, 0, -1, 0]].map(function (place) {
        if (i % 3 === 0 && place[2] !== 0 && place[2] !== 1) return "-";
        gl.uniform4i(at, place[0], place[1], place[2], place[3]);
        var problem = draw(gl), found = pixel(gl, 1, 1);
        return problem === "ok" && found[0] + found[1] + found[2] === 0 ? "nothing" : problem + " " + found.join();
      }).join(" "));
    }
    return result;
  },
  "6.13: GLSL ES 1.00 Fragment Shader Output": function (gl) {
    return ["gl_FragData[0] = vec4(1);", "gl_FragData[1] = vec4(1);", "gl_FragData[0] = vec4(1); if (false) gl_FragData[1] = vec4(1);", "for (int i = 0; i < 1; i++) gl_FragData[i] = vec4(1);", "const int i = 0; gl_FragData[i] = vec4(1);", "gl_FragData[gl_MaxDrawBuffers - 1] = vec4(1);",
      "float a[gl_MaxDrawBuffers]; a[" + (gl.getParameter(gl.MAX_DRAW_BUFFERS) - 1) + "] = 1.0; gl_FragColor = vec4(a[0]);"].map(function (body) { return compiles(gl, "FRAGMENT_SHADER", "precision mediump float; void main() { " + body + " }"); }).concat(error(gl));
  },
  "6.14: No MapBufferRange": function (gl) {
    var result = [absent(gl, ["mapBufferRange", "flushMappedBufferRange", "unmapBuffer", "BUFFER_ACCESS_FLAGS", "BUFFER_MAP_LENGTH", "BUFFER_MAP_OFFSET", "BUFFER_MAPPED", "MAP_READ_BIT", "MAP_WRITE_BIT", "MAP_INVALIDATE_RANGE_BIT", "MAP_INVALIDATE_BUFFER_BIT", "MAP_FLUSH_EXPLICIT_BIT", "MAP_UNSYNCHRONIZED_BIT"])];
    buffer(gl, "ARRAY_BUFFER");
    [0x911F, 0x9120, 0x9121, 0x88BC, 0x88BD].forEach(function (name) { result.push(gl.getBufferParameter(gl.ARRAY_BUFFER, name) + " " + error(gl)); });
    return result;
  },
  "6.15: TIMEOUT_IGNORED": function (gl) {
    var it = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
    return [gl.TIMEOUT_IGNORED].concat([-1, 0, 1, -2, 18446744073709551615].map(function (time) { gl.waitSync(it, 0, time); return time + " " + error(gl); }));
  },
  "6.16: clientWaitSync": function (gl) {
    var it = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), most = gl.getParameter(gl.MAX_CLIENT_WAIT_TIMEOUT_WEBGL);
    return [most >= 0, gl.clientWaitSync(it, 0, most) === gl.TIMEOUT_EXPIRED, error(gl), gl.clientWaitSync(it, 0, most + 1000) === gl.WAIT_FAILED, error(gl)];
  },
  "6.17: Vertex Attribute Aliasing": function (gl) {
    var same = function (it) { gl.bindAttribLocation(it, 1, "a"); gl.bindAttribLocation(it, 1, "b"); };
    return ["GLSL ES 3.00 " + links(gl, "#version 300 es\nin vec4 a, b; void main() { gl_Position = a + b; }", null, same), "only one is used " + links(gl, "#version 300 es\nin vec4 a, b; void main() { gl_Position = a; }", null, same),
      "GLSL ES 1.00 " + links(gl, "attribute vec4 a, b; void main() { gl_Position = a + b; }", FRAGMENT, same), "GLSL ES 1.00, and only one is used " + links(gl, "attribute vec4 a, b; void main() { gl_Position = a; }", FRAGMENT, same), error(gl)];
  },
  "6.18: PRIMITIVE_RESTART_FIXED_INDEX is always enabled": function (gl) {
    var result = [absent(gl, ["PRIMITIVE_RESTART_FIXED_INDEX"])];
    gl.enable(0x8D69);
    result.push(error(gl));
    gl.disable(0x8D69);
    result.push(error(gl), gl.isEnabled(0x8D69), error(gl));
    filling(gl, "out vec4 o;", "o = vec4(1);");
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    [["UNSIGNED_BYTE", Uint8Array, 255], ["UNSIGNED_SHORT", Uint16Array, 65535], ["UNSIGNED_INT", Uint32Array, 4294967295]].forEach(function (it) {
      gl.clearColor(0, 0, 0, 1);
      gl.clear(gl.COLOR_BUFFER_BIT);
      // Without the restart, this would be a triangle.
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new it[1]([0, 1, it[2], 2, 0]), gl.STATIC_DRAW);
      gl.drawElements(gl.TRIANGLE_STRIP, 5, gl[it[0]], 0);
      result.push(it[0] + ": " + error(gl) + " " + pixel(gl, 1, 1));
      gl.drawElements(gl.TRIANGLE_STRIP, 2, gl[it[0]], 0);
      result.push(error(gl) + " " + pixel(gl, 1, 1));
    });
    return result;
  },
  "6.19: No texture swizzles": function (gl) {
    var result = [absent(gl, ["TEXTURE_SWIZZLE_R", "TEXTURE_SWIZZLE_G", "TEXTURE_SWIZZLE_B", "TEXTURE_SWIZZLE_A"])];
    newTexture(gl, "TEXTURE_2D");
    for (var name = 0x8E42; name <= 0x8E45; name++) { gl.texParameteri(gl.TEXTURE_2D, name, gl.RED); result.push(error(gl), gl.getTexParameter(gl.TEXTURE_2D, name), error(gl)); }
    return result;
  },
  // In Chromium, some of them have another error, or none. There are more in uniforms.js.
  "6.20: Queries should fail on a program that failed to link": function (gl) {
    var it = program(gl, "#version 300 es\nvoid main() { gl_Position = vec4(x); }"), result = [gl.getProgramParameter(it, gl.LINK_STATUS)];
    [["getActiveAttrib", 0], ["getActiveUniform", 0], ["getAttribLocation", "a"], ["getUniformLocation", "a"], ["getFragDataLocation", "a"]].forEach(function (call) { result.push(call[0] + ": " + gl[call[0]](it, call[1]) + " " + error(gl).replace("VALUE", "OPERATION")); });
    return result;
  },
  "6.21: Color values from a fragment shader must match the color buffer format": function (gl) {
    return ["vec4", "ivec4", "uvec4"].map(function (type) {
      filling(gl, "out " + type + " o;", "o = " + type + "(1);");
      return type + ": " + ["RGBA8", "RGBA8I", "RGBA8UI", "RGB565", "SRGB8_ALPHA8", "R32I"].map(function (format) { framebuffer(gl, renderbuffer(gl, gl[format])); return format + " " + draw(gl); }).join(", ");
    });
  },
  "6.22: A sampler type must match the internal texture format": function (gl) {
    var T = gl.TEXTURE_2D, formats = { RGBA8: ["RGBA", "UNSIGNED_BYTE"], RGBA8_SNORM: ["RGBA", "BYTE"], RGBA8I: ["RGBA_INTEGER", "BYTE"], RGBA8UI: ["RGBA_INTEGER", "UNSIGNED_BYTE"], RGBA32F: ["RGBA", "FLOAT"] };
    return ["", "i", "u"].map(function (kind) {
      filling(gl, "uniform highp " + kind + "sampler2D s; out vec4 o;", "o = vec4(texture(s, vec2(0)));");
      return kind + "sampler2D: " + Object.keys(formats).map(function (name) { newTexture(gl, "TEXTURE_2D"); gl.texImage2D(T, 0, gl[name], 1, 1, 0, gl[formats[name][0]], gl[formats[name][1]], null); return name + " " + draw(gl); }).join(", ");
    });
  },
  "6.23: Queries' results must not be made available in the current frame": function (gl) {
    var it = gl.createQuery();
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, it);
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    gl.finish();
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    for (var i = 0; i < 1000 && !gl.getQueryParameter(it, gl.QUERY_RESULT_AVAILABLE); i++);
    return [i, error(gl)];
  },
  // In shaders in GLSL ES 1.00, they can be anywhere, but not in Chromium.
  "6.24: GLSL ES 3.00 #extension directive location": function (gl) {
    return ["#extension all : warn\nprecision mediump float;", "precision mediump float;\n#extension all : warn\n", "\n\n// A comment\n#extension all : warn\n#extension foo : enable\n"].map(function (head) { return compiles(gl, "FRAGMENT_SHADER", "#version 300 es\n" + head + "\nvoid main() { }"); }).concat(error(gl));
  },
  "6.25: Only std140 layout supported in uniform blocks": function (gl) {
    return ["", "layout(std140) ", "layout(shared) ", "layout(packed) ", "layout(shared) uniform; ", "layout(packed) uniform; ", "layout(row_major) "].map(function (layout) { return (layout || "none") + ": " + compiles(gl, "FRAGMENT_SHADER", HEAD + layout + "uniform B { vec4 a; }; out vec4 o; void main() { o = a; }"); }).concat(error(gl));
  },
  // Chromium takes no structures at all in "?:".
  "6.26: Disallowed variants of GLSL ES 3.00 operators": function (gl) {
    return ["float a[2], b[2], c[2] = true ? a : b;", "struct S { float a[2]; } a, b, c = true ? a : b;", "float a, b, c = true ? a : b;", "true ? f() : f();", "float a[2], b[2], c[2] = (a, b);", "(f(), f());", "struct S { float a[2]; } a, b, c = (a, b);", "float a, b, c = (a, b);"].map(function (body) { return body + " " + compiles(gl, "FRAGMENT_SHADER", HEAD + "void f() { } void main() { " + body + " }"); });
  },
  "6.27: checkFramebufferStatus may return FRAMEBUFFER_INCOMPLETE_DIMENSIONS": function (gl) {
    framebuffer(gl, renderbuffer(gl, gl.RGBA8, 8, 8));
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT1, gl.RENDERBUFFER, renderbuffer(gl, gl.RGBA8, 8, 4));
    return [status(gl), gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_INCOMPLETE_DIMENSIONS, error(gl)];
  },
  // This also holds for blocks without matrices, but not in Chromium.
  "6.28: Uniform block matching": function (gl) {
    var names = ["", "layout(row_major) ", "layout(column_major) "], list = [];
    names.forEach(function (one) { names.forEach(function (two) { list.push((one || "none ") + "and " + (two || "none ") + ": " + links(gl, "#version 300 es\nuniform B { " + one + "mat4 a; }; void main() { gl_Position = a[0]; }", HEAD + "uniform B { " + two + "mat4 a; }; out vec4 o; void main() { o = a[0]; }")); }); });
    return list.concat(error(gl));
  },
  // The colours can stay or become zero.
  "6.29: Framebuffer contents after invalidation": function (gl) {
    framebuffer(gl, renderbuffer(gl, gl.RGBA8));
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.invalidateFramebuffer(gl.FRAMEBUFFER, [gl.COLOR_ATTACHMENT0]);
    return [["0,255,0,255", "0,0,0,0"].indexOf(pixel(gl, 1, 1).join()) >= 0, error(gl)];
  },
  "6.30: No ArrayBufferView matching texture type FLOAT_32_UNSIGNED_INT_24_8_REV": function (gl) {
    var T = gl.TEXTURE_2D, L = gl.TEXTURE_2D_ARRAY, F = gl.DEPTH_STENCIL, Y = gl.FLOAT_32_UNSIGNED_INT_24_8_REV, result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.bindTexture(T, gl.createTexture());
    gl.bindTexture(L, gl.createTexture());
    gl.texImage2D(T, 0, gl.DEPTH32F_STENCIL8, 1, 1, 0, F, Y, null); say("texImage2D without an array");
    [Float32Array, Uint32Array, Uint8Array].forEach(function (Type) {
      gl.texImage2D(T, 0, gl.DEPTH32F_STENCIL8, 1, 1, 0, F, Y, new Type(8)); say("texImage2D " + Type.name);
      gl.texSubImage2D(T, 0, 0, 0, 1, 1, F, Y, new Type(8)); say("texSubImage2D " + Type.name);
      gl.texImage3D(L, 0, gl.DEPTH32F_STENCIL8, 1, 1, 1, 0, F, Y, new Type(8)); say("texImage3D " + Type.name);
      gl.texSubImage3D(L, 0, 0, 0, 0, 1, 1, 1, F, Y, new Type(8)); say("texSubImage3D " + Type.name);
    });
    return result;
  },
  "6.31: VertexAttrib function must match shader attribute type": function (gl) {
    var result = [];
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, 256, gl.STATIC_DRAW);
    ["vec4", "ivec4", "uvec4"].forEach(function (type) {
      var it = program(gl, "#version 300 es\nlayout(location = 2) in " + type + " a; void main() { gl_Position = vec4(a); }", HEAD + "out vec4 o; void main() { o = vec4(1); }"), line = [];
      gl.useProgram(it);
      gl.disableVertexAttribArray(2);
      gl.vertexAttrib4f(2, 0, 0, 0, 1); line.push("vertexAttrib4f " + draw(gl));
      gl.vertexAttribI4i(2, 0, 0, 0, 1); line.push("vertexAttribI4i " + draw(gl));
      gl.vertexAttribI4ui(2, 0, 0, 0, 1); line.push("vertexAttribI4ui " + draw(gl));
      gl.enableVertexAttribArray(2);
      gl.vertexAttribPointer(2, 1, gl.BYTE, false, 0, 0); line.push("vertexAttribPointer " + draw(gl));
      ["BYTE", "UNSIGNED_BYTE", "SHORT", "UNSIGNED_SHORT", "INT", "UNSIGNED_INT"].forEach(function (name) { gl.vertexAttribIPointer(2, 1, gl[name], 0, 0); line.push("vertexAttribIPointer " + name + " " + draw(gl)); });
      result.push(type + ": " + line.join(", "));
    });
    return result;
  },
  "6.32: Transform feedback primitive capture": function (gl) {
    var it, result = [], own = gl.createBuffer(), all = new Float32Array(3);
    result.push(links(gl, "#version 300 es\nout float a; out vec2 b; void main() { if (gl_VertexID > 5) { a = 1.0; b = vec2(1); } gl_Position = vec4(0, 0, 0, 1); gl_PointSize = 1.0; }", null, function (one) { it = one; gl.transformFeedbackVaryings(one, ["a", "b"], gl.INTERLEAVED_ATTRIBS); }));
    gl.useProgram(it);
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own);
    gl.bufferData(gl.TRANSFORM_FEEDBACK_BUFFER, new Float32Array([7, 7, 7]), gl.STREAM_READ);
    gl.beginTransformFeedback(gl.POINTS);
    gl.drawArrays(gl.POINTS, 0, 1);
    gl.endTransformFeedback();
    gl.getBufferSubData(gl.TRANSFORM_FEEDBACK_BUFFER, 0, all);
    return result.concat(show(all), error(gl));
  },
  "6.33: gl_FragDepth": function (gl) {
    filling(gl, "out vec4 o;", "o = vec4(1); if (gl_FragCoord.x > 4.0) gl_FragDepth = 1.0;");
    gl.enable(gl.DEPTH_TEST);
    gl.depthFunc(gl.ALWAYS);
    var result = [draw(gl)];
    filling(gl, "out vec4 o;", "o = vec4(0, 1, 0, 1); gl_FragDepth = 0.001;");
    gl.depthFunc(gl.LESS);
    return result.concat(draw(gl), pixel(gl, 1, 1).join(), pixel(gl, 6, 1).join());
  },
  "6.34: Framebuffer color attachments": function (gl) {
    var it = renderbuffer(gl, gl.RGBA8), result = [];
    framebuffer(gl, it);
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT3, gl.RENDERBUFFER, it);
    return [status(gl), gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_UNSUPPORTED, error(gl)];
  },
  // The example of the specification: six colours, two beside each other and three rows of them
  "6.35: Pixel store parameters for uploads from TexImageSource": function (gl) {
    var bytes = [], result = [], T = gl.TEXTURE_3D, it = filling(gl, "uniform sampler3D s; uniform int z; out vec4 o;", "o = texelFetch(s, ivec3(0, 0, z), 0);"), at = gl.getUniformLocation(it, "z");
    for (var y = 0; y < 48; y++) for (var x = 0; x < 32; x++) bytes.push((x >> 4) + 2 * (y >> 4), 0, 0, 255);
    var image = imageData(32, 48, bytes);
    newTexture(gl, "TEXTURE_3D");
    [[0, 0, 0], [16, 16, 0], [0, 0, 16], [16, 0, 16]].forEach(function (skips) {
      gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, skips[0]);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS, skips[1]);
      gl.pixelStorei(gl.UNPACK_IMAGE_HEIGHT, skips[2]);
      gl.pixelStorei(gl.UNPACK_ALIGNMENT, 8);
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH, 1);
      gl.texImage3D(T, 0, gl.RGBA, 2, 1, 3, 0, gl.RGBA, gl.UNSIGNED_BYTE, image);
      result.push(skips.join() + ": " + error(gl) + " " + [0, 1, 2].map(function (z) { gl.uniform1i(at, z); draw(gl); return pixel(gl, 1, 1)[0]; }).join());
    });
    return result;
  },
  "6.36: Pixel store parameter constraints": function (gl) {
    var result = [], T = gl.TEXTURE_2D, L = gl.TEXTURE_2D_ARRAY, all = new Uint8Array(4096), R = gl.RGBA, B = gl.UNSIGNED_BYTE, play = function (label, settings, calls) {
      for (var name in settings) gl.pixelStorei(gl[name], settings[name]);
      result.push(label + ": " + calls.map(function (call) { call(); return error(gl); }).join(" "));
      for (name in settings) gl.pixelStorei(gl[name], 0);
    };
    gl.bindTexture(T, gl.createTexture());
    gl.texImage2D(T, 0, R, 4, 4, 0, R, B, null);
    gl.bindTexture(L, gl.createTexture());
    gl.texImage3D(L, 0, R, 4, 4, 2, 0, R, B, null);
    var flat = [function () { gl.texImage2D(T, 0, R, 4, 4, 0, R, B, all); }, function () { gl.texSubImage2D(T, 0, 0, 0, 4, 4, R, B, all); }, function () { gl.texImage2D(T, 0, R, 4, 4, 0, R, B, null); }];
    var deep = [function () { gl.texImage3D(L, 0, R, 4, 4, 2, 0, R, B, all); }, function () { gl.texSubImage3D(L, 0, 0, 0, 0, 4, 4, 2, R, B, all); }, function () { gl.texImage3D(L, 0, R, 4, 4, 2, 0, R, B, null); }];
    var read = [function () { gl.readPixels(0, 0, 4, 4, R, B, all); }], everything = flat.concat(deep, read);
    play("nothing", {}, everything);
    play("one pixel skipped", { UNPACK_SKIP_PIXELS: 1, PACK_SKIP_PIXELS: 1 }, everything);
    play("and a longer row", { UNPACK_SKIP_PIXELS: 1, PACK_SKIP_PIXELS: 1, UNPACK_ROW_LENGTH: 5, PACK_ROW_LENGTH: 5 }, everything);
    play("a row skipped", { UNPACK_SKIP_ROWS: 1, PACK_SKIP_ROWS: 1 }, everything);
    play("and a higher image", { UNPACK_SKIP_ROWS: 1, UNPACK_IMAGE_HEIGHT: 5 }, everything);
    play("upside down", { UNPACK_FLIP_Y_WEBGL: 1 }, everything);
    play("with alpha", { UNPACK_PREMULTIPLY_ALPHA_WEBGL: 1 }, everything);
    gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER, gl.createBuffer());
    gl.bufferData(gl.PIXEL_UNPACK_BUFFER, 4096, gl.STATIC_DRAW);
    var stored = [function () { gl.texImage2D(T, 0, R, 4, 4, 0, R, B, 0); }, function () { gl.texSubImage2D(T, 0, 0, 0, 4, 4, R, B, 0); }, function () { gl.texImage3D(L, 0, R, 4, 4, 2, 0, R, B, 0); }, function () { gl.texSubImage3D(L, 0, 0, 0, 0, 4, 4, 2, R, B, 0); }];
    play("from a buffer", {}, stored);
    play("from a buffer, one pixel skipped", { UNPACK_SKIP_PIXELS: 1 }, stored);
    play("from a buffer, a row skipped", { UNPACK_SKIP_ROWS: 1 }, stored);
    play("from a buffer, upside down", { UNPACK_FLIP_Y_WEBGL: 1 }, stored);
    play("from a buffer, with alpha", { UNPACK_PREMULTIPLY_ALPHA_WEBGL: 1 }, stored);
    return result;
  },
  "6.37: No ETC2 and EAC compressed texture formats": function (gl) {
    var result = [absent(gl, ["COMPRESSED_R11_EAC", "COMPRESSED_RGB8_ETC2", "COMPRESSED_RGBA8_ETC2_EAC"]), gl.getParameter(gl.COMPRESSED_TEXTURE_FORMATS).length];
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
    for (var format = 0x9270; format <= 0x9279; format++) { gl.compressedTexImage2D(gl.TEXTURE_2D, 0, format, 4, 4, 0, new Uint8Array(format === 0x9272 || format === 0x9273 || format > 0x9277 ? 16 : 8)); result.push(error(gl)); gl.texStorage2D(gl.TEXTURE_2D, 1, format, 4, 4); result.push(error(gl)); }
    return [result.join(" ")];
  },
  "6.38: The value of UNIFORM_BUFFER_OFFSET_ALIGNMENT must be divisible by 4": function (gl) { return [gl.getParameter(gl.UNIFORM_BUFFER_OFFSET_ALIGNMENT) % 4, error(gl)]; },
  "6.39: Sync objects' results must not be made available in the current frame": function (gl) {
    var it = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
    gl.finish();
    for (var i = 0; i < 1000 && gl.getSyncParameter(it, gl.SYNC_STATUS) === gl.UNSIGNALED && gl.clientWaitSync(it, gl.SYNC_FLUSH_COMMANDS_BIT, 0) === gl.TIMEOUT_EXPIRED; i++);
    return [i, error(gl)];
  },
  "6.40: blitFramebuffer rectangle width/height limitations": function (gl) {
    var most = 2147483647;
    framebuffer(gl, renderbuffer(gl, gl.RGBA8));
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
    return [[0, 0, most, 1, 0, 0, 1, 1], [-1, 0, most, 1, 0, 0, 1, 1], [0, 0, 1, 1, most, 0, -1, 1], [0, -most - 1, 1, 0, 0, 0, 1, 1], [0, 0, 1, 1, 0, -2, 1, most], [0, 0, 1, 1, 0, 0, 1, most]].map(function (area) { gl.blitFramebuffer.apply(gl, area.concat(gl.COLOR_BUFFER_BIT, gl.NEAREST)); return error(gl); });
  },
  "6.41: GenerateMipmap requires positive image dimensions": function (gl) {
    return [[0, 0], [0, 4], [1, 1], [3, 5]].map(function (size) { gl.bindTexture(gl.TEXTURE_2D, gl.createTexture()); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, size[0], size[1], 0, gl.RGBA, gl.UNSIGNED_BYTE, null); gl.generateMipmap(gl.TEXTURE_2D); return size.join(" x ") + ": " + error(gl); });
  },
  "6.42: deleteQuery implicitly calls endQuery if the query is active": function (gl) {
    var it = gl.createQuery();
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, it);
    gl.deleteQuery(it);
    var result = [error(gl), gl.getQuery(gl.ANY_SAMPLES_PASSED, gl.CURRENT_QUERY)];
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    return result.concat(error(gl));
  },
  "6.43: Required compressed texture formats": function (gl) {
    var has = function (name) { return gl.getSupportedExtensions().indexOf(name) >= 0 && gl.getExtension(name) !== null; };
    return [has("WEBGL_compressed_texture_etc") || has("WEBGL_compressed_texture_s3tc") && has("WEBGL_compressed_texture_s3tc_srgb") && has("EXT_texture_compression_rgtc"), error(gl)];
  },
  "6.44: E.g. sampler2DShadow does not guarantee e.g. LINEAR filtering": function (gl) {
    var T = gl.TEXTURE_2D;
    filling(gl, "uniform highp sampler2DShadow s; out vec4 o;", "o = vec4(texture(s, vec3(0.5, 0.5, 0.25)), 0, 0, 1);");
    gl.bindTexture(T, gl.createTexture());
    gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(T, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
    return ["DEPTH_COMPONENT16 UNSIGNED_SHORT", "DEPTH_COMPONENT24 UNSIGNED_INT", "DEPTH_COMPONENT32F FLOAT"].map(function (line) { var it = line.split(" "), one = { UNSIGNED_SHORT: new Uint16Array([65535]), UNSIGNED_INT: new Uint32Array([4294967295]), FLOAT: new Float32Array([1]) }[it[1]]; gl.texImage2D(T, 0, gl[it[0]], 1, 1, 0, gl.DEPTH_COMPONENT, gl[it[1]], one); return line + ": " + draw(gl) + " " + pixel(gl, 1, 1); });
  },
  // A driver may clamp the colour when it is set, and then getParameter shows it.
  "6.45: Clamped Constant Blend Color": function (gl) {
    gl.blendColor(2, -1, 0.5, 3);
    var found = show(gl.getParameter(gl.BLEND_COLOR));
    return [found === "Float32Array(2,-1,0.5,3)" || found === "Float32Array(1,0,0.5,1)", error(gl)];
  },
  "6.46: Generic TRANSFORM_FEEDBACK_BUFFER state location": function (gl) {
    var own = gl.createBuffer(), result = [], ask = function () { result.push(gl.getParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING) === own, gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_BINDING, 0) === own); };
    gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, own);
    ask();
    gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, gl.createTransformFeedback());
    ask();
    gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, null);
    ask();
    return result.concat(error(gl));
  },
  "6.47: Uninitialized Compressed Textures": function (gl) {
    var X = gl.getExtension("WEBGL_compressed_texture_s3tc").COMPRESSED_RGB_S3TC_DXT1_EXT, result = [];
    gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
    gl.bindTexture(gl.TEXTURE_2D_ARRAY, gl.createTexture());
    result.push(thrown(function () { gl.compressedTexImage2D(gl.TEXTURE_2D, 0, X, 4, 4, 0, null); }), error(gl), thrown(function () { gl.compressedTexImage3D(gl.TEXTURE_2D_ARRAY, 0, X, 4, 4, 1, 0, null); }), error(gl));
    gl.texStorage2D(gl.TEXTURE_2D, 1, X, 4, 4);
    return result.concat(error(gl));
  }
});
