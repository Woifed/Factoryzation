#version 330 core

in vec2 fragUv;
in vec4 fragColor;
out vec4 outColor;

uniform sampler2D uFont;

void main() {
    float a = texture(uFont, fragUv).r;
    outColor = vec4(fragColor.rgb, fragColor.a * a);
}
