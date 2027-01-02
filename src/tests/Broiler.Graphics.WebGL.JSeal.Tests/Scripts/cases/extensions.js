// Extensions, and what changes when a page asks for one (M3-12, M8-11). Chromium's software driver does not have all that the
// layer has: EXT_disjoint_timer_query_webgl2, EXT_texture_norm16 and KHR_parallel_shader_compile have their tests in C#, and so
// has WEBGL_compressed_texture_etc, which the layer offers only where the graphics card is one of a phone.

var EXTENSION_NAMES = (isWebGL2 ? ["EXT_color_buffer_float", "OES_draw_buffers_indexed"]
  : ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_frag_depth", "EXT_shader_texture_lod", "OES_element_index_uint", "OES_standard_derivatives", "OES_texture_float", "OES_texture_half_float", "OES_texture_half_float_linear", "OES_vertex_array_object", "WEBGL_color_buffer_float", "WEBGL_depth_texture", "WEBGL_draw_buffers"])
  .concat("EXT_color_buffer_half_float", "EXT_float_blend", "EXT_texture_compression_bptc", "EXT_texture_compression_rgtc", "EXT_texture_filter_anisotropic", "OES_texture_float_linear", "WEBGL_compressed_texture_astc", "WEBGL_compressed_texture_s3tc", "WEBGL_compressed_texture_s3tc_srgb", "WEBGL_debug_renderer_info", "WEBGL_debug_shaders", "WEBGL_lose_context", "WEBGL_multi_draw").sort();

// Draws everything in one colour, whatever the version
function plain(gl, r, g, b, a) {
  var it = program(gl);
  gl.useProgram(it);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  gl.uniform4f(gl.getUniformLocation(it, "colour"), r, g, b, a);
}

function floats(gl, x, y) {
  var it = new Float32Array(4);
  gl.readPixels(x, y, 1, 1, gl.RGBA, gl.FLOAT, it);
  return Array.prototype.map.call(it, function (v) { return Math.round(v * 1000) / 1000; }).join();
}

// The blocks of every family, with the names of their formats, the width and the height of a block and its bytes
var BLOCKS = {
  WEBGL_compressed_texture_s3tc: [["COMPRESSED_RGB_S3TC_DXT1_EXT", 4, 4, 8], ["COMPRESSED_RGBA_S3TC_DXT1_EXT", 4, 4, 8], ["COMPRESSED_RGBA_S3TC_DXT3_EXT", 4, 4, 16], ["COMPRESSED_RGBA_S3TC_DXT5_EXT", 4, 4, 16]],
  WEBGL_compressed_texture_s3tc_srgb: [["COMPRESSED_SRGB_S3TC_DXT1_EXT", 4, 4, 8], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT", 4, 4, 8], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT", 4, 4, 16], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT", 4, 4, 16]],
  EXT_texture_compression_bptc: [["COMPRESSED_RGBA_BPTC_UNORM_EXT", 4, 4, 16], ["COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT", 4, 4, 16], ["COMPRESSED_RGB_BPTC_SIGNED_FLOAT_EXT", 4, 4, 16], ["COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT", 4, 4, 16]],
  EXT_texture_compression_rgtc: [["COMPRESSED_RED_RGTC1_EXT", 4, 4, 8], ["COMPRESSED_SIGNED_RED_RGTC1_EXT", 4, 4, 8], ["COMPRESSED_RED_GREEN_RGTC2_EXT", 4, 4, 16], ["COMPRESSED_SIGNED_RED_GREEN_RGTC2_EXT", 4, 4, 16]],
  WEBGL_compressed_texture_astc: [[4, 4], [5, 4], [5, 5], [6, 5], [6, 6], [8, 5], [8, 6], [8, 8], [10, 5], [10, 6], [10, 8], [10, 10], [12, 10], [12, 12]].reduce(function (all, it) { return all.concat([["COMPRESSED_RGBA_ASTC_" + it.join("x") + "_KHR", it[0], it[1], 16], ["COMPRESSED_SRGB8_ALPHA8_ASTC_" + it.join("x") + "_KHR", it[0], it[1], 16]]); }, [])
};

function blocksOf(family, width, height) { return new Uint8Array(Math.ceil(width / family[1]) * Math.ceil(height / family[2]) * family[3]); }

Object.assign(cases, {
  "getSupportedExtensions: the ones of this layer": function (gl) {
    var all = gl.getSupportedExtensions();
    return [Array.isArray(all), EXTENSION_NAMES.filter(function (name) { return all.indexOf(name) < 0; }).join(), all.every(function (name) { return gl.getExtension(name) !== null; }), all !== gl.getSupportedExtensions(), error(gl)];
  },
  "getExtension: the same object each time": function (gl) {
    var it = gl.getExtension("OES_texture_float");
    it.mine = "still here";
    return [gl.getExtension("oes_TEXTURE_float") === it, gl.getExtension("OES_texture_float").mine, gl.getExtension("nothing"), gl.getExtension(""), gl.getExtension(null), gl.getExtension("WEBKIT_WEBGL_lose_context"), newContext().getExtension("OES_texture_float") === it, thrown(function () { gl.getExtension(); }), error(gl)];
  },
  // The interfaces have no name on the global object. What they are called differs from browser to browser.
  "getExtension: constants and methods": function (gl) {
    return EXTENSION_NAMES.map(function (name) {
      var prototype = Object.getPrototypeOf(gl.getExtension(name));
      return name + ": " + Object.getOwnPropertyNames(prototype).sort().map(function (member) {
        var it = Object.getOwnPropertyDescriptor(prototype, member);
        return member + (typeof it.value === "function" ? "()" : " " + it.value) + " " + [it.writable, it.enumerable, it.configurable].map(Number).join("");
      }).join(", ") + (Object.getPrototypeOf(prototype) === Object.prototype) + typeof globalThis[name];
    });
  },
  // A page can add something to a prototype, and then every context has it.
  "getExtension: one prototype for all contexts": function (gl) {
    var other = newContext();
    return EXTENSION_NAMES.filter(function (name) { return Object.getPrototypeOf(gl.getExtension(name)) !== Object.getPrototypeOf(other.getExtension(name)) || gl.getExtension(name) === other.getExtension(name); });
  },
  "getExtension: methods want their own object": function (gl) {
    var arrays = gl.getExtension("OES_vertex_array_object"), instanced = gl.getExtension("ANGLE_instanced_arrays");
    return [thrown(function () { instanced.vertexAttribDivisorANGLE.call(arrays, 0, 1); }), thrown(function () { arrays.createVertexArrayOES.call(gl); }), thrown(function () { (0, arrays.createVertexArrayOES)(); }), thrown(function () { instanced.vertexAttribDivisorANGLE(0); }), thrown(function () { arrays.bindVertexArrayOES({}); }), error(gl)];
  },
  "getExtension: nothing works before the page asks": function (gl) {
    texture(gl, 1, 1);
    var T = gl.TEXTURE_2D, before = function () {
      return [].concat(each(gl, "blendEquation", { min: [0x8007], max: [0x8008] }), each(gl, "hint", { derivatives: [0x8B8B, gl.NICEST] }), each(gl, "getParameter", { derivatives: [0x8B8B], "array object": [0x85B5], "draw buffer": [0x8825] }), each(gl, "texParameterf", { anisotropy: [T, 0x84FE, 2] }), each(gl, "getTexParameter", { anisotropy: [T, 0x84FE] }),
        each(gl, "texImage2D", { float: [T, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.FLOAT, null], half: [T, 0, gl.RGBA, 1, 1, 0, gl.RGBA, 0x8D61, null], depth: [T, 0, gl.DEPTH_COMPONENT, 1, 1, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT, null], "depth and stencil": [T, 0, gl.DEPTH_STENCIL, 1, 1, 0, gl.DEPTH_STENCIL, 0x84FA, null] }),
        each(gl, "getVertexAttrib", { divisor: [0, 0x88FE] }));
    };
    var result = before();
    ["EXT_blend_minmax", "OES_standard_derivatives", "OES_vertex_array_object", "WEBGL_draw_buffers", "EXT_texture_filter_anisotropic", "OES_texture_float", "OES_texture_half_float", "WEBGL_depth_texture", "ANGLE_instanced_arrays"].forEach(function (name) { gl.getExtension(name); });
    return result.concat("after", before(), "in another context", (function () { gl = newContext(); texture(gl, 1, 1); return before(); })());
  },

  "ANGLE_instanced_arrays: draws several times": function (gl) {
    var ext = gl.getExtension("ANGLE_instanced_arrays"), it = program(gl, "attribute vec2 position; attribute float shift; void main() { gl_Position = vec4(position.x + shift, position.y, 0.0, 1.0); }"), result = [];
    gl.useProgram(it);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 1, 1, 1, 1);
    var position = gl.getAttribLocation(it, "position"), shift = gl.getAttribLocation(it, "shift");
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, -0.75, -1, -1, 9, -0.75, 9]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(position);
    gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0.5, 1, 1.5]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(shift);
    gl.vertexAttribPointer(shift, 1, gl.FLOAT, false, 0, 0);
    ext.vertexAttribDivisorANGLE(shift, 1);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2, 3]), gl.STATIC_DRAW);
    var see = function () { var row = []; for (var x = 0; x < 8; x++) row.push(pixel(gl, x, 4)[0] ? 1 : 0); gl.clear(gl.COLOR_BUFFER_BIT); return row.join("") + " " + error(gl); };
    ext.drawArraysInstancedANGLE(gl.TRIANGLE_STRIP, 0, 4, 3);
    result.push(see());
    ext.drawElementsInstancedANGLE(gl.TRIANGLE_STRIP, 4, gl.UNSIGNED_BYTE, 0, 4);
    result.push(see());
    ext.vertexAttribDivisorANGLE(shift, 2);
    ext.drawArraysInstancedANGLE(gl.TRIANGLE_STRIP, 0, 4, 5);
    result.push(see(), gl.getVertexAttrib(shift, ext.VERTEX_ATTRIB_ARRAY_DIVISOR_ANGLE));
    gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    return result.concat(see());
  },
  "ANGLE_instanced_arrays: one attribute changes with each vertex, and any one will do": function (gl) {
    var ext = gl.getExtension("ANGLE_instanced_arrays"), it = gl.createProgram();
    gl.attachShader(it, shader(gl, gl.VERTEX_SHADER, "attribute float a, b, c; void main() { gl_Position = vec4(a + b + c); }"));
    gl.attachShader(it, shader(gl, gl.FRAGMENT_SHADER, FRAGMENT));
    ["a", "b", "c"].forEach(function (name, index) { gl.bindAttribLocation(it, index + 1, name); triangle(gl, index + 1); });
    gl.linkProgram(it);
    gl.useProgram(it);
    return [0, 1, 2, 3, 4, 5, 6, 7].map(function (mask) {
      for (var i = 0; i < 3; i++) ext.vertexAttribDivisorANGLE(i + 1, mask >> i & 1);
      ext.drawArraysInstancedANGLE(gl.TRIANGLES, 0, 3, 2);
      return mask + ": " + error(gl);
    });
  },
  "ANGLE_instanced_arrays: what is wrong": function (gl) {
    var ext = gl.getExtension("ANGLE_instanced_arrays"), T = gl.TRIANGLES, B = gl.UNSIGNED_BYTE;
    var ask = function (name, list) { return Object.keys(list).map(function (label) { ext[name].apply(ext, list[label]); return label + ": " + error(gl); }); };
    var result = ask("drawArraysInstancedANGLE", { "no program": [T, 0, 3, 1], "no program, negative": [T, 0, 3, -1] });
    ready(gl);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    result = result.concat(ask("drawArraysInstancedANGLE", { good: [T, 0, 3, 2], none: [T, 0, 3, 0], negative: [T, 0, 3, -1], count: [T, 0, -1, 1], first: [T, -1, 3, 1], mode: [9, 0, 3, 1], "mode, none": [9, 0, 3, 0] }),
      ask("drawElementsInstancedANGLE", { good: [T, 3, B, 0, 2], none: [T, 3, B, 0, 0], negative: [T, 3, B, 0, -1], count: [T, -1, B, 0, 1], mode: [9, 3, B, 0, 1], type: [T, 3, 0, 0, 1], offset: [T, 3, B, -1, 1], "too many": [T, 4, B, 0, 1], "too many, none": [T, 4, B, 0, 0] }), ask("vertexAttribDivisorANGLE", { index: [1000, 1], good: [0, 1] }));
    // At least one attribute has to change with each vertex.
    result = result.concat("all change with the instance", ask("drawArraysInstancedANGLE", { good: [T, 0, 3, 1], mode: [9, 0, 3, 1] }), ask("drawElementsInstancedANGLE", { good: [T, 3, B, 0, 1] }));
    gl.drawArrays(T, 0, 3);
    return result.concat(error(gl));
  },
  "ANGLE_instanced_arrays: a framebuffer that is not complete": function (gl) {
    var ext = gl.getExtension("ANGLE_instanced_arrays"), T = gl.TRIANGLES, B = gl.UNSIGNED_BYTE, result;
    ready(gl);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    framebuffer(gl);
    result = each(gl, "drawElements", { good: [T, 3, B, 0], nothing: [T, 0, B, 0], type: [T, 3, 0, 0], "too many": [T, 4, B, 0], mode: [9, 3, B, 0] });
    [["drawArraysInstancedANGLE", [T, 0, 3, 1], [T, 0, 3, 0], [T, 0, 3, -1], [T, 0, 4, 1]], ["drawElementsInstancedANGLE", [T, 3, B, 0, 1], [T, 3, B, 0, 0], [T, 3, B, 0, -1], [T, 4, B, 0, 1]]].forEach(function (calls) {
      calls.slice(1).forEach(function (list) { ext[calls[0]].apply(ext, list); result.push(calls[0] + " " + list.join() + ": " + error(gl)); });
    });
    return result;
  },
  "EXT_blend_minmax: the smaller and the greater": function (gl) {
    var ext = gl.getExtension("EXT_blend_minmax"), it = ready(gl), at = gl.getUniformLocation(it, "colour");
    gl.uniform4f(at, 0.2, 0.8, 0.4, 0.6);
    gl.enable(gl.BLEND);
    return [ext.MIN_EXT, ext.MAX_EXT].map(function (equation) { gl.blendEquation(equation); return drawn(gl) + " " + (gl.getParameter(gl.BLEND_EQUATION_RGB) === equation); }).concat((gl.blendEquationSeparate(ext.MIN_EXT, ext.MAX_EXT), drawn(gl)));
  },
  "EXT_texture_filter_anisotropic: from 1 to the greatest": function (gl) {
    var ext = gl.getExtension("EXT_texture_filter_anisotropic"), T = gl.TEXTURE_2D, N = ext.TEXTURE_MAX_ANISOTROPY_EXT, most = gl.getParameter(ext.MAX_TEXTURE_MAX_ANISOTROPY_EXT);
    texture(gl);
    var result = [most >= 2, gl.getTexParameter(T, N)].concat(each(gl, "texParameterf", { least: [T, N, 1], most: [T, N, most], less: [T, N, 0.5], more: [T, N, most + 1], none: [T, N, NaN], between: [T, N, 1.5] }));
    return result.concat(gl.getTexParameter(T, N), each(gl, "texParameteri", { two: [T, N, 2], zero: [T, N, 0] }), gl.getTexParameter(T, N));
  },
  "OES_element_index_uint: indices of four bytes": function (gl) {
    gl.getExtension("OES_element_index_uint");
    ready(gl);
    var list = new Float32Array(70003 * 2);
    list.set([-1, -1, 3, -1, -1, 3], 70000 * 2);
    gl.bufferData(gl.ARRAY_BUFFER, list, gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array([70000, 70001, 70002]), gl.STATIC_DRAW);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_INT, 0);
    return [pixel(gl, 4, 4).join(), error(gl)].concat(each(gl, "drawElements", { "too many": [gl.TRIANGLES, 4, gl.UNSIGNED_INT, 0], half: [gl.TRIANGLES, 1, gl.UNSIGNED_INT, 2] }));
  },
  "OES_texture_float: with every format": function (gl) {
    gl.getExtension("OES_texture_float");
    painter(gl);
    var result = [["ALPHA", 1], ["LUMINANCE", 1], ["LUMINANCE_ALPHA", 2], ["RGB", 3], ["RGBA", 4]].map(function (it) { texture(gl, 1, 1, gl[it[0]], gl.FLOAT, new Float32Array([0.2, 0.4, 0.6, 0.8])); sharp(gl); return it[0] + " " + drawn(gl); });
    texture(gl, 1, 1, gl.RGBA, gl.FLOAT, new Float32Array([2, -1, 0.6, 1]));
    sharp(gl);
    result.push(drawn(gl));
    // Texels are only mixed with another extension.
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    result.push(drawn(gl), (gl.generateMipmap(gl.TEXTURE_2D), error(gl)));
    gl.getExtension("OES_texture_float_linear");
    result.push(drawn(gl), (gl.generateMipmap(gl.TEXTURE_2D), error(gl)));
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    texture(gl, 1, 1, gl.RGBA, gl.FLOAT, new Float32Array([0.8, 0.4, 2, 0.5]));
    sharp(gl);
    return result.concat(drawn(gl), each(gl, "texImage2D", { bytes: [gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.FLOAT, new Uint8Array(16)], doubles: [gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float64Array(4)], few: [gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.FLOAT, new Float32Array(3)] }));
  },
  "OES_texture_half_float: with every format": function (gl) {
    var ext = gl.getExtension("OES_texture_half_float");
    painter(gl);
    var result = [["ALPHA", 1], ["LUMINANCE", 1], ["LUMINANCE_ALPHA", 2], ["RGB", 3], ["RGBA", 4]].map(function (it) { texture(gl, 1, 1, gl[it[0]], ext.HALF_FLOAT_OES, new Uint16Array([0x3400, 0x3800, 0x3C00, 0x3A00])); sharp(gl); return it[0] + " " + drawn(gl); });
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    result.push(drawn(gl));
    gl.getExtension("OES_texture_half_float_linear");
    result.push(drawn(gl));
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    // LUMINANCE_ALPHA would crash the page in Chromium 159.
    texture(gl, 1, 1, gl.RGBA, ext.HALF_FLOAT_OES, new Uint16Array([0x3C00, 0x3800, 0x3400, 0x3800]));
    sharp(gl);
    return result.concat(drawn(gl), each(gl, "texImage2D", { bytes: [gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, ext.HALF_FLOAT_OES, new Uint8Array(16)], floats: [gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, ext.HALF_FLOAT_OES, new Float32Array(4)] }));
  },
  "OES_vertex_array_object: keeps what belongs to it": function (gl) {
    var ext = gl.getExtension("OES_vertex_array_object"), own = ext.createVertexArrayOES(), indices = gl.createBuffer();
    var result = [ext.isVertexArrayOES(own), gl.getParameter(ext.VERTEX_ARRAY_BINDING_OES), own instanceof WebGLObject];
    ready(gl);
    gl.vertexAttrib4f(3, 1, 2, 3, 4);
    ext.bindVertexArrayOES(own);
    result.push(ext.isVertexArrayOES(own), gl.getParameter(ext.VERTEX_ARRAY_BINDING_OES) === own, gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_ENABLED), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING), show(gl.getVertexAttrib(3, gl.CURRENT_VERTEX_ATTRIB)));
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    result.push(gl.getParameter(gl.ARRAY_BUFFER_BINDING) !== null);
    ext.bindVertexArrayOES(null);
    result.push(gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING), drawn(gl));
    ext.bindVertexArrayOES(own);
    result.push(gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING) === indices);
    ext.deleteVertexArrayOES(own);
    result.push(gl.getParameter(ext.VERTEX_ARRAY_BINDING_OES), ext.isVertexArrayOES(own), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_ENABLED), error(gl));
    ext.bindVertexArrayOES(own);
    result.push(error(gl));
    ext.deleteVertexArrayOES(own);
    ext.deleteVertexArrayOES(null);
    result.push(error(gl), ext.isVertexArrayOES(null));
    var other = newContext(), far = other.getExtension("OES_vertex_array_object").createVertexArrayOES();
    ext.bindVertexArrayOES(far);
    result.push(error(gl));
    ext.deleteVertexArrayOES(far);
    return result.concat(error(gl), ext.isVertexArrayOES(far), error(gl));
  },
  "OES_vertex_array_object: a buffer that is deleted while another one is bound": function (gl) {
    var ext = gl.getExtension("OES_vertex_array_object"), own = ext.createVertexArrayOES();
    ext.bindVertexArrayOES(own);
    ready(gl);
    var vertices = gl.getParameter(gl.ARRAY_BUFFER_BINDING), indices = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2]), gl.STATIC_DRAW);
    ext.bindVertexArrayOES(null);
    gl.deleteBuffer(vertices);
    gl.deleteBuffer(indices);
    ext.bindVertexArrayOES(own);
    gl.drawElements(gl.TRIANGLES, 3, gl.UNSIGNED_BYTE, 0);
    return [gl.isBuffer(vertices), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING) === vertices, gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING) === indices, pixel(gl, 4, 4).join(), error(gl)];
  },
  "WEBGL_compressed_texture_s3tc: four formats": function (gl) {
    var ext = gl.getExtension("WEBGL_compressed_texture_s3tc"), red = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0];
    painter(gl);
    return [show(gl.getParameter(gl.COMPRESSED_TEXTURE_FORMATS))].concat([["RGB_S3TC_DXT1", red], ["RGBA_S3TC_DXT1", red], ["RGBA_S3TC_DXT3", [0x88, 0x88, 0x88, 0x88, 0x88, 0x88, 0x88, 0x88].concat(red)], ["RGBA_S3TC_DXT5", [51, 51, 0, 0, 0, 0, 0, 0].concat(red)]].map(function (it) {
      texture(gl);
      sharp(gl);
      gl.compressedTexImage2D(gl.TEXTURE_2D, 0, ext["COMPRESSED_" + it[0] + "_EXT"], 4, 4, 0, new Uint8Array(it[1]));
      return it[0] + " " + drawn(gl);
    }));
  },
  "WEBGL_compressed_texture_s3tc: part of an image": function (gl) {
    var ext = gl.getExtension("WEBGL_compressed_texture_s3tc"), F = ext.COMPRESSED_RGB_S3TC_DXT1_EXT, T = gl.TEXTURE_2D;
    // A block of one colour: 5 bits of red, 6 of green and 5 of blue
    var blocks = function (list) { var bytes = []; list.forEach(function (c) { bytes.push(c & 255, c >> 8, c & 255, c >> 8, 0, 0, 0, 0); }); return new Uint8Array(bytes); };
    var RED = 0xF800, GREEN = 0x07E0, BLUE = 0x001F, WHITE = 0xFFFF;
    gl.useProgram(program(gl, null, "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, gl_FragCoord.xy / 8.0); }"));
    triangle(gl, 0);
    texture(gl, 1, 1);
    sharp(gl);
    var see = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); return label + " " + [[1, 1], [5, 1], [1, 5], [5, 5]].map(function (it) { return pixel(gl, it[0], it[1]).slice(0, 3).join(); }).join(" ") + " " + error(gl); };
    gl.compressedTexImage2D(T, 0, F, 8, 8, 0, blocks([RED, RED, RED, RED]));
    var result = [see("all")];
    gl.compressedTexSubImage2D(T, 0, 4, 0, 4, 4, F, blocks([GREEN]));
    result.push(see("right"));
    gl.compressedTexSubImage2D(T, 0, 0, 4, 8, 4, F, blocks([BLUE, WHITE]));
    result.push(see("upper row"));
    gl.compressedTexSubImage2D(T, 0, 8, 8, 0, 0, F, blocks([]));
    gl.compressedTexSubImage2D(T, 0, 0, 0, 0, 4, F, blocks([]));
    result.push(see("nothing"));

    // The smallest levels have less than a block, and then the part is all of it.
    gl.compressedTexImage2D(T, 1, F, 4, 4, 0, blocks([RED]));
    gl.compressedTexImage2D(T, 2, F, 2, 2, 0, blocks([RED]));
    gl.compressedTexImage2D(T, 3, F, 1, 1, 0, blocks([RED]));
    result.push(error(gl));
    [[2, 0, 0, 2, 2], [2, 0, 0, 1, 2], [2, 0, 0, 2, 1], [3, 0, 0, 1, 1], [1, 0, 0, 2, 4], [1, 0, 0, 4, 2]].forEach(function (it) {
      gl.compressedTexSubImage2D(T, it[0], it[1], it[2], it[3], it[4], F, blocks([GREEN]));
      result.push(it.join() + " " + error(gl));
    });
    gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
    gl.useProgram(program(gl, null, "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, gl_FragCoord.xy / 8.0, 10.0); }"));
    return result.concat(see("the smallest"));
  },
  "WEBGL_compressed_texture_s3tc: what is wrong": function (gl) {
    gl.getExtension("WEBGL_compressed_texture_s3tc");
    var T = gl.TEXTURE_2D, X = 0x83F0, Y = 0x83F3, all = new Uint8Array(4096), some = function (count) { return all.subarray(0, count); }, own;
    var result = each(gl, "compressedTexImage2D", { "no texture": [T, 0, X, 4, 4, 0, some(8)] });
    own = texture(gl);
    result = result.concat(each(gl, "compressedTexImage2D", { good: [T, 0, X, 4, 4, 0, some(8)], "not square": [T, 0, X, 12, 8, 0, some(48)], "too few": [T, 0, X, 4, 4, 0, some(7)], "too many": [T, 0, X, 4, 4, 0, some(9)], "half a block": [T, 0, X, 5, 4, 0, some(16)], "two texels": [T, 0, X, 2, 2, 0, some(8)], "two texels on level 1": [T, 1, X, 2, 2, 0, some(8)],
      "one on level 2": [T, 2, X, 1, 1, 0, some(8)], "no power of two on level 1": [T, 1, X, 12, 4, 0, some(24)], "three on level 1": [T, 1, X, 3, 3, 0, some(8)], nothing: [T, 0, X, 0, 0, 0, some(0)], "nothing on level 1": [T, 1, X, 0, 0, 0, some(0)], "no height on level 1": [T, 1, X, 12, 0, 0, some(0)], "no height, but three": [T, 1, X, 3, 0, 0, some(0)], "no width on level 2": [T, 2, X, 0, 1, 0, some(0)], target: [0, 0, X, 4, 4, 0, some(8)], format: [T, 0, gl.RGBA, 4, 4, 0, some(8)], border: [T, 0, X, 4, 4, 1, some(8)], level: [T, -1, X, 4, 4, 0, some(8)],
      width: [T, 0, X, -4, 4, 0, some(8)], "too large": [T, 0, X, 1 << 20, 4, 0, some(8)], "any kind of array": [T, 0, X, 4, 4, 0, new Float32Array(2)], "half a block, too few": [T, 0, X, 5, 4, 0, some(8)] }), each(gl, "compressedTexSubImage2D", { "level without an image": [T, 1, 0, 0, 4, 4, Y, some(16)] }));
    gl.compressedTexImage2D(T, 0, Y, 8, 8, 0, some(64));
    result = result.concat(error(gl), each(gl, "compressedTexSubImage2D", { good: [T, 0, 4, 4, 4, 4, Y, some(16)], "another format": [T, 0, 0, 0, 4, 4, X, some(8)], format: [T, 0, 0, 0, 4, 4, 0, some(8)], x: [T, 0, 2, 4, 4, 4, Y, some(16)], negative: [T, 0, -4, 0, 4, 4, Y, some(16)], width: [T, 0, 0, 0, -4, 4, Y, some(16)], "half a block": [T, 0, 4, 4, 2, 4, Y, some(16)],
      outside: [T, 0, 8, 0, 4, 4, Y, some(16)], "too few": [T, 0, 0, 0, 4, 4, Y, some(15)], "outside, too few": [T, 0, 8, 0, 4, 4, Y, some(15)], "another format, too few": [T, 0, 0, 0, 4, 4, X, some(5)], level: [T, -1, 0, 0, 4, 4, Y, some(16)], target: [0, 0, 0, 0, 4, 4, Y, some(16)], nothing: [T, 0, 0, 0, 0, 0, Y, some(0)] }),
      each(gl, "texSubImage2D", { bytes: [T, 0, 0, 0, 4, 4, gl.RGBA, gl.UNSIGNED_BYTE, all] }), each(gl, "copyTexSubImage2D", { copy: [T, 0, 0, 0, 0, 0, 4, 4] }), each(gl, "generateMipmap", { smaller: [T] }));
    framebuffer(gl, own);
    result.push(status(gl));
    texture(gl, 4, 4);
    return result.concat(each(gl, "compressedTexSubImage2D", { "not compressed": [T, 0, 0, 0, 4, 4, X, some(8)] }), thrown(function () { gl.compressedTexImage2D(T, 0, X, 4, 4, 0, null); }), thrown(function () { gl.compressedTexImage2D(T, 0, X, 4, 4, 0, new ArrayBuffer(8)); }));
  },
  "WEBGL_depth_texture: shaders can read depths": function (gl) {
    var ext = gl.getExtension("WEBGL_depth_texture"), D = gl.DEPTH_COMPONENT, S = gl.DEPTH_STENCIL;
    painter(gl);
    return [[D, gl.UNSIGNED_SHORT, gl.DEPTH_ATTACHMENT], [D, gl.UNSIGNED_INT, gl.DEPTH_ATTACHMENT], [S, ext.UNSIGNED_INT_24_8_WEBGL, gl.DEPTH_STENCIL_ATTACHMENT]].map(function (it) {
      var own = texture(gl, 4, 4, it[0], it[1]), line = [drawn(gl)];
      sharp(gl);
      line.push(drawn(gl));
      framebuffer(gl);
      attach(gl, it[2], own);
      line.push(status(gl));
      gl.clearDepth(0.4);
      gl.clear(gl.DEPTH_BUFFER_BIT);
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      line.push(drawn(gl));
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      return line.concat(drawn(gl)).join(" ");
    });
  },
  "WEBGL_depth_texture: what is wrong": function (gl) {
    gl.getExtension("WEBGL_depth_texture");
    var T = gl.TEXTURE_2D, D = gl.DEPTH_COMPONENT, S = gl.DEPTH_STENCIL, U = gl.UNSIGNED_SHORT, I = gl.UNSIGNED_INT, X = 0x84FA, own;
    cube(gl, 1);
    own = texture(gl);
    var result = each(gl, "texImage2D", { short: [T, 0, D, 4, 4, 0, D, U, null], int: [T, 0, D, 5, 3, 0, D, I, null], both: [T, 0, S, 4, 4, 0, S, X, null], byte: [T, 0, D, 4, 4, 0, D, gl.UNSIGNED_BYTE, null], "depth with stencil type": [T, 0, D, 4, 4, 0, D, X, null], "stencil with int": [T, 0, S, 4, 4, 0, S, I, null], "RGBA with int": [T, 0, gl.RGBA, 4, 4, 0, gl.RGBA, I, null],
      "RGBA with short": [T, 0, gl.RGBA, 4, 4, 0, gl.RGBA, U, null], pixels: [T, 0, D, 4, 4, 0, D, U, new Uint16Array(16)], "pixels for both": [T, 0, S, 4, 4, 0, S, X, new Uint32Array(16)], "level 1": [T, 1, D, 2, 2, 0, D, U, null], side: [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, D, 1, 1, 0, D, U, null],
      "both on level 1": [T, 1, S, 2, 2, 0, S, X, null], "both on a side": [gl.TEXTURE_CUBE_MAP_POSITIVE_X, 0, S, 1, 1, 0, S, X, null] });
    gl.texImage2D(T, 0, D, 4, 4, 0, D, U, null);
    result = result.concat(error(gl), each(gl, "texSubImage2D", { part: [T, 0, 0, 0, 1, 1, D, U, new Uint16Array(1)], "no pixels": [T, 0, 0, 0, 1, 1, D, U, null], "x and no pixels": [T, 0, -1, 0, 1, 1, D, U, null], width: [T, 0, 0, 0, -1, 1, D, U, new Uint16Array(1)] }), each(gl, "copyTexImage2D", { copy: [T, 0, D, 0, 0, 1, 1, 0] }), each(gl, "copyTexSubImage2D", { "copy a part": [T, 0, 0, 0, 0, 0, 1, 1] }),
      each(gl, "generateMipmap", { smaller: [T] }));
    framebuffer(gl);
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, own);
    result.push(status(gl));
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, null);
    gl.texImage2D(T, 0, S, 4, 4, 0, S, X, null);
    attach(gl, gl.DEPTH_ATTACHMENT, own);
    return result.concat(status(gl), error(gl));
  },
  "WEBGL_depth_texture: reading while drawing": function (gl) {
    gl.getExtension("WEBGL_depth_texture");
    painter(gl);
    var own = texture(gl, 8, 8, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT);
    sharp(gl);
    framebuffer(gl);
    attach(gl, gl.DEPTH_ATTACHMENT, own);
    var draw = function (label) { gl.drawArrays(gl.TRIANGLES, 0, 3); return label + " " + error(gl); }, result = [draw("no test")];
    gl.enable(gl.DEPTH_TEST);
    result.push(draw("test"));
    gl.depthMask(false);
    return result.concat(draw("test without writing"));
  },
  // OpenGL ES 3.0 would refuse some of them.
  "OES_texture_float: smaller versions, and halves, too": function (gl) {
    var half = gl.getExtension("OES_texture_half_float"), result = [], T = gl.TEXTURE_2D;
    ["OES_texture_float", "OES_texture_float_linear", "OES_texture_half_float_linear"].forEach(function (name) { gl.getExtension(name); });
    painter(gl);
    var see = function (side) { gl.viewport(0, 0, side, side); gl.clear(gl.COLOR_BUFFER_BIT); gl.drawArrays(gl.TRIANGLES, 0, 3); return error(gl) + " " + pixel(gl, 0, 0).join(); };
    [["floats", gl.FLOAT, Float32Array, [0.25, 0.5, 0.75, 0.5]], ["halves", half.HALF_FLOAT_OES, Uint16Array, [0x3400, 0x3800, 0x3A00, 0x3800]]].forEach(function (kind) {
      ["RGBA", "RGB", "ALPHA", "LUMINANCE", "LUMINANCE_ALPHA"].forEach(function (name) {
        // Every second texel is 0. So the smallest version has half of the numbers.
        var channels = { RGBA: 4, RGB: 3, ALPHA: 1, LUMINANCE: 1, LUMINANCE_ALPHA: 2 }[name], list = new kind[2](16 * channels);
        for (var i = 0; i < list.length; i++) list[i] = Math.floor(i / channels) % 2 ? 0 : kind[3][i % channels];
        texture(gl, 4, 4, gl[name], kind[1], list);
        gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST_MIPMAP_NEAREST);
        gl.texParameteri(T, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
        gl.generateMipmap(T);
        var line = [name + ", " + kind[0] + ": " + error(gl), "one texel " + see(1), "all " + see(4)];
        // The rows of a part have gaps, and the last one comes first.
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 8);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
        var bytes = channels * (kind[1] === gl.FLOAT ? 4 : 2), stride = Math.ceil(bytes / 8) * 8, part = new kind[2]((stride + bytes) / kind[2].BYTES_PER_ELEMENT);
        for (i = 0; i < channels; i++) part[stride / kind[2].BYTES_PER_ELEMENT + i] = kind[3][(i + 1) % 4];
        gl.texSubImage2D(T, 0, 0, 0, 1, 2, gl[name], kind[1], part);
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
        line.push("a part " + see(4));
        // Without texels it is black, and only alpha tells that from nothing.
        gl.texImage2D(T, 0, gl[name], 2, 2, 0, gl[name], kind[1], null);
        gl.texParameteri(T, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
        result.push(line.concat("nothing " + see(2)).join(", "));
      });
    });
    return result;
  },
  "WEBGL_draw_buffers: several colours at once": function (gl) {
    var ext = gl.getExtension("WEBGL_draw_buffers"), C = gl.COLOR_ATTACHMENT0, first = texture(gl, 8, 8), second = texture(gl, 8, 8), result = [];
    var two = program(gl, null, "#extension GL_EXT_draw_buffers : require\nprecision mediump float; void main() { gl_FragData[0] = vec4(1.0, 0.0, 0.0, 1.0); gl_FragData[1] = vec4(0.0, 1.0, 0.0, 1.0); }");
    var one = program(gl, null, "precision mediump float; void main() { gl_FragColor = vec4(0.2); }"), all = program(gl, null, "#extension GL_EXT_draw_buffers : require\nprecision mediump float; void main() { gl_FragColor = vec4(0.4); }");
    var most = program(gl, null, "#extension GL_EXT_draw_buffers : require\nprecision mediump float; void main() { gl_FragColor = vec4(float(gl_MaxDrawBuffers)); }");
    var both = framebuffer(gl, first), single = gl.createFramebuffer();
    gl.framebufferTexture2D(gl.FRAMEBUFFER, C + 1, gl.TEXTURE_2D, second, 0);
    result.push(status(gl), gl.getProgramParameter(two, gl.LINK_STATUS), gl.getProgramParameter(most, gl.LINK_STATUS), gl.getParameter(ext.MAX_DRAW_BUFFERS_WEBGL) >= 4, gl.getParameter(ext.MAX_COLOR_ATTACHMENTS_WEBGL) >= gl.getParameter(ext.MAX_DRAW_BUFFERS_WEBGL));
    triangle(gl, 0);
    var draw = function (label, it, list) {
      gl.bindFramebuffer(gl.FRAMEBUFFER, both);
      ext.drawBuffersWEBGL([C, C + 1]);
      gl.clear(gl.COLOR_BUFFER_BIT);
      ext.drawBuffersWEBGL(list);
      gl.useProgram(it);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      var line = label + " " + error(gl);
      gl.bindFramebuffer(gl.FRAMEBUFFER, single);
      [first, second].forEach(function (colours) { attach(gl, C, colours); line += " " + pixel(gl, 3, 3).join(); });
      result.push(line);
    };
    draw("two", two, [C, C + 1]);
    draw("only the first", two, [C]);
    draw("only the second", two, [gl.NONE, C + 1]);
    draw("none", two, [gl.NONE, gl.NONE]);
    draw("one colour for one", one, [C]);
    draw("one colour for two", one, [C, C + 1]);
    draw("one colour for all", all, [C, C + 1]);
    var nothing = program(gl, null, "#extension GL_EXT_draw_buffers : require\nvoid main() { }"), empty = program(gl, null, "void main() { }");
    draw("no colour for two", nothing, [C, C + 1]);
    draw("no colour for two, without the extension in the shader", empty, [C, C + 1]);
    draw("no colour for the second", nothing, [gl.NONE, C + 1]);
    draw("no colour for none", nothing, [gl.NONE, gl.NONE]);
    gl.colorMask(false, false, false, false);
    draw("masked", one, [C, C + 1]);
    draw("masked, and no colour", nothing, [C, C + 1]);
    gl.colorMask(true, true, true, true);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return result.concat([gl.NONE, gl.BACK].map(function (name) { ext.drawBuffersWEBGL([name]); gl.drawArrays(gl.TRIANGLES, 0, 3); return "no colour for the drawing buffer, " + name + ": " + error(gl); }));
  },
  "WEBGL_draw_buffers: the bits are those of the first colour that is there": function (gl) {
    var ext = gl.getExtension("WEBGL_draw_buffers"), result = [], first = ext.COLOR_ATTACHMENT0_WEBGL, plain = texture(gl, 8, 8, gl.RGB), small = texture(gl, 8, 8, gl.RGBA, gl.UNSIGNED_SHORT_4_4_4_4);
    var ask = function (label) { result.push(label + ": " + ["RED_BITS", "GREEN_BITS", "BLUE_BITS", "ALPHA_BITS", "DEPTH_BITS"].map(function (name) { return gl.getParameter(gl[name]); }).join() + " " + error(gl) + " " + status(gl)); };
    framebuffer(gl);
    attach(gl, first + 1, plain);
    ask("only the second");
    attach(gl, first + 2, small);
    ask("second and third");
    attach(gl, first, small);
    ask("all three");
    attach(gl, first, null);
    attach(gl, first + 1, null);
    ask("only the third");
    return result;
  },
  "WEBGL_draw_buffers: the drawing buffer can be left out": function (gl) {
    var ext = gl.getExtension("WEBGL_draw_buffers"), at = gl.getUniformLocation(ready(gl), "colour"), most = gl.getParameter(ext.MAX_DRAW_BUFFERS_WEBGL), result = [], list = [];
    var draw = function (label, red) { gl.uniform4f(at, red, 0, 0, 1); gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(label + " " + pixel(gl, 3, 3).join() + " " + error(gl)); };
    draw("at first", 0.2);
    ext.drawBuffersWEBGL([gl.NONE]);
    draw("none", 0.4);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push("clear " + pixel(gl, 3, 3).join());
    ext.drawBuffersWEBGL([gl.BACK]);
    draw("again", 0.6);
    ext.drawBuffersWEBGL([gl.NONE]);
    framebuffer(gl, texture(gl, 8, 8));
    draw("a framebuffer has its own", 0.8);

    // As many as there are, and one more.
    for (var i = 0; i < most; i++) list.push(gl.COLOR_ATTACHMENT0 + i);
    ext.drawBuffersWEBGL(list);
    result.push(error(gl), gl.getParameter(ext.DRAW_BUFFER0_WEBGL + most - 1) === list[most - 1], error(gl), gl.getParameter(ext.DRAW_BUFFER0_WEBGL + most), error(gl));
    ext.drawBuffersWEBGL(list.concat(gl.NONE));
    return result.concat(error(gl));
  },
  "WEBGL_draw_buffers: what is wrong": function (gl) {
    var ext = gl.getExtension("WEBGL_draw_buffers"), C = gl.COLOR_ATTACHMENT0, many = [];
    var ask = function (list) { return Object.keys(list).map(function (label) { ext.drawBuffersWEBGL(list[label]); return label + ": " + error(gl); }); };
    while (many.length <= gl.getParameter(ext.MAX_DRAW_BUFFERS_WEBGL)) many.push(0);
    var result = [gl.getParameter(ext.DRAW_BUFFER0_WEBGL)].concat(ask({ none: [gl.NONE] }), gl.getParameter(ext.DRAW_BUFFER0_WEBGL), ask({ back: [gl.BACK], nothing: [], two: [gl.BACK, gl.NONE], attachment: [C], something: [1] }), gl.getParameter(ext.DRAW_BUFFER0_WEBGL));
    framebuffer(gl);
    result = result.concat("framebuffer", gl.getParameter(ext.DRAW_BUFFER0_WEBGL), gl.getParameter(ext.DRAW_BUFFER1_WEBGL), ask({ good: [C, C + 1], none: [gl.NONE, C + 1], back: [gl.BACK], second: [C + 1], twice: [C, C], "too many": many, something: [1] }), gl.getParameter(ext.DRAW_BUFFER0_WEBGL), gl.getParameter(ext.DRAW_BUFFER1_WEBGL));
    return result.concat(thrown(function () { ext.drawBuffersWEBGL(1); }), thrown(function () { ext.drawBuffersWEBGL(); }), thrown(function () { ext.drawBuffersWEBGL(null); }), error(gl));
  },
  "WEBGL_draw_buffers: which framebuffers are complete": function (gl) {
    gl.getExtension("WEBGL_draw_buffers");
    var C = gl.COLOR_ATTACHMENT0, first = texture(gl, 8, 8), second = texture(gl, 8, 8), small = texture(gl, 4, 4), other = texture(gl, 8, 8, gl.RGB), result = [];
    framebuffer(gl, first);
    [["two", second], ["the same twice", first], ["another size", small], ["another format", other]].forEach(function (it) { gl.framebufferTexture2D(gl.FRAMEBUFFER, C + 1, gl.TEXTURE_2D, it[1], 0); result.push(it[0] + " " + status(gl)); });
    gl.framebufferTexture2D(gl.FRAMEBUFFER, C + 1, gl.TEXTURE_2D, second, 0);
    attach(gl, C, null);
    result.push("only the second " + status(gl));
    pixel(gl, 0, 0);
    return result.concat(error(gl));
  },
  "WEBGL_debug_shaders: what the driver gets": function (gl) {
    var ext = gl.getExtension("WEBGL_debug_shaders"), it = gl.createShader(gl.VERTEX_SHADER), result = [ext.getTranslatedShaderSource(it)];
    gl.shaderSource(it, VERTEX);
    result.push(ext.getTranslatedShaderSource(it));
    gl.compileShader(it);
    result.push(ext.getTranslatedShaderSource(it).length > 0, error(gl), ext.getTranslatedShaderSource(newContext().createShader(gl.VERTEX_SHADER)), error(gl));
    return result.concat(thrown(function () { ext.getTranslatedShaderSource(null); }));
  },
  "OES_standard_derivatives: and the others that change shaders": function (gl) {
    var sources = {
      OES_standard_derivatives: "#extension GL_OES_standard_derivatives : enable\nprecision mediump float; varying vec2 at; void main() { gl_FragColor = vec4(fwidth(at.x) * 1.6, dFdx(at.x) * 3.2, dFdy(at.x), 1.0); }",
      EXT_frag_depth: "#extension GL_EXT_frag_depth : enable\nprecision mediump float; varying vec2 at; void main() { gl_FragColor = vec4(1.0); gl_FragDepthEXT = 0.9; }",
      EXT_shader_texture_lod: "#extension GL_EXT_shader_texture_lod : enable\nprecision mediump float; varying vec2 at; uniform sampler2D image; void main() { gl_FragColor = texture2DLodEXT(image, at, 1.0); }"
    };
    var vertex = "attribute vec4 position; varying vec2 at; void main() { gl_Position = position; at = position.xy * 0.5 + 0.5; }", result = [];
    Object.keys(sources).forEach(function (name) {
      var it = program(gl, vertex, sources[name]);
      result.push(name + " " + gl.getProgramParameter(it, gl.LINK_STATUS));
      gl.getExtension(name);
      it = program(gl, vertex, sources[name]);
      gl.useProgram(it);
      triangle(gl, 0);
      texture(gl, 2, 2, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(16));
      gl.texImage2D(gl.TEXTURE_2D, 1, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([51, 102, 153, 204]));
      gl.enable(gl.DEPTH_TEST);
      gl.clearDepth(name === "EXT_frag_depth" ? 0.8 : 1);
      gl.clear(gl.DEPTH_BUFFER_BIT);
      result.push(drawn(gl));
    });
    return result;
  },

  // ---- colours with floating-point numbers ----------------------------------------------------------
  // In WebGL 1, a page gets these along with the textures.
  "EXT_color_buffer_half_float: drawing, clearing and reading": function (gl) {
    var half = isWebGL2 ? gl.HALF_FLOAT : gl.getExtension("OES_texture_half_float").HALF_FLOAT_OES, T = gl.TEXTURE_2D, C = gl.COLOR_ATTACHMENT0, result = [], own = gl.createTexture();
    var ext = gl.getExtension("EXT_color_buffer_half_float");
    gl.bindTexture(T, own);
    gl.texImage2D(T, 0, isWebGL2 ? gl.RGBA16F : gl.RGBA, 4, 4, 0, gl.RGBA, half, null);
    framebuffer(gl, own);
    result.push(status(gl), gl.getParameter(gl.RED_BITS), gl.getParameter(gl.ALPHA_BITS), floats(gl, 1, 1));
    gl.viewport(0, 0, 4, 4);
    plain(gl, 2.5, -1, 0.5, 3);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(error(gl) + " " + floats(gl, 1, 1));
    gl.clearColor(7, -2, 0.25, 9);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 2, 4);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.disable(gl.SCISSOR_TEST);
    result.push(floats(gl, 1, 1), floats(gl, 3, 1));
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(error(gl) + " " + floats(gl, 1, 1));
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    result.push(error(gl));
    gl.readPixels(0, 0, 1, 1, gl.RGB, gl.FLOAT, new Float32Array(4));
    result.push(error(gl), gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_FORMAT) === gl.RGBA, gl.getParameter(gl.IMPLEMENTATION_COLOR_READ_TYPE) === half);
    var halves = new Uint16Array(4);
    gl.readPixels(3, 1, 1, 1, gl.RGBA, half, halves);
    result.push(show(halves), error(gl), gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, C, ext.FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE_EXT || gl.FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE), error(gl));
    gl.blendColor(2, -1, 0.5, 3);
    return result.concat(show(gl.getParameter(gl.BLEND_COLOR)), error(gl));
  },
  "EXT_color_buffer_half_float: renderbuffers": function (gl) {
    var R = gl.RENDERBUFFER, play = function (label) { gl.bindRenderbuffer(R, gl.createRenderbuffer()); gl.renderbufferStorage(R, 0x881A, 4, 4); return label + ": " + error(gl) + " " + gl.getRenderbufferParameter(R, gl.RENDERBUFFER_INTERNAL_FORMAT) + " " + gl.getRenderbufferParameter(R, gl.RENDERBUFFER_GREEN_SIZE); }, result = [play("before")];
    if (!isWebGL2) gl.getExtension("OES_texture_half_float");
    gl.getExtension("EXT_color_buffer_half_float");
    result.push(play("after"));
    framebuffer(gl, gl.getParameter(gl.RENDERBUFFER_BINDING));
    result.push(status(gl));
    gl.clearColor(-3, 4, 0.5, 2);
    gl.clear(gl.COLOR_BUFFER_BIT);
    return result.concat(floats(gl, 0, 0), error(gl));
  },
  "WEBGL_color_buffer_float: what comes along with textures": function (gl) {
    if (isWebGL2) return [String(gl.getExtension("WEBGL_color_buffer_float"))];
    var T = gl.TEXTURE_2D, own = texture(gl), result = [], R = gl.RENDERBUFFER;
    gl.getExtension("OES_texture_float");
    gl.texImage2D(T, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.FLOAT, null);
    framebuffer(gl, own);
    gl.viewport(0, 0, 4, 4);
    result.push(status(gl), gl.getParameter(gl.RED_BITS));
    plain(gl, 2.5, -1, 0.1, 3);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(error(gl) + " " + floats(gl, 1, 1), gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, 0x8211), error(gl));
    gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_STENCIL_ATTACHMENT, R, renderbuffer(gl, gl.DEPTH_STENCIL, 4, 4));
    result.push(gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.DEPTH_STENCIL_ATTACHMENT, 0x8211), error(gl));
    gl.bindRenderbuffer(R, gl.createRenderbuffer());
    gl.renderbufferStorage(R, 0x8814, 4, 4);
    result.push(error(gl), gl.getRenderbufferParameter(R, gl.RENDERBUFFER_INTERNAL_FORMAT));
    ["ALPHA", "LUMINANCE", "LUMINANCE_ALPHA"].forEach(function (name) { var it = texture(gl, 4, 4, gl[name], gl.FLOAT); framebuffer(gl, it); result.push(name + " " + status(gl)); });
    return result;
  },

  // RGB with floating-point numbers is no colour of a framebuffer here, but it is in Chromium.
  "WEBGL_color_buffer_float: which images the colours can become": function (gl) {
    if (isWebGL2) return [];
    var T = gl.TEXTURE_2D, TYPES = { bytes: gl.UNSIGNED_BYTE, halves: gl.getExtension("OES_texture_half_float").HALF_FLOAT_OES, floats: gl.FLOAT };
    gl.getExtension("OES_texture_float");
    var it = program(gl, "attribute vec4 position; void main() { gl_Position = position; }", "precision highp float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.5)) / 4.0; }");
    gl.useProgram(it);
    triangle(gl, 0);
    return [["RGBA", "bytes"], ["RGB", "bytes"], ["RGBA", "halves"], ["RGBA", "floats"]].map(function (source) {
      var own = texture(gl, 4, 4, gl[source[0]], TYPES[source[1]]), from = framebuffer(gl, own);
      gl.clearColor(0.5, 2, -1, 3);
      gl.clear(gl.COLOR_BUFFER_BIT);
      var draw = function () { sharp(gl); gl.bindFramebuffer(gl.FRAMEBUFFER, null); var it = error(gl) + " " + drawn(gl); gl.bindFramebuffer(gl.FRAMEBUFFER, from); return it; };
      return source.join(" ") + ": " + ["RGBA", "RGB", "ALPHA", "LUMINANCE", "LUMINANCE_ALPHA"].map(function (format) {
        gl.bindTexture(T, gl.createTexture());
        gl.copyTexImage2D(T, 0, gl[format], 0, 0, 4, 4, 0);
        return format + " " + draw() + Object.keys(TYPES).map(function (type) {
          texture(gl, 4, 4, gl[format], TYPES[type]);
          gl.copyTexSubImage2D(T, 0, 0, 0, 0, 0, 4, 4);
          return ", " + type + " " + draw();
        }).join("");
      }).join("; ");
    });
  },

  // ---- blocks ---------------------------------------------------------------------------------------
  "compressed formats: none before the page asks, and then a list": function (gl) {
    var list = function () { return Array.prototype.map.call(gl.getParameter(gl.COMPRESSED_TEXTURE_FORMATS), function (it) { return it.toString(16); }).sort().join(" "); }, result = [list()];
    texture(gl);
    Object.keys(BLOCKS).forEach(function (name) {
      var first = BLOCKS[name][0], before, ext;
      // The names are not there either.
      gl.compressedTexImage2D(gl.TEXTURE_2D, 0, { s: 0x83F0, r: 0x8DBB, b: 0x8E8C, a: 0x93B0 }[/rgtc/.test(name) ? "r" : /bptc/.test(name) ? "b" : /astc/.test(name) ? "a" : "s"], 4, 4, 0, blocksOf(first, 4, 4));
      before = error(gl);
      ext = gl.getExtension(name);
      result.push(name + ": " + before + " " + BLOCKS[name].filter(function (it) { return typeof ext[it[0]] !== "number"; }).length);
    });
    return result.concat(list());
  },
  "compressed formats: sizes of images": function (gl) {
    return Object.keys(BLOCKS).map(function (name) {
      var ext = gl.getExtension(name), it = BLOCKS[name][2], X = ext[it[0]];
      return name + ": " + [[0, 0, 0], [0, 1, 1], [0, 2, 2], [0, 3, 3], [0, 4, 4], [0, 5, 4], [0, 5, 5], [0, 6, 6], [0, 8, 12], [0, 10, 8], [1, 0, 0], [1, 1, 1], [1, 2, 2], [1, 3, 3], [1, 2, 4], [1, 4, 4], [1, 5, 5], [1, 6, 6], [2, 1, 1], [2, 3, 3], [2, 5, 5], [3, 1, 1]].map(function (size) {
        gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
        gl.compressedTexImage2D(gl.TEXTURE_2D, size[0], X, size[1], size[2], 0, blocksOf(it, size[1], size[2]));
        return size.join("/") + " " + error(gl);
      }).join(", ");
    });
  },
  "compressed formats: parts of images": function (gl) {
    return Object.keys(BLOCKS).map(function (name) {
      var ext = gl.getExtension(name), it = BLOCKS[name][1], X = ext[it[0]], w = it[1], h = it[2], isWhole = name !== "WEBGL_compressed_texture_astc", W = isWhole ? 12 : 3 * w + 1, H = isWhole ? 12 : 3 * h + 1, T = gl.TEXTURE_2D;
      gl.bindTexture(T, gl.createTexture());
      gl.compressedTexImage2D(T, 0, X, W, H, 0, blocksOf(it, W, H));
      return name + ": " + error(gl) + " " + [[0, 0, w, h], [0, 0, W, H], [1, 0, w, h], [0, 1, w, h], [w, h, w, h], [0, 0, w - 1, h], [0, 0, 1, 1], [2 * w, 2 * h, W - 2 * w, H - 2 * h], [3 * w, 0, 1, h], [0, 0, 0, 0], [1, 1, 0, 0], [0, 0, W + w, h], [w, 0, W - w - 1, h]].map(function (area) {
        gl.compressedTexSubImage2D(T, 0, area[0], area[1], area[2], area[3], X, blocksOf(it, Math.max(area[2], 0), Math.max(area[3], 0)));
        return area.join("/") + " " + error(gl);
      }).join(", ") + ", too much " + (gl.compressedTexSubImage2D(T, 0, 0, 0, w, h, X, new Uint8Array(it[3] + 1)), error(gl)) + ", generateMipmap " + (gl.generateMipmap(T), error(gl)) + ", copyTexSubImage2D " + (gl.copyTexSubImage2D(T, 0, 0, 0, 0, 0, 1, 1), error(gl));
    });
  },
  // Blocks that have one colour everywhere
  "compressed formats: what a shader gets": function (gl) {
    var red = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0], grey = [0x13, 0x9D, 0x13, 0x9D, 0, 0, 0, 0], half = [0xFF, 0x80, 0, 0, 0, 0, 0, 0], astc = [0xFC, 0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    var draws = {
      WEBGL_compressed_texture_s3tc: [["COMPRESSED_RGB_S3TC_DXT1_EXT", grey], ["COMPRESSED_RGBA_S3TC_DXT1_EXT", red], ["COMPRESSED_RGBA_S3TC_DXT3_EXT", [0x77, 0x77, 0x77, 0x77, 0x77, 0x77, 0x77, 0x77].concat(red)], ["COMPRESSED_RGBA_S3TC_DXT5_EXT", half.concat(red)]],
      WEBGL_compressed_texture_s3tc_srgb: [["COMPRESSED_SRGB_S3TC_DXT1_EXT", grey], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT", grey], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT", [0x77, 0x77, 0x77, 0x77, 0x77, 0x77, 0x77, 0x77].concat(grey)], ["COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT", half.concat(grey)]],
      EXT_texture_compression_rgtc: [["COMPRESSED_RED_RGTC1_EXT", [0x80, 0x80, 0, 0, 0, 0, 0, 0]], ["COMPRESSED_SIGNED_RED_RGTC1_EXT", [0x20, 0x20, 0, 0, 0, 0, 0, 0]], ["COMPRESSED_RED_GREEN_RGTC2_EXT", [0x80, 0x80, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0]], ["COMPRESSED_SIGNED_RED_GREEN_RGTC2_EXT", [0x20, 0x20, 0, 0, 0, 0, 0, 0, 0x7F, 0x7F, 0, 0, 0, 0, 0, 0]]],
      // Mode 5 of BC7 has seven bits for each colour and eight for alpha. Mode 3 of BC6H has ten bits.
      EXT_texture_compression_bptc: [["COMPRESSED_RGBA_BPTC_UNORM_EXT", bc7(127, 64, 0, 128)], ["COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT", bc7(127, 64, 0, 128)], ["COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT", bc6(960, 480, 0)]],
      // A block that is one colour, with 16 bits for each number
      WEBGL_compressed_texture_astc: [["COMPRESSED_RGBA_ASTC_4x4_KHR", astc.concat(0xFF, 0xFF, 0x00, 0x80, 0, 0, 0xFF, 0xFF)], ["COMPRESSED_RGBA_ASTC_12x10_KHR", astc.concat(0xFF, 0xFF, 0x00, 0x80, 0, 0, 0xFF, 0xFF)], ["COMPRESSED_SRGB8_ALPHA8_ASTC_5x4_KHR", astc.concat(0xFF, 0xFF, 0x00, 0x80, 0, 0, 0xFF, 0xFF)]]
    };
    function bits(all, at, count, value) { for (var i = 0; i < count; i++) if (value >> i & 1) all[at + i >> 3] |= 1 << (at + i & 7); }
    function bc7(r, g, b, a) { var all = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]; bits(all, 5, 1, 1); [r, r, g, g, b, b].forEach(function (it, i) { bits(all, 8 + 7 * i, 7, it); }); bits(all, 50, 8, a); bits(all, 58, 8, a); return all; }
    function bc6(r, g, b) { var all = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]; bits(all, 0, 5, 3); [r, g, b, r, g, b].forEach(function (it, i) { bits(all, 5 + 10 * i, 10, it); }); return all; }
    painter(gl);
    return Object.keys(draws).map(function (name) {
      var ext = gl.getExtension(name);
      return name + ": " + draws[name].map(function (it) {
        var size = BLOCKS[name].filter(function (one) { return one[0] === it[0]; })[0];
        texture(gl);
        gl.compressedTexImage2D(gl.TEXTURE_2D, 0, ext[it[0]], size[1], size[2], 0, new Uint8Array(it[1]));
        sharp(gl);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        return it[0].replace(/COMPRESSED_|_EXT|_KHR/g, "") + " " + error(gl) + " " + drawn(gl);
      }).join(", ");
    });
  },
  "WEBGL_compressed_texture_astc: getSupportedProfiles": function (gl) {
    var ext = gl.getExtension("WEBGL_compressed_texture_astc"), all = ext.getSupportedProfiles();
    return [Array.isArray(all), all.indexOf("ldr") >= 0, all !== ext.getSupportedProfiles(), error(gl)];
  },

  // ---- many draws -----------------------------------------------------------------------------------
  "WEBGL_multi_draw: everything or nothing": function (gl) {
    var ext = gl.getExtension("WEBGL_multi_draw"), T = gl.TRIANGLES, U = gl.UNSIGNED_BYTE, result = [], corners = [];
    var it = program(gl, "#extension GL_ANGLE_multi_draw : require\nattribute vec2 position; varying float number; void main() { number = float(gl_DrawID); gl_Position = vec4(position, 0, 1); }", "precision mediump float; varying float number; void main() { gl_FragColor = vec4(number / 5.0, 1, 0, 1); }");
    result.push(gl.getProgramParameter(it, gl.LINK_STATUS));
    gl.useProgram(it);
    for (var i = 0; i < 8; i++) corners.push(-1, -1, 3, -1, -1, 3);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(corners), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint8Array([0, 1, 2, 3, 4, 5, 0, 1, 2]), gl.STATIC_DRAW);
    var A = "multiDrawArraysWEBGL", E = "multiDrawElementsWEBGL", AI = "multiDrawArraysInstancedWEBGL", EI = "multiDrawElementsInstancedWEBGL";
    var play = function (label, name) { gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); ext[name].apply(ext, Array.prototype.slice.call(arguments, 2)); result.push(label + ": " + error(gl) + " " + pixel(gl, 1, 1)); };
    play("two", A, T, [0, 3], 0, [3, 3], 0, 2);
    gl.drawArrays(T, 0, 3);
    result.push("one draw alone after that: " + error(gl) + " " + pixel(gl, 1, 1));
    play("four", A, T, new Int32Array([0, 3, 6, 9]), 0, new Int32Array([3, 3, 3, 3]), 0, 4);
    play("offsets", A, T, [9, 0, 3], 1, [9, 9, 3, 3], 2, 2);
    play("no lists", A, T, [], 0, [], 0, 0);
    play("less than none", A, T, [0], 0, [3], 0, -1);
    play("a list too short", A, T, [0], 0, [3, 3], 0, 2);
    play("the other one", A, T, [0, 0], 0, [3], 0, 2);
    play("an offset at the end", A, T, [0], 1, [3], 0, 0);
    play("an offset beyond", A, T, [0], 2, [3], 0, 0);
    play("no such mode", A, 99, [0], 0, [3], 0, 1);
    play("no such mode, and no draws", A, 99, [0], 0, [3], 0, 0);
    play("one is wrong", A, T, [0, 3], 0, [3, -3], 0, 2);
    play("one starts too early", A, T, [0, -3], 0, [3, 3], 0, 2);
    play("nothing to draw", A, T, [0, 3], 0, [0, 0], 0, 2);
    play("the last one is empty", A, T, [0, 3], 0, [3, 0], 0, 2);
    play("two mistakes", A, T, [], 0, [], 0, -1);
    play("indices", E, T, [3, 3], 0, U, [0, 3], 0, 2);
    play("indices beyond the buffer", E, T, [3, 3], 0, U, [0, 30], 0, 2);
    play("indices of a wrong type", E, T, [3], 0, gl.FLOAT, [0], 0, 1);
    play("indices of a wrong type, and no draws", E, T, [3], 0, gl.FLOAT, [0], 0, 0);
    play("indices at an odd place", E, T, [3], 0, gl.UNSIGNED_SHORT, [1], 0, 1);
    play("instances", AI, T, [0, 3], 0, [3, 3], 0, [1, 2], 0, 2);
    play("the last one has no instances", AI, T, [0, 3], 0, [3, 3], 0, [1, 0], 0, 2);
    play("less than no instances", AI, T, [0, 3], 0, [3, 3], 0, [1, -1], 0, 2);
    play("too few numbers of instances", AI, T, [0, 3], 0, [3, 3], 0, [1], 0, 2);
    play("indices and instances", EI, T, [3, 3], 0, U, [0, 3], 0, [1, 1], 0, 2);
    play("indices and no instances", EI, T, [3, 3], 0, U, [0, 3], 0, [0, 0], 0, 2);
    play("less than no indices", EI, T, [-3, 3], 0, U, [0, 3], 0, [1, 1], 0, 2);
    play("less than no indices, once", E, T, [3, -3], 0, U, [0, 3], 0, 2);
    play("no such mode with instances", AI, 99, [0], 0, [3], 0, [1], 0, 1);
    play("no such mode with indices", EI, 99, [3], 0, U, [0], 0, [1], 0, 1);
    play("indices, and one list too short", EI, T, [3, 3], 0, U, [0, 3], 0, [1], 0, 2);
    framebuffer(gl);
    [[A, T, [0], 0, [3], 0, 1], [AI, T, [0], 0, [3], 0, [1], 0, 1], [E, T, [3], 0, U, [0], 0, 1], [EI, T, [3], 0, U, [0], 0, [1], 0, 1]].forEach(function (it) { ext[it[0]].apply(ext, it.slice(1)); result.push(it[0] + " " + error(gl)); });
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.drawArrays(T, 0, 3);
    result.push("another draw: " + error(gl) + " " + pixel(gl, 1, 1));
    gl.useProgram(null);
    play("no program", A, T, [0], 0, [3], 0, 1);
    play("no program, and no draws", A, T, [0], 0, [3], 0, 0);
    return result.concat(thrown(function () { ext[A](T, null, 0, [3], 0, 1); }), thrown(function () { ext[A](T, new Uint32Array(1), 0, [3], 0, 1); }), thrown(function () { ext[A](T, [0], 0, [3], 0); }), gl.getError());
  },
  "WEBGL_multi_draw: no draws at all": function (gl) {
    var ext = gl.getExtension("WEBGL_multi_draw"), T = gl.TRIANGLES, result = [], show = function (label) {
      ext.multiDrawArraysWEBGL(T, [0], 0, [3], 0, 0);
      result.push(label + ": " + error(gl));
      ext.multiDrawElementsWEBGL(T, [3], 0, gl.UNSIGNED_SHORT, [0], 0, 0);
      result.push(label + ", indices: " + error(gl));
    };
    show("no program");
    ready(gl);
    show("everything is there");
    framebuffer(gl);
    show("the framebuffer is not complete");
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.enableVertexAttribArray(3);
    show("an attribute without a buffer");
    return result;
  },
  "WEBGL_multi_draw: gl_DrawID in shaders": function (gl) {
    var V = gl.VERTEX_SHADER, F = gl.FRAGMENT_SHADER, head = "#extension GL_ANGLE_multi_draw : ", use = "void main() { gl_Position = vec4(gl_DrawID); }", good = function (type, source) { return gl.getShaderParameter(shader(gl, type, source), gl.COMPILE_STATUS); };
    var all = function () {
      return [good(V, head + "require\n" + use), good(V, head + "enable\n" + use), good(V, head + "warn\n" + use), good(V, head + "disable\n" + use), good(V, use), good(F, head + "require\nvoid main() { gl_FragColor = vec4(gl_DrawID); }"), good(F, head + "require\nvoid main() { }"), good(V, head + "require\nvoid main() { gl_DrawID = 1; gl_Position = vec4(0); }"), good(V, head + "require\nvoid main() { float a = gl_DrawID; gl_Position = vec4(a); }"),
        good(V, "#ifndef GL_ANGLE_multi_draw\n#error none\n#endif\n#if GL_ANGLE_multi_draw != 1\n#error other\n#endif\nvoid main() { gl_Position = vec4(0); }"), good(V, "#extension GL_WEBGL_multi_draw : require\nvoid main() { gl_Position = vec4(0); }"), !isWebGL2 || good(V, "#version 300 es\n" + head + "require\nvoid main() { gl_Position = vec4(gl_DrawID, gl_VertexID, 0, 1); }"), !isWebGL2 || good(V, "#version 300 es\n" + use)].join();
    }, before = all();
    gl.getExtension("WEBGL_multi_draw");
    return [before, all(), error(gl)];
  }
});
