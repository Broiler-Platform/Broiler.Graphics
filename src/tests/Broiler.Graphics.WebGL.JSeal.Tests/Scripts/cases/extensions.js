// Extensions, and what changes when a page asks for one (M3-12).

var EXTENSION_NAMES = ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_frag_depth", "EXT_shader_texture_lod", "EXT_texture_filter_anisotropic", "OES_element_index_uint", "OES_standard_derivatives", "OES_texture_float", "OES_texture_float_linear",
  "OES_texture_half_float", "OES_texture_half_float_linear", "OES_vertex_array_object", "WEBGL_compressed_texture_s3tc", "WEBGL_debug_shaders", "WEBGL_depth_texture", "WEBGL_draw_buffers", "WEBGL_lose_context"];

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
    gl.colorMask(false, false, false, false);
    draw("masked", one, [C, C + 1]);
    return result;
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
  }
});
