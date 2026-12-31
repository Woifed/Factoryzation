use std::collections::HashMap;
use std::path::PathBuf;

use base64::Engine as _;
use glam::Vec3;
use serde_json::Value;

use super::abstractions::IModelLoader;
use super::bb_model_data::{
    BbAnimatorData, BbAnimationData, BbElement, BbFace, BbFaceData, BbKeyframe, BbModelData,
};

/// Загрузчик bbmodel-файлов (аналог `BbModelLoader` из C#).
pub struct BbModelLoader;

impl BbModelLoader {
    pub fn new() -> Self {
        Self
    }

    /// Разбирает уже прочитанный JSON bbmodel (без обращения к диску).
    pub fn parse_json(json: &str, root_group_index: i32) -> BbModelData {
        let root: Value = serde_json::from_str(json).expect("parse bbmodel json");

        let mut model = BbModelData {
            name: as_str(root.get("name"), "").to_string(),
            ..Default::default()
        };

        parse_resolution(&root, &mut model);
        parse_textures(&root, &mut model);

        let mut bone_uuid_to_index: HashMap<String, usize> = HashMap::new();
        let mut element_uuid_to_bone_uuid: HashMap<String, String> = HashMap::new();
        let mut root_group_uuids: Vec<String> = Vec::new();

        let outliner = root.get("outliner");
        if let Some(outliner) = outliner {
            if let Some(items) = outliner.as_array() {
                let mut bones: Vec<super::bb_model_data::BbBone> = Vec::new();
                for item in items {
                    if let Some(root_uuid) = item.get("uuid").and_then(|v| v.as_str()) {
                        root_group_uuids.push(root_uuid.to_string());
                    }
                    parse_outliner(
                        item,
                        None,
                        &mut bones,
                        &mut bone_uuid_to_index,
                        &mut element_uuid_to_bone_uuid,
                    );
                }
                model.bones = bones;
            }
        }

        parse_groups(&root, &mut model, &bone_uuid_to_index);
        model.root_group_uuids = root_group_uuids.clone();

        let mut element_root_group_map: HashMap<String, String> = HashMap::new();
        build_element_root_group_map(outliner, &mut element_root_group_map);

        parse_elements(
            &root,
            &mut model,
            root_group_index,
            &root_group_uuids,
            &element_uuid_to_bone_uuid,
            &element_root_group_map,
            &bone_uuid_to_index,
        );
        parse_animations(&root, &mut model, &bone_uuid_to_index);

        model
    }
}

impl Default for BbModelLoader {
    fn default() -> Self {
        Self::new()
    }
}

impl IModelLoader for BbModelLoader {
    fn load_with_root_group(&self, path: &str, root_group_index: i32) -> BbModelData {
        let full_path: PathBuf = factoryzation_engine::ResourceLocator::resolve(path);
        let json = std::fs::read_to_string(&full_path)
            .unwrap_or_else(|e| panic!("read {:?}: {e}", full_path));
        Self::parse_json(&json, root_group_index)
    }
}

fn parse_resolution(root: &Value, model: &mut BbModelData) {
    let Some(res) = root.get("resolution") else {
        return;
    };
    model.texture_width = as_i32(res.get("width"), 0);
    model.texture_height = as_i32(res.get("height"), 0);
}

fn parse_textures(root: &Value, model: &mut BbModelData) {
    let Some(textures) = root.get("textures").and_then(|t| t.as_array()) else {
        return;
    };
    if textures.is_empty() {
        return;
    }
    let tex = &textures[0];

    if let Some(source) = tex.get("source").and_then(|s| s.as_str()) {
        model.texture_data = decode_base64_texture(source);
    }

    if let Some(path_prop) = tex.get("path").and_then(|p| p.as_str()) {
        if !path_prop.is_empty() {
            model.texture_file_path = Some(path_prop.to_string());
            model.has_external_texture = true;
        }
    }

    if let Some(folder) = tex.get("folder").and_then(|f| f.as_str()) {
        if !folder.is_empty() {
            if let Some(file_path) = &mut model.texture_file_path {
                *file_path = format!("{folder}/{file_path}");
            }
        }
    }

    if let Some(ns) = tex.get("namespace").and_then(|n| n.as_str()) {
        if !ns.is_empty() {
            if let Some(file_path) = &mut model.texture_file_path {
                *file_path = format!("{ns}:{file_path}");
            }
        }
    }
}

fn parse_groups(root: &Value, model: &mut BbModelData, bone_uuid_to_index: &HashMap<String, usize>) {
    let Some(groups) = root.get("groups").and_then(|g| g.as_array()) else {
        return;
    };
    for grp in groups {
        let grp_uuid = as_str(grp.get("uuid"), "");
        if grp_uuid.is_empty() {
            continue;
        }
        let Some(&idx) = bone_uuid_to_index.get(grp_uuid) else {
            continue;
        };

        if let Some(origin) = grp.get("origin").and_then(|o| o.as_array()) {
            if origin.len() >= 3 {
                model.bones[idx].origin = vec3_from(&origin[..3]);
            }
        }
        if let Some(rotation) = grp.get("rotation").and_then(|r| r.as_array()) {
            if rotation.len() >= 3 {
                model.bones[idx].rotation = vec3_from(&rotation[..3]);
            }
        }
        if let Some(name) = grp.get("name").and_then(|n| n.as_str()) {
            if !name.is_empty() {
                model.bones[idx].name = name.to_string();
            }
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn parse_elements(
    root: &Value,
    model: &mut BbModelData,
    root_group_index: i32,
    root_group_uuids: &[String],
    element_uuid_to_bone_uuid: &HashMap<String, String>,
    element_root_group_map: &HashMap<String, String>,
    bone_uuid_to_index: &HashMap<String, usize>,
) {
    let Some(elements) = root.get("elements").and_then(|e| e.as_array()) else {
        return;
    };

    let target_root = if root_group_index >= 0 && (root_group_index as usize) < root_group_uuids.len()
    {
        Some(root_group_uuids[root_group_index as usize].clone())
    } else {
        None
    };

    let mut out: Vec<BbElement> = Vec::new();

    for elem in elements {
        let mut e = parse_element(elem);
        if let Some(parent) = element_uuid_to_bone_uuid.get(&e.uuid) {
            e.parent_bone_uuid = Some(parent.clone());
        }

        if let Some(target_root) = &target_root {
            let elem_root = element_root_group_map.get(&e.uuid);
            if elem_root.map(|r| r == target_root).unwrap_or(false) {
                e.root_group_uuid = Some(target_root.clone());
                if let Some(bone_idx) = e
                    .parent_bone_uuid
                    .as_deref()
                    .and_then(|p| bone_uuid_to_index.get(p))
                {
                    model.bones[*bone_idx].element_uuids.push(e.uuid.clone());
                }
                out.push(e);
            }
        } else {
            if let Some(elem_root) = element_root_group_map.get(&e.uuid) {
                e.root_group_uuid = Some(elem_root.clone());
            }
            if let Some(bone_idx) = e
                .parent_bone_uuid
                .as_deref()
                .and_then(|p| bone_uuid_to_index.get(p))
            {
                model.bones[*bone_idx].element_uuids.push(e.uuid.clone());
            }
            out.push(e);
        }
    }

    model.elements = out;
}

fn parse_animations(root: &Value, model: &mut BbModelData, bone_uuid_to_index: &HashMap<String, usize>) {
    let Some(animations) = root.get("animations").and_then(|a| a.as_array()) else {
        return;
    };
    for anim in animations {
        if let Some(a) = parse_animation(anim, bone_uuid_to_index) {
            let name = a.name.clone();
            model.animations.insert(name.clone(), a);
            if !model.animation_order.contains(&name) {
                model.animation_order.push(name);
            }
        }
    }
}

fn build_element_root_group_map(outliner: Option<&Value>, element_root_group_map: &mut HashMap<String, String>) {
    let Some(outliner) = outliner else {
        return;
    };
    if !outliner.is_array() {
        return;
    }

    let Some(items) = outliner.as_array() else {
        return;
    };
    for item in items {
        if item.is_object() {
            if let Some(root_uuid) = item.get("uuid").and_then(|u| u.as_str()) {
                collect_element_uuids(item, root_uuid, element_root_group_map);
            }
        }
    }
}

fn collect_element_uuids(
    element: &Value,
    root_uuid: &str,
    element_root_group_map: &mut HashMap<String, String>,
) {
    if !element.is_object() {
        return;
    }

    if let Some(children) = element.get("children").and_then(|c| c.as_array()) {
        for child in children {
            match child {
                Value::String(elem_uuid) => {
                    if !elem_uuid.is_empty() {
                        element_root_group_map
                            .insert(elem_uuid.clone(), root_uuid.to_string());
                    }
                }
                Value::Object(_) => {
                    collect_element_uuids(child, root_uuid, element_root_group_map);
                }
                _ => {}
            }
        }
    }
}

fn parse_outliner(
    element: &Value,
    parent_uuid: Option<&str>,
    bones: &mut Vec<super::bb_model_data::BbBone>,
    bone_uuid_to_index: &mut HashMap<String, usize>,
    element_uuid_to_bone_uuid: &mut HashMap<String, String>,
) {
    match element {
        Value::Array(items) => {
            for item in items {
                parse_outliner(item, parent_uuid, bones, bone_uuid_to_index, element_uuid_to_bone_uuid);
            }
        }
        Value::Object(_) => {
            let mut bone = super::bb_model_data::BbBone {
                uuid: as_str(element.get("uuid"), "").to_string(),
                name: as_str(element.get("name"), "").to_string(),
                parent_uuid: parent_uuid.map(|p| p.to_string()),
                ..Default::default()
            };

            if let Some(origin) = element.get("origin").and_then(|o| o.as_array()) {
                if origin.len() >= 3 {
                    bone.origin = vec3_from(&origin[..3]);
                }
            }
            if let Some(rotation) = element.get("rotation").and_then(|r| r.as_array()) {
                if rotation.len() >= 3 {
                    bone.rotation = vec3_from(&rotation[..3]);
                }
            }

            let bone_index = bones.len();
            bone_uuid_to_index.insert(bone.uuid.clone(), bone_index);
            let bone_uuid = bone.uuid.clone();
            bones.push(bone);

            if let Some(parent_uuid) = parent_uuid {
                if let Some(&parent_idx) = bone_uuid_to_index.get(parent_uuid) {
                    bones[parent_idx].children_uuids.push(bone_uuid.clone());
                }
            }

            if let Some(children) = element.get("children").and_then(|c| c.as_array()) {
                for child in children {
                    match child {
                        Value::String(elem_uuid) => {
                            if !elem_uuid.is_empty() {
                                element_uuid_to_bone_uuid
                                    .insert(elem_uuid.clone(), bone_uuid.clone());
                            }
                        }
                        _ => {
                            parse_outliner(
                                child,
                                Some(&bone_uuid),
                                bones,
                                bone_uuid_to_index,
                                element_uuid_to_bone_uuid,
                            );
                        }
                    }
                }
            }
        }
        _ => {}
    }
}

fn parse_element(elem: &Value) -> BbElement {
    let mut element = BbElement {
        uuid: as_str(elem.get("uuid"), "").to_string(),
        name: as_str(elem.get("name"), "").to_string(),
        inflate: as_f32(elem.get("inflate"), 0.0),
        ..Default::default()
    };

    if let Some(from) = elem.get("from").and_then(|f| f.as_array()) {
        if from.len() >= 3 {
            element.from = vec3_from(&from[..3]);
        }
    }
    if let Some(to) = elem.get("to").and_then(|t| t.as_array()) {
        if to.len() >= 3 {
            element.to = vec3_from(&to[..3]);
        }
    }
    if let Some(origin) = elem.get("origin").and_then(|o| o.as_array()) {
        if origin.len() >= 3 {
            element.origin = vec3_from(&origin[..3]);
        }
    }
    if let Some(rotation) = elem.get("rotation").and_then(|r| r.as_array()) {
        if rotation.len() >= 3 {
            element.rotation = vec3_from(&rotation[..3]);
        }
    }
    if let Some(faces) = elem.get("faces") {
        element.faces = parse_faces(faces);
    }

    element
}

fn parse_faces(faces: &Value) -> BbFaceData {
    let mut data = BbFaceData::default();
    if let Some(f) = faces.get("north") {
        data.north = parse_face(f);
    }
    if let Some(f) = faces.get("south") {
        data.south = parse_face(f);
    }
    if let Some(f) = faces.get("east") {
        data.east = parse_face(f);
    }
    if let Some(f) = faces.get("west") {
        data.west = parse_face(f);
    }
    if let Some(f) = faces.get("up") {
        data.up = parse_face(f);
    }
    if let Some(f) = faces.get("down") {
        data.down = parse_face(f);
    }
    data
}

fn parse_face(face: &Value) -> BbFace {
    let mut f = BbFace::default();
    if let Some(uv) = face.get("uv").and_then(|u| u.as_array()) {
        if uv.len() >= 4 {
            f.uv = [
                as_f32(uv.get(0), 0.0),
                as_f32(uv.get(1), 0.0),
                as_f32(uv.get(2), 0.0),
                as_f32(uv.get(3), 0.0),
            ];
        }
    }
    if let Some(tex) = face.get("texture") {
        f.texture = as_i32(Some(tex), 0);
    }
    f
}

fn parse_animation(anim: &Value, bone_uuid_to_index: &HashMap<String, usize>) -> Option<BbAnimationData> {
    let name = anim.get("name")?.as_str()?.to_string();

    let mut anim_data = BbAnimationData {
        name,
        length: as_f32(anim.get("length"), 0.0),
        loop_mode: as_str(anim.get("loop"), "loop").to_string(),
        snapping: as_i32(anim.get("snapping"), 24),
        ..Default::default()
    };

    let default_interp = as_str(anim.get("interpolation"), "linear").to_string();

    if let Some(animators) = anim.get("animators").and_then(|a| a.as_object()) {
        for (bone_uuid, animator) in animators {
            let bone_name = as_str(animator.get("name"), "").to_string();
            let type_ = as_str(animator.get("type"), "bone").to_string();

            if type_ != "bone" {
                continue;
            }

            let mut animator_data = BbAnimatorData {
                name: bone_name,
                type_,
                keyframes: Vec::new(),
            };

            if let Some(keyframes) = animator.get("keyframes").and_then(|k| k.as_array()) {
                for kf in keyframes {
                    if let Some(keyframe) = parse_keyframe(kf, &default_interp) {
                        animator_data.keyframes.push(keyframe);
                    }
                }
            }

            anim_data.animators.insert(bone_uuid.clone(), animator_data);
        }
    }

    let _ = bone_uuid_to_index;
    Some(anim_data)
}

fn parse_keyframe(kf: &Value, default_interp: &str) -> Option<BbKeyframe> {
    if !kf.is_object() {
        return None;
    }

    let mut interp = as_str(kf.get("interpolation"), "").to_string();
    if interp.is_empty() {
        interp = default_interp.to_string();
    }

    let mut keyframe = BbKeyframe {
        channel: as_str(kf.get("channel"), "").to_string(),
        time: as_f32(kf.get("time"), 0.0),
        interpolation: interp,
        uniform: as_bool(kf.get("uniform"), false),
        ..Default::default()
    };

    // data_points[0] — "pre" (targetA); data_points[1] — "end" (targetB, опционален)
    if let Some(dp) = kf.get("data_points").and_then(|d| d.as_array()) {
        if !dp.is_empty() {
            keyframe.value = read_vec3_xyz(&dp[0]);
            if dp.len() > 1 {
                keyframe.value_out = read_vec3_xyz(&dp[1]);
            }
        }
    }

    // BB5: именно *_value и *_time (НЕ bezier_left / bezier_right!)
    keyframe.bezier_left = try_vec3(kf, "bezier_left_value");
    keyframe.bezier_right = try_vec3(kf, "bezier_right_value");
    let lt = try_vec3(kf, "bezier_left_time");
    let rt = try_vec3(kf, "bezier_right_time");
    // Нормировка времени безье (точь-в-точь как FiguraModelPartReader):
    keyframe.bezier_left_time = clamp01(lt + Vec3::ONE);
    keyframe.bezier_right_time = clamp01(rt);
    keyframe.bezier_linked = as_bool(kf.get("bezier_linked"), false);

    Some(keyframe)
}

fn read_vec3_xyz(dp: &Value) -> Option<Vec3> {
    if !dp.is_object() {
        return None;
    }
    let x = dp.get("x")?;
    let y = dp.get("y")?;
    let z = dp.get("z")?;
    Some(Vec3::new(parse_float(x), parse_float(y), parse_float(z)))
}

fn try_vec3(e: &Value, name: &str) -> Vec3 {
    match e.get(name) {
        Some(v) if v.as_array().map(|a| a.len() >= 3).unwrap_or(false) => {
            let a = v.as_array().unwrap();
            Vec3::new(
                as_f32(a.get(0), 0.0),
                as_f32(a.get(1), 0.0),
                as_f32(a.get(2), 0.0),
            )
        }
        _ => Vec3::ZERO,
    }
}

fn clamp01(v: Vec3) -> Vec3 {
    Vec3::new(v.x.clamp(0.0, 1.0), v.y.clamp(0.0, 1.0), v.z.clamp(0.0, 1.0))
}

fn decode_base64_texture(source: &str) -> Option<Vec<u8>> {
    const PREFIX: &str = "data:image/png;base64,";
    let source = source.strip_prefix(PREFIX).unwrap_or(source);
    base64::engine::general_purpose::STANDARD.decode(source).ok()
}

fn parse_float(element: &Value) -> f32 {
    match element {
        Value::Number(n) => n.as_f64().unwrap_or(0.0) as f32,
        Value::String(s) => s.trim().parse::<f32>().unwrap_or(0.0),
        _ => 0.0,
    }
}

fn as_str<'a>(v: Option<&'a Value>, default: &'a str) -> &'a str {
    v.and_then(|v| v.as_str()).unwrap_or(default)
}

fn as_f32(v: Option<&Value>, default: f32) -> f32 {
    v.and_then(|v| v.as_f64()).map(|f| f as f32).unwrap_or(default)
}

fn as_i32(v: Option<&Value>, default: i32) -> i32 {
    v.and_then(|v| v.as_i64()).map(|i| i as i32).unwrap_or(default)
}

fn as_bool(v: Option<&Value>, default: bool) -> bool {
    v.and_then(|v| v.as_bool()).unwrap_or(default)
}

fn vec3_from(values: &[Value]) -> Vec3 {
    Vec3::new(
        as_f32(values.get(0), 0.0),
        as_f32(values.get(1), 0.0),
        as_f32(values.get(2), 0.0),
    )
}
