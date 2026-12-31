use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicUsize, Ordering};

use glam::Vec3;

use factoryzation_client::models::abstractions::{
    IAnimationPlayer, IMeshBuilder, IModelLoader, ISkeletalAnimator,
};
use factoryzation_client::models::bb_animation_player::BbAnimationPlayer;
use factoryzation_client::models::bb_mesh_builder::BbMeshBuilder;
use factoryzation_client::models::bb_model_data::{
    BbElement, BbFace, BbFaceData, BbModelData,
};
use factoryzation_client::models::bb_model_loader::BbModelLoader;
use factoryzation_client::models::bb_math_helper::BbMathHelper;
use factoryzation_client::models::bb_skeletal_animator::BbSkeletalAnimator;
use factoryzation_client::models::model_cache::ModelCache;
use factoryzation_client::models::model_offset::ModelOffset;
use factoryzation_client::models::model_texture::{
    choose_model_texture, register_model_texture, ModelTextureChoice,
};
use factoryzation_engine::rendering::ModelTextureRegistry;

fn legacy_model(name: &str) -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../legacy-csharp/src/Factoryzation.Client/Models")
        .join(name)
}

fn load_real_model(name: &str, root_group_index: i32) -> BbModelData {
    let path = legacy_model(name);
    let json = std::fs::read_to_string(&path)
        .unwrap_or_else(|e| panic!("read {}: {e}", path.display()));
    BbModelLoader::parse_json(&json, root_group_index)
}

fn synthetic_model_json() -> &'static str {
    r#"{
      "name": "synthetic",
      "resolution": { "width": 16, "height": 16 },
      "textures": [{
        "source": "data:image/png;base64,iVBORw0KGgo=",
        "path": "definitely/missing/texture.png"
      }],
      "elements": [{
        "uuid": "elem-1",
        "name": "cube",
        "from": [0, 0, 0],
        "to": [16, 16, 16],
        "origin": [0, 0, 0],
        "rotation": [0, 0, 0],
        "faces": {
          "north": { "uv": [0, 0, 16, 16], "texture": 0 },
          "south": { "uv": [0, 0, 16, 16], "texture": 0 },
          "east":  { "uv": [0, 0, 16, 16], "texture": 0 },
          "west":  { "uv": [0, 0, 16, 16], "texture": 0 },
          "up":    { "uv": [0, 0, 16, 16], "texture": 0 },
          "down":  { "uv": [0, 0, 16, 16], "texture": 0 }
        }
      }],
      "outliner": [{
        "uuid": "bone-root",
        "name": "root",
        "origin": [0, 0, 0],
        "rotation": [0, 0, 0],
        "children": [{
          "uuid": "bone-child",
          "name": "child",
          "origin": [16, 0, 0],
          "rotation": [0, 0, 0],
          "children": ["elem-1"]
        }]
      }],
      "animations": [{
        "name": "test_loop",
        "length": 2.0,
        "loop": "loop",
        "snapping": 24,
        "interpolation": "linear",
        "animators": {
          "bone-root": {
            "name": "root",
            "type": "bone",
            "keyframes": [
              { "channel": "rotation", "time": 0.0, "interpolation": "linear",
                "data_points": [{ "x": 0, "y": 0, "z": 0 }] },
              { "channel": "rotation", "time": 1.0, "interpolation": "linear",
                "data_points": [{ "x": "0", "y": "90", "z": "0" }] },
              { "channel": "rotation", "time": 2.0, "interpolation": "linear",
                "data_points": [{ "x": 0, "y": 0, "z": 0 }] }
            ]
          },
          "bone-child": {
            "name": "child",
            "type": "bone",
            "keyframes": [
              { "channel": "position", "time": 0.0, "interpolation": "step",
                "data_points": [{ "x": 0, "y": 0, "z": 0 }] },
              { "channel": "position", "time": 1.0, "interpolation": "step",
                "data_points": [{ "x": 0, "y": 16, "z": 0 }] }
            ]
          }
        }
      }]
    }"#
}

#[test]
fn euler_rotation_order_matches_csharp_row_vector_semantics() {
    // C#: v * CreateRotationX(90) * CreateRotationY(90) * CreateRotationZ(0).
    // (0,1,0) -> (0,0,1) -> (1,0,0).
    let m = BbMathHelper::create_from_euler_degrees(Vec3::new(90.0, 90.0, 0.0));
    let p = m.transform_point3(Vec3::Y);
    assert!(
        (p - Vec3::X).length() < 1e-5,
        "expected (1,0,0), got {p:?}"
    );

    // Single-axis checks.
    let mx = BbMathHelper::create_from_euler_degrees(Vec3::new(90.0, 0.0, 0.0));
    assert!((mx.transform_point3(Vec3::Y) - Vec3::Z).length() < 1e-5);
    let my = BbMathHelper::create_from_euler_degrees(Vec3::new(0.0, 90.0, 0.0));
    assert!((my.transform_point3(Vec3::X) - Vec3::NEG_Z).length() < 1e-5);
    let mz = BbMathHelper::create_from_euler_degrees(Vec3::new(0.0, 0.0, 90.0));
    assert!((mz.transform_point3(Vec3::X) - Vec3::Y).length() < 1e-5);
}

#[test]
fn model_offset_composition_matches_csharp() {
    let offset = ModelOffset {
        position: Vec3::new(1.0, 2.0, 3.0),
        rotation: Vec3::new(0.0, 90.0, 0.0),
        scale: Vec3::splat(2.0),
    };
    // p * scale * rotationY(90) * translation -> (1, 2, 1).
    let p = offset.to_matrix().transform_point3(Vec3::X);
    assert!((p - Vec3::new(1.0, 2.0, 1.0)).length() < 1e-5, "got {p:?}");
}

#[test]
fn synthetic_bbmodel_parses_bones_elements_texture_and_animation() {
    let model = BbModelLoader::parse_json(synthetic_model_json(), -1);

    assert_eq!(model.name, "synthetic");
    assert_eq!(model.texture_width, 16);
    assert_eq!(model.texture_height, 16);
    assert!(model.texture_data.as_ref().is_some_and(|d| !d.is_empty()));
    assert!(model.has_external_texture);
    assert_eq!(model.elements.len(), 1);
    assert_eq!(model.elements[0].parent_bone_uuid.as_deref(), Some("bone-child"));
    assert_eq!(model.elements[0].root_group_uuid.as_deref(), Some("bone-root"));
    assert_eq!(model.bones.len(), 2);
    assert_eq!(model.bones[0].parent_uuid, None);
    assert_eq!(model.bones[1].parent_uuid.as_deref(), Some("bone-root"));
    assert!(model.bones[0].children_uuids.contains(&"bone-child".to_string()));
    assert_eq!(model.bones[1].element_uuids, vec!["elem-1".to_string()]);

    let anim = model.animations.get("test_loop").expect("animation imported");
    assert_eq!(anim.length, 2.0);
    assert_eq!(anim.loop_mode, "loop");
    assert_eq!(anim.animators.len(), 2);
    let root_kfs = &anim.animators["bone-root"].keyframes;
    assert_eq!(root_kfs.len(), 3);
    assert_eq!(root_kfs[1].value, Some(Vec3::new(0.0, 90.0, 0.0)));
    assert_eq!(root_kfs[1].channel, "rotation");
    let child_kfs = &anim.animators["bone-child"].keyframes;
    assert_eq!(child_kfs[0].interpolation, "step");
}

#[test]
fn synthetic_model_mesh_builder_produces_valid_geometry() {
    let model = BbModelLoader::parse_json(synthetic_model_json(), -1);
    let mut mesh = BbMeshBuilder::new();
    mesh.build(&model);

    assert_eq!(mesh.vertex_count(), 36);
    assert_eq!(mesh.index_count(), 36);
    assert!(mesh.indices().iter().all(|&i| (i as usize) < mesh.vertex_count()));
    for v in mesh.vertices() {
        assert!(v.position.is_finite());
        assert!(v.normal.is_finite());
        assert!((v.normal.length() - 1.0).abs() < 1e-4);
        assert!(v.uv.x >= 0.0 && v.uv.x <= 1.0);
        assert!(v.uv.y >= 0.0 && v.uv.y <= 1.0);
    }
    // Cube 0..16 block units minus parent bone origin (16,0,0) -> [-1,0,0]..[0,1,1].
    let min = mesh
        .vertices()
        .iter()
        .fold(Vec3::splat(f32::MAX), |a, v| a.min(v.position));
    let max = mesh
        .vertices()
        .iter()
        .fold(Vec3::splat(f32::MIN), |a, v| a.max(v.position));
    assert!((min - Vec3::new(-1.0, 0.0, 0.0)).length() < 1e-5, "min={min:?}");
    assert!((max - Vec3::new(0.0, 1.0, 1.0)).length() < 1e-5, "max={max:?}");
}

#[test]
fn mesh_builder_applies_element_rotation_with_euler_order() {
    let mut faces = BbFaceData::default();
    let face = BbFace {
        uv: [0.0, 0.0, 16.0, 16.0],
        texture: 0,
    };
    faces.north = face.clone();
    faces.south = face.clone();
    faces.east = face.clone();
    faces.west = face.clone();
    faces.up = face.clone();
    faces.down = face;

    let model = BbModelData {
        name: "rot".into(),
        texture_width: 16,
        texture_height: 16,
        elements: vec![BbElement {
            uuid: "e".into(),
            from: Vec3::ZERO,
            to: Vec3::splat(16.0),
            origin: Vec3::ZERO,
            rotation: Vec3::new(90.0, 90.0, 0.0),
            faces,
            ..Default::default()
        }],
        ..Default::default()
    };

    let mut mesh = BbMeshBuilder::new();
    mesh.build(&model);

    // The north face corner (0,1,0) rotated by euler (90,90,0) -> (1,0,0).
    let found = mesh
        .vertices()
        .iter()
        .any(|v| (v.position - Vec3::X).length() < 1e-5);
    assert!(found, "expected rotated vertex at (1,0,0)");
}

#[test]
fn real_models_import_without_game() {
    // Spear: flat outliner, stale absolute texture path + embedded PNG.
    let spear = load_real_model("Spear.bbmodel", -1);
    assert_eq!(spear.name, "DustSpear");
    assert_eq!(spear.elements.len(), 45);
    assert!(spear.texture_data.as_ref().is_some_and(|d| d.len() > 1000));
    assert!(spear.has_external_texture);

    let mut spear_mesh = BbMeshBuilder::new();
    spear_mesh.build(&spear);
    assert!(spear_mesh.vertex_count() > 0);
    assert_eq!(spear_mesh.index_count() % 6, 0);
    assert!(spear_mesh
        .indices()
        .iter()
        .all(|&i| (i as usize) < spear_mesh.vertex_count()));

    // Embedded data wins over the stale absolute path.
    let choice = choose_model_texture(&spear);
    assert!(matches!(choice, ModelTextureChoice::Embedded(_)));

    let registry = ModelTextureRegistry::new();
    let texture_name = register_model_texture(&registry, &spear);
    assert_eq!(texture_name, "DustSpear");
    let info = registry.texture_info(&texture_name).expect("texture registered");
    assert!(!info.is_external_file);
    assert!(info.embedded_data.is_some());

    // mp5: all elements with root_group_index = -1, subset otherwise.
    let mp5_all = load_real_model("mp5_bb.bbmodel", -1);
    assert_eq!(mp5_all.name, "km2_mp5_bb");
    assert_eq!(mp5_all.elements.len(), 193);
    assert_eq!(mp5_all.root_group_uuids.len(), 2);
    assert!(!mp5_all.bones.is_empty());
    assert!(mp5_all.animations.len() >= 9, "animations={}", mp5_all.animations.len());

    let mp5_root0 = load_real_model("mp5_bb.bbmodel", 0);
    assert!(!mp5_root0.elements.is_empty());
    assert!(mp5_root0.elements.len() < mp5_all.elements.len());

    let mut mp5_mesh = BbMeshBuilder::new();
    mp5_mesh.build(&mp5_all);
    assert!(mp5_mesh.vertex_count() > 0);
    assert!(mp5_mesh
        .indices()
        .iter()
        .all(|&i| (i as usize) < mp5_mesh.vertex_count()));
    for v in mp5_mesh.vertices().iter().step_by(97) {
        assert!(v.position.is_finite());
        assert!(v.normal.is_finite());
        assert!(v.uv.x.is_finite() && v.uv.y.is_finite());
    }

    // Real animation data parsed and can be evaluated by the player.
    let mut mp5_player = BbAnimationPlayer::new(mp5_all.clone());
    let idle_name = mp5_all
        .animations
        .keys()
        .find(|n| n.contains("idle") && !n.contains("shoot"))
        .cloned()
        .expect("idle animation");
    assert!(mp5_player.get_animation_length(&idle_name) > 0.0);
    mp5_player.play(&idle_name);
    mp5_player.update(0.25);
    assert!(mp5_player.is_playing());
    assert!(!mp5_player.animated_world_transforms().is_empty());

    // Lantern bbmodel also imports with embedded texture.
    let lantern = load_real_model("CrystalLanternUp.bbmodel", -1);
    assert_eq!(lantern.name, "CrystalLanternUp");
    assert_eq!(lantern.elements.len(), 12);
    assert!(lantern.texture_data.as_ref().is_some_and(|d| !d.is_empty()));
}

#[test]
fn synthetic_animation_player_interpolates_deforms_and_resets() {
    let model = BbModelLoader::parse_json(synthetic_model_json(), -1);
    let mut player = BbAnimationPlayer::new(model.clone());
    let mut mesh = BbMeshBuilder::new();
    mesh.build(&model);
    let base_vertices = mesh.base_vertices().to_vec();
    let mut animator = BbSkeletalAnimator::new();
    animator.initialize(&mesh, &model);

    player.play("test_loop");
    assert!(player.is_playing());
    assert_eq!(player.current_animation(), "test_loop");

    player.update(0.5);
    assert!((player.time() - 0.5).abs() < 1e-6);
    assert!(!player.animated_world_transforms().is_empty());

    let animated = animator.apply_animation(&player);
    assert_eq!(animated.len(), base_vertices.len());
    let moved = animated
        .iter()
        .zip(base_vertices.iter())
        .any(|(a, b)| (a.position - b.position).length() > 1e-4);
    assert!(moved, "skeletal animation should deform mesh vertices");
    assert!(animated.iter().all(|v| v.position.is_finite()));

    // Loop wraps modulo animation length.
    player.update(2.0);
    assert!(player.time() >= 0.0 && player.time() < 2.0);

    // Stop resets bones to rest pose.
    player.stop();
    assert!(!player.is_playing());
    assert_eq!(player.current_animation(), "");
    assert_eq!(player.time(), 0.0);
    let rest = BbAnimationPlayer::new(model.clone());
    for (uuid, transform) in rest.animated_world_transforms() {
        let got = player
            .animated_world_transforms()
            .get(uuid)
            .expect("bone transform after stop");
        assert!(
            (*got - *transform).to_cols_array().iter().all(|v| v.abs() < 1e-5),
            "bone {uuid} not reset to rest pose"
        );
    }
}

#[test]
fn model_cache_reuses_and_invalidates() {
    struct CountingLoader {
        loads: AtomicUsize,
    }
    impl IModelLoader for CountingLoader {
        fn load_with_root_group(&self, path: &str, root_group_index: i32) -> BbModelData {
            let n = self.loads.fetch_add(1, Ordering::SeqCst);
            BbModelData {
                name: format!("{path}:{root_group_index}:{n}"),
                ..Default::default()
            }
        }
    }

    let loader = CountingLoader {
        loads: AtomicUsize::new(0),
    };
    let mut cache = ModelCache::new(Box::new(loader));

    let a = cache.get_or_load("m.bbmodel", -1);
    let b = cache.get_or_load("m.bbmodel", -1);
    assert!(std::sync::Arc::ptr_eq(&a, &b));
    assert!(cache.try_get("m.bbmodel", -1).is_some());
    assert!(cache.try_get("m.bbmodel", 0).is_none());

    let c = cache.get_or_load("m.bbmodel", 0);
    assert!(!std::sync::Arc::ptr_eq(&a, &c));

    cache.invalidate("m.bbmodel", -1);
    assert!(cache.try_get("m.bbmodel", -1).is_none());
    let d = cache.get_or_load("m.bbmodel", -1);
    assert!(!std::sync::Arc::ptr_eq(&a, &d));

    cache.clear();
    assert!(cache.try_get("m.bbmodel", -1).is_none());
}

#[test]
fn texture_choice_prefers_embedded_then_external() {
    let both = BbModelData {
        name: "m".into(),
        texture_width: 32,
        texture_height: 32,
        texture_data: Some(vec![1, 2, 3]),
        texture_file_path: Some("Textures/model.png".into()),
        has_external_texture: true,
        ..Default::default()
    };
    assert_eq!(
        choose_model_texture(&both),
        ModelTextureChoice::Embedded(&[1, 2, 3])
    );

    let registry = ModelTextureRegistry::new();
    let name = register_model_texture(&registry, &both);
    assert_eq!(name, "m");
    let info = registry.texture_info("m").expect("registered");
    assert!(info.embedded_data.is_some());
    assert!(!info.is_external_file);

    // External-only model.
    let external_only = BbModelData {
        name: "ext".into(),
        texture_width: 32,
        texture_height: 32,
        texture_file_path: Some("Textures/model.png".into()),
        has_external_texture: true,
        ..Default::default()
    };
    assert_eq!(
        choose_model_texture(&external_only),
        ModelTextureChoice::External("Textures/model.png")
    );
    let registry = ModelTextureRegistry::new();
    let ext_name = register_model_texture(&registry, &external_only);
    assert_eq!(ext_name, "Textures/model.png");
    let ext_info = registry.texture_info(&ext_name).expect("registered");
    assert!(ext_info.is_external_file);
    assert!(ext_info.embedded_data.is_none());

    // No texture at all.
    let none_model = BbModelData {
        name: "none".into(),
        ..Default::default()
    };
    assert_eq!(choose_model_texture(&none_model), ModelTextureChoice::None);
}

/// Центр AABB всех вершин меша в позе анимации `animation` в момент `time`.
fn pose_bounds_center(
    model: &BbModelData,
    animator: &mut BbSkeletalAnimator,
    animation: &str,
    time: f32,
) -> Vec3 {
    let mut player = BbAnimationPlayer::new(model.clone());
    player.play(animation);
    player.update(time.max(1e-4));
    let verts = animator.apply_animation(&player);
    let min = verts
        .iter()
        .fold(Vec3::splat(f32::MAX), |a, v| a.min(v.position));
    let max = verts
        .iter()
        .fold(Vec3::splat(f32::MIN), |a, v| a.max(v.position));
    (min + max) * 0.5
}

#[test]
fn mp5_idle_shoot_keeps_gun_pose_near_idle_unlike_aim_shoot() {
    let model = load_real_model("mp5_bb.bbmodel", -1);
    let mut mesh = BbMeshBuilder::new();
    mesh.build(&model);
    let mut animator = BbSkeletalAnimator::new();
    animator.initialize(&mesh, &model);

    let name_for = |key: &str| {
        model
            .ordered_animation_names()
            .into_iter()
            .find(|n| n.ends_with(key))
            .unwrap()
            .to_string()
    };

    let idle_center = pose_bounds_center(&model, &mut animator, &name_for("idle"), 0.05);
    for t in [0.0f32, 0.04167, 0.08333, 0.1, 0.15] {
        let center = pose_bounds_center(&model, &mut animator, &name_for("idle_shoot"), t);
        let shift = (center - idle_center).length();
        assert!(
            shift < 0.12,
            "idle_shoot at t={t} moved gun center by {shift:.3} ({center:?} vs {idle_center:?})"
        );
    }

    // Aimed shooting pose must stay clearly different, otherwise this
    // regression test would not catch accidentally playing it.
    let aim_center = pose_bounds_center(&model, &mut animator, &name_for("aim_shoot"), 0.05);
    let aim_shift = (aim_center - idle_center).length();
    assert!(
        aim_shift > 0.2,
        "aim_shoot should differ from idle pose, got shift {aim_shift:.3}"
    );
}

#[test]
fn mp5_animation_order_matches_json() {
    let model = load_real_model("mp5_bb.bbmodel", -1);
    let expected = [
        "idle",
        "hide",
        "take",
        "idle_shoot",
        "aim_shoot",
        "run",
        "inspection",
        "reload",
        "aim",
    ];
    assert_eq!(model.animation_order.len(), expected.len());
    for (name, suffix) in model.animation_order.iter().zip(expected) {
        assert!(name.ends_with(suffix), "expected animation *{suffix}, got {name}");
    }
}

#[test]
fn all_loaded_models_have_finite_mesh_bounds_and_faces() {
    for name in [
        "Spear.bbmodel",
        "mp5_bb.bbmodel",
        "Crystal.bbmodel",
        "CrystalLanternUp.bbmodel",
    ] {
        let model = load_real_model(name, -1);
        assert!(!model.elements.is_empty(), "{name} should have elements");
        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);
        assert!(mesh.vertex_count() > 0, "{name} mesh empty");
        assert_eq!(mesh.vertex_count() % 6, 0, "{name} vertices not quads");
        assert_eq!(mesh.index_count(), mesh.vertex_count(), "{name} index mismatch");
        let mut seen: HashMap<u32, ()> = HashMap::new();
        for &idx in mesh.indices() {
            assert!((idx as usize) < mesh.vertex_count(), "{name} bad index");
            seen.insert(idx, ());
        }
        for v in mesh.vertices() {
            assert!(v.position.is_finite(), "{name} non-finite position");
            assert!(v.normal.is_finite(), "{name} non-finite normal");
            assert!(v.uv.x.is_finite() && v.uv.y.is_finite(), "{name} bad uv");
        }
    }
}
