#version 330 core

in vec2 uv;
out vec4 outColor;

uniform sampler2D uScene;
uniform sampler2D uDepth;
uniform vec2 uResolution;
uniform float uBlur;       // super-rain intensity 0..1
uniform float uMaxRadius;  // max blur radius in pixels
uniform float uNear;
uniform float uFar;
uniform float uTime;

float linearDepth(vec2 c) {
    float z = texture(uDepth, c).r;
    float ndc = z * 2.0 - 1.0;
    return (2.0 * uNear * uFar) / (uFar + uNear - ndc * (uFar - uNear));
}

void main() {
    float depth = linearDepth(uv);
    float dn = clamp(depth / uFar, 0.0, 1.0);

    // Distant objects are blurred progressively more; near objects stay sharp.
    float amt = smoothstep(0.06, 1.0, dn) * uBlur;

    // Animate the haze so it never looks frozen: the radius breathes and the
    // whole blur kernel slowly churns with the passing rain.
    float boil = sin(uTime * 2.3 + uv.x * 38.0 + uv.y * 21.0) * 0.5 + 0.5;
    float radius = amt * uMaxRadius * (0.75 + 0.5 * boil);

    if (radius < 0.5) {
        outColor = texture(uScene, uv);
        return;
    }

    vec2 jitter = vec2(
        sin(uTime * 1.3 + uv.y * 30.0),
        cos(uTime * 1.7 + uv.x * 27.0)) * 0.35;

    vec3 sum = texture(uScene, uv).rgb;
    float total = 1.0;

    const int RINGS = 3;
    for (int i = 0; i < RINGS; i++) {
        float r = radius * (float(i + 1) / float(RINGS));
        int segs = 8 + i * 4;
        // Each ring rotates at its own speed so the pattern keeps shifting.
        float baseAng = uTime * (0.5 + float(i) * 0.27);
        for (int j = 0; j < 24; j++) {
            if (j >= segs) break;
            float a = baseAng + (float(j) / float(segs)) * 6.2831853;
            vec2 dir = vec2(cos(a), sin(a)) * r + jitter * r;
            vec2 off = dir / uResolution;
            sum += texture(uScene, uv + off).rgb;
            total += 1.0;
        }
    }

    outColor = vec4(sum / total, 1.0);
}
