using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// The heaviest shaders that a page may have good reasons for, in the usual styles of demos. They march rays
/// through noise, for shadows and reflections too. No limit of the front end may be in their way.
/// </summary>
internal static class HeavyShaders
{
    private const string Noise = """
        precision highp float;
        uniform float time; uniform vec2 resolution;
        float hash(float n) { return fract(sin(n) * 43758.5453); }
        float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
        float noise(vec3 x) {
          vec3 p = floor(x), f = fract(x);
          f = f * f * (3.0 - 2.0 * f);
          float n = p.x + p.y * 57.0 + 113.0 * p.z;
          return mix(mix(mix(hash(n), hash(n + 1.0), f.x), mix(hash(n + 57.0), hash(n + 58.0), f.x), f.y),
                     mix(mix(hash(n + 113.0), hash(n + 114.0), f.x), mix(hash(n + 170.0), hash(n + 171.0), f.x), f.y), f.z);
        }
        float noise(vec2 x) {
          vec2 i = floor(x), f = fract(x);
          f = f * f * (3.0 - 2.0 * f);
          return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
        }

        """;

    /// <summary>Waves on the sea, drawn four times for smooth edges.</summary>
    private const string Sea = Noise + """
        const mat2 turn = mat2(1.6, 1.2, -1.2, 1.6);
        float wave(vec2 uv, float choppy) {
          uv += 2.0 * noise(uv) - 1.0;
          vec2 a = 1.0 - abs(sin(uv)), b = abs(cos(uv));
          a = mix(a, b, a);
          return pow(1.0 - pow(a.x * a.y, 0.65), choppy);
        }
        float height(vec3 p) {
          float freq = 0.16, amp = 0.6, choppy = 4.0, h = 0.0;
          vec2 uv = p.xz * vec2(0.75, 1.0);
          for (int i = 0; i < 3; i++) { h += (wave((uv + time) * freq, choppy) + wave((uv - time) * freq, choppy)) * amp; uv *= turn; freq *= 1.9; amp *= 0.22; choppy = mix(choppy, 1.0, 0.2); }
          return p.y - h;
        }
        float detail(vec3 p) {
          float freq = 0.16, amp = 0.6, choppy = 4.0, h = 0.0;
          vec2 uv = p.xz * vec2(0.75, 1.0);
          for (int i = 0; i < 5; i++) { h += (wave((uv + time) * freq, choppy) + wave((uv - time) * freq, choppy)) * amp; uv *= turn; freq *= 1.9; amp *= 0.22; choppy = mix(choppy, 1.0, 0.2); }
          return p.y - h;
        }
        vec3 normalAt(vec3 p, float e) { float y = detail(p); return normalize(vec3(detail(vec3(p.x + e, p.yz)) - y, e, detail(vec3(p.xy, p.z + e)) - y)); }
        vec3 march(vec3 from, vec3 to) {
          float near = 0.0, far = 1000.0, high = height(from), low = height(from + to * far);
          if (low > 0.0) return from + to * far;
          vec3 p = from;
          for (int i = 0; i < 8; i++) { float middle = mix(near, far, high / (high - low)); p = from + to * middle; float h = height(p); if (h < 0.0) { far = middle; low = h; } else { near = middle; high = h; } }
          return p;
        }
        vec3 pixel(vec2 at) {
          vec3 from = vec3(0.0, 3.5, time * 5.0), to = normalize(vec3(at / resolution * 2.0 - 1.0, -2.0)), p = march(from, to), way = p - from, n = normalAt(p, dot(way, way) * 0.001);
          vec3 color = mix(vec3(0.1, 0.19, 0.22) + pow(n.y * 0.4 + 0.6, 80.0) * vec3(0.8, 0.9, 0.6) * 0.12, vec3(0.6, 0.7, 0.9), pow(clamp(1.0 + dot(n, to), 0.0, 1.0), 3.0) * 0.65);
          return mix(vec3(0.6, 0.7, 0.9), color, pow(smoothstep(0.0, -0.05, to.y), 0.3));
        }
        void main() {
          vec3 c = pixel(gl_FragCoord.xy) + pixel(gl_FragCoord.xy + vec2(0.5, 0.0)) + pixel(gl_FragCoord.xy + vec2(0.0, 0.5)) + pixel(gl_FragCoord.xy + 0.5);
          gl_FragColor = vec4(pow(c / 4.0, vec3(0.75)), 1.0);
        }
        """;

    /// <summary>A few objects on rough ground, with soft shadows, and once more in the reflection.</summary>
    private const string Scene = Noise + """
        float ball(vec3 p, float s) { return length(p) - s; }
        float box(vec3 p, vec3 b, float r) { vec3 d = abs(p) - b; return min(max(d.x, max(d.y, d.z)), 0.0) + length(max(d, 0.0)) - r; }
        float ring(vec3 p, vec2 t) { return length(vec2(length(p.xz) - t.x, p.y)) - t.y; }
        float blend(float a, float b, float k) { float h = clamp(0.5 + 0.5 * (b - a) / k, 0.0, 1.0); return mix(b, a, h) - k * h * (1.0 - h); }
        vec2 closer(vec2 a, vec2 b) { return a.x < b.x ? a : b; }
        vec3 turn(vec3 p, float a) { float c = cos(a), s = sin(a); return vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z); }
        float bump(vec3 p) { float f = 0.0, a = 0.5; for (int i = 0; i < 4; i++) { f += a * noise(p); p *= 2.03; a *= 0.5; } return f; }
        vec2 map(vec3 p) {
          vec2 r = vec2(p.y + 0.1 * bump(p * 2.0), 1.0);
          for (int i = 0; i < 6; i++) { vec3 q = turn(p - vec3(float(i) - 3.0, 0.5, 0.0), time + float(i)); r = closer(r, vec2(box(q, vec3(0.2), 0.05), 2.0 + float(i))); }
          return closer(r, vec2(blend(ball(p - vec3(0.0, 1.5, 0.0), 0.5), ring(p - vec3(0.0, 1.5, 0.0), vec2(0.7, 0.1)), 0.2) + 0.05 * bump(p * 8.0), 10.0));
        }
        vec2 march(vec3 from, vec3 to) { float t = 0.01, m = -1.0; for (int i = 0; i < 80; i++) { vec2 h = map(from + to * t); if (h.x < 0.0005 * t || t > 20.0) break; t += h.x; m = h.y; } return vec2(t, t > 20.0 ? -1.0 : m); }
        float shade(vec3 from, vec3 to) { float r = 1.0, t = 0.02; for (int i = 0; i < 24; i++) { float h = map(from + to * t).x; r = min(r, 8.0 * h / t); t += clamp(h, 0.02, 0.1); if (h < 0.001 || t > 2.5) break; } return clamp(r, 0.0, 1.0); }
        vec3 normalAt(vec3 p) { vec2 e = vec2(0.001, 0.0); return normalize(vec3(map(p + e.xyy).x - map(p - e.xyy).x, map(p + e.yxy).x - map(p - e.yxy).x, map(p + e.yyx).x - map(p - e.yyx).x)); }
        float corner(vec3 p, vec3 n) { float o = 0.0, s = 1.0; for (int i = 0; i < 5; i++) { float h = 0.01 + 0.12 * float(i) / 4.0; o += (h - map(p + n * h).x) * s; s *= 0.95; } return clamp(1.0 - 3.0 * o, 0.0, 1.0); }
        vec3 render(vec3 from, vec3 to, out vec3 p, out vec3 n) {
          vec3 sky = vec3(0.7, 0.9, 1.0) + to.y * 0.8, light = normalize(vec3(-0.4, 0.7, -0.6));
          vec2 r = march(from, to);
          p = from + r.x * to;
          if (r.y < 0.0) return sky;
          n = normalAt(p);
          vec3 color = 0.45 + 0.35 * sin(vec3(0.05, 0.08, 0.1) * (r.y - 1.0)), back = reflect(to, n);
          float direct = clamp(dot(n, light), 0.0, 1.0) * shade(p, light), around = smoothstep(-0.1, 0.1, back.y) * shade(p, back), shine = pow(clamp(dot(back, light), 0.0, 1.0), 16.0);
          color *= 1.3 * direct * vec3(1.0, 0.8, 0.55) + corner(p, n) * (0.4 + 0.5 * around) + 2.0 * shine * direct;
          return mix(color, vec3(0.8, 0.9, 1.0), 1.0 - exp(-0.0002 * r.x * r.x * r.x));
        }
        void main() {
          vec3 from = vec3(4.0 * cos(time), 2.0, 4.0 * sin(time)), to = normalize(vec3(gl_FragCoord.xy / resolution * 2.0 - 1.0, -1.5)), p, n, p2, n2;
          vec3 color = render(from, to, p, n);
          color = mix(color, render(p + n * 0.01, reflect(to, n), p2, n2), 0.3);
          gl_FragColor = vec4(pow(color, vec3(0.4545)), 1.0);
        }
        """;

    public static IReadOnlyList<(string Name, string Source)> All { get; } = [("sea", Sea), ("scene", Scene)];
}
