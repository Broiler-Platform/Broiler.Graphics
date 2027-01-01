#version 300 es
// This has to draw yellow. With LLVM 20.1.2 it draws green, because 2 * a != 0 is false for 99.
precision highp float;
precision highp int;
out vec4 color;

void main() {
  int a = 5;

  // The number of rounds depends on the pixel. If it were the same for all of them, the result would be right.
  for (int i = int(gl_FragCoord.x) + 2; i > 0; i--) a = 99;
  color = vec4(2 * a != 0 ? 1.0 : 0.0, 1.0, 0.0, 1.0);
}
