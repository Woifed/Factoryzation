#version 330 core

in vec2 fragUV;
in float fragFace;

uniform sampler2D uAtlas;
uniform float uAlpha;

out vec4 outColor;

void main() {
    vec4 texColor = texture(uAtlas, fragUV);
    float lighting;
    if (fragFace > 1.5)
        lighting = 1.0;
    else if (fragFace > 0.5)
        lighting = 0.75;
    else
        lighting = 0.55;
    outColor = vec4(texColor.rgb * lighting, texColor.a * uAlpha);
}
