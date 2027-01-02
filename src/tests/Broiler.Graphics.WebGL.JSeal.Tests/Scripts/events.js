// What happens to a canvas and its context over time. Each scenario is a list of steps. Everything that waits gets done
// between two of them. A step that answers "again" has to wait for the graphics card, and is repeated a little later.
// Whoever runs the steps supplies newCanvas(width, height).

function kindOf(gl) {
  var it = gl.getError();
  return { 0: "ok", 1280: "ENUM", 1281: "VALUE", 1282: "OPERATION", 1285: "MEMORY", 1286: "FRAMEBUFFER", 37442: "LOST" }[it];
}

// A canvas with a context that writes down which events it gets.
function watched(it, name, prevents, options) {
  var canvas = newCanvas(16, 8), gl = canvas.getContext("webgl", options);
  ["webglcontextlost", "webglcontextrestored", "webglcontextcreationerror"].forEach(function (type) {
    canvas.addEventListener(type, function (event) {
      if (prevents) event.preventDefault();
      it.log.push(name + " hears " + event.type + (gl && gl.isContextLost() ? ", and it is lost" : ""));
    });
  });
  return { canvas: canvas, gl: gl, ext: gl.getExtension("WEBGL_lose_context") };
}

function red(gl) {
  gl.clearColor(1, 0, 0, 1);
  gl.clear(gl.COLOR_BUFFER_BIT);
  var pixel = new Uint8Array(4);
  gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);
  return Array.prototype.join.call(pixel);
}

var scenarios = {
  "a page that wants its context back": [
    function (it) {
      it.a = watched(it, "a", true);
      var gl = it.a.gl;
      it.buffer = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, it.buffer);
      it.float = gl.getExtension("OES_texture_float");
      it.a.ext.loseContext();
      it.log.push(gl.isContextLost(), kindOf(gl), kindOf(gl), gl.getContextAttributes() === null, gl.drawingBufferWidth, gl.getSupportedExtensions() === null, gl.getExtension("OES_texture_float") === null, gl.isBuffer(it.buffer));
    },
    function (it) { it.log.push(it.a.gl.isContextLost()); it.a.ext.restoreContext(); it.log.push(it.a.gl.isContextLost(), kindOf(it.a.gl)); },
    function (it) {
      var gl = it.a.gl;
      it.log.push(gl.isContextLost(), kindOf(gl), gl.getContextAttributes() !== null, gl.drawingBufferWidth, gl.getParameter(gl.ARRAY_BUFFER_BINDING) === null, gl.isBuffer(it.buffer), red(gl));
      gl.bindBuffer(gl.ARRAY_BUFFER, it.buffer);
      it.log.push(kindOf(gl), gl.getExtension("WEBGL_lose_context") === it.a.ext, gl.getExtension("OES_texture_float") === it.float, it.a.canvas.getContext("webgl") === gl);
    }
  ],
  "a page that does not want it back": [
    function (it) { it.a = watched(it, "a", false); it.a.ext.loseContext(); it.a.ext.restoreContext(); it.log.push(kindOf(it.a.gl), kindOf(it.a.gl)); },
    function (it) { it.a.ext.restoreContext(); it.log.push(kindOf(it.a.gl), it.a.gl.isContextLost()); },
    function (it) { it.log.push(it.a.gl.isContextLost(), it.a.canvas.getContext("webgl") === it.a.gl); }
  ],
  "restoring from inside the event": [
    function (it) { it.a = watched(it, "a", true); it.a.canvas.addEventListener("webglcontextlost", function () { it.a.ext.restoreContext(); it.log.push("asked " + kindOf(it.a.gl) + " " + kindOf(it.a.gl)); }); it.a.ext.loseContext(); },
    function (it) { it.log.push(it.a.gl.isContextLost(), kindOf(it.a.gl)); },
    function (it) { it.log.push(it.a.gl.isContextLost(), kindOf(it.a.gl)); }
  ],
  "calls at the wrong time": [
    function (it) { it.a = watched(it, "a", true); it.a.ext.restoreContext(); it.log.push(kindOf(it.a.gl)); it.a.ext.loseContext(); it.log.push(kindOf(it.a.gl)); it.a.ext.loseContext(); it.log.push(kindOf(it.a.gl)); },
    function (it) { it.a.ext.restoreContext(); it.a.ext.restoreContext(); it.log.push(kindOf(it.a.gl)); },
    function (it) { it.log.push(it.a.gl.isContextLost()); it.a.ext.restoreContext(); it.log.push(kindOf(it.a.gl)); }
  ],
  "a listener that comes after the loss": [
    function (it) {
      var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl");
      gl.getExtension("WEBGL_lose_context").loseContext();
      canvas.addEventListener("webglcontextlost", function (event) {
        it.log.push("heard", event instanceof WebGLContextEvent, event instanceof Event, Object.prototype.toString.call(event), event.type, event.statusMessage, event.cancelable, event.bubbles, event.defaultPrevented, event.target === canvas);
      });
    },
    function (it) { it.log.push("done"); }
  ],
  "two canvases": [
    function (it) { it.a = watched(it, "a", true); it.b = watched(it, "b", true); it.b.ext.loseContext(); it.a.ext.loseContext(); it.log.push("both"); },
    function (it) { it.a.ext.restoreContext(); it.b.ext.restoreContext(); },
    function (it) { it.log.push(it.a.gl.isContextLost(), it.b.gl.isContextLost()); }
  ],
  "another size while the context is lost": [
    function (it) { it.a = watched(it, "a", true); it.a.ext.loseContext(); it.a.canvas.width = 20; it.a.canvas.height = 30; },
    function (it) { it.a.ext.restoreContext(); },
    function (it) { var gl = it.a.gl; it.log.push(gl.drawingBufferWidth, gl.drawingBufferHeight, Array.prototype.join.call(gl.getParameter(gl.VIEWPORT)), red(gl)); }
  ],
  "another size": [
    function (it) {
      it.a = watched(it, "a", true, { preserveDrawingBuffer: true });
      var gl = it.a.gl, see = function () { var pixel = new Uint8Array(4); gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel); return [gl.drawingBufferWidth, gl.drawingBufferHeight, Array.prototype.join.call(pixel), Array.prototype.join.call(gl.getParameter(gl.VIEWPORT))].join(" "); };
      red(gl); it.log.push(see());
      it.a.canvas.width = 20; it.log.push(see());
      it.a.canvas.height = 0; it.log.push(see());
    },
    function (it) { it.log.push(it.a.gl.isContextLost()); }
  ],
  "one context for a canvas": [
    function (it) {
      var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl", { alpha: false, depth: false });
      gl.mine = 5;
      it.log.push(canvas.getContext("webgl") === gl, canvas.getContext("experimental-webgl") === gl, canvas.getContext("webgl", { alpha: true }).getContextAttributes().alpha, gl.canvas === canvas, canvas.getContext("webgl").mine);
      var other = newCanvas(4, 4);
      it.log.push(other.getContext("WebGL") === null, other.getContext("webgl ") === null, other.getContext("experimental-webgl") instanceof WebGLRenderingContext);
    }
  ],
  "options": [
    function (it) {
      var ask = function (options) { var gl = newCanvas(4, 4).getContext("webgl", options), a = gl.getContextAttributes(); delete a.xrCompatible; gl.getExtension("WEBGL_lose_context").loseContext(); return Object.keys(a).map(function (name) { return a[name] === true ? "+" : a[name] === false ? "-" : a[name]; }).join(" "); };
      // WebXR adds one.
      it.log.push(Object.keys(newCanvas(4, 4).getContext("webgl").getContextAttributes()).filter(function (name) { return name !== "xrCompatible"; }).join());
      it.log.push(ask(), ask(null), ask(5), ask("alpha"), ask({}), ask({ alpha: 0, depth: "", stencil: 1, antialias: null, premultipliedAlpha: undefined, preserveDrawingBuffer: {} }), ask({ powerPreference: "low-power" }), ask(Object.create({ alpha: false })), ask([]), ask(function () {}));
      ["fast", null, 1, Symbol("s")].forEach(function (value) { try { newCanvas(4, 4).getContext("webgl", { powerPreference: value }); it.log.push("nothing"); } catch (error) { it.log.push(error.name); } });

      // They are read from the first to the last. Chromium also reads them for a canvas that has a context. HTML does not.
      var canvas = newCanvas(4, 4), options = {}, read = [];
      ["stencil", "alpha", "powerPreference", "depth", "antialias", "premultipliedAlpha", "preserveDrawingBuffer", "failIfMajorPerformanceCaveat", "desynchronized", "other"].forEach(function (name) { Object.defineProperty(options, name, { get: function () { read.push(name); } }); });
      canvas.getContext("webgl", options);
      it.log.push(read.join());

      // A getter can be faster than the call.
      var second = newCanvas(4, 4), inner, outer = second.getContext("webgl", { get alpha() { inner = second.getContext("webgl", { alpha: false }); return true; } });
      it.log.push(inner === outer, outer.getContextAttributes().alpha);
      try { newCanvas(4, 4).getContext("webgl", { get alpha() { throw new RangeError("mine"); } }); } catch (error) { it.log.push(error.name); }
    }
  ],
  "one version for a canvas": [
    function (it) {
      var first = newCanvas(4, 4), second = newCanvas(4, 4), third = newCanvas(4, 4), gl = first.getContext("webgl2"), old = second.getContext("webgl");
      [first, second, third].forEach(function (canvas, i) { canvas.addEventListener("webglcontextcreationerror", function (event) { it.log.push("canvas " + i + " hears " + event.statusMessage); }); });
      it.log.push(gl instanceof WebGL2RenderingContext, gl instanceof WebGLRenderingContext, first.getContext("webgl2") === gl, first.getContext("webgl"), first.getContext("experimental-webgl"), gl.canvas === first);
      it.log.push(old instanceof WebGL2RenderingContext, second.getContext("webgl2"), second.getContext("webgl") === old);
      it.log.push(third.getContext("WebGL2"), third.getContext("experimental-webgl2"), third.getContext("webgl2", { alpha: false }).getContextAttributes().alpha);
    }
  ],
  // What they say changes only from one task to the next. Promises belong to the same one.
  "queries and fences": [
    function (it) {
      var gl = it.gl = newCanvas(8, 8).getContext("webgl2"), ids = gl.createProgram();
      [["VERTEX_SHADER", "#version 300 es\nuniform float z; out float a; void main() { a = z; gl_Position = vec4(vec2(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0), z, 1.0); }"], ["FRAGMENT_SHADER", "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1); }"]].forEach(function (pair) { var one = gl.createShader(gl[pair[0]]); gl.shaderSource(one, pair[1]); gl.compileShader(one); gl.attachShader(ids, one); });
      gl.transformFeedbackVaryings(ids, ["a"], gl.INTERLEAVED_ATTRIBS);
      gl.linkProgram(ids);
      gl.useProgram(ids);
      gl.enable(gl.DEPTH_TEST);
      gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, gl.createBuffer());
      gl.bufferData(gl.TRANSFORM_FEEDBACK_BUFFER, 64, gl.STATIC_COPY);
      it.draw = function (z) { gl.uniform1f(gl.getUniformLocation(ids, "z"), z); gl.drawArrays(gl.TRIANGLES, 0, 3); };
      it.ask = function (target, action, own) { own = own || gl.createQuery(); gl.beginQuery(gl[target], own); action(); gl.endQuery(gl[target]); return own; };
      it.isDone = function () { return it.list.every(function (one) { return gl.getQueryParameter(one, gl.QUERY_RESULT_AVAILABLE); }); };
      it.say = function (list) { return list.map(function (one) { return gl.getQueryParameter(one, gl.QUERY_RESULT_AVAILABLE) + " " + gl.getQueryParameter(one, gl.QUERY_RESULT); }).join(", "); };
      it.sync = function (one) { return { 37146: "signaled before", 37147: "too early", 37148: "signaled", 37149: "failed" }[gl.clientWaitSync(one, 0, 0)] + " " + (gl.getSyncParameter(one, gl.SYNC_STATUS) === gl.SIGNALED); };
      it.list = [it.ask("ANY_SAMPLES_PASSED", function () { it.draw(0); }), it.ask("ANY_SAMPLES_PASSED_CONSERVATIVE", function () { it.draw(0.5); }), it.ask("ANY_SAMPLES_PASSED", function () {}),
        it.ask("TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN", function () { gl.beginTransformFeedback(gl.TRIANGLES); it.draw(0.9); gl.drawArrays(gl.TRIANGLES, 0, 6); gl.endTransformFeedback(); })];
      it.fence = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
      gl.finish();
      it.log.push(it.say(it.list), it.sync(it.fence), kindOf(gl));
      Promise.resolve().then(function () { it.log.push("promise: " + it.say(it.list), it.sync(it.fence)); });
    },
    function (it) {
      var gl = it.gl;
      if (!it.isDone()) return "again";
      it.log.push(it.say(it.list), it.sync(it.fence), it.sync(it.fence), it.say(it.list));
      // An old answer is gone when its query begins again.
      it.ask("ANY_SAMPLES_PASSED", function () { it.draw(0.9); }, it.list[0]);
      it.log.push(it.say(it.list), kindOf(gl));
    },
    function (it) { if (!it.isDone()) return "again"; it.log.push(it.say(it.list), kindOf(it.gl)); }
  ],
  "a context for WebGL 2 comes back": [
    function (it) {
      var canvas = newCanvas(16, 8), gl = it.gl = canvas.getContext("webgl2");
      canvas.addEventListener("webglcontextlost", function (event) { event.preventDefault(); it.log.push("lost"); });
      canvas.addEventListener("webglcontextrestored", function (event) { it.log.push("restored"); });
      it.ext = gl.getExtension("WEBGL_lose_context");
      it.own = [gl.createVertexArray(), gl.createSampler(), gl.createQuery(), gl.createTransformFeedback(), gl.createBuffer()];
      gl.bindVertexArray(it.own[0]);
      gl.bindSampler(3, it.own[1]);
      gl.beginQuery(gl.ANY_SAMPLES_PASSED, it.own[2]);
      gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, it.own[3]);
      gl.bindBufferBase(gl.UNIFORM_BUFFER, 2, it.own[4]);
      gl.enable(gl.RASTERIZER_DISCARD);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS, 5);
      it.fence = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
      it.log.push(kindOf(gl));
      it.ext.loseContext();
      it.log.push(kindOf(gl), gl.getParameter(gl.VERTEX_ARRAY_BINDING), gl.isSampler(it.own[1]));
    },
    function (it) { it.ext.restoreContext(); },
    function (it) {
      var gl = it.gl;
      it.log.push(kindOf(gl), gl.getParameter(gl.VERTEX_ARRAY_BINDING), gl.getQuery(gl.ANY_SAMPLES_PASSED, gl.CURRENT_QUERY), gl.getParameter(gl.TRANSFORM_FEEDBACK_BINDING), gl.getIndexedParameter(gl.UNIFORM_BUFFER_BINDING, 2), gl.isEnabled(gl.RASTERIZER_DISCARD), gl.getParameter(gl.UNPACK_SKIP_ROWS), red(gl), kindOf(gl));
      it.log.push(gl.isVertexArray(it.own[0]), gl.isSampler(it.own[1]), gl.isQuery(it.own[2]), gl.isTransformFeedback(it.own[3]), gl.isSync(it.fence), kindOf(gl));
      gl.bindVertexArray(it.own[0]); it.log.push(kindOf(gl));
      gl.bindSampler(0, it.own[1]); it.log.push(kindOf(gl));
      gl.beginQuery(gl.ANY_SAMPLES_PASSED, it.own[2]); it.log.push(kindOf(gl));
      gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, it.own[3]); it.log.push(kindOf(gl));
      it.log.push(gl.getSyncParameter(it.fence, gl.SYNC_STATUS), kindOf(gl));
    }
  ],
  "events that a page makes itself": [
    function (it) {
      var make = function (action) { try { var event = action(); return [event.type, JSON.stringify(event.statusMessage), event.cancelable, event.bubbles, event instanceof WebGLContextEvent, event instanceof Event].join(" "); } catch (error) { return error.name; } };
      it.log.push(make(function () { return new WebGLContextEvent("x"); }), make(function () { return new WebGLContextEvent("x", { statusMessage: "why", cancelable: true }); }), make(function () { return new WebGLContextEvent("x", { statusMessage: null, bubbles: 1 }); }),
        make(function () { return new WebGLContextEvent("x", undefined); }), make(function () { return new WebGLContextEvent("x", null); }), make(function () { return new WebGLContextEvent("x", 5); }), make(function () { return new WebGLContextEvent(); }), make(function () { return WebGLContextEvent("x"); }),
        make(function () { return new WebGLContextEvent(5, { statusMessage: 6 }); }), make(function () { return new (class Mine extends WebGLContextEvent {})("mine"); }), make(function () { return new WebGLContextEvent("x", { statusMessage: Symbol() }); }));
      var order = [];
      new WebGLContextEvent({ toString: function () { order.push("type"); return "x"; } }, { get statusMessage() { order.push("statusMessage"); }, get cancelable() { order.push("cancelable"); }, get bubbles() { order.push("bubbles"); } });
      it.log.push(order.join());
      try { Object.getOwnPropertyDescriptor(WebGLContextEvent.prototype, "statusMessage").get.call(new Event("x")); } catch (error) { it.log.push(error.name); }
    }
  ]
};

function scenarioNames() { return Object.keys(scenarios).map(function (name) { return name + "\t" + scenarios[name].length; }).join("\n"); }

var running = null;
function runStep(name, index) {
  if (index === 0) running = { log: [] };
  try { if (scenarios[name][index](running) === "again") return "again"; } catch (error) { running.log.push("the step itself threw " + error); }
  running.log.push("|");
  return running.log.map(String).join(" ");
}
