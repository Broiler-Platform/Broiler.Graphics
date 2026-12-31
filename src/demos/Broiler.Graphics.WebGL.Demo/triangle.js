// Draws a triangle with a colour for each corner, two bars and a dotted line. It uses each of the 25
// operations that the layer has so far. Whoever runs it supplies the context as "gl".

var vertexSource = [
  "attribute vec2 position;",
  "attribute vec3 colour;",
  "varying vec3 shade;",
  "void main() {",
  "  shade = colour;",
  "  gl_Position = vec4(position, 0.0, 1.0);",
  "  gl_PointSize = 3.0;",
  "}"
].join("\n");

var fragmentSource = [
  "precision mediump float;",
  "varying vec3 shade;",
  "uniform vec4 tint;",
  "void main() {",
  "  gl_FragColor = vec4(shade, 1.0) * tint;",
  "}"
].join("\n");

function check(what) {
  var error = gl.getError();
  if (error !== gl.NO_ERROR) throw new Error(what + " failed with error " + error);
}

function compile(type, source) {
  var shader = gl.createShader(type);
  gl.shaderSource(shader, source);
  gl.compileShader(shader);
  if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(shader));
  return shader;
}

var program = gl.createProgram();
gl.attachShader(program, compile(gl.VERTEX_SHADER, vertexSource));
gl.attachShader(program, compile(gl.FRAGMENT_SHADER, fragmentSource));
gl.linkProgram(program);
if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
gl.useProgram(program);

// Five numbers for each vertex: x, y, red, green and blue.
var numbers = [
  -0.75, -0.6, 1, 0, 0,
  0.75, -0.6, 0, 1, 0,
  0.1, 0.8, 0, 0, 1
];
function bar(left, bottom, right, top, shade) {
  [[left, bottom], [right, bottom], [left, top], [left, top], [right, bottom], [right, top]].forEach(function (corner) {
    numbers.push(corner[0], corner[1], shade, shade, shade);
  });
}
bar(-1, -1, -0.5, -0.85, 1);
bar(0.9, 0.25, 1, 1, 0.5);
for (var i = 0; i < 12; i++) numbers.push(-0.9 + i * 0.1, 0.9, 1, 1, 0);

var size = Float32Array.BYTES_PER_ELEMENT;
var position = gl.getAttribLocation(program, "position");
var colour = gl.getAttribLocation(program, "colour");
gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(numbers), gl.STATIC_DRAW);
gl.enableVertexAttribArray(position);
gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 5 * size, 0);
gl.enableVertexAttribArray(colour);
gl.vertexAttribPointer(colour, 3, gl.FLOAT, false, 5 * size, 2 * size);

gl.viewport(0, 0, gl.drawingBufferWidth, gl.drawingBufferHeight);
gl.clearColor(0.1, 0.15, 0.25, 1);
gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

var tint = gl.getUniformLocation(program, "tint");
gl.uniform4f(tint, 1, 1, 1, 1);
gl.drawArrays(gl.TRIANGLES, 0, 3);
gl.uniform4f(tint, 1, 0.6, 0.2, 1);
gl.drawArrays(gl.TRIANGLES, 3, 12);
gl.uniform4f(tint, 1, 1, 1, 1);
gl.drawArrays(gl.POINTS, 15, 12);
check("Drawing");

// The first bar lies in the corner in which OpenGL starts to count.
var corner = new Uint8Array(4);
gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, corner);
check("Reading");
if (corner[0] !== 255 || corner[1] !== 153 || corner[2] !== 51) throw new Error("The corner has the wrong colour: " + corner.join());
