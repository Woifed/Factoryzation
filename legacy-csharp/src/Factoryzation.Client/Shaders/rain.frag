#version 410 core

in float vDist;
in vec3 vWorldPos;
out vec4 fragColor;

uniform vec3 uColor;
uniform float uAlpha;
uniform float uAtmosphereDistance;
uniform float uBoxSize;
uniform vec3 uBoxMin;
uniform sampler2D uHeightTex;

void main()
{
    // Heightmap collision: discard the fragment if it has dropped below the
    // topmost solid surface of its (x,z) column (terrain / canopy / roof).
    vec2 uv = vec2(
        (vWorldPos.x - uBoxMin.x) / uBoxSize,
        (vWorldPos.z - uBoxMin.z) / uBoxSize);
    if (uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0)
    {
        float surfaceY = texture(uHeightTex, uv).r;
        // +1.0 so rain disappears at the top face of the surface block.
        if (vWorldPos.y < surfaceY + 1.0)
            discard;
    }

    float fade = 1.0 - clamp(vDist / uAtmosphereDistance, 0.0, 1.0);
    float alpha = uAlpha * fade;
    fragColor = vec4(uColor, alpha);
}
