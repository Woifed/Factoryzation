#version 330 core

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec3 inColor;
layout(location = 3) in float inAO;
layout(location = 4) in vec2 inUV;
layout(location = 5) in vec4 inClumpData;

uniform mat4 uView;
uniform mat4 uProjection;
uniform float uTime;
uniform vec3 uWindDir;

uniform sampler2D Sampler3;
uniform sampler2D Sampler4;

uniform vec2 uNoiseScrollOffset;
uniform float uWindStrength;
uniform vec2 uWindDirection;
uniform float uPlantBobPhase;
uniform vec4 uTrailParams;
uniform vec2 uTrailNoiseOrigin;

uniform float uBladeVisualHeight;
uniform float uBladeWidth;

out vec3 fragColor;
out float fragAO;
out vec3 fragWorldPos;
out float fragHeight;
out float fragSide;
out float fragSeed;
out float fragWindWave;
out float fragHueJitter;
out float fragColorWave;
out vec2 fragNoiseCoord;
out vec2 fragUV;

const float BLADE_HEIGHT_MIN = 0.25;
const float BLADE_HEIGHT_MAX = 0.55;

const float BLADE_BASE_WIDTH = 0.060;
const float BLADE_MIDDLE_WIDTH = 0.045;
const float BLADE_TIP_WIDTH = 0.0075;
const float BLADE_SPLIT_FRACTION = 0.6666667;
const float TAPERED_WIDTH_SCALE = 0.8333333;

const float HEIGHT_NOISE_THIN_WIDTH = 0.65;
const float PER_BLADE_WIDTH_COMPENSATION = 0.12;
const float CLUMP_WIDTH_MIN = 0.92;
const float CLUMP_WIDTH_MAX = 1.08;

const float MAX_ROTATION_RADIANS = 1.05;

const float WIND_CURVE_ROTATION = 0.4;
const float WIND_CURVE_PEAK_ROTATION = 0.52;

const float PLANT_SWAY_STRENGTH = 0.32;
const float PLANT_SWAY_BASE_LEAN = 0.4;
const float PLANT_SWAY_GUST_RANGE = 0.8;
const float PLANT_BOB_STRENGTH = 0.06;
const float PLANT_IDLE_BOB_STRENGTH = 0.14;
const float WIND_FIELD_SCALE = 0.5;
const float NOISE_TILE = 32.0;
const float TRAIL_WIND_SUPPRESSION = 1.0;
const float TRAIL_CURVE_SUPPRESSION = 0.9;
const float TRAIL_FLUTTER_SUPPRESSION = 1.0;

const float TRAIL_RADIAL_PUSH_STRENGTH = 1.2;
const float TRAIL_RADIAL_PUSH_FALLOFF_MIN = 0.0;
const float TRAIL_RADIAL_PUSH_FALLOFF_MAX = 0.5;
const float TRAIL_RADIAL_PUSH_HEIGHT_POWER = 1.5;
const float TRAIL_RADIAL_PUSH_WIDTH_FLATTEN = 0.35;

const float HEIGHT_NOISE_SHORT = 0.15;
const float HEIGHT_NOISE_TALL = 1.3;
const float REGIONAL_LENGTH_FRACTION = 0.55;
const float MIN_BLADE_LENGTH = 0.02;

const float PER_BLADE_HEIGHT_MIN = 0.88;
const float PER_BLADE_HEIGHT_MAX = 1.14;

const float CAMERA_FACE_STRENGTH = 0.38;
const float CAMERA_FACE_START = 2.0;
const float CAMERA_FACE_END = 42.0;

const float LEAN_RESPONSE_MIN = 0.30;
const float LEAN_RESPONSE_MAX = 0.78;

const float REST_CURVE_MIN = -0.52;
const float REST_CURVE_MAX = 0.52;
const float REST_CURVE_FADE = 0.35;

const float CLUMP_LEAN_STRENGTH = 0.42;
const float CLUMP_INWARD_BIAS = 0.55;
const float CLUMP_REST_CURVE_RANGE = 0.3;

const float BEND_AMOUNT = 0.1;
const float BEND_LOWER_CONTROL_HEIGHT = 0.45;
const float BEND_UPPER_CONTROL_HEIGHT = 0.82;
const float BEND_LOWER_CONTROL_FRACTION = 0.0;
const float BEND_UPPER_CONTROL_FRACTION = 0.22;
const float BEND_TIP_FRACTION = 1.0;

const float COLOR_WAVE_CONTRAST = 1.0;
const float COLOR_WAVE_BIAS = 0.5;

const float FLUTTER_STRENGTH = 0.06;

float hash21(vec2 p) {
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

float noiseFast(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float heightNoise(vec2 coord) {
    float n = noiseFast(coord * 0.7);
    return smoothstep(0.1, 0.9, n);
}

float sampleSmoothNoise(vec2 uv) {
    vec2 size = vec2(textureSize(Sampler3, 0));
    vec2 pixel = fract(uv) * size - 0.5;
    vec2 base = floor(pixel);
    vec2 blend = smoothstep(vec2(0.0), vec2(1.0), fract(pixel));
    return texture(Sampler3, (base + blend + 0.5) / size).r;
}

vec4 sampleSmoothTrail(vec2 uv) {
    vec2 textureSizePixels = vec2(textureSize(Sampler4, 0));
    vec2 halfPixel = 0.5 / textureSizePixels;
    vec2 clampedUv = clamp(uv, halfPixel, vec2(1.0) - halfPixel);
    vec2 pixel = clampedUv * textureSizePixels - 0.5;
    vec2 pixelFloor = floor(pixel);
    vec2 blend = smoothstep(vec2(0.0), vec2(1.0), fract(pixel));
    vec2 baseUv = (pixelFloor + 0.5) / textureSizePixels;
    vec2 pixelStep = 1.0 / textureSizePixels;
    vec2 maxUv = vec2(1.0) - halfPixel;

    vec4 bottomLeft = texture(Sampler4, clamp(baseUv, halfPixel, maxUv));
    vec4 bottomRight = texture(Sampler4, clamp(baseUv + vec2(pixelStep.x, 0.0), halfPixel, maxUv));
    vec4 topLeft = texture(Sampler4, clamp(baseUv + vec2(0.0, pixelStep.y), halfPixel, maxUv));
    vec4 topRight = texture(Sampler4, clamp(baseUv + pixelStep, halfPixel, maxUv));
    vec4 bottom = mix(bottomLeft, bottomRight, blend.x);
    vec4 top = mix(topLeft, topRight, blend.x);
    return mix(bottom, top, blend.y);
}

float bladeWidth(float h, float tipWidth) {
    float taperedWidth = TAPERED_WIDTH_SCALE;
    if (h <= BLADE_SPLIT_FRACTION) {
        return mix(BLADE_BASE_WIDTH, BLADE_MIDDLE_WIDTH, h / BLADE_SPLIT_FRACTION) * taperedWidth;
    }
    return mix(BLADE_MIDDLE_WIDTH, tipWidth, (h - BLADE_SPLIT_FRACTION) / (1.0 - BLADE_SPLIT_FRACTION)) * taperedWidth;
}

float windCurveResponse(float rotation) {
    float rise = smoothstep(0.0, WIND_CURVE_PEAK_ROTATION, rotation);
    float fall = 1.0 - smoothstep(WIND_CURVE_PEAK_ROTATION, MAX_ROTATION_RADIANS, rotation);
    return rise * fall;
}

vec2 cameraFacingSideDir(vec3 center, vec2 originalDir, float height) {
    vec2 toCamera = -center.xz;
    float dist = length(toCamera);
    if (dist < 0.001 || height < 0.08) return originalDir;

    toCamera /= dist;
    vec2 cameraSide = vec2(-toCamera.y, toCamera.x);

    if (dot(cameraSide, originalDir) < 0.0) cameraSide = -cameraSide;

    float edgeOn = 1.0 - abs(dot(originalDir, cameraSide));
    float distFade = 1.0 - smoothstep(CAMERA_FACE_START, CAMERA_FACE_END, dist);
    float amount = CAMERA_FACE_STRENGTH * edgeOn * distFade;

    return normalize(mix(originalDir, cameraSide, amount));
}

void main() {
    float seed = inAO;
    float heightT = inUV.y;
    float side = inUV.x;

    vec2 clumpOffset = inClumpData.xy;
    float clumpCoherence = inClumpData.z;
    float clumpRestCurve = inClumpData.w;

    vec2 bladePos2D = inPosition.xz;
    float blockX = floor(inPosition.x);
    float blockZ = floor(inPosition.z);
    float blockHash = hash21(vec2(blockX, blockZ));

    vec2 noiseCoord = bladePos2D * 0.5 + 0.5;

    vec2 bladeDir = vec2(cos(seed * 6.2831853), sin(seed * 6.2831853));
    vec2 sideDir = vec2(-bladeDir.y, bladeDir.x);

    float heightN = heightNoise(noiseCoord);

    float bladeHeightRandom = hash21(noiseCoord + vec2(seed * 7.31, blockHash * 13.37));
    float shapedRandom = smoothstep(0.0, 1.0, bladeHeightRandom);
    float perBladeHeight = mix(PER_BLADE_HEIGHT_MIN, PER_BLADE_HEIGHT_MAX, shapedRandom);

    float heightMultiplier = mix(HEIGHT_NOISE_SHORT, HEIGHT_NOISE_TALL, heightN);
    float baseBladeLength = mix(BLADE_HEIGHT_MIN, BLADE_HEIGHT_MAX, blockHash);
    float regionalExtra = baseBladeLength * (heightMultiplier - 1.0) * REGIONAL_LENGTH_FRACTION;
    float perBladeExtra = baseBladeLength * (perBladeHeight - 1.0);
    float totalExtra = regionalExtra + perBladeExtra;
    float bladeLength = max(baseBladeLength + totalExtra, MIN_BLADE_LENGTH);

    vec2 windDir = length(uWindDir.xz) > 0.001 ? normalize(uWindDir.xz) : vec2(1.0, 0.0);
    float windStrength = uWindStrength;
    float bobStrength = max(windStrength, PLANT_IDLE_BOB_STRENGTH);

    vec2 windFieldUv = noiseCoord * WIND_FIELD_SCALE + uNoiseScrollOffset;
    float windField = sampleSmoothNoise(windFieldUv);

    float leanRandom = hash21(noiseCoord + vec2(43.17, 11.91));
    float leanResponse = mix(LEAN_RESPONSE_MIN, LEAN_RESPONSE_MAX, leanRandom);
    float resistedWind = windField * windStrength * leanResponse;
    float windRotation = clamp(resistedWind, 0.0, 1.0) * MAX_ROTATION_RADIANS;

    vec2 trailDir = windDir;
    float trailEffect = 0.0;
    float trailWindMultiplier = 1.0;
    vec2 trailRadialDir = vec2(0.0);
    float trailRadialDist = 1.0;
    if (uTrailParams.w > 0.0) {
        vec2 trailUv = (bladePos2D - uTrailParams.xy) * uTrailParams.z;
        vec2 trailInside = step(vec2(0.0), trailUv) * step(trailUv, vec2(1.0));
        vec4 trailSample = sampleSmoothTrail(trailUv);
        vec2 sampledDir = trailSample.rg * 2.0 - 1.0;
        float sampledDirLength = length(sampledDir);
        trailDir = sampledDirLength > 0.001 ? sampledDir / sampledDirLength : windDir;
        trailEffect = clamp(trailSample.b * trailInside.x * trailInside.y * uTrailParams.w, 0.0, 1.0);
        trailWindMultiplier = 1.0 - trailEffect * TRAIL_WIND_SUPPRESSION;

        vec2 fromCenter = bladePos2D - uTrailParams.xy;
        float fromCenterLen = length(fromCenter);
        trailRadialDir = fromCenterLen > 0.001 ? fromCenter / fromCenterLen : vec2(0.0, 1.0);
        trailRadialDist = fromCenterLen / (1.0 / uTrailParams.z);
    }

    windRotation *= trailWindMultiplier;
    float trailRotation = trailEffect * MAX_ROTATION_RADIANS;

    float restCurveRandom = hash21(noiseCoord + vec2(7.13, 91.77));
    float restFade = 1.0 - smoothstep(0.0, REST_CURVE_FADE, windField * windStrength);
    float baseRestCurve = mix(REST_CURVE_MIN, REST_CURVE_MAX, restCurveRandom);
    float clumpRestOffset = clumpRestCurve * CLUMP_REST_CURVE_RANGE * clumpCoherence;
    float restCurveRotation = (baseRestCurve + clumpRestOffset) * restFade;
    restCurveRotation *= 1.0 - trailEffect * TRAIL_CURVE_SUPPRESSION;

    float windCurveRotation = WIND_CURVE_ROTATION * windCurveResponse(windRotation);
    windCurveRotation *= 1.0 - trailEffect * TRAIL_CURVE_SUPPRESSION;

    float clumpDist = length(clumpOffset);
    float clumpInfluence = smoothstep(0.0, 2.0, clumpDist);
    clumpInfluence = mix(1.0, clumpInfluence, CLUMP_INWARD_BIAS);
    vec2 clumpDir = clumpDist > 0.001 ? normalize(-clumpOffset) : vec2(0.0);
    float clumpLean = CLUMP_LEAN_STRENGTH * clumpCoherence * (1.0 - clumpInfluence);

    float leanLength = length(windDir * windRotation + trailDir * trailRotation + clumpDir * clumpLean);
    float totalRotation = clamp(leanLength, 0.0, MAX_ROTATION_RADIANS);
    vec2 leanDir = leanLength > 0.001 ? (windDir * windRotation + trailDir * trailRotation + clumpDir * clumpLean) / leanLength : windDir;

    float trailLeanBlend = smoothstep(0.3, 0.9, trailEffect);
    leanDir = normalize(mix(leanDir, trailRadialDir, trailLeanBlend));
    vec2 crossLeanDir = vec2(-leanDir.y, leanDir.x);

    float tipRotation = totalRotation + windCurveRotation + restCurveRotation;

    vec3 sourceCenter = inPosition;
    float animationBladeLength = max(bladeLength, 0.5);
    vec3 basePoint = sourceCenter;
    basePoint.y -= bladeLength * heightT;

    vec3 tipPoint = basePoint;
    tipPoint.xz += leanDir * (sin(tipRotation) * animationBladeLength);
    tipPoint.y += cos(tipRotation) * bladeLength;

    vec3 lowerControlPoint = basePoint;
    lowerControlPoint.xz += leanDir * (sin(totalRotation + windCurveRotation * 0.3 + restCurveRotation * 0.3) * animationBladeLength * BEND_LOWER_CONTROL_HEIGHT);
    lowerControlPoint.y += cos(totalRotation + windCurveRotation * 0.3 + restCurveRotation * 0.3) * bladeLength * BEND_LOWER_CONTROL_HEIGHT;

    vec3 upperControlPoint = basePoint;
    upperControlPoint.xz += leanDir * (sin(totalRotation + windCurveRotation * 0.72 + restCurveRotation * 0.72) * animationBladeLength * BEND_UPPER_CONTROL_HEIGHT);
    upperControlPoint.y += cos(totalRotation + windCurveRotation * 0.72 + restCurveRotation * 0.72) * bladeLength * BEND_UPPER_CONTROL_HEIGHT;

    float bendCalmness = 1.0 - smoothstep(0.25, 0.85, windField * windStrength);
    float bendPhase = hash21(noiseCoord + vec2(19.19, 53.71)) * 6.2831853;
    float flutterSpeed = mix(3.5, 6.0, hash21(noiseCoord + vec2(73.17, 29.43)));
    float bendWave = sin(uTime * flutterSpeed + bendPhase);
    float bend = bendWave * BEND_AMOUNT * animationBladeLength * bendCalmness;
    bend *= 1.0 - trailEffect * TRAIL_FLUTTER_SUPPRESSION;
    vec2 bendOffset = crossLeanDir * bend;

    lowerControlPoint.xz += bendOffset * BEND_LOWER_CONTROL_FRACTION;
    upperControlPoint.xz += bendOffset * BEND_UPPER_CONTROL_FRACTION;
    tipPoint.xz += bendOffset * BEND_TIP_FRACTION;

    float invT = 1.0 - heightT;
    vec3 bladeCenter = invT * invT * invT * basePoint
                     + 3.0 * invT * invT * heightT * lowerControlPoint
                     + 3.0 * invT * heightT * heightT * upperControlPoint
                     + heightT * heightT * heightT * tipPoint;

    vec3 pos = bladeCenter;

    float radialPushFalloff = 1.0 - smoothstep(TRAIL_RADIAL_PUSH_FALLOFF_MIN, TRAIL_RADIAL_PUSH_FALLOFF_MAX, trailRadialDist);
    float heightPushFactor = pow(heightT, TRAIL_RADIAL_PUSH_HEIGHT_POWER);
    float radialPushAmount = trailEffect * TRAIL_RADIAL_PUSH_STRENGTH * radialPushFalloff * heightPushFactor;
    pos.xz += trailRadialDir * radialPushAmount;

    vec2 visualSideDir = cameraFacingSideDir(sourceCenter, sideDir, heightT);
    float drawnWidth = BLADE_BASE_WIDTH * TAPERED_WIDTH_SCALE;
    float regionalWidth = mix(HEIGHT_NOISE_THIN_WIDTH, 1.0, heightN);
    float clumpWidthMul = mix(1.0, mix(CLUMP_WIDTH_MIN, CLUMP_WIDTH_MAX, shapedRandom), clumpInfluence);
    float perBladeWidthMul = mix(1.0 + PER_BLADE_WIDTH_COMPENSATION, 1.0 - PER_BLADE_WIDTH_COMPENSATION, shapedRandom);
    float trailWidthFlatten = mix(1.0, TRAIL_RADIAL_PUSH_WIDTH_FLATTEN, trailEffect);
    float bladeW = drawnWidth * regionalWidth * clumpWidthMul * perBladeWidthMul * trailWidthFlatten;
    pos.xz += visualSideDir * side * bladeW;

    vec2 crossWindDir = vec2(-windDir.y, windDir.x);
    float phase = dot(noiseCoord, vec2(97.0, 151.0));
    float bob = sin(uPlantBobPhase + phase) * PLANT_BOB_STRENGTH * heightT * heightT;
    pos.xz += crossWindDir * (bob * bobStrength * trailWindMultiplier);

    vec2 scrollNoiseUv = noiseCoord * 2.0 + vec2(uTime * 0.12, uTime * 0.08);
    float scrollNoise = noiseFast(scrollNoiseUv);
    float shapedWave = clamp((scrollNoise - COLOR_WAVE_BIAS) * COLOR_WAVE_CONTRAST + COLOR_WAVE_BIAS, 0.0, 1.0);
    fragColorWave = smoothstep(0.0, 1.0, shapedWave);

    fragNoiseCoord = floor(bladePos2D * 0.5);

    fragWorldPos = pos;
    fragColor = inColor;
    fragAO = seed;
    fragHeight = heightT;
    fragSide = side;
    fragSeed = seed;
    fragWindWave = windField * windStrength;
    fragHueJitter = hash21(noiseCoord + vec2(17.31, 89.77));
    fragUV = inUV;

    vec4 viewPos = uView * vec4(pos, 1.0);
    gl_Position = uProjection * viewPos;
}
