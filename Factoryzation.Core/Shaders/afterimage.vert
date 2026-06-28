#version 410 core

layout(location = 0) in vec2 inPosition;

out vec2 vUV;

void main()
{
    vUV = inPosition * 0.5 + 0.5;
    gl_Position = vec4(inPosition, 0.9999, 1.0);
}
