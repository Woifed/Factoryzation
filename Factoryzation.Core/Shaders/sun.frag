#version 410 core

in vec2 vUV;
out vec4 fragColor;

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uSunDir;
uniform vec3 uSkyColor;
uniform vec3 uSunsetColor;
uniform vec3 uZenithColor;
uniform float uDayFactor;

void main()
{
    vec2 ndc = vUV * 2.0 - 1.0;
    vec3 rayDir = normalize(vec3(
        ndc.x / uProjection[0][0],
        ndc.y / uProjection[1][1],
        -1.0
    ));

    vec3 sunDirView = normalize((uView * vec4(uSunDir, 0.0)).xyz);
    float cosAngle = dot(rayDir, sunDirView);

    float sunDist = 1.0 - max(cosAngle, 0.0);
    float gradientStrength = smoothstep(0.4, -0.05, uSunDir.y);
    float gradientFactor = smoothstep(0.0, 1.0, sunDist) * gradientStrength;

    vec3 skyColor = mix(uSkyColor, uSunsetColor, min(gradientFactor * 2.0, 1.0));
    skyColor = mix(skyColor, uZenithColor, max(gradientFactor * 2.0 - 1.0, 0.0));

    float sunVisibility = smoothstep(-0.1, 0.15, uSunDir.y);
    float sunDisk = smoothstep(0.9996, 0.9998, cosAngle) * sunVisibility;
    float innerGlow = pow(max(0.0, cosAngle), 1024.0) * 1.5 * sunVisibility;
    float outerAngle = max(0.0, cosAngle);
    float outerGlow = exp(-pow(1.0 - outerAngle, 2.0) * 48.0) * 0.10 * sunVisibility;
    float dawnFade = smoothstep(-0.05, 0.12, uSunDir.y);
    outerGlow *= dawnFade;

    vec3 sunCore = vec3(1.0, 0.98, 0.92);
    vec3 sunHalo = vec3(1.0, 0.9, 0.7);

    vec3 color = skyColor;
    color += sunHalo * outerGlow;
    color += sunCore * innerGlow;
    color = mix(color, sunCore, sunDisk);

    vec3 moonColor = vec3(0.6, 0.65, 0.75);
    float moonGlow = pow(max(0.0, cosAngle), 64.0) * 0.08 * (1.0 - sunVisibility);
    color += moonColor * moonGlow;

    fragColor = vec4(color, 1.0);
}
