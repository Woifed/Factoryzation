#version 330 core

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec3 inColor;
layout(location = 3) in float inAO;
layout(location = 4) in vec2 inUV;
layout(location = 5) in vec2 inUV2;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec4 uLightDir;
uniform vec4 uAtmosphereColor;
uniform float uAtmosphereDistance;
uniform float uTime;

out vec3 fragColor;
out vec3 fragNormal;
out float fragAO;
out vec3 fragWorldPos;
out vec2 fragUV;
out vec2 fragUV2;

float hash(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash(i);
    float b = hash(i + vec2(1.0, 0.0));
    float c = hash(i + vec2(0.0, 1.0));
    float d = hash(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
    float value = 0.0;
    float amplitude = 0.5;
    float frequency = 1.0;
    for (int i = 0; i < 4; i++) {
        value += noise(p * frequency) * amplitude;
        amplitude *= 0.5;
        frequency *= 2.0;
    }
    return value;
}

void main() {
    vec3 pos = inPosition;
    vec3 normal = inNormal;

    bool isWater = inColor.b > 0.8 && inColor.r < 0.3 && inColor.g < 0.5;
    bool isLava = inColor.r > 0.7f && inColor.g < 0.5f && inColor.b < 0.3f;

    if (isLava) {
        vec4 worldPosRaw = uModel * vec4(pos, 1.0);
        vec2 wxz = worldPosRaw.xz;

        float l1 = sin(wxz.x * 2.3 + uTime * 0.9) * 0.02;
        float l2 = sin(wxz.y * 2.9 - uTime * 0.7) * 0.015;
        float l3 = fbm(wxz * 1.4 + uTime * 0.25) * 0.03 - 0.015;
        float displacement = l1 + l2 + l3;
        displacement = clamp(displacement, -0.04f, 0.06f);
        pos.y += displacement;

        float dx = cos(wxz.x * 2.3 + uTime * 0.9) * 2.3 * 0.02
                 + cos(wxz.x * 1.4 + uTime * 0.25) * 1.4 * 0.03;
        float dz = cos(wxz.y * 2.9 - uTime * 0.7) * 2.9 * 0.015
                 + cos(wxz.y * 1.4 + uTime * 0.25) * 1.4 * 0.03;
        normal = normalize(vec3(-dx, 1.0, -dz));
    }

    if (isWater) {
        vec4 worldPosRaw = uModel * vec4(pos, 1.0);
        vec2 wxz = worldPosRaw.xz;

        float wave1 = sin(wxz.x * 1.8 + uTime * 1.2) * 0.04;
        float wave2 = sin(wxz.y * 2.5 + uTime * 0.9) * 0.03;
        float wave3 = sin((wxz.x + wxz.y) * 1.2 + uTime * 0.7) * 0.03;
        float wave4 = fbm(wxz * 0.8 + uTime * 0.15) * 0.05 - 0.025;

        float caustWave1 = sin(wxz.x * 3.2 + wxz.y * 1.7 + uTime * 1.8) * 0.015;
        float caustWave2 = sin(wxz.x * 2.1 - wxz.y * 2.9 + uTime * 1.3) * 0.012;
        float caustWave3 = sin((wxz.x * 0.7 + wxz.y * 1.3) * 2.5 + uTime * 2.1) * 0.008;

        float displacement = wave1 + wave2 + wave3 + wave4 + caustWave1 + caustWave2 + caustWave3;
        displacement = clamp(displacement, -0.06, 0.125);

        pos.y += displacement;

        float dx = cos(wxz.x * 1.8 + uTime * 1.2) * 1.8 * 0.04
                 + cos((wxz.x + wxz.y) * 1.2 + uTime * 0.7) * 1.2 * 0.03
                 + cos(wxz.x * 3.2 + wxz.y * 1.7 + uTime * 1.8) * 3.2 * 0.015
                 + cos(wxz.x * 2.1 - wxz.y * 2.9 + uTime * 1.3) * 2.1 * 0.012;
        float dz = cos(wxz.y * 2.5 + uTime * 0.9) * 2.5 * 0.03
                 + cos((wxz.x + wxz.y) * 1.2 + uTime * 0.7) * 1.2 * 0.03
                 + cos(wxz.x * 3.2 + wxz.y * 1.7 + uTime * 1.8) * 1.7 * 0.015
                 - cos(wxz.x * 2.1 - wxz.y * 2.9 + uTime * 1.3) * 2.9 * 0.012;
        normal = normalize(vec3(-dx, 1.0, -dz));
    }

    vec4 worldPos = uModel * vec4(pos, 1.0);
    gl_Position = uProjection * uView * worldPos;

    fragColor = inColor;
    fragNormal = mat3(uModel) * normal;
    fragAO = inAO;
    fragWorldPos = worldPos.xyz;
    fragUV = inUV;
    fragUV2 = inUV2;
}
