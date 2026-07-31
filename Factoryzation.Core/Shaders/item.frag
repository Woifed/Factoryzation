#version 330 core

in vec2 fragUv;
in vec3 fragNormal;

uniform sampler2D uTexture;
uniform int uGlow;

out vec4 outColor;

void main() {
    vec4 texColor = texture(uTexture, fragUv);
    if (texColor.a < 0.1) discard;

    if (uGlow != 0) {
        // Self-illuminated model (e.g. lantern): full texture color plus a
        // warm emission boost so it visibly glows regardless of scene light.
        vec3 glow = texColor.rgb * 1.2 + vec3(0.35, 0.22, 0.08);
        outColor = vec4(glow, texColor.a);
        return;
    }

    vec3 lightDir = normalize(vec3(0.3, 1.0, 0.5));
    float diff = max(dot(fragNormal, lightDir), 0.0);
    float ambient = 0.4;
    float light = ambient + diff * 0.6;

    outColor = vec4(texColor.rgb * light, texColor.a);
}
