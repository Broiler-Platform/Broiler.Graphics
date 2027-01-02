// Framebuffers, renderbuffers and reading (M3-7).

Object.assign(cases, {
  "bindFramebuffer: and bindRenderbuffer": function (gl) {
    var frame = gl.createFramebuffer(), it = gl.createRenderbuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, frame);
    gl.bindRenderbuffer(gl.RENDERBUFFER, it);
    var result = [gl.getParameter(gl.FRAMEBUFFER_BINDING) === frame, gl.getParameter(gl.RENDERBUFFER_BINDING) === it, error(gl)];
    return result.concat(each(gl, "bindFramebuffer", { target: [0, frame], "for reading": [0x8CA8, frame], none: [gl.FRAMEBUFFER, null] }), each(gl, "bindRenderbuffer", { target: [0, it], none: [gl.RENDERBUFFER, null] }),
      gl.getParameter(gl.FRAMEBUFFER_BINDING), gl.getParameter(gl.RENDERBUFFER_BINDING));
  },
  "renderbufferStorage: every format": function (gl) {
    var names = ["WIDTH", "HEIGHT", "INTERNAL_FORMAT", "RED_SIZE", "GREEN_SIZE", "BLUE_SIZE", "ALPHA_SIZE", "DEPTH_SIZE", "STENCIL_SIZE"];
    var read = function () { return names.map(function (name) { return gl.getRenderbufferParameter(gl.RENDERBUFFER, gl["RENDERBUFFER_" + name]); }).join(); };
    renderbuffer(gl);
    return [read()].concat(["RGBA4", "RGB565", "RGB5_A1", "DEPTH_COMPONENT16", "STENCIL_INDEX8", "DEPTH_STENCIL"].map(function (format) {
      gl.renderbufferStorage(gl.RENDERBUFFER, gl[format], 5, 6);
      return format + " " + read() + " " + error(gl);
    }));
  },
  "renderbufferStorage: what is wrong": function (gl) {
    var R = gl.RENDERBUFFER, F = gl.RGBA4, large = gl.getParameter(gl.MAX_RENDERBUFFER_SIZE);
    var result = each(gl, "renderbufferStorage", { none: [R, F, 1, 1], "none and target": [0, F, 1, 1], "none and format": [R, 0, 1, 1] }).concat(each(gl, "getRenderbufferParameter", { none: [R, gl.RENDERBUFFER_WIDTH], "none and name": [R, 0], "none and target": [0, 0] }));
    renderbuffer(gl);
    return result.concat(each(gl, "renderbufferStorage", { good: [R, F, 1, 1], target: [0, F, 1, 1], format: [R, 0, 1, 1], RGBA: [R, gl.RGBA, 1, 1], RGBA8: [R, 0x8058, 1, 1], DEPTH24: [R, 0x81A6, 1, 1], width: [R, F, -1, 1], "too large": [R, F, large + 1, 1], "as wide as possible": [R, F, large, 1], "as high as possible": [R, F, 1, large], "format and width": [R, 0, -1, 1], "format and too large": [R, 0, large + 1, 1], nothing: [R, F, 0, 0] }),
      each(gl, "getRenderbufferParameter", { name: [R, 0], target: [0, gl.RENDERBUFFER_WIDTH], samples: [R, 0x8CAB] }));
  },
  "renderbufferStorage: everything is zero, and depths are 1": function (gl) {
    var it = ready(gl);
    framebuffer(gl, renderbuffer(gl, gl.RGBA4));
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, renderbuffer(gl, gl.DEPTH_STENCIL));
    var result = [pixel(gl, 3, 3).join()];
    gl.enable(gl.DEPTH_TEST);
    gl.depthRange(0.99, 0.99);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push("before depth 1", pixel(gl, 3, 3).join());
    gl.disable(gl.DEPTH_TEST);
    gl.enable(gl.STENCIL_TEST);
    gl.stencilFunc(gl.EQUAL, 0, 0xFF);
    gl.uniform4f(gl.getUniformLocation(it, "colour"), 0, 1, 0, 1);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    return result.concat("at stencil 0", pixel(gl, 3, 3).join(), error(gl));
  },
  // What the page has set must not matter when the layer clears new memory.
  "renderbufferStorage: whatever the page has set": function (gl) {
    gl.colorMask(false, false, false, false);
    gl.depthMask(false);
    gl.stencilMask(0);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 1, 1);
    gl.clearColor(1, 1, 1, 1);
    framebuffer(gl, renderbuffer(gl, gl.RGBA4));
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, renderbuffer(gl, gl.DEPTH_STENCIL));
    return [pixel(gl, 0, 0).join(), pixel(gl, 7, 7).join(), show(gl.getParameter(gl.COLOR_WRITEMASK)), gl.getParameter(gl.DEPTH_WRITEMASK), gl.getParameter(gl.STENCIL_WRITEMASK), gl.isEnabled(gl.SCISSOR_TEST), show(gl.getParameter(gl.COLOR_CLEAR_VALUE)), error(gl)];
  },

  // And it must be the same for the driver afterwards.
  "renderbufferStorage: masks and boxes still work": function (gl) {
    var at = gl.getUniformLocation(ready(gl), "colour"), own = texture(gl, 8, 8), result = [];
    var store = function () { renderbuffer(gl, gl.RGBA4); renderbuffer(gl, gl.DEPTH_STENCIL); };
    var draw = function (red, depth) { gl.uniform4f(at, red, 0, 0, 1); gl.depthRange(depth, depth); gl.drawArrays(gl.TRIANGLES, 0, 3); };
    gl.colorMask(false, true, true, true);
    store();
    draw(1, 0);
    result.push("without red " + pixel(gl, 3, 3).join());
    gl.colorMask(true, true, true, true);

    // The first draw does not write its depth, so the second one is not behind it.
    gl.enable(gl.DEPTH_TEST);
    gl.depthMask(false);
    store();
    draw(0.2, 0.3);
    draw(0.4, 0.6);
    result.push("without depth " + pixel(gl, 3, 3).join());
    gl.disable(gl.DEPTH_TEST);

    // The front may write the lower bits only. Without that, 0x33 would be 0xFF.
    gl.enable(gl.STENCIL_TEST);
    gl.stencilMask(0x33);
    store();
    gl.stencilFunc(gl.ALWAYS, 0xFF, 0xFF);
    gl.stencilOp(gl.KEEP, gl.KEEP, gl.REPLACE);
    draw(0.6, 0);
    gl.stencilFunc(gl.EQUAL, 0x33, 0xFF);
    draw(0.8, 0);
    result.push("with some of the stencil " + pixel(gl, 3, 3).join());
    gl.frontFace(gl.CW);
    gl.clear(gl.STENCIL_BUFFER_BIT);
    store();
    gl.stencilFunc(gl.ALWAYS, 0xFF, 0xFF);
    draw(0.2, 0);
    gl.stencilFunc(gl.EQUAL, 0x33, 0xFF);
    draw(1, 0);
    result.push("on the back " + pixel(gl, 3, 3).join());
    gl.disable(gl.STENCIL_TEST);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(0, 0, 2, 2);
    store();
    draw(0, 0);
    return result.concat("in a box " + pixel(gl, 1, 1).join() + " " + pixel(gl, 3, 3).join(), error(gl));
  },
  "deleteRenderbuffer: from every place": function (gl) {
    var frame = framebuffer(gl), read = function () {
      return [gl.COLOR_ATTACHMENT0, gl.DEPTH_ATTACHMENT, gl.STENCIL_ATTACHMENT, gl.DEPTH_STENCIL_ATTACHMENT].map(function (place) { return gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, place, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE); }).join() + " " + status(gl);
    };
    return [["COLOR_ATTACHMENT0", "RGBA4"], ["DEPTH_ATTACHMENT", "DEPTH_COMPONENT16"], ["STENCIL_ATTACHMENT", "STENCIL_INDEX8"], ["DEPTH_STENCIL_ATTACHMENT", "DEPTH_STENCIL"]].map(function (it) {
      var own = renderbuffer(gl, gl[it[1]]), before;
      attach(gl, gl[it[0]], own);
      before = read();
      gl.deleteRenderbuffer(own);
      return it[0] + " " + before + ", then " + read();
    }).concat(gl.getParameter(gl.FRAMEBUFFER_BINDING) === frame, error(gl));
  },

  // ---- attachments -------------------------------------------------------------------------------------------

  "framebufferTexture2D: what is wrong": function (gl) {
    var F = gl.FRAMEBUFFER, C = gl.COLOR_ATTACHMENT0, T = gl.TEXTURE_2D, it = texture(gl, 4, 4), sides = cube(gl, 4), dead = texture(gl), other = newContext().createTexture();
    gl.deleteTexture(dead);
    var list = { good: [F, C, T, it, 0], target: [0, C, T, it, 0], place: [F, 0, T, it, 0], "second colour": [F, C + 1, T, it, 0], "level 1": [F, C, T, it, 1], "of another context": [F, C, T, other, 0], "of another context, place": [F, 0, T, other, 0], deleted: [F, C, T, dead, 0] };
    var result = ["drawing buffer"].concat(each(gl, "framebufferTexture2D", list));
    framebuffer(gl);
    return result.concat("framebuffer", each(gl, "framebufferTexture2D", list), each(gl, "framebufferTexture2D", { "target of the texture": [F, C, 0, it, 0], "side of a flat one": [F, C, gl.TEXTURE_CUBE_MAP_POSITIVE_X, it, 0], "a cube as flat": [F, C, T, sides, 0], "a whole cube": [F, C, gl.TEXTURE_CUBE_MAP, sides, 0], "a side": [F, C, gl.TEXTURE_CUBE_MAP_NEGATIVE_Z, sides, 0],
      "never bound": [F, C, T, gl.createTexture(), 0], none: [F, C, T, null, 0], "none from nowhere": [F, C, 0, null, 0], "level and target of the texture": [F, C, 0, it, 1] }));
  },
  "framebufferRenderbuffer: what is wrong": function (gl) {
    var F = gl.FRAMEBUFFER, C = gl.COLOR_ATTACHMENT0, R = gl.RENDERBUFFER, it = renderbuffer(gl, gl.RGBA4), dead = renderbuffer(gl), other = newContext().createRenderbuffer();
    gl.deleteRenderbuffer(dead);
    var list = { good: [F, C, R, it], target: [0, C, R, it], place: [F, 0, R, it], "target of the renderbuffer": [F, C, 0, it], "of another context": [F, C, R, other], deleted: [F, C, R, dead], none: [F, C, R, null] };
    var result = ["drawing buffer"].concat(each(gl, "framebufferRenderbuffer", list));
    framebuffer(gl);
    return result.concat("framebuffer", each(gl, "framebufferRenderbuffer", list), each(gl, "framebufferRenderbuffer", { "never bound": [F, C, R, gl.createRenderbuffer()], "none from nowhere": [F, C, 0, null] }));
  },
  "checkFramebufferStatus: every combination": function (gl) {
    var result = [status(gl)].concat(each(gl, "checkFramebufferStatus", { target: [0] }));
    framebuffer(gl);
    var C = gl.COLOR_ATTACHMENT0, D = gl.DEPTH_ATTACHMENT, S = gl.STENCIL_ATTACHMENT, X = gl.DEPTH_STENCIL_ATTACHMENT;
    var colour = texture(gl, 8, 8), small = texture(gl, 4, 8), empty = texture(gl), nothing = texture(gl, 0, 0), odd = texture(gl, 5, 3), alpha = texture(gl, 8, 8, gl.ALPHA), grey = texture(gl, 8, 8, gl.LUMINANCE), c4 = renderbuffer(gl, gl.RGBA4), d = renderbuffer(gl, gl.DEPTH_COMPONENT16),
      s = renderbuffer(gl, gl.STENCIL_INDEX8), both = renderbuffer(gl, gl.DEPTH_STENCIL), flatDepth = renderbuffer(gl, gl.DEPTH_COMPONENT16, 4, 8), raw = renderbuffer(gl);
    var combine = function (label, list) {
      [C, D, S, X].forEach(function (place) { attach(gl, place, null); });
      list.forEach(function (it) { attach(gl, it[0], it[1]); });
      var line = label + ": " + status(gl) + " " + error(gl);
      gl.clear(gl.COLOR_BUFFER_BIT);
      line += ", clear " + error(gl);
      pixel(gl, 0, 0);
      result.push(line + ", read " + error(gl));
    };
    combine("nothing", []);
    combine("a texture", [[C, colour]]);
    combine("a renderbuffer", [[C, c4]]);
    combine("a texture without an image", [[C, empty]]);
    combine("a texture without texels", [[C, nothing]]);
    combine("no power of two", [[C, odd]]);
    combine("alpha", [[C, alpha]]);
    combine("luminance", [[C, grey]]);
    combine("a renderbuffer without storage", [[C, raw]]);
    combine("depth as colour", [[C, d]]);
    combine("only depth", [[D, d]]);
    combine("only stencil", [[S, s]]);
    combine("only both", [[X, both]]);
    combine("with depth", [[C, colour], [D, d]]);
    combine("with stencil", [[C, colour], [S, s]]);
    combine("with both", [[C, colour], [X, both]]);
    combine("colour as depth", [[C, colour], [D, c4]]);
    combine("stencil as depth", [[C, colour], [D, s]]);
    combine("both as depth", [[C, colour], [D, both]]);
    combine("both as stencil", [[C, colour], [S, both]]);
    combine("depth as both", [[C, colour], [X, d]]);
    combine("a texture as depth", [[C, colour], [D, colour]]);
    combine("other sizes", [[C, small], [D, d]]);
    combine("another size for depth", [[C, colour], [D, flatDepth]]);
    // Depth and stencil can be there together only in one renderbuffer (6.8).
    combine("depth and stencil", [[C, colour], [D, d], [S, s]]);
    combine("depth and both", [[C, colour], [D, d], [X, both]]);
    combine("stencil and both", [[C, colour], [S, s], [X, both]]);
    combine("the same for depth and stencil", [[C, colour], [D, both], [S, both]]);
    combine("too many and other sizes", [[C, small], [D, d], [S, s]]);
    return result;
  },
  "checkFramebufferStatus: after too many attachments": function (gl) {
    framebuffer(gl, texture(gl, 8, 8));
    var result = [];
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, renderbuffer(gl, gl.DEPTH_STENCIL));
    result.push(status(gl));
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, null);
    result.push(status(gl));
    // The first one has to be there again.
    ready(gl);
    gl.enable(gl.DEPTH_TEST);
    gl.clearDepth(0.5);
    gl.clear(gl.DEPTH_BUFFER_BIT);
    [0.4, 0.6].forEach(function (depth) { gl.clear(gl.COLOR_BUFFER_BIT); gl.depthRange(depth, depth); gl.drawArrays(gl.TRIANGLES, 0, 3); result.push(pixel(gl, 3, 3).join()); });
    return result.concat(error(gl));
  },
  "checkFramebufferStatus: a side of a cube needs the others": function (gl) {
    var result = [], sides = cube(gl, 8, 0);
    framebuffer(gl);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_NEGATIVE_X, sides, 0);
    for (var i = 0; i < 6; i++) { gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_X + i, 0, gl.RGBA, 8, 8, 0, gl.RGBA, gl.UNSIGNED_BYTE, null); result.push(status(gl)); }
    gl.clearColor(0.2, 0.4, 0.6, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    result.push(pixel(gl, 1, 1).join());
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_POSITIVE_X, sides, 0);
    result.push(pixel(gl, 1, 1).join());
    gl.texImage2D(gl.TEXTURE_CUBE_MAP_POSITIVE_Z, 0, gl.RGB, 8, 8, 0, gl.RGB, gl.UNSIGNED_BYTE, null);
    return result.concat(status(gl), error(gl));
  },
  "checkFramebufferStatus: an attachment that changes": function (gl) {
    var colours = texture(gl, 8, 8), depth = renderbuffer(gl, gl.DEPTH_COMPONENT16), result = [];
    framebuffer(gl, colours);
    attach(gl, gl.DEPTH_ATTACHMENT, depth);
    result.push(status(gl));
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    result.push(status(gl));
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT16, 4, 4);
    result.push(status(gl));
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA4, 4, 4);
    result.push(status(gl));
    gl.copyTexImage2D(gl.TEXTURE_2D, 0, gl.ALPHA, 0, 0, 4, 4, 0);
    attach(gl, gl.DEPTH_ATTACHMENT, null);
    result.push(error(gl), status(gl));
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.LUMINANCE, 4, 4, 0, gl.LUMINANCE, gl.UNSIGNED_BYTE, null);
    return result.concat(status(gl), error(gl));
  },
  "getFramebufferAttachmentParameter: every kind of attachment": function (gl) {
    var names = ["OBJECT_TYPE", "OBJECT_NAME", "TEXTURE_LEVEL", "TEXTURE_CUBE_MAP_FACE"], result = [];
    var ask = function (label, place) { result.push(label + ": " + names.map(function (name) { return show(gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, place, gl["FRAMEBUFFER_ATTACHMENT_" + name])) + " " + error(gl); }).join(", ")); };
    ask("drawing buffer", gl.COLOR_ATTACHMENT0);
    ask("drawing buffer, no place", 0);
    ask("drawing buffer, back", gl.BACK);
    framebuffer(gl);
    ask("nothing", gl.COLOR_ATTACHMENT0);
    attach(gl, gl.COLOR_ATTACHMENT0, texture(gl, 1, 1));
    ask("texture", gl.COLOR_ATTACHMENT0);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_NEGATIVE_Y, cube(gl, 1), 0);
    ask("side", gl.COLOR_ATTACHMENT0);
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, renderbuffer(gl, gl.DEPTH_STENCIL));
    ask("renderbuffer", gl.DEPTH_STENCIL_ATTACHMENT);
    ask("depth of both", gl.DEPTH_ATTACHMENT);
    ask("stencil of both", gl.STENCIL_ATTACHMENT);
    ask("no place", 0);
    return result.concat(each(gl, "getFramebufferAttachmentParameter", { target: [0, gl.COLOR_ATTACHMENT0, 0], name: [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, 0], encoding: [gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, 0x8210] }));
  },
  "getParameter: the bits of a framebuffer": function (gl) {
    var names = ["RED_BITS", "GREEN_BITS", "BLUE_BITS", "ALPHA_BITS", "DEPTH_BITS", "STENCIL_BITS", "SAMPLES", "SAMPLE_BUFFERS", "IMPLEMENTATION_COLOR_READ_FORMAT", "IMPLEMENTATION_COLOR_READ_TYPE"], result = [];
    var ask = function (label) { result.push(label + ": " + names.map(function (name) { return gl.getParameter(gl[name]); }).join() + " " + error(gl)); };
    ask("drawing buffer");
    framebuffer(gl);
    ask("nothing");
    [["RGBA", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_BYTE"], ["RGB", "UNSIGNED_SHORT_5_6_5"], ["RGBA", "UNSIGNED_SHORT_4_4_4_4"], ["RGBA", "UNSIGNED_SHORT_5_5_5_1"]].forEach(function (it) { attach(gl, gl.COLOR_ATTACHMENT0, texture(gl, 8, 8, gl[it[0]], gl[it[1]])); ask(it.join(" ")); });
    ["RGBA4", "RGB565", "RGB5_A1"].forEach(function (format) { attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl[format])); ask(format); });
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    ask("with depth");
    attach(gl, gl.DEPTH_ATTACHMENT, null);
    attach(gl, gl.STENCIL_ATTACHMENT, renderbuffer(gl, gl.STENCIL_INDEX8));
    ask("with stencil");
    attach(gl, gl.COLOR_ATTACHMENT0, null);
    ask("only stencil");
    attach(gl, gl.STENCIL_ATTACHMENT, null);
    attach(gl, gl.DEPTH_STENCIL_ATTACHMENT, renderbuffer(gl, gl.DEPTH_STENCIL));
    ask("both");
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.STENCIL_INDEX8, 8, 8);
    ask("stencil in the place of both");
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_STENCIL, 8, 0);
    ask("both, without pixels");
    attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl.RGBA4));
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA4, 0, 4);
    ask("RGBA4, without pixels");
    gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT16, 8, 8);
    ask("depth in the place of colours");
    attach(gl, gl.COLOR_ATTACHMENT0, texture(gl, 0, 0));
    ask("texture without pixels");
    attach(gl, gl.COLOR_ATTACHMENT0, texture(gl));
    ask("texture without an image");
    return result;
  },

  // ---- drawing and reading -------------------------------------------------------------------------------------

  // Drawing without a place for the colours is fine, and reading from it is not (6.28, 6.29).
  "drawArrays: without a place for the colours": function (gl) {
    ready(gl);
    framebuffer(gl);
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    var result = [error(gl)];
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT | gl.STENCIL_BUFFER_BIT);
    result.push(error(gl));
    pixel(gl, 0, 0);
    return result.concat(error(gl));
  },
  "clear: what is wrong": function (gl) {
    var result = each(gl, "clear", { nothing: [0], all: [0x4500], one: [1], "some and one": [0x4001] });
    framebuffer(gl);
    return result.concat("not complete", each(gl, "clear", { nothing: [0], all: [0x4500], one: [1] }));
  },
  "clear: a framebuffer and not the drawing buffer": function (gl) {
    var colours = texture(gl, 8, 8), it = framebuffer(gl, colours);
    gl.clearColor(1, 0, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var result = [pixel(gl, 1, 1).join()];
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    result.push(pixel(gl, 1, 1).join());
    gl.clearColor(0, 1, 0, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.bindFramebuffer(gl.FRAMEBUFFER, it);
    return result.concat(pixel(gl, 1, 1).join(), error(gl));
  },
  "readPixels: a framebuffer as it keeps its pixels": function (gl) {
    var types = { 5121: "bytes", 33635: "565", 32819: "4444", 32820: "5551" }, names = { 6406: "ALPHA", 6407: "RGB", 6408: "RGBA" };
    framebuffer(gl);
    gl.clearColor(0.2, 0.4, 0.6, 1);
    return ["RGB565", "RGBA4", "RGB5_A1"].map(function (format) {
      attach(gl, gl.COLOR_ATTACHMENT0, renderbuffer(gl, gl[format]));
      gl.clear(gl.COLOR_BUFFER_BIT);
      return format + ": " + [[gl.RGBA, gl.UNSIGNED_BYTE], [gl.RGB, gl.UNSIGNED_BYTE], [gl.ALPHA, gl.UNSIGNED_BYTE], [gl.RGB, gl.UNSIGNED_SHORT_5_6_5], [gl.RGBA, gl.UNSIGNED_SHORT_4_4_4_4], [gl.RGBA, gl.UNSIGNED_SHORT_5_5_5_1]].map(function (pair) {
        var list = pair[1] === gl.UNSIGNED_BYTE ? new Uint8Array(4) : new Uint16Array(1);
        gl.readPixels(2, 2, 1, 1, pair[0], pair[1], list);
        var code = error(gl);
        return names[pair[0]] + " " + types[pair[1]] + " " + code + (code === "ok" && pair[1] !== gl.UNSIGNED_BYTE ? " " + list[0] : "");
      }).join(", ");
    });
  },
  "readPixels: rows with gaps, and pixels outside": function (gl) {
    framebuffer(gl, renderbuffer(gl, gl.RGB565, 4, 4));
    gl.clearColor(1, 1, 1, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    var result = [1, 2, 4, 8].map(function (alignment) {
      var list = new Uint16Array(12);
      for (var i = 0; i < 12; i++) list[i] = 7;
      gl.pixelStorei(gl.PACK_ALIGNMENT, alignment);
      gl.readPixels(3, 3, 3, 2, gl.RGB, gl.UNSIGNED_SHORT_5_6_5, list);
      return alignment + " " + Array.prototype.join.call(list) + " " + error(gl);
    });
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.clear(gl.COLOR_BUFFER_BIT);
    // With an alignment of 8, there can be a gap between rows of whole pixels too.
    var bytes = new Uint8Array(32);
    for (var i = 0; i < 32; i++) bytes[i] = 7;
    gl.readPixels(0, 0, 1, 2, gl.RGBA, gl.UNSIGNED_BYTE, bytes);
    result.push(Array.prototype.join.call(bytes), error(gl));
    [12, 11].forEach(function (size) { gl.readPixels(0, 0, 1, 2, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(size)); result.push(size + " " + error(gl)); });
    return result;
  },
  "readPixels: what is wrong with the framebuffer": function (gl) {
    var A = gl.RGBA, B = gl.UNSIGNED_BYTE, d = new Uint8Array(4), list = { good: [0, 0, 1, 1, A, B, d], format: [0, 0, 1, 1, 0, B, d], type: [0, 0, 1, 1, A, 0, d], none: [0, 0, 1, 1, A, B, null], few: [0, 0, 9, 9, A, B, d], width: [0, 0, -1, 1, A, B, d], RGB: [0, 0, 1, 1, gl.RGB, B, d], nothing: [0, 0, 0, 0, A, B, d] };
    framebuffer(gl);
    var result = ["not complete"].concat(each(gl, "readPixels", list));
    attach(gl, gl.DEPTH_ATTACHMENT, renderbuffer(gl, gl.DEPTH_COMPONENT16));
    result = result.concat("no colours", each(gl, "readPixels", list));
    attach(gl, gl.STENCIL_ATTACHMENT, renderbuffer(gl, gl.STENCIL_INDEX8));
    return result.concat("too many", each(gl, "readPixels", list));
  }
});
