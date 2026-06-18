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

out vec4 outColor;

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

    float alpha = texColor.a;
    if (fragColor.b > 0.8 && fragColor.r < 0.3 && fragColor.g < 0.5) {
        alpha = 0.7;
    }

    if (alpha < 0.02) discard;

    outColor = vec4(color, alpha);
}
