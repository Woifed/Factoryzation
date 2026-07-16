#version 330 core

layout(location = 0) in vec3 inPosition;

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uOffset;
uniform vec3 uScale;

void main() {
    vec3 pos = inPosition * uScale + uOffset;
    gl_Position = uProjection * uView * vec4(pos, 1.0);
}
