#version 330 core

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec2 inUV;
layout(location = 2) in vec3 inNormal;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;

out vec2 fragUV;
out vec3 fragNormal;
out vec3 fragWorldPos;

void main() {
    vec4 worldPos = uModel * vec4(inPosition, 1.0);
    gl_Position = uProjection * uView * worldPos;

    fragUV = inUV;
    fragNormal = mat3(uModel) * inNormal;
    fragWorldPos = worldPos.xyz;
}
