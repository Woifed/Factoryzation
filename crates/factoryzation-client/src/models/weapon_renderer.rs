use wgpu::util::DeviceExt;
use std::collections::HashMap;
use std::sync::Arc;

use glam::{Mat4, Vec3};

use factoryzation_common::items::ItemId;

use super::abstractions::{IAnimationPlayer, IMeshBuilder, ISkeletalAnimator};
use super::bb_animation_player::BbAnimationPlayer;
use super::bb_mesh_builder::BbMeshBuilder;
use super::bb_model_data::BbModelData;
use super::bb_model_loader::BbModelLoader;
use super::bb_skeletal_animator::BbSkeletalAnimator;
use super::block_model_renderer::{ItemPipeline, ModelUniform};
use super::model_cache::ModelCache;
use super::model_offset::ModelOffset;
use super::model_texture::register_model_texture;

use factoryzation_engine::rendering::ModelTextureRegistry;

const SWAY_POS_GAIN: f32 = 0.00008;
const SWAY_ROT_GAIN: f32 = 0.010;
const SWAY_MAX_POS: f32 = 0.05;
const SWAY_MAX_ROT: f32 = 6.0;
const SWAY_SMOOTHING: f32 = 10.0;

const SHOOT_ANIM_DURATION: f32 = 0.1;
const RELOAD_ANIM_DURATION: f32 = 2.5;

struct GpuMesh {
    #[allow(dead_code)]
    vertex_buffer: wgpu::Buffer,
    #[allow(dead_code)]
    index_buffer: wgpu::Buffer,
    index_count: u32,
}

/// Рендер оружия от первого лица: состояние машины (смена/приседание/
/// выстрел/перезарядка/осмотр/прицел), sway от движения камеры и
/// скелетная анимация bbmodel (аналог `WeaponRenderer` из C#).
pub struct WeaponRenderer {
    item: ItemPipeline,

    model_cache: ModelCache,
    texture_registry: Arc<ModelTextureRegistry>,

    models: HashMap<ItemId, Arc<BbModelData>>,
    meshes: HashMap<ItemId, BbMeshBuilder>,
    animators: HashMap<ItemId, BbSkeletalAnimator>,
    anim_players: HashMap<ItemId, BbAnimationPlayer>,
    weapon_texture_names: HashMap<ItemId, String>,
    gpu_buffers: HashMap<ItemId, GpuMesh>,
    offsets: HashMap<ItemId, ModelOffset>,
    texture_bind_groups: HashMap<String, wgpu::BindGroup>,

    current_item_id: ItemId,
    target_item_id: ItemId,
    is_shooting: bool,
    shoot_timer: f32,
    is_reloading: bool,
    reload_timer: f32,
    pending_reload: bool,
    is_taking: bool,
    take_timer: f32,
    is_hiding: bool,
    hide_timer: f32,
    idle_enabled: bool,

    is_inspecting: bool,
    inspect_timer: f32,
    is_aiming: bool,

    cam_yaw: f32,
    cam_pitch: f32,

    pub wireframe_mode: bool,
    prev_yaw: f32,
    prev_pitch: f32,
    has_prev_cam: bool,
    sway_pos: Vec3,
    sway_rot: Vec3,
}

impl WeaponRenderer {
    pub fn new(
        device: &Arc<wgpu::Device>,
        queue: &Arc<wgpu::Queue>,
        format: wgpu::TextureFormat,
        texture_registry: Arc<ModelTextureRegistry>,
    ) -> Self {
        Self {
            item: ItemPipeline::new(device, queue, format),
            model_cache: ModelCache::new(Box::new(BbModelLoader::new())),
            texture_registry,
            models: HashMap::new(),
            meshes: HashMap::new(),
            animators: HashMap::new(),
            anim_players: HashMap::new(),
            weapon_texture_names: HashMap::new(),
            gpu_buffers: HashMap::new(),
            offsets: HashMap::new(),
            texture_bind_groups: HashMap::new(),
            current_item_id: ItemId::None,
            target_item_id: ItemId::None,
            is_shooting: false,
            shoot_timer: 0.0,
            is_reloading: false,
            reload_timer: 0.0,
            pending_reload: false,
            is_taking: false,
            take_timer: 0.0,
            is_hiding: false,
            hide_timer: 0.0,
            idle_enabled: true,
            is_inspecting: false,
            inspect_timer: 0.0,
            is_aiming: false,
            cam_yaw: 0.0,
            cam_pitch: 0.0,
            wireframe_mode: false,
            prev_yaw: 0.0,
            prev_pitch: 0.0,
            has_prev_cam: false,
            sway_pos: Vec3::ZERO,
            sway_rot: Vec3::ZERO,
        }
    }

    pub fn load_weapon(&mut self, item_id: ItemId, model_path: &str, root_group_index: i32) {
        if self.models.contains_key(&item_id) {
            return;
        }

        let model = self.model_cache.get_or_load(model_path, root_group_index);

        let mut mesh = BbMeshBuilder::new();
        mesh.build(&model);

        let mut animator = BbSkeletalAnimator::new();
        animator.initialize(&mesh, &model);

        let anim_player = BbAnimationPlayer::from_arc(Arc::clone(&model));

        let texture_name = register_model_texture(&self.texture_registry, &model);

        self.weapon_texture_names.insert(item_id, texture_name.clone());
        self.upload_mesh(item_id, &mesh);

        if !self.texture_bind_groups.contains_key(&texture_name) {
            let texture = self
                .texture_registry
                .get_or_load_texture(&self.item.device, &self.item.queue, &texture_name);
            let bind_group = self.item.make_texture_bind_group(&texture);
            self.texture_bind_groups.insert(texture_name, bind_group);
        }

        self.models.insert(item_id, model);
        self.meshes.insert(item_id, mesh);
        self.animators.insert(item_id, animator);
        self.anim_players.insert(item_id, anim_player);
    }

    pub fn set_weapon_offset(&mut self, item_id: ItemId, offset: ModelOffset) {
        self.offsets.insert(item_id, offset);
    }

    pub fn set_camera_rotation(&mut self, yaw: f32, pitch: f32) {
        self.cam_yaw = yaw;
        self.cam_pitch = pitch;
    }

    fn update_sway(&mut self, dt: f32) {
        if dt <= 0.0 {
            return;
        }

        if !self.has_prev_cam {
            self.prev_yaw = self.cam_yaw;
            self.prev_pitch = self.cam_pitch;
            self.has_prev_cam = true;
        }

        let vel_yaw = (self.cam_yaw - self.prev_yaw) / dt;
        let vel_pitch = (self.cam_pitch - self.prev_pitch) / dt;
        self.prev_yaw = self.cam_yaw;
        self.prev_pitch = self.cam_pitch;

        let target_pos = Vec3::new(
            (-vel_yaw * SWAY_POS_GAIN).clamp(-SWAY_MAX_POS, SWAY_MAX_POS),
            (vel_pitch * SWAY_POS_GAIN).clamp(-SWAY_MAX_POS, SWAY_MAX_POS),
            0.0,
        );

        let target_rot = Vec3::new(
            (vel_pitch * SWAY_ROT_GAIN).clamp(-SWAY_MAX_ROT, SWAY_MAX_ROT),
            (-vel_yaw * SWAY_ROT_GAIN).clamp(-SWAY_MAX_ROT, SWAY_MAX_ROT),
            (-vel_yaw * SWAY_ROT_GAIN * 0.5).clamp(-SWAY_MAX_ROT, SWAY_MAX_ROT),
        );

        let t = 1.0 - (-dt * SWAY_SMOOTHING).exp();
        self.sway_pos = self.sway_pos.lerp(target_pos, t);
        self.sway_rot = self.sway_rot.lerp(target_rot, t);
    }

    pub fn get_weapon_offset(&self, item_id: ItemId) -> ModelOffset {
        self.offsets
            .get(&item_id)
            .copied()
            .unwrap_or_else(ModelOffset::identity)
    }

    pub fn set_current_weapon(&mut self, item_id: ItemId) {
        if self.target_item_id == item_id {
            return;
        }
        self.target_item_id = item_id;

        if self.is_hiding {
            return;
        }

        if self.current_item_id != ItemId::None && self.current_item_id != item_id {
            self.begin_hide();
        } else {
            self.equip_weapon(item_id);
        }
    }

    fn begin_hide(&mut self) {
        let cur = self.current_item_id;
        if let (Some(player), Some(model)) =
            (self.anim_players.get_mut(&cur), self.models.get(&cur))
        {
            if let Some(hide) = find_animation(model, "hide") {
                player.play(&hide);
                self.is_hiding = true;
                self.is_taking = false;
                self.hide_timer = player.get_animation_length(&hide);
                if self.hide_timer <= 0.0 {
                    self.hide_timer = 0.01;
                }
                return;
            }
        }

        self.complete_hide();
    }

    fn complete_hide(&mut self) {
        self.is_hiding = false;

        let cur = self.current_item_id;
        if cur != ItemId::None {
            if let Some(old_player) = self.anim_players.get_mut(&cur) {
                old_player.stop();
            }
        }

        if self.target_item_id != ItemId::None {
            let target = self.target_item_id;
            self.equip_weapon(target);
        } else {
            self.current_item_id = ItemId::None;
        }
    }

    fn equip_weapon(&mut self, item_id: ItemId) {
        self.current_item_id = item_id;
        self.is_hiding = false;
        self.is_taking = false;
        self.is_inspecting = false;
        self.is_aiming = false;
        self.is_reloading = false;
        self.pending_reload = false;

        if item_id == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&item_id) else {
            return;
        };
        if model.animations.is_empty() {
            return;
        }
        let Some(player) = self.anim_players.get_mut(&item_id) else {
            return;
        };

        if let Some(take) = find_animation(model, "take") {
            player.play(&take);
            self.is_taking = true;
            self.take_timer = player.get_animation_length(&take);
            if self.take_timer <= 0.0 {
                self.take_timer = 0.01;
            }
        } else if self.idle_enabled {
            if let Some(idle) = find_idle_animation(model) {
                player.play(&idle);
            }
        }
    }

    pub fn trigger_shoot(&mut self) {
        self.is_shooting = true;
        self.shoot_timer = SHOOT_ANIM_DURATION;

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        let aiming = factoryzation_game::ecs::camera_sync_system::aim_active();
        let mut shoot = if aiming {
            find_animation(model, "aim_shoot")
        } else {
            find_animation(model, "shoot")
        };
        if shoot.is_none() && aiming {
            shoot = find_animation(model, "shoot");
        }
        if let Some(shoot) = shoot {
            player.play(&shoot);
        }
    }

    pub fn toggle_idle(&mut self) {
        self.idle_enabled = !self.idle_enabled;

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        if self.idle_enabled {
            if !model.animations.is_empty() {
                if let Some(idle) = find_idle_animation(model) {
                    player.play(&idle);
                }
            }
        } else {
            player.stop();
        }
    }

    pub fn trigger_reload(&mut self) {
        if self.is_reloading || self.pending_reload {
            return;
        }
        self.is_reloading = true;
        self.reload_timer = RELOAD_ANIM_DURATION;

        if self.is_shooting {
            self.pending_reload = true;
            return;
        }

        self.play_reload_animation();
    }

    fn play_reload_animation(&mut self) {
        self.reload_timer = RELOAD_ANIM_DURATION;

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        if let Some(reload) = find_animation(model, "reload") {
            player.play(&reload);
        }
    }

    pub fn is_aiming(&self) -> bool {
        self.is_aiming
    }

    pub fn trigger_aim(&mut self, _aiming: bool) {
        let aim = factoryzation_game::ecs::camera_sync_system::aim_active();
        if self.is_aiming == aim {
            return;
        }
        self.is_aiming = aim;

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        if aim {
            if let Some(a) = find_animation(model, "aim") {
                player.play(&a);
            }
        } else if !self.is_shooting
            && !self.is_reloading
            && !self.is_inspecting
            && !self.is_taking
            && !self.is_hiding
        {
            play_rest(
                model,
                player,
                self.is_aiming,
                self.is_shooting,
                self.is_reloading,
                self.is_inspecting,
            );
        }
    }

    pub fn trigger_inspect(&mut self) {
        if self.is_inspecting || self.is_reloading || self.is_taking || self.is_hiding {
            return;
        }

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        let Some(inspect) = find_animation(model, "inspect") else {
            return;
        };

        player.play(&inspect);
        self.is_inspecting = true;
        self.inspect_timer = player.get_animation_length(&inspect);
        if self.inspect_timer <= 0.0 {
            self.inspect_timer = 2.0;
        }
    }

    pub fn update(&mut self, delta_time: f32) {
        self.update_sway(delta_time);

        if self.is_hiding {
            self.hide_timer -= delta_time;
            if self.hide_timer <= 0.0 {
                self.complete_hide();
            }
        } else if self.is_taking {
            self.take_timer -= delta_time;
            if self.take_timer <= 0.0 {
                self.is_taking = false;
                self.return_to_idle();
            }
        }

        if self.is_shooting {
            self.shoot_timer -= delta_time;
            if self.shoot_timer <= 0.0 {
                self.is_shooting = false;
                if self.pending_reload {
                    self.pending_reload = false;
                    self.play_reload_animation();
                } else {
                    self.return_to_idle();
                }
            }
        }

        if self.is_reloading {
            self.reload_timer -= delta_time;
            if self.reload_timer <= 0.0 {
                self.is_reloading = false;
                self.pending_reload = false;
                self.return_to_idle();
            }
        }

        if self.is_inspecting {
            self.inspect_timer -= delta_time;
            if self.inspect_timer <= 0.0 {
                self.is_inspecting = false;
                self.return_to_idle();
            }
        }

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        if let Some(anim_player) = self.anim_players.get_mut(&cur) {
            anim_player.update(delta_time);
        }
        self.apply_and_upload_animation(cur);
    }

    fn apply_and_upload_animation(&mut self, item_id: ItemId) {
        let Some(animator) = self.animators.get_mut(&item_id) else {
            return;
        };
        let Some(buffers) = self.gpu_buffers.get(&item_id) else {
            return;
        };
        let Some(player) = self.anim_players.get(&item_id) else {
            return;
        };

        let animated_vertices = animator.apply_animation(player);
        if animated_vertices.is_empty() {
            return;
        }

        self.item.queue.write_buffer(
            &buffers.vertex_buffer,
            0,
            bytemuck::cast_slice(&animated_vertices),
        );
    }

    fn return_to_idle(&mut self) {
        if !self.idle_enabled {
            return;
        }

        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(model) = self.models.get(&cur) else {
            return;
        };
        let Some(player) = self.anim_players.get_mut(&cur) else {
            return;
        };

        play_rest(
            model,
            player,
            self.is_aiming,
            self.is_shooting,
            self.is_reloading,
            self.is_inspecting,
        );
    }

    /// Рисует оружие. ВНИМАНИЕ: в C# перед этим очищался depth-буфер
    /// (`glClear(DepthBufferBit)`) — в wgpu буфер очищается при создании
    /// pass'а, поэтому вызывать в отдельном pass с `depth_stencil_attachment
    /// .depth_ops = Clear`.
    pub fn render<'a>(&'a mut self, pass: &mut wgpu::RenderPass<'a>, projection: Mat4) {
        let cur = self.current_item_id;
        if cur == ItemId::None {
            return;
        }
        let Some(buffers) = self.gpu_buffers.get(&cur) else {
            return;
        };
        let Some(texture_name) = self.weapon_texture_names.get(&cur) else {
            return;
        };
        let Some(texture_bind) = self.texture_bind_groups.get(texture_name) else {
            return;
        };

        // C#: weaponView = Identity, поэтому view*projection = projection.
        self.item.write_view_proj(projection);

        let mut weapon_offset = self.get_weapon_offset(cur);
        weapon_offset.position += self.sway_pos;
        weapon_offset.rotation += self.sway_rot;
        let model = weapon_offset.to_matrix();

        let uniforms = [ModelUniform::new(model, false)];
        self.item.write_models(&uniforms);

        let this: &'a Self = &*self;
        this.item.bind_frame(pass, this.wireframe_mode);
        this.item.draw(
            pass,
            texture_bind,
            &buffers.vertex_buffer,
            &buffers.index_buffer,
            buffers.index_count,
            0,
        );
    }

    pub fn set_wireframe_mode(&mut self, enabled: bool) {
        self.wireframe_mode = enabled;
    }

    fn upload_mesh(&mut self, item_id: ItemId, mesh: &BbMeshBuilder) {
        if mesh.vertex_count() == 0 {
            return;
        }

        let vertex_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("weapon vertex buffer"),
                contents: bytemuck::cast_slice(mesh.vertices()),
                // COPY_DST — для ежекадровой перезаписи анимированных вершин.
                usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
            });
        let index_buffer = self
            .item
            .device
            .create_buffer_init(&wgpu::util::BufferInitDescriptor {
                label: Some("weapon index buffer"),
                contents: bytemuck::cast_slice(mesh.indices()),
                usage: wgpu::BufferUsages::INDEX,
            });

        self.gpu_buffers.insert(
            item_id,
            GpuMesh {
                vertex_buffer,
                index_buffer,
                index_count: mesh.index_count() as u32,
            },
        );
    }

    pub fn dispose(&mut self) {
        self.gpu_buffers.clear();
        self.texture_bind_groups.clear();
        for mesh in self.meshes.values_mut() {
            mesh.dispose();
        }
        self.meshes.clear();
    }
}

fn find_idle_animation(model: &BbModelData) -> Option<String> {
    let names = model.ordered_animation_names();
    for &name in &names {
        if name.contains("idle") && !name.contains("shoot") && !name.contains("reload") {
            return Some(name.to_string());
        }
    }
    names.first().map(|name| (*name).to_string())
}

fn find_animation(model: &BbModelData, keyword: &str) -> Option<String> {
    let mut contains_match: Option<String> = None;
    for name in model.ordered_animation_names() {
        let norm = normalize_animation_name(name);
        if norm == keyword {
            return Some(name.to_string());
        }
        if contains_match.is_none() && norm.contains(keyword) {
            contains_match = Some(name.to_string());
        }
    }
    contains_match
}

fn normalize_animation_name(name: &str) -> String {
    let after = name.rsplit('.').next().unwrap_or(name);
    after.trim().to_string()
}

fn play_rest(
    model: &BbModelData,
    player: &mut BbAnimationPlayer,
    is_aiming: bool,
    is_shooting: bool,
    is_reloading: bool,
    is_inspecting: bool,
) {
    if is_aiming && !is_shooting && !is_reloading && !is_inspecting {
        if let Some(aim) = find_animation(model, "aim") {
            player.play(&aim);
            return;
        }
    }

    if !model.animations.is_empty() {
        if let Some(idle) = find_idle_animation(model) {
            player.play(&idle);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn load_mp5() -> BbModelData {
        let path = std::path::PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("../../legacy-csharp/src/Factoryzation.Client/Models/mp5_bb.bbmodel");
        let json = std::fs::read_to_string(&path).expect("read mp5");
        BbModelLoader::parse_json(&json, -1)
    }

    #[test]
    fn mp5_shoot_animation_selection_is_deterministic() {
        let model = load_mp5();

        // C# Dictionary enumerates in insertion order: idle_shoot is declared
        // before aim_shoot, so a normal (non-aimed) shot must pick idle_shoot.
        // Rust HashMap iteration order used to pick aim_shoot ~randomly, which
        // visibly moved the weapon to the aimed/left pose when firing.
        for _ in 0..32 {
            let shoot = find_animation(&model, "shoot").expect("shoot animation");
            assert_eq!(normalize_animation_name(&shoot), "idle_shoot", "got {shoot}");

            let aim_shoot = find_animation(&model, "aim_shoot").expect("aim_shoot animation");
            assert_eq!(normalize_animation_name(&aim_shoot), "aim_shoot");

            let aim = find_animation(&model, "aim").expect("aim animation");
            assert_eq!(normalize_animation_name(&aim), "aim");

            let idle = find_idle_animation(&model).expect("idle animation");
            assert_eq!(normalize_animation_name(&idle), "idle");
        }
    }

    #[test]
    fn animation_order_falls_back_to_sorted_names_for_manual_models() {
        let mut animations = HashMap::new();
        for name in ["z.aim_shoot", "a.idle_shoot"] {
            animations.insert(
                name.to_string(),
                super::super::bb_model_data::BbAnimationData {
                    name: name.to_string(),
                    ..Default::default()
                },
            );
        }
        let model = BbModelData {
            animations,
            ..Default::default()
        };
        // Без animation_order порядок детерминированный (сортировка), а не
        // случайный порядок HashMap.
        let names = model.ordered_animation_names();
        assert_eq!(names, vec!["a.idle_shoot", "z.aim_shoot"]);
        assert_eq!(
            find_animation(&model, "shoot").as_deref(),
            Some("a.idle_shoot")
        );
    }
}
