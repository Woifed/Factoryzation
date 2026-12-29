#version 410 core

layout(location = 0) in vec3 inSeed;   // random position in [0,1]^3
layout(location = 1) in float inEnd;  // 0.0 = top, 1.0 = bottom of streak

uniform mat4 uView;
uniform mat4 uProjection;
uniform vec3 uCamCenter;
uniform float uBoxSize;
uniform vec3 uBoxMin;      // world-space min corner of the rain box
uniform float uFall;       // accumulated vertical fall distance (integrated on CPU)
uniform float uStreak;
uniform float uSpeed;      // current fall speed - used to orient the streak
uniform vec2 uWind;        // current horizontal wind velocity (x, z)
uniform vec2 uWindOffset;  // accumulated wind drift (integrated on CPU)
uniform float uDensity;    // 0..1 fraction of drops that are visible

out float vDist;
out vec3 vWorldPos;

float hash(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

void main()
{
    // Variable density: randomly hide a fraction of the drops. Both endpoints
    // of a streak share the same seed, so the whole streak is discarded.
    float r = hash(inSeed.xz);
    if (r > uDensity)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0); // outside clip space -> culled
        vDist = 0.0;
        return;
    }

    float x = uCamCenter.x + (inSeed.x - 0.5) * uBoxSize;
    float z = uCamCenter.z + (inSeed.z - 0.5) * uBoxSize;

    // Falling: wrap vertically so the field stays centred on the camera.
    float yLocal = inSeed.y * uBoxSize - uFall;
    float yTop = uCamCenter.y + mod(yLocal, uBoxSize) - uBoxSize * 0.5;

    // The whole rain field drifts with the wind. Wrap it inside the box so it
    // stays continuous and bounded around the camera.
    x += uWindOffset.x;
    z += uWindOffset.y;
    x = uCamCenter.x + mod(x - uCamCenter.x + uBoxSize * 0.5, uBoxSize) - uBoxSize * 0.5;
    z = uCamCenter.z + mod(z - uCamCenter.z + uBoxSize * 0.5, uBoxSize) - uBoxSize * 0.5;

    // The streak points exactly along the drop's velocity (gravity + wind), so
    // the rain falls diagonally when there is wind and the streak always aligns
    // with the direction the drops actually travel.
    vec3 dir = normalize(vec3(uWind.x, -uSpeed, uWind.y));
    vec3 worldPos = vec3(x, yTop, z) + dir * (inEnd * uStreak);

    vWorldPos = worldPos;

    vec4 viewPos = uView * vec4(worldPos, 1.0);
    // Distance is measured in world space from the camera centre so rain fade
    // depends only on where the player stands, never on where they look.
    vDist = length(worldPos - uCamCenter);

    gl_Position = uProjection * viewPos;
}
