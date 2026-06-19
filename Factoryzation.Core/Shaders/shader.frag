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

        float scale = 4.0;
        vec2 uv1 = waterUV * scale;
        vec2 uv2 = (waterUV + vec2(5.3, 2.7)) * scale * 0.8;

        float secondDist1;
        float d1 = voronoi(uv1, secondDist1);
        float edge1 = smoothstep(0.0, 0.12, secondDist1 - d1);

        float secondDist2;
        float d2 = voronoi(uv2, secondDist2);
        float edge2 = smoothstep(0.0, 0.10, secondDist2 - d2);

        float zoneNoise = fbm(waterUV * 0.06);
        float zoneNoise2 = fbm(waterUV * 0.09 + 50.0);

        vec3 deepColorA = vec3(0.02, 0.08, 0.25);
        vec3 deepColorB = vec3(0.04, 0.12, 0.32);
        vec3 shallowColorA = vec3(0.15, 0.50, 0.85);
        vec3 shallowColorB = vec3(0.22, 0.60, 0.92);
        vec3 lineColorDark = vec3(0.04, 0.10, 0.22);
        vec3 lineColor = vec3(0.15, 0.40, 0.70);

        vec3 deepColor = mix(deepColorA, deepColorB, zoneNoise);
        vec3 shallowColor = mix(shallowColorA, shallowColorB, zoneNoise2);

        float waveDetail = fbm(waterUV * 3.0 + uTime * 0.2);

        vec3 waterColor = mix(shallowColor, deepColor, waterDepth);
        waterColor = mix(waterColor, waterColor * 0.6, waveDetail * 0.3);
        waterColor = mix(lineColorDark, waterColor, edge1);
        waterColor = mix(waterColor, lineColor * 0.7, (1.0 - edge2) * 0.25);

        vec3 viewDir = normalize(-viewPos);
        vec3 waveNormal = normalize(fragNormal + vec3((1.0 - edge1) * 0.3, 0.0, (1.0 - edge2) * 0.3));
        float fresnel = pow(1.0 - max(dot(viewDir, waveNormal), 0.0), 4.0);
        fresnel = clamp(fresnel, 0.0, 1.0);
        vec3 fresnelColor = mix(vec3(0.4, 0.7, 0.92), vec3(0.6, 0.82, 1.0), zoneNoise);
        waterColor = mix(waterColor, fresnelColor, fresnel * 0.5);

        vec3 halfDir = normalize(lightDir + viewDir);
        float specSharp = pow(max(dot(waveNormal, halfDir), 0.0), 128.0) * 0.7;
        float specWide = pow(max(dot(waveNormal, halfDir), 0.0), 32.0) * 0.25;
        float specGlitter = pow(max(dot(waveNormal, halfDir), 0.0), 256.0) * step(0.96, noise(waterUV * 18.0 + uTime)) * 1.2;

        float foamMask = 1.0 - edge1;
        float foamSpots = smoothstep(0.6, 0.8, fbm(waterUV * 6.0 - uTime * 0.12));
        float foam = (foamMask * 0.4 + foamSpots * 0.5) * (1.0 - waterDepth);
        vec3 foamColor = mix(vec3(0.78, 0.88, 0.95), vec3(0.95, 0.97, 1.0), noise(waterUV * 10.0));

        vec3 finalColor = waterColor * lighting;
        finalColor += (specSharp + specWide + specGlitter) * vec3(1.0, 1.0, 1.0) * (1.0 - waterDepth * 0.6);
        finalColor = mix(finalColor, foamColor, clamp(foam, 0.0, 1.0) * 0.6);

        finalColor = mix(finalColor, uFogColor.rgb, fogFactor);
        finalColor = pow(finalColor, vec3(1.0 / 2.2));

        float shallowAlpha = 0.30 + fresnel * 0.25;
        float deepAlpha = 0.92;
        alpha = mix(shallowAlpha, deepAlpha, waterDepth);
        alpha = clamp(alpha, 0.25, 0.95);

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
