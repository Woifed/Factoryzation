#version 330 core

out vec4 outColor;

uniform vec4 uColor;
uniform float uAlpha;

void main() {
    outColor = vec4(uColor.rgb, uColor.a * uAlpha);
}
