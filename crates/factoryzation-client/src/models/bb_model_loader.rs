use std::collections::HashMap;
use std::path::PathBuf;

use base64::Engine as _;
use glam::Vec3;
use serde_json::Value;

use super::abstractions::IModelLoader;
use super::bb_model_data::{
    BbAnimatorData, BbAnimationData, BbElement, BbFace, BbFaceData, BbKeyframe, BbMeshData,
    BbMeshFace, BbModelData,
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
        propagate_hidden_bones(&mut model, &bone_uuid_to_index);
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
        if grp.get("visibility").and_then(|v| v.as_bool()) == Some(false) {
            model.bones[idx].hidden = true;
        }
    }
}

/// Скрытая группа скрывает всё поддерево: кости из `outliner` идут в порядке
/// «родитель раньше ребёнка», поэтому достаточно одного прохода.
fn propagate_hidden_bones(
    model: &mut BbModelData,
    bone_uuid_to_index: &HashMap<String, usize>,
) {
    for idx in 0..model.bones.len() {
        let Some(parent_uuid) = model.bones[idx].parent_uuid.clone() else {
            continue;
        };
        let Some(&parent_idx) = bone_uuid_to_index.get(&parent_uuid) else {
            continue;
        };
        if model.bones[parent_idx].hidden {
            model.bones[idx].hidden = true;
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
            if bone_uuid_to_index
                .get(parent.as_str())
                .map(|&idx| model.bones[idx].hidden)
                .unwrap_or(false)
            {
                e.hidden = true;
            }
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
        hidden: elem.get("visibility").and_then(|v| v.as_bool()) == Some(false),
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
    if as_str(elem.get("type"), "") == "mesh" {
        element.mesh = parse_mesh(elem);
    }

    element
}

/// Разбор mesh-элемента: `vertices` (id → локальные координаты относительно
/// `origin`) и `faces` (порядок вершин + UV на каждую вершину).
fn parse_mesh(elem: &Value) -> Option<BbMeshData> {
    let vertex_map = elem.get("vertices")?.as_object()?;
    let mut vertices = Vec::with_capacity(vertex_map.len());
    let mut id_to_index: HashMap<&str, u32> = HashMap::with_capacity(vertex_map.len());
    for (id, coords) in vertex_map {
        let arr = coords.as_array()?;
        if arr.len() < 3 {
            continue;
        }
        id_to_index.insert(id.as_str(), vertices.len() as u32);
        vertices.push(vec3_from(&arr[..3]));
    }
    if vertices.is_empty() {
        return None;
    }

    let mut faces = Vec::new();
    if let Some(face_map) = elem.get("faces").and_then(|f| f.as_object()) {
        for face in face_map.values() {
            let Some(face_vertices) = face.get("vertices").and_then(|v| v.as_array()) else {
                continue;
            };
            let uv_map = face.get("uv").and_then(|u| u.as_object());
            let mut indices = Vec::with_capacity(face_vertices.len());
            let mut uvs = Vec::with_capacity(face_vertices.len());
            let mut valid = true;
            for v in face_vertices {
                let Some(id) = v.as_str() else {
                    valid = false;
                    break;
                };
                let Some(&index) = id_to_index.get(id) else {
                    valid = false;
                    break;
                };
                indices.push(index);
                let uv = uv_map
                    .and_then(|m| m.get(id))
                    .and_then(|u| u.as_array())
                    .map(|a| [as_f32(a.get(0), 0.0), as_f32(a.get(1), 0.0)])
                    .unwrap_or([0.0, 0.0]);
                uvs.push(uv);
            }
            if valid && indices.len() >= 3 {
                faces.push(BbMeshFace {
                    vertices: indices,
                    uvs,
                    texture: as_i32(face.get("texture"), 0),
                });
            }
        }
    }
    if faces.is_empty() {
        return None;
    }

    Some(BbMeshData { vertices, faces })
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

#[cfg(test)]
mod tests {
    use std::path::PathBuf;
    use std::sync::Arc;

    use glam::Vec3;

    use super::super::abstractions::{IAnimationPlayer, IMeshBuilder, ISkeletalAnimator};
    use super::super::bb_animation_player::BbAnimationPlayer;
    use super::super::bb_mesh_builder::BbMeshBuilder;
    use super::super::bb_skeletal_animator::BbSkeletalAnimator;
    use super::*;

    fn load_lucas_dust() -> BbModelData {
        let path = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("../../Avatars/LucasDust.bbmodel");
        let json = std::fs::read_to_string(&path)
            .unwrap_or_else(|e| panic!("read {:?}: {e}", path));
        BbModelLoader::parse_json(&json, -1)
    }

    #[test]
    fn lucas_dust_parses_metadata_and_embedded_texture() {
        let model = load_lucas_dust();

        assert_eq!(model.name, "LucasDust");
        assert_eq!(model.texture_width, 128);
        assert_eq!(model.texture_height, 128);

        let texture = model
            .texture_data
            .as_deref()
            .expect("embedded base64 texture");
        let image = image::load_from_memory(texture).expect("decode texture png");
        assert_eq!(image.width(), 128);
        assert_eq!(image.height(), 128);
    }

    #[test]
    fn lucas_dust_parses_bones_hierarchy_and_rest_rotations() {
        let model = load_lucas_dust();

        assert_eq!(model.bones.len(), 52, "groups/bones count");

        let bone = |name: &str| {
            model
                .bones
                .iter()
                .find(|b| b.name == name)
                .unwrap_or_else(|| panic!("missing bone '{name}'"))
        };
        let parent_name = |name: &str| {
            bone(name)
                .parent_uuid
                .as_deref()
                .and_then(|p| model.bones.iter().find(|b| b.uuid == p))
                .map(|b| b.name.as_str())
        };

        assert_eq!(parent_name("Lucas"), None);
        assert_eq!(parent_name("Head"), Some("Lucas"));
        assert_eq!(parent_name("Ears"), Some("Head"));
        assert_eq!(parent_name("ear"), Some("Ears"));
        assert_eq!(parent_name("ear2"), Some("Ears"));
        assert_eq!(parent_name("bone"), Some("Tail"));
        assert_eq!(parent_name("bone2"), Some("bone"));
        assert_eq!(parent_name("bone3"), Some("bone2"));
        assert_eq!(parent_name("MainTooths2"), Some("UpGroup"));

        assert_eq!(bone("Head").origin, Vec3::new(0.0, 24.0, 0.0));
        assert_eq!(bone("ear").rotation, Vec3::new(0.0, -20.0, 0.0));
        assert_eq!(bone("ear2").rotation, Vec3::new(0.0, 20.0, 0.0));
        assert_eq!(bone("ear3").rotation, Vec3::new(-20.0, -20.0, 0.0));
        assert_eq!(bone("MainTooths2").rotation, Vec3::new(0.0, 0.0, -180.0));
        assert_eq!(bone("bone").rotation, Vec3::new(20.0, 0.0, 0.0));
        assert_eq!(bone("bone2").rotation, Vec3::new(-10.0, 0.0, 0.0));
        assert_eq!(bone("bone3").rotation, Vec3::new(-5.0, 0.0, 0.0));
    }

    #[test]
    fn lucas_dust_parses_elements_and_cube_faces() {
        let model = load_lucas_dust();

        // В файле 80 cube + 10 mesh; парсер на данный момент создаёт запись
        // на каждый элемент.
        assert_eq!(model.elements.len(), 90);

        let cubes: Vec<&BbElement> = model
            .elements
            .iter()
            .filter(|e| e.from != e.to)
            .collect();
        assert_eq!(cubes.len(), 80, "cube elements with from != to");

        for elem in &cubes {
            let size = elem.to - elem.from;
            assert!(
                size.x > 0.0 && size.y > 0.0 && size.z > 0.0,
                "cube '{}' has non-positive size {}",
                elem.name,
                size
            );
            assert!(
                elem.parent_bone_uuid.is_some(),
                "cube '{}' has no parent bone",
                elem.name
            );
            for face in [
                &elem.faces.north,
                &elem.faces.south,
                &elem.faces.east,
                &elem.faces.west,
                &elem.faces.up,
                &elem.faces.down,
            ] {
                let [u0, v0, u1, v1] = face.uv;
                assert!(u0.is_finite() && v0.is_finite() && u1.is_finite() && v1.is_finite());
                assert!(
                    u0.abs() <= 256.0 && u1.abs() <= 256.0 && v0.abs() <= 256.0 && v1.abs() <= 256.0,
                    "face uv {:?} wildly outside texture",
                    face.uv
                );
                if !elem.hidden {
                    // Видимые элементы не должны выходить за текстуру.
                    assert!(
                        u0 >= 0.0 && v0 >= 0.0 && u1 >= 0.0 && v1 >= 0.0
                            && u0 <= 128.0 && u1 <= 128.0 && v0 <= 128.0 && v1 <= 128.0,
                        "visible element '{}' face uv {:?} outside texture",
                        elem.name,
                        face.uv
                    );
                }
            }
        }

        let head = model
            .elements
            .iter()
            .find(|e| e.name == "Head")
            .expect("Head element");
        assert_eq!(head.from, Vec3::new(-4.0, 24.0, -4.0));
        assert_eq!(head.to, Vec3::new(4.0, 32.0, 4.0));
        assert_eq!(head.faces.north.uv, [8.0, 8.0, 16.0, 16.0]);

        // Служебные сегменты хвоста скрыты в Blockbench (`visibility: false`)
        // и лежат в скрытых группах `bone*`; их отрицательные UV не должны
        // попадать в меш.
        let hidden_tail_cube = model
            .elements
            .iter()
            .find(|e| {
                e.from == Vec3::new(-1.0, 12.0, -2.0)
                    && e.to == Vec3::new(1.0, 14.0, 3.0)
            })
            .expect("tail cube");
        assert!(hidden_tail_cube.hidden, "tail helper cube must be hidden");
        assert_eq!(hidden_tail_cube.faces.east.uv, [-3.0, 2.0, 2.0, 4.0]);
        assert_eq!(hidden_tail_cube.faces.up.uv, [4.0, 2.0, 2.0, -3.0]);

        let hidden_count = model.elements.iter().filter(|e| e.hidden).count();
        assert_eq!(hidden_count, 11, "hidden elements (visibility false)");
        let bone = |name: &str| {
            model
                .bones
                .iter()
                .find(|b| b.name == name)
                .unwrap_or_else(|| panic!("missing bone '{name}'"))
        };
        for name in ["ysiki", "bone", "bone2", "bone3", "bone4", "bone5", "bone6"] {
            assert!(bone(name).hidden, "hidden group '{name}'");
        }
        assert!(!bone("Head").hidden);
        assert!(!bone("Tail").hidden);

        // Часть мелких кубов (глаза/брови/зубы) имеет UV-грани нулевой
        // площади по одной оси — такие грани пропускаются билдером.
        let degenerate_faces = cubes
            .iter()
            .flat_map(|e| {
                [
                    &e.faces.north,
                    &e.faces.south,
                    &e.faces.east,
                    &e.faces.west,
                    &e.faces.up,
                    &e.faces.down,
                ]
            })
            .filter(|f| {
                let [u0, v0, u1, v1] = f.uv;
                u0 == u1 || v0 == v1
            })
            .count();
        // 12 элементов * 4 нулевые грани.
        assert_eq!(degenerate_faces, 48);
    }

    #[test]
    fn lucas_dust_json_has_mesh_elements_with_per_vertex_uv() {
        let path = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("../../Avatars/LucasDust.bbmodel");
        let json = std::fs::read_to_string(&path).expect("read lucas dust");
        let root: Value = serde_json::from_str(&json).expect("parse json");
        let elements = root["elements"].as_array().expect("elements array");

        let meshes: Vec<&Value> = elements
            .iter()
            .filter(|e| e.get("type").and_then(|t| t.as_str()) == Some("mesh"))
            .collect();
        assert_eq!(meshes.len(), 10);

        for mesh in &meshes {
            let vertices = mesh["vertices"].as_object().expect("mesh vertices map");
            assert_eq!(vertices.len(), 8, "mesh element should have 8 vertices");
            let faces = mesh["faces"].as_object().expect("mesh faces map");
            assert_eq!(faces.len(), 6, "mesh element should have 6 faces");
            for (_, face) in faces {
                let face_vertices = face["vertices"].as_array().expect("face vertex ids");
                assert_eq!(face_vertices.len(), 4);
                let uv = face["uv"].as_object().expect("per-vertex uv map");
                for id in face_vertices {
                    let id = id.as_str().expect("vertex id string");
                    assert!(vertices.contains_key(id), "face references unknown vertex {id}");
                    let uvw = uv.get(id).and_then(|v| v.as_array());
                    assert!(
                        uvw.map(|a| a.len() == 2).unwrap_or(false),
                        "missing per-vertex uv for {id}"
                    );
                }
            }
        }
    }

    #[test]
    fn lucas_dust_parses_all_animations() {
        let model = load_lucas_dust();

        assert_eq!(model.animations.len(), 7);
        let mut names = model.ordered_animation_names();
        names.sort_unstable();
        assert_eq!(
            names,
            vec![
                "blinking",
                "idle",
                "jump",
                "openMaw",
                "startwalking",
                "talking",
                "walking"
            ]
        );

        assert_eq!(model.animations["idle"].animators.len(), 2);
        assert_eq!(model.animations["walking"].animators.len(), 6);
        assert_eq!(model.animations["jump"].animators.len(), 9);
        assert_eq!(model.animations["blinking"].animators.len(), 52);
        assert_eq!(model.animations["openMaw"].loop_mode, "hold");
        assert_eq!(model.animations["walking"].loop_mode, "loop");
    }

    #[test]
    fn lucas_dust_cube_mesh_builds_expected_counts() {
        let model = load_lucas_dust();
        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        // Кубы: у 80 кубов 432 невырожденных грани, но 11 скрытых элементов
        // (`visibility: false`) дают 50 граней и не должны попадать в меш:
        // 382 видимых грани * 6 вершин/индексов.
        // Mesh-элементы: 10 * 6 граней * 2 треугольника * 3 вершины.
        let cube_verts = 382 * 6;
        let mesh_verts = 10 * 6 * 2 * 3;
        assert_eq!(mesh.vertex_count(), cube_verts + mesh_verts);
        assert_eq!(mesh.index_count(), cube_verts + mesh_verts);
        assert_eq!(mesh.element_vertex_ranges().len(), 90);

        // У скрытых элементов диапазон вершин пуст.
        for (i, elem) in model.elements.iter().enumerate() {
            if !elem.hidden {
                continue;
            }
            let start = mesh.element_vertex_ranges()[i];
            let end = mesh
                .element_vertex_ranges()
                .get(i + 1)
                .copied()
                .unwrap_or(mesh.vertex_count());
            assert_eq!(start, end, "hidden element #{i} produced geometry");
        }

        // У всех 10 mesh-элементов должен быть непустой диапазон вершин.
        let mesh_elements = model.elements.iter().filter(|e| e.mesh.is_some()).count();
        assert_eq!(mesh_elements, 10);
        for (i, elem) in model.elements.iter().enumerate() {
            if elem.mesh.is_some() {
                let start = mesh.element_vertex_ranges()[i];
                let end = mesh
                    .element_vertex_ranges()
                    .get(i + 1)
                    .copied()
                    .unwrap_or(mesh.vertex_count());
                assert!(end > start, "mesh element #{i} has no vertices");
            }
        }

        // Все индексы ссылаются на существующие вершины.
        let vcount = mesh.vertex_count() as u32;
        assert!(mesh.indices().iter().all(|&i| i < vcount));

        // Базовые (до скелета) координаты вершины Head — локальны
        // относительно кости-родителя (origin Head = (0,24,0)).
        let head_y: Vec<f32> = mesh.vertices()[..36]
            .iter()
            .map(|v| v.position.y)
            .collect();
        let min_y = head_y.iter().copied().fold(f32::MAX, f32::min);
        let max_y = head_y.iter().copied().fold(f32::MIN, f32::max);
        assert!((min_y - 0.0).abs() < 1e-4, "min_y={min_y}");
        assert!((max_y - 0.5).abs() < 1e-4, "max_y={max_y}");
    }

    #[test]
    fn lucas_dust_rest_pose_skeleton_places_head_correctly() {
        let model = load_lucas_dust();
        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut animator = BbSkeletalAnimator::new();
        animator.initialize(&mesh, &model);
        let player = BbAnimationPlayer::from_arc(Arc::new(model.clone()));

        let rest = animator.apply_animation(&player);
        assert_eq!(rest.len(), mesh.vertex_count());

        // Head: локально [0..0.5] по Y, после rest-pose кости Head
        // должен оказаться на высоте [1.5..2.0] (24..32 / 16).
        let head = &rest[..36];
        let min = head
            .iter()
            .fold(Vec3::splat(f32::MAX), |acc, v| acc.min(v.position));
        let max = head
            .iter()
            .fold(Vec3::splat(f32::MIN), |acc, v| acc.max(v.position));
        assert!((min.x + 0.25).abs() < 1e-4, "min={min:?}");
        assert!((min.y - 1.5).abs() < 1e-4, "min={min:?}");
        assert!((min.z + 0.25).abs() < 1e-4, "min={min:?}");
        assert!((max.x - 0.25).abs() < 1e-4, "max={max:?}");
        assert!((max.y - 2.0).abs() < 1e-4, "max={max:?}");
        assert!((max.z - 0.25).abs() < 1e-4, "max={max:?}");

        // Общий bbox в rest-pose сопоставим с габаритами модели:
        // рост ~2.05 (32px + inflate/поворот ушей), ширина ~0.9,
        // голова в -Z, хвост уходит в +Z.
        let all_min = rest
            .iter()
            .fold(Vec3::splat(f32::MAX), |acc, v| acc.min(v.position));
        let all_max = rest
            .iter()
            .fold(Vec3::splat(f32::MIN), |acc, v| acc.max(v.position));
        assert!(all_min.y > -0.03 && all_min.y <= 0.01, "all_min={all_min:?}");
        assert!((all_max.y - 2.05).abs() < 0.03, "all_max={all_max:?}");
        assert!((all_max.x - 0.453).abs() < 0.02, "all_max={all_max:?}");
        assert!((all_min.x + 0.453).abs() < 0.02, "all_min={all_min:?}");
        // Скрытые служебные сегменты хвоста (до z≈0.87) не должны попадать
        // в rest-pose: видимый хвост заканчивается около z≈0.70.
        assert!(
            all_max.z > 0.65 && all_max.z < 0.75,
            "visible tail should extend to +Z≈0.70, got {all_max:?}"
        );
        assert!(all_min.z < -0.35, "head should extend to -Z, got {all_min:?}");
    }

    #[test]
    fn lucas_dust_mesh_elements_are_placed_inside_mouth_after_rest_pose() {
        let model = load_lucas_dust();
        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut animator = BbSkeletalAnimator::new();
        animator.initialize(&mesh, &model);
        let player = BbAnimationPlayer::from_arc(Arc::new(model.clone()));
        let rest = animator.apply_animation(&player);

        let ranges = mesh.element_vertex_ranges();
        let mut checked = 0;
        for (i, elem) in model.elements.iter().enumerate() {
            if elem.mesh.is_none() {
                continue;
            }
            let start = ranges[i];
            let end = ranges.get(i + 1).copied().unwrap_or(rest.len());
            let slice = &rest[start..end];
            assert_eq!(slice.len(), 36, "element #{i} should be 6 quads (36 verts)");
            for v in slice {
                // Зубы должны оказаться в районе пасти:
                // |x| <= ~0.15, y ~1.5..1.65, z ~-0.45..-0.25.
                assert!(v.position.x.abs() < 0.15, "tooth x={:?}", v.position);
                assert!(
                    v.position.y > 1.45 && v.position.y < 1.65,
                    "tooth y={:?}",
                    v.position
                );
                assert!(
                    v.position.z > -0.45 && v.position.z < -0.25,
                    "tooth z={:?}",
                    v.position
                );
            }
            checked += 1;
        }
        assert_eq!(checked, 10);
    }

    #[test]
    fn lucas_dust_idle_animation_changes_posed_vertices() {
        let model = load_lucas_dust();
        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut animator = BbSkeletalAnimator::new();
        animator.initialize(&mesh, &model);

        let mut player = BbAnimationPlayer::from_arc(Arc::new(model));
        let rest = animator.apply_animation(&player);

        player.play("idle");
        assert!(player.is_playing());
        assert_eq!(player.current_animation(), "idle");
        player.update(0.75);

        let posed = animator.apply_animation(&player);
        assert_eq!(posed.len(), rest.len());
        // idle включает анимацию костей хвоста/чего-то ещё: вершины должны
        // заметно сдвинуться относительно rest-pose.
        let max_delta = rest
            .iter()
            .zip(posed.iter())
            .map(|(a, b)| (a.position - b.position).length())
            .fold(0.0f32, f32::max);
        assert!(max_delta > 0.001, "idle animation had no visible effect: {max_delta}");
    }
}
