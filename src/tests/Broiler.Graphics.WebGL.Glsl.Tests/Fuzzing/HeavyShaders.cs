using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// The heaviest shaders that a page may have good reasons for. Most are in the usual styles of demos: they march rays
/// through noise, for shadows and reflections too. One is what an engine makes for a room with many lights. No limit of
/// the front end may be in their way.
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

    /// <summary>Clouds made of cells, with light that goes through them, and three stars behind.</summary>
    private const string Clouds = """
        #version 300 es
        precision highp float; precision highp int; precision highp sampler3D;
        uniform float time; uniform vec2 resolution; uniform int frame; uniform sampler3D shape;
        layout(location = 0) out vec4 color;
        layout(location = 1) out vec2 depth;
        uvec3 mixed(uvec3 v) {
          v = v * 1664525u + 1013904223u;
          v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
          v ^= v >> 16u;
          v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
          return v;
        }
        vec3 hash(ivec3 p) { return vec3(mixed(uvec3(p))) * (1.0 / 4294967295.0); }
        float cells(vec3 p) {
          ivec3 cell = ivec3(floor(p));
          vec3 inside = fract(p);
          float nearest = 1.0;
          for (int z = -1; z <= 1; z++) for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
            ivec3 other = ivec3(x, y, z);
            vec3 way = vec3(other) + hash(cell + other) - inside;
            nearest = min(nearest, dot(way, way));
          }
          return 1.0 - sqrt(nearest);
        }
        float density(vec3 p) {
          float thick = textureLod(shape, p * 0.1 + vec3(time * 0.01, 0.0, 0.0), 0.0).r, size = 0.5;
          for (int i = 0; i < 3; i++) { thick -= size * (1.0 - cells(p)); p = p * 2.03 + time; size *= 0.5; }
          return clamp(thick, 0.0, 1.0) * smoothstep(1.0, 1.3, p.y) * smoothstep(3.0, 2.5, p.y);
        }
        float throughLight(vec3 p, vec3 light) { float sum = 0.0; for (int i = 0; i < 6; i++) sum += density(p + light * (float(i) + 0.5) * 0.2); return exp(-sum * 1.5); }
        vec4 march(vec3 from, vec3 to, float start, vec3 light) {
          vec3 glow = vec3(0.0);
          float left = 1.0, t = start, cosine = dot(to, light), phase = mix(pow(1.25 - cosine, -1.5), pow(1.04 + 0.4 * cosine, -1.5), 0.5), seen = 0.0;
          int steps = 0;
          while (left > 0.01 && steps++ < 96) {
            vec3 p = from + to * t;
            float thick = density(p);
            if (thick <= 0.0) { t += 0.1; continue; }
            vec3 sun = vec3(1.0, 0.9, 0.7) * throughLight(p, light) * phase + vec3(0.3, 0.4, 0.6);
            float gone = exp(-thick * 0.3);
            glow += left * (1.0 - gone) * sun; seen += left * t; left *= gone; t += 0.05 + t * 0.01;
          }
          return vec4(glow, left);
        }
        void main() {
          vec2 at = (gl_FragCoord.xy * 2.0 - resolution) / resolution.y;
          vec3 from = vec3(0.0, 0.5, time), to = normalize(vec3(at, 1.5)), light = normalize(vec3(0.5, 0.6, 0.4));
          float start = hash(ivec3(gl_FragCoord.xy, frame)).x * 0.1;
          vec4 cloud = march(from, to, start, light), mirror = march(from, vec3(to.x, abs(to.y), to.z), start, light);
          vec3 sky = mix(vec3(0.5, 0.7, 0.9), vec3(0.1, 0.2, 0.5), to.y) + cells(to * 40.0) * 0.1;
          color = vec4(pow(mix(cloud.rgb + sky * cloud.a, mirror.rgb, to.y < 0.0 ? 0.4 : 0.0), vec3(1.0 / 2.2)), 1.0);
          depth = vec2(1.0 - cloud.a, start);
        }
        """;

    /// <summary>A surface under up to 64 lights of several kinds, four of them with soft shadows.</summary>
    private const string Lights = """
        #version 300 es
        precision highp float; precision highp int; precision highp sampler2DShadow; precision highp sampler2DArrayShadow; precision highp usampler2D;
        struct Light { vec4 place, color, direction; uvec4 kind; mat4 shadow; };
        layout(std140) uniform Scene { mat4 view, projection; vec4 eye; Light lights[64]; } scene;
        layout(std140) uniform Material { vec4 base, emissive; float metal, rough, clear, clearRough; uvec4 flags; } material;
        uniform sampler2D baseMap, normalMap, roughMap, bakedMap; uniform samplerCube around; uniform sampler2D table; uniform sampler2DArrayShadow shadows; uniform usampler2D clusters;
        in vec3 place; in vec3 normal; in vec4 tangent; in vec2 uv; flat in int instance;
        layout(location = 0) out vec4 color; layout(location = 1) out vec4 normals; layout(location = 2) out uint id;
        const float PI = 3.141592653589793;
        float spread(float nh, float a) { float a2 = a * a, f = (nh * a2 - nh) * nh + 1.0; return a2 / (PI * f * f + 1e-7); }
        float hidden(float nv, float nl, float a) { float a2 = a * a; return 0.5 / max(nl * sqrt(nv * nv * (1.0 - a2) + a2) + nv * sqrt(nl * nl * (1.0 - a2) + a2), 1e-5); }
        vec3 mirrored(vec3 f0, float vh) { return f0 + (1.0 - f0) * pow(clamp(1.0 - vh, 0.0, 1.0), 5.0); }
        float shadow(Light light, vec3 p, float layer) {
          vec4 q = light.shadow * vec4(p, 1.0);
          vec3 at = q.xyz / q.w * 0.5 + 0.5;
          vec2 texel = 1.0 / vec2(textureSize(shadows, 0).xy);
          float sum = 0.0;
          for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) sum += texture(shadows, vec4(at.xy + vec2(x, y) * texel, layer, at.z - 0.002));
          return sum / 25.0;
        }
        vec3 shade(vec3 n, vec3 v, vec3 l, vec3 base, float metal, float rough) {
          vec3 h = normalize(v + l), f0 = mix(vec3(0.04), base, metal);
          float nl = clamp(dot(n, l), 0.0, 1.0), nv = clamp(dot(n, v), 1e-4, 1.0), nh = clamp(dot(n, h), 0.0, 1.0), vh = clamp(dot(v, h), 0.0, 1.0), a = rough * rough;
          vec3 f = mirrored(f0, vh), shine = f * spread(nh, a) * hidden(nv, nl, a), coat = mirrored(vec3(0.04), vh) * spread(nh, 0.01) * hidden(nv, nl, 0.01) * material.clear;
          return ((1.0 - f) * (1.0 - metal) * base / PI + shine + coat) * nl;
        }
        void main() {
          vec4 base = texture(baseMap, uv) * material.base;
          if ((material.flags.x & 1u) != 0u && base.a < 0.5) discard;
          vec3 n = normalize(normal), v = normalize(scene.eye.xyz - place), sum = material.emissive.rgb;
          if ((material.flags.x & 2u) != 0u) { vec3 t = normalize(tangent.xyz), m = texture(normalMap, uv).xyz * 2.0 - 1.0; n = normalize(mat3(t, cross(n, t) * tangent.w, n) * m); }
          vec2 extra = texture(roughMap, uv).gb * vec2(material.rough, material.metal);
          uvec2 some = texelFetch(clusters, ivec2(gl_FragCoord.xy) / 16, 0).rg;
          uint bits = some.r;
          for (uint i = 0u; i < 32u && bits != 0u; i++, bits >>= 1) {
            if ((bits & 1u) == 0u) continue;
            Light light = scene.lights[i + (some.g & 1u) * 32u];
            vec3 way = light.place.xyz - place, l; float power = 1.0;
            switch (light.kind.x) {
              case 0u: l = -light.direction.xyz; break;
              case 1u: case 2u: {
                float far = length(way); l = way / far; power = pow(clamp(1.0 - pow(far / light.place.w, 4.0), 0.0, 1.0), 2.0) / (far * far + 1.0);
                if (light.kind.x == 2u) power *= smoothstep(light.direction.w, light.color.w, dot(-l, light.direction.xyz));
                break;
              }
              default: sum += light.color.rgb * mix(0.2, 1.0, n.y * 0.5 + 0.5) * base.rgb; continue;
            }
            if (light.kind.y < 4u) power *= shadow(light, place, float(light.kind.y));
            if (power > 0.0) sum += shade(n, v, l, base.rgb, extra.y, extra.x) * light.color.rgb * power;
          }
          vec3 back = reflect(-v, n), f0 = mix(vec3(0.04), base.rgb, extra.y);
          vec2 fit = textureLod(table, vec2(clamp(dot(n, v), 0.0, 1.0), extra.x), 0.0).rg;
          sum += textureLod(around, back, extra.x * 8.0).rgb * (f0 * fit.x + fit.y) + texture(bakedMap, uv).rgb * base.rgb * (1.0 - extra.y);
          sum = clamp(sum * (2.51 * sum + 0.03) / (sum * (2.43 * sum + 0.59) + 0.14), 0.0, 1.0);
          color = vec4(mix(sum * 12.92, 1.055 * pow(sum, vec3(1.0 / 2.4)) - 0.055, greaterThan(sum, vec3(0.0031308))), base.a);
          normals = vec4(n * 0.5 + 0.5, extra.x);
          id = uint(instance) + 1u;
        }
        """;

    public static IReadOnlyList<(string Name, string Source)> All { get; } = [("sea", Sea), ("scene", Scene), ("clouds", Clouds), ("lights", Lights)];
}
