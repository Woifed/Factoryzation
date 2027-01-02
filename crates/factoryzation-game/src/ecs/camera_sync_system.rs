use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};

use glam::{Mat4, Vec3};

use factoryzation_common::ecs::components::{
    CCamera, CCameraMatrices, CEyePosition, CMoveInput, CPosition, CPlayerScale, CGravity,
    CParkour, PlayerMovementState,
};
use factoryzation_common::math::MathHelper;

pub const EYE_HEIGHT: f32 = 1.62;
pub const CROUCH_EYE_OFFSET: f32 = 0.4;
pub const NEAR_PLANE: f32 = 0.1;
pub const FAR_PLANE: f32 = 2000.0;
/// Нижняя граница near-планы: при микро-масштабе игрока (`/scale set 0.01x`)
/// глаза почти на полу, и фиксированный near=0.1 клипил ближайшие блоки.
/// С reversed-Z точность глубины логарифмическая, поэтому почти любой
/// маленький near безопасен для Depth32Float.
const MIN_NEAR_PLANE: f32 = 0.0005;
const SPRINT_FOV_BOOST: f32 = 10.0;
const WALL_RUN_FOV_BOOST: f32 = 20.0;
const FOV_LERP_SPEED: f32 = 14.0;
const WALL_RUN_FOV_BUFFER_DURATION: f32 = 1.0;
const WALL_RUN_TILT_DEGREES: f32 = 12.0;
const TILT_SMOOTH_IN: f32 = 8.0;
const TILT_SMOOTH_OUT: f32 = 5.0;
const AIM_FOV_MULTIPLIER: f32 = 0.8;

/// Р‘Р°Р·РѕРІС‹Р№ FOV (Р°С‚РѕРјР°СЂРЅРѕ, С‚.Рє. РјРµРЅСЏРµС‚СЃСЏ РёР· РЅР°СЃС‚СЂРѕРµРє/UI).
static BASE_FOV_BITS: AtomicU32 = AtomicU32::new(70f32.to_bits());
/// РђРєС‚РёРІРµРЅ Р»Рё РїСЂРёС†РµР» (ADS) вЂ” РІР»РёСЏРµС‚ РЅР° FOV.
static AIM_ACTIVE: AtomicBool = AtomicBool::new(false);
/// Текущая near-плана камеры (записывается `update`, читается рендером
/// для реконструкции глубины в DOF-шейдере).
static CAM_NEAR_BITS: AtomicU32 = AtomicU32::new(NEAR_PLANE.to_bits());

pub fn base_fov() -> f32 {
    f32::from_bits(BASE_FOV_BITS.load(Ordering::Relaxed))
}

pub fn set_base_fov(v: f32) {
    BASE_FOV_BITS.store(v.to_bits(), Ordering::Relaxed);
}

pub fn camera_near() -> f32 {
    f32::from_bits(CAM_NEAR_BITS.load(Ordering::Relaxed))
}

pub fn set_camera_near(v: f32) {
    CAM_NEAR_BITS.store(v.to_bits(), Ordering::Relaxed);
}

pub fn aim_active() -> bool {
    AIM_ACTIVE.load(Ordering::Relaxed)
}

pub fn set_aim_active(v: bool) {
    AIM_ACTIVE.store(v, Ordering::Relaxed);
}

/// РЎРёРЅС…СЂРѕРЅРёР·Р°С†РёСЏ РєР°РјРµСЂС‹ Р»РѕРєР°Р»СЊРЅРѕРіРѕ РёРіСЂРѕРєР°: РїРѕР·РёС†РёСЏ РіР»Р°Р·, view/projection
/// РјР°С‚СЂРёС†С‹, FOV-Р±СѓСЃС‚С‹ СЃРїСЂРёРЅС‚Р°/wall-run Рё РЅР°РєР»РѕРЅ РєР°РјРµСЂС‹ РЅР° wall-run.
pub fn update(world: &mut archetypes::World, dt: f32, aspect_ratio: f32) {
    let mut query = world.query::<(
        &mut CPosition,
        &mut CCamera,
        &mut CMoveInput,
        &mut CEyePosition,
        &mut CCameraMatrices,
        &mut CParkour,
        &mut CPlayerScale,
        &mut CGravity,
    )>();
    for (_entity, (pos, _cam, input, eye, matrices, parkour, scale, gravity)) in query.iter() {
        let s = scale.value;
        let up = (-gravity.dir).normalize();

        let eye_offset = if input.crouch_held {
            EYE_HEIGHT - CROUCH_EYE_OFFSET
        } else {
            EYE_HEIGHT
        } * s;
        eye.value = pos.value + up * eye_offset;

        let yaw_rad = input.yaw.to_radians();
        let pitch_rad = input.pitch.to_radians();

        let forward = orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, up);

        let should_tilt = parkour.state == PlayerMovementState::WallRunning;
        let mut target_tilt = 0.0f32;
        if should_tilt && parkour.wall_normal.length_squared() > 0.001 {
            let h_forward = orientation_forward_from_yaw_pitch(yaw_rad, 0.0, up);
            let h_right = h_forward.cross(up).normalize();
            let dot = h_right.dot(parkour.wall_normal);
            target_tilt = -dot * WALL_RUN_TILT_DEGREES;
        }

        let smooth_speed = if target_tilt > parkour.wall_run_tilt.abs() {
            TILT_SMOOTH_IN
        } else {
            TILT_SMOOTH_OUT
        };
        parkour.wall_run_tilt = MathHelper::lerp(
            parkour.wall_run_tilt,
            target_tilt,
            smooth_speed * dt,
        );

        let mut up = up;
        if parkour.wall_run_tilt.abs() > 0.01 {
            let tilt_rad = parkour.wall_run_tilt.to_radians();
            up = QuatCompat::rotate_axis_angle(forward, tilt_rad, up);
        }

        if parkour.state == PlayerMovementState::WallRunning {
            parkour.wall_run_fov_buffer_timer = WALL_RUN_FOV_BUFFER_DURATION;
        } else {
            parkour.wall_run_fov_buffer_timer =
                (parkour.wall_run_fov_buffer_timer - dt).max(0.0);
        }

        let target_fov = if parkour.wall_run_fov_buffer_timer > 0.0 {
            base_fov() + WALL_RUN_FOV_BOOST
        } else if parkour.is_sprinting {
            base_fov() + SPRINT_FOV_BOOST
        } else if aim_active() {
            base_fov() * AIM_FOV_MULTIPLIER
        } else {
            base_fov()
        };
        matrices.current_fov = MathHelper::lerp(
            matrices.current_fov,
            target_fov,
            FOV_LERP_SPEED * dt,
        );

        matrices.view = Mat4::look_at_rh(eye.value, eye.value + forward, up);
        // Near-плана масштабируется вместе с игроком: при 0.01x глаза в ~1.6 см
        // от пола, и фиксированный near=0.1 клипил все ближайшие блоки
        // («смотреть сквозь блоки»). Reversed-Z: near/far намеренно переставлены
        // — плоскости проходят в `perspective_rh` как (far, near), поэтому
        // depth near→1.0, far→0.0, и Precision глубины не зависит от удаления.
        // Потребители глубины (DOF-шейдер через `camera_near`, clear 0.0,
        // Greater/Equal depth-compare) учётивают reversed-Z.
        let near = (NEAR_PLANE * s).max(MIN_NEAR_PLANE);
        set_camera_near(near);
        matrices.projection = Mat4::perspective_rh(
            matrices.current_fov.to_radians(),
            aspect_ratio,
            FAR_PLANE,
            near,
        );
    }
}

/// Р’СЂР°С‰РµРЅРёРµ РІРµРєС‚РѕСЂР° РІРѕРєСЂСѓРі РѕСЃРё (Р·Р°РјРµРЅР° `Matrix4x4.CreateFromAxisAngle`).
struct QuatCompat;

impl QuatCompat {
    fn rotate_axis_angle(axis: Vec3, angle: f32, v: Vec3) -> Vec3 {
        glam::Quat::from_axis_angle(axis.normalize(), angle) * v
    }
}

pub fn get_forward(input: &CMoveInput, up: Vec3) -> Vec3 {
    let yaw_rad = input.yaw.to_radians();
    let pitch_rad = input.pitch.to_radians();
    orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, up)
}

pub fn get_orientation(input: &CMoveInput) -> (Vec3, Vec3, Vec3) {
    get_orientation_with_up(input, Vec3::Y)
}

pub fn get_orientation_with_up(input: &CMoveInput, up: Vec3) -> (Vec3, Vec3, Vec3) {
    let up = up.normalize();
    let forward = get_forward(input, up);
    let right = forward.cross(up).normalize();
    let up = right.cross(forward).normalize();
    (forward, right, up)
}

/// В«РЎРµРІРµСЂВ» вЂ” РіРѕСЂРёР·РѕРЅС‚Р°Р»СЊРЅР°СЏ РїСЂРѕРµРєС†РёСЏ РјРёСЂРѕРІРѕРіРѕ Y РЅР° РїР»РѕСЃРєРѕСЃС‚СЊ, РїРµСЂРїРµРЅРґРёРєСѓР»СЏСЂРЅСѓСЋ up.
pub fn get_north(up: Vec3) -> Vec3 {
    if up.y.abs() < 0.99 {
        (Vec3::Y - up * Vec3::Y.dot(up)).normalize()
    } else {
        (Vec3::Z - up * Vec3::Z.dot(up)).normalize()
    }
}

pub fn orientation_forward_from_yaw_pitch(yaw_rad: f32, pitch_rad: f32, up: Vec3) -> Vec3 {
    let north = get_north(up);
    let east = north.cross(up).normalize();
    let horizontal = north * yaw_rad.cos() + east * yaw_rad.sin();
    let mut forward = horizontal * pitch_rad.cos() + up * pitch_rad.sin();
    if forward.length_squared() < 0.001 {
        forward = horizontal;
    }
    forward.normalize()
}

/// РћР±СЂР°С‚РЅРѕРµ РїСЂРµРѕР±СЂР°Р·РѕРІР°РЅРёРµ: РЅР°РїСЂР°РІР»РµРЅРёРµ в†’ (yaw, pitch) РІ РіСЂР°РґСѓСЃР°С….
pub fn yaw_pitch_from_direction(direction: Vec3, up: Vec3) -> (f32, f32) {
    let up = up.normalize();
    let pitch_rad = (direction.dot(up)).clamp(-1.0, 1.0).asin();
    let horizontal = direction - up * direction.dot(up);
    let h_len = horizontal.length();
    if h_len < 0.001 {
        return (0.0, pitch_rad.to_degrees());
    }
    let north = get_north(up);
    let east = north.cross(up).normalize();
    let cos_yaw = (horizontal / h_len).dot(north);
    let sin_yaw = (horizontal / h_len).dot(east);
    let yaw_rad = sin_yaw.atan2(cos_yaw);
    (yaw_rad.to_degrees(), pitch_rad.to_degrees())
}

/// РћСЂС‚РѕРЅРѕСЂРјРёСЂРѕРІР°РЅРЅС‹Р№ Р±Р°Р·РёСЃ РєР°РјРµСЂС‹ (РІ C# вЂ” РєРѕСЂС‚РµР¶/СЃС‚СЂСѓРєС‚СѓСЂР° СЃ
/// `.Forward/.Right/.Up`).
#[derive(Clone, Copy, Debug)]
pub struct Orientation {
    pub forward: Vec3,
    pub right: Vec3,
    pub up: Vec3,
}

/// C#: СЃС‚Р°С‚РёС‡РµСЃРєРёР№ РєР»Р°СЃСЃ `CameraSyncSystem` вЂ” РѕР±С‘СЂС‚РєР° РЅР°Рґ СЃРІРѕР±РѕРґРЅС‹РјРё
/// С„СѓРЅРєС†РёСЏРјРё СЌС‚РѕРіРѕ РјРѕРґСѓР»СЏ (РїРµСЂРµРЅРѕСЃ РёСЃРїРѕР»СЊР·СѓРµС‚ РѕР±Р° СЃС‚РёР»СЏ РІС‹Р·РѕРІР°).
pub struct CameraSyncSystem;

impl CameraSyncSystem {
    pub const EYE_HEIGHT: f32 = EYE_HEIGHT;

    pub fn eye_height() -> f32 {
        EYE_HEIGHT
    }

    pub fn camera_near() -> f32 {
        camera_near()
    }

    pub fn base_fov() -> f32 {
        base_fov()
    }

    pub fn set_base_fov(v: f32) {
        set_base_fov(v);
    }

    pub fn aim_active() -> bool {
        aim_active()
    }

    pub fn set_aim_active(v: bool) {
        set_aim_active(v);
    }

    pub fn update(world: &mut archetypes::World, dt: f32, aspect_ratio: f32) {
        update(world, dt, aspect_ratio);
    }

    pub fn get_forward(input: &CMoveInput, up: Vec3) -> Vec3 {
        get_forward(input, up)
    }

    /// Р’ C# РІРѕР·РІСЂР°С‰Р°Р» СЃС‚СЂСѓРєС‚СѓСЂСѓ СЃ `.Forward/.Right/.Up`; СЃРІРѕР±РѕРґРЅР°СЏ С„СѓРЅРєС†РёСЏ
    /// `get_orientation_with_up` РІРѕР·РІСЂР°С‰Р°РµС‚ РєРѕСЂС‚РµР¶ вЂ” Р·РґРµСЃСЊ СѓРїР°РєРѕРІС‹РІР°РµРј.
    pub fn get_orientation(input: &CMoveInput, up: Vec3) -> Orientation {
        let (forward, right, up) = get_orientation_with_up(input, up);
        Orientation { forward, right, up }
    }

    pub fn get_north(up: Vec3) -> Vec3 {
        get_north(up)
    }

    pub fn orientation_forward_from_yaw_pitch(yaw_rad: f32, pitch_rad: f32, up: Vec3) -> Vec3 {
        orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, up)
    }

    pub fn yaw_pitch_from_direction(direction: Vec3, up: Vec3) -> (f32, f32) {
        yaw_pitch_from_direction(direction, up)
    }
}
