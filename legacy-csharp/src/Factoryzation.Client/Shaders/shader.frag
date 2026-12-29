#version 330 core

in vec3 fragColor;
in vec3 fragNormal;
in float fragAO;
in vec3 fragWorldPos;
in vec2 fragUV;
in vec2 fragUV2;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec4 uLightDir;
uniform vec4 uAtmosphereColor;
uniform float uAtmosphereDistance;
uniform vec3 uCameraPos;
uniform sampler2D uAtlas;
// Standalone texture for baked block models (crystal): selected when UV2
// holds the (-1,-1) marker - see CrystalMeshStrategy.
uniform sampler2D uModelTex;
uniform int uIsOpaque;
uniform float uTime;
uniform float uAmbient;
uniform float uDiffuse;
uniform float uRainBlur;
uniform float uSaturation;
uniform float uFogDensity;
uniform vec3 uFogColor;
uniform float uFogStart;

#define MAX_BULLET_HOLES 64
uniform vec3 uHolePos[MAX_BULLET_HOLES];
uniform vec3 uHoleNormal[MAX_BULLET_HOLES];
uniform float uHoleAge[MAX_BULLET_HOLES];
uniform int uHoleCount;

#define MAX_POINT_LIGHTS 16
uniform vec3 uPointLightPos[MAX_POINT_LIGHTS];
uniform float uPointLightRadius[MAX_POINT_LIGHTS];
uniform vec3 uPointLightColor[MAX_POINT_LIGHTS];
uniform int uPointLightCount;

out vec4 outColor;

// Point lights from lanterns and other emissive blocks. The light is static
// (no flicker). Each light contributes directional diffuse + a small ambient
// term with quadratic falloff and a smooth edge. Contributions are combined
// with screen-style compositing (1 - product of (1 - c)) instead of plain
// addition, so two lanterns standing next to each other do not stack into
// overbright light: the combined intensity asymptotically approaches the
// color of a single light.
vec3 computePointLights(vec3 wpos, vec3 nrm) {
    vec3 remain = vec3(1.0);
    vec3 result = vec3(0.0);
    for (int i = 0; i < MAX_POINT_LIGHTS; i++) {
        if (i >= uPointLightCount) break;
        vec3 toLight = uPointLightPos[i] - wpos;
        float r = uPointLightRadius[i];
        float dist = length(toLight);
        if (dist >= r) continue;
        float x = 1.0 - dist / r;
        float att = x * x * (3.0 - 2.0 * x);
        vec3 ldir = toLight / max(dist, 1e-4);
        float diff = max(dot(nrm, ldir), 0.0);
        float strength = att * (0.4 + 0.8 * diff);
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

// Bullet-hole decals: flat dark squares drawn in the fragment shader,
// no extra vertices. Holes stack - overlapping squares darken further
// because each one multiplies the remaining brightness.
vec3 applyBulletHoles(vec3 baseColor, vec3 wpos, vec3 nrm, vec3 lightDir) {
    vec3 n = normalize(nrm);
    vec3 up = abs(n.y) < 0.99 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 t1 = normalize(cross(up, n));

    float radius = 0.035;
    const float HOLE_DARK = 0.25;

    vec3 result = baseColor;

    for (int i = 0; i < MAX_BULLET_HOLES; i++) {
        if (i >= uHoleCount) break;

        vec3 d = wpos - uHolePos[i];
        float depth = dot(d, uHoleNormal[i]);
        if (abs(depth) > 0.12) continue;

        vec3 projected = d - depth * uHoleNormal[i];
        // Square (Minecraft-style) shape: use the largest in-plane axis offset
        // instead of the Euclidean length.
        float m = max(abs(projected.x), max(abs(projected.y), abs(projected.z)));
        if (m > radius) continue;

        float t = m / radius;

        // Two hard-edged squares (no gradient): a bright inner square and a
        // dimmer outer ring, separated by a hard step.
        float innerMask = (t < 0.55) ? 1.0 : 0.0;
        float outerMask = 1.0 - smoothstep(0.96, 1.0, t);  // hard AA edge only

        float age = uHoleAge[i];

        // Age-based coloring: freshly hot (bright white-yellow), then orange
        // ember, finally cooled to a dark scorch.
        float brightEnd = 0.10;  // seconds the hole glows bright
        float orangeEnd = 0.50;  // seconds it stays orange before cooling

        // hue/multiplier for the inner (center) tone.
        vec3 innerColor;
        // hue/multiplier for the outer (edge) tone.
        vec3 outerColor;
        if (age < brightEnd) {
            // Bright hot mark fading toward orange: center brightest, edge dimmer.
            float k = age / brightEnd;
            innerColor = mix(vec3(2.6, 2.3, 1.6), vec3(2.4, 1.0, 0.2), k);
            outerColor = mix(vec3(1.1, 0.95, 0.7), vec3(1.2, 0.45, 0.08), k);
        } else if (age < orangeEnd) {
            // Orange ember fading toward dark: center stays hotter than edge.
            float k = (age - brightEnd) / (orangeEnd - brightEnd);
            innerColor = mix(vec3(2.4, 1.0, 0.2), vec3(HOLE_DARK * 0.4), k);
            outerColor = mix(vec3(1.2, 0.45, 0.08), vec3(HOLE_DARK), k);
        } else {
            // Cooled: dark scorch, center darker than edge (a true indentation).
            innerColor = vec3(HOLE_DARK * 0.45);
            outerColor = vec3(HOLE_DARK);
        }

        // Blend inner then outer; both hard squares, no gradients.
        result = mix(result, result * innerColor, innerMask * outerMask);
        result = mix(result, result * outerColor, (1.0 - innerMask) * outerMask);
    }

    return result;
}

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
    for (int i = 0; i < 5; i++) {
        value += noise(p * frequency) * amplitude;
        amplitude *= 0.5;
        frequency *= 2.0;
    }
    return value;
}

float causticNoise(vec2 uv, float t) {
    vec2 p = uv * 6.0;
    float c = 0.0;
    for (int i = 0; i < 4; i++) {
        float fi = float(i);
        vec2 dir = vec2(cos(fi * 1.618), sin(fi * 1.618));
        float wave = sin(dot(p + dir * t * 0.3, dir) + fi * 1.1) * 0.5 + 0.5;
        c += wave;
    }
    c *= 0.25;
    c = pow(c, 3.0) * 1.8;
    vec2 p2 = uv * 8.0 + vec2(t * 0.15, t * 0.08);
    float c2 = 0.0;
    for (int i = 0; i < 3; i++) {
        float fi = float(i);
        vec2 dir = vec2(cos(fi * 2.094 + 0.5), sin(fi * 2.094 + 0.5));
        float wave = sin(dot(p2 + dir * t * 0.2, dir) + fi * 0.8) * 0.5 + 0.5;
        c2 += wave;
    }
    c2 *= 0.333;
    c2 = pow(c2, 4.0) * 1.2;
    return clamp(c + c2, 0.0, 1.0);
}

void main() {
    // UV2 marker (-1,-1) means: UV addresses uModelTex, not the atlas.
    vec4 texColor = (fragUV2.x < 0.0)
        ? texture(uModelTex, fragUV)
        : texture(uAtlas, fragUV);

    vec3 normal = normalize(fragNormal);
    vec3 lightDir = normalize(uLightDir.xyz);

    float ambient = uAmbient;
    float diffuse = max(dot(normal, lightDir), 0.0) * uDiffuse;
    float lighting = ambient + diffuse;
    vec3 pointLight = vec3(0.0);
    if (uPointLightCount > 0)
        pointLight = computePointLights(fragWorldPos, normal);

    bool hasOverlay = fragUV2.x > 0.0 || fragUV2.y > 0.0;
    if (hasOverlay) {
        vec4 overlayTex = texture(uAtlas, fragUV2);
        texColor = vec4(mix(texColor.rgb, overlayTex.rgb * fragColor, overlayTex.a), texColor.a);
    }

    vec3 color = (texColor.rgb * (hasOverlay ? vec3(1.0) : fragColor)) * lighting;
    color *= fragAO;
    color += (texColor.rgb * (hasOverlay ? vec3(1.0) : fragColor)) * pointLight * fragAO;

    if (uHoleCount > 0)
        color = applyBulletHoles(color, fragWorldPos, normal, lightDir);

    vec3 viewPos = (uView * vec4(fragWorldPos, 1.0)).xyz;
    // Atmosphere distance is measured in world space from the camera position
    // (passed in as a uniform) so it depends only on where the player stands,
    // never on where they look.
    float dist = length(fragWorldPos - uCameraPos);
    // Exponential-squared aerial perspective: starts fading gently, reaches
    // full strength a bit before uAtmosphereDistance (well inside the render
    // radius) so distant chunks dissolve smoothly into the sky with no visible
    // seam.
    float k = 4.5 / max(uAtmosphereDistance, 1.0);
    float atmosphereFactor = 1.0 - exp(-pow(dist * k, 2.0));
    atmosphereFactor = clamp(atmosphereFactor, 0.0, 1.0);

    // Super-rain haze: distant objects are progressively blurred by mixing
    // them into the atmosphere color, with depth-scaled animated mist that
    // smears detail the farther away (and the heavier the rain) it is.
    if (uRainBlur > 0.0) {
        float depthN = clamp(dist / uAtmosphereDistance, 0.0, 1.0);
        float blur = smoothstep(0.2, 1.0, depthN) * uRainBlur;
        float mist = fbm(fragWorldPos.xz * 0.15 + uTime * 0.05)
                   + fbm(fragWorldPos.xz * 0.6 - uTime * 0.10) * 0.6;
        blur = clamp(blur + blur * mist * 0.25, 0.0, 1.0);
        atmosphereFactor = max(atmosphereFactor, blur * 0.92);
    }

    // Volumetric fog: noise-modulated exponential fog that starts at uFogStart
    // distance and fades to uFogColor. When uFogDensity is 0 this is a no-op.
    float fogFactor = 0.0;
    if (uFogDensity > 0.0) {
        float fogDist = max(0.0, dist - uFogStart);
        // Multi-octave noise for wispy, uneven fog density
        float fogNoise = fbm(fragWorldPos.xz * 0.025 + uTime * 0.015)
                       + fbm(fragWorldPos.xz * 0.08 - uTime * 0.025) * 0.5;
        fogNoise = fogNoise * 0.33 + 0.85;
        fogFactor = 1.0 - exp(-fogDist * uFogDensity * fogNoise);
        fogFactor = clamp(fogFactor, 0.0, 1.0);
    }

    // Aerial perspective may only lighten the scene toward the sky tint, never
    // darken it. Blend in gamma space so daytime atmosphere brightens rather
    // than crushes the already-lit world. Clamp the atmosphere target to never
    // be darker than the current lit color on any channel.
    vec3 litGamma = pow(color, vec3(1.0 / 2.2));
    vec3 atmosphereGamma = pow(uAtmosphereColor.rgb, vec3(1.0 / 2.2));
    atmosphereGamma = max(atmosphereGamma, litGamma);
    color = mix(litGamma, atmosphereGamma, atmosphereFactor);

    // Fog applied after aerial perspective in gamma space
    if (fogFactor > 0.0) {
        vec3 fogGamma = pow(uFogColor, vec3(1.0 / 2.2));
        color = mix(color, fogGamma, fogFactor);
    }

    bool isWater = fragColor.b > 0.8 && fragColor.r < 0.3 && fragColor.g < 0.5;
    bool isLava = fragColor.r > 0.7 && fragColor.g < 0.5 && fragColor.b < 0.3;

    float alpha;
    if (isWater) {
        vec2 waterUV = fragWorldPos.xz;
        float waterDepth = fragAO * fragAO;

        // -- Noise Texture Layer 1: large slow waves --
        vec2 uv1 = waterUV * 0.7 + vec2(uTime * 0.025, uTime * 0.012);
        float n1c = fbm(uv1);
        float n1x = fbm(uv1 + vec2(0.01, 0.0));
        float n1z = fbm(uv1 + vec2(0.0, 0.01));
        vec3 bump1 = normalize(vec3((n1c - n1x) * 5.0, 1.0, (n1c - n1z) * 5.0));

        // -- Noise Texture Layer 2: small fast ripples --
        vec2 uv2 = waterUV * 2.2 + vec2(-uTime * 0.05, uTime * 0.035);
        float n2c = fbm(uv2);
        float n2x = fbm(uv2 + vec2(0.01, 0.0));
        float n2z = fbm(uv2 + vec2(0.0, 0.01));
        vec3 bump2 = normalize(vec3((n2c - n2x) * 3.0, 1.0, (n2c - n2z) * 3.0));

        // -- Mix RGB: combine bump layers --
        vec3 mixedBump = normalize(mix(bump1, bump2, 0.5));
        vec3 waveNormal = normalize(fragNormal + vec3(mixedBump.x, 0.0, mixedBump.z));

        // -- Water Color --
        float colorVar = fbm(waterUV * 0.1 + 42.0);
        vec3 deepColor = mix(vec3(0.01, 0.06, 0.20), vec3(0.04, 0.12, 0.30), colorVar);
        vec3 shallowColor = mix(vec3(0.10, 0.42, 0.78), vec3(0.18, 0.55, 0.88), colorVar);
        vec3 waterColor = mix(shallowColor, deepColor, waterDepth);

        // -- Caustic Pattern on Surface --
        float caustic1 = causticNoise(waterUV, uTime);
        float caustic2 = causticNoise(waterUV * 1.3 + 42.0, uTime * 0.8);
        float causticPattern = (caustic1 + caustic2) * 0.5;
        causticPattern = smoothstep(0.25, 0.75, causticPattern);
        vec3 causticColor = mix(vec3(0.15, 0.55, 0.90), vec3(0.35, 0.75, 1.0), causticPattern);
        waterColor = mix(waterColor, causticColor, (1.0 - waterDepth) * 0.35);

        float wavePattern = fbm(waterUV * 1.5 + uTime * 0.12);
        waterColor = mix(waterColor, waterColor * 1.25, wavePattern * 0.2);

        // -- Reflection (Fresnel) --
        vec3 viewDir = normalize(-viewPos);
        float fresnel = pow(1.0 - max(dot(viewDir, waveNormal), 0.0), 4.0);
        fresnel = clamp(fresnel, 0.0, 1.0);
        vec3 skyReflection = mix(uAtmosphereColor.rgb * 1.1, uAtmosphereColor.rgb * 1.3, fresnel);
        waterColor = mix(waterColor, skyReflection, fresnel * 0.55);

        // -- Specular --
        vec3 halfDir = normalize(lightDir + viewDir);
        float specSharp = pow(max(dot(waveNormal, halfDir), 0.0), 128.0) * 0.6;
        float specWide = pow(max(dot(waveNormal, halfDir), 0.0), 32.0) * 0.2;
        float specGlitter = pow(max(dot(waveNormal, halfDir), 0.0), 256.0)
                           * step(0.96, noise(waterUV * 15.0 + uTime)) * 1.0;

        // -- Edge Foam (only at block borders adjacent to solid blocks) --
        float faceX = fract(fragWorldPos.x);
        float faceZ = fract(fragWorldPos.z);

        float foamDetail = fbm(waterUV * 8.0 - uTime * 0.1);
        float edgeWidth = 0.2;

        float proxLeft = 1.0 - smoothstep(0.0, edgeWidth, faceX);
        float proxRight = 1.0 - smoothstep(0.0, edgeWidth, 1.0 - faceX);
        float proxFront = 1.0 - smoothstep(0.0, edgeWidth, faceZ);
        float proxBack = 1.0 - smoothstep(0.0, edgeWidth, 1.0 - faceZ);

        float edgeFoam = 0.0;
        edgeFoam = max(edgeFoam, proxLeft * fragUV.x * fragUV.x);
        edgeFoam = max(edgeFoam, proxRight * fragUV.x * fragUV.x);
        edgeFoam = max(edgeFoam, proxFront * fragUV.y * fragUV.y);
        edgeFoam = max(edgeFoam, proxBack * fragUV.y * fragUV.y);

        edgeFoam *= smoothstep(0.25, 0.65, foamDetail);

        // -- Surface Foam (FBM Noise) --
        vec2 foamUV1 = waterUV * 3.0 + vec2(uTime * 0.03, -uTime * 0.02);
        vec2 foamUV2 = (waterUV + vec2(5.3, 2.7)) * 2.5 + vec2(-uTime * 0.025, uTime * 0.015);
        float foam1 = fbm(foamUV1);
        float foam2 = fbm(foamUV2);
        float foamMask = (foam1 + foam2) * 0.5;
        foamMask = smoothstep(0.35, 0.7, foamMask);
        float causticFoamMod = causticNoise(waterUV * 2.0, uTime * 1.2);
        foamMask *= 0.7 + causticFoamMod * 0.6;
        float depthFoam = foamMask * 0.35 * (1.0 - waterDepth);

        float totalFoam = clamp(edgeFoam * 0.75 + depthFoam, 0.0, 1.0);
        vec3 foamColor = vec3(0.85, 0.92, 0.98);

        // -- Composite --
        vec3 finalColor = waterColor * lighting;
        finalColor += (specSharp + specWide + specGlitter) * lighting * (1.0 - waterDepth * 0.5);
        finalColor = mix(finalColor, foamColor * lighting, totalFoam * 0.7);

        vec3 waterGamma = pow(finalColor, vec3(1.0 / 2.2));
        vec3 waterAtmosphereGamma = max(pow(uAtmosphereColor.rgb, vec3(1.0 / 2.2)), waterGamma);
        finalColor = mix(waterGamma, waterAtmosphereGamma, atmosphereFactor);

        if (fogFactor > 0.0) {
            vec3 fogGamma = pow(uFogColor, vec3(1.0 / 2.2));
            finalColor = mix(finalColor, fogGamma, fogFactor);
        }

        float shallowAlpha = 0.35 + fresnel * 0.3;
        float deepAlpha = 0.93;
        alpha = mix(shallowAlpha, deepAlpha, waterDepth);
        alpha = clamp(alpha, 0.25, 0.95);
        alpha += totalFoam * 0.3;
        alpha = clamp(alpha, 0.0, 1.0);

        color = finalColor;
    } else if (isLava) {
        vec2 lavaUV = fragWorldPos.xz;
        float t = uTime;

        // Slow rolling flow built from layered fbm.
        float flow1 = fbm(lavaUV * 0.6 + vec2(t * 0.05, t * 0.03));
        float flow2 = fbm(lavaUV * 1.7 - vec2(t * 0.08, t * 0.04));
        float flow = flow1 * 0.6 + flow2 * 0.4;

        // Hot cracks: bright veins where a high-frequency pattern dips low.
        float cracks = fbm(lavaUV * 3.1 + vec2(-t * 0.12, t * 0.07));
        float vein = smoothstep(0.45, 0.62, 1.0 - abs(cracks - 0.5) * 2.0);

        // Crust: darker cooled rock where flow is low, glowing where flow is high.
        float heat = clamp(flow * 0.7 + vein * 0.6, 0.0, 1.0);

        vec3 coolColor = vec3(0.25, 0.06, 0.02);
        vec3 hotColor = vec3(1.0, 0.55, 0.12);
        vec3 emberColor = vec3(1.0, 0.85, 0.35);

        vec3 lavaColor = mix(coolColor, hotColor, heat);
        lavaColor = mix(lavaColor, emberColor, vein * 0.8);

        // Emissive: lava ignores scene lighting and glows on its own.
        float glow = 0.6 + heat * 0.9;
        vec3 finalColor = lavaColor * glow;

        // Slight pulsing.
        finalColor *= 0.92 + 0.08 * sin(t * 1.3 + fragWorldPos.x * 0.5 + fragWorldPos.z * 0.5);

        // Aerial perspective applied in gamma space like the rest of the scene.
        vec3 lavaGamma = pow(finalColor, vec3(1.0 / 2.2));
        vec3 lavaAtmosphereGamma = max(pow(uAtmosphereColor.rgb, vec3(1.0 / 2.2)), lavaGamma);
        finalColor = mix(lavaGamma, lavaAtmosphereGamma, atmosphereFactor);

        if (fogFactor > 0.0) {
            vec3 fogGamma = pow(uFogColor, vec3(1.0 / 2.2));
            finalColor = mix(finalColor, fogGamma, fogFactor);
        }

        color = finalColor;
        alpha = 1.0;
    } else {
        alpha = texColor.a;
    }

    if (uIsOpaque == 1) {
        if (alpha < 0.99) discard;
        outColor = vec4(applySaturation(color, uSaturation), 1.0);
    } else {
        if (alpha >= 0.99) discard;
        if (alpha < 0.02) discard;
        outColor = vec4(applySaturation(color, uSaturation), alpha);
    }
}
