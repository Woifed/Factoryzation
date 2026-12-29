use bytemuck::{Pod, Zeroable};
use glam::Vec3;

/// Все uniform'ы grass-шейдера одной структурой (C# — десятки отдельных
/// `Uniform*`-вызовов в `GrassShader`).
#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
pub struct GrassParams {
    pub view: [[f32; 4]; 4],
    pub projection: [[f32; 4]; 4],
    pub light_dir: [f32; 3],
    pub time: f32,
    pub wind_dir: [f32; 3],
    pub grass_brightness: f32,
    pub blade_gradient_bottom: f32,
    pub blade_gradient_top: f32,
    pub blade_gradient_curve: f32,
    pub style_vanilla: f32,
    pub noise_scroll_offset: [f32; 2],
    pub wind_strength: f32,
    /// Выравнивание до 16 под vec4 trail_params (WGSL uniform layout).
    pub _pad0: f32,
    pub wind_direction: [f32; 2],
    pub plant_bob_phase: f32,
    pub _pad1: f32,
    pub trail_params: [f32; 4],
    pub trail_noise_origin: [f32; 2],
    pub blade_visual_height: f32,
    pub blade_width: f32,
    pub saturation: f32,
    pub ambient: f32,
    pub diffuse: f32,
    pub fog_density: f32,
    pub fog_color: [f32; 3],
    pub fog_start: f32,
    pub camera_pos: [f32; 3],
    pub point_light_count: u32,
    /// Массивы фиксированной длины (аналог `uPointLightPos[16]` и т.д.).
    /// vec4-раскладка: WGSL uniform-массив обязан иметь stride кратный 16.
    pub point_light_pos: [[f32; 4]; 16],
    pub point_light_radius: [[f32; 4]; 16],
    pub point_light_color: [[f32; 4]; 16],
    /// Юниты сэмплеров (C#: `SetSampler3`/`SetSampler4`).
    pub sampler3: u32,
    pub sampler4: u32,
    pub _pad2: [f32; 2],
}

impl Default for GrassParams {
    fn default() -> Self {
        Self {
            view: glam::Mat4::IDENTITY.to_cols_array_2d(),
            projection: glam::Mat4::IDENTITY.to_cols_array_2d(),
            light_dir: [0.0, 1.0, 0.0],
            time: 0.0,
            wind_dir: [1.0, 0.0, 0.0],
            grass_brightness: 1.0,
            blade_gradient_bottom: 0.0,
            blade_gradient_top: 1.0,
            blade_gradient_curve: 1.0,
            style_vanilla: 0.0,
            noise_scroll_offset: [0.0; 2],
            wind_strength: 1.0,
            _pad0: 0.0,
            wind_direction: [1.0, 0.0],
            plant_bob_phase: 0.0,
            _pad1: 0.0,
            trail_params: [0.0; 4],
            trail_noise_origin: [0.0; 2],
            blade_visual_height: 1.0,
            blade_width: 1.0,
            saturation: 1.0,
            ambient: 0.3,
            diffuse: 0.5,
            fog_density: 0.0,
            fog_color: [0.0; 3],
            fog_start: 0.0,
            camera_pos: [0.0; 3],
            point_light_count: 0,
            point_light_pos: [[0.0; 4]; 16],
            point_light_radius: [[0.0; 4]; 16],
            point_light_color: [[0.0; 4]; 16],
            sampler3: 3,
            sampler4: 4,
            _pad2: [0.0; 2],
        }
    }
}

/// Шейдер травы (аналог `GrassShader : ShaderProgram` из C#,
/// `Shaders/grass.vert`/`grass.frag`): ветер, градиент лезвий, поле
/// следов сущностей, туман и точечные источники света.
///
/// Bind-группы:
/// group0 — uniform `GrassParams`;
/// group1 — текстуры: 0 = атлас, 1 = EntityTrailField, 2 = шум, 3 = сэмплер.
pub struct GrassShader {
    module: wgpu::ShaderModule,
    bind_group_layout: wgpu::BindGroupLayout,
    texture_bind_group_layout: Option<wgpu::BindGroupLayout>,
    uniform_buf: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl GrassShader {
    /// WGSL-порт `grass.vert` + `grass.frag`.
    pub const WGSL: &'static str = r#"
struct GrassParams {
    view: mat4x4<f32>,
    projection: mat4x4<f32>,
    light_dir: vec3<f32>,
    time: f32,
    wind_dir: vec3<f32>,
    grass_brightness: f32,
    blade_gradient_bottom: f32,
    blade_gradient_top: f32,
    blade_gradient_curve: f32,
    style_vanilla: f32,
    noise_scroll_offset: vec2<f32>,
    wind_strength: f32,
    wind_direction: vec2<f32>,
    plant_bob_phase: f32,
    trail_params: vec4<f32>,
    trail_noise_origin: vec2<f32>,
    blade_visual_height: f32,
    blade_width: f32,
    saturation: f32,
    ambient: f32,
    diffuse: f32,
    fog_density: f32,
    fog_color: vec3<f32>,
    fog_start: f32,
    camera_pos: vec3<f32>,
    point_light_count: u32,
    point_light_pos: array<vec4<f32>, 16>,
    point_light_radius: array<vec4<f32>, 16>,
    point_light_color: array<vec4<f32>, 16>,
    sampler3: u32,
    sampler4: u32,
};
@group(0) @binding(0) var<uniform> u: GrassParams;

@group(1) @binding(0) var u_atlas: texture_2d<f32>;
@group(1) @binding(1) var u_trail: texture_2d<f32>;
@group(1) @binding(2) var u_noise: texture_2d<f32>;
@group(1) @binding(3) var u_sampler: sampler;

const BLADE_HEIGHT_MIN: f32 = 0.25;
const BLADE_HEIGHT_MAX: f32 = 0.55;
const BLADE_BASE_WIDTH: f32 = 0.060;
const BLADE_MIDDLE_WIDTH: f32 = 0.045;
const BLADE_TIP_WIDTH: f32 = 0.0075;
const BLADE_SPLIT_FRACTION: f32 = 0.6666667;
const TAPERED_WIDTH_SCALE: f32 = 0.8333333;
const HEIGHT_NOISE_THIN_WIDTH: f32 = 0.65;
const PER_BLADE_WIDTH_COMPENSATION: f32 = 0.12;
const CLUMP_WIDTH_MIN: f32 = 0.92;
const CLUMP_WIDTH_MAX: f32 = 1.08;
const MAX_ROTATION_RADIANS: f32 = 1.05;
const WIND_CURVE_ROTATION: f32 = 0.4;
const WIND_CURVE_PEAK_ROTATION: f32 = 0.52;
const PLANT_SWAY_STRENGTH: f32 = 0.32;
const PLANT_SWAY_BASE_LEAN: f32 = 0.4;
const PLANT_SWAY_GUST_RANGE: f32 = 0.8;
const PLANT_BOB_STRENGTH: f32 = 0.06;
const PLANT_IDLE_BOB_STRENGTH: f32 = 0.14;
const WIND_FIELD_SCALE: f32 = 0.5;
const NOISE_TILE: f32 = 32.0;
const HEIGHT_NOISE_SHORT: f32 = 0.15;
const HEIGHT_NOISE_TALL: f32 = 1.3;
const REGIONAL_LENGTH_FRACTION: f32 = 0.55;
const MIN_BLADE_LENGTH: f32 = 0.25;
const PER_BLADE_HEIGHT_MIN: f32 = 0.88;
const PER_BLADE_HEIGHT_MAX: f32 = 1.14;
const CAMERA_FACE_STRENGTH: f32 = 0.38;
const CAMERA_FACE_START: f32 = 2.0;
const CAMERA_FACE_END: f32 = 42.0;
const LEAN_RESPONSE_MIN: f32 = 0.30;
const LEAN_RESPONSE_MAX: f32 = 0.78;
const REST_CURVE_MIN: f32 = -0.52;
const REST_CURVE_MAX: f32 = 0.52;
const REST_CURVE_FADE: f32 = 0.35;
const CLUMP_LEAN_STRENGTH: f32 = 0.42;
const CLUMP_INWARD_BIAS: f32 = 0.55;
const CLUMP_REST_CURVE_RANGE: f32 = 0.3;
const BEND_AMOUNT: f32 = 0.1;
const BEND_LOWER_CONTROL_HEIGHT: f32 = 0.45;
const BEND_UPPER_CONTROL_HEIGHT: f32 = 0.82;
const BEND_LOWER_CONTROL_FRACTION: f32 = 0.0;
const BEND_UPPER_CONTROL_FRACTION: f32 = 0.22;
const BEND_TIP_FRACTION: f32 = 1.0;
const COLOR_WAVE_CONTRAST: f32 = 1.0;
const COLOR_WAVE_BIAS: f32 = 0.5;
const FLUTTER_STRENGTH: f32 = 0.06;
const HUE_JITTER_MAX: f32 = 0.04;
const WAVE_DARK_MULTIPLIER: f32 = 0.85;
const WAVE_BRIGHT_MULTIPLIER: f32 = 1.0;
const TAPERED_GRADIENT_BASE_SCALE: f32 = 0.75;
const SEGMENT_MAX_COUNT: f32 = 4.0;
const SEGMENT_BAND_VARIANTS: f32 = 8.0;

fn hash21(p: vec2<f32>) -> f32 {
    var p3 = fract(vec3<f32>(p.x, p.y, p.x) * 0.1031);
    p3 = p3 + dot(p3, vec3<f32>(p3.y, p3.z, p3.x) + vec3<f32>(33.33));
    return fract((p3.x + p3.y) * p3.z);
}

fn noise_fast(p: vec2<f32>) -> f32 {
    let i = floor(p);
    var f = fract(p);
    f = f * f * (vec2<f32>(3.0) - 2.0 * f);
    let a = hash21(i);
    let b = hash21(i + vec2<f32>(1.0, 0.0));
    let c = hash21(i + vec2<f32>(0.0, 1.0));
    let d = hash21(i + vec2<f32>(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

fn height_noise(coord: vec2<f32>) -> f32 {
    let n = noise_fast(coord * 0.7);
    return smoothstep(0.1, 0.9, n);
}

fn sample_smooth_noise(uv: vec2<f32>) -> f32 {
    let size = vec2<f32>(textureDimensions(u_noise, 0));
    let pixel = fract(uv) * size - vec2<f32>(0.5);
    let base = floor(pixel);
    let blend = smoothstep(vec2<f32>(0.0), vec2<f32>(1.0), fract(pixel));
    return textureSampleLevel(u_noise, u_sampler, (base + blend + vec2<f32>(0.5)) / size, 0.0).r;
}

fn blade_width(h: f32, tip_width: f32) -> f32 {
    let tapered_width = TAPERED_WIDTH_SCALE;
    if (h <= BLADE_SPLIT_FRACTION) {
        return mix(BLADE_BASE_WIDTH, BLADE_MIDDLE_WIDTH, h / BLADE_SPLIT_FRACTION) * tapered_width;
    }
    return mix(BLADE_MIDDLE_WIDTH, tip_width, (h - BLADE_SPLIT_FRACTION) / (1.0 - BLADE_SPLIT_FRACTION)) * tapered_width;
}

fn wind_curve_response(rotation: f32) -> f32 {
    let rise = smoothstep(0.0, WIND_CURVE_PEAK_ROTATION, rotation);
    let fall = 1.0 - smoothstep(WIND_CURVE_PEAK_ROTATION, MAX_ROTATION_RADIANS, rotation);
    return rise * fall;
}

fn camera_facing_side_dir(center: vec3<f32>, original_dir: vec2<f32>, height: f32) -> vec2<f32> {
    let to_camera = -center.xz;
    let dist = length(to_camera);
    if (dist < 0.001 || height < 0.08) {
        return original_dir;
    }
    let dir_to_camera = to_camera / dist;
    var camera_side = vec2<f32>(-dir_to_camera.y, dir_to_camera.x);
    if (dot(camera_side, original_dir) < 0.0) {
        camera_side = -camera_side;
    }
    let edge_on = 1.0 - abs(dot(original_dir, camera_side));
    let dist_fade = 1.0 - smoothstep(CAMERA_FACE_START, CAMERA_FACE_END, dist);
    let amount = CAMERA_FACE_STRENGTH * edge_on * dist_fade;
    return normalize(mix(original_dir, camera_side, amount));
}

struct VsIn {
    @location(0) position: vec3<f32>,
    @location(1) uv: vec2<f32>,
    @location(2) instance_pos: vec3<f32>,
    @location(3) instance_seed: f32,
    @location(4) instance_clump: vec4<f32>,
};

struct VsOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) frag_ao: f32,
    @location(1) frag_world_pos: vec3<f32>,
    @location(2) frag_height: f32,
    @location(3) frag_side: f32,
    @location(4) frag_seed: f32,
    @location(5) frag_wind_wave: f32,
    @location(6) frag_hue_jitter: f32,
    @location(7) frag_color_wave: f32,
    @location(8) frag_noise_coord: vec2<f32>,
    @location(9) frag_uv: vec2<f32>,
};

@vertex
fn vs_main(in: VsIn) -> VsOut {
    let seed = in.instance_seed;
    let height_t = in.uv.y;
    let side = in.uv.x;

    let clump_offset = in.instance_clump.xy;
    let clump_coherence = in.instance_clump.z;
    let clump_rest_curve = in.instance_clump.w;

    let world_pos = in.instance_pos + in.position;
    let blade_pos2d = world_pos.xz;
    let block_x = floor(world_pos.x);
    let block_z = floor(world_pos.z);
    let block_hash = hash21(vec2<f32>(block_x, block_z));

    let noise_coord = blade_pos2d * 0.5 + vec2<f32>(0.5);

    let blade_dir = vec2<f32>(cos(seed * 6.2831853), sin(seed * 6.2831853));
    let side_dir = vec2<f32>(-blade_dir.y, blade_dir.x);

    let height_n = height_noise(noise_coord);

    let blade_height_random = hash21(noise_coord + vec2<f32>(seed * 7.31, block_hash * 13.37));
    let shaped_random = smoothstep(0.0, 1.0, blade_height_random);
    let per_blade_height = mix(PER_BLADE_HEIGHT_MIN, PER_BLADE_HEIGHT_MAX, shaped_random);

    let height_multiplier = mix(HEIGHT_NOISE_SHORT, HEIGHT_NOISE_TALL, height_n);
    let base_blade_length = mix(BLADE_HEIGHT_MIN, BLADE_HEIGHT_MAX, block_hash);
    let regional_extra = base_blade_length * (height_multiplier - 1.0) * REGIONAL_LENGTH_FRACTION;
    let per_blade_extra = base_blade_length * (per_blade_height - 1.0);
    let total_extra = regional_extra + per_blade_extra;
    let blade_length = max(base_blade_length + total_extra, MIN_BLADE_LENGTH);

    let wind_dir_xz = u.wind_dir.xz;
    let wind_dir = select(vec2<f32>(1.0, 0.0), normalize(wind_dir_xz), length(wind_dir_xz) > 0.001);
    let wind_strength = u.wind_strength;
    let bob_strength = max(wind_strength, PLANT_IDLE_BOB_STRENGTH);

    let wind_field_uv = noise_coord * WIND_FIELD_SCALE + u.noise_scroll_offset;
    let wind_field = sample_smooth_noise(wind_field_uv);

    let lean_random = hash21(noise_coord + vec2<f32>(43.17, 11.91));
    let lean_response = mix(LEAN_RESPONSE_MIN, LEAN_RESPONSE_MAX, lean_random);
    let resisted_wind = wind_field * wind_strength * lean_response;
    let wind_rotation = clamp(resisted_wind, 0.0, 1.0) * MAX_ROTATION_RADIANS;

    let rest_curve_random = hash21(noise_coord + vec2<f32>(7.13, 91.77));
    let rest_fade = 1.0 - smoothstep(0.0, REST_CURVE_FADE, wind_field * wind_strength);
    let base_rest_curve = mix(REST_CURVE_MIN, REST_CURVE_MAX, rest_curve_random);
    let clump_rest_offset = clump_rest_curve * CLUMP_REST_CURVE_RANGE * clump_coherence;
    let rest_curve_rotation = (base_rest_curve + clump_rest_offset) * rest_fade;

    let wind_curve_rotation = WIND_CURVE_ROTATION * wind_curve_response(wind_rotation);

    let clump_dist = length(clump_offset);
    var clump_influence = smoothstep(0.0, 2.0, clump_dist);
    clump_influence = mix(1.0, clump_influence, CLUMP_INWARD_BIAS);
    let clump_dir = select(vec2<f32>(0.0), normalize(-clump_offset), clump_dist > 0.001);
    let clump_lean = CLUMP_LEAN_STRENGTH * clump_coherence * (1.0 - clump_influence);

    let lean_length = length(wind_dir * wind_rotation + clump_dir * clump_lean);
    let total_rotation = clamp(lean_length, 0.0, MAX_ROTATION_RADIANS);
    let lean_dir = select(
        wind_dir,
        (wind_dir * wind_rotation + clump_dir * clump_lean) / lean_length,
        lean_length > 0.001,
    );

    let cross_lean_dir = vec2<f32>(-lean_dir.y, lean_dir.x);

    let tip_rotation = total_rotation + wind_curve_rotation + rest_curve_rotation;

    let source_center = world_pos;
    let animation_blade_length = max(blade_length, 0.5);
    let base_point = source_center;

    var tip_point = base_point;
    tip_point = vec3<f32>(
        tip_point.x + lean_dir.x * (sin(tip_rotation) * animation_blade_length),
        tip_point.y + cos(tip_rotation) * blade_length,
        tip_point.z + lean_dir.y * (sin(tip_rotation) * animation_blade_length),
    );

    let lower_angle = total_rotation + wind_curve_rotation * 0.3 + rest_curve_rotation * 0.3;
    var lower_control_point = base_point;
    lower_control_point = vec3<f32>(
        lower_control_point.x + lean_dir.x * (sin(lower_angle) * animation_blade_length * BEND_LOWER_CONTROL_HEIGHT),
        lower_control_point.y + cos(lower_angle) * blade_length * BEND_LOWER_CONTROL_HEIGHT,
        lower_control_point.z + lean_dir.y * (sin(lower_angle) * animation_blade_length * BEND_LOWER_CONTROL_HEIGHT),
    );

    let upper_angle = total_rotation + wind_curve_rotation * 0.72 + rest_curve_rotation * 0.72;
    var upper_control_point = base_point;
    upper_control_point = vec3<f32>(
        upper_control_point.x + lean_dir.x * (sin(upper_angle) * animation_blade_length * BEND_UPPER_CONTROL_HEIGHT),
        upper_control_point.y + cos(upper_angle) * blade_length * BEND_UPPER_CONTROL_HEIGHT,
        upper_control_point.z + lean_dir.y * (sin(upper_angle) * animation_blade_length * BEND_UPPER_CONTROL_HEIGHT),
    );

    let bend_calmness = 1.0 - smoothstep(0.25, 0.85, wind_field * wind_strength);
    let bend_phase = hash21(noise_coord + vec2<f32>(19.19, 53.71)) * 6.2831853;
    let flutter_speed = mix(3.5, 6.0, hash21(noise_coord + vec2<f32>(73.17, 29.43)));
    let bend_wave = sin(u.time * flutter_speed + bend_phase);
    let bend = bend_wave * BEND_AMOUNT * animation_blade_length * bend_calmness;
    let bend_offset = cross_lean_dir * bend;

    lower_control_point = vec3<f32>(
        lower_control_point.x + bend_offset.x * BEND_LOWER_CONTROL_FRACTION,
        lower_control_point.y,
        lower_control_point.z + bend_offset.y * BEND_LOWER_CONTROL_FRACTION,
    );
    upper_control_point = vec3<f32>(
        upper_control_point.x + bend_offset.x * BEND_UPPER_CONTROL_FRACTION,
        upper_control_point.y,
        upper_control_point.z + bend_offset.y * BEND_UPPER_CONTROL_FRACTION,
    );
    tip_point = vec3<f32>(
        tip_point.x + bend_offset.x * BEND_TIP_FRACTION,
        tip_point.y,
        tip_point.z + bend_offset.y * BEND_TIP_FRACTION,
    );

    let inv_t = 1.0 - height_t;
    let blade_center = inv_t * inv_t * inv_t * base_point
        + 3.0 * inv_t * inv_t * height_t * lower_control_point
        + 3.0 * inv_t * height_t * height_t * upper_control_point
        + height_t * height_t * height_t * tip_point;

    var pos = blade_center;

    let visual_side_dir = camera_facing_side_dir(source_center, side_dir, height_t);
    let drawn_width = BLADE_BASE_WIDTH * TAPERED_WIDTH_SCALE;
    let regional_width = mix(HEIGHT_NOISE_THIN_WIDTH, 1.0, height_n);
    let clump_width_mul = mix(1.0, mix(CLUMP_WIDTH_MIN, CLUMP_WIDTH_MAX, shaped_random), clump_influence);
    let per_blade_width_mul = mix(1.0 + PER_BLADE_WIDTH_COMPENSATION, 1.0 - PER_BLADE_WIDTH_COMPENSATION, shaped_random);
    let blade_w = drawn_width * regional_width * clump_width_mul * per_blade_width_mul;
    pos = vec3<f32>(
        pos.x + visual_side_dir.x * side * blade_w,
        pos.y,
        pos.z + visual_side_dir.y * side * blade_w,
    );

    let cross_wind_dir = vec2<f32>(-wind_dir.y, wind_dir.x);
    let phase = dot(noise_coord, vec2<f32>(97.0, 151.0));
    let bob = sin(u.plant_bob_phase + phase) * PLANT_BOB_STRENGTH * height_t * height_t;
    pos = vec3<f32>(
        pos.x + cross_wind_dir.x * (bob * bob_strength),
        pos.y,
        pos.z + cross_wind_dir.y * (bob * bob_strength),
    );

    let scroll_noise_uv = noise_coord * 2.0 + vec2<f32>(u.time * 0.12, u.time * 0.08);
    let scroll_noise = noise_fast(scroll_noise_uv);
    let shaped_wave = clamp((scroll_noise - COLOR_WAVE_BIAS) * COLOR_WAVE_CONTRAST + COLOR_WAVE_BIAS, 0.0, 1.0);

    var out: VsOut;
    out.frag_color_wave = smoothstep(0.0, 1.0, shaped_wave);
    out.frag_noise_coord = floor(blade_pos2d * 0.5);
    out.frag_world_pos = pos;
    out.frag_ao = seed;
    out.frag_height = height_t;
    out.frag_side = side;
    out.frag_seed = seed;
    out.frag_wind_wave = wind_field * wind_strength;
    out.frag_hue_jitter = hash21(noise_coord + vec2<f32>(17.31, 89.77));
    out.frag_uv = in.uv;

    let view_pos = u.view * vec4<f32>(pos, 1.0);
    out.clip = u.projection * view_pos;
    return out;
}

fn glsl_mod(x: f32, y: f32) -> f32 {
    return x - y * floor(x / y);
}

fn apply_saturation(c: vec3<f32>, s: f32) -> vec3<f32> {
    let lum = dot(c, vec3<f32>(0.2126, 0.7152, 0.0722));
    return mix(vec3<f32>(lum), c, s);
}

fn blade_gradient(height: f32, bottom_multiplier: f32) -> f32 {
    let shaped = pow(clamp(height, 0.0, 1.0), max(u.blade_gradient_curve, 0.001));
    return mix(u.blade_gradient_bottom * bottom_multiplier, u.blade_gradient_top, shaped);
}

fn compute_point_lights(wpos: vec3<f32>, h: f32) -> vec3<f32> {
    var remain = vec3<f32>(1.0);
    var result = vec3<f32>(0.0);
    let nrm = vec3<f32>(0.0, 1.0, 0.0);
    let tip_boost = 0.35 + 0.65 * h;
    for (var i = 0; i < 16; i = i + 1) {
        if (i >= i32(u.point_light_count)) {
            break;
        }
        let to_light = u.point_light_pos[i].xyz - wpos;
        let r = u.point_light_radius[i].x;
        let dist_sq = dot(to_light, to_light);
        if (dist_sq >= r * r) {
            continue;
        }
        let dist = sqrt(dist_sq);
        let x = 1.0 - dist / r;
        let att = x * x * (3.0 - 2.0 * x);
        let ldir = to_light / max(dist, 1e-4);
        let wrap = clamp(dot(nrm, ldir) * 0.5 + 0.5, 0.0, 1.0);
        let strength = att * wrap * tip_boost;
        let contribution = u.point_light_color[i].xyz * strength;
        result = result + contribution * remain;
        remain = remain * clamp(vec3<f32>(1.0) - contribution, vec3<f32>(0.0), vec3<f32>(1.0));
    }
    return result;
}

@fragment
fn fs_main(in: VsOut) -> @location(0) vec4<f32> {
    let h = clamp(in.frag_height, 0.0, 1.0);
    let side = in.frag_side;
    let wind = clamp(in.frag_color_wave, 0.0, 1.0);

    let alpha = 1.0;
    var shape_color = vec3<f32>(1.0);
    var gradient_base: f32;

    if (u.style_vanilla > 0.5) {
        let segment_count = clamp(floor(h * SEGMENT_MAX_COUNT), 1.0, SEGMENT_MAX_COUNT);
        let band_v = h * segment_count / SEGMENT_MAX_COUNT;
        let variant = fract(sin(dot(in.frag_noise_coord, vec2<f32>(12.9898, 78.233))) * 43758.5453);
        let band_phase = floor(band_v * SEGMENT_BAND_VARIANTS + variant * 2.0);
        let band_brightness = mix(0.82, 1.0, glsl_mod(band_phase, 2.0));

        shape_color = vec3<f32>(band_brightness);
        gradient_base = 1.0;
    } else {
        gradient_base = TAPERED_GRADIENT_BASE_SCALE;
    }

    let base_green = vec3<f32>(0.60, 0.47, 0.27);
    let tip_green = vec3<f32>(1.00, 0.85, 0.50);
    let dark_green = vec3<f32>(0.30, 0.23, 0.14);

    let color_var = hash21(floor(in.frag_world_pos.xz * 0.5));
    let raw_grad = pow(h, 0.65);
    let pixel_steps = 6.0;
    let height_grad = floor(raw_grad * pixel_steps) / pixel_steps;

    var grass_color = mix(base_green, tip_green, height_grad);
    grass_color = mix(grass_color, dark_green, color_var * 0.25);

    let hue_shift = (in.frag_hue_jitter - 0.5) * HUE_JITTER_MAX;
    grass_color = vec3<f32>(
        grass_color.x * (1.0 + hue_shift),
        grass_color.y * (1.0 + hue_shift * 0.5),
        grass_color.z,
    );
    grass_color = grass_color * mix(0.92, 1.08, in.frag_hue_jitter);

    let gradient = blade_gradient(h, gradient_base);
    let wave_multiplier = mix(WAVE_DARK_MULTIPLIER, WAVE_BRIGHT_MULTIPLIER, wind);

    let decorative_multiplier = shape_color * gradient * wave_multiplier;
    var color = grass_color * decorative_multiplier;

    let normal = normalize(vec3<f32>(side * 0.3, 1.0, 0.0));
    let diffuse = max(dot(normal, u.light_dir), 0.0) * u.diffuse;
    let lighting = u.ambient + diffuse;

    color = color * lighting;

    if (u.point_light_count > 0u) {
        color = color + grass_color * compute_point_lights(in.frag_world_pos, h);
    }

    let edge_darken = 1.0 - abs(side) * 0.15;
    color = color * edge_darken;

    color = clamp(color * u.grass_brightness, vec3<f32>(0.0), vec3<f32>(1.0));
    color = pow(color, vec3<f32>(1.0 / 2.2));

    if (u.fog_density > 0.0) {
        let dist = length(in.frag_world_pos - u.camera_pos);
        let fog_dist = max(0.0, dist - u.fog_start);
        var fog_factor = 1.0 - exp(-fog_dist * u.fog_density);
        fog_factor = clamp(fog_factor, 0.0, 1.0);
        let fog_gamma = pow(u.fog_color, vec3<f32>(1.0 / 2.2));
        color = mix(color, fog_gamma, fog_factor);
    }

    return vec4<f32>(apply_saturation(color, u.saturation), alpha);
}
"#;

    pub fn new(device: &wgpu::Device) -> Self {
        let module = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("grass shader"),
            source: wgpu::ShaderSource::Wgsl(Self::WGSL.into()),
        });

        let uniform_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("grass uniform layout"),
            entries: &[wgpu::BindGroupLayoutEntry {
                binding: 0,
                visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                ty: wgpu::BindingType::Buffer {
                    ty: wgpu::BufferBindingType::Uniform,
                    has_dynamic_offset: false,
                    min_binding_size: wgpu::BufferSize::new(
                        std::mem::size_of::<GrassParams>() as u64
                    ),
                },
                count: None,
            }],
        });

        let texture_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("grass texture layout"),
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
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 2,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Texture {
                        sample_type: wgpu::TextureSampleType::Float { filterable: true },
                        view_dimension: wgpu::TextureViewDimension::D2,
                        multisampled: false,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 3,
                    visibility: wgpu::ShaderStages::VERTEX_FRAGMENT,
                    ty: wgpu::BindingType::Sampler(wgpu::SamplerBindingType::Filtering),
                    count: None,
                },
            ],
        });

        let uniform_buf = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("grass uniform"),
            size: std::mem::size_of::<GrassParams>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("grass uniform bind group"),
            layout: &uniform_layout,
            entries: &[wgpu::BindGroupEntry {
                binding: 0,
                resource: uniform_buf.as_entire_binding(),
            }],
        });

        Self {
            module,
            bind_group_layout: uniform_layout,
            texture_bind_group_layout: Some(texture_layout),
            uniform_buf,
            bind_group,
        }
    }

    pub fn module(&self) -> &wgpu::ShaderModule {
        &self.module
    }

    pub fn bind_group_layout(&self) -> &wgpu::BindGroupLayout {
        &self.bind_group_layout
    }

    pub fn texture_bind_group_layout(&self) -> Option<&wgpu::BindGroupLayout> {
        self.texture_bind_group_layout.as_ref()
    }

    pub fn take_texture_bind_group_layout(&mut self) -> Option<wgpu::BindGroupLayout> {
        self.texture_bind_group_layout.take()
    }

    pub fn bind_group(&self) -> &wgpu::BindGroup {
        &self.bind_group
    }

    /// Пишет все параметры травы одной записью (C# — SetView/SetProjection/
    /// SetLightDir/... десятками `Uniform*`).
    pub fn write_params(&self, queue: &wgpu::Queue, params: &GrassParams) {
        queue.write_buffer(&self.uniform_buf, 0, bytemuck::bytes_of(params));
    }

    /// Каноничный набор: view, proj, свет, время, туман, точечные света.
    #[allow(clippy::too_many_arguments)]
    pub fn write_frame(
        &self,
        queue: &wgpu::Queue,
        view: glam::Mat4,
        projection: glam::Mat4,
        light_dir: Vec3,
        time: f32,
        camera_pos: Vec3,
        ambient: f32,
        diffuse: f32,
        fog_density: f32,
        fog_color: Vec3,
        fog_start: f32,
        point_light_count: usize,
        point_light_pos: &[f32],
        point_light_radius: &[f32],
        point_light_color: &[f32],
    ) {
        let mut p = GrassParams::default();
        p.view = view.to_cols_array_2d();
        p.projection = projection.to_cols_array_2d();
        p.light_dir = light_dir.to_array();
        p.time = time;
        p.camera_pos = camera_pos.to_array();
        p.ambient = ambient;
        p.diffuse = diffuse;
        p.fog_density = fog_density;
        p.fog_color = fog_color.to_array();
        p.fog_start = fog_start;

        let count = point_light_count.min(16);
        p.point_light_count = count as u32;
        for i in 0..count {
            if let Some(o) = point_light_pos.get(i * 3..i * 3 + 3) {
                p.point_light_pos[i] = [o[0], o[1], o[2], 0.0];
            }
            p.point_light_radius[i] =
                [point_light_radius.get(i).copied().unwrap_or(0.0), 0.0, 0.0, 0.0];
            if let Some(o) = point_light_color.get(i * 3..i * 3 + 3) {
                p.point_light_color[i] = [o[0], o[1], o[2], 0.0];
            }
        }

        self.write_params(queue, &p);
    }
}
