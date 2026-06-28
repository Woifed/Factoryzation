#version 410 core

in vec2 vUV;
out vec4 fragColor;

uniform float uIntensity;
uniform float uAspect;

void main()
{
    vec2 center = vUV - 0.5;
    center.x *= uAspect;
    float dist = length(center);

    float spread = mix(12.0, 0.6, uIntensity);
    float glow = exp(-dist * spread) * 0.5;
    float core = exp(-dist * 15.0) * 1.0;

    float alpha = (glow + core) * uIntensity * 1.0;
    vec3 color = vec3(0.6, 0.6, 0.6);

    fragColor = vec4(color * alpha, alpha);
}
