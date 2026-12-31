// Creating and deleting objects, and what is left of an object that is deleted while something uses it (M3-1).

Object.assign(cases, {
  // ---- every type ----------------------------------------------------------------------------------------

  "createFramebuffer: a new one": function (gl) { return [show(gl.createFramebuffer()), error(gl)]; },
  "createRenderbuffer: a new one": function (gl) { return [show(gl.createRenderbuffer()), error(gl)]; },
  "createTexture: a new one": function (gl) { return [show(gl.createTexture()), error(gl)]; },

  // OpenGL takes a name for an object once it was bound.
  "isBuffer: before and after it is bound": function (gl) {
    var it = gl.createBuffer(), result = [gl.isBuffer(it)];
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    result.push(gl.isBuffer(it));
    gl.deleteBuffer(it);
    return result.concat(gl.isBuffer(it), gl.isBuffer(null), gl.isBuffer(undefined), thrown(function () { gl.isBuffer({}); }), error(gl));
  },
  "isFramebuffer: before and after it is bound": function (gl) {
    var it = gl.createFramebuffer(), result = [gl.isFramebuffer(it)];
    gl.bindFramebuffer(gl.FRAMEBUFFER, it);
    result.push(gl.isFramebuffer(it));
    gl.deleteFramebuffer(it);
    return result.concat(gl.isFramebuffer(it), gl.isFramebuffer(null), error(gl));
  },
  "isRenderbuffer: before and after it is bound": function (gl) {
    var it = gl.createRenderbuffer(), result = [gl.isRenderbuffer(it)];
    gl.bindRenderbuffer(gl.RENDERBUFFER, it);
    result.push(gl.isRenderbuffer(it));
    gl.deleteRenderbuffer(it);
    return result.concat(gl.isRenderbuffer(it), gl.isRenderbuffer(null), error(gl));
  },
  "isTexture: before and after it is bound": function (gl) {
    var it = gl.createTexture(), result = [gl.isTexture(it)];
    gl.bindTexture(gl.TEXTURE_2D, it);
    result.push(gl.isTexture(it));
    gl.deleteTexture(it);
    return result.concat(gl.isTexture(it), gl.isTexture(null), error(gl));
  },
  "isShader: until it is deleted": function (gl) {
    var it = gl.createShader(gl.VERTEX_SHADER), result = [gl.isShader(it)];
    gl.deleteShader(it);
    return result.concat(gl.isShader(it), gl.isShader(null), error(gl));
  },
  "isProgram: until it is deleted": function (gl) {
    var it = gl.createProgram(), result = [gl.isProgram(it)];
    gl.deleteProgram(it);
    return result.concat(gl.isProgram(it), gl.isProgram(null), error(gl));
  },

  "delete: twice, and nothing": function (gl) {
    var result = [];
    ["Buffer", "Framebuffer", "Program", "Renderbuffer", "Texture"].forEach(function (type) {
      var it = gl["create" + type]();
      gl["delete" + type](it);
      gl["delete" + type](it);
      gl["delete" + type](null);
      gl["delete" + type](undefined);
      result.push(type + " " + error(gl) + " " + thrown(function () { gl["delete" + type](1); }));
    });
    var it = gl.createShader(gl.VERTEX_SHADER);
    gl.deleteShader(it);
    gl.deleteShader(it);
    gl.deleteShader(null);
    return result.concat(error(gl));
  },
  "delete: objects of another context": function (gl) {
    var other = newContext(), result = [];
    ["Buffer", "Framebuffer", "Program", "Renderbuffer", "Shader", "Texture"].forEach(function (type) {
      var it = other["create" + type](type === "Shader" ? gl.VERTEX_SHADER : undefined);
      gl["delete" + type](it);
      result.push(type + " " + error(gl) + " " + error(other));
      if (type !== "Shader" && type !== "Program") other["bind" + type](type === "Buffer" ? gl.ARRAY_BUFFER : type === "Texture" ? gl.TEXTURE_2D : gl[type.toUpperCase()], it);
      result.push(gl["is" + type](it), other["is" + type](it), error(gl));
      other["delete" + type](it);
      gl["delete" + type](it);
      result.push(error(gl));
    });
    return result;
  },
  "bind: objects of another context": function (gl) {
    var other = newContext();
    return [].concat(
      each(gl, "bindBuffer", { good: [gl.ARRAY_BUFFER, other.createBuffer()], target: [1, other.createBuffer()] }),
      each(gl, "bindFramebuffer", { good: [gl.FRAMEBUFFER, other.createFramebuffer()], target: [1, other.createFramebuffer()] }),
      each(gl, "bindRenderbuffer", { good: [gl.RENDERBUFFER, other.createRenderbuffer()], target: [1, other.createRenderbuffer()] }),
      each(gl, "bindTexture", { good: [gl.TEXTURE_2D, other.createTexture()], target: [1, other.createTexture()] }));
  },
  "bind: objects that are deleted": function (gl) {
    var result = [];
    [["Buffer", gl.ARRAY_BUFFER], ["Framebuffer", gl.FRAMEBUFFER], ["Renderbuffer", gl.RENDERBUFFER], ["Texture", gl.TEXTURE_2D]].forEach(function (type) {
      var it = gl["create" + type[0]]();
      gl["bind" + type[0]](type[1], it);
      gl["delete" + type[0]](it);
      gl["bind" + type[0]](type[1], it);
      result.push(type[0] + " " + error(gl));
    });
    return result;
  },

  // ---- deleted while in use --------------------------------------------------------------------------------

  "deleteBuffer: one that is bound": function (gl) {
    var it = gl.createBuffer(), indices = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, it);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    gl.deleteBuffer(it);
    gl.deleteBuffer(indices);
    return [gl.getParameter(gl.ARRAY_BUFFER_BINDING), gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING), error(gl)];
  },
  "deleteBuffer: only the one that it was asked for": function (gl) {
    var vertices = gl.createBuffer(), indices = gl.createBuffer(), other = gl.createBuffer();
    var read = function () { return (gl.getParameter(gl.ARRAY_BUFFER_BINDING) === vertices) + " " + (gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING) === indices) + " " + (gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING) === vertices); };
    gl.bindBuffer(gl.ARRAY_BUFFER, vertices);
    gl.vertexAttribPointer(0, 1, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    gl.deleteBuffer(other);
    var result = [read()];
    gl.deleteBuffer(indices);
    result.push(read(), gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING));
    indices = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
    gl.deleteBuffer(vertices);
    return result.concat(read(), gl.getParameter(gl.ARRAY_BUFFER_BINDING), error(gl));
  },
  "deleteBuffer: one that a vertex attribute reads from": function (gl) {
    var it = ready(gl);
    gl.vertexAttribPointer(0, 1, gl.FLOAT, false, 4, 8);
    gl.deleteBuffer(gl.getParameter(gl.ARRAY_BUFFER_BINDING));
    var result = [gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_ENABLED), gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_SIZE),
      gl.getVertexAttrib(0, gl.VERTEX_ATTRIB_ARRAY_STRIDE), gl.getVertexAttribOffset(0, gl.VERTEX_ATTRIB_ARRAY_POINTER), error(gl)];
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(error(gl));
    gl.disableVertexAttribArray(0);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat(error(gl));
  },
  "deleteFramebuffer: one that is bound": function (gl) {
    var it = framebuffer(gl, texture(gl, 8, 8));
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.deleteFramebuffer(it);
    return [gl.getParameter(gl.FRAMEBUFFER_BINDING), gl.isFramebuffer(it), pixel(gl, 1, 1).join(), error(gl)];
  },
  "deleteRenderbuffer: one that is attached to the framebuffer that is bound": function (gl) {
    var it = renderbuffer(gl, gl.RGBA4);
    framebuffer(gl, it);
    var result = [status(gl)];
    gl.deleteRenderbuffer(it);
    result.push(status(gl), gl.getParameter(gl.RENDERBUFFER_BINDING), gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE), error(gl));
    attach(gl, gl.COLOR_ATTACHMENT0, it);
    return result.concat(error(gl));
  },
  "deleteTexture: one that is attached to a framebuffer that is not bound": function (gl) {
    var colours = texture(gl, 8, 8), depth = renderbuffer(gl, gl.DEPTH_COMPONENT16), it = framebuffer(gl, colours);
    attach(gl, gl.DEPTH_ATTACHMENT, depth);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.deleteTexture(colours);
    gl.deleteRenderbuffer(depth);
    gl.bindFramebuffer(gl.FRAMEBUFFER, it);
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    return [status(gl), pixel(gl, 1, 1).join(), gl.isTexture(colours), gl.isRenderbuffer(depth),
      gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME) === colours,
      gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME) === depth, error(gl)];
  },
  "deleteTexture: one that is attached to the framebuffer that is bound": function (gl) {
    gl.getExtension("WEBGL_depth_texture");
    var colours = texture(gl, 8, 8), depth = texture(gl, 8, 8, gl.DEPTH_COMPONENT, gl.UNSIGNED_SHORT), side = cube(gl, 8), result = [];
    framebuffer(gl, colours);
    attach(gl, gl.DEPTH_ATTACHMENT, depth);
    var read = function () { result.push(status(gl) + " " + [gl.COLOR_ATTACHMENT0, gl.DEPTH_ATTACHMENT].map(function (place) { return gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, place, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE); }).join()); };
    read();
    gl.deleteTexture(depth);
    read();
    gl.deleteTexture(colours);
    read();
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_NEGATIVE_Y, side, 0);
    read();
    gl.deleteTexture(side);
    read();
    return result.concat(error(gl));
  },
  "deleteTexture: only the one that it was asked for": function (gl) {
    var list = [texture(gl, 1, 1), texture(gl, 1, 1)], sides = [cube(gl, 1), cube(gl, 1)], result = [];
    [0, 1].forEach(function (i) { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, list[i]); gl.bindTexture(gl.TEXTURE_CUBE_MAP, sides[i]); });
    var read = function () {
      result.push([0, 1].map(function (i) { gl.activeTexture(gl.TEXTURE0 + i); return (gl.getParameter(gl.TEXTURE_BINDING_2D) === list[i]) + " " + (gl.getParameter(gl.TEXTURE_BINDING_CUBE_MAP) === sides[i]); }).join(", "));
    };
    read();
    gl.deleteTexture(list[0]);
    read();
    gl.deleteTexture(sides[1]);
    read();
    return result.concat(error(gl));
  },
  "deleteTexture: one that is bound to several units": function (gl) {
    var it = texture(gl, 1, 1), sides = cube(gl, 1), result = [];
    gl.activeTexture(gl.TEXTURE3);
    gl.bindTexture(gl.TEXTURE_2D, it);
    gl.bindTexture(gl.TEXTURE_CUBE_MAP, sides);
    gl.activeTexture(gl.TEXTURE1);
    gl.deleteTexture(it);
    gl.deleteTexture(sides);
    [gl.TEXTURE0, gl.TEXTURE1, gl.TEXTURE3].forEach(function (unit) {
      gl.activeTexture(unit);
      result.push(gl.getParameter(gl.TEXTURE_BINDING_2D), gl.getParameter(gl.TEXTURE_BINDING_CUBE_MAP));
    });
    return result.concat(error(gl));
  },
  "deleteProgram: one that is in use": function (gl) {
    var it = ready(gl);
    gl.deleteProgram(it);
    var result = [gl.isProgram(it), gl.getProgramParameter(it, gl.DELETE_STATUS), gl.getParameter(gl.CURRENT_PROGRAM) === it];
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(pixel(gl, 4, 4).join(), error(gl));
    gl.linkProgram(it);
    result.push("link " + error(gl), gl.getAttribLocation(it, "position"));
    gl.useProgram(it);
    result.push("use " + error(gl));
    gl.deleteProgram(it);
    result.push("again " + error(gl));
    gl.useProgram(null);
    return result.concat(gl.isProgram(it), gl.getProgramParameter(it, gl.DELETE_STATUS), error(gl), gl.getAttachedShaders(it), error(gl));
  },
  "deleteProgram: what no longer works": function (gl) {
    var it = program(gl), vertex = gl.getAttachedShaders(it)[0];
    var location = gl.getUniformLocation(it, "colour");
    gl.deleteProgram(it);
    return [].concat(each(gl, "useProgram", { it: [it] }), each(gl, "linkProgram", { it: [it] }), each(gl, "validateProgram", { it: [it] }), each(gl, "getProgramInfoLog", { it: [it] }),
      each(gl, "getProgramParameter", { it: [it, gl.LINK_STATUS] }), each(gl, "getAttribLocation", { it: [it, "position"] }), each(gl, "getUniformLocation", { it: [it, "colour"] }),
      each(gl, "getActiveAttrib", { it: [it, 0] }), each(gl, "getActiveUniform", { it: [it, 0] }), each(gl, "bindAttribLocation", { it: [it, 0, "position"] }), each(gl, "attachShader", { it: [it, vertex] }),
      each(gl, "detachShader", { it: [it, vertex] }), each(gl, "getUniform", { it: [it, location] }), each(gl, "deleteProgram", { it: [it] }));
  },
  "deleteShader: one that is attached": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, VERTEX), first = gl.createProgram(), second = gl.createProgram();
    gl.attachShader(first, it);
    gl.deleteShader(it);
    var result = [gl.isShader(it), gl.getShaderParameter(it, gl.DELETE_STATUS), gl.getAttachedShaders(first)[0] === it];
    gl.shaderSource(it, "nonsense");
    gl.compileShader(it);
    gl.deleteShader(it);
    result.push(gl.getShaderSource(it), gl.getShaderInfoLog(it).length > 0, error(gl));
    gl.attachShader(second, it);
    result.push(error(gl));
    gl.detachShader(second, it);
    gl.detachShader(first, it);
    return result.concat(error(gl), gl.isShader(it), gl.getShaderParameter(it, gl.DELETE_STATUS), error(gl));
  },
  "deleteShader: what no longer works": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, VERTEX), some = gl.createProgram();
    gl.deleteShader(it);
    return [].concat(each(gl, "shaderSource", { it: [it, VERTEX] }), each(gl, "compileShader", { it: [it] }), each(gl, "getShaderSource", { it: [it] }), each(gl, "getShaderInfoLog", { it: [it] }),
      each(gl, "getShaderParameter", { it: [it, gl.SHADER_TYPE] }), each(gl, "attachShader", { it: [some, it] }), each(gl, "detachShader", { it: [some, it] }), each(gl, "deleteShader", { it: [it] }));
  },
  "deleteShader: the program that had it is deleted": function (gl) {
    var it = shader(gl, gl.VERTEX_SHADER, VERTEX), some = gl.createProgram();
    gl.attachShader(some, it);
    gl.deleteShader(it);
    gl.deleteProgram(some);
    return [gl.isShader(it), error(gl)];
  }
});
