#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Render.cs` — кадр отрисовки: бюджетная загрузка
// мешей, трава, небо/атмосфера/туман по погоде, trail игроков, точечные
// света и вызовы всех рендереров + HUD/чат/меню-оверлей.

use std::collections::HashMap;
use std::time::Instant;

use glam::{Mat4, Vec3};

use factoryzation_common::ecs::components::{
    CMoveInput, CPhysics, CDroppedItemRender, CPlayerScale, CVelocity,
};
use factoryzation_common::items::{BlockId, ItemId};
use factoryzation_common::world::{BlockClassifier, Chunk};
use factoryzation_game::content::GameMode;
use factoryzation_game::ecs::CameraSyncSystem;

use crate::engine::{EntityTrailEntry, SkyMath};

use super::Game;

/// Временной лимит вместо лимита по количеству: BufferData на 128 мешей
/// может занять 2–10 мс (см. profiler.log), что даёт резкие спайки.
/// Останавливаемся после первого меша, когда бюджет исчерпан — так хотя бы
/// один новый меш появляется каждый кадр, но мы не съедаем frame-time.
const MESH_UPLOAD_BUDGET_MS: f64 = 3.0;

impl Game {
    /// Забирает команды рендера модов из очереди и готовит GPU-бэкенд кадра.
    ///
    /// `render == false` — только ресурсы: draw-списки сбрасываются, ничего
    /// не выгружается (меню-кадр, где геометрия модов не рисуется).
    fn prepare_mod_graphics(&self, renderer: &super::GlRenderer, world_view_proj: Mat4, render: bool) {
        let size = renderer.surface_size();
        self.mod_graphics.set_viewport(size.0, size.1);
        let commands = self.mod_graphics.drain();
        renderer.mod_render_mut().prepare(
            renderer.device(),
            renderer.queue(),
            commands,
            world_view_proj,
            size,
            render,
        );
    }

    pub(crate) fn on_render(&mut self, dt: f64) {
        if !self.initialized {
            return;
        }
        self.drain_world_callbacks();
        // try/catch в C# печатал "[Game] Render error" — здесь паники
        // проходят как обычно (panic-hook уже установлен).
        let Some(renderer) = self.renderer.as_ref().cloned() else {
            return;
        };
        if !self.ui_mode().in_world() {
            // Меню-экраны рендерятся React в WebView; here только чистый фон.
            if let Some(mut frame) = renderer.begin_frame() {
                // Моды в меню продолжают регистрировать текстуры/шейдеры,
                // но их отрисовка не нужна — draw-списки сбрасываются.
                self.prepare_mod_graphics(&renderer, Mat4::IDENTITY, false);
                renderer.clear_surface(&mut frame);
                renderer.finish_frame(frame);
            }
            return;
        }

        self.profiler.begin_render();
        let Some(mut frame) = renderer.begin_frame() else {
            self.profiler.end_frame();
            return;
        };
        let gpu_opt = self.gpu_profiler.clone();
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.begin_frame(&mut frame.encoder, renderer.device());
        }
        if self.ecs.is_none() || self.world.is_none() {
            renderer.clear_surface(&mut frame);
            if let Some(gpu) = gpu_opt.as_ref() {
                gpu.end_frame(&mut frame.encoder);
            }
            renderer.finish_frame(frame);
            self.profiler.end_frame();
            return;
        }

        let world = self.world.clone().expect("world");
        let ecs = self.ecs.clone().expect("ecs");

        // ===================== Загрузка мешей (бюджет по времени) =====================
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.begin(&mut frame.encoder, "Gpu.PrePass");
        }
        let _ = world.consume_meshes_updated();
        let mesh_upload_limit = Self::MAX_MESH_UPLOADS_PER_FRAME_CAP;
        if world.consume_updated_meshes(&mut self.mesh_update_buffer, mesh_upload_limit) {
            let upload_sw = Instant::now();
            let mut uploaded_count = 0usize;
            for (coord, mesh) in self.mesh_update_buffer.iter() {
                if uploaded_count > 0
                    && upload_sw.elapsed().as_secs_f64() * 1000.0 > MESH_UPLOAD_BUDGET_MS
                {
                    break;
                }
                if mesh.is_valid() {
                    renderer.upload_chunk_mesh(*coord, mesh);
                } else {
                    renderer.destroy_chunk_buffer(*coord);
                }
                if let Some(bm) = self.block_model_renderer.as_ref() {
                    world.with_chunk(*coord, |chunk| bm.scan_chunk(chunk));
                }
                uploaded_count += 1;
            }
            // Возвращаем не загруженные меши обратно в очередь без клонирования
            // вершинных/индексных буферов.
            let leftovers: Vec<_> = self
                .mesh_update_buffer
                .drain(uploaded_count..)
                .collect();
            for entry in leftovers {
                world.requeue_mesh_upload(entry);
            }
            self.profiler.mark_render(&format!(
                "Render.UploadMeshes(x{uploaded_count}, backlog {}, {:.1}ms)",
                world.pending_upload_count(),
                upload_sw.elapsed().as_secs_f64() * 1000.0
            ));

            let grass_eye = ecs.get_player_eye_position();
            let grass_px = grass_eye.value.x.floor() as i32;
            let grass_pz = grass_eye.value.z.floor() as i32;
            let eye = grass_eye.value;
            renderer.rebuild_grass(
                |wx, wy, wz| world.get_block(wx, wy, wz),
                self.total_time as f64,
                grass_px,
                grass_pz,
                eye,
            );
            self.profiler.mark_render("Render.Grass");
        } else {
            self.profiler.mark_render(&format!(
                "Render.NoMeshUpload(pending {})",
                world.pending_mesh_count()
            ));
        }
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.end(&mut frame.encoder);
        }

        // ===================== Небо/атмосфера/туман =====================
        let mut matrices = ecs.get_player_matrices();
        let mut eye_pos = ecs.get_player_eye_position();
        // Вид от третьего лица (F5): камера позади игрока с проверкой
        // столкновений по вокселям, чтобы не проваливаться в блоки.
        if self.third_person && self.ecs.is_some() {
            let inv_view = matrices.view.inverse();
            let forward = inv_view.transform_vector3(Vec3::NEG_Z).normalize();
            let up = inv_view.transform_vector3(Vec3::Y).normalize();
            let right = inv_view.transform_vector3(Vec3::X).normalize();
            let pivot = eye_pos.value;
            // Камера держится на тех же относительных отступаках, что и у
            // игрока scale 1.0, поэтому умножаем их на масштаб игрока.
            let player_scale = ecs.get_local_component::<CPlayerScale>().value.max(0.001);
            let desired = 3.8f32 * player_scale;
            let shoulder = 0.35f32 * player_scale;
            let mut cam = pivot - forward * desired + right * shoulder;
            let to_cam = cam - pivot;
            let dist = to_cam.length();
            if dist > 0.001 {
                let dir = to_cam / dist;
                let mut allowed = dist;
                if let Some(hit) = world.raycast(pivot, dir, dist) {
                    allowed =
                        ((hit.point - pivot).length() - 0.25 * player_scale).max(0.2);
                }
                cam = pivot + dir * allowed.min(dist);
            }
            matrices.view = Mat4::look_at_rh(cam, cam + forward, up);
            eye_pos.value = cam;
        }
        let wx = eye_pos.value.x.floor() as i32;
        let wy = eye_pos.value.y.floor() as i32;
        let wz = eye_pos.value.z.floor() as i32;
        let eye_block = world.get_block(wx, wy, wz);
        let in_fluid = BlockClassifier::is_fluid(eye_block);
        let in_lava = eye_block == BlockId::Lava;

        let day_factor = SkyMath::compute_day_factor(self.sun_dir.y);
        let mut sky_color = SkyMath::compute_sky_color(day_factor);
        let mut sunset_color = SkyMath::compute_sunset_color(day_factor);
        let mut zenith_color = SkyMath::compute_zenith_color(day_factor);
        let mut atmosphere_color = SkyMath::compute_atmosphere_color(day_factor);
        // Aerosol haze scales with the streamed world radius (SimulationDistance
        // + LodDistance) so it gets strong near the far edge instead of at a
        // fixed ~200 m. The shader uses exp(-(4.5*d/D)^2), so 3x radius keeps
        // the haze subtle mid-world and nearly opaque right at the edge.
        let render_chunks =
            (world.effective_simulation_distance() + world.lod_distance()).max(1);
        renderer.set_chunk_render_radius(render_chunks);
        let render_radius_blocks = render_chunks as f32 * Chunk::SIZE as f32;
        let mut atmosphere_distance = render_radius_blocks * 3.0;
        let mut ambient = SkyMath::compute_ambient(day_factor);
        let mut diffuse = SkyMath::compute_diffuse(day_factor);
        if in_fluid {
            if in_lava {
                atmosphere_color = Vec3::new(0.5, 0.12, 0.04);
                atmosphere_distance = 60.0;
            } else {
                atmosphere_color = Vec3::new(0.15, 0.35, 0.6);
                atmosphere_distance = Self::UNDERWATER_ATMOSPHERE_DISTANCE;
            }
        }
        if self.weather != super::WeatherType::Clear {
            let is_storm = matches!(
                self.weather,
                super::WeatherType::Thunder | super::WeatherType::SuperRain
            );
            // Overcast/scud colors depend on time of day: a fixed daytime gray
            // at night made rain brighter than a clear night.
            let overcast = SkyMath::weather_overcast_color(day_factor);
            let overcast_linear = SkyMath::to_linear(overcast);
            // Match C# rain visibility and tint, independent of chunk distance.
            if !in_fluid {
                atmosphere_distance = 200.0;
                atmosphere_color = SkyMath::legacy_atmosphere_color(day_factor);
            }
            let amount = if is_storm { 0.85 } else { 0.7 };
            sky_color = sky_color.lerp(overcast, amount);
            atmosphere_color = atmosphere_color.lerp(overcast_linear, amount);
            sunset_color = sunset_color.lerp(overcast, amount);
            zenith_color = zenith_color.lerp(overcast, amount);
            ambient *= if is_storm { 0.55 } else { 0.7 };
            diffuse *= if is_storm { 0.55 } else { 0.7 };
            atmosphere_distance = if self.weather != super::WeatherType::SuperRain {
                atmosphere_distance * if is_storm { 0.5 } else { 0.6 }
            } else {
                atmosphere_distance * 0.85
            };
            if self.lightning_flash > 0.0 {
                let lightning = Vec3::splat(self.lightning_flash);
                sky_color = sky_color.lerp(lightning, self.lightning_flash);
                atmosphere_color = atmosphere_color.lerp(lightning, self.lightning_flash * 0.8);
                zenith_color = zenith_color.lerp(lightning, self.lightning_flash);
                ambient += self.lightning_flash * 0.6;
                diffuse += self.lightning_flash * 0.6;
            }
        }

        // The C# weather fade starts 20 blocks away even on short render distances.
        let fog_start = 20.0;
        let mut fog_density = 0.0f32;
        let mut fog_color = atmosphere_color;
        match self.weather {
            super::WeatherType::Rain => {
                fog_density = 0.012;
                fog_color =
                    SkyMath::weather_fog_color(Vec3::new(0.55, 0.58, 0.62), day_factor);
            }
            super::WeatherType::Thunder => {
                fog_density = 0.022;
                fog_color =
                    SkyMath::weather_fog_color(Vec3::new(0.38, 0.40, 0.44), day_factor);
            }
            super::WeatherType::SuperRain => {
                fog_density = 0.03;
                fog_color =
                    SkyMath::weather_fog_color(Vec3::new(0.48, 0.50, 0.54), day_factor);
            }
            _ => {}
        }
        if in_fluid {
            fog_density = 0.0;
        }
        renderer.set_clear_color(sky_color.x, sky_color.y, sky_color.z);
        let super_rain_target = if self.weather == super::WeatherType::SuperRain {
            1.0
        } else {
            0.0
        };
        self.super_rain_blur +=
            (super_rain_target - self.super_rain_blur) * (1.0 - (-dt as f32 * 2.0).exp());

        // ===================== Grass trail (следы травы под игроками) =====================
        if self.ecs.is_some() {
            let local_id = self
                .multiplayer
                .as_ref()
                .map(|m| m.local_player_id())
                .unwrap_or(0);
            let local_pos = ecs.get_player_position();
            let local_vel = ecs.get_player_velocity(local_id);
            let local_input = ecs.get_local_component::<CMoveInput>();
            let local_scale = ecs.get_local_component::<CPlayerScale>();
            let local_phys = ecs.get_local_component::<CPhysics>();
            let ls = local_scale.value;
            let local_h = (if local_input.crouch_held {
                collision_crouch_height()
            } else {
                collision_default_height()
            }) * ls;
            let local_w = collision_default_width() * ls;

            let mut trail_entries: Vec<EntityTrailEntry> = Vec::with_capacity(16);
            trail_entries.push(EntityTrailEntry {
                position: local_pos,
                velocity: local_vel,
                hitbox_width: local_w,
                hitbox_height: local_h,
                is_grounded: local_phys.is_grounded,
            });
            if self.is_multiplayer {
                for id in ecs.player_ids() {
                    if id == local_id || ecs.is_player_dead_by_id(id) {
                        continue;
                    }
                    let p_pos = ecs.get_player_position_by_id(id);
                    let p_vel = ecs.get_player_velocity(id);
                    let p_input = ecs.get_player_component::<CMoveInput>(id);
                    let p_scale = ecs.get_player_component::<CPlayerScale>(id);
                    let p_phys = ecs.get_player_component::<CPhysics>(id);
                    let ps = p_scale.value;
                    let p_h = (if p_input.crouch_held {
                        collision_crouch_height()
                    } else {
                        collision_default_height()
                    }) * ps;
                    let p_w = collision_default_width() * ps;
                    trail_entries.push(EntityTrailEntry {
                        position: p_pos,
                        velocity: p_vel,
                        hitbox_width: p_w,
                        hitbox_height: p_h,
                        is_grounded: p_phys.is_grounded,
                    });
                }
            }
            renderer.update_grass_trail(&trail_entries, local_pos, dt as f32);
        }

        // ===================== Точечные света (фонари) =====================
        let render_player_pos = if self.ecs.is_some() {
            ecs.get_player_position()
        } else {
            Vec3::ZERO
        };
        // Lantern lights are static: the (cached) light list is only re-queried
        // when lanterns are placed/broken or the player moved enough to change
        // which of the nearest lights are selected.
        if let Some(bm) = self.block_model_renderer.as_ref() {
            let move_d = eye_pos.value - self.last_light_query_pos;
            if bm.lights_version() != self.last_lights_version
                || move_d.length_squared() > 9.0
            {
                self.last_lights_version = bm.lights_version();
                self.last_light_query_pos = eye_pos.value;
                self.lantern_light_count = bm.get_lantern_lights(
                    eye_pos.value,
                    48.0,
                    &mut self.lantern_light_positions,
                    &mut self.lantern_light_radii,
                    &mut self.lantern_light_colors,
                ) as i32;
                renderer.set_point_lights(
                    &self.lantern_light_positions[..self.lantern_light_count as usize],
                    &self.lantern_light_radii[..self.lantern_light_count as usize],
                    &self.lantern_light_colors[..self.lantern_light_count as usize],
                );
            }
        }

        // ===================== Мир (SceneFbo + blur → surface) =====================
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.begin(&mut frame.encoder, "Gpu.World");
        }
        let is_thunder = matches!(
            self.weather,
            super::WeatherType::Thunder | super::WeatherType::SuperRain
        );
        renderer.render_scene(
            &mut frame,
            matrices.view,
            matrices.projection,
            self.sun_dir,
            atmosphere_color,
            atmosphere_distance,
            self.total_time,
            ambient,
            diffuse,
            sky_color,
            sunset_color,
            zenith_color,
            !is_thunder,
            self.super_rain_blur,
            render_player_pos,
            fog_density,
            fog_color,
            fog_start,
        );
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.end(&mut frame.encoder);
        }
        self.profiler.mark_render("Render.World");

        // ===================== Подготовка данных surface-pass =====================
        let view_proj = matrices.projection * matrices.view;
        // Команды рендера модов: ресурсы (текстуры/шейдеры/меши) + draw-списки
        // кадра, отсортированные по слою и выгруженные в uniform/вершинный буферы.
        self.prepare_mod_graphics(&renderer, view_proj, true);
        let atlas_columns = renderer.atlas_columns();
        let atlas_rows = renderer.atlas_rows();
        let eye_value = eye_pos.value;

        let lantern_count = self.lantern_light_count as usize;
        let mut lantern_pos_flat = Vec::with_capacity(lantern_count * 3);
        let mut lantern_col_flat = Vec::with_capacity(lantern_count * 3);
        let mut lantern_rad_flat = Vec::with_capacity(lantern_count);
        for i in 0..lantern_count {
            let p = self.lantern_light_positions[i];
            let c = self.lantern_light_colors[i];
            lantern_pos_flat.extend_from_slice(&[p.x, p.y, p.z]);
            lantern_col_flat.extend_from_slice(&[c.x, c.y, c.z]);
            lantern_rad_flat.push(self.lantern_light_radii[i]);
        }
        let lantern_positions: &[f32] = &lantern_pos_flat;
        let lantern_radii: &[f32] = &lantern_rad_flat;
        let lantern_colors: &[f32] = &lantern_col_flat;

        // Аватары игроков: заранее догружаем нужные модели (и дефолт).
        if self.is_multiplayer || self.third_person {
            let mut names: Vec<String> = self.player_avatars.values().cloned().collect();
            names.push(self.game_settings.avatar.clone());
            if names.iter().all(|n| n != super::DEFAULT_AVATAR) {
                names.push(super::DEFAULT_AVATAR.to_string());
            }
            if let Some(avatar_renderer) = self.avatar_renderer.as_mut() {
                avatar_renderer.prepare(names.iter().map(|n| n.as_str()));
            }
        }

        // Модели/сущности, чьи рендереры заимствуют pass.
        let mut rain_opt = self.rain_renderer.as_mut();
        let mut dropped_item_opt = self.dropped_item_renderer.as_mut();
        let bm_opt = self.block_model_renderer.as_ref();
        let mut tracer_opt = self.tracer_renderer.as_mut();
        let mut portal_opt = self.portal_renderer.as_mut();
        let mut weapon_opt = self.weapon_renderer.as_mut();
        let avatar_opt = self.avatar_renderer.as_ref();
        let falling_tree = self.falling_tree.as_ref();
        let target = self.targeted_block;
        let targeted_wireframe: &[Vec3] = &self.targeted_wireframe;
        let dropped_items = if self.ecs.is_some() {
            ecs.get_dropped_items(self.total_time)
        } else {
            Vec::new()
        };
        let block_drops: Vec<CDroppedItemRender> = dropped_items
            .iter()
            .filter(|d| d.block != BlockId::Air)
            .cloned()
            .collect();
        let item_drops: Vec<CDroppedItemRender> = dropped_items
            .iter()
            .filter(|d| d.block == BlockId::Air && d.item != ItemId::None)
            .cloned()
            .collect();

        let mut remote_players: Vec<(Vec3, Vec3, Vec3)> = Vec::new();
        let mut avatar_instances: Vec<super::AvatarInstance> = Vec::new();
        if self.is_multiplayer && self.ecs.is_some() {
            let local_id = self
                .multiplayer
                .as_ref()
                .map(|m| m.local_player_id())
                .unwrap_or(0);
            let default_avatar = if self.game_settings.avatar.is_empty() {
                super::DEFAULT_AVATAR.to_string()
            } else {
                self.game_settings.avatar.clone()
            };
            for id in ecs.player_ids() {
                if id == local_id || ecs.is_player_dead_by_id(id) {
                    continue;
                }
                let input = ecs.get_player_component::<CMoveInput>(id);
                let height = if input.crouch_held {
                    collision_crouch_height()
                } else {
                    collision_default_height()
                };
                let width = collision_default_width();
                let player_pos = ecs.get_player_position_by_id(id);
                let avatar_name = self
                    .player_avatars
                    .get(&id)
                    .cloned()
                    .unwrap_or_else(|| default_avatar.clone());
                if avatar_opt
                    .map(|a| a.has_avatar(&avatar_name))
                    .unwrap_or(false)
                {
                    let player_scale = ecs.get_player_component::<CPlayerScale>(id);
                    avatar_instances.push(super::AvatarInstance {
                        position: Vec3::new(player_pos.x, player_pos.y, player_pos.z),
                        yaw_deg: input.yaw,
                        avatar: avatar_name,
                        scale: player_scale.value,
                    });
                    continue;
                }
                let health_frac = (ecs.get_player_health_by_id(id) / 100.0).clamp(0.0, 1.0);
                let mut player_color = SkyMath::player_color(id);
                let k = 0.4 + 0.6 * health_frac;
                player_color *= k;
                remote_players.push((
                    Vec3::new(
                        player_pos.x,
                        player_pos.y + height * 0.5,
                        player_pos.z,
                    ),
                    Vec3::new(width, height, width),
                    player_color,
                ));
            }
        }

        // В виде от третьего лица рисуем и собственного игрока.
        if self.third_person && self.ecs.is_some() {
            let local_id = self
                .multiplayer
                .as_ref()
                .map(|m| m.local_player_id())
                .unwrap_or(0);
            if !ecs.is_player_dead() {
                let local_pos = ecs.get_player_position();
                let local_input = ecs.get_local_component::<CMoveInput>();
                let local_avatar = self
                    .player_avatars
                    .get(&local_id)
                    .cloned()
                    .unwrap_or_else(|| self.game_settings.avatar.clone());
                if avatar_opt
                    .map(|a| a.has_avatar(&local_avatar))
                    .unwrap_or(false)
                {
                    let local_scale = ecs.get_local_component::<CPlayerScale>();
                    avatar_instances.push(super::AvatarInstance {
                        position: Vec3::new(local_pos.x, local_pos.y, local_pos.z),
                        yaw_deg: local_input.yaw,
                        avatar: local_avatar,
                        scale: local_scale.value,
                    });
                }
            }
        }

        let afterimage_intensity = self.sun_exposure.max(self.permanent_burn_intensity);
        let aspect_ratio = self.aspect_ratio;
        let super_rain_blur = self.super_rain_blur;
        let total_time = self.total_time;
        let sun_dir = self.sun_dir;
        let weather = self.weather;
        let rain_density = self.rain_density;
        let rain_color = SkyMath::rain_streak_color(day_factor);
        let rain_speed = self.rain_speed;
        let rain_wind = self.rain_wind;
        let death_vignette = self.is_multiplayer && self.ecs.is_some() && ecs.is_player_dead();

        // Guard'ы ресурсов, попадающих в pass, живут дольше самого pass'а.
        let mut falling_guard = renderer.falling_block_renderer();
        let mut dropped_batch_guard = renderer.dropped_item_batch_renderer();
        let crosshair_guard = renderer.crosshair_renderer();
        let mut highlight_guard = renderer.block_highlight_renderer();
        let mut preview_guard = renderer.block_preview_renderer();
        let player_guard = renderer.player_renderer();
        let afterimage_guard = renderer.afterimage_renderer();

        // Бэкенд модов держится весь surface-pass: его ресурсы — часть
        // lifetimes'а pass'а (вершинные/uniform-буферы, пайплайны, текстуры).
        let mod_backend = renderer.mod_render_mut();

        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.begin(&mut frame.encoder, "Gpu.SceneEntities");
        }

        {
            let mut pass = frame
                .encoder
                .begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("surface pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: &frame.view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Load,
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: &frame.depth_view,
                        depth_ops: Some(wgpu::Operations {
                            load: wgpu::LoadOp::Load,
                            store: wgpu::StoreOp::Store,
                        }),
                        stencil_ops: None,
                    }),
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });

            // Дождь (первым, как в C#).
            if weather != super::WeatherType::Clear && rain_density > 0.001 {
                if let Some(rain) = rain_opt.as_deref_mut() {
                    let streak_scale = if weather == super::WeatherType::SuperRain {
                        2.4
                    } else {
                        1.0
                    };
                    rain.render(
                        &mut pass,
                        matrices.view,
                        matrices.projection,
                        eye_value,
                        atmosphere_distance,
                        dt as f32,
                        rain_speed,
                        rain_density,
                        rain_wind,
                        Some(world.as_ref()),
                        streak_scale,
                        rain_color,
                    );
                }
            }

            // Падающие блоки.
            if let Some(falling) = falling_tree {
                if falling.active_count() > 0 {
                    let blocks = falling.blocks();
                    pass.set_pipeline(renderer.world_surface_opaque_pipeline());
                    pass.set_bind_group(0, renderer.world_shader().bind_group(), &[]);
                    pass.set_bind_group(1, renderer.atlas_bind_group(), &[]);
                    falling_guard.render(
                        renderer.queue(),
                        &mut pass,
                        renderer.world_shader(),
                        atlas_columns,
                        atlas_rows,
                        matrices.view,
                        matrices.projection,
                        sun_dir,
                        atmosphere_color,
                        atmosphere_distance,
                        eye_value,
                        total_time,
                        blocks,
                        ambient,
                        diffuse,
                        super_rain_blur,
                        lantern_count,
                        lantern_positions,
                        lantern_radii,
                        lantern_colors,
                    );
                }
            }

            // Дропнутые блоки (батч).
            if !block_drops.is_empty() {
                pass.set_pipeline(renderer.world_surface_opaque_pipeline());
                pass.set_bind_group(0, renderer.world_shader().bind_group(), &[]);
                dropped_batch_guard.render(
                    renderer.queue(),
                    &mut pass,
                    renderer.world_shader(),
                    renderer.atlas_bind_group(),
                    Some(renderer.crystal_bind_group()),
                    atlas_columns,
                    atlas_rows,
                    matrices.view,
                    matrices.projection,
                    sun_dir,
                    atmosphere_color,
                    atmosphere_distance,
                    eye_value,
                    total_time,
                    &block_drops,
                    ambient,
                    diffuse,
                    super_rain_blur,
                    lantern_count,
                    lantern_positions,
                    lantern_radii,
                    lantern_colors,
                );
            }

            // Дропнутые предметы (модели).
            if !item_drops.is_empty() {
                if let Some(dropped) = dropped_item_opt.as_deref_mut() {
                    dropped.render_items(&mut pass, &item_drops, view_proj);
                }
            }

            // bbmodel-блоки (фонари, кристаллы).
            if self.world.is_some() {
                if let Some(bm) = bm_opt {
                    bm.render(&mut pass, view_proj, eye_value);
                }
            }

            // Подсветка целевого блока.
            if let Some(t) = target {
                if !targeted_wireframe.is_empty() {
                    highlight_guard.render(
                        renderer.queue(),
                        &mut pass,
                        matrices.view,
                        matrices.projection,
                        Vec3::new(t.x as f32, t.y as f32, t.z as f32),
                        targeted_wireframe,
                    );
                }
            }

            // Полупрозрачное превью устанавливаемого мультиблока.
            preview_guard.render(
                renderer.queue(),
                &mut pass,
                matrices.view,
                matrices.projection,
                renderer.atlas_bind_group(),
            );

            // Другие игроки (мультиплеер): bbmodel-аватары.
            if !avatar_instances.is_empty() {
                if let Some(avatar_renderer) = avatar_opt {
                    avatar_renderer.render(&mut pass, view_proj, &avatar_instances);
                }
            }

            // Другие игроки без загружаемой модели — каркасные кубы.
            for (center, size, color) in &remote_players {
                player_guard.render(
                    renderer.queue(),
                    &mut pass,
                    matrices.view,
                    matrices.projection,
                    *center,
                    *size,
                    *color,
                );
            }

            // Прицел.
            crosshair_guard.render(&mut pass);

            // Afterimage (ожог от солнца).
            afterimage_guard.render(
                renderer.queue(),
                &mut pass,
                afterimage_intensity,
                aspect_ratio,
            );

            // Трассеры и порталы.
            if let Some(tracer) = tracer_opt.as_deref_mut() {
                tracer.render(&mut pass, view_proj);
            }
            if let Some(portal) = portal_opt.as_deref_mut() {
                portal.render(&mut pass, view_proj);
            }

            // Мировая геометрия модов (3D, depth-test LessEqual + запись).
            mod_backend.render_world(&mut pass);
        }

        // Оружие рисуется отдельным pass'ом с очисткой depth-буфера (как
        // glClear(DepthBufferBit) перед оружием в C#), чтобы мир не перекрывал
        // модель от первого лица.
        {
            let mut pass = frame
                .encoder
                .begin_render_pass(&wgpu::RenderPassDescriptor {
                    label: Some("weapon pass"),
                    color_attachments: &[Some(wgpu::RenderPassColorAttachment {
                        view: &frame.view,
                        resolve_target: None,
                        ops: wgpu::Operations {
                            load: wgpu::LoadOp::Load,
                            store: wgpu::StoreOp::Store,
                        },
                    })],
                    depth_stencil_attachment: Some(wgpu::RenderPassDepthStencilAttachment {
                        view: &frame.depth_view,
                        depth_ops: Some(wgpu::Operations {
                            // Reversed-Z: дальняя плоскость = 0.0.
                            load: wgpu::LoadOp::Clear(0.0),
                            store: wgpu::StoreOp::Store,
                        }),
                        stencil_ops: None,
                    }),
                    timestamp_writes: None,
                    occlusion_query_set: None,
                });
            if !self.third_person {
                if let Some(weapon) = weapon_opt.as_deref_mut() {
                    weapon.render(&mut pass, matrices.projection);
                }
            }
        }

        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.end(&mut frame.encoder);
        }

        // ===================== HUD =====================
        // Хотбар, чат и полоса добычи рендерятся React в WebView.
        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.begin(&mut frame.encoder, "Gpu.Hud");
        }
        renderer.hud_clear();
        self.profiler.mark_render("Render.Hud");
        if in_fluid && !in_lava {
            renderer.render_water_overlay(Self::WATER_OVERLAY_ALPHA);
        }
        if death_vignette {
            renderer.render_death_vignette(0.55);
        }

        // Инвентарь, меню и FPS-оверлей рендерятся React в WebView.

        renderer.hud_flush(&mut frame);

        // Экранные квады модов поверх HUD, затем их текст — поверх квадов
        // (текст идёт через шрифтовой рендерер HUD, слой не учитывается).
        mod_backend.render_screen(&mut frame.encoder, &frame.view);
        renderer.with_hud_text(|text| {
            mod_backend.render_text(
                renderer.device(),
                renderer.queue(),
                &mut frame.encoder,
                &frame.view,
                text,
            );
        });

        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.end(&mut frame.encoder);
        }
        self.profiler.mark_render("Render.Other");

        if let Some(gpu) = gpu_opt.as_ref() {
            gpu.end_frame(&mut frame.encoder);
        }
        renderer.finish_frame(frame);
        self.profiler.end_render_frame();
        self.render_frame_open = false;
    }
}

/// C#: `CollisionSystem.DefaultWidth/DefaultHeight/CrouchHeight`.
fn collision_default_width() -> f32 {
    0.6
}
fn collision_default_height() -> f32 {
    1.8
}
fn collision_crouch_height() -> f32 {
    1.2
}
