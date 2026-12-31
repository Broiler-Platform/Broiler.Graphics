// Cubes with a pattern on them. The pattern is drawn first, into a texture. Then one call draws all cubes.
// Whoever runs it supplies the context as "gl".

function compile(type, source) {
  var shader = gl.createShader(type);
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(shader));
  return shader;
}

function link(vertex, fragment) {
  var program = gl.createProgram();
  gl.attachShader(program, compile(gl.VERTEX_SHADER, vertex));
  gl.attachShader(program, compile(gl.FRAGMENT_SHADER, fragment));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
  return program;
}

function supply(program, name, size, values, perInstance) {
  var index = gl.getAttribLocation(program, name);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(values), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(index);
  gl.vertexAttribPointer(index, size, gl.FLOAT, false, 0, 0);
  instanced.vertexAttribDivisorANGLE(index, perInstance ? 1 : 0);
}

var instanced = gl.getExtension("ANGLE_instanced_arrays");

// ---- the pattern: rings on tiles, 256 x 256 texels -----------------------------------------------------------

var pattern = gl.createTexture();
gl.bindTexture(gl.TEXTURE_2D, pattern);
gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 256, 256, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, pattern, 0);
var tiles = link(
  "attribute vec2 corner; varying vec2 at; void main() { at = corner * 2.0 + 2.0; gl_Position = vec4(corner, 0.0, 1.0); }",
  "precision mediump float; varying vec2 at; void main() {" +
  "  vec2 tile = floor(at); float even = mod(tile.x + tile.y, 2.0);" +
  "  float ring = smoothstep(0.05, 0.08, abs(length(fract(at) - 0.5) - 0.3));" +
  "  gl_FragColor = vec4(mix(vec3(1.0, 0.85, 0.35), mix(vec3(0.95), vec3(0.75), even), ring), 1.0); }");
gl.useProgram(tiles);
supply(tiles, "corner", 2, [-1, -1, 1, -1, -1, 1, 1, 1]);
gl.viewport(0, 0, 256, 256);
gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
gl.bindFramebuffer(gl.FRAMEBUFFER, null);
gl.generateMipmap(gl.TEXTURE_2D);
gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);

// ---- the cubes ------------------------------------------------------------------------------------------------

// Each side has corners of its own, because it has a direction of its own.
var corners = [], normals = [], places = [], indices = [];
[[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]].forEach(function (normal, side) {
  var across = [normal[1], normal[2], normal[0]];
  var up = [normal[1] * across[2] - normal[2] * across[1], normal[2] * across[0] - normal[0] * across[2], normal[0] * across[1] - normal[1] * across[0]];
  [[-1, -1], [1, -1], [-1, 1], [1, 1]].forEach(function (it) {
    for (var i = 0; i < 3; i++) corners.push(normal[i] + across[i] * it[0] + up[i] * it[1]);
    normals.push(normal[0], normal[1], normal[2]);
    places.push((it[0] + 1) / 2, (it[1] + 1) / 2);
  });
  [0, 1, 2, 2, 1, 3].forEach(function (i) { indices.push(side * 4 + i); });
});

// Seven in a ring and one in the middle: position, turn, and colour
var positions = [0, 0, 0], turns = [0.6], colours = [1, 1, 1];
for (var i = 0; i < 7; i++) {
  var angle = i * 2 * Math.PI / 7;
  positions.push(Math.cos(angle) * 5, Math.sin(angle * 2) * 0.8, Math.sin(angle) * 5);
  turns.push(angle * 1.7);
  colours.push(0.6 + 0.4 * Math.cos(angle), 0.6 + 0.4 * Math.cos(angle + 2.1), 0.6 + 0.4 * Math.cos(angle + 4.2));
}

var cubes = link(
  "attribute vec3 corner, normal, position, tint; attribute vec2 place; attribute float turn;" +
  "uniform mat4 camera; varying vec2 at; varying vec3 light;" +
  "void main() {" +
  "  float s = sin(turn), c = cos(turn); mat3 turned = mat3(c, 0.0, -s, 0.0, 1.0, 0.0, s, 0.0, c);" +
  "  gl_Position = camera * vec4(turned * corner + position, 1.0); at = place;" +
  "  light = tint * (0.35 + 0.65 * max(dot(turned * normal, normalize(vec3(0.4, 1.0, 0.7))), 0.0)); }",
  "precision mediump float; uniform sampler2D pattern; varying vec2 at; varying vec3 light;" +
  "void main() { gl_FragColor = vec4(texture2D(pattern, at).rgb * light, 1.0); }");
gl.useProgram(cubes);
supply(cubes, "corner", 3, corners);
supply(cubes, "normal", 3, normals);
supply(cubes, "place", 2, places);
supply(cubes, "position", 3, positions, true);
supply(cubes, "turn", 1, turns, true);
supply(cubes, "tint", 3, colours, true);
gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array(indices), gl.STATIC_DRAW);

// The camera looks down a little: turned around x, moved back, and with perspective.
var width = gl.drawingBufferWidth, height = gl.drawingBufferHeight, zoom = 2.4, tilt = 0.5, back = 15.5, near = 1, far = 40;
var s = Math.sin(tilt), c = Math.cos(tilt), depth = (near + far) / (near - far), shift = 2 * near * far / (near - far);
gl.uniformMatrix4fv(gl.getUniformLocation(cubes, "camera"), false, new Float32Array([
  zoom * height / width, 0, 0, 0,
  0, zoom * c, depth * s, -s,
  0, -zoom * s, depth * c, -c,
  0, 0, -depth * back + shift, back
]));

gl.viewport(0, 0, width, height);
gl.clearColor(0.08, 0.09, 0.14, 1);
gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
gl.enable(gl.DEPTH_TEST);
gl.enable(gl.CULL_FACE);
instanced.drawElementsInstancedANGLE(gl.TRIANGLES, indices.length, gl.UNSIGNED_SHORT, 0, turns.length);
if (gl.getError() !== gl.NO_ERROR) throw new Error("WebGL found a mistake.");
