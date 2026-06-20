#version 330 core

in vec3 fragColor;
in vec3 fragNormal;
in float fragAO;
in vec3 fragWorldPos;
in vec2 fragUV;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec4 uLightDir;
uniform vec4 uFogColor;
uniform float uFogDistance;
uniform sampler2D uAtlas;
uniform int uIsOpaque;
uniform float uTime;

out vec4 outColor;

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

vec2 random2(vec2 st) {
    st = vec2(dot(st, vec2(127.1, 311.7)), dot(st, vec2(269.5, 183.3)));
    return fract(sin(st) * 43758.5453123);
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

float voronoi(vec2 uv, out float outSecondDist) {
    vec2 i_uv = floor(uv);
    vec2 f_uv = fract(uv);
    float min_dist = 1.0;
    float second_dist = 1.0;
    for (int x = -1; x <= 1; x++) {
        for (int y = -1; y <= 1; y++) {
            vec2 neighbor = vec2(float(x), float(y));
            vec2 point = random2(i_uv + neighbor);
            point = 0.5 + 0.5 * sin(uTime * 0.4 + 6.2831 * point);
            vec2 diff = neighbor + point - f_uv;
            float dist = length(diff);
            if (dist < min_dist) {
                second_dist = min_dist;
                min_dist = dist;
            } else if (dist < second_dist) {
                second_dist = dist;
            }
        }
    }
    outSecondDist = second_dist;
    return min_dist;
}

void main() {
    vec4 texColor = texture(uAtlas, fragUV);

    vec3 normal = normalize(fragNormal);
    vec3 lightDir = normalize(uLightDir.xyz);

    float ambient = 0.4;
    float diffuse = max(dot(normal, lightDir), 0.0) * 0.6;
    float lighting = ambient + diffuse;

    vec3 color = (texColor.rgb * fragColor) * lighting;
    color *= fragAO;

    vec3 viewPos = (uView * vec4(fragWorldPos, 1.0)).xyz;
    float dist = length(viewPos);
    float fogFactor = clamp(dist / uFogDistance, 0.0, 1.0);
    fogFactor = fogFactor * fogFactor;

    color = mix(color, uFogColor.rgb, fogFactor);
    color = pow(color, vec3(1.0 / 2.2));

    bool isWater = fragColor.b > 0.8 && fragColor.r < 0.3 && fragColor.g < 0.5;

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
        vec3 skyReflection = mix(vec3(0.4, 0.65, 0.9), vec3(0.6, 0.82, 1.0), fresnel);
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

        // -- Surface Foam (Voronoi + Caustic Interference) --
        vec2 foamUV1 = waterUV * 4.0;
        vec2 foamUV2 = (waterUV + vec2(5.3, 2.7)) * 3.2;
        float sd1;
        float d1 = voronoi(foamUV1, sd1);
        float edge1 = smoothstep(0.0, 0.12, sd1 - d1);
        float foamMask = 1.0 - edge1;
        float causticFoamMod = causticNoise(waterUV * 2.0, uTime * 1.2);
        foamMask *= 0.7 + causticFoamMod * 0.6;
        float depthFoam = foamMask * 0.35 * (1.0 - waterDepth);

        float totalFoam = clamp(edgeFoam * 0.75 + depthFoam, 0.0, 1.0);
        vec3 foamColor = vec3(0.85, 0.92, 0.98);

        // -- Composite --
        vec3 finalColor = waterColor * lighting;
        finalColor += (specSharp + specWide + specGlitter) * vec3(1.0) * (1.0 - waterDepth * 0.5);
        finalColor = mix(finalColor, foamColor, totalFoam * 0.7);

        finalColor = mix(finalColor, uFogColor.rgb, fogFactor);
        finalColor = pow(finalColor, vec3(1.0 / 2.2));

        float shallowAlpha = 0.35 + fresnel * 0.3;
        float deepAlpha = 0.93;
        alpha = mix(shallowAlpha, deepAlpha, waterDepth);
        alpha = clamp(alpha, 0.25, 0.95);
        alpha += totalFoam * 0.3;
        alpha = clamp(alpha, 0.0, 1.0);

        color = finalColor;
    } else {
        alpha = texColor.a;
    }

    if (uIsOpaque == 1) {
        if (alpha < 0.99) discard;
        outColor = vec4(color, 1.0);
    } else {
        if (alpha >= 0.99) discard;
        if (alpha < 0.02) discard;
        outColor = vec4(color, alpha);
    }
}
