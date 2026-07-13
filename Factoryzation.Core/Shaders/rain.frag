#version 410 core

in float vDist;
in vec3 vWorldPos;
out vec4 fragColor;

uniform vec3 uColor;
uniform float uAlpha;
uniform float uFogDistance;
uniform float uBoxSize;
uniform vec3 uBoxMin;
uniform sampler3D uVoxelTex;

void main()
{
    // Collision: discard the fragment if it is inside a solid block or under a
    // roof (the occlusion volume stores 1 for any voxel not open to the sky).
    vec3 uvw = (vWorldPos - uBoxMin) / uBoxSize;
    if (uvw.x >= 0.0 && uvw.x <= 1.0 && uvw.y >= 0.0 && uvw.y <= 1.0 && uvw.z >= 0.0 && uvw.z <= 1.0)
    {
        float blocked = texture(uVoxelTex, uvw).r;
        if (blocked > 0.5)
            discard;
    }

    float fade = 1.0 - clamp(vDist / uFogDistance, 0.0, 1.0);
    float alpha = uAlpha * fade;
    fragColor = vec4(uColor, alpha);
}
