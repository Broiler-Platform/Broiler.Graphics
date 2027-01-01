// Which constants an operation takes. Each case is a call with a star in it, and every constant of the interface and
// of the extensions takes the place of the star. This is done twice: the second time, the page has asked for the
// extensions. Before that, no operation may take one of theirs.
//
// WebGL 2 has more constants and more operations, and the operations of WebGL 1 take more there.

var EVERY_ARGUMENT = [
  "bindBuffer(*, null)", "bindFramebuffer(*, null)", "bindRenderbuffer(*, renderbuffer)", "bindTexture(*, null)", "blendEquation(*)", "blendEquationSeparate(*, FUNC_ADD)", "blendEquationSeparate(FUNC_ADD, *)",
  "blendFunc(*, ONE)", "blendFunc(ONE, *)", "blendFunc(CONSTANT_COLOR, *)", "blendFunc(*, ONE_MINUS_CONSTANT_ALPHA)", "blendFuncSeparate(*, ONE, ONE, ONE)", "blendFuncSeparate(ONE, *, ONE, ONE)", "blendFuncSeparate(ONE, ONE, *, ONE)", "blendFuncSeparate(ONE, ONE, ONE, *)",
  "bufferData(*, 64, STATIC_DRAW)", "bufferData(ARRAY_BUFFER, 64, *)", "bufferSubData(*, 0, bytes)", "checkFramebufferStatus(*)", "clear(*)", "copyTexImage2D(*, 0, RGBA, 0, 0, 4, 4, 0)", "copyTexImage2D(TEXTURE_2D, 0, *, 0, 0, 4, 4, 0)", "copyTexSubImage2D(*, 0, 0, 0, 0, 0, 4, 4)",
  "compressedTexImage2D(*, 0, 0x83F1, 4, 4, 0, eight)", "compressedTexImage2D(TEXTURE_2D, 0, *, 4, 4, 0, eight)", "compressedTexSubImage2D(TEXTURE_2D, 0, 0, 0, 4, 4, *, eight)", "createShader(*)", "cullFace(*)", "depthFunc(*)", "disable(*)", "drawArrays(*, 0, 3)", "drawElements(*, 3, UNSIGNED_BYTE, 0)", "drawElements(TRIANGLES, 3, *, 0)", "enable(*)",
  "framebufferRenderbuffer(*, COLOR_ATTACHMENT0, RENDERBUFFER, renderbuffer)", "framebufferRenderbuffer(FRAMEBUFFER, *, RENDERBUFFER, renderbuffer)", "framebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT0, *, renderbuffer)", "framebufferTexture2D(*, COLOR_ATTACHMENT0, TEXTURE_2D, texture, 0)", "framebufferTexture2D(FRAMEBUFFER, *, TEXTURE_2D, texture, 0)",
  "framebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, *, texture, 0)", "framebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, *, cube, 0)", "frontFace(*)", "generateMipmap(*)", "getBufferParameter(*, BUFFER_SIZE)", "getBufferParameter(ARRAY_BUFFER, *)", "getFramebufferAttachmentParameter(*, COLOR_ATTACHMENT0, FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE)",
  "getFramebufferAttachmentParameter(FRAMEBUFFER, *, FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE)", "getFramebufferAttachmentParameter(FRAMEBUFFER, COLOR_ATTACHMENT0, *)", "getFramebufferAttachmentParameter(FRAMEBUFFER, DEPTH_ATTACHMENT, *)", "getParameter(*)", "getProgramParameter(program, *)", "getRenderbufferParameter(*, RENDERBUFFER_WIDTH)", "getRenderbufferParameter(RENDERBUFFER, *)",
  "getShaderParameter(shader, *)", "getShaderPrecisionFormat(*, LOW_FLOAT)", "getShaderPrecisionFormat(FRAGMENT_SHADER, *)", "getTexParameter(*, TEXTURE_MAG_FILTER)", "getTexParameter(TEXTURE_2D, *)", "getVertexAttrib(0, *)", "getVertexAttribOffset(0, *)", "hint(*, NICEST)", "hint(GENERATE_MIPMAP_HINT, *)", "isEnabled(*)", "pixelStorei(*, 1)", "pixelStorei(UNPACK_COLORSPACE_CONVERSION_WEBGL, *)",
  "readPixels(0, 0, 1, 1, *, UNSIGNED_BYTE, bytes)", "readPixels(0, 0, 1, 1, RGBA, *, bytes)", "readPixels(0, 0, 1, 1, RGB, *, shorts)", "renderbufferStorage(*, RGBA4, 4, 4)", "renderbufferStorage(RENDERBUFFER, *, 4, 4)", "stencilFunc(*, 0, 0)", "stencilFuncSeparate(*, ALWAYS, 0, 0)", "stencilFuncSeparate(FRONT, *, 0, 0)", "stencilMaskSeparate(*, 0)", "stencilOp(*, KEEP, KEEP)", "stencilOp(KEEP, *, KEEP)", "stencilOp(KEEP, KEEP, *)",
  "stencilOpSeparate(*, KEEP, KEEP, KEEP)", "stencilOpSeparate(BACK, *, KEEP, KEEP)", "stencilOpSeparate(BACK, KEEP, *, KEEP)", "stencilOpSeparate(BACK, KEEP, KEEP, *)", "texImage2D(*, 0, RGBA, 4, 4, 0, RGBA, UNSIGNED_BYTE, null)", "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, RGBA, UNSIGNED_BYTE, null)", "texImage2D(TEXTURE_2D, 0, RGBA, 4, 4, 0, *, UNSIGNED_BYTE, null)",
  "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, *, UNSIGNED_BYTE, null)", "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, *, UNSIGNED_SHORT, null)", "texImage2D(TEXTURE_2D, 0, RGBA, 4, 4, 0, RGBA, *, null)", "texImage2D(TEXTURE_2D, 0, RGB, 4, 4, 0, RGB, *, null)", "texImage2D(TEXTURE_2D, 0, ALPHA, 4, 4, 0, ALPHA, *, null)", "texImage2D(TEXTURE_2D, 0, DEPTH_COMPONENT, 4, 4, 0, DEPTH_COMPONENT, *, null)",
  "texImage2D(TEXTURE_2D, 0, DEPTH_STENCIL, 4, 4, 0, DEPTH_STENCIL, *, null)", "texParameteri(*, TEXTURE_MAG_FILTER, LINEAR)", "texParameteri(TEXTURE_2D, *, 9729)", "texParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, *)", "texParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, *)", "texParameteri(TEXTURE_2D, TEXTURE_WRAP_S, *)", "texParameterf(TEXTURE_CUBE_MAP, TEXTURE_WRAP_T, *)",
  "texSubImage2D(*, 0, 0, 0, 1, 1, RGBA, UNSIGNED_BYTE, bytes)", "texSubImage2D(TEXTURE_2D, 0, 0, 0, 1, 1, *, UNSIGNED_BYTE, bytes)", "texSubImage2D(TEXTURE_2D, 0, 0, 0, 1, 1, RGBA, *, bytes)", "vertexAttribPointer(1, 2, *, false, 0, 0)"
];

if (isWebGL2) EVERY_ARGUMENT = EVERY_ARGUMENT.concat([
  "beginQuery(*, query)", "beginTransformFeedback(*)", "bindBuffer(*, buffer)", "bindBuffer(*, indices)", "bindBufferBase(*, 0, null)", "bindBufferBase(*, 0, buffer)", "bindBufferRange(*, 0, buffer, 0, 4)", "bindTransformFeedback(*, null)", "blitFramebuffer(0, 0, 1, 1, 0, 0, 1, 1, *, NEAREST)",
  "blitFramebuffer(0, 0, 1, 1, 0, 0, 1, 1, 0, *)", "clearBufferfi(*, 0, 0, 0)", "clearBufferfv(*, 0, floats)", "clearBufferiv(*, 0, ints)", "clearBufferuiv(*, 0, uints)", "compressedTexImage3D(*, 0, 0x83F1, 4, 4, 1, 0, eight)", "copyBufferSubData(*, ARRAY_BUFFER, 0, 0, 0)",
  "copyBufferSubData(ARRAY_BUFFER, *, 0, 0, 0)", "copyTexSubImage3D(*, 0, 0, 0, 0, 0, 0, 1, 1)", "drawArraysInstanced(*, 0, 3, 1)", "drawElementsInstanced(*, 3, UNSIGNED_BYTE, 0, 1)", "drawElementsInstanced(TRIANGLES, 3, *, 0, 1)", "drawRangeElements(*, 0, 9, 3, UNSIGNED_BYTE, 0)",
  "drawRangeElements(TRIANGLES, 0, 9, 3, *, 0)", "endQuery(*)", "fenceSync(*, 0)", "fenceSync(SYNC_GPU_COMMANDS_COMPLETE, *)", "framebufferTextureLayer(*, COLOR_ATTACHMENT0, layers, 0, 0)", "framebufferTextureLayer(FRAMEBUFFER, *, layers, 0, 0)", "getActiveUniformBlockParameter(blocks, 0, *)",
  "getActiveUniforms(blocks, zero, *)", "getBufferSubData(*, 0, eight)", "getIndexedParameter(*, 0)", "getInternalformatParameter(*, RGBA8, SAMPLES)", "getInternalformatParameter(RENDERBUFFER, *, SAMPLES)", "getInternalformatParameter(RENDERBUFFER, RGBA8, *)", "getQuery(*, CURRENT_QUERY)", "getQuery(ANY_SAMPLES_PASSED, *)",
  "getQueryParameter(query, *)", "getSamplerParameter(sampler, *)", "getSyncParameter(sync, *)", "readBuffer(*)", "renderbufferStorageMultisample(*, 1, RGBA8, 4, 4)", "renderbufferStorageMultisample(RENDERBUFFER, 1, *, 4, 4)", "samplerParameteri(sampler, *, 9729)", "samplerParameteri(sampler, TEXTURE_MAG_FILTER, *)",
  "samplerParameteri(sampler, TEXTURE_MIN_FILTER, *)", "samplerParameteri(sampler, TEXTURE_WRAP_R, *)", "samplerParameterf(sampler, TEXTURE_COMPARE_FUNC, *)", "samplerParameteri(sampler, TEXTURE_COMPARE_MODE, *)", "texParameteri(TEXTURE_3D, TEXTURE_WRAP_R, *)", "texParameteri(TEXTURE_2D_ARRAY, TEXTURE_COMPARE_FUNC, *)",
  "texParameteri(TEXTURE_2D, TEXTURE_COMPARE_MODE, *)", "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, RED_INTEGER, UNSIGNED_BYTE, null)", "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, DEPTH_COMPONENT, UNSIGNED_INT, null)", "texImage2D(TEXTURE_2D, 0, *, 4, 4, 0, RGB, FLOAT, null)", "texImage2D(TEXTURE_2D, 0, RGBA16F, 4, 4, 0, RGBA, *, null)",
  "texImage2D(TEXTURE_2D, 0, R8UI, 4, 4, 0, *, UNSIGNED_BYTE, null)", "texImage2D(TEXTURE_2D, 0, *, RGBA, UNSIGNED_BYTE, data)", "texImage2D(TEXTURE_2D, 0, *, RGBA, FLOAT, data)", "texImage2D(TEXTURE_2D, 0, *, RGBA_INTEGER, UNSIGNED_BYTE, data)", "texImage2D(TEXTURE_2D, 0, RGBA, *, UNSIGNED_BYTE, data)", "texImage2D(TEXTURE_2D, 0, RGBA, RGBA, *, data)",
  "texImage2D(TEXTURE_2D, 0, R11F_G11F_B10F, RGB, *, data)", "texImage3D(*, 0, RGBA, 4, 4, 4, 0, RGBA, UNSIGNED_BYTE, null)", "texImage3D(TEXTURE_3D, 0, *, 4, 4, 4, 0, RGBA, UNSIGNED_BYTE, null)", "texImage3D(TEXTURE_3D, 0, *, 4, 4, 4, 0, DEPTH_COMPONENT, UNSIGNED_INT, null)", "texImage3D(TEXTURE_2D_ARRAY, 0, *, 4, 4, 4, 0, DEPTH_COMPONENT, UNSIGNED_INT, null)",
  "texStorage2D(*, 1, RGBA8, 4, 4)", "texStorage2D(TEXTURE_2D, 1, *, 4, 4)", "texStorage3D(*, 1, RGBA8, 4, 4, 4)", "texStorage3D(TEXTURE_3D, 1, *, 4, 4, 4)", "texStorage3D(TEXTURE_2D_ARRAY, 1, *, 4, 4, 4)", "texSubImage3D(*, 0, 0, 0, 0, 1, 1, 1, RGBA, UNSIGNED_BYTE, bytes)", "transformFeedbackVaryings(program, names, *)",
  "vertexAttribIPointer(1, 2, *, 0, 0)", "waitSync(sync, *, -1)", "clientWaitSync(sync, *, 0)", "invalidateFramebuffer(*, none)", "invalidateSubFramebuffer(*, none, 0, 0, 1, 1)"
]);

// Those with constants, methods, or an effect on what other operations take. The others change shaders or filters.
var EXTENSIONS = ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_texture_filter_anisotropic", "OES_element_index_uint", "OES_standard_derivatives", "OES_texture_float", "OES_texture_half_float", "OES_vertex_array_object", "WEBGL_compressed_texture_s3tc", "WEBGL_depth_texture", "WEBGL_draw_buffers"];

// Several constants have the same number. The first name stands for all of them.
var constantNames = null;
function findConstants() {
  var gl = newContext(), names = {};
  var add = function (object, list) {
    list.sort().forEach(function (name) {
      // Chromium has RGB8 as well, and the interface definition does not.
      if (typeof object[name] === "number" && object[name] >= 0 && /^[A-Z]/.test(name) && (name !== "RGB8" || isWebGL2) && !(object[name] in names)) names[object[name]] = name;
    });
  };
  add(WebGLRenderingContext, Object.getOwnPropertyNames(WebGLRenderingContext));
  if (isWebGL2) add(WebGL2RenderingContext, Object.getOwnPropertyNames(WebGL2RenderingContext));
  EXTENSIONS.forEach(function (name) { var it = gl.getExtension(name); if (it) add(it, Object.getOwnPropertyNames(Object.getPrototypeOf(it))); });
  return names;
}

// What a call can name besides constants and numbers
function newObjects(gl) {
  var own = { program: ready(gl), buffer: gl.getParameter(gl.ARRAY_BUFFER_BINDING), bytes: new Uint8Array(16), shorts: new Uint16Array(16), eight: new Uint8Array(8), renderbuffer: renderbuffer(gl, gl.RGBA4), cube: cube(gl, 4), texture: texture(gl), "null": null, "false": false };
  own.shader = gl.getAttachedShaders(own.program)[0];
  own.indices = gl.createBuffer();
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, own.indices);
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, 64, gl.STATIC_DRAW);
  if (!isWebGL2) return own;

  Object.assign(own, { floats: [0, 0, 0, 0], ints: [0, 0, 0, 0], uints: [0, 0, 0, 0], zero: [0], none: [], names: ["a"], data: imageData(1, 1, [1, 2, 3, 4]), query: gl.createQuery(), sampler: gl.createSampler(), sync: gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), layers: gl.createTexture() });
  gl.beginQuery(gl.ANY_SAMPLES_PASSED, own.query);
  gl.endQuery(gl.ANY_SAMPLES_PASSED);
  gl.bindTexture(gl.TEXTURE_2D_ARRAY, own.layers);
  gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, 4, 4, 2);
  own.blocks = program(gl, "#version 300 es\nlayout(std140) uniform B { vec4 a; }; void main() { gl_Position = a; }", "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1.0); }");
  return own;
}

function tryAll(gl, call) {
  var parts = /^(\w+)\((.*)\)$/.exec(call), names = constantNames = constantNames || findConstants(), good = [], bad = {}, own = newObjects(gl);
  if (/^(framebuffer|getFramebuffer)/.test(call)) framebuffer(gl, own.texture);
  var place = [], args = parts[2].split(", ").map(function (text, i) {
    if (text === "*") place.push(i);
    return text === "*" || text in own ? own[text] : /^[A-Z]/.test(text) ? gl[text] : Number(text);
  });
  Object.keys(names).forEach(function (value) {
    // Chromium does not look at an internal format of 0, but at the next argument.
    if (value === "0" && /^texImage[23]D$/.test(parts[1]) && place[0] === 2) return;

    // This number is -1 to Chromium if it has to do with textures, and as a type it can end the process.
    if (value === "4294967295" && /^tex/.test(parts[1])) return;

    // These are no targets for this operation (OpenGL ES 3.0, 4.4.2.4), but Chromium takes them if the texture is a cube map.
    if (isWebGL2 && parts[1] === "framebufferTexture2D" && args[3] === own.cube && /^(NONE|TEXTURE_2D_ARRAY|TEXTURE_3D)$/.test(names[value])) return;

    // Each texture takes fixed storage only once.
    if (/^texStorage/.test(call)) ["TEXTURE_2D", "TEXTURE_3D", "TEXTURE_2D_ARRAY", "TEXTURE_CUBE_MAP"].forEach(function (target) { gl.bindTexture(gl[target], gl.createTexture()); });
    place.forEach(function (i) { args[i] = Number(value); });
    gl[parts[1]].apply(gl, args);
    var code = error(gl);
    if (code === "ok") good.push(names[value]);
    else (bad[code] = bad[code] || []).push(names[value]);
  });
  // Nearly everything is refused for the same reason, so only the others are listed.
  var most = Object.keys(bad).sort(function (a, b) { return bad[b].length - bad[a].length || (a < b ? -1 : 1); });
  return [good.join(" ")].concat(most.map(function (code, i) { return i === 0 ? code + " for the others" : code + ": " + bad[code].join(" "); }));
}

EVERY_ARGUMENT.forEach(function (call) {
  cases[call] = function (gl) { return tryAll(gl, call); };
  cases[call + ", with all extensions"] = function (gl) {
    // With floating-point textures, Chromium can also draw into them and read from them (M8-11).
    EXTENSIONS.forEach(function (name) { if (!/^readPixels/.test(call) || !/float/.test(name)) gl.getExtension(name); });
    return tryAll(gl, call);
  };
});
