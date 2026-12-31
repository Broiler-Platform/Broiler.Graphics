// Which constants an operation takes. Each case is a call with a star in it, and every constant of the interface and
// of the extensions takes the place of the star. This is done twice: the second time, the page has asked for the
// extensions. Before that, no operation may take one of theirs.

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

// Those with constants, methods, or an effect on what other operations take. The others change shaders or filters.
var EXTENSIONS = ["ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_texture_filter_anisotropic", "OES_element_index_uint", "OES_standard_derivatives", "OES_texture_float", "OES_texture_half_float", "OES_vertex_array_object", "WEBGL_compressed_texture_s3tc", "WEBGL_depth_texture", "WEBGL_draw_buffers"];

// Several constants have the same number. The first name stands for all of them.
var constantNames = null;
function findConstants() {
  var gl = newContext(), names = {};
  var add = function (object, list) {
    list.sort().forEach(function (name) {
      // Chromium has RGB8 as well, and the interface definition does not.
      if (typeof object[name] === "number" && /^[A-Z]/.test(name) && name !== "RGB8" && !(object[name] in names)) names[object[name]] = name;
    });
  };
  add(WebGLRenderingContext, Object.getOwnPropertyNames(WebGLRenderingContext));
  EXTENSIONS.forEach(function (name) { var it = gl.getExtension(name); add(it, Object.getOwnPropertyNames(Object.getPrototypeOf(it))); });
  return names;
}

function tryAll(gl, call) {
  var parts = /^(\w+)\((.*)\)$/.exec(call), names = constantNames = constantNames || findConstants(), good = [], bad = {};
  var own = { program: ready(gl), buffer: gl.getParameter(gl.ARRAY_BUFFER_BINDING), bytes: new Uint8Array(16), shorts: new Uint16Array(16), eight: new Uint8Array(8), renderbuffer: renderbuffer(gl, gl.RGBA4), cube: cube(gl, 4), texture: texture(gl), "null": null, "false": false };
  own.shader = gl.getAttachedShaders(own.program)[0];
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, 64, gl.STATIC_DRAW);
  if (/^(framebuffer|getFramebuffer)/.test(call)) framebuffer(gl, own.texture);
  var place = [], args = parts[2].split(", ").map(function (text, i) {
    if (text === "*") place.push(i);
    return text === "*" || text in own ? own[text] : /^[A-Z]/.test(text) ? gl[text] : Number(text);
  });
  Object.keys(names).forEach(function (value) {
    // Chromium does not look at an internal format of 0, but at the next argument.
    if (value === "0" && parts[1] === "texImage2D" && place[0] === 2) return;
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
