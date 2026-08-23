#version 330 core

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec2 inUv;

uniform mat4 uView;
uniform mat4 uProjection;
uniform mat4 uModel;

out vec2 fragUv;
out vec3 fragNormal;

void main() {
    vec4 worldPos = uModel * vec4(inPosition, 1.0);
    gl_Position = uProjection * uView * worldPos;
    fragUv = inUv;
    fragNormal = mat3(transpose(inverse(uModel))) * inNormal;
}
