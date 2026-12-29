use std::collections::HashMap;
use std::sync::Arc;

use glam::Vec3;
use wgpu::util::DeviceExt;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::world::{ChunkMeshData, Vertex};
use factoryzation_engine::rendering::frustum::Frustum;

struct ChunkBuffer {
    vertex_buffer: wgpu::Buffer,
    index_buffer: wgpu::Buffer,
    vertex_capacity: usize,
    index_capacity: usize,
    index_count: usize,
    lod_level: i32,
}

/// Р РµРЅРґРµСЂ С‡Р°РЅРєРѕРІС‹С… РјРµС€РµР№ (Р°РЅР°Р»РѕРі `ChunkRenderer` РёР· C#): GPU-Р±СѓС„РµСЂС‹ РЅР°
/// С‡Р°РЅРє, РєСЌС€ РІРёРґРёРјС‹С… С‡Р°РЅРєРѕРІ (РїРµСЂРµСЃС‡С‘С‚ С‚РѕР»СЊРєРѕ РїСЂРё СЃРјРµРЅРµ С„СЂСѓСЃС‚СѓРјР°/С‡Р°РЅРєР°
/// РёРіСЂРѕРєР°/РјРµС€РµР№) Рё СЂР°Р·РґРµР»СЊРЅС‹Рµ РІС‹Р·РѕРІС‹ opaque/transparent.
///
/// Р’ C# РїСЂРёРІСЏР·РєР° С€РµР№РґРµСЂР° Р±С‹Р»Р° РІРЅСѓС‚СЂРё Draw*; РІ wgpu РїР°Р№РїР»Р°Р№РЅ world-С€РµР№РґРµСЂР°
/// СѓСЃС‚Р°РЅР°РІР»РёРІР°РµС‚ РІС‹Р·С‹РІР°СЋС‰РёР№ РІ pass РґРѕ СЌС‚РёС… РјРµС‚РѕРґРѕРІ.
pub struct ChunkRenderer {
    device: Arc<wgpu::Device>,
    queue: Arc<wgpu::Queue>,
    buffers: HashMap<Vector3Int, ChunkBuffer>,
    total_index_count: usize,

    // РљСЌС€ РІРёРґРёРјС‹С… С‡Р°РЅРєРѕРІ: РїРµСЂРµСЃС‡РёС‚С‹РІР°РµС‚СЃСЏ С‚РѕР»СЊРєРѕ РїСЂРё РёР·РјРµРЅРµРЅРёРё РєР°РјРµСЂС‹
    // (РїРѕР·РёС†РёСЏ/РЅР°РїСЂР°РІР»РµРЅРёРµ/FOV) РёР»Рё РїСЂРё Р·Р°РіСЂСѓР·РєРµ/РІС‹РіСЂСѓР·РєРµ РјРµС€РµР№. Р‘РµР· РЅРµРіРѕ
    // DrawAllChunks РґРµР»Р°Р» РґРІР° РїРѕР»РЅС‹С… РїСЂРѕС…РѕРґР° РїРѕ СЃР»РѕРІР°СЂСЋ РёР· ~4000 Р·Р°РїРёСЃРµР№
    // РєР°Р¶РґС‹Р№ РєР°РґСЂ (opaque + transparent), С‡С‚Рѕ Рё РґР°РІР°Р»Рѕ Р»СЊРІРёРЅСѓСЋ РґРѕР»СЋ
    // Render.World (~1.2-1.7 РјСЃ CPU).
    visible: Vec<(Vector3Int, usize)>,
    visible_dirty: bool,
    cached_frustum: Option<Frustum>,
    cached_player_chunk_x: i32,
    cached_player_chunk_y: i32,
    cached_player_chunk_z: i32,
    cached_render_chunk_radius: i32,
    /// Радиус отрисовки в чанках (SimulationDistance + LodDistance). Чанки
    /// за его пределами не попадают в visible, даже если их буфер ещё не
    /// успел выгрузиться (например, после движения игрока).
    render_chunk_radius: i32,
}

impl ChunkRenderer {
    pub const CHUNK_SIZE: i32 = 32;

    pub fn new(device: &Arc<wgpu::Device>, queue: &Arc<wgpu::Queue>) -> Self {
        Self {
            device: Arc::clone(device),
            queue: Arc::clone(queue),
            buffers: HashMap::new(),
            total_index_count: 0,
            visible: Vec::with_capacity(4096),
            visible_dirty: true,
            cached_frustum: None,
            cached_player_chunk_x: i32::MIN,
            cached_player_chunk_y: i32::MIN,
            cached_player_chunk_z: i32::MIN,
            cached_render_chunk_radius: i32::MIN,
            render_chunk_radius: i32::MAX,
        }
    }

    pub fn set_render_chunk_radius(&mut self, radius: i32) {
        let radius = radius.max(0);
        if self.render_chunk_radius != radius {
            self.render_chunk_radius = radius;
            self.visible_dirty = true;
        }
    }

    pub fn total_index_count(&self) -> usize {
        self.total_index_count
    }

    pub fn stats(&self) -> (usize, usize, usize) {
        (self.visible.len(), self.buffers.len(), self.total_index_count)
    }

    pub fn upload_chunk_mesh(&mut self, coord: Vector3Int, mesh: &ChunkMeshData) {
        if !mesh.is_valid() {
            self.destroy_chunk_buffer(coord);
            return;
        }

        if let Some(existing) = self.buffers.get_mut(&coord) {
            self.total_index_count -= existing.index_count;

            let vbo_fit = mesh.vertex_count as usize <= existing.vertex_capacity;
            let ibo_fit = mesh.index_count as usize <= existing.index_capacity;

            if vbo_fit {
                self.queue
                    .write_buffer(&existing.vertex_buffer, 0, bytemuck::cast_slice(&mesh.vertices));
            } else {
                existing.vertex_buffer =
                    create_vertex_buffer(&self.device, "chunk vertex buffer", &mesh.vertices);
                existing.vertex_capacity = mesh.vertex_count as usize;
            }

            if ibo_fit {
                self.queue
                    .write_buffer(&existing.index_buffer, 0, bytemuck::cast_slice(&mesh.indices));
            } else {
                existing.index_buffer =
                    create_index_buffer(&self.device, "chunk index buffer", &mesh.indices);
                existing.index_capacity = mesh.index_count as usize;
            }

            existing.index_count = mesh.index_count as usize;
            existing.lod_level = mesh.lod_level;
            self.total_index_count += mesh.index_count as usize;
            self.visible_dirty = true;
        } else {
            let vertex_buffer = create_vertex_buffer(&self.device, "chunk vertex buffer", &mesh.vertices);
            let index_buffer = create_index_buffer(&self.device, "chunk index buffer", &mesh.indices);

            self.total_index_count += mesh.index_count as usize;
            self.buffers.insert(
                coord,
                ChunkBuffer {
                    vertex_buffer,
                    index_buffer,
                    vertex_capacity: mesh.vertex_count as usize,
                    index_capacity: mesh.index_count as usize,
                    index_count: mesh.index_count as usize,
                    lod_level: mesh.lod_level,
                },
            );
            self.visible_dirty = true;
        }
    }

    pub fn destroy_chunk_buffer(&mut self, coord: Vector3Int) {
        if let Some(buf) = self.buffers.remove(&coord) {
            self.total_index_count -= buf.index_count;
            self.visible_dirty = true;
        }
    }

    // Р Р°Р·РґРµР»СЊРЅС‹Рµ РїСЂРѕС…РѕРґС‹ opaque/transparent СЃ РєСЌС€РµРј РІРёРґРёРјС‹С… С‡Р°РЅРєРѕРІ.
    // РџРµСЂРµСЃС‡С‘С‚ С‚РѕР»СЊРєРѕ РїСЂРё СЃРјРµРЅРµ С„СЂСѓСЃС‚СѓРјР°, РїРµСЂРµС…РѕРґРµ РёРіСЂРѕРєР° РІ РґСЂСѓРіРѕР№ С‡Р°РЅРє РёР»Рё
    // РёР·РјРµРЅРµРЅРёРё РјРµС€РµР№ (upload/destroy). Р’ СЃРѕСЃС‚РѕСЏРЅРёРё РєР°РґСЂС‹ СЂРёСЃРѕРІР°РЅРёСЏ РјРёСЂР°
    // СЃРІРѕРґРёС‚СЃСЏ Рє РїРµСЂРµР±РѕСЂСѓ РєРѕСЂРѕС‚РєРѕРіРѕ СЃРїРёСЃРєР° Р±СѓС„РµСЂРѕРІ.
    pub fn draw_opaque<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        frustum: &Frustum,
        player_pos: Vec3,
    ) {
        self.ensure_visible_set(frustum, player_pos);
        let this: &'a Self = &*self;
        this.draw_visible(pass);
    }

    pub fn prepare_visible(&mut self, frustum: &Frustum, player_pos: Vec3) {
        self.ensure_visible_set(frustum, player_pos);
    }

    pub fn draw_visible<'a>(&'a self, pass: &mut wgpu::RenderPass<'a>) {
        for &(coord, index_count) in &self.visible {
            let Some(buf) = self.buffers.get(&coord) else {
                continue;
            };
            pass.set_vertex_buffer(0, buf.vertex_buffer.slice(..));
            pass.set_index_buffer(buf.index_buffer.slice(..), wgpu::IndexFormat::Uint32);
            pass.draw_indexed(0..index_count as u32, 0, 0..1);
        }
    }

    pub fn draw_transparent<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        frustum: &Frustum,
        player_pos: Vec3,
    ) {
        self.ensure_visible_set(frustum, player_pos);
        let this: &'a Self = &*self;
        this.draw_visible(pass);
    }

    pub fn draw_all_chunks<'a>(
        &'a mut self,
        pass: &mut wgpu::RenderPass<'a>,
        frustum: &Frustum,
        player_pos: Vec3,
    ) {
        self.ensure_visible_set(frustum, player_pos);
        let this: &'a Self = &*self;
        this.draw_visible(pass);
    }

    fn ensure_visible_set(&mut self, frustum: &Frustum, player_pos: Vec3) {
        let chunk_size = Self::CHUNK_SIZE as f32;
        let player_chunk_x = (player_pos.x / chunk_size).floor() as i32;
        let player_chunk_y = (player_pos.y / chunk_size).floor() as i32;
        let player_chunk_z = (player_pos.z / chunk_size).floor() as i32;

        let frustum_same = self
            .cached_frustum
            .as_ref()
            .map(|f| f == frustum)
            .unwrap_or(false);
        if !self.visible_dirty
            && frustum_same
            && self.cached_player_chunk_x == player_chunk_x
            && self.cached_player_chunk_y == player_chunk_y
            && self.cached_player_chunk_z == player_chunk_z
            && self.cached_render_chunk_radius == self.render_chunk_radius
        {
            return;
        }

        self.cached_frustum = Some(frustum.clone());
        self.cached_player_chunk_x = player_chunk_x;
        self.cached_player_chunk_y = player_chunk_y;
        self.cached_player_chunk_z = player_chunk_z;
        self.cached_render_chunk_radius = self.render_chunk_radius;
        self.visible_dirty = false;

        self.visible.clear();

        let player_y = player_pos.y;
        let radius_sq = if self.render_chunk_radius < i32::MAX {
            self.render_chunk_radius as i64 * self.render_chunk_radius as i64
        } else {
            i64::MAX
        };
        for (&coord, buf) in &self.buffers {
            if buf.index_count == 0 {
                continue;
            }

            // Отсекаем чанки за пределами активного диска отрисовки
            // (например, оставшиеся буферы после рывка игрока).
            if self.render_chunk_radius < i32::MAX {
                let dx = (coord.x - player_chunk_x) as i64;
                let dz = (coord.z - player_chunk_z) as i64;
                if dx * dx + dz * dz > radius_sq {
                    continue;
                }
            }

            // LOD>0 РІ С‡Р°РЅРєРµ РёРіСЂРѕРєР° СЃРЅРёР·Сѓ РЅРµ СЂРёСЃСѓРµРј (Р°РЅС‚Рё-С„Р»РёРєРµСЂ).
            if buf.lod_level > 0
                && coord.x == player_chunk_x
                && coord.z == player_chunk_z
                && coord.y as f32 * chunk_size < player_y
            {
                continue;
            }

            let min = Vec3::new(
                coord.x as f32 * chunk_size,
                coord.y as f32 * chunk_size,
                coord.z as f32 * chunk_size,
            );
            let max = min + Vec3::splat(chunk_size);
            if !frustum.intersects_aabb(min, max) {
                continue;
            }

            self.visible.push((coord, buf.index_count));
        }
    }

    /// РЎРЅРёРјРѕРє РІСЃРµС… С‡Р°РЅРєРѕРІС‹С… РєРѕРѕСЂРґРёРЅР°С‚ вЂ” РґР»СЏ Р±РµР·РѕРїР°СЃРЅРѕРіРѕ РјР°СЃСЃРѕРІРѕРіРѕ СѓРґР°Р»РµРЅРёСЏ
    /// РїСЂРё СЃРјРµРЅРµ РєР»РёРµРЅС‚СЃРєРѕРіРѕ РїСЂРѕСЃС‚СЂР°РЅСЃС‚РІР° (РјСѓР»СЊС‚РёРїР»РµРµСЂ, СЂРѕС‚Р°С†РёСЏ offset'Р°).
    /// РС‚РµСЂР°С†РёСЏ РїРѕ live-СЃР»РѕРІР°СЂСЋ РїСЂРё СѓРґР°Р»РµРЅРёРё РЅРµР±РµР·РѕРїР°СЃРЅР°.
    pub fn get_all_coords(&self) -> Vec<Vector3Int> {
        self.buffers.keys().copied().collect()
    }

    pub fn dispose(&mut self) {
        self.buffers.clear();
        self.total_index_count = 0;
        self.visible.clear();
        self.visible_dirty = true;
    }
}

fn create_vertex_buffer(device: &wgpu::Device, label: &str, vertices: &[Vertex]) -> wgpu::Buffer {
    device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
        label: Some(label),
        contents: bytemuck::cast_slice(vertices),
        // COPY_DST вЂ” РїРµСЂРµР·Р°РїРёСЃСЊ РїСЂРё РѕР±РЅРѕРІР»РµРЅРёРё РјРµС€Р° С‚РѕРіРѕ Р¶Рµ СЂР°Р·РјРµСЂР°.
        usage: wgpu::BufferUsages::VERTEX | wgpu::BufferUsages::COPY_DST,
    })
}

fn create_index_buffer(device: &wgpu::Device, label: &str, indices: &[u32]) -> wgpu::Buffer {
    device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
        label: Some(label),
        contents: bytemuck::cast_slice(indices),
        usage: wgpu::BufferUsages::INDEX | wgpu::BufferUsages::COPY_DST,
    })
}
