#version 330 core

in float fragAO;
in vec3 fragWorldPos;
in float fragHeight;
in float fragSide;
in float fragSeed;
in float fragWindWave;
in float fragHueJitter;
in float fragColorWave;
in vec2 fragNoiseCoord;
in vec2 fragUV;

uniform vec3 uLightDir;
uniform float uGrassBrightness;
uniform float uAmbient;
uniform float uDiffuse;
uniform float uBladeGradientBottom;
uniform float uBladeGradientTop;
uniform float uBladeGradientCurve;
uniform float uStyleVanilla;
uniform float uSaturation;
uniform float uFogDensity;
uniform vec3 uFogColor;
uniform float uFogStart;
uniform vec3 uCameraPos;

#define MAX_POINT_LIGHTS 16
uniform vec3 uPointLightPos[MAX_POINT_LIGHTS];
uniform float uPointLightRadius[MAX_POINT_LIGHTS];
uniform vec3 uPointLightColor[MAX_POINT_LIGHTS];
uniform int uPointLightCount;

out vec4 outColor;

// Static (flicker-free) lantern light on grass blades. Like the world shader,
// contributions are composited with 1 - product of (1 - c) so nearby lanterns
// do not stack into overbright light. Blades are lit more towards the tip, as
// light scattering in thin translucent foliage is strongest there.
vec3 computePointLights(vec3 wpos, float h) {
    vec3 remain = vec3(1.0);
    vec3 result = vec3(0.0);
    vec3 nrm = vec3(0.0, 1.0, 0.0);
    float tipBoost = 0.35 + 0.65 * h;
    for (int i = 0; i < MAX_POINT_LIGHTS; i++) {
        if (i >= uPointLightCount) break;
        vec3 toLight = uPointLightPos[i] - wpos;
        float r = uPointLightRadius[i];
        float distSq = dot(toLight, toLight);
        if (distSq >= r * r) continue;
        float dist = sqrt(distSq);
        float x = 1.0 - dist / r;
        float att = x * x * (3.0 - 2.0 * x);
        vec3 ldir = toLight / max(dist, 1e-4);
        float wrap = clamp(dot(nrm, ldir) * 0.5 + 0.5, 0.0, 1.0);
        float strength = att * wrap * tipBoost;
        vec3 contribution = uPointLightColor[i] * strength;
        result += contribution * remain;
        remain *= clamp(1.0 - contribution, 0.0, 1.0);
    }
    return result;
}

vec3 applySaturation(vec3 c, float s) {
    float lum = dot(c, vec3(0.2126, 0.7152, 0.0722));
    return mix(vec3(lum), c, s);
}

const float HUE_JITTER_MAX = 0.04;

const float WAVE_DARK_MULTIPLIER = 0.85;
const float WAVE_BRIGHT_MULTIPLIER = 1.0;
const float TAPERED_GRADIENT_BASE_SCALE = 0.75;
const float SEGMENT_MAX_COUNT = 4.0;
const float SEGMENT_BAND_VARIANTS = 8.0;

float hash21(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

float bladeGradient(float height, float bottomMultiplier) {
    float shaped = pow(clamp(height, 0.0, 1.0), max(uBladeGradientCurve, 0.001));
    return mix(uBladeGradientBottom * bottomMultiplier, uBladeGradientTop, shaped);
}

void main() {
    float h = clamp(fragHeight, 0.0, 1.0);
    float side = fragSide;
    float wind = clamp(fragColorWave, 0.0, 1.0);

    float alpha = 1.0;
    vec3 shapeColor = vec3(1.0);
    float gradientBase;

    if (uStyleVanilla > 0.5) {
        float segmentCount = clamp(floor(h * SEGMENT_MAX_COUNT), 1.0, SEGMENT_MAX_COUNT);
        float bandV = h * segmentCount / SEGMENT_MAX_COUNT;
        float variant = fract(sin(dot(fragNoiseCoord, vec2(12.9898, 78.233))) * 43758.5453);
        float bandPhase = floor(bandV * SEGMENT_BAND_VARIANTS + variant * 2.0);
        float bandBrightness = mix(0.82, 1.0, mod(bandPhase, 2.0));

        shapeColor = vec3(bandBrightness);
        gradientBase = 1.0;
    } else {
        gradientBase = TAPERED_GRADIENT_BASE_SCALE;
    }

    vec3 baseGreen = vec3(0.60, 0.47, 0.27);
    vec3 tipGreen = vec3(1.00, 0.85, 0.50);
    vec3 darkGreen = vec3(0.30, 0.23, 0.14);

    float colorVar = hash21(floor(fragWorldPos.xz * 0.5));
    float rawGrad = pow(h, 0.65);
    const float PIXEL_STEPS = 6.0;
    float heightGrad = floor(rawGrad * PIXEL_STEPS) / PIXEL_STEPS;

    vec3 grassColor = mix(baseGreen, tipGreen, heightGrad);
    grassColor = mix(grassColor, darkGreen, colorVar * 0.25);

    float hueShift = (fragHueJitter - 0.5) * HUE_JITTER_MAX;
    grassColor.r *= 1.0 + hueShift;
    grassColor.g *= 1.0 + hueShift * 0.5;
    grassColor *= mix(0.92, 1.08, fragHueJitter);

    float gradient = bladeGradient(h, gradientBase);
    float waveMultiplier = mix(WAVE_DARK_MULTIPLIER, WAVE_BRIGHT_MULTIPLIER, wind);

    vec3 decorativeMultiplier = shapeColor * gradient * waveMultiplier;
    vec3 color = grassColor * decorativeMultiplier;

    vec3 normal = normalize(vec3(fragSide * 0.3, 1.0, 0.0));
    float diffuse = max(dot(normal, uLightDir), 0.0) * uDiffuse;
    float lighting = uAmbient + diffuse;

    color *= lighting;

    if (uPointLightCount > 0)
        color += grassColor * computePointLights(fragWorldPos, h);

    float edgeDarken = 1.0 - abs(fragSide) * 0.15;
    color *= edgeDarken;

    color = clamp(color * uGrassBrightness, 0.0, 1.0);

    color = pow(color, vec3(1.0 / 2.2));

    if (uFogDensity > 0.0) {
        float dist = length(fragWorldPos - uCameraPos);
        float fogDist = max(0.0, dist - uFogStart);
        float fogFactor = 1.0 - exp(-fogDist * uFogDensity);
        fogFactor = clamp(fogFactor, 0.0, 1.0);
        vec3 fogGamma = pow(uFogColor, vec3(1.0 / 2.2));
        color = mix(color, fogGamma, fogFactor);
    }

    outColor = vec4(applySaturation(color, uSaturation), alpha);
}
