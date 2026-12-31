use std::collections::{HashMap, HashSet};
use std::sync::Arc;

use glam::{Mat4, Vec3};

use super::abstractions::IAnimationPlayer;
use super::bb_math_helper::BbMathHelper;
use super::bb_model_data::{BbAnimationData, BbBone, BbKeyframe, BbModelData};

/// Дельты анимации для одной кости за кадр.
#[derive(Clone, Copy)]
struct AnimDelta {
    rotation: Option<Vec3>,
    position: Option<Vec3>,
    scale: Vec3,
}

impl Default for AnimDelta {
    fn default() -> Self {
        Self {
            rotation: None,
            position: None,
            scale: Vec3::ONE,
        }
    }
}

/// Воспроизведение анимаций bbmodel (аналог `BbAnimationPlayer` из C#).
///
/// Конвенция матриц: C# `A * B` (row-vector) эквивалентен glam `B * A`
/// (column-vector), поэтому произведения переставлены.
pub struct BbAnimationPlayer {
    model: Arc<BbModelData>,
    #[allow(dead_code)]
    animations: HashMap<String, BbAnimationData>,
    sorted_bones: Vec<BbBone>,
    rest_pose_world_transforms: HashMap<String, Mat4>,
    current_anim: Option<BbAnimationData>,
    current_anim_name: String,
    current_time: f32,
    #[allow(dead_code)]
    frame_count: i32,

    pub debug: bool,
    pub bone_transforms: HashMap<String, Mat4>,
    pub animated_world_transforms: HashMap<String, Mat4>,
}

impl BbAnimationPlayer {
    pub fn new(model: BbModelData) -> Self {
        Self::from_arc(Arc::new(model))
    }

    /// Конструктор по разделяемой модели (без клонирования текстуры/геометрии).
    pub fn from_arc(model: Arc<BbModelData>) -> Self {
        let animations = model.animations.clone();
        let sorted_bones = sort_bones_by_hierarchy(&model);
        let rest_pose_world_transforms = compute_rest_pose_world_transforms(&model, &sorted_bones);

        let mut bone_transforms = HashMap::new();
        let mut animated_world_transforms = HashMap::new();
        for bone in &sorted_bones {
            bone_transforms.insert(bone.uuid.clone(), Mat4::IDENTITY);
            let rest = rest_pose_world_transforms
                .get(&bone.uuid)
                .copied()
                .unwrap_or(Mat4::IDENTITY);
            animated_world_transforms.insert(bone.uuid.clone(), rest);
        }

        Self {
            model,
            animations,
            sorted_bones,
            rest_pose_world_transforms,
            current_anim: None,
            current_anim_name: String::new(),
            current_time: 0.0,
            frame_count: 0,
            debug: false,
            bone_transforms,
            animated_world_transforms,
        }
    }

    pub fn time(&self) -> f32 {
        self.current_time
    }

    pub fn get_animation_length(&self, animation_name: &str) -> f32 {
        self.animations
            .get(animation_name)
            .map(|a| a.length)
            .unwrap_or(0.0)
    }

    pub fn update(&mut self, delta_time: f32) {
        let Some(anim) = self.current_anim.clone() else {
            return;
        };

        self.current_time += delta_time;

        let length = anim.length;
        if length <= 0.0 {
            return;
        }

        match anim.loop_mode.as_str() {
            "loop" => {
                self.current_time = self.current_time % length;
            }
            "once" | "hold" => {
                if self.current_time >= length {
                    self.current_time = length;
                }
            }
            _ => {}
        }

        self.evaluate_animation(&anim, self.current_time);
    }

    fn evaluate_animation(&mut self, anim: &BbAnimationData, time: f32) {
        let log = self.debug && self.frame_count < 3;
        if log {
            println!("[BbAnim] === Frame {} t={:.4}s ===", self.frame_count, time);
            self.frame_count += 1;
        }

        let mut anim_deltas: HashMap<String, AnimDelta> = HashMap::new();
        for bone in &self.sorted_bones {
            anim_deltas.insert(bone.uuid.clone(), AnimDelta::default());
        }

        for (bone_uuid, animator) in &anim.animators {
            // Группировка кейфреймов по каналам + сортировка по времени.
            let mut channel_keyframes: HashMap<String, Vec<BbKeyframe>> = HashMap::new();
            for kf in &animator.keyframes {
                channel_keyframes
                    .entry(kf.channel.clone())
                    .or_default()
                    .push(kf.clone());
            }

            let Some(delta) = anim_deltas.get_mut(bone_uuid) else {
                continue;
            };

            for (channel, keyframes) in &mut channel_keyframes {
                keyframes.sort_by(|a, b| a.time.partial_cmp(&b.time).unwrap_or(std::cmp::Ordering::Equal));
                let value = evaluate_channel(keyframes, time);

                match channel.as_str() {
                    "position" => delta.position = Some(value),
                    "rotation" => delta.rotation = Some(value),
                    "scale" => delta.scale = value,
                    _ => {}
                }
            }
        }

        let mut anim_world: HashMap<String, Mat4> = HashMap::new();

        for bone in &self.sorted_bones {
            let delta = anim_deltas
                .get(&bone.uuid)
                .copied()
                .unwrap_or_default();

            let mut bone_origin_local = bone.origin * (1.0 / 16.0);

            if let Some(parent_uuid) = bone.parent_uuid.as_deref() {
                if let Some(parent) = find_bone(&self.model, parent_uuid) {
                    bone_origin_local -= parent.origin * (1.0 / 16.0);
                }
            }

            let position_offset = delta
                .position
                .map(|p| p * (1.0 / 16.0))
                .unwrap_or(Vec3::ZERO);
            let animated_rotation = bone.rotation + delta.rotation.unwrap_or(Vec3::ZERO);

            let scale_matrix = Mat4::from_scale(delta.scale);
            let rot_matrix = BbMathHelper::create_from_euler_degrees(animated_rotation);
            let anim_origin_mat = Mat4::from_translation(bone_origin_local + position_offset);

            // C#: scaleMatrix * rotMatrix * animOriginMat (* parentWorld)
            let mut world_transform = anim_origin_mat * rot_matrix * scale_matrix;

            if let Some(parent_uuid) = bone.parent_uuid.as_deref() {
                if let Some(&parent_world) = anim_world.get(parent_uuid) {
                    world_transform = parent_world * world_transform;
                }
            }

            anim_world.insert(bone.uuid.clone(), world_transform);

            if log {
                println!(
                    "[BbAnim] Bone '{}' uuid={}",
                    bone.name, bone.uuid
                );
                println!("  restRot={} restOrigin={}({})", bone.rotation, bone.origin, bone_origin_local);
                println!(
                    "  deltaRot={:?} deltaPos={:?} scale={}",
                    delta.rotation, delta.position, delta.scale
                );
                println!("  parent={:?}", bone.parent_uuid);
            }
        }

        for bone in &self.sorted_bones {
            if let Some(&anim_w) = anim_world.get(&bone.uuid) {
                self.bone_transforms.insert(bone.uuid.clone(), anim_w);
                self.animated_world_transforms
                    .insert(bone.uuid.clone(), anim_w);
            }
        }
    }

    fn reset_all_bones(&mut self) {
        for bone in &self.sorted_bones {
            let rest = self
                .rest_pose_world_transforms
                .get(&bone.uuid)
                .copied()
                .unwrap_or(Mat4::IDENTITY);
            self.bone_transforms.insert(bone.uuid.clone(), rest);
            self.animated_world_transforms
                .insert(bone.uuid.clone(), rest);
        }
    }
}

impl IAnimationPlayer for BbAnimationPlayer {
    fn is_playing(&self) -> bool {
        self.current_anim.is_some()
    }

    fn current_animation(&self) -> &str {
        &self.current_anim_name
    }

    fn play(&mut self, animation_name: &str) {
        if self.current_anim_name == animation_name && self.current_anim.is_some() {
            return;
        }

        if let Some(anim) = self.animations.get(animation_name).cloned() {
            self.current_anim = Some(anim);
            self.current_anim_name = animation_name.to_string();
            self.current_time = 0.0;
            self.frame_count = 0;

            if self.debug {
                println!(
                    "[BbAnim] Playing '{}', length={}s, loop={}",
                    animation_name,
                    self.current_anim.as_ref().map(|a| a.length).unwrap_or(0.0),
                    self.current_anim.as_ref().map(|a| a.loop_mode.as_str()).unwrap_or("")
                );
                if let Some(anim) = &self.current_anim {
                    for (key, value) in &anim.animators {
                        println!(
                            "[BbAnim]   Animator bone={}, keyframes={}",
                            key,
                            value.keyframes.len()
                        );
                        for kf in &value.keyframes {
                            println!(
                                "[BbAnim]     ch={} t={:.3} interp={} val={:?}",
                                kf.channel, kf.time, kf.interpolation, kf.value
                            );
                        }
                    }
                }
            }
        }
    }

    fn stop(&mut self) {
        self.current_anim = None;
        self.current_anim_name.clear();
        self.current_time = 0.0;
        self.reset_all_bones();
    }

    fn update(&mut self, delta_time: f32) {
        BbAnimationPlayer::update(self, delta_time);
    }

    fn animated_world_transforms(&self) -> &HashMap<String, Mat4> {
        &self.animated_world_transforms
    }
}

fn find_bone<'a>(model: &'a BbModelData, uuid: &str) -> Option<&'a BbBone> {
    model.bones.iter().find(|b| b.uuid == uuid)
}

fn sort_bones_by_hierarchy(model: &BbModelData) -> Vec<BbBone> {
    let mut bone_by_uuid: HashMap<&str, &BbBone> = HashMap::new();
    for bone in &model.bones {
        bone_by_uuid.insert(&bone.uuid, bone);
    }

    let mut sorted: Vec<BbBone> = Vec::new();
    let mut visited: HashSet<String> = HashSet::new();

    for bone in &model.bones {
        let parent_missing = bone
            .parent_uuid
            .as_deref()
            .map(|p| !bone_by_uuid.contains_key(p))
            .unwrap_or(true);
        if parent_missing {
            add_bone_and_children(bone, &bone_by_uuid, &mut sorted, &mut visited);
        }
    }

    for bone in &model.bones {
        if !visited.contains(&bone.uuid) {
            sorted.push(bone.clone());
            visited.insert(bone.uuid.clone());
        }
    }

    sorted
}

fn add_bone_and_children(
    bone: &BbBone,
    bone_by_uuid: &HashMap<&str, &BbBone>,
    sorted: &mut Vec<BbBone>,
    visited: &mut HashSet<String>,
) {
    if visited.contains(&bone.uuid) {
        return;
    }
    visited.insert(bone.uuid.clone());
    sorted.push(bone.clone());

    for child_uuid in &bone.children_uuids {
        if let Some(&child) = bone_by_uuid.get(child_uuid.as_str()) {
            add_bone_and_children(child, bone_by_uuid, sorted, visited);
        }
    }
}

fn compute_rest_pose_world_transforms(
    model: &BbModelData,
    sorted_bones: &[BbBone],
) -> HashMap<String, Mat4> {
    let mut rest_pose: HashMap<String, Mat4> = HashMap::new();

    let mut rest_local: HashMap<String, Mat4> = HashMap::new();
    for bone in sorted_bones {
        rest_local.insert(
            bone.uuid.clone(),
            BbMathHelper::create_from_euler_degrees(bone.rotation),
        );
    }

    for bone in sorted_bones {
        let mut bone_origin_local = bone.origin * (1.0 / 16.0);

        if let Some(parent_uuid) = bone.parent_uuid.as_deref() {
            if let Some(parent) = find_bone(model, parent_uuid) {
                bone_origin_local -= parent.origin * (1.0 / 16.0);
            }
        }

        let bone_origin_mat = Mat4::from_translation(bone_origin_local);

        // C#: restLocal * boneOriginMat (* parentWorld)
        let mut world_transform = bone_origin_mat * rest_local[&bone.uuid];

        if let Some(parent_uuid) = bone.parent_uuid.as_deref() {
            if let Some(&parent_world) = rest_pose.get(parent_uuid) {
                world_transform = parent_world * world_transform;
            }
        }

        rest_pose.insert(bone.uuid.clone(), world_transform);
    }

    rest_pose
}

/// Оценка канала на момент `time` (сверено с Figura Interpolation).
fn evaluate_channel(keyframes: &[BbKeyframe], time: f32) -> Vec3 {
    if keyframes.is_empty() {
        return Vec3::ZERO;
    }

    if time <= keyframes[0].time {
        return keyframes[0].value.unwrap_or(Vec3::ZERO);
    }

    if time >= keyframes[keyframes.len() - 1].time {
        return keyframes[keyframes.len() - 1].value.unwrap_or(Vec3::ZERO);
    }

    let mut prev_index = 0;
    let mut next_index = keyframes.len() - 1;
    for i in 0..keyframes.len() - 1 {
        if time >= keyframes[i].time && time <= keyframes[i + 1].time {
            prev_index = i;
            next_index = i + 1;
            break;
        }
    }

    let prev = &keyframes[prev_index];
    let next = &keyframes[next_index];

    let range = next.time - prev.time;
    let mut t_norm = if range > 1e-4 {
        (time - prev.time) / range
    } else {
        0.0
    };
    t_norm = t_norm.clamp(0.0, 1.0);

    // Концы сегмента: p_start = prev.targetB (data_points[1]),
    // p_end = next.targetA (data_points[0]).
    let a = prev.value_out.or(prev.value).unwrap_or(Vec3::ZERO);
    let b = next.value.unwrap_or(Vec3::ZERO);

    // Правило выбора интерполяции сегмента: segInterp = (next == bezier)
    // ? bezier : prev.
    let seg_interp = if next.interpolation == "bezier" {
        "bezier"
    } else {
        prev.interpolation.as_str()
    };

    if seg_interp == "step" {
        return a;
    }

    if seg_interp == "bezier" {
        // Время (ось X): [0, prev.right_time, next.left_time, 1].
        let rt = prev.bezier_right_time;
        let lt = next.bezier_left_time;

        // Значение (ось Y): ручки — смещения.
        let p0 = a;
        let p1 = a + prev.bezier_right;
        let p2 = b + next.bezier_left;
        let p3 = b;

        return Vec3::new(
            cubic_bezier(bezier_find_t(t_norm as f64, 0.0, rt.x as f64, lt.x as f64, 1.0) as f32, p0.x, p1.x, p2.x, p3.x),
            cubic_bezier(bezier_find_t(t_norm as f64, 0.0, rt.y as f64, lt.y as f64, 1.0) as f32, p0.y, p1.y, p2.y, p3.y),
            cubic_bezier(bezier_find_t(t_norm as f64, 0.0, rt.z as f64, lt.z as f64, 1.0) as f32, p0.z, p1.z, p2.z, p3.z),
        );
    }

    if seg_interp == "catmullrom" {
        // Соседи с зацикливанием — как Figura Interpolation.CATMULLROM.
        let p0 = if prev_index > 0 {
            keyframes[prev_index - 1]
                .value_out
                .or(keyframes[prev_index - 1].value)
                .unwrap_or(a)
        } else {
            keyframes[keyframes.len() - 1]
                .value_out
                .or(keyframes[keyframes.len() - 1].value)
                .unwrap_or(a)
        };
        let p3 = if next_index < keyframes.len() - 1 {
            keyframes[next_index + 1].value.unwrap_or(b)
        } else {
            keyframes[0].value.unwrap_or(b)
        };
        return catmull_rom(p0, a, b, p3, t_norm);
    }

    a.lerp(b, t_norm)
}

fn cubic_bezier(t: f32, p0: f32, p1: f32, p2: f32, p3: f32) -> f32 {
    let u = 1.0 - t;
    p0 * u * u * u + 3.0 * p1 * u * u * t + 3.0 * p2 * u * t * t + p3 * t * t * t
}

fn cubic_bezier_deriv(t: f64, p0: f64, p1: f64, p2: f64, p3: f64) -> f64 {
    let u = 1.0 - t;
    3.0 * (p1 - p0) * u * u + 6.0 * (p2 - p1) * u * t + 3.0 * (p3 - p2) * t * t
}

fn bezier_find_t(x: f64, p0: f64, p1: f64, p2: f64, p3: f64) -> f64 {
    const TOLERANCE: f64 = 1e-4;
    let mut t = 0.5;
    for _ in 0..100 {
        let bx = cubic_bezier(t as f32, p0 as f32, p1 as f32, p2 as f32, p3 as f32) as f64;
        let dx = cubic_bezier_deriv(t, p0, p1, p2, p3);
        if dx == 0.0 {
            break;
        }
        let t_new = t - (bx - x) / dx;
        if (t_new - t).abs() < TOLERANCE {
            return t_new;
        }
        t = t_new;
    }
    t
}

fn catmull_rom(p0: Vec3, p1: Vec3, p2: Vec3, p3: Vec3, t: f32) -> Vec3 {
    let t2 = t * t;
    let t3 = t2 * t;
    0.5 * ((2.0 * p1)
        + (-p0 + p2) * t
        + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
        + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn kf(time: f32, interp: &str, value: Vec3) -> BbKeyframe {
        BbKeyframe {
            channel: "position".to_string(),
            time,
            interpolation: interp.to_string(),
            value: Some(value),
            ..Default::default()
        }
    }

    #[test]
    fn evaluate_channel_linear_and_step() {
        let linear = vec![kf(0.0, "linear", Vec3::ZERO), kf(1.0, "linear", Vec3::splat(10.0))];
        assert_eq!(evaluate_channel(&linear, 0.5), Vec3::splat(5.0));

        let step = vec![kf(0.0, "step", Vec3::ZERO), kf(1.0, "step", Vec3::splat(10.0))];
        assert_eq!(evaluate_channel(&step, 0.5), Vec3::ZERO);
        assert_eq!(evaluate_channel(&step, 1.0), Vec3::splat(10.0));
    }

    #[test]
    fn evaluate_channel_bezier_and_catmullrom() {
        let mut bez_prev = kf(0.0, "bezier", Vec3::ZERO);
        bez_prev.bezier_right_time = Vec3::splat(1.0 / 3.0);
        bez_prev.bezier_right = Vec3::splat(10.0 / 3.0);
        let mut bez_next = kf(1.0, "linear", Vec3::splat(10.0));
        bez_next.bezier_left_time = Vec3::splat(2.0 / 3.0);
        bez_next.bezier_left = Vec3::splat(-10.0 / 3.0);
        let bezier = vec![bez_prev, bez_next];
        let at_half = evaluate_channel(&bezier, 0.5);
        assert!((at_half - Vec3::splat(5.0)).length() < 1e-2, "got {at_half:?}");

        let catmull = vec![
            kf(0.0, "catmullrom", Vec3::ZERO),
            kf(1.0, "catmullrom", Vec3::splat(10.0)),
            kf(2.0, "catmullrom", Vec3::splat(20.0)),
            kf(3.0, "catmullrom", Vec3::splat(30.0)),
        ];
        let at_mid = evaluate_channel(&catmull, 1.5);
        assert!((at_mid - Vec3::splat(15.0)).length() < 1e-4, "got {at_mid:?}");
    }

    #[test]
    fn bone_world_transforms_follow_csharp_matrix_semantics() {
        use super::super::bb_model_data::BbAnimatorData;

        let root = BbBone {
            uuid: "root".into(),
            name: "root".into(),
            children_uuids: vec!["child".into()],
            ..Default::default()
        };
        let child = BbBone {
            uuid: "child".into(),
            name: "child".into(),
            origin: Vec3::new(16.0, 0.0, 0.0),
            parent_uuid: Some("root".into()),
            ..Default::default()
        };

        let mut animators = HashMap::new();
        animators.insert(
            "root".to_string(),
            BbAnimatorData {
                name: "root".into(),
                type_: "bone".into(),
                keyframes: vec![
                    kf_with_channel("rotation", 0.0, "linear", Vec3::ZERO),
                    kf_with_channel("rotation", 1.0, "linear", Vec3::new(0.0, 90.0, 0.0)),
                ],
            },
        );
        animators.insert(
            "child".to_string(),
            BbAnimatorData {
                name: "child".into(),
                type_: "bone".into(),
                keyframes: vec![
                    kf_with_channel("position", 0.0, "step", Vec3::ZERO),
                    kf_with_channel("position", 1.0, "step", Vec3::new(0.0, 16.0, 0.0)),
                ],
            },
        );
        let mut animations = HashMap::new();
        animations.insert(
            "test".to_string(),
            BbAnimationData {
                name: "test".into(),
                length: 2.0,
                loop_mode: "loop".into(),
                animators,
                ..Default::default()
            },
        );
        let model = BbModelData {
            bones: vec![root, child],
            animations,
            animation_order: vec!["test".into()],
            ..Default::default()
        };

        let mut player = BbAnimationPlayer::new(model);
        // Rest pose: child bone origin is (16,0,0) model units = (1,0,0).
        let rest_child = player.animated_world_transforms["child"];
        assert!((rest_child.transform_point3(Vec3::ZERO) - Vec3::new(1.0, 0.0, 0.0)).length() < 1e-5);

        player.play("test");
        player.update(1.0);

        // Root: rotation Y 90 deg (column-vector glam) maps +X -> -Z.
        let root_world = player.animated_world_transforms["root"];
        assert!((root_world.transform_point3(Vec3::X) - Vec3::new(0.0, 0.0, -1.0)).length() < 1e-5);

        // Child local translation = bone origin (1,0,0) + animation position
        // (0,16,0)/16 = (1,1,0), then parent rotation Y 90 deg applies:
        // (0,0,0) -> (1,1,0) -> (0,1,-1).
        let child_world = player.animated_world_transforms["child"];
        let p = child_world.transform_point3(Vec3::ZERO);
        assert!((p - Vec3::new(0.0, 1.0, -1.0)).length() < 1e-5, "got {p:?}");
        let p = child_world.transform_point3(Vec3::Z);
        assert!((p - Vec3::new(1.0, 1.0, -1.0)).length() < 1e-5, "got {p:?}");
    }

    fn kf_with_channel(channel: &str, time: f32, interp: &str, value: Vec3) -> BbKeyframe {
        BbKeyframe {
            channel: channel.to_string(),
            time,
            interpolation: interp.to_string(),
            value: Some(value),
            ..Default::default()
        }
    }

    #[test]
    fn animation_hold_mode_clamps_time() {
        let mut animations = HashMap::new();
        animations.insert(
            "hold".to_string(),
            BbAnimationData {
                name: "hold".to_string(),
                length: 1.0,
                loop_mode: "hold".to_string(),
                ..Default::default()
            },
        );
        let model = BbModelData {
            animations,
            ..Default::default()
        };
        let mut player = BbAnimationPlayer::new(model);
        player.play("hold");
        player.update(2.5);
        assert_eq!(player.time(), 1.0);
    }
}
