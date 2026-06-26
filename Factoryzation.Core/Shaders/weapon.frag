#version 330 core

in vec2 fragUV;
in vec3 fragNormal;
in vec3 fragWorldPos;

uniform sampler2D uTexture;
uniform vec3 uLightDir;

out vec4 outColor;

void main() {
    vec4 texColor = texture(uTexture, fragUV);

    vec3 normal = normalize(fragNormal);
    vec3 lightDir = normalize(uLightDir);

    float ambient = 0.5;
    float diffuse = max(dot(normal, lightDir), 0.0) * 0.5;
    float lighting = ambient + diffuse;

    vec3 color = texColor.rgb * lighting;
    outColor = vec4(color, texColor.a);
}
