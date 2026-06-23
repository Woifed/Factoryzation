#version 330 core

in vec2 fragUv;
in vec3 fragNormal;

uniform sampler2D uTexture;

out vec4 outColor;

void main() {
    vec3 lightDir = normalize(vec3(0.3, 1.0, 0.5));
    float diff = max(dot(fragNormal, lightDir), 0.0);
    float ambient = 0.4;
    float light = ambient + diff * 0.6;

    vec4 texColor = texture(uTexture, fragUv);
    if (texColor.a < 0.1) discard;

    outColor = vec4(texColor.rgb * light, texColor.a);
}
