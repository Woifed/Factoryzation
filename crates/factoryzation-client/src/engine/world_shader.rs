use std::cell::RefCell;

use bytemuck::{Pod, Zeroable};
use glam::{Mat4, Vec3};

/// Дырка от выстрела (C#: `uHolePos[64]` + `uHoleNormal` + `uHoleAge[64]`).
#[derive(Clone, Copy)]
pub struct HoleData {
    pub pos: Vec3,
    pub normal: Vec3,
    pub age: f32,
}

/// Uniform-блок world-шейдера (C#: десятки отдельных `SetUniform*` в
/// `WorldShader`). Раскладка вручную согласована с WGSL ниже: vec3 всегда
/// паруется со скаляром (группа 16 байт), массивы vec3 хранятся как
/// `[f32; 4]` (stride 16 — как `array<vec3<f32>>` в WGSL).
#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct WorldUniform {
    view: [[f32; 4]; 4],
    projection: [[f32; 4]; 4],
    /// Мировая матрица. В основном батч-рендерерах модель запекается в
    /// вершины (`bake_model_matrix`), здесь — единичная.
    model: [[f32; 4]; 4],
    light_dir: [f32; 3],
    atmosphere_distance: f32,
    atmosphere_color: [f32; 3],
    time: f32,
    camera_pos: [f32; 3],
    /// 1 = непрозрачный проход (влияет на выбор текстуры в шейдере).
    is_opaque: u32,
    ambient: f32,
    diffuse: f32,
    rain_blur: f32,
    hole_count: u32,
    saturation: f32,
    fog_density: f32,
    fog_start: f32,
    point_light_count: u32,
    fog_color: [f32; 3],
    _pad0: f32,
    hole_pos: [[f32; 4]; 64],
    hole_age: [[f32; 4]; 64],
    hole_normal: [[f32; 4]; 64],
    point_light_pos: [[f32; 4]; 16],
    point_light_radius: [[f32; 4]; 16],
    point_light_color: [[f32; 4]; 16],
}

impl Default for WorldUniform {
    fn default() -> Self {
        Self {
            view: Mat4::IDENTITY.to_cols_array_2d(),
            projection: Mat4::IDENTITY.to_cols_array_2d(),
            model: Mat4::IDENTITY.to_cols_array_2d(),
            light_dir: [0.0, 1.0, 0.0],
            atmosphere_distance: 1.0,
            atmosphere_color: [0.5, 0.7, 1.0],
            time: 0.0,
            camera_pos: [0.0; 3],
            is_opaque: 1,
            ambient: 0.3,
            diffuse: 0.5,
            rain_blur: 0.0,
            hole_count: 0,
            saturation: 1.0,
            fog_density: 0.0,
            fog_start: 0.0,
            point_light_count: 0,
            fog_color: [0.0; 3],
            _pad0: 0.0,
            hole_pos: [[0.0; 4]; 64],
            hole_age: [[0.0; 4]; 64],
            hole_normal: [[0.0; 4]; 64],
            point_light_pos: [[0.0; 4]; 16],
            point_light_radius: [[0.0; 4]; 16],
            point_light_color: [[0.0; 4]; 16],
        }
    }
}

/// Uniform-обёртка world-шейдера (аналог `WorldShader : ShaderProgram` из
/// C#, `Shaders/shader.vert`/`shader.frag`): атлас + автономная текстура
/// модели, освещение, атмосфера, туман, насыщенность, дыры от пуль и
/// точечные источники света.
///
/// Bind-группы:
/// group0 — uniform `WorldUniform`;
/// group1 — текстуры: 0 = атлас, 1 = текстура модели, 2 = сэмплер.
pub struct WorldShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    texture_bind_group_layout: wgpu::BindGroupLayout,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
    /// Отдельный uniform-буфер для прозрачного прохода (`is_opaque = 0`).
    /// `queue.write_buffer` выполняется до submit, поэтому один буфер не
    /// может иметь разные значения в opaque- и transparent-pass'ах одного
    /// кадра — нужен отдельный буфер/bind group.
    uniform_buf_transparent: wgpu::Buffer,
    bind_group_transparent: wgpu::BindGroup,
    /// Кэш uniform-блока: правки накапливаются и сбрасываются одной
    /// записью (`queue.write_buffer` внутри pass'а применяется до
    /// submit — поэлементные записи между draw не работали бы).
    state: RefCell<WorldUniform>,
}

impl WorldShader {
    /// WGSL-порт `shader.vert` + `shader.frag`.
    pub const WGSL: &'static str = r#"
struct WorldUniform {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    model: mat4x4<f32>,
    light_dir: vec3<f32>,
    atmosphere_distance: f32,
    atmosphere_color: vec3<f32>,
    time: f32,
    camera_pos: vec3<f32>,
    is_opaque: u32,
    ambient: f32,
    diffuse: f32,
    rain_blur: f32,
    hole_count: u32,
    saturation: f32,
    fog_density: f32,
    fog_start: f32,
    point_light_count: u32,
    fog_color: vec3<f32>,
    _pad0: f32,
    hole_pos: array<vec4<f32>, 64>,
    hole_age: array<vec4<f32>, 64>,
    hole_normal: array<vec4<f32>, 64>,
    point_light_pos: array<vec4<f32>, 16>,
    point_light_radius: array<vec4<f32>, 16>,
    point_light_color: array<vec4<f32>, 16>,
};
@group(0) @binding(0) var<uniform> u: WorldUniform;

@group(1) @binding(0) var u_atlas: texture_2d<f32>;
@group(1) @binding(1) var u_model_tex: texture_2d<f32>;
@group(1) @binding(2) var u_sampler: sampler;

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec3<f32>,
    @location(3) ao: f32,
    @location(4) uv: vec2<f32>,
    @location(5) uv2: vec2<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) frag_color: vec3<f32>,
    @location(1) frag_normal: vec3<f32>,
    @location(2) frag_ao: f32,
    @location(3) frag_world_pos: vec3<f32>,
    @location(4) frag_uv: vec2<f32>,
    @location(5) frag_uv2: vec2<f32>,
};

fn hash21(p: vec2<f32>) -> f32 {
    return fract(sin(dot(p, vec2<f32>(127.1, 311.7))) * 43758.5453);
}

fn noise21(p: vec2<f32>) -> f32 {
    let i = floor(p);
    var f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    let a = hash21(i);
    let b = hash21(i + vec2<f32>(1.0, 0.0));
    let c = hash21(i + vec2<f32>(0.0, 1.0));
    let d = hash21(i + vec2<f32>(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

fn fbm4(p: vec2<f32>) -> f32 {
    var value = 0.0;
    var amplitude = 0.5;
    var frequency = 1.0;
    for (var i = 0; i < 4; i = i + 1) {
        value = value + noise21(p * frequency) * amplitude;
        amplitude = amplitude * 0.5;
        frequency = frequency * 2.0;
    }
    return value;
}

@vertex
fn vs_main(in: VsIn) -> VsOut {
    var pos = in.position;
    var normal = in.normal;

    let is_water = in.color.b > 0.8 && in.color.r < 0.3 && in.color.g < 0.5;
    let is_lava = in.color.r > 0.7 && in.color.g < 0.5 && in.color.b < 0.3;

    if (is_lava) {
        let world_pos_raw = u.model * vec4<f32>(pos, 1.0);
        let wxz = world_pos_raw.xz;

        let l1 = sin(wxz.x * 2.3 + u.time * 0.9) * 0.02;
        let l2 = sin(wxz.y * 2.9 - u.time * 0.7) * 0.015;
        let l3 = fbm4(wxz * 1.4 + vec2<f32>(u.time * 0.25)) * 0.03 - 0.015;
        var displacement = l1 + l2 + l3;
        displacement = clamp(displacement, -0.04, 0.06);
        pos.y = pos.y + displacement;

        let dx = cos(wxz.x * 2.3 + u.time * 0.9) * 2.3 * 0.02
               + cos(wxz.x * 1.4 + u.time * 0.25) * 1.4 * 0.03;
        let dz = cos(wxz.y * 2.9 - u.time * 0.7) * 2.9 * 0.015
               + cos(wxz.y * 1.4 + u.time * 0.25) * 1.4 * 0.03;
        normal = normalize(vec3<f32>(-dx, 1.0, -dz));
    }

    if (is_water) {
        let world_pos_raw = u.model * vec4<f32>(pos, 1.0);
        let wxz = world_pos_raw.xz;

        let wave1 = sin(wxz.x * 1.8 + u.time * 1.2) * 0.04;
        let wave2 = sin(wxz.y * 2.5 + u.time * 0.9) * 0.03;
        let wave3 = sin((wxz.x + wxz.y) * 1.2 + u.time * 0.7) * 0.03;
        let wave4 = fbm4(wxz * 0.8 + vec2<f32>(u.time * 0.15)) * 0.05 - 0.025;

        let caust_wave1 = sin(wxz.x * 3.2 + wxz.y * 1.7 + u.time * 1.8) * 0.015;
        let caust_wave2 = sin(wxz.x * 2.1 - wxz.y * 2.9 + u.time * 1.3) * 0.012;
        let caust_wave3 = sin((wxz.x * 0.7 + wxz.y * 1.3) * 2.5 + u.time * 2.1) * 0.008;

        var displacement = wave1 + wave2 + wave3 + wave4 + caust_wave1 + caust_wave2 + caust_wave3;
        displacement = clamp(displacement, -0.06, 0.125);
        pos.y = pos.y + displacement;

        let dx = cos(wxz.x * 1.8 + u.time * 1.2) * 1.8 * 0.04
               + cos((wxz.x + wxz.y) * 1.2 + u.time * 0.7) * 1.2 * 0.03
               + cos(wxz.x * 3.2 + wxz.y * 1.7 + u.time * 1.8) * 3.2 * 0.015
               + cos(wxz.x * 2.1 - wxz.y * 2.9 + u.time * 1.3) * 2.1 * 0.012;
        let dz = cos(wxz.y * 2.5 + u.time * 0.9) * 2.5 * 0.03
               + cos((wxz.x + wxz.y) * 1.2 + u.time * 0.7) * 1.2 * 0.03
               + cos(wxz.x * 3.2 + wxz.y * 1.7 + u.time * 1.8) * 1.7 * 0.015
               - cos(wxz.x * 2.1 - wxz.y * 2.9 + u.time * 1.3) * 2.9 * 0.012;
        normal = normalize(vec3<f32>(-dx, 1.0, -dz));
    }

    let world_pos = u.model * vec4<f32>(pos, 1.0);
    var out: VsOut;
    out.clip = u.projection * u.view * world_pos;
    out.frag_color = in.color;
    out.frag_normal = (u.model * vec4<f32>(normal, 0.0)).xyz;
    out.frag_ao = in.ao;
    out.frag_world_pos = world_pos.xyz;
    out.frag_uv = in.uv;
    out.frag_uv2 = in.uv2;
    return out;
}

fn compute_point_lights(wpos: vec3<f32>, nrm: vec3<f32>) -> vec3<f32> {
    var remain = vec3<f32>(1.0);
    var result = vec3<f32>(0.0);
    for (var i = 0; i < 16; i = i + 1) {
        if (i >= i32(u.point_light_count)) {
            break;
        }
        let lp = u.point_light_pos[i].xyz;
        let r = u.point_light_radius[i].x;
        let lc = u.point_light_color[i].xyz;
        let to_light = lp - wpos;
        let dist = length(to_light);
        if (dist >= r) {
            continue;
        }
        let x = 1.0 - dist / r;
        let att = x * x * (3.0 - 2.0 * x);
        let ldir = to_light / max(dist, 1e-4);
        let diff = max(dot(nrm, ldir), 0.0);
        let strength = att * (0.4 + 0.8 * diff);
        let contribution = lc * strength;
        result = result + contribution * remain;
        remain = remain * clamp(vec3<f32>(1.0) - contribution, vec3<f32>(0.0), vec3<f32>(1.0));
    }
    return result;
}

fn apply_saturation(c: vec3<f32>, s: f32) -> vec3<f32> {
    let lum = dot(c, vec3<f32>(0.2126, 0.7152, 0.0722));
    return mix(vec3<f32>(lum), c, s);
}

fn apply_bullet_holes(base_color: vec3<f32>, wpos: vec3<f32>, nrm: vec3<f32>) -> vec3<f32> {
    let n = normalize(nrm);
    let radius = 0.035;
    let HOLE_DARK = 0.25;
    var result = base_color;

    for (var i = 0; i < 64; i = i + 1) {
        if (i >= i32(u.hole_count)) {
            break;
        }
        let hn = u.hole_normal[i].xyz;
        let d = wpos - u.hole_pos[i].xyz;
        let depth = dot(d, hn);
        if (abs(depth) > 0.12) {
            continue;
        }
        let projected = d - depth * hn;
        let m = max(abs(projected.x), max(abs(projected.y), abs(projected.z)));
        if (m > radius) {
            continue;
        }
        let t = m / radius;
        let inner_mask = select(0.0, 1.0, t < 0.55);
        let outer_mask = 1.0 - smoothstep(0.96, 1.0, t);
        let age = u.hole_age[i].x;
        let bright_end = 0.10;
        let orange_end = 0.50;

        var inner_color: vec3<f32>;
        var outer_color: vec3<f32>;
        if (age < bright_end) {
            let k = age / bright_end;
            inner_color = mix(vec3<f32>(2.6, 2.3, 1.6), vec3<f32>(2.4, 1.0, 0.2), k);
            outer_color = mix(vec3<f32>(1.1, 0.95, 0.7), vec3<f32>(1.2, 0.45, 0.08), k);
        } else if (age < orange_end) {
            let k = (age - bright_end) / (orange_end - bright_end);
            inner_color = mix(vec3<f32>(2.4, 1.0, 0.2), vec3<f32>(HOLE_DARK * 0.4), k);
            outer_color = mix(vec3<f32>(1.2, 0.45, 0.08), vec3<f32>(HOLE_DARK), k);
        } else {
            inner_color = vec3<f32>(HOLE_DARK * 0.45);
            outer_color = vec3<f32>(HOLE_DARK);
        }

        result = mix(result, result * inner_color, inner_mask * outer_mask);
        result = mix(result, result * outer_color, (1.0 - inner_mask) * outer_mask);
    }
    return result;
}

fn fbm5(p: vec2<f32>) -> f32 {
    var value = 0.0;
    var amplitude = 0.5;
    var frequency = 1.0;
    for (var i = 0; i < 5; i = i + 1) {
        value = value + noise21(p * frequency) * amplitude;
        amplitude = amplitude * 0.5;
        frequency = frequency * 2.0;
    }
    return value;
}

fn caustic_noise(uv: vec2<f32>, t: f32) -> f32 {
    let p = uv * 6.0;
    var c = 0.0;
    for (var i = 0; i < 4; i = i + 1) {
        let fi = f32(i);
        let dir = vec2<f32>(cos(fi * 1.618), sin(fi * 1.618));
        let wave = sin(dot(p + dir * t * 0.3, dir) + fi * 1.1) * 0.5 + 0.5;
        c = c + wave;
    }
    c = c * 0.25;
    c = pow(c, 3.0) * 1.8;
    let p2 = uv * 8.0 + vec2<f32>(t * 0.15, t * 0.08);
    var c2 = 0.0;
    for (var i = 0; i < 3; i = i + 1) {
        let fi = f32(i);
        let dir = vec2<f32>(cos(fi * 2.094 + 0.5), sin(fi * 2.094 + 0.5));
        let wave = sin(dot(p2 + dir * t * 0.2, dir) + fi * 0.8) * 0.5 + 0.5;
        c2 = c2 + wave;
    }
    c2 = c2 * 0.333;
    c2 = pow(c2, 4.0) * 1.2;
    return clamp(c + c2, 0.0, 1.0);
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    // UV2 marker (-1,-1) means: UV addresses u_model_tex, not the atlas.
    var tex_color: vec4<f32>;
    if (in.frag_uv2.x < 0.0) {
        tex_color = textureSampleLevel(u_model_tex, u_sampler, in.frag_uv, 0.0);
    } else {
        tex_color = textureSampleLevel(u_atlas, u_sampler, in.frag_uv, 0.0);
    }

    let normal = normalize(in.frag_normal);
    let light_dir = normalize(u.light_dir);

    let ambient = u.ambient;
    let diffuse = max(dot(normal, light_dir), 0.0) * u.diffuse;
    let lighting = ambient + diffuse;
    var point_light = vec3<f32>(0.0);
    if (u.point_light_count > 0u) {
        point_light = compute_point_lights(in.frag_world_pos, normal);
    }

    let has_overlay = in.frag_uv2.x > 0.0 || in.frag_uv2.y > 0.0;
    if (has_overlay) {
        let overlay_tex = textureSampleLevel(u_atlas, u_sampler, in.frag_uv2, 0.0);
        tex_color = vec4<f32>(
            mix(tex_color.rgb, overlay_tex.rgb * in.frag_color, overlay_tex.a),
            tex_color.a,
        );
    }

    let base_color = select(in.frag_color, vec3<f32>(1.0), has_overlay);
    var color = tex_color.rgb * base_color * lighting * in.frag_ao;
    color = color + (tex_color.rgb * base_color) * point_light * in.frag_ao;

    if (u.hole_count > 0u) {
        color = apply_bullet_holes(color, in.frag_world_pos, normal);
    }

    let view_pos = (u.view * vec4<f32>(in.frag_world_pos, 1.0)).xyz;
    let dist = length(in.frag_world_pos - u.camera_pos);
    let k = 4.5 / max(u.atmosphere_distance, 1.0);
    var atmosphere_factor = 1.0 - exp(-pow(dist * k, 2.0));
    atmosphere_factor = clamp(atmosphere_factor, 0.0, 1.0);

    if (u.rain_blur > 0.0) {
        let depth_n = clamp(dist / u.atmosphere_distance, 0.0, 1.0);
        var blur = smoothstep(0.2, 1.0, depth_n) * u.rain_blur;
        let mist = fbm5(in.frag_world_pos.xz * 0.15 + vec2<f32>(u.time * 0.05))
                 + fbm5(in.frag_world_pos.xz * 0.6 - vec2<f32>(u.time * 0.10)) * 0.6;
        blur = clamp(blur + blur * mist * 0.25, 0.0, 1.0);
        atmosphere_factor = max(atmosphere_factor, blur * 0.92);
    }

    var fog_factor = 0.0;
    if (u.fog_density > 0.0) {
        let fog_dist = max(0.0, dist - u.fog_start);
        var fog_noise = fbm5(in.frag_world_pos.xz * 0.025 + vec2<f32>(u.time * 0.015))
                      + fbm5(in.frag_world_pos.xz * 0.08 - vec2<f32>(u.time * 0.025)) * 0.5;
        fog_noise = fog_noise * 0.33 + 0.85;
        fog_factor = 1.0 - exp(-fog_dist * u.fog_density * fog_noise);
        fog_factor = clamp(fog_factor, 0.0, 1.0);
    }

    let lit_gamma = pow(color, vec3<f32>(1.0 / 2.2));
    var atmosphere_gamma = pow(u.atmosphere_color, vec3<f32>(1.0 / 2.2));
    atmosphere_gamma = max(atmosphere_gamma, lit_gamma);
    color = mix(lit_gamma, atmosphere_gamma, atmosphere_factor);

    if (fog_factor > 0.0) {
        let fog_gamma = pow(u.fog_color, vec3<f32>(1.0 / 2.2));
        color = mix(color, fog_gamma, fog_factor);
    }

    let is_water = in.frag_color.b > 0.8 && in.frag_color.r < 0.3 && in.frag_color.g < 0.5;
    let is_lava = in.frag_color.r > 0.7 && in.frag_color.g < 0.5 && in.frag_color.b < 0.3;

    var alpha: f32;
    if (is_water) {
        let water_uv = in.frag_world_pos.xz;
        let water_depth = in.frag_ao * in.frag_ao;

        let uv1 = water_uv * 0.7 + vec2<f32>(u.time * 0.025, u.time * 0.012);
        let n1c = fbm5(uv1);
        let n1x = fbm5(uv1 + vec2<f32>(0.01, 0.0));
        let n1z = fbm5(uv1 + vec2<f32>(0.0, 0.01));
        let bump1 = normalize(vec3<f32>((n1c - n1x) * 5.0, 1.0, (n1c - n1z) * 5.0));

        let uv2w = water_uv * 2.2 + vec2<f32>(-u.time * 0.05, u.time * 0.035);
        let n2c = fbm5(uv2w);
        let n2x = fbm5(uv2w + vec2<f32>(0.01, 0.0));
        let n2z = fbm5(uv2w + vec2<f32>(0.0, 0.01));
        let bump2 = normalize(vec3<f32>((n2c - n2x) * 3.0, 1.0, (n2c - n2z) * 3.0));

        let mixed_bump = normalize(mix(bump1, bump2, vec3<f32>(0.5)));
        let wave_normal = normalize(in.frag_normal + vec3<f32>(mixed_bump.x, 0.0, mixed_bump.z));

        let color_var = fbm5(water_uv * 0.1 + vec2<f32>(42.0));
        let deep_color = mix(vec3<f32>(0.01, 0.06, 0.20), vec3<f32>(0.04, 0.12, 0.30), color_var);
        let shallow_color = mix(vec3<f32>(0.10, 0.42, 0.78), vec3<f32>(0.18, 0.55, 0.88), color_var);
        var water_color = mix(shallow_color, deep_color, water_depth);

        let caustic1 = caustic_noise(water_uv, u.time);
        let caustic2 = caustic_noise(water_uv * 1.3 + vec2<f32>(42.0), u.time * 0.8);
        var caustic_pattern = (caustic1 + caustic2) * 0.5;
        caustic_pattern = smoothstep(0.25, 0.75, caustic_pattern);
        let caustic_color = mix(vec3<f32>(0.15, 0.55, 0.90), vec3<f32>(0.35, 0.75, 1.0), caustic_pattern);
        water_color = mix(water_color, caustic_color, (1.0 - water_depth) * 0.35);

        let wave_pattern = fbm5(water_uv * 1.5 + vec2<f32>(u.time * 0.12));
        water_color = mix(water_color, water_color * 1.25, wave_pattern * 0.2);

        let view_dir = normalize(-view_pos);
        var fresnel = pow(1.0 - max(dot(view_dir, wave_normal), 0.0), 4.0);
        fresnel = clamp(fresnel, 0.0, 1.0);
        let sky_reflection = mix(u.atmosphere_color * 1.1, u.atmosphere_color * 1.3, fresnel);
        water_color = mix(water_color, sky_reflection, fresnel * 0.55);

        let half_dir = normalize(light_dir + view_dir);
        let spec_sharp = pow(max(dot(wave_normal, half_dir), 0.0), 128.0) * 0.6;
        let spec_wide = pow(max(dot(wave_normal, half_dir), 0.0), 32.0) * 0.2;
        let spec_glitter = pow(max(dot(wave_normal, half_dir), 0.0), 256.0)
                         * step(0.96, noise21(water_uv * 15.0 + vec2<f32>(u.time)));
        _ = spec_sharp;
        _ = spec_wide;
        _ = spec_glitter;

        let face_x = fract(in.frag_world_pos.x);
        let face_z = fract(in.frag_world_pos.z);
        let foam_detail = fbm5(water_uv * 8.0 - vec2<f32>(u.time * 0.1));
        let edge_width = 0.2;
        let prox_left = 1.0 - smoothstep(0.0, edge_width, face_x);
        let prox_right = 1.0 - smoothstep(0.0, edge_width, 1.0 - face_x);
        let prox_front = 1.0 - smoothstep(0.0, edge_width, face_z);
        let prox_back = 1.0 - smoothstep(0.0, edge_width, 1.0 - face_z);

        var edge_foam = 0.0;
        edge_foam = max(edge_foam, prox_left * in.frag_uv.x * in.frag_uv.x);
        edge_foam = max(edge_foam, prox_right * in.frag_uv.x * in.frag_uv.x);
        edge_foam = max(edge_foam, prox_front * in.frag_uv.y * in.frag_uv.y);
        edge_foam = max(edge_foam, prox_back * in.frag_uv.y * in.frag_uv.y);
        edge_foam = edge_foam * smoothstep(0.25, 0.65, foam_detail);

        let foam_uv1 = water_uv * 3.0 + vec2<f32>(u.time * 0.03, -u.time * 0.02);
        let foam_uv2 = (water_uv + vec2<f32>(5.3, 2.7)) * 2.5 + vec2<f32>(-u.time * 0.025, u.time * 0.015);
        let foam1 = fbm5(foam_uv1);
        let foam2 = fbm5(foam_uv2);
        var foam_mask = (foam1 + foam2) * 0.5;
        foam_mask = smoothstep(0.35, 0.7, foam_mask);
        let caustic_foam_mod = caustic_noise(water_uv * 2.0, u.time * 1.2);
        foam_mask = foam_mask * (0.7 + caustic_foam_mod * 0.6);
        let depth_foam = foam_mask * 0.35 * (1.0 - water_depth);

        let total_foam = clamp(edge_foam * 0.75 + depth_foam, 0.0, 1.0);
        let foam_color = vec3<f32>(0.85, 0.92, 0.98);

        var final_water = water_color * lighting;
        final_water = final_water
            + vec3<f32>((spec_sharp + spec_wide + spec_glitter) * lighting * (1.0 - water_depth * 0.5));
        final_water = mix(final_water, foam_color * lighting, total_foam * 0.7);

        let water_gamma = pow(final_water, vec3<f32>(1.0 / 2.2));
        let water_atmo_gamma = max(pow(u.atmosphere_color, vec3<f32>(1.0 / 2.2)), water_gamma);
        final_water = mix(water_gamma, water_atmo_gamma, atmosphere_factor);

        if (fog_factor > 0.0) {
            let fog_gamma_w = pow(u.fog_color, vec3<f32>(1.0 / 2.2));
            final_water = mix(final_water, fog_gamma_w, fog_factor);
        }

        var water_alpha = 0.35 + fresnel * 0.3;
        let deep_alpha = 0.93;
        water_alpha = mix(water_alpha, deep_alpha, water_depth);
        water_alpha = clamp(water_alpha, 0.25, 0.95);
        water_alpha = water_alpha + total_foam * 0.3;
        water_alpha = clamp(water_alpha, 0.0, 1.0);

        color = final_water;
        alpha = water_alpha;
    } else if (is_lava) {
        let lava_uv = in.frag_world_pos.xz;
        let t = u.time;

        let flow1 = fbm5(lava_uv * 0.6 + vec2<f32>(t * 0.05, t * 0.03));
        let flow2 = fbm5(lava_uv * 1.7 - vec2<f32>(t * 0.08, t * 0.04));
        let flow = flow1 * 0.6 + flow2 * 0.4;

        let cracks = fbm5(lava_uv * 3.1 + vec2<f32>(-t * 0.12, t * 0.07));
        let vein = smoothstep(0.45, 0.62, 1.0 - abs(cracks - 0.5) * 2.0);
        let heat = clamp(flow * 0.7 + vein * 0.6, 0.0, 1.0);

        let cool_color = vec3<f32>(0.25, 0.06, 0.02);
        let hot_color = vec3<f32>(1.0, 0.55, 0.12);
        let ember_color = vec3<f32>(1.0, 0.85, 0.35);

        var lava_color = mix(cool_color, hot_color, vec3<f32>(heat));
        lava_color = mix(lava_color, ember_color, vec3<f32>(vein * 0.8));

        let glow = 0.6 + heat * 0.9;
        var final_lava = lava_color * glow;
        final_lava = final_lava
            * (0.92 + 0.08 * sin(t * 1.3 + in.frag_world_pos.x * 0.5 + in.frag_world_pos.z * 0.5));

        let lava_gamma = pow(final_lava, vec3<f32>(1.0 / 2.2));
        let lava_atmo_gamma = max(pow(u.atmosphere_color, vec3<f32>(1.0 / 2.2)), lava_gamma);
        final_lava = mix(lava_gamma, lava_atmo_gamma, atmosphere_factor);

        if (fog_factor > 0.0) {
            let fog_gamma_l = pow(u.fog_color, vec3<f32>(1.0 / 2.2));
            final_lava = mix(final_lava, fog_gamma_l, fog_factor);
        }

        color = final_lava;
        alpha = 1.0;
    } else {
        alpha = tex_color.a;
    }

    if (u.is_opaque == 1u) {
        if (alpha < 0.99) {
            discard;
        }
        return vec4<f32>(apply_saturation(color, u.saturation), 1.0);
    } else {
        if (alpha >= 0.99) {
            discard;
        }
        if (alpha < 0.02) {
            discard;
        }
        return vec4<f32>(apply_saturation(color, u.saturation), alpha);
    }
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("world shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("world uniform layout"),
                entries: &[wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: wgpu::BufferSize::new(
                            std::mem::size_of::<WorldUniform>() as u64
                        ),
                    },
                    count: None,
                }],
            });

        let texture_bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("world texture layout"),
                entries: &[
                    wgpu::BindGroupLayoutEntry {
                        binding: 0,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Texture {
                            sample_type: wgpu::TextureSampleType::Float { filterable: true },
                            view_dimension: wgpu::TextureViewDimension::D2,
                            multisampled: false,
                        },
                        count: None,
                    },
                    wgpu::BindGroupLayoutEntry {
                        binding: 1,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Texture {
                            sample_type: wgpu::TextureSampleType::Float { filterable: true },
                            view_dimension: wgpu::TextureViewDimension::D2,
                            multisampled: false,
                        },
                        count: None,
                    },
                    wgpu::BindGroupLayoutEntry {
                        binding: 2,
                        visibility: wgpu::ShaderStages::FRAGMENT,
                        ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                        count: None,
                    },
                ],
            });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("world uniform"),
            size: std::mem::size_of::<WorldUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("world uniform bind group"),
            layout: &bind_group_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: uniform_buf.as_entire_binding(),
            }],
        });
        let uniform_buf_transparent = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("world uniform transparent"),
            size: std::mem::size_of::<WorldUniform>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group_transparent = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("world uniform transparent bind group"),
            layout: &bind_group_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: uniform_buf_transparent.as_entire_binding(),
            }],
        });

        Self {
            module,
            bind_group_layout,
            texture_bind_group_layout,
            uniform_buf,
            bind_group,
            uniform_buf_transparent,
            bind_group_transparent,
            state: RefCell::new(WorldUniform::default()),
        }
    }

    pub fn module(&self) -> &wgpu::ShaderModule {
        &self.module
    }

    pub fn bind_group_layout(&self) -> &wgpu::BindGroupLayout {
        &self.bind_group_layout
    }

    pub fn texture_bind_group_layout(&self) -> &wgpu::BindGroupLayout {
        &self.texture_bind_group_layout
    }

    pub fn bind_group(&self) -> &wgpu::BindGroup {
        &self.bind_group
    }

    /// Bind-группа для прозрачного прохода: тот же кадровый uniform-блок,
    /// но с `is_opaque = 0` (шейдер не отбрасывает воду/стекло).
    pub fn transparent_bind_group(&self) -> &wgpu::BindGroup {
        &self.bind_group_transparent
    }

    /// Сбрасывает накопленный uniform-блок в GPU одной записью.
    fn flush(&self, queue: &wgpu::Queue) {
        let state = self.state.borrow();
        queue.write_buffer(&self.uniform_buf, 0, bytemuck::bytes_of(&*state));
        let mut transparent = *state;
        transparent.is_opaque = 0;
        queue.write_buffer(
            &self.uniform_buf_transparent,
            0,
            bytemuck::bytes_of(&transparent),
        );
    }

    /// Канонический батч кадра: view/proj, свет, атмосфера, камера,
    /// время, прозрачность, туман/насыщенность не входят сюда (пишутся
    /// `write_fog_saturation`), дыры — `write_holes`.
    /// C#: SetView/SetProjection/SetLightDir/... отдельными `Uniform*`.
    #[allow(clippy::too_many_arguments)]
    pub fn write_frame_uniforms(
        &self,
        queue: &wgpu::Queue,
        view: Mat4,
        projection: Mat4,
        light_dir: Vec3,
        atmosphere_color: Vec3,
        atmosphere_distance: f32,
        camera_pos: Vec3,
        time: f32,
        is_opaque: bool,
        ambient: f32,
        diffuse: f32,
        rain_blur: f32,
        point_light_count: usize,
        point_light_pos: &[f32],
        point_light_radius: &[f32],
        point_light_color: &[f32],
    ) {
        {
            let mut s = self.state.borrow_mut();
            s.view = view.to_cols_array_2d();
            s.projection = projection.to_cols_array_2d();
            s.light_dir = light_dir.to_array();
            s.atmosphere_color = atmosphere_color.to_array();
            s.atmosphere_distance = atmosphere_distance;
            s.camera_pos = camera_pos.to_array();
            s.time = time;
            s.is_opaque = is_opaque as u32;
            s.ambient = ambient;
            s.diffuse = diffuse;
            s.rain_blur = rain_blur;

            let count = point_light_count.min(16);
            s.point_light_count = count as u32;
            for i in 0..count {
                if let Some(o) = point_light_pos.get(i * 3..i * 3 + 3) {
                    s.point_light_pos[i] = [o[0], o[1], o[2], 0.0];
                }
                s.point_light_radius[i] =
                    [point_light_radius.get(i).copied().unwrap_or(0.0), 0.0, 0.0, 0.0];
                if let Some(o) = point_light_color.get(i * 3..i * 3 + 3) {
                    s.point_light_color[i] = [o[0], o[1], o[2], 0.0];
                }
            }
        }
        self.flush(queue);
    }

    /// Туман и насыщенность (C#: SetFogDensity/SetFogColor/SetFogStart/
    /// SetSaturation) — отдельный батч, чтобы не тащить весь кадровый
    /// набор параметров.
    pub fn write_fog_saturation(
        &self,
        queue: &wgpu::Queue,
        fog_density: f32,
        fog_color: Vec3,
        fog_start: f32,
        saturation: f32,
    ) {
        {
            let mut s = self.state.borrow_mut();
            s.fog_density = fog_density;
            s.fog_color = fog_color.to_array();
            s.fog_start = fog_start;
            s.saturation = saturation;
        }
        self.flush(queue);
    }

    /// Дыры от пуль (C#: `uHolePos`/`uHoleNormal`/`uHoleAge`/
    /// `uHoleCount` — отдельными `Uniform3fv`/`Uniform1fv`).
    pub fn write_holes(&self, queue: &wgpu::Queue, holes: &[HoleData]) {
        {
            let mut s = self.state.borrow_mut();
            let count = holes.len().min(64);
            s.hole_count = count as u32;
            for (i, h) in holes.iter().take(count).enumerate() {
                s.hole_pos[i] = [h.pos.x, h.pos.y, h.pos.z, 0.0];
                s.hole_age[i] = [h.age, 0.0, 0.0, 0.0];
                s.hole_normal[i] = [h.normal.x, h.normal.y, h.normal.z, 0.0];
            }
        }
        self.flush(queue);
    }

    /// Группа текстур: атлас + текстура модели + сэмплер (C# — привязка
    /// юнитов 0/1/2 в WorldShader).
    pub fn make_texture_bind_group(
        &self,
        device: &wgpu::Device,
        atlas_view: &wgpu::TextureView,
        model_view: &wgpu::TextureView,
        sampler: &wgpu::Sampler,
    ) -> wgpu::BindGroup {
        device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("world texture bind group"),
            layout: &self.texture_bind_group_layout,
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: wgpu::BindingResource::TextureView(atlas_view),
                },
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::TextureView(model_view),
                },
                wgpu::BindGroupEntry {
                    binding: 2,
                    resource: wgpu::BindingResource::Sampler(sampler),
                },
            ],
        })
    }

    /// Привязка uniform-группы и вершинного буфера (группу текстур
    /// вызывающий ставит сам через `set_bind_group(1, ...)`).
    pub fn bind_frame<'a>(&'a self, pass: &mut wgpu::RenderPass<'a>, vertex_buf: &'a wgpu::Buffer) {
        pass.set_bind_group(0, &self.bind_group, &[]);
        pass.set_vertex_buffer(0, vertex_buf.slice(..));
    }

    /// То же + готовая группа текстур (вариант для батч-рендереров,
    /// у которых свой набор текстур на кадр).
    pub fn bind_frame_with_texture<'a>(
        &'a self,
        pass: &mut wgpu::RenderPass<'a>,
        texture_bind: &'a wgpu::BindGroup,
        vertex_buf: &'a wgpu::Buffer,
    ) {
        pass.set_bind_group(0, &self.bind_group, &[]);
        pass.set_bind_group(1, texture_bind, &[]);
        pass.set_vertex_buffer(0, vertex_buf.slice(..));
    }
}
