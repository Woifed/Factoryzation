#version 330 core

layout(location = 0) in vec3 inPosition;
layout(location = 1) in vec3 inNormal;
layout(location = 2) in vec3 inColor;
layout(location = 3) in float inAO;
layout(location = 4) in vec2 inUV;

uniform mat4 uModel;
uniform mat4 uView;
uniform mat4 uProjection;
uniform vec4 uLightDir;
uniform vec4 uFogColor;
uniform float uFogDistance;

out vec3 fragColor;
out vec3 fragNormal;
out float fragAO;
out vec3 fragWorldPos;
out vec2 fragUV;

void main() {
    vec4 worldPos = uModel * vec4(inPosition, 1.0);
    gl_Position = uProjection * uView * worldPos;

    fragColor = inColor;
    fragNormal = mat3(uModel) * inNormal;
    fragAO = inAO;
    fragWorldPos = worldPos.xyz;
    fragUV = inUV;
}
