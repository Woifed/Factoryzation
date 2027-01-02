#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Р СџР ВµРЎР‚Р ВµР Р…Р С•РЎРѓ `Engine/Game.cs` (Р С•РЎРѓР Р…Р С•Р Р†Р Р…Р С•Р в„– partial: Р С—Р С•Р В»РЎРЏ, Р С•Р С”Р Р…Р С•, Р С‘Р С–РЎР‚Р С•Р Р†Р С•Р в„– РЎвЂ Р С‘Р С”Р В»).
// winit-РЎвЂ Р С‘Р С”Р В» Р Р…Р В°Р С—Р С‘РЎРѓР В°Р Р… Р Р† РЎРѓРЎвЂљР С‘Р В»Р Вµ winit 0.29 (`EventLoop::run` РЎРѓ closure) РІР‚вЂќ
// Р С—РЎР‚Р С‘ Р Р…Р ВµР С•Р В±РЎвЂ¦Р С•Р Т‘Р С‘Р СР С•РЎРѓРЎвЂљР С‘ Р СР С‘Р С–РЎР‚Р В°РЎвЂ Р С‘Р С‘ Р Р…Р В° ApplicationHandler Р В±РЎС“Р Т‘Р ВµРЎвЂљ Р Р…Р В° РЎРЊРЎвЂљР В°Р С—Р Вµ Р С•РЎв‚¬Р С‘Р В±Р С•Р С”.

use std::collections::{HashMap, HashSet, VecDeque};
use std::rc::Rc;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use glam::{Vec2, Vec3};

use factoryzation_common::items::{CreativeStorage, Inventory, ItemId, ItemRegistry, Storage};
use factoryzation_common::networking::{
    ChatPacket, DamagePacket, PendingBlockChangeTracker, PlayerCommand, ServerPlayerState,
    ServerStatePacket,
};
use factoryzation_common::world::{
    BlockClassifier, BlockId, BlockRegistry, ChunkMeshData, Vector3Int,
};
use factoryzation_engine::audio::AudioManager;
use factoryzation_engine::diagnostics::{GpuProfiler, Profiler};
use factoryzation_engine::modding::{
    ModLoader, ModRegistry, SharedModGraphics, SharedModGui,
};
use factoryzation_game::GameMod;
use factoryzation_game::content::{
    Chat, GameMode, GameSettings, GameState, SaveHeader, SprayPatternSet, WorldSaveManager,
    WorldGeneratorSettings,
};
use factoryzation_game::ecs::{
    CameraSyncSystem, CMoveInput, InputSnapshot, PlayerInputSystem, WorldFacade,
};
use factoryzation_game::world::{ClientChunkDiskCache, FallingTreeManager, VoxelWorld};
use factoryzation_server::hosting::{
    BlockBroadcastSuppressor, ChunkBroadcastTracker, HostBlockChangeService, HostBreakValidator,
    HostGameModeAuthority, HostShotResolver, NewPlayerQueue,
};
use factoryzation_server::networking::{MultiplayerPeer, ServerStateDeltaHistory};

use crate::engine::{
    AvatarRenderer, BlockHighlightRenderer, BlockModelRenderer, BulletHoles,
    DroppedItemRenderer, GlRenderer, MenuUI, PortalRenderer, RainRenderer, SkyMath,
    TracerRenderer, WeaponRenderer, WeatherManager,
    ui_actions, ui_bridge::{AtlasPngShared, UiBridge}, ui_state::{UiMachine, UiMode},
};

use winit::application::ApplicationHandler;
use winit::dpi::LogicalSize;
use winit::event::{DeviceEvent, DeviceId, ElementState, MouseButton, MouseScrollDelta, WindowEvent};
use winit::event_loop::{ActiveEventLoop, ControlFlow, DeviceEvents, EventLoop};
use winit::keyboard::{KeyCode, PhysicalKey};
use winit::window::{Fullscreen, Window, WindowId};

/// Р вЂєР С•Р С”Р В°Р В»РЎРЉР Р…РЎвЂ№Р в„– xorshift Р вЂњР СџР РЋР В§ (System.Random Р С‘Р В· C#).
pub(crate) struct Rng(u64);

impl Rng {
    pub(crate) fn new() -> Self {
        Self(
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos() as u64)
                .unwrap_or(0x9E37_79B9_7F4A_7C15)
                | 1,
        )
    }

    pub(crate) fn next_f32(&mut self) -> f32 {
        let mut x = self.0;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.0 = x;
        ((x.wrapping_mul(0x2545F4914F6CDD1D)) >> 40) as u32 as f32 / u32::MAX as f32
    }
}

impl factoryzation_game::content::spray_pattern::RngF32 for Rng {
    fn next_f32(&mut self) -> f32 {
        Rng::next_f32(self)
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum WeatherType {
    Clear,
    Rain,
    Thunder,
    SuperRain,
}

pub struct Game {
    pub(crate) window: Option<Arc<Window>>,
    pub(crate) quit_requested: bool,

    pub(crate) renderer: Option<Arc<GlRenderer>>,
    pub(crate) menu: Option<MenuUI>,

    // --- WebView/React UI ---
    pub(crate) ui_bridge: Option<UiBridge>,
    pub(crate) ui_meta: Option<serde_json::Value>,
    pub(crate) atlas_png_shared: AtlasPngShared,
    pub(crate) preview_cache: Option<(String, String)>,
    pub(crate) last_ui_snapshot: Option<String>,
    pub(crate) ui_ready: bool,
    pub(crate) ui_meta_sent: bool,
    pub(crate) ui_dirty: bool,
    pub(crate) ui_tick: u32,
    pub(crate) last_ui_state: Option<(UiMode, i32)>,
    /// Время последней обработки Escape (для дедупликации событий winit и WebView).
    pub(crate) last_escape_action_time: f32,

    pub(crate) profiler: Arc<Profiler>,
    pub(crate) gpu_profiler: Option<Arc<GpuProfiler>>,
    /// Реестр модов движка: встроенный игровой мод + дисковые из `mods/`.
    /// Владеет общим ECS-планировщиком и шиной событий, которыми
    /// пользуется `WorldFacade`.
    pub(crate) mods: ModRegistry,
    /// Очередь команд рендера модов. Создаётся **до** бутстрапа модов, чтобы
    /// моды получили сервис уже в `load`/`init` (GPU-ресурсы заводит клиент).
    pub(crate) mod_graphics: SharedModGraphics,
    /// Реестр GUI-панелей модов (тот же жизненный цикл, что и `mods`).
    pub(crate) mod_gui: SharedModGui,
    pub(crate) render_frame_open: bool,

    pub(crate) world: Option<Arc<VoxelWorld>>,
    pub(crate) applying_remote_block_change: bool,
    // Р С›РЎвЂљР С—РЎР‚Р В°Р Р†Р В»Р ВµР Р…Р Р…РЎвЂ№Р Вµ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР С•Р С BlockChange-Р С—РЎР‚Р ВµР Т‘Р В»Р С•Р В¶Р ВµР Р…Р С‘РЎРЏ РЎРѓ TTL (РЎРѓР С. РЎвЂљР С‘Р С—).
    pub(crate) pending_blocks: PendingBlockChangeTracker,
    // Р ТђР С•РЎРѓРЎвЂљ: Р С—Р С•Р Т‘Р В°Р Р†Р В»Р ВµР Р…Р С‘Р Вµ Р С—Р С•Р Р†РЎвЂљР С•РЎР‚Р Р…Р С•Р в„– РЎР‚Р ВµРЎвЂљРЎР‚Р В°Р Р…РЎРѓР В»РЎРЏРЎвЂ Р С‘Р С‘ РЎС“Р В¶Р Вµ РЎР‚Р В°Р В·Р С•РЎРѓР В»Р В°Р Р…Р Р…РЎвЂ№РЎвЂ¦ Р С‘Р В·Р СР ВµР Р…Р ВµР Р…Р С‘Р в„–.
    pub(crate) broadcast_suppressor: BlockBroadcastSuppressor,
    // Р ТђР С•РЎРѓРЎвЂљ: Р Т‘Р ВµР Т‘РЎС“Р С—Р В»Р С‘Р С”Р В°РЎвЂ Р С‘РЎРЏ РЎР‚Р В°РЎРѓРЎРѓРЎвЂ№Р В»Р С”Р С‘ РЎвЂЎР В°Р Р…Р С”Р С•Р Р† per-player.
    pub(crate) chunk_broadcast: ChunkBroadcastTracker,
    // Р ТђР С•РЎРѓРЎвЂљ: Р С•РЎвЂЎР ВµРЎР‚Р ВµР Т‘РЎРЉ Р Р…Р С•Р Р†РЎвЂ№РЎвЂ¦ Р С—Р С•Р Т‘Р С”Р В»РЎР‹РЎвЂЎР ВµР Р…Р С‘Р в„– Р Т‘Р В»РЎРЏ ServerConfig (РЎРѓР ВµРЎвЂљР ВµР Р†Р С•Р в„– Р С—Р С•РЎвЂљР С•Р С” РІвЂ вЂ™ Р С–Р В»Р В°Р Р†Р Р…РЎвЂ№Р в„–).
    pub(crate) new_players: NewPlayerQueue,

    pub(crate) ecs: Option<WorldFacade>,

    pub(crate) yaw: f32,
    pub(crate) pitch: f32,
    /// Вид от третьего лица (переключается F5).
    pub(crate) third_person: bool,

    pub(crate) last_mouse_pos: Vec2,
    pub(crate) last_space_state: bool,
    pub(crate) mouse_captured: bool,
    pub(crate) initialized: bool,

    pub(crate) targeted_block: Option<Vector3Int>,
    pub(crate) targeted_block_id: BlockId,
    pub(crate) targeted_block_variant: u16,
    pub(crate) targeted_wireframe: Vec<Vec3>,
    pub(crate) block_preview_key: Option<(Vector3Int, BlockId, u16)>,

    pub(crate) last_left_button: bool,
    pub(crate) last_right_button: bool,

    pub(crate) fire_cooldown: f32,

    pub(crate) weapon_renderer: Option<WeaponRenderer>,
    pub(crate) avatar_renderer: Option<AvatarRenderer>,
    pub(crate) tracer_renderer: Option<TracerRenderer>,

    pub(crate) mag_ammo: HashMap<ItemId, i32>,
    pub(crate) is_reloading: bool,
    pub(crate) reload_timer: f32,
    pub(crate) reload_weapon_id: ItemId,

    pub(crate) recoil_pitch: f32,
    pub(crate) recoil_yaw: f32,
    pub(crate) recoil_shots: i32,
    pub(crate) recoil_hold: f32,
    pub(crate) time_since_last_shot: f32,

    pub(crate) spray_patterns: Option<SprayPatternSet>,
    pub(crate) spray_rng: Rng,

    pub(crate) mining_target: Option<Vector3Int>,
    pub(crate) mining_progress: f32,

    // Р вЂ“РЎвЂРЎРѓРЎвЂљР С”Р С‘Р в„– Р С—Р С•РЎвЂљР С•Р В»Р С•Р С” Р В·Р В°РЎвЂ°Р С‘РЎвЂ°Р В°Р ВµРЎвЂљ Р С•РЎвЂљ Р В°Р Р…Р С•Р СР В°Р В»РЎРЉР Р…РЎвЂ№РЎвЂ¦ Р С•РЎвЂЎР ВµРЎР‚Р ВµР Т‘Р ВµР в„–, Р Р…Р С• РЎР‚Р ВµР В°Р В»РЎРЉР Р…РЎвЂ№Р в„– Р В»Р С‘Р СР С‘РЎвЂљ
    // РЎР‚Р ВµР С–РЎС“Р В»Р С‘РЎР‚РЎС“Р ВµРЎвЂљРЎРѓРЎРЏ Р Р†РЎР‚Р ВµР СР ВµР Р…Р ВµР С (Р СРЎРѓ) Р Р† Game.Render.cs.
    pub(crate) mesh_update_buffer: Vec<(Vector3Int, ChunkMeshData)>,

    pub(crate) show_fps: bool,
    pub(crate) wireframe_mode: bool,
    pub(crate) frame_count: i32,
    pub(crate) fps_timer: f64,
    pub(crate) current_fps: i32,
    pub(crate) total_time: f32,

    pub(crate) last_speed_pos: Vec3,
    pub(crate) player_speed: f32,
    pub(crate) speed_buffer: [f32; 30],
    pub(crate) speed_buffer_index: usize,
    pub(crate) speed_buffer_filled: bool,
    pub(crate) player_speed_multiplier: f32,

    pub(crate) inventory: Option<Inventory>,
    pub(crate) open_storage: Option<Storage>,
    pub(crate) selected_slot: i32,
    pub(crate) inventory_open: bool,
    pub(crate) open_scroll_offset: i32,
    pub(crate) last_inventory_click_time: f32,
    pub(crate) last_click_started_empty_handed: bool,
    pub(crate) is_dragging: bool,
    pub(crate) drag_storage: Option<Storage>,
    pub(crate) drag_slots: Vec<i32>,
    /// Слот под курсором в React (для клавиши Q).
    pub(crate) hover_slot: Option<(crate::engine::game_inventory::StorageTarget, i32)>,

    pub(crate) game_mode: GameMode,
    pub(crate) chat: Chat,
    pub(crate) chat_suppress_next_char: bool,
    pub(crate) chat_suggestion_index: i32,
    pub(crate) chat_history: Vec<String>,
    pub(crate) chat_history_index: i32,
    pub(crate) chat_history_draft: String,
    pub(crate) chat_player_typing: bool,

    pub(crate) is_fullscreen: bool,
    pub(crate) was_minimized: bool,
    pub(crate) minimized_prev_updates_per_second: f64,
    pub(crate) minimized_prev_frames_per_second: f64,
    pub(crate) minimized_prev_vsync: bool,
    pub(crate) minimized_prev_loaded: bool,
    /// Р С’Р С”РЎвЂљР С‘Р Р†Р Р…Р С•Р Вµ Р В»Р С‘ РЎРѓР ВµР в„–РЎвЂЎР В°РЎРѓ РЎвЂљРЎР‚Р С•РЎвЂљРЎвЂљР В»Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р С‘Р Вµ Р Р…Р В° РЎРѓР Р†РЎвЂРЎР‚Р Р…РЎС“РЎвЂљР С•Р С Р С•Р С”Р Р…Р Вµ (Р В°Р Р…Р В°Р В»Р С•Р С–
    /// `UpdatesPerSecond = 1` РЎС“ winit-Р С•Р С”Р Р…Р В°).
    pub(crate) minimized_active: bool,

    pub(crate) sim_accumulator: f32,
    /// Р СџР С•РЎРѓР В»Р ВµР Т‘Р Р…Р С‘Р в„– dt Р С”Р В°Р Т‘РЎР‚Р В° (Р Т‘Р В»РЎРЏ OnRender: superRainBlur Р С‘ РЎвЂљ.Р С—.).
    pub(crate) last_frame_dt: f64,

    /// Авторитетная машина состояний UI/ввода.
    pub(crate) ui_state: UiMachine,
    /// Зеркало для совместимости с кодом, читающим `GameState`/инвентарь.
    /// Обновляется только через `sync_ui_mode` / `apply_ui_transition`.
    pub(crate) game_state: GameState,
    pub(crate) game_settings: GameSettings,

    pub(crate) multiplayer: Option<MultiplayerPeer>,
    pub(crate) is_multiplayer: bool,
    pub(crate) is_host: bool,
    pub(crate) known_players: HashSet<i32>,
    /// Выбранные аватары игроков (id → имя файла в `Avatars/`), синхронизируются
    /// пакетами `PlayerAvatarPacket`.
    pub(crate) player_avatars: HashMap<i32, String>,
    // Р РЋР ВµРЎР‚Р Р†Р ВµРЎР‚: РЎР‚Р ВµР ВµРЎРѓРЎвЂљРЎР‚ РЎР‚Р ВµР В¶Р С‘Р СР С•Р Р† Р С‘Р С–РЎР‚Р С•Р С”Р С•Р Р† РІР‚вЂќ Р С’Р вЂ™Р СћР С›Р В Р ВР СћР вЂўР Сћ.
    pub(crate) player_game_modes: HashMap<i32, GameMode>,
    pub(crate) server_default_game_mode: GameMode,
    pub(crate) shot_resolver: Option<HostShotResolver>,
    pub(crate) game_mode_authority: Option<HostGameModeAuthority>,
    pub(crate) host_block_changes: Option<HostBlockChangeService>,
    pub(crate) host_breaks: Option<HostBreakValidator>,

    pub(crate) incoming_damage_local: Arc<Mutex<VecDeque<DamagePacket>>>,
    pub(crate) pending_remote_jumps: HashSet<i32>,
    pub(crate) state_sync_timer: f32,
    pub(crate) server_target_states: HashMap<i32, ServerPlayerState>,
    pub(crate) last_sent_server_state: ServerStateDeltaHistory,
    pub(crate) last_coord_offset_version: i32,
    pub(crate) pending_local_jump: bool,

    pub(crate) client_waiting_for_world: bool,
    /// Р С™Р В»Р С‘Р ВµР Р…РЎвЂљРЎРѓР С”Р С‘Р в„– offset Р Р† РЎвЂЎР В°Р Р…Р С”Р В°РЎвЂ¦ (РЎРѓР С. AGENTS.md) РІР‚вЂќ Р Р†РЎвЂ№РЎвЂЎР С‘РЎРѓР В»РЎРЏР ВµРЎвЂљРЎРѓРЎРЏ Р С—Р С•РЎРѓР В»Р Вµ
    /// Р С—РЎР‚Р С‘РЎвЂ¦Р С•Р Т‘Р В° Respawn; Р Т‘Р С• РЎвЂљР ВµРЎвЂ¦ Р С—Р С•РЎР‚ Р Р…РЎС“Р В»Р ВµР Р†Р С•Р в„–.
    pub(crate) world_cache_session_id: String,
    /// Р ТђРЎРЊРЎв‚¬-Р С–Р ВµР в„–РЎвЂљ РЎвЂЎР В°Р Р…Р С”Р С•Р Р† (Р Т‘Р ВµР Т‘РЎС“Р С— РЎР‚Р В°РЎРѓРЎРѓРЎвЂ№Р В»Р С”Р С‘/Р С—РЎР‚Р С‘РЎвЂР СР В°) РІР‚вЂќ Р В¶Р С‘Р Р†РЎвЂРЎвЂљ Р Р† Р С•Р В±РЎвЂћРЎС“РЎРѓРЎвЂ Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р С•Р С
    /// Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ, РЎРѓР В±РЎР‚Р В°РЎРѓРЎвЂ№Р Р†Р В°Р ВµРЎвЂљРЎРѓРЎРЏ Р С—РЎР‚Р С‘ РЎР‚Р С•РЎвЂљР В°РЎвЂ Р С‘Р С‘ offset'Р В°. Р С™Р В»РЎР‹РЎвЂЎ РІР‚вЂќ Р С”Р С•Р С•РЎР‚Р Т‘Р С‘Р Р…Р В°РЎвЂљР В°
    /// РЎвЂЎР В°Р Р…Р С”Р В°, Р В·Р Р…Р В°РЎвЂЎР ВµР Р…Р С‘Р Вµ РІР‚вЂќ last-Р С—РЎР‚Р С‘Р Р…РЎРЏРЎвЂљРЎвЂ№Р в„– FNV-РЎвЂ¦РЎРЊРЎв‚¬ Р Р†Р С•Р С”РЎРѓР ВµР В»РЎРЉР Р…РЎвЂ№РЎвЂ¦ Р Т‘Р В°Р Р…Р Р…РЎвЂ№РЎвЂ¦.
    pub(crate) client_chunk_hash_gate: HashMap<Vector3Int, i32>,
    /// Р СћР В°Р в„–Р СР ВµРЎР‚ Р С—Р ВµРЎР‚Р С‘Р С•Р Т‘Р С‘РЎвЂЎР ВµРЎРѓР С”Р С•Р в„– РЎР‚Р В°РЎРѓРЎРѓРЎвЂ№Р В»Р С”Р С‘ РЎвЂЎР В°Р Р…Р С”Р С•Р Р† (Game.Chunks.cs).
    pub(crate) chunk_broadcast_timer: f32,

    pub(crate) dropped_item_renderer: Option<DroppedItemRenderer>,
    pub(crate) block_model_renderer: Option<Arc<BlockModelRenderer>>,
    pub(crate) portal_renderer: Option<PortalRenderer>,
    pub(crate) falling_tree: Option<FallingTreeManager>,
    pub(crate) rain_renderer: Option<RainRenderer>,
    pub(crate) block_highlight_renderer: Option<BlockHighlightRenderer>,

    pub(crate) current_world_name: String,
    pub(crate) weather: WeatherType,
    pub(crate) rain_speed: f32,
    pub(crate) rain_density: f32,
    pub(crate) rain_wind: Vec2,
    pub(crate) super_rain_blur: f32,
    pub(crate) lightning_flash: f32,
    pub(crate) lantern_light_positions: Vec<Vec3>,
    pub(crate) lantern_light_radii: Vec<f32>,
    pub(crate) lantern_light_colors: Vec<Vec3>,
    pub(crate) lantern_light_count: i32,
    pub(crate) last_lights_version: i32,
    pub(crate) last_light_query_pos: Vec3,
    pub(crate) pending_bm_blocks: Arc<Mutex<Vec<(i32, i32, i32, BlockId)>>>,
    pub(crate) pending_chunk_unloads: Arc<Mutex<Vec<Vector3Int>>>,
    pub(crate) lightning_timer: f32,
    pub(crate) prev_weather: WeatherType,

    pub(crate) audio: Option<AudioManager>,

    pub(crate) aspect_ratio: f32,
    pub(crate) sun_exposure: f32,
    pub(crate) total_sun_gaze_time: f32,
    pub(crate) permanent_burn_intensity: f32,
    pub(crate) sun_dir: Vec3,
    pub(crate) day_time: f32,
    pub(crate) day_time_multiplier: f32,

    // --- Р вЂ™Р Р†Р С•Р Т‘ (Р С•Р С—РЎР‚Р В°РЎв‚¬Р С‘Р Р†Р В°Р ВµРЎвЂљРЎРѓРЎРЏ Р Р† OnUpdate Р С‘Р В· РЎРѓР С•РЎРѓРЎвЂљР С•РЎРЏР Р…Р С‘РЎРЏ, Р В·Р В°Р С—Р С•Р В»Р Р…РЎРЏР ВµР СР С•Р С–Р С•
    // Р С•Р В±РЎР‚Р В°Р В±Р С•РЎвЂљРЎвЂЎР С‘Р С”Р В°Р СР С‘ Game.Input.cs) ---
    pub(crate) keys_down: HashSet<KeyCode>,
    pub(crate) mouse_buttons_down: HashSet<MouseButton>,
    pub(crate) mouse_scroll: f32,
    pub(crate) chat_suppress_events: bool,

    // Р СџР С•Р В»РЎРЏ, Р С•Р В±РЎР‰РЎРЏР Р†Р В»Р ВµР Р…Р Р…РЎвЂ№Р Вµ Р Р† Р Т‘РЎР‚РЎС“Р С–Р С‘РЎвЂ¦ partial-РЎвЂћР В°Р в„–Р В»Р В°РЎвЂ¦ C# (Game.Input/Render/...).
    pub(crate) picked_net_ids: Vec<i32>,

    // Р СџРЎР‚Р ВµР Т‘РЎРѓР С”Р В°Р В·Р В°Р Р…Р Р…РЎвЂ№Р Вµ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР С•Р С Р Т‘РЎР‚Р С•Р С—РЎвЂ№ Р Т‘Р С• РЎРЊРЎвЂ¦Р В° РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В° (Game.CombatMining.cs).
    pub(crate) pending_own_drops: Vec<super::game_combat_mining::PendingOwnDrop>,
    // Р В Р ВµР ВµРЎРѓРЎвЂљРЎР‚ РЎРѓР ВµРЎвЂљР ВµР Р†РЎвЂ№РЎвЂ¦ Р С—РЎР‚Р ВµР Т‘Р СР ВµРЎвЂљР С•Р Р†: netId РІвЂ вЂ™ РЎРѓРЎС“РЎвЂ°Р Р…Р С•РЎРѓРЎвЂљРЎРЉ (Game.InventoryNet.cs).
    pub(crate) net_items: HashMap<i32, arch::Entity>,
    // Р С™Р В°РЎвЂљР В°Р В»Р С•Р С– Р С”РЎР‚Р ВµР В°РЎвЂљР С‘Р Р†Р В° Р Р…Р В° РЎвЂ¦Р С•РЎРѓРЎвЂљР Вµ РІР‚вЂќ Р Т‘Р ВµРЎвЂљР ВµРЎР‚Р СР С‘Р Р…Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р В°РЎРЏ Р С”Р С•Р С—Р С‘РЎРЏ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљРЎРѓР С”Р С•Р С–Р С•.
    pub(crate) server_creative_catalog: Option<Storage>,

    // Р СџР С•РЎР‚РЎвЂљР В°Р В»РЎвЂ№ (Game.PortalGun.cs).
    pub(crate) portal_blue: Option<Vec3>,
    pub(crate) portal_orange: Option<Vec3>,
    pub(crate) portal_blue_normal: Vec3,
    pub(crate) portal_orange_normal: Vec3,
    pub(crate) portal_cooldown_timer: f32,

    // Р РЋР С•РЎРѓРЎвЂљР С•РЎРЏР Р…Р С‘Р Вµ Р С—РЎР‚Р ВµР Т‘Р С–Р ВµР Р…Р ВµРЎР‚Р В°РЎвЂ Р С‘Р С‘ Р СР С‘РЎР‚Р В° (/genworld, Game.Chat.cs).
    pub(crate) pregen_active: bool,
    pub(crate) pregen_last_done: i32,
    pub(crate) pregen_last_sample_time: f32,
    pub(crate) pregen_eta: f32,
}

impl Default for Game {
    fn default() -> Self {
        Self::new(false)
    }
}

impl Game {
    /// Загрузка модов движка: встроенный игровой мод + дисковые моды из
    /// каталогов `mods/` (рядом с exe, в dist-rust, в текущей директории).
    fn boot_mods(graphics: SharedModGraphics, gui: SharedModGui) -> ModRegistry {
        let mut loader = ModLoader::new();
        // Сервисы рендера/GUI — до жизненного цикла модов.
        loader.with_services(graphics, gui);
        // Игра — мод на движок: без него клиент не стартует (ошибка фатальна).
        loader.register(GameMod::new());
        loader.add_search_root("mods");
        for dir in factoryzation_engine::ResourceLocator::try_resolve_all("mods") {
            loader.add_search_root(dir);
        }
        let registry = loader.boot().expect("mod bootstrap failed");
        for line in registry.summary() {
            println!("[Mods] {line}");
        }
        for err in registry.errors() {
            eprintln!("[Mods] skipped: {err}");
        }
        registry
    }

    pub fn new(enable_profiler: bool) -> Self {
        let mod_graphics: SharedModGraphics = Rc::new(factoryzation_engine::modding::ModGraphics::new());
        let mod_gui: SharedModGui = Rc::new(factoryzation_engine::modding::ModGuiRegistry::new());
        let mods = Self::boot_mods(Rc::clone(&mod_graphics), Rc::clone(&mod_gui));
        let mut game = Self {
            window: None,
            quit_requested: false,
            renderer: None,
            menu: None,
            ui_bridge: None,
            ui_meta: None,
            atlas_png_shared: Arc::new(Mutex::new(None)),
            preview_cache: None,
            last_ui_snapshot: None,
            ui_ready: false,
            ui_meta_sent: false,
            ui_dirty: true,
            ui_tick: 0,
            last_ui_state: None,
            last_escape_action_time: -10.0,
            profiler: Profiler::new(),
            gpu_profiler: None,
            mods,
            mod_graphics,
            mod_gui,
            render_frame_open: false,
            world: None,
            applying_remote_block_change: false,
            pending_blocks: PendingBlockChangeTracker::new(),
            broadcast_suppressor: BlockBroadcastSuppressor::new(),
            chunk_broadcast: ChunkBroadcastTracker::new(),
            new_players: NewPlayerQueue::new(),
            ecs: None,
            yaw: -90.0,
            pitch: 0.0,
            third_person: false,
            last_mouse_pos: Vec2::ZERO,
            last_space_state: false,
            mouse_captured: false,
            initialized: false,
            targeted_block: None,
            targeted_block_id: BlockId::Air,
            targeted_block_variant: 0,
            targeted_wireframe: Vec::new(),
            block_preview_key: None,
            last_left_button: false,
            last_right_button: false,
            fire_cooldown: 0.0,
            weapon_renderer: None,
            avatar_renderer: None,
            tracer_renderer: None,
            mag_ammo: HashMap::new(),
            is_reloading: false,
            reload_timer: 0.0,
            reload_weapon_id: ItemId::None,
            recoil_pitch: 0.0,
            recoil_yaw: 0.0,
            recoil_shots: 0,
            recoil_hold: 0.0,
            time_since_last_shot: 1e9,
            spray_patterns: None,
            spray_rng: Rng::new(),
            mining_target: None,
            mining_progress: 0.0,
            mesh_update_buffer: Vec::with_capacity(Self::MAX_MESH_UPLOADS_PER_FRAME_CAP),
            show_fps: false,
            wireframe_mode: false,
            frame_count: 0,
            fps_timer: 0.0,
            current_fps: 0,
            total_time: 0.0,
            last_speed_pos: Vec3::ZERO,
            player_speed: 0.0,
            speed_buffer: [0.0; 30],
            speed_buffer_index: 0,
            speed_buffer_filled: false,
            player_speed_multiplier: 1.0,
            inventory: None,
            open_storage: None,
            selected_slot: 0,
            inventory_open: false,
            open_scroll_offset: 0,
            last_inventory_click_time: -1.0,
            last_click_started_empty_handed: false,
            is_dragging: false,
            drag_storage: None,
            drag_slots: Vec::new(),
            hover_slot: None,
            game_mode: GameMode::Survival,
            chat: Chat::new(),
            chat_suppress_next_char: false,
            chat_suggestion_index: 0,
            chat_history: Vec::new(),
            chat_history_index: -1,
            chat_history_draft: String::new(),
            chat_player_typing: false,
            is_fullscreen: false,
            was_minimized: false,
            minimized_prev_updates_per_second: 0.0,
            minimized_prev_frames_per_second: 0.0,
            minimized_prev_vsync: false,
            minimized_prev_loaded: false,
            minimized_active: false,
            sim_accumulator: 0.0,
            last_frame_dt: 1.0 / 60.0,
            ui_state: UiMachine::new(),
            game_state: GameState::MainMenu,
            game_settings: GameSettings::default(),
            multiplayer: None,
            is_multiplayer: false,
            is_host: false,
            known_players: HashSet::new(),
            player_avatars: HashMap::new(),
            player_game_modes: HashMap::new(),
            server_default_game_mode: GameMode::Survival,
            shot_resolver: None,
            game_mode_authority: None,
            host_block_changes: None,
            host_breaks: None,
            incoming_damage_local: Arc::new(Mutex::new(VecDeque::new())),
            pending_remote_jumps: HashSet::new(),
            state_sync_timer: 0.0,
            server_target_states: HashMap::new(),
            last_sent_server_state: ServerStateDeltaHistory::new(),
            last_coord_offset_version: -1,
            pending_local_jump: false,
            client_waiting_for_world: false,
            world_cache_session_id: String::new(),
            client_chunk_hash_gate: HashMap::new(),
            chunk_broadcast_timer: 0.0,
            dropped_item_renderer: None,
            block_model_renderer: None,
            portal_renderer: None,
            falling_tree: None,
            rain_renderer: None,
            block_highlight_renderer: None,
            current_world_name: String::new(),
            weather: WeatherType::Clear,
            rain_speed: 38.0,
            rain_density: 0.8,
            rain_wind: Vec2::ZERO,
            super_rain_blur: 0.0,
            lightning_flash: 0.0,
            lantern_light_positions: vec![Vec3::ZERO; Self::MAX_POINT_LIGHTS],
            lantern_light_radii: vec![0.0; Self::MAX_POINT_LIGHTS],
            lantern_light_colors: vec![Vec3::ZERO; Self::MAX_POINT_LIGHTS],
            lantern_light_count: 0,
            last_lights_version: -1,
            last_light_query_pos: Vec3::splat(f32::MAX),
            pending_bm_blocks: Arc::new(Mutex::new(Vec::new())),
            pending_chunk_unloads: Arc::new(Mutex::new(Vec::new())),
            lightning_timer: 0.0,
            prev_weather: WeatherType::Clear,
            audio: None,
            aspect_ratio: 1.777_777_8,
            sun_exposure: 0.0,
            total_sun_gaze_time: 0.0,
            permanent_burn_intensity: 0.0,
            sun_dir: Vec3::Y,
            day_time: 8.0,
            day_time_multiplier: 1.0,
            keys_down: HashSet::new(),
            mouse_buttons_down: HashSet::new(),
            mouse_scroll: 0.0,
            chat_suppress_events: false,
            picked_net_ids: Vec::new(),
            pending_own_drops: Vec::new(),
            net_items: HashMap::new(),
            server_creative_catalog: None,
            portal_blue: None,
            portal_orange: None,
            portal_blue_normal: Vec3::Y,
            portal_orange_normal: Vec3::Y,
            portal_cooldown_timer: 0.0,
            pregen_active: false,
            pregen_last_done: 0,
            pregen_last_sample_time: 0.0,
            pregen_eta: -1.0,
        };
        if enable_profiler {
            game.profiler.enable();
            println!("[Profiler] enabled. Press F9 to toggle. Reports print every 1s.");
        }
        game
    }

    // ===================== Р С™Р С•Р Р…РЎРѓРЎвЂљР В°Р Р…РЎвЂљРЎвЂ№ =====================

    pub const RELOAD_DURATION: f32 = 2.5;
    pub const RECOIL_KICK: f32 = 1.3;
    pub const RECOIL_AIM_KICK: f32 = 0.75;
    pub const RECOIL_HORIZ: f32 = 0.35;
    pub const RECOIL_RECOVER: f32 = 9.0;
    pub const RECOIL_HOLD_TIME: f32 = 0.18;
    pub const RECOIL_SPRAY_FLOOR: f32 = 0.3;
    pub const RECOIL_BURST_RESET: f32 = 4.0;
    pub const TRACER_LIFE: f32 = 0.09;
    pub const MAX_MESH_UPLOADS_PER_FRAME_CAP: usize = 512;
    pub const HOTBAR_SIZE: usize = 9;
    pub const OPEN_STORAGE_TOP_Y: f32 = 0.6;
    pub const DOUBLE_CLICK_THRESHOLD: f32 = 0.25;
    pub const DOUBLE_SPACE_WINDOW: f32 = 0.3;
    pub const DEFAULT_WINDOW_WIDTH: u32 = 1280;
    pub const DEFAULT_WINDOW_HEIGHT: u32 = 720;
    pub const MAX_DELTA_TIME: f32 = 0.1;
    pub const FIXED_STEP: f32 = 1.0 / 60.0;
    pub const INTERACTION_RANGE: f32 = 6.0;
    pub const CREATIVE_INSTANT_MINE_TIME: f32 = 0.25;
    pub const SURVIVAL_FALLBACK_MINE_TIME: f32 = 0.1;
    pub const SPAWN_SEARCH_MAX_Y: f32 = 128.0;
    pub const DEFAULT_SPAWN_Y: f32 = 80.0;
    pub const PLAYER_SPAWN_OFFSET: f32 = 2.0;
    pub const WATER_OVERLAY_ALPHA: f32 = 0.35;
    pub const DEFAULT_ATMOSPHERE_DISTANCE: f32 = 200.0;
    pub const UNDERWATER_ATMOSPHERE_DISTANCE: f32 = 80.0;
    pub const MINIMIZED_FPS: f64 = 1.0;
    pub const STATE_SYNC_INTERVAL: f32 = 0.1;
    pub const STATE_SYNC_LERP: f32 = 12.0;
    pub const RECONCILE_THRESHOLD: f32 = 2.0;
    pub const STATE_SYNC_POSITION_THRESHOLD: f32 = 0.01;
    pub const STATE_SYNC_VELOCITY_THRESHOLD: f32 = 0.05;
    pub const SUN_GAZE_DOT_THRESHOLD: f32 = 0.995;
    pub const SUN_EXPOSURE_RATE: f32 = 0.4;
    pub const SUN_EXPOSURE_DECAY: f32 = 0.04;
    pub const SUN_MAX_EXPOSURE: f32 = 2.5;
    pub const PERMANENT_BURN_SMALL: f32 = 0.3;
    pub const PERMANENT_BURN_MAX: f32 = 2.5;
    pub const PERMANENT_BURN_SMALL_TIME: f32 = 10.0;
    pub const PERMANENT_BURN_MAX_TIME: f32 = 60.0;
    pub const DAY_TIME_SCALE: f32 = 1.0 / 60.0;
    /// C#: `GLRenderer.MaxPointLights`.
    pub const MAX_POINT_LIGHTS: usize = 16;

    fn allows_flight(mode: GameMode) -> bool {
        matches!(mode, GameMode::Creative | GameMode::Spectator)
    }

    fn init_host_services(&mut self) {
        if self.ecs.is_none() {
            return;
        }
        if self.is_multiplayer && self.is_host && self.multiplayer.is_some() && self.world.is_some()
        {
            // API-Р С‘Р СР ВµР Р…РЎвЂ№ РЎвЂ¦Р С•РЎРѓРЎвЂљР С•Р Р†РЎвЂ№РЎвЂ¦ РЎРѓР ВµРЎР‚Р Р†Р С‘РЎРѓР С•Р Р† РЎРѓР Р†Р ВµРЎР‚РЎРЏРЎР‹РЎвЂљРЎРѓРЎРЏ Р Р…Р В° РЎРЊРЎвЂљР В°Р С—Р Вµ Р С•РЎв‚¬Р С‘Р В±Р С•Р С”.
            let mut shot_resolver = HostShotResolver::new();
            let queue = self.incoming_damage_local.clone();
            shot_resolver.local_damage_applied = Some(Box::new(move |p| {
                queue.lock().unwrap().push_back(p);
            }));
            self.shot_resolver = Some(shot_resolver);
            self.game_mode_authority = Some(HostGameModeAuthority::new());
            self.host_block_changes = Some(HostBlockChangeService::new());
            self.host_breaks = Some(HostBreakValidator::new());
        } else {
            self.shot_resolver = None;
            self.game_mode_authority = None;
            self.host_block_changes = None;
            self.host_breaks = None;
        }
    }

    // ===================== Р СћР С•РЎвЂЎР С”Р В° Р Р†РЎвЂ¦Р С•Р Т‘Р В° =====================

    pub fn run(mut self) {
        self.game_settings = GameSettings::load();
        self.is_fullscreen = self.game_settings.fullscreen;
        CameraSyncSystem::set_base_fov(self.game_settings.fov);

        let event_loop = EventLoop::new().expect("event loop");
        // Raw mouse motion (WM_INPUT): на Windows CursorGrabMode::Locked
        // прижимает курсор к 1px и CursorMoved перестаёт давать смещение,
        // поэтому поворот камеры идёт от DeviceEvent::MouseMotion.
        event_loop.listen_device_events(DeviceEvents::WhenFocused);
        let now = Instant::now();
        let mut app = GameApp {
            game: self,
            last_update: now,
            last_minimized_update: now,
        };
        let _ = event_loop.run_app(&mut app);
        // Цикл завершён — выгрузка модов в обратном порядке:
        // хуки `Mod::shutdown` + удаление их ECS-систем из планировщика.
        app.game.mods.shutdown_all();
    }

    fn on_init(&mut self, window: &Arc<Window>) {
        // wgpu-Р С”Р С•Р Р…РЎвЂљР ВµР С”РЎРѓРЎвЂљ Р Р†Р СР ВµРЎРѓРЎвЂљР С• GL: renderer РЎРѓР С•Р В·Р Т‘Р В°РЎвЂРЎвЂљ instance/surface/device.
        // Р СџР С•РЎР‚РЎРЏР Т‘Р С•Р С” Р С‘Р Р…Р С‘РЎвЂ Р С‘Р В°Р В»Р С‘Р В·Р В°РЎвЂ Р С‘Р С‘ Р С‘ Р С‘Р СР ВµР Р…Р В° API РЎРѓР Р†Р ВµРЎР‚РЎРЏРЎР‹РЎвЂљРЎРѓРЎРЏ Р Р…Р В° РЎРЊРЎвЂљР В°Р С—Р Вµ Р С•РЎв‚¬Р С‘Р В±Р С•Р С”.
        // Arc РІР‚вЂќ Р С—Р С•РЎвЂљР С•Р СРЎС“ РЎвЂЎРЎвЂљР С• Р С”Р С•Р В»Р В±РЎРЊР С”Р С‘ VoxelWorld Р Т‘Р ВµРЎР‚Р В¶Р В°РЎвЂљ РЎРѓРЎРѓРЎвЂ№Р В»Р С”РЎС“ Р Р…Р В° РЎР‚Р ВµР Р…Р Т‘Р ВµРЎР‚Р ВµРЎР‚
        // (OnChunkUnloaded РІвЂ вЂ™ DestroyChunkBuffer); Р СР ВµРЎвЂљР С•Р Т‘РЎвЂ№ renderer'Р В° &self
        // (interior mutability, Р С”Р В°Р С” РЎС“ Р С•РЎРѓРЎвЂљР В°Р В»РЎРЉР Р…РЎвЂ№РЎвЂ¦ РЎР‚Р ВµР Р…Р Т‘Р ВµРЎР‚Р ВµРЎР‚Р С•Р Р†).
        let renderer = Arc::new(match GlRenderer::new(window.clone()) {
            Ok(r) => r,
            Err(ex) => {
                eprintln!("[Game] INIT FAILED: {ex}");
                panic!("{ex}");
            }
        });
        self.renderer = Some(renderer.clone());
        let size = window.inner_size();
        if size.height > 0 {
            self.aspect_ratio = size.width as f32 / size.height as f32;
        }
        renderer.resize(size.width, size.height);
        renderer.set_grass_distance(self.game_settings.grass_distance);
        renderer.set_world_saturation(self.game_settings.world_saturation);

        let gpu_profiler = Arc::new(GpuProfiler::new(renderer.device()));
        if self.profiler.enabled() {
            gpu_profiler.enable();
        }
        *self.profiler.gpu.lock().unwrap() = Some(gpu_profiler.clone());
        self.gpu_profiler = Some(gpu_profiler);

        self.rain_renderer = Some(RainRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
        ));

        let texture_registry = renderer
            .texture_registry()
            .expect("texture registry not initialized");
        self.weapon_renderer = Some(WeaponRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
            texture_registry.clone(),
        ));
        self.avatar_renderer = Some(AvatarRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
            texture_registry.clone(),
        ));
        self.tracer_renderer = Some(TracerRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
        ));
        self.dropped_item_renderer = Some(DroppedItemRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
            texture_registry.clone(),
        ));
        let mut block_model_renderer = BlockModelRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
            texture_registry.clone(),
        );
        block_model_renderer.register_block_model(
            BlockId::Lantern,
            "Models/CrystalLanternUp.bbmodel",
        );
        self.block_model_renderer = Some(Arc::new(block_model_renderer));
        self.portal_renderer = Some(PortalRenderer::new(
            renderer.device(),
            renderer.queue(),
            renderer.surface_format(),
        ));

        for item_data in ItemRegistry::all_items() {
            if let Some(dropped) = self.dropped_item_renderer.as_mut() {
                dropped.load_item(item_data.id, &item_data.model_path);
            }
        }

        let mut menu = MenuUI::new();
        menu.settings = self.game_settings.clone();
        menu.refresh_saved_worlds();
        self.menu = Some(menu);
        self.ui_meta = Some(ui_actions::build_ui_meta(&renderer).json);
        let (size_w, size_h) = self.window_size();
        if let Some((png, _, _, _)) = renderer.atlas_png() {
            if let Ok(mut guard) = self.atlas_png_shared.lock() {
                *guard = Some(png);
            }
        }
        match UiBridge::new(
            window,
            self.atlas_png_shared.clone(),
            self.mods.roots(),
            size_w,
            size_h,
            true,
        ) {
            Ok(bridge) => self.ui_bridge = Some(bridge),
            Err(e) => eprintln!("[Game] WebView init failed: {e}"),
        }
        self.spray_patterns = Some(SprayPatternSet::load());

        let mut audio = AudioManager::new();
        audio.initialize(self.game_settings.master_volume);
        self.audio = Some(audio);

        self.initialized = true;
    }

    // ===================== Р РЋРЎвЂљР В°РЎР‚РЎвЂљ/РЎРѓР С•РЎвЂ¦РЎР‚Р В°Р Р…Р ВµР Р…Р С‘Р Вµ Р СР С‘РЎР‚Р В° =====================

    pub fn start_game(&mut self, seed: i32, mode: GameMode) {
        self.start_game_with_header(seed, mode, None);
    }

    fn start_game_with_header(&mut self, seed: i32, mode: GameMode, save_header: Option<&SaveHeader>) {
        self.game_mode = mode;
        // _world?.Dispose() РІР‚вЂќ Drop Р С—Р ВµРЎР‚Р ВµР Р…Р С•РЎРѓР С‘РЎвЂљРЎРѓРЎРЏ Р В°Р Р†РЎвЂљР С•Р СР В°РЎвЂљР С‘РЎвЂЎР ВµРЎРѓР С”Р С‘.
        self.world = None;
        let is_client_multiplayer = self.is_multiplayer && !self.is_host;
        let world = if is_client_multiplayer {
            // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: seed Р ВµР СРЎС“ Р Р…Р ВµР С‘Р В·Р Р†Р ВµРЎРѓРЎвЂљР ВµР Р… Р С‘ Р Р…Р Вµ Р Р…РЎС“Р В¶Р ВµР Р… РІР‚вЂќ Р СР С‘РЎР‚ Р С—РЎР‚Р С‘РЎвЂ¦Р С•Р Т‘Р С‘РЎвЂљ РЎРѓ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В°.
            let w = VoxelWorld::create_client_world();
            if !self.world_cache_session_id.is_empty() {
                w.attach_client_chunk_cache(ClientChunkDiskCache::new(
                    &self.world_cache_session_id,
                ));
            }
            w
        } else {
            let menu = self.menu.as_ref();
            let gen_settings = WorldGeneratorSettings {
                seed,
                terrain_frequency: save_header
                    .map(|h| h.gen_frequency)
                    .or_else(|| menu.map(|m| m.gen_frequency() as f64))
                    .unwrap_or(0.005),
                terrain_height: save_header
                    .map(|h| h.gen_height)
                    .or_else(|| menu.map(|m| m.gen_height() as f64))
                    .unwrap_or(64.0),
                sea_level: save_header
                    .map(|h| h.gen_sea_level)
                    .or_else(|| menu.map(|m| m.gen_sea_level()))
                    .unwrap_or(32),
                octaves: save_header
                    .map(|h| h.gen_octaves)
                    .or_else(|| menu.map(|m| m.gen_octaves()))
                    .unwrap_or(6),
                persistence: save_header
                    .map(|h| h.gen_persistence)
                    .or_else(|| menu.map(|m| m.gen_persistence() as f64))
                    .unwrap_or(0.5),
                lacunarity: save_header
                    .map(|h| h.gen_lacunarity)
                    .or_else(|| menu.map(|m| m.gen_lacunarity() as f64))
                    .unwrap_or(2.0),
                cave_scale: save_header
                    .map(|h| h.gen_cave_scale)
                    .or_else(|| menu.map(|m| m.gen_cave_scale as f64))
                    .unwrap_or(1.0),
            };
            VoxelWorld::new_host(gen_settings)
        };
        world.set_lod_distance(self.game_settings.lod_distance);
        // Р СњР В° Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР Вµ SimulationDistance РІР‚вЂќ РЎвЂљР С•Р В»РЎРЉР С”Р С• Р Р†Р С‘Р Т‘Р С‘Р СР С•РЎРѓРЎвЂљРЎРЉ (РЎРѓР Р†Р С•РЎРЏ Р Р…Р В°РЎРѓРЎвЂљРЎР‚Р С•Р в„–Р С”Р В°,
        // Р С”Р В»Р В°Р СР С—Р С‘РЎвЂљРЎРѓРЎРЏ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…РЎвЂ№Р С Р В·Р Р…Р В°РЎвЂЎР ВµР Р…Р С‘Р ВµР С Р С‘Р В· ServerConfig).
        world.set_simulation_distance(self.game_settings.simulation_distance);
        world.set_render_distance(self.game_settings.simulation_distance);

        let pending_unloads = self.pending_chunk_unloads.clone();
        world.set_on_chunk_unloaded(Arc::new(move |coord: Vector3Int| {
            if let Ok(mut q) = pending_unloads.lock() {
                q.push(coord);
            }
        }));
        // Р РЋР В»РЎС“РЎв‚¬Р В°РЎвЂљР ВµР В»Р С‘ BlockChanged: ApplyClientBlockChange-Р С—Р В°Р в„–Р С—Р В»Р В°Р в„–Р Р… + Р СР С•Р Т‘Р ВµР В»Р С‘.
        let pending_bm = self.pending_bm_blocks.clone();
        world.add_block_changed_listener(Arc::new(move |x, y, z, block, _, _| {
            if let Ok(mut q) = pending_bm.lock() {
                q.push((x, y, z, block));
            }
        }));
        world.add_block_changed_listener(Arc::new({
            let weak_world = Arc::downgrade(&world);
            move |x, y, z, block, _, _| {
                // OnWorldBlockChanged (РЎвЂ¦Р С•РЎРѓРЎвЂљР С•Р Р†Р В°РЎРЏ РЎР‚Р ВµРЎвЂљРЎР‚Р В°Р Р…РЎРѓР В»РЎРЏРЎвЂ Р С‘РЎРЏ) РІР‚вЂќ Р Р† Game.Multiplayer.
                let _ = (&weak_world, x, y, z, block);
            }
        }));
        if let Some(bm) = self.block_model_renderer.as_ref() {
            bm.set_world(Arc::downgrade(&world));
        }

        let saved_chunks = if save_header.is_some() {
            // Р вЂ”Р В°Р С–РЎР‚РЎС“Р В·Р С”Р В° РЎРѓРЎС“РЎвЂ°Р ВµРЎРѓРЎвЂљР Р†РЎС“РЎР‹РЎвЂ°Р ВµР С–Р С• Р СР С‘РЎР‚Р В° РІР‚вЂќ Р С‘Р СРЎРЏ Р С—РЎР‚Р С‘РЎвЂ¦Р С•Р Т‘Р С‘РЎвЂљ Р С‘Р В· РЎРѓР С—Р С‘РЎРѓР С”Р В° РЎРѓР С•РЎвЂ¦РЎР‚Р В°Р Р…Р ВµР Р…Р С‘Р в„–.
            let name = self
                .menu
                .as_ref()
                .map(|m| m.world_name.clone())
                .filter(|s| !s.is_empty())
                .unwrap_or_else(|| "world".to_string());
            self.current_world_name = name.clone();
            match WorldSaveManager::load_world(&name) {
                Some((_header, chunks)) => Some(chunks),
                None => None,
            }
        } else {
            // Р РЋР С•Р В·Р Т‘Р В°Р Р…Р С‘Р Вµ Р Р…Р С•Р Р†Р С•Р С–Р С• Р СР С‘РЎР‚Р В° РІР‚вЂќ Р С–Р В°РЎР‚Р В°Р Р…РЎвЂљР С‘РЎР‚РЎС“Р ВµР С РЎС“Р Р…Р С‘Р С”Р В°Р В»РЎРЉР Р…Р С•Р Вµ Р С‘Р СРЎРЏ.
            let base_name = self
                .menu
                .as_ref()
                .map(|m| m.world_name.clone())
                .unwrap_or_default();
            let base_name = if base_name.trim().is_empty() {
                "New World".to_string()
            } else {
                base_name
            };
            let unique = MenuUI::generate_unique_world_name(base_name.trim());
            if let Some(menu) = self.menu.as_mut() {
                menu.world_name = unique.clone();
            }
            self.current_world_name = unique;
            None
        };

        self.falling_tree = Some(FallingTreeManager::new());
        // Общий планировщик/шина реестра модов: ядро игры и внешние моды
        // исполнит единый ECS-пайплайн на каждом фикс-тике.
        self.ecs = Some(WorldFacade::with_services(
            self.mods.scheduler(),
            self.mods.event_bus(),
        ));
        self.init_host_services();
        self.sim_accumulator = 0.0;
        self.ecs().set_current_tick(0);
        // Р РЋРЎвЂљР В°РЎР‚РЎвЂљРЎС“Р ВµР С РЎРѓ РЎвЂљР ВµР С”РЎС“РЎвЂ°Р ВµР в„– Р Р†Р ВµРЎР‚РЎРѓР С‘Р С‘ offset'Р В° РІР‚вЂќ Р ВµРЎРѓР В»Р С‘ РЎР‚Р С•РЎвЂљР В°РЎвЂ Р С‘РЎРЏ РЎРѓР В»РЎС“РЎвЂЎР С‘Р В»Р В°РЎРѓРЎРЉ Р Т‘Р С•
        // Р С—Р С•Р Т‘Р С”Р В»РЎР‹РЎвЂЎР ВµР Р…Р С‘РЎРЏ, Р СР С‘РЎР‚ РЎРѓР С•Р В·Р Т‘Р В°РЎвЂР С РЎРѓРЎР‚Р В°Р В·РЎС“ Р Р† Р Р…Р С•Р Р†Р С•Р С Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ.
        self.last_coord_offset_version = self
            .multiplayer
            .as_ref()
            .map(|m| m.coord_offset_version())
            .unwrap_or(-1);
        // Р СњР С•Р Р†РЎвЂ№Р в„– Р СР С‘РЎР‚ РІвЂ вЂ™ РЎвЂ¦РЎРЊРЎв‚¬-Р С–Р ВµР в„–РЎвЂљ РЎвЂЎР В°Р Р…Р С”Р С•Р Р† РЎС“РЎРѓРЎвЂљР В°РЎР‚Р ВµР В».
        self.client_chunk_hash_gate.clear();
        self.chunk_broadcast.clear();

        let local_id = if self.is_multiplayer {
            self.multiplayer.as_ref().map(|m| m.local_player_id()).unwrap_or(0)
        } else {
            0
        };

        // Мир должен быть доступен в self.world до расчёта спавна:
        // get_deterministic_spawn -> find_safe_spawn_at -> self.world.
        // Иначе has_local_generator()==false и спавн падает в Vec3::ZERO.
        self.world = Some(world.clone());
        let spawn_position = if self.is_multiplayer && !self.is_host {
            // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: РЎРѓР С—Р В°Р Р†Р Р…Р В° Р ВµРЎвЂ°РЎвЂ Р Р…Р ВµРЎвЂљ РІР‚вЂќ Р С•Р Р… Р С—РЎР‚Р С‘Р Т‘РЎвЂРЎвЂљ Р С•РЎвЂљ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В° РЎвЂЎР ВµРЎР‚Р ВµР В· Respawn.
            let spawn = Vec3::ZERO;
            self.ecs().create_player_with_mode(spawn, local_id, mode);
            self.ecs().set_local_player(local_id);
            self.ecs().respawn_player(local_id, spawn); // Р С–Р В°РЎРѓР С‘Р С velocity/РЎвЂћР С‘Р В·Р С‘Р С”РЎС“
            if let Some(mp) = self.multiplayer.as_mut() {
                mp.send_spawn_request(local_id);
            }
            spawn
        } else {
            let spawn = self.get_deterministic_spawn(local_id);
            self.ecs().create_player_with_mode(spawn, local_id, mode);
            self.ecs().set_local_player(local_id);
            spawn
        };
        let _ = spawn_position;

        self.known_players.clear();
        self.known_players.insert(local_id);
        self.player_avatars.clear();
        if self.is_multiplayer && local_id >= 0 {
            let avatar = self.game_settings.avatar.clone();
            if let Some(mp) = self.multiplayer.as_ref() {
                mp.send_player_avatar(local_id, &avatar);
            }
        }
        self.pending_remote_jumps.clear();
        self.pending_local_jump = false;
        self.yaw = -90.0;
        self.pitch = 0.0;
        self.inventory = self.ecs().get_player_inventory();
        self.open_storage = if mode == GameMode::Creative {
            Some(CreativeStorage::create())
        } else {
            None
        };
        self.open_scroll_offset = 0;

        if let Some(weapon) = self.weapon_renderer.as_mut() {
            weapon.load_weapon(ItemId::MP5, "Models/mp5_bb.bbmodel", -1);
            weapon.load_weapon(ItemId::Spear, "Models/Spear.bbmodel", -1);
            weapon.load_weapon(ItemId::PortalGun, "Models/Spear.bbmodel", -1);
            weapon.set_weapon_offset(
                ItemId::MP5,
                crate::models::ModelOffset {
                    position: Vec3::new(0.370_000_06, -0.570_000_05, -0.959_999_56),
                    rotation: Vec3::new(72.0, -48.0, 78.0),
                    scale: Vec3::ONE,
                },
            );
            weapon.set_weapon_offset(
                ItemId::Spear,
                crate::models::ModelOffset {
                    position: Vec3::new(0.25, -0.25, -0.5),
                    rotation: Vec3::ZERO,
                    scale: Vec3::ONE,
                },
            );
            weapon.set_weapon_offset(
                ItemId::PortalGun,
                crate::models::ModelOffset {
                    position: Vec3::new(0.25, -0.25, -0.5),
                    rotation: Vec3::ZERO,
                    scale: Vec3::ONE,
                },
            );
        }

        if let Some(inventory) = self.inventory.as_mut() {
            if mode == GameMode::Creative && !is_client_multiplayer {
                inventory.set_hotbar_blocks(&[
                    BlockId::Dustone,
                    BlockId::Dirt,
                    BlockId::Grass,
                    BlockId::Wood,
                    BlockId::Leaves,
                    BlockId::Sand,
                    BlockId::Glass,
                    BlockId::Water,
                    BlockId::Door,
                ]);
                inventory.set_slot_item(0, ItemId::MP5, 1);
                inventory.set_slot_item(1, ItemId::PortalGun, 1);
            } else {
                inventory.set_hotbar_blocks(&[BlockId::Air; Self::HOTBAR_SIZE]);
            }
        }
        if mode == GameMode::Spectator {
            self.ecs().set_player_flying_by_id(local_id, true);
        }
        self.selected_slot = 0;

        if self.is_multiplayer && self.is_host {
            // Р ТђР С•РЎРѓРЎвЂљ РЎРЏР Р†Р В»РЎРЏР ВµРЎвЂљРЎРѓРЎРЏ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р С•Р С: Р Т‘Р ВµРЎР‚Р В¶Р С‘РЎвЂљ Р Т‘Р В»РЎРЏ РЎРѓР ВµР В±РЎРЏ РЎвЂљР Вµ Р В¶Р Вµ Р С”Р С•Р Р…РЎвЂћР С‘Р С–-Р Т‘Р В°Р Р…Р Р…РЎвЂ№Р Вµ.
            self.new_players.clear();
        }

        if let Some(header) = save_header {
            let spawn = Vec3::new(header.player_x, header.player_y, header.player_z);
            self.ecs().respawn_player(local_id, spawn);
            self.yaw = header.yaw;
            self.pitch = header.pitch;
            self.ecs().set_player_health_by_id(local_id, header.health);
            self.selected_slot = header.selected_slot;

            if let Some(inventory) = self.inventory.as_mut() {
                if header.hotbar_blocks.len() == Inventory::HOTBAR_SIZE as usize {
                    inventory.set_hotbar_blocks(&header.hotbar_blocks);
                }
                if !header.hotbar_counts.is_empty() && !header.hotbar_items.is_empty() {
                    for i in 0..header.hotbar_counts.len().min(Inventory::HOTBAR_SIZE as usize) {
                        if header.hotbar_counts[i] > 0 {
                            inventory.set_slot(
                                i as i32,
                                header.hotbar_blocks[i],
                                header.hotbar_counts[i],
                            );
                        }
                    }
                }
                if !header.grid_blocks.is_empty()
                    && !header.grid_items.is_empty()
                    && !header.grid_counts.is_empty()
                {
                    inventory.restore_grid(
                        &header.grid_blocks,
                        &header.grid_items,
                        &header.grid_counts,
                    );
                }
            }
            if header.is_flying {
                self.ecs().set_player_flying_by_id(local_id, true);
            }
            if let Some(chunks) = saved_chunks {
                world.store_saved_chunks(&chunks);
            }
            self.day_time = header.day_time;
        }

        self.world = Some(world);
        self.last_mouse_pos = Vec2::ZERO;
        self.force_ui_mode(UiMode::Playing);
        self.capture_mouse();
        if let Some(audio) = self.audio.as_mut() {
            audio.start_playlist();
        }
    }

    pub(crate) fn save_game(&mut self) {
        let (Some(world), Some(ecs), Some(inventory)) =
            (self.world.as_ref(), self.ecs.as_ref(), self.inventory.as_ref())
        else {
            return;
        };
        // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ Р СРЎС“Р В»РЎРЉРЎвЂљР С‘Р С—Р В»Р ВµР ВµРЎР‚Р В° Р Р…Р Вµ РЎРѓР С•РЎвЂ¦РЎР‚Р В°Р Р…РЎРЏР ВµРЎвЂљ Р СР С‘РЎР‚: seed/Р С–Р ВµР Р…-Р Р…Р В°РЎРѓРЎвЂљРЎР‚Р С•Р в„–Р С”Р С‘ Р ВµР СРЎС“
        // Р Р…Р ВµР С‘Р В·Р Р†Р ВµРЎРѓРЎвЂљР Р…РЎвЂ№, Р В° РЎвЂЎР В°Р Р…Р С”Р С‘ Р В»Р ВµР В¶Р В°РЎвЂљ Р Р† Р В»Р С•Р С”Р В°Р В»РЎРЉР Р…Р С•Р С Р С•Р В±РЎвЂћРЎС“РЎРѓРЎвЂ Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р С•Р С Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ.
        if self.is_multiplayer && !self.is_host {
            return;
        }
        let local_id = if self.is_multiplayer {
            self.multiplayer.as_ref().map(|m| m.local_player_id()).unwrap_or(0)
        } else {
            0
        };
        let pos = ecs.get_player_position();
        let health = ecs.get_player_health_by_id(local_id);
        let Some(gen_settings) = world.generator_settings() else {
            return; // РЎРѓРЎвЂљРЎР‚Р В°РЎвЂ¦Р С•Р Р†Р С”Р В°: Р С”Р В»Р С‘Р ВµР Р…РЎвЂљРЎРѓР С”Р С‘Р в„– Р СР С‘РЎР‚
        };
        WorldSaveManager::save_world(
            &self.current_world_name,
            world,
            &gen_settings,
            pos,
            self.yaw,
            self.pitch,
            health,
            100.0,
            inventory,
            self.day_time,
            self.game_mode,
            self.selected_slot,
            ecs.is_player_flying(),
        );
    }

    pub(crate) fn load_game(&mut self, world_name: &str) {
        let Some((header, _)) = WorldSaveManager::load_world(world_name) else {
            eprintln!("[Game] Failed to load world '{world_name}'");
            return;
        };
        if let Some(menu) = self.menu.as_mut() {
            menu.world_name = world_name.to_string();
        }
        let mode = header
            .game_mode
            .parse::<GameMode>()
            .unwrap_or(GameMode::Survival);
        self.start_game_with_header(header.seed, mode, Some(&header));
    }

    // ===================== Р РЋР С—Р В°Р Р†Р Р… =====================

    fn find_spawn_position(&self) -> Vec3 {
        // Р ВР С–РЎР‚Р С•Р С” Р Т‘Р С•Р В»Р В¶Р ВµР Р… Р С—Р С•РЎРЏР Р†Р В»РЎРЏРЎвЂљРЎРЉРЎРѓРЎРЏ Р Р…Р В°Р Т‘ Р С—Р С•Р Р†Р ВµРЎР‚РЎвЂ¦Р Р…Р С•РЎРѓРЎвЂљРЎРЉРЎР‹ РЎвЂљР В°Р С”, РЎвЂЎРЎвЂљР С•Р В±РЎвЂ№ Р ВµР С–Р С• РЎвЂ¦Р С‘РЎвЂљР В±Р С•Р С” Р Р…Р Вµ
        // Р С—Р ВµРЎР‚Р ВµРЎРѓР ВµР С”Р В°Р В» РЎвЂљР Р†РЎвЂРЎР‚Р Т‘РЎвЂ№Р Вµ Р В±Р В»Р С•Р С”Р С‘.
        self.find_safe_spawn_at(0, 0)
    }

    /// Р СџРЎР‚Р С•Р Р†Р ВµРЎР‚РЎРЏР ВµР С, РЎвЂЎРЎвЂљР С• Р С—Р С•Р В·Р С‘РЎвЂ Р С‘РЎРЏ РЎРѓР С—Р В°Р Р†Р Р…Р В° Р С—Р С•Р В»Р Р…Р С•РЎРѓРЎвЂљРЎРЉРЎР‹ Р В±Р ВµР В·Р С•Р С—Р В°РЎРѓР Р…Р В°:
    /// 1) Р ТђР С‘РЎвЂљР В±Р С•Р С”РЎРѓ Р С‘Р С–РЎР‚Р С•Р С”Р В° Р Р…Р Вµ Р С—Р ВµРЎР‚Р ВµРЎРѓР ВµР С”Р В°Р ВµРЎвЂљ Р В±Р В»Р С•Р С”Р С‘ РЎРѓ Р С”Р С•Р В»Р В»Р С‘Р В·Р С‘Р ВµР в„–
    /// 2) Р ТђР С‘РЎвЂљР В±Р С•Р С”РЎРѓ Р Р…Р Вµ Р С—Р ВµРЎР‚Р ВµРЎРѓР ВµР С”Р В°Р ВµРЎвЂљ Р Р†Р С•Р Т‘РЎС“/Р В»Р В°Р Р†РЎС“ (Р В·Р В°РЎвЂ¦Р В»Р ВµР В±Р Р…РЎвЂРЎвЂљРЎРѓРЎРЏ)
    /// 3) Р СџР С•Р Т‘ Р Р…Р С•Р С–Р В°Р СР С‘ Р ВµРЎРѓРЎвЂљРЎРЉ РЎвЂљР Р†РЎвЂРЎР‚Р Т‘РЎвЂ№Р в„– Р В±Р В»Р С•Р С” (Р Р…Р Вµ Р С—РЎР‚Р С•Р Р†Р В°Р В»Р С‘РЎвЂљРЎРѓРЎРЏ)
    fn is_spawn_position_safe(&self, feet_pos: Vec3) -> bool {
        let Some(world) = self.world.as_ref() else {
            return false;
        };
        let w = collision_default_width() / 2.0;
        let h = collision_default_height();

        let min_x = (feet_pos.x - w).floor() as i32;
        let max_x = (feet_pos.x + w).floor() as i32;
        let min_y = feet_pos.y.floor() as i32;
        let max_y = (feet_pos.y + h).floor() as i32;
        let min_z = (feet_pos.z - w).floor() as i32;
        let max_z = (feet_pos.z + w).floor() as i32;

        for bx in min_x..=max_x {
            for bz in min_z..=max_z {
                for by in min_y..=max_y {
                    let block = world.get_block(bx, by, bz);
                    if BlockRegistry::has_collision(block) {
                        return false;
                    }
                    if BlockClassifier::is_fluid(block) {
                        return false;
                    }
                }
            }
        }

        // Р СџР С•Р Т‘ Р Р…Р С•Р С–Р В°Р СР С‘ Р ВµРЎРѓРЎвЂљРЎРЉ РЎвЂљР Р†РЎвЂРЎР‚Р Т‘Р В°РЎРЏ Р С•Р С—Р С•РЎР‚Р В°?
        // Блок под ногами: feet_pos.Y = surface + 1.05; вычитаем 0.05 и
        // маленький эпсилон, чтобы 51.05 - 0.05 = 51.000004 не попало в
        // пустой блок над поверхностью (в C# спасал float-недобор).
        let ground_y = (feet_pos.y - 0.05 - 0.001).floor() as i32;
        let mut has_ground = false;
        for bx in min_x..=max_x {
            for bz in min_z..=max_z {
                if BlockRegistry::has_collision(world.get_block(bx, ground_y, bz)) {
                    has_ground = true;
                    break;
                }
            }
            if has_ground {
                break;
            }
        }
        has_ground
    }

    /// Р ВРЎвЂ°Р ВµРЎвЂљ Р В±Р ВµР В·Р С•Р С—Р В°РЎРѓР Р…РЎС“РЎР‹ Y-Р С—Р С•Р В·Р С‘РЎвЂ Р С‘РЎР‹ Р Р…Р В°Р Т‘ Р С—Р С•Р Р†Р ВµРЎР‚РЎвЂ¦Р Р…Р С•РЎРѓРЎвЂљРЎРЉРЎР‹ Р Р† Р С”Р С•Р В»Р С•Р Р…Р С”Р Вµ (x, z).
    fn find_safe_spawn_at(&self, x: i32, z: i32) -> Vec3 {
        let Some(world) = self.world.as_ref() else {
            return Vec3::ZERO;
        };
        world.preload_chunks_around(x, z, 2);
        let try_column = |cx: i32, cz: i32| -> Option<Vec3> {
            let surface = world.get_surface_height(cx, cz);
            let mut feet_pos =
                Vec3::new(cx as f32 + 0.5, surface as f32 + 1.05, cz as f32 + 0.5);
            for _ in 0..32 {
                if self.is_spawn_position_safe(feet_pos) {
                    return Some(feet_pos);
                }
                feet_pos += Vec3::Y;
            }
            None
        };
        if let Some(pos) = try_column(x, z) {
            return pos;
        }
        // Исходная колонка занята (например, тестовой стеной для wall-run
        // в x=0/z=0..100): ищем ближайшую безопасную колонку в пределах
        // предзагруженной области.
        for r in 1..=24i32 {
            let mut best: Option<(i32, Vec3)> = None;
            for dz in -r..=r {
                for dx in -r..=r {
                    if dx.abs() != r && dz.abs() != r {
                        continue;
                    }
                    let cx = x + dx;
                    let cz = z + dz;
                    if let Some(pos) = try_column(cx, cz) {
                        let d = dx * dx + dz * dz;
                        if best.map(|(bd, _)| d < bd).unwrap_or(true) {
                            best = Some((d, pos));
                        }
                    }
                }
            }
            if let Some((_, pos)) = best {
                return pos;
            }
        }
        let surface = world.get_surface_height(x, z);
        Vec3::new(x as f32 + 0.5, surface as f32 + 1.05, z as f32 + 0.5)
    }

    /// Р РЋР С—Р В°Р Р†Р Р…РЎвЂ№ Р Р†РЎвЂ№РЎвЂЎР С‘РЎРѓР В»РЎРЏРЎР‹РЎвЂљРЎРѓРЎРЏ Р С—Р С• Р С–Р ВµР Р…Р ВµРЎР‚Р В°РЎвЂљР С•РЎР‚РЎС“ (seed) РЎвЂЎР ВµРЎР‚Р ВµР В· GetSurfaceHeight РІР‚вЂќ
    /// Р С—Р С•РЎРЊРЎвЂљР С•Р СРЎС“ РЎвЂљР С•Р В»РЎРЉР С”Р С• РЎвЂ¦Р С•РЎРѓРЎвЂљ Р В·Р Р…Р В°Р ВµРЎвЂљ Р’В«РЎвЂЎР ВµРЎРѓРЎвЂљР Р…РЎвЂ№Р в„–Р’В» РЎРѓР С—Р В°Р Р†Р Р…. Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ Р В±Р ВµР В· Р С–Р ВµР Р…Р ВµРЎР‚Р В°РЎвЂљР С•РЎР‚Р В°
    /// Р С—Р С•Р В»РЎС“РЎвЂЎР В°Р ВµРЎвЂљ Р Р…Р С•Р В»РЎРЉ, Р Р…Р В°РЎРѓРЎвЂљР С•РЎРЏРЎвЂ°Р С‘Р в„– РЎРѓР С—Р В°Р Р†Р Р… Р С—РЎР‚Р С‘РЎвЂ¦Р С•Р Т‘Р С‘РЎвЂљ Р С•РЎвЂљ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В° РЎвЂЎР ВµРЎР‚Р ВµР В· Respawn.
    fn has_local_generator(&self) -> bool {
        self.world
            .as_ref()
            .map(|w| !w.is_client_authoritative())
            .unwrap_or(false)
    }

    pub(crate) fn get_deterministic_spawn(&self, player_id: i32) -> Vec3 {
        if !self.has_local_generator() {
            return Vec3::ZERO;
        }
        let base_spawn = self.find_spawn_position();
        if player_id <= 0 {
            return base_spawn;
        }
        const RING_STEP: f32 = 2.0;
        let ring = (0.5 * ((8.0 * player_id as f32 + 1.0).sqrt() - 1.0)).floor();
        let index_in_ring = player_id as f32 - ring * (ring + 1.0) * 0.5;
        let angle = index_in_ring / (ring + 1.0) * 2.0 * std::f32::consts::PI;
        let radius = (ring + 1.0) * RING_STEP;

        // Р вЂќР В»РЎРЏ Р С”Р В°Р В¶Р Т‘Р С•Р С–Р С• Р С‘Р С–РЎР‚Р С•Р С”Р В° Р Р† Р СРЎС“Р В»РЎРЉРЎвЂљР С‘Р С—Р В»Р ВµР ВµРЎР‚Р Вµ Р С—Р ВµРЎР‚Р ВµРЎРѓРЎвЂЎР С‘РЎвЂљРЎвЂ№Р Р†Р В°Р ВµР С Р В±Р ВµР В·Р С•Р С—Р В°РЎРѓР Р…РЎвЂ№Р в„– РЎРѓР С—Р В°Р Р†Р Р…
        // Р Р† Р ВµР С–Р С• РЎвЂљР С•РЎвЂЎР С”Р Вµ Р С”Р С•Р В»РЎРЉРЎвЂ Р В°, Р В° Р Р…Р Вµ РЎРѓР Т‘Р Р†Р С‘Р С–Р В°Р ВµР С Y Р С•РЎвЂљ РЎРѓР С—Р В°Р Р†Р Р…Р В° РЎвЂ¦Р С•РЎРѓРЎвЂљР В°.
        let sx = (angle.cos() * radius).floor() as i32;
        let sz = (angle.sin() * radius).floor() as i32;
        self.find_safe_spawn_at(sx, sz)
    }

    // ===================== Р С™Р В°Р Т‘РЎР‚ =====================

    pub(crate) fn drain_world_callbacks(&mut self) {
        let unloads: Vec<Vector3Int> = match self.pending_chunk_unloads.lock() {
            Ok(mut q) => q.drain(..).collect(),
            Err(_) => Vec::new(),
        };
        if !unloads.is_empty() {
            if let Some(r) = self.renderer.as_ref() {
                for coord in unloads {
                    r.destroy_chunk_buffer(coord);
                }
            }
        }
        let blocks: Vec<(i32, i32, i32, BlockId)> = match self.pending_bm_blocks.lock() {
            Ok(mut q) => q.drain(..).collect(),
            Err(_) => Vec::new(),
        };
        if !blocks.is_empty() {
            if let Some(bm) = self.block_model_renderer.as_ref() {
                for (x, y, z, block) in blocks {
                    bm.on_block_changed(x, y, z, block);
                }
            }
        }
    }

    pub fn on_update(&mut self, dt: f64) {
        if !self.initialized {
            return;
        }
        self.last_frame_dt = dt;
        self.profiler.begin_frame();
        self.drain_world_callbacks();

        if let Some(mp) = self.multiplayer.as_mut() {
            mp.update();
        }
        // WebView IPC → игровая логика → обновление React-снапшота.
        ui_actions::sync_ui(self);
        let frame_dt = (dt as f32).min(Self::MAX_DELTA_TIME);
        // Тик модов: хуки `Mod::tick` отрабатывают до игровой логики кадра.
        self.mods.tick_all(frame_dt);
        if self.is_multiplayer && self.multiplayer.is_some() {
            if let (Some(mp), Some(menu)) = (self.multiplayer.as_ref(), self.menu.as_mut()) {
                menu.multiplayer_status = mp.status().to_string();
            }
        }

        // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: Р В¶Р Т‘РЎвЂР С Р С—Р ВµРЎР‚Р Р†РЎвЂ№Р в„– Р С—Р В°Р С”Р ВµРЎвЂљ Р СР С‘РЎР‚Р В° Р С•РЎвЂљ РЎвЂ¦Р С•РЎРѓРЎвЂљР В°. Р вЂќР С• РЎРЊРЎвЂљР С•Р С–Р С• Р СР С‘РЎР‚Р В° Р Р…Р Вµ
        // РЎРѓРЎС“РЎвЂ°Р ВµРЎРѓРЎвЂљР Р†РЎС“Р ВµРЎвЂљ РІР‚вЂќ Р С—Р С•Р С”Р В°Р В·РЎвЂ№Р Р†Р В°Р ВµР С Р СР ВµР Р…РЎР‹-РЎРѓРЎвЂљР В°РЎвЂљРЎС“РЎРѓ Р’В«Р СџР С•Р Т‘Р С”Р В»РЎР‹РЎвЂЎР ВµР Р…Р С‘Р ВµР’В».
        if self.is_multiplayer && !self.is_host && self.client_waiting_for_world {
            let host_lost = self
                .multiplayer
                .as_ref()
                .map(|m| m.host_lost())
                .unwrap_or(true);
            if host_lost {
                self.client_waiting_for_world = false;
                self.return_to_menu_from_disconnect();
                self.profiler.end_frame();
                return;
            }
            let ready = self
                .multiplayer
                .as_ref()
                .map(|m| m.join_world_ready())
                .unwrap_or(false);
            if !ready {
                // Р вЂќРЎР‚Р ВµР Р…Р С‘РЎР‚РЎС“Р ВµР С Р В·Р В°Р Т‘Р В°РЎвЂЎР С‘ Р Р† РЎРѓР С—Р С•Р С”Р С•Р в„–Р Р…Р С•Р С РЎРѓР С•РЎРѓРЎвЂљР С•РЎРЏР Р…Р С‘Р С‘ (Р Р…Р ВµРЎвЂљ Р СР С‘РЎР‚Р В°/Ecs),
                // РЎвЂЎРЎвЂљР С•Р В±РЎвЂ№ UI/РЎРѓР ВµРЎвЂљРЎРЉ Р С—РЎР‚Р С•Р Т‘Р С•Р В»Р В¶Р В°Р В»Р С‘ Р Т‘РЎвЂ№РЎв‚¬Р В°РЎвЂљРЎРЉ.
                let chats = self.drain_chats();
                for chat in chats {
                    let local_id = self
                        .multiplayer
                        .as_ref()
                        .map(|m| m.local_player_id())
                        .unwrap_or(0);
                    let name = if chat.player_id == local_id {
                        "You".to_string()
                    } else {
                        format!("Player{}", chat.player_id)
                    };
                    self.chat.add_message(
                        &format!("<{name}> {}", chat.text),
                        Vec3::new(0.6, 0.8, 1.0),
                        self.total_time,
                    );
                }
                self.profiler.end_frame();
                return;
            }
            // Р СљР С‘РЎР‚ Р’В«Р С—РЎР‚Р С‘Р ВµРЎвЂ¦Р В°Р В»Р’В» РІР‚вЂќ РЎРѓР С—Р В°Р Р†Р Р…Р С‘Р С Р В»Р С•Р С”Р В°Р В»РЎРЉР Р…Р С•Р С–Р С• Р С‘Р С–РЎР‚Р С•Р С”Р В° Р Р† РЎР‚Р ВµР В°Р В»РЎРЉР Р…Р С•Р С
            // Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ РЎРѓ Р Р…Р В°РЎРѓРЎвЂљР С•РЎРЏРЎвЂ°Р С‘Р С ID. Р РЋРЎвЂљР В°РЎР‚РЎвЂљР С•Р Р†РЎвЂ№Р в„– РЎР‚Р ВµР В¶Р С‘Р С РІР‚вЂќ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…Р С•Р Вµ
            // РЎР‚Р ВµРЎв‚¬Р ВµР Р…Р С‘Р Вµ Р С‘Р В· ServerConfig (Р С—Р С• РЎС“Р СР С•Р В»РЎвЂЎР В°Р Р…Р С‘РЎР‹ survival).
            self.client_waiting_for_world = false;
            self.start_game(42, self.server_default_game_mode);
        }

        self.profiler.mark("Update.PollEvents");
        self.total_time += frame_dt;
        self.day_time += frame_dt * Self::DAY_TIME_SCALE * self.day_time_multiplier;
        if self.day_time >= 24.0 {
            self.day_time -= 24.0;
        }
        self.sun_dir = SkyMath::compute_sun_direction(self.day_time);
        WeatherManager::update_rain_weather(self, frame_dt);
        if let Some(audio) = self.audio.as_mut() {
            audio.update(frame_dt);
        }
        self.frame_count += 1;
        self.fps_timer += dt;
        if self.fps_timer >= 1.0 {
            self.current_fps = self.frame_count;
            self.frame_count = 0;
            self.fps_timer -= 1.0;
        }
        self.profiler.mark("Update.PreGame");
        let ui_mode = self.ui_mode();
        let is_paused = ui_mode.is_paused();
        let controls_enabled = ui_mode == UiMode::Playing;
        if !ui_mode.in_world() || self.ecs.is_none() || self.world.is_none() {
            self.profiler.end_frame();
            return;
        }
        self.render_frame_open = true;

        let mut move_dir = Vec3::ZERO;

        // Р СљРЎвЂРЎР‚РЎвЂљР Р†РЎвЂ№Р в„– Р В»Р С•Р С”Р В°Р В»РЎРЉР Р…РЎвЂ№Р в„– Р С‘Р С–РЎР‚Р С•Р С” Р Р…Р Вµ Р Т‘Р ВµР в„–РЎРѓРЎвЂљР Р†РЎС“Р ВµРЎвЂљ: Р Р†Р Р†Р С•Р Т‘, Р С—РЎР‚РЎвЂ№Р В¶Р С”Р С‘, РЎРѓРЎвЂљРЎР‚Р ВµР В»РЎРЉР В±Р В° Р С‘
        // Р С‘РЎРѓРЎвЂ¦Р С•Р Т‘РЎРЏРЎвЂ°Р С‘Р Вµ Р С—Р В°Р С”Р ВµРЎвЂљРЎвЂ№ Р С—РЎР‚Р С•Р С—РЎС“РЎРѓР С”Р В°РЎР‹РЎвЂљРЎРѓРЎРЏ. Р вЂ™РЎвЂ¦Р С•Р Т‘РЎРЏРЎвЂ°Р С‘Р Вµ (respawn) Р С•Р В±РЎР‚Р В°Р В±Р В°РЎвЂљРЎвЂ№Р Р†Р В°РЎР‹РЎвЂљРЎРѓРЎРЏ.
        let local_dead =
            self.is_multiplayer && self.multiplayer.is_some() && self.ecs().is_player_dead();
        if local_dead && self.multiplayer.is_some() {
            if let Some(mp) = self.multiplayer.as_mut() {
                while mp.try_dequeue_command().is_some() {}
                while mp.try_dequeue_jump().is_some() {}
            }
        }

        let mut space_held = false;
        if controls_enabled {
            if self.is_key_pressed(KeyCode::KeyW) {
                move_dir.z += 1.0;
            }
            if self.is_key_pressed(KeyCode::KeyS) {
                move_dir.z -= 1.0;
            }
            if self.is_key_pressed(KeyCode::KeyA) {
                move_dir.x -= 1.0;
            }
            if self.is_key_pressed(KeyCode::KeyD) {
                move_dir.x += 1.0;
            }
            space_held = self.is_key_pressed(KeyCode::Space);
        }
        let space_pressed = space_held && !self.last_space_state;
        self.last_space_state = space_held;
        let is_spectator = self.game_mode == GameMode::Spectator;
        let is_creative = self.game_mode == GameMode::Creative;
        let sprint_held = controls_enabled && self.is_key_pressed(KeyCode::ControlLeft);
        let crouch_held = controls_enabled && self.is_key_pressed(KeyCode::ShiftLeft);

        // Р РЋРЎвЂ№РЎР‚Р С•Р в„– Р Р†Р Р†Р С•Р Т‘ РІвЂ вЂ™ ECS: Р С—Р С•Р В»РЎвЂРЎвЂљ/Р С—Р ВµРЎР‚Р С”Р С‘ Р В±РЎР‚Р С•Р Р…Р С‘ Р С‘ Р С‘РЎвЂљР С•Р С–Р С•Р Р†РЎвЂ№Р в„– CMoveInput РЎРѓРЎвЂЎР С‘РЎвЂљР В°Р ВµРЎвЂљ
        // PlayerInputSystem.
        let snapshot = InputSnapshot {
            move_direction: move_dir,
            space_held,
            space_pressed,
            sprint_held,
            crouch_held,
            creative_mode: is_creative,
            spectator_mode: is_spectator,
            yaw: self.yaw + self.recoil_yaw,
            pitch: self.pitch + self.recoil_pitch,
        };
        let player_input = {
            let mut arch_world = self.ecs().arch_world();
            PlayerInputSystem::apply_local_input(
                &mut *arch_world,
                &snapshot,
                frame_dt,
                !is_paused && !local_dead,
            )
        };
        if !is_paused && space_pressed && !player_input.fly_held && !local_dead {
            self.pending_local_jump = true;
        }

        let local_id = if self.is_multiplayer {
            self.multiplayer.as_ref().map(|m| m.local_player_id()).unwrap_or(0)
        } else {
            0
        };
        // Р вЂєР С•Р С”Р В°Р В»РЎРЉР Р…РЎвЂ№Р в„– noclip-РЎвЂћР В»Р В°Р С– (Р Р…Р В°Р В±Р В»РЎР‹Р Т‘Р В°РЎвЂљР ВµР В»РЎРЉ).
        self.ecs().set_player_no_clip(local_id, is_spectator);

        if self.is_multiplayer && self.multiplayer.is_some() {
            if !is_paused && !local_dead {
                if space_pressed && !player_input.fly_held {
                    if let Some(mp) = self.multiplayer.as_mut() {
                        mp.send_jump();
                    }
                }
                let cmd = PlayerCommand::new(local_id, player_input.clone());
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_command(&cmd);
                }
            }

            // Р В Р С•РЎвЂљР В°РЎвЂ Р С‘РЎРЏ offset'Р В°: РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚ РЎРѓР СР ВµР Р…Р С‘Р В» Р Р…Р В°РЎв‚¬Р Вµ Р С•Р В±РЎвЂћРЎС“РЎРѓРЎвЂ Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р С•Р Вµ
            // Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р С•. Р СљР С‘РЎР‚ Р С‘ GPU-Р СР ВµРЎв‚¬Р С‘ Р Р† РЎРѓРЎвЂљР В°РЎР‚РЎвЂ№РЎвЂ¦ Р С”Р С•Р С•РЎР‚Р Т‘Р С‘Р Р…Р В°РЎвЂљР В°РЎвЂ¦ РЎРѓР В±РЎР‚Р В°РЎРѓРЎвЂ№Р Р†Р В°Р ВµР С.
            let coord_version = self
                .multiplayer
                .as_ref()
                .map(|m| m.coord_offset_version())
                .unwrap_or(-1);
            if !self.is_host && self.last_coord_offset_version != coord_version {
                self.last_coord_offset_version = coord_version;
                if let Some(world) = self.world.as_ref() {
                    world.clear_client_space();
                    world.invalidate_client_chunk_cache();
                }
                if let Some(r) = self.renderer.as_ref() {
                    r.destroy_all_chunk_buffers();
                }
                // Р ТђРЎРЊРЎв‚¬-Р С–Р ВµР в„–РЎвЂљ Р В¶Р С‘Р Р†РЎвЂРЎвЂљ Р Р† РЎРѓРЎвЂљР В°РЎР‚Р С•Р С Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ РІР‚вЂќ РЎРѓР В±РЎР‚Р В°РЎРѓРЎвЂ№Р Р†Р В°Р ВµР С.
                self.client_chunk_hash_gate.clear();
                // Р СџРЎР‚Р С•РЎРѓР С‘Р С РЎС“ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В° Р Р…Р С•Р Р†РЎвЂ№Р в„– РЎРѓР С—Р В°Р Р†Р Р… Р Р† Р Р…Р С•Р Р†Р С•Р С Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ, Р С‘
                // РЎРѓР В±РЎР‚Р В°РЎРѓРЎвЂ№Р Р†Р В°Р ВµР С РЎС“ РЎвЂ¦Р С•РЎРѓРЎвЂљР В° РЎвЂћР С‘Р Р…Р С–Р ВµРЎР‚Р С—РЎР‚Р С‘Р Р…РЎвЂљ Р’В«РЎС“Р В¶Р Вµ Р Р†РЎРѓРЎвЂ Р С•РЎвЂљР С•РЎРѓР В»Р В°Р Р…Р С•Р’В».
                if let Some(mp) = self.multiplayer.as_mut() {
                    mp.send_spawn_request(local_id);
                }
            }

            // --- Р вЂќРЎР‚Р ВµР Р…Р В°Р В¶ РЎРѓР ВµРЎвЂљР ВµР Р†РЎвЂ№РЎвЂ¦ Р С•РЎвЂЎР ВµРЎР‚Р ВµР Т‘Р ВµР в„– (drain РІвЂ вЂ™ Р С•Р В±РЎР‚Р В°Р В±Р С•РЎвЂљР С”Р В°, РЎвЂЎРЎвЂљР С•Р В±РЎвЂ№ Р Р…Р Вµ
            // Р Т‘Р ВµРЎР‚Р В¶Р В°РЎвЂљРЎРЉ &mut borrow mp Р Р†Р С• Р Р†РЎР‚Р ВµР СРЎРЏ Р Р†РЎвЂ№Р В·Р С•Р Р†Р С•Р Р† &self-Р СР ВµРЎвЂљР С•Р Т‘Р С•Р Р†) ---
            let mut remote_cmds = Vec::new();
            let mut remote_jumps = Vec::new();
            let mut disconnected = Vec::new();
            let mut chats = Vec::new();
            let mut server_configs = Vec::new();
            let mut inventory_snaps = Vec::new();
            let mut item_removes = Vec::new();
            let mut game_mode_sets = Vec::new();
            let mut block_changes = Vec::new();
            let mut item_drops = Vec::new();
            let mut damages = Vec::new();
            let mut deaths = Vec::new();
            let mut respawns = Vec::new();
            let mut server_states = Vec::new();
            let mut player_avatars: Vec<factoryzation_common::networking::PlayerAvatarPacket> = Vec::new();
            if let Some(mp) = self.multiplayer.as_mut() {
                while let Some(a) = mp.try_dequeue_player_avatar() {
                    player_avatars.push(a);
                }
                while let Some(c) = mp.try_dequeue_command() {
                    remote_cmds.push(c);
                }
                while let Some(c) = mp.try_dequeue_jump() {
                    remote_jumps.push(c);
                }
                while let Some(c) = mp.try_dequeue_disconnected_player() {
                    disconnected.push(c);
                }
                while let Some(c) = mp.try_dequeue_chat() {
                    chats.push(c);
                }
                while let Some(c) = mp.try_dequeue_server_config() {
                    server_configs.push(c);
                }
                while let Some(c) = mp.try_dequeue_inventory_snapshot() {
                    inventory_snaps.push(c);
                }
                while let Some(c) = mp.try_dequeue_item_remove() {
                    item_removes.push(c);
                }
                while let Some(c) = mp.try_dequeue_game_mode_set() {
                    game_mode_sets.push(c);
                }
                while let Some(c) = mp.try_dequeue_block_change() {
                    block_changes.push(c);
                }
                while let Some(c) = mp.try_dequeue_item_drop() {
                    item_drops.push(c);
                }
                while let Some(c) = mp.try_dequeue_damage() {
                    damages.push(c);
                }
                while let Some(c) = mp.try_dequeue_death() {
                    deaths.push(c);
                }
                while let Some(c) = mp.try_dequeue_respawn() {
                    respawns.push(c);
                }
                while let Some(c) = mp.try_dequeue_server_state() {
                    server_states.push(c);
                }
            }
            {
                let mut local_dmg = self.incoming_damage_local.lock().unwrap();
                while let Some(d) = local_dmg.pop_front() {
                    damages.push(d);
                }
            }

            for remote_cmd in remote_cmds {
                if !self.known_players.contains(&remote_cmd.player_id) {
                    let remote_spawn = self.get_deterministic_spawn(remote_cmd.player_id);
                    let default_mode = self.server_default_game_mode;
                    self.ecs().create_player(remote_spawn, remote_cmd.player_id, default_mode);
                    if !self.is_host {
                        self.ecs().tag_remote_player(remote_cmd.player_id);
                    }
                    self.known_players.insert(remote_cmd.player_id);
                }
                let mut remote_input = remote_cmd.input;
                remote_input.jump_pressed = false;
                if self.is_host {
                    // Р РЋР вЂўР В Р вЂ™Р вЂўР В  РІР‚вЂќ Р С’Р вЂ™Р СћР С›Р В Р ВР СћР вЂўР Сћ. Р В Р ВµР В¶Р С‘Р С Р С‘Р С–РЎР‚Р С•Р С”Р В° Р В±Р ВµРЎР‚РЎвЂРЎвЂљРЎРѓРЎРЏ Р С‘Р В·
                    // Р РЋР вЂўР В Р вЂ™Р вЂўР В Р СњР С›Р вЂњР С› РЎР‚Р ВµР ВµРЎРѓРЎвЂљРЎР‚Р В°, Р В° Р Р…Р Вµ Р С‘Р В· РЎРѓР В»Р С•Р Р† Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР В°.
                    let server_mode = self.get_player_game_mode(remote_cmd.player_id);
                    let can_fly = Self::allows_flight(server_mode);
                    if !can_fly {
                        remote_input.fly_held = false;
                        remote_input.fly_up_held = false;
                        remote_input.fly_down_held = false;
                    }
                    if !self.ecs().is_player_dead_by_id(remote_cmd.player_id) {
                        self.ecs().set_player_flying_by_id(
                            remote_cmd.player_id,
                            can_fly && remote_input.fly_held,
                        );
                        self.ecs().set_player_no_clip(
                            remote_cmd.player_id,
                            server_mode == GameMode::Spectator,
                        );
                    }
                }
                if !self.ecs().is_player_dead_by_id(remote_cmd.player_id) {
                    self.ecs().set_player_input_by_id(remote_cmd.player_id, remote_input);
                }
            }

            for jump_id in remote_jumps {
                if jump_id != local_id {
                    if !self.known_players.contains(&jump_id) {
                        let remote_spawn = self.get_deterministic_spawn(jump_id);
                        let default_mode = self.server_default_game_mode;
                        self.ecs().create_player(remote_spawn, jump_id, default_mode);
                        if !self.is_host {
                            self.ecs().tag_remote_player(jump_id);
                        }
                        self.known_players.insert(jump_id);
                    }
                    self.pending_remote_jumps.insert(jump_id);
                }
            }

            for left_id in disconnected {
                if left_id != local_id {
                    self.ecs().remove_player(left_id);
                    self.known_players.remove(&left_id);
                    self.player_avatars.remove(&left_id);
                    self.pending_remote_jumps.remove(&left_id);
                    self.last_sent_server_state.remove(left_id);
                    self.server_target_states.remove(&left_id);
                    self.player_game_modes.remove(&left_id);
                    if let Some(a) = self.game_mode_authority.as_mut() {
                        a.remove(left_id);
                    }
                    if let Some(r) = self.shot_resolver.as_mut() {
                        r.remove_player(left_id);
                    }
                    // Р ТђР С•РЎРѓРЎвЂљ: РЎРѓР В±РЎР‚Р В°РЎРѓРЎвЂ№Р Р†Р В°Р ВµР С Р Т‘Р ВµР Т‘РЎС“Р С— РЎвЂЎР В°Р Р…Р С”Р С•Р Р† Р С•РЎвЂљР С”Р В»РЎР‹РЎвЂЎР С‘Р Р†РЎв‚¬Р ВµР С–Р С•РЎРѓРЎРЏ Р С‘Р С–РЎР‚Р С•Р С”Р В°.
                    self.chunk_broadcast.reset_player(left_id);
                }
            }

            for av in player_avatars {
                if av.player_id < 0 {
                    continue;
                }
                let first_seen = !self.player_avatars.contains_key(&av.player_id);
                self.player_avatars.insert(av.player_id, av.avatar.clone());
                // Хост: новый клиент прислал свой аватар — рассылаем новичку
                // (и всем) уже известные аватары, чтобы он увидел остальных.
                if self.is_host && av.player_id != local_id && first_seen {
                    let stored: Vec<(i32, String)> = self
                        .player_avatars
                        .iter()
                        .map(|(id, name)| (*id, name.clone()))
                        .collect();
                    if let Some(mp) = self.multiplayer.as_ref() {
                        for (pid, name) in stored {
                            mp.broadcast_player_avatar(pid, &name);
                        }
                    }
                }
            }

            for chat in chats {
                let name = if chat.player_id == local_id {
                    "You".to_string()
                } else {
                    format!("Player{}", chat.player_id)
                };
                self.chat.add_message(
                    &format!("<{name}> {}", chat.text),
                    Vec3::new(0.6, 0.8, 1.0),
                    self.total_time,
                );
            }

            // Р вЂќР С‘РЎРѓРЎвЂљР В°Р Р…РЎвЂ Р С‘РЎРЏ РЎРѓР С‘Р СРЎС“Р В»РЎРЏРЎвЂ Р С‘Р С‘ РЎРѓ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В°: Р СР С‘РЎР‚ Р С”Р В»Р В°Р СР С—Р С‘РЎвЂљ Р ВµРЎвЂ РЎРѓР Р†Р ВµРЎР‚РЎвЂ¦РЎС“ РЎвЂЎР ВµРЎР‚Р ВµР В·
            // ServerSimulationDistance. Р СћРЎР‚Р В°Р Р†Р В° РІР‚вЂќ Р С—Р С• РЎР‚Р ВµР В°Р В»РЎРЉР Р…Р С•Р СРЎС“ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…Р С•Р СРЎС“
            // РЎР‚Р В°Р Т‘Р С‘РЎС“РЎРѓРЎС“.
            for server_config in server_configs {
                let server_sim = server_config.simulation_distance;
                if !self.is_host && server_sim > 0 {
                    if let Some(world) = self.world.as_ref() {
                        world.set_server_simulation_distance(server_sim);
                        let eff_render =
                            self.game_settings.simulation_distance.min(server_sim);
                        world.set_render_distance(eff_render);
                        if world.simulation_distance() > server_sim {
                            world.set_simulation_distance(server_sim);
                        }
                    }
                    if let Some(r) = self.renderer.as_ref() {
                        if r.grass_distance() > server_sim {
                            r.set_grass_distance(server_sim);
                        }
                    }
                }
                if !self.is_host {
                    // Р РЋРЎвЂљР В°РЎР‚РЎвЂљР С•Р Р†РЎвЂ№Р в„– РЎР‚Р ВµР В¶Р С‘Р С РІР‚вЂќ РЎР‚Р ВµРЎв‚¬Р ВµР Р…Р С‘Р Вµ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В°.
                    self.server_default_game_mode = server_config.default_game_mode;
                    if matches!(
                        self.ui_mode(),
                        UiMode::Playing | UiMode::Chat | UiMode::Inventory
                    ) && self.game_mode != self.server_default_game_mode
                        && !self.player_game_modes.contains_key(&local_id)
                    {
                        self.set_game_mode(self.server_default_game_mode);
                    }
                }
            }

            // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: РЎРѓР С•РЎвЂ¦РЎР‚Р В°Р Р…РЎРЏР ВµР С Р С—РЎР‚Р С‘РЎРѓР В»Р В°Р Р…Р Р…РЎвЂ№Р Вµ РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р С•Р С РЎвЂЎР В°Р Р…Р С”Р С‘.
            self.drain_chunk_data_packets();
            self.process_player_actions();
            self.process_game_mode_requests();
            // Р РЋР ВµРЎР‚Р Р†Р ВµРЎР‚-Р В°Р Р†РЎвЂљР С•РЎР‚Р С‘РЎвЂљР ВµРЎвЂљ Р С‘Р Р…Р Р†Р ВµР Р…РЎвЂљР В°РЎР‚РЎРЏ/Р С—РЎР‚Р ВµР Т‘Р СР ВµРЎвЂљР С•Р Р†.
            self.process_inventory_authority();

            for (snap_player_id, inv_snapshot) in inventory_snaps {
                // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: РЎРѓР Р…Р В°Р С—РЎв‚¬Р С•РЎвЂљ РІР‚вЂќ Р ВµР Т‘Р С‘Р Р…РЎРѓРЎвЂљР Р†Р ВµР Р…Р Р…РЎвЂ№Р в„– Р С‘РЎРѓРЎвЂљР С•РЎвЂЎР Р…Р С‘Р С” Р С‘РЎРѓРЎвЂљР С‘Р Р…РЎвЂ№.
                if !self.is_host && snap_player_id == local_id {
                    if let Some(inventory) = self.inventory.as_mut() {
                        inventory.apply_snapshot(
                            &inv_snapshot.blocks,
                            &inv_snapshot.items,
                            &inv_snapshot.counts,
                            inv_snapshot.held_block,
                            inv_snapshot.held_item,
                            inv_snapshot.held_count,
                        );
                    }
                }
            }

            for removed_net_id in item_removes {
                if !self.is_host {
                    self.destroy_networked_item_entity(removed_net_id);
                }
            }

            for mode_set in game_mode_sets {
                // Р РЋР С—РЎР‚Р В°Р Р†Р С•РЎвЂЎР Р…Р В°РЎРЏ Р С”Р С•Р С—Р С‘РЎРЏ РЎР‚Р ВµР В¶Р С‘Р СР В° (Р Р…Р В° РЎвЂ¦Р С•РЎРѓРЎвЂљР Вµ РЎС“Р В¶Р Вµ Р С—РЎР‚Р С‘Р СР ВµР Р…Р ВµР Р…Р В° Р С‘Р С РЎРѓР В°Р СР С‘Р С).
                self.player_game_modes
                    .insert(mode_set.player_id, mode_set.mode);
                if !self.is_host && mode_set.player_id == local_id {
                    // Р РЋР вЂ™Р С›Р в„ў РЎР‚Р ВµР В¶Р С‘Р С Р С”Р В»Р С‘Р ВµР Р…РЎвЂљ Р С—РЎР‚Р С‘Р СР ВµР Р…РЎРЏР ВµРЎвЂљ Р СћР С›Р вЂєР В¬Р С™Р С› Р С‘Р В· Р В°Р Р†РЎвЂљР С•РЎР‚Р С‘РЎвЂљР ВµРЎвЂљР Р…Р С•Р С–Р С•
                    // Р С—Р В°Р С”Р ВµРЎвЂљР В° РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р В°. /gm РЎС“ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР В° Р В»Р С‘РЎв‚¬РЎРЉ Р С•РЎвЂљР С—РЎР‚Р В°Р Р†Р В»РЎРЏР ВµРЎвЂљ Р С—РЎР‚Р С•РЎРѓРЎРЉР В±РЎС“.
                    self.set_game_mode(mode_set.mode);
                }
            }

            for mut block_change in block_changes {
                if self.is_host {
                    // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ Р С—РЎР‚Р С‘РЎРѓРЎвЂ№Р В»Р В°Р ВµРЎвЂљ BlockChange Р Р† РЎРѓР Р†Р С•РЎвЂР С Р С•Р В±РЎвЂћРЎС“РЎРѓРЎвЂ Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р С•Р С
                    // Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р Вµ РІР‚вЂќ Р С—Р ВµРЎР‚Р ВµР Р†Р С•Р Т‘Р С‘Р С Р Р† РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…Р С•Р Вµ Р Т‘Р С• Р С—РЎР‚Р С•Р Р†Р ВµРЎР‚Р С•Р С”.
                    if let Some(mp) = self.multiplayer.as_mut() {
                        let player_id = block_change.player_id;
                        block_change =
                            mp.unobfuscate_block_change(block_change.clone(), player_id);
                    }
                    // Р ТђР С›Р РЋР Сћ: Р С—РЎР‚Р С‘Р СР ВµР Р…Р С‘РЎвЂљРЎРЉ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљРЎРѓР С”Р С•Р Вµ Р С—РЎР‚Р ВµР Т‘Р В»Р С•Р В¶Р ВµР Р…Р С‘Р Вµ.
                    const MAX_BLOCK_CHANGE_DISTANCE: f32 = 8.0;
                    let min_y = VoxelWorld::MIN_CHUNK_Y * VoxelWorld::CHUNK_SIZE;
                    let max_y = (VoxelWorld::MAX_CHUNK_Y + 1) * VoxelWorld::CHUNK_SIZE;
                    if block_change.y < min_y || block_change.y >= max_y {
                        continue;
                    }
                    // Р вЂР ВµР В»РЎвЂ№Р в„– РЎРѓР С—Р С‘РЎРѓР С•Р С” РЎвЂљР С‘Р С—Р С•Р Р†: Lantern РІР‚вЂќ РЎРѓРЎвЂљР В°РЎР‚РЎв‚¬Р С‘Р в„– Р Р†Р В°Р В»Р С‘Р Т‘Р Р…РЎвЂ№Р в„– id.
                    if (block_change.block as u16) > (BlockId::Wedge as u16) {
                        continue;
                    }
                    // Р В Р ВµР в„–РЎвЂљ-Р В»Р С‘Р СР С‘РЎвЂљ РЎС“Р В¶Р Вµ Р С—РЎР‚Р С•Р Р†Р ВµРЎР‚Р ВµР Р… Р Р…Р В° РЎРѓР ВµРЎвЂљР ВµР Р†Р С•Р С РЎРѓР В»Р С•Р Вµ.
                    if self.ecs().player_exists(block_change.player_id) {
                        let player_pos = self.ecs().get_player_position_by_id(block_change.player_id);
                        let block_center = Vec3::new(
                            block_change.x as f32 + 0.5,
                            block_change.y as f32 + 0.5,
                            block_change.z as f32 + 0.5,
                        );
                        if player_pos.distance(block_center) > MAX_BLOCK_CHANGE_DISTANCE {
                            continue;
                        }
                    }
                    // Р РЋР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…Р В°РЎРЏ Р Р†Р В°Р В»Р С‘Р Т‘Р В°РЎвЂ Р С‘РЎРЏ Р РЋР С›Р РЋР СћР С›Р Р‡Р СњР ВР Р‡ РЎвЂ Р ВµР В»Р С‘.
                    let world = self.world.as_ref().expect("world");
                    let existing = world.get_block(block_change.x, block_change.y, block_change.z);
                    if block_change.is_material {
                        if !BlockClassifier::is_cover_target(existing)
                            || world.get_material(block_change.x, block_change.y, block_change.z)
                                != BlockId::Air
                            || !BlockClassifier::is_cover_material(block_change.block)
                        {
                            continue;
                        }
                    } else if block_change.block == BlockId::Air {
                        if !BlockRegistry::is_breakable(existing) {
                            continue;
                        }
                        // Р С™Р С•РЎР‚Р Р…Р С‘/Р Т‘Р ВµРЎР‚Р ВµР Р†Р С• Р В·Р В°РЎвЂ°Р С‘РЎвЂ°Р ВµР Р…РЎвЂ№ РЎвЂљР В°Р С” Р В¶Р Вµ, Р С”Р В°Р С” Р Р† Action(Break).
                        let mode =
                            self.get_player_game_mode(block_change.player_id);
                        if self.is_block_protected_for_player(
                            existing,
                            block_change.x,
                            block_change.y,
                            block_change.z,
                            mode,
                        ) {
                            continue;
                        }
                    } else {
                        // Р Р€РЎРѓРЎвЂљР В°Р Р…Р С•Р Р†Р С”Р В° Р Р† Р В·Р В°Р СР ВµР Р…РЎРЏР ВµР СРЎС“РЎР‹ Р С”Р В»Р ВµРЎвЂљР С”РЎС“ Р В»Р С‘Р В±Р С• Р Р†Р В°РЎР‚Р С‘Р В°Р Р…РЎвЂљР Р…РЎвЂ№Р в„–
                        // Р В°Р С—Р Т‘Р ВµР в„–РЎвЂљ РЎвЂљР С•Р С–Р С• Р В¶Р Вµ Р В±Р В»Р С•Р С”Р В° (Р Т‘Р Р†Р ВµРЎР‚РЎРЉ).
                        if existing != block_change.block
                            && !BlockClassifier::is_replaceable(existing)
                        {
                            continue;
                        }
                    }
                    self.apply_client_block_change(&block_change);
                    // Р РЋР С—Р С‘РЎРѓР В°Р Р…Р С‘Р Вµ РЎС“РЎРѓРЎвЂљР В°Р Р…Р С•Р Р†Р В»Р ВµР Р…Р Р…Р С•Р С–Р С• Р В±Р В»Р С•Р С”Р В° РІР‚вЂќ Р СћР С›Р вЂєР В¬Р С™Р С› Р В·Р Т‘Р ВµРЎРѓРЎРЉ, Р С—Р С•
                    // Р В°Р Р†РЎвЂљР С•РЎР‚Р С‘РЎвЂљР ВµРЎвЂљР Р…Р С•Р в„– Р С”Р С•Р С—Р С‘Р С‘ Р С‘Р Р…Р Р†Р ВµР Р…РЎвЂљР В°РЎР‚РЎРЏ Р В°Р С”РЎвЂљРЎвЂРЎР‚Р В°.
                    if block_change.consume_slot >= 0
                        && self.ecs().player_exists(block_change.player_id)
                    {
                        if let Some(mut actor_inv) =
                            self.ecs().get_player_inventory_by_id(block_change.player_id)
                        {
                            if !actor_inv.is_creative()
                                && actor_inv.consume_block(block_change.consume_slot as i32)
                            {
                                self.send_player_inventory_snapshot(block_change.player_id);
                            }
                        }
                    }
                    continue;
                }
                // Р С™Р вЂєР ВР вЂўР СњР Сћ: Р С—РЎР‚Р С‘Р СР ВµР Р…Р С‘РЎвЂљРЎРЉ Р В°Р Р†РЎвЂљР С•РЎР‚Р С‘РЎвЂљР ВµРЎвЂљР Р…Р С•Р Вµ Р С‘Р В·Р СР ВµР Р…Р ВµР Р…Р С‘Р Вµ Р С•РЎвЂљ РЎвЂ¦Р С•РЎРѓРЎвЂљР В°.
                self.apply_remote_block_change(&block_change);
            }

            for item_drop in item_drops {
                // Р С™Р В»Р С‘Р ВµР Р…РЎвЂљ: Р В°Р Р†РЎвЂљР С•РЎР‚Р С‘РЎвЂљР ВµРЎвЂљР Р…РЎвЂ№Р в„– РЎРѓР С—Р В°Р Р†Р Р… Р С—РЎР‚Р ВµР Т‘Р СР ВµРЎвЂљР В° Р С•РЎвЂљ РЎвЂ¦Р С•РЎРѓРЎвЂљР В°.
                if self.is_host {
                    continue;
                }
                self.adopt_or_spawn_authoritative_item(&item_drop);
            }

            self.resolve_shots();

            for dmg in damages {
                let health = self.ecs().get_player_health_by_id(dmg.target_id);
                self.ecs()
                    .set_player_health_by_id(dmg.target_id, health - dmg.amount);
                if self.ecs().is_player_dead_by_id(dmg.target_id) && dmg.target_id == local_id {
                    let killer = if dmg.attacker_id == local_id {
                        "yourself".to_string()
                    } else {
                        format!("Player{}", dmg.attacker_id)
                    };
                    self.chat.add_message(
                        &format!("You were killed by {killer}"),
                        Vec3::new(1.0, 0.4, 0.4),
                        self.total_time,
                    );
                }
            }

            for death in deaths {
                if death.player_id == local_id {
                    continue;
                }
                if self.ecs().is_player_dead_by_id(death.player_id) {
                    continue;
                }
                self.ecs().set_player_health_by_id(death.player_id, 0.0);
                let victim = if death.player_id == local_id {
                    "You".to_string()
                } else {
                    format!("Player{}", death.player_id)
                };
                let killer = if death.attacker_id == local_id {
                    "you".to_string()
                } else if death.attacker_id == death.player_id {
                    "themselves".to_string()
                } else {
                    format!("Player{}", death.attacker_id)
                };
                self.chat.add_message(
                    &format!("{victim} was killed by {killer}"),
                    Vec3::new(1.0, 0.4, 0.4),
                    self.total_time,
                );
            }

            for respawn in respawns {
                // Р С›Р В±РЎвЂћРЎС“РЎРѓРЎвЂ Р С‘РЎР‚Р С•Р Р†Р В°Р Р…Р Р…Р С•Р Вµ Р С—РЎР‚Р С•РЎРѓРЎвЂљРЎР‚Р В°Р Р…РЎРѓРЎвЂљР Р†Р С• Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР В°: spawn/respawn
                // Р С—РЎР‚Р С‘РЎвЂ¦Р С•Р Т‘Р С‘РЎвЂљ Р Р€Р вЂ“Р вЂў Р Р† Р Р…Р С•Р Р†РЎвЂ№РЎвЂ¦ Р С”Р С•Р С•РЎР‚Р Т‘Р С‘Р Р…Р В°РЎвЂљР В°РЎвЂ¦.
                self.ecs()
                    .respawn_player(respawn.player_id, respawn.spawn);
            }

            for server_state in server_states {
                for p in server_state.players {
                    if p.player_id == local_id {
                        if self.ecs().is_player_dead() {
                            continue;
                        }
                        // Р СљРЎРЏР С–Р С”Р В°РЎРЏ РЎР‚Р ВµР С”Р С•Р Р…РЎРѓР С‘Р В»РЎРЏРЎвЂ Р С‘РЎРЏ: РЎвЂљР ВµР В»Р ВµР С—Р С•РЎР‚РЎвЂљР С‘РЎР‚РЎС“Р ВµР С, РЎвЂљР С•Р В»РЎРЉР С”Р С• Р ВµРЎРѓР В»Р С‘
                        // РЎР‚Р В°РЎРѓРЎвЂ¦Р С•Р В¶Р Т‘Р ВµР Р…Р С‘Р Вµ Р С—РЎР‚Р ВµР Р†РЎвЂ№РЎРѓР С‘Р В»Р С• Р С—Р С•РЎР‚Р С•Р С– (Р С‘Р Р…Р В°РЎвЂЎР Вµ РЎР‚РЎвЂ№Р Р†Р С”Р С‘ Р С”Р В°Р СР ВµРЎР‚РЎвЂ№).
                        let local_pos = self.ecs().get_player_position();
                        let dist = local_pos.distance(p.position);
                        if dist > Self::RECONCILE_THRESHOLD {
                            self.ecs().set_player_position(local_id, p.position);
                            self.ecs().set_player_velocity(local_id, p.velocity);
                        }
                        continue;
                    }
                    if !self.known_players.contains(&p.player_id) {
                        let default_mode = self.server_default_game_mode;
                        self.ecs().create_player(p.position, p.player_id, default_mode);
                        if !self.is_host {
                            self.ecs().tag_remote_player(p.player_id);
                        }
                        self.known_players.insert(p.player_id);
                    }
                    self.server_target_states.insert(p.player_id, p);
                }
            }
        }

        self.state_sync_timer += frame_dt;
        if self.is_host {
            // Р РЋР ВµРЎР‚Р Р†Р ВµРЎР‚ Р ВµР Т‘Р С‘Р Р…Р С•Р В»Р С‘РЎвЂЎР Р…Р С• Р С•РЎвЂљР Р†Р ВµРЎвЂЎР В°Р ВµРЎвЂљ Р В·Р В° РЎвЂЎР В°Р Р…Р С”Р С‘.
            self.host_broadcast_chunks(frame_dt);
            // Р В РЎР‚Р В°Р В·Р Т‘Р В°РЎвЂРЎвЂљ Р С”Р В»Р С‘Р ВµР Р…РЎвЂљР В°Р С Р В°Р С”РЎвЂљРЎС“Р В°Р В»РЎРЉР Р…РЎС“РЎР‹ Р Т‘Р С‘РЎРѓРЎвЂљР В°Р Р…РЎвЂ Р С‘РЎР‹ РЎРѓР С‘Р СРЎС“Р В»РЎРЏРЎвЂ Р С‘Р С‘.
            self.tick_server_config_broadcast();
        }
        if self.state_sync_timer >= Self::STATE_SYNC_INTERVAL {
            self.state_sync_timer = 0.0;
            if self.is_host {
                let player_list = self.build_server_state_delta();
                if !player_list.is_empty() {
                    if let Some(mp) = self.multiplayer.as_mut() {
                        mp.send_server_state(&ServerStatePacket::new(player_list));
                    }
                }
            }
        }
        if self.is_host {
            self.tick_respawn(frame_dt);
        }
        if self
            .multiplayer
            .as_ref()
            .map(|m| m.host_lost())
            .unwrap_or(false)
        {
            self.return_to_menu_from_disconnect();
        }

        // Р СџР В»Р В°Р Р†Р Р…Р В°РЎРЏ Р С‘Р Р…РЎвЂљР ВµРЎР‚Р С—Р С•Р В»РЎРЏРЎвЂ Р С‘РЎРЏ РЎС“Р Т‘Р В°Р В»РЎвЂР Р…Р Р…РЎвЂ№РЎвЂ¦ Р С‘Р С–РЎР‚Р С•Р С”Р С•Р Р†: Р С”Р В°Р В¶Р Т‘РЎвЂ№Р в„– Р С”Р В°Р Т‘РЎР‚ Р С—Р С•Р Т‘РЎвЂљРЎРЏР С–Р С‘Р Р†Р В°Р ВµР С
        // Р С” Р С—Р С•РЎРѓР В»Р ВµР Т‘Р Р…Р ВµР в„– РЎРѓР ВµРЎР‚Р Р†Р ВµРЎР‚Р Р…Р С•Р в„– Р С—Р С•Р В·Р С‘РЎвЂ Р С‘Р С‘. t = 1 - e^(-rate*dt) Р Т‘Р В°РЎвЂРЎвЂљ
        // РЎвЂћРЎР‚Р ВµР в„–Р СРЎР‚Р ВµР в„–РЎвЂљ-Р Р…Р ВµР В·Р В°Р Р†Р С‘РЎРѓР С‘Р СР С•Р Вµ РЎРѓРЎвЂ¦Р С•Р В¶Р Т‘Р ВµР Р…Р С‘Р Вµ Р В±Р ВµР В· РЎР‚РЎвЂ№Р Р†Р С”Р С•Р Р† Р С—РЎР‚Р С‘ Р С—Р В°Р Т‘Р ВµР Р…Р С‘Р С‘ FPS.
        {
            let t = 1.0 - (-Self::STATE_SYNC_LERP * frame_dt).exp();
            let targets: Vec<(i32, Vec3)> = self
                .server_target_states
                .iter()
                .filter(|(id, _)| **id != local_id && self.known_players.contains(id))
                .map(|(id, s)| (*id, s.position))
                .collect();
            for (id, target) in targets {
                if self.ecs().is_player_dead_by_id(id) {
                    continue;
                }
                let current = self.ecs().get_player_position_by_id(id);
                let new_pos = current.lerp(target, t);
                self.ecs().set_player_position(id, new_pos);
            }
        }

        self.sim_accumulator += frame_dt;
        let max_steps = 240;
        let mut steps = 0;

        // Environment values are derived only from synchronized state
        // (weather + world), so they are identical on every peer.
        let mut wind_vector = if self.weather == WeatherType::SuperRain {
            self.rain_wind
        } else {
            Vec2::ZERO
        };
        if wind_vector != Vec2::ZERO {
            let eye = self.ecs().get_player_eye_position();
            let world = self.world.as_ref().expect("world");
            if world
                .raycast(eye.value, Vec3::Y, 64.0)
                .is_some()
            {
                wind_vector = Vec2::ZERO;
            }
        }
        let move_speed_scale = (if self.weather == WeatherType::Thunder {
            0.8
        } else {
            1.0
        }) * self.player_speed_multiplier;

        while self.sim_accumulator >= Self::FIXED_STEP && steps < max_steps {
            self.sim_accumulator -= Self::FIXED_STEP;

            // Buffer jump requests on the exact tick they are consumed so
            // every peer resolves them deterministically inside the step.
            if self.pending_local_jump {
                let dead = self.is_multiplayer
                    && self.multiplayer.is_some()
                    && self.ecs().is_player_dead();
                if !dead {
                    self.ecs().buffer_jump(local_id);
                }
                self.pending_local_jump = false;
            }
            if !self.pending_remote_jumps.is_empty() {
                let jump_ids: Vec<i32> = self.pending_remote_jumps.iter().copied().collect();
                for jump_id in jump_ids {
                    self.ecs().buffer_jump(jump_id);
                }
                self.pending_remote_jumps.clear();
            }

            self.ecs().update_systems(
                Self::FIXED_STEP,
                self.world.as_ref().expect("world"),
                self.aspect_ratio,
                wind_vector,
                move_speed_scale,
                self.player_speed_multiplier,
            );
            if self.is_host {
                self.record_player_history(self.total_time);
            }
            steps += 1;
        }
        self.profiler
            .mark(&format!("Update.SimSteps({steps})"));

        let player_position = self.ecs().get_player_position();
        let distance_moved = player_position.distance(self.last_speed_pos);
        let instant_speed = if steps > 0 {
            distance_moved / (Self::FIXED_STEP * steps as f32)
        } else {
            self.player_speed
        };
        self.speed_buffer[self.speed_buffer_index] = instant_speed;
        self.speed_buffer_index = (self.speed_buffer_index + 1) % self.speed_buffer.len();
        if self.speed_buffer_index == 0 {
            self.speed_buffer_filled = true;
        }
        let count = if self.speed_buffer_filled {
            self.speed_buffer.len()
        } else {
            self.speed_buffer_index
        };
        let speed_sum: f32 = self.speed_buffer[..count].iter().sum();
        self.player_speed = if count > 0 {
            speed_sum / count as f32
        } else {
            0.0
        };
        self.last_speed_pos = player_position;

        let mut picked_ids = self.collect_picked_net_ids();
        let require_net = self.require_net_id_for_pickup();
        let local_pos = self.ecs().get_player_position();
        {
            let world = self.world.as_ref().expect("world");
            if let (Some(ecs), Some(inv)) = (self.ecs.as_ref(), self.inventory.as_mut()) {
                ecs.update_items(
                    frame_dt,
                    world,
                    local_pos,
                    inv,
                    Some(&mut picked_ids),
                    require_net,
                );
            }
        }
        self.process_picked_items(&picked_ids);
        self.purge_expired_pending_drops();
        self.profiler.mark("Update.Items");

        // --- Р РЋР С•Р В»Р Р…Р ВµРЎвЂЎР Р…РЎвЂ№Р в„– Р С•Р В¶Р С•Р С– Р С•РЎвЂљ Р Р†Р В·Р С–Р В»РЎРЏР Т‘Р В° Р Р† РЎРѓР С•Р В»Р Р…РЎвЂ Р Вµ ---
        let yaw_rad = self.yaw.to_radians();
        let pitch_rad = self.pitch.to_radians();
        let look_dir =
            CameraSyncSystem::orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, Vec3::Y);
        let sun_dot = look_dir.dot(self.sun_dir);
        let eye = self.ecs().get_player_eye_position();
        let world = self.world.as_ref().expect("world");
        let eye_block = world.get_block(
            eye.value.x.floor() as i32,
            eye.value.y.floor() as i32,
            eye.value.z.floor() as i32,
        );
        let eye_in_fluid = BlockClassifier::is_fluid(eye_block);
        let sun_blocked = world.raycast(eye.value, self.sun_dir, 200.0).is_some();
        let sun_up = self.sun_dir.y > 0.05;
        if sun_dot > Self::SUN_GAZE_DOT_THRESHOLD && !eye_in_fluid && !sun_blocked && sun_up {
            let gaze_frac = ((self.sun_dir.y - 0.05) / 0.5).clamp(0.0, 1.0);
            self.sun_exposure = (Self::SUN_MAX_EXPOSURE * gaze_frac)
                .min(self.sun_exposure + Self::SUN_EXPOSURE_RATE * gaze_frac * frame_dt);
            self.total_sun_gaze_time += frame_dt * gaze_frac;
            if self.total_sun_gaze_time < Self::PERMANENT_BURN_SMALL_TIME {
                self.permanent_burn_intensity = 0.0;
            } else if self.total_sun_gaze_time >= Self::PERMANENT_BURN_MAX_TIME {
                self.permanent_burn_intensity = Self::PERMANENT_BURN_MAX;
            } else {
                let burn_progress = (self.total_sun_gaze_time - Self::PERMANENT_BURN_SMALL_TIME)
                    / (Self::PERMANENT_BURN_MAX_TIME - Self::PERMANENT_BURN_SMALL_TIME);
                self.permanent_burn_intensity =
                    Self::PERMANENT_BURN_SMALL + burn_progress * 2.2;
            }
        } else {
            self.sun_exposure *= (-Self::SUN_EXPOSURE_DECAY * frame_dt).exp();
        }

        {
            let world = self.world.as_ref().expect("world");
            let ppos = self.ecs().get_player_position();
            world.update_chunks_around_player_with_look(ppos, look_dir);
            world.update_tree_growth(frame_dt, ppos);
            world.update_block_updates(frame_dt, ppos);
        }
        self.update_pregen_progress();
        self.profiler.mark(&format!(
            "Update.WorldChunks(pending gen {}, mesh {})",
            self.world.as_ref().unwrap().pending_gen_count(),
            self.world.as_ref().unwrap().pending_mesh_count()
        ));

        let prev_falling_count = self
            .falling_tree
            .as_ref()
            .map(|f| f.active_count())
            .unwrap_or(0);
        if let (Some(falling), Some(world)) = (self.falling_tree.as_mut(), self.world.as_ref()) {
            falling.update(frame_dt, world);
        }
        let falling_done = self
            .falling_tree
            .as_ref()
            .map(|f| f.active_count() == 0)
            .unwrap_or(true);
        if prev_falling_count > 0 && falling_done && self.game_mode == GameMode::Survival {
            let remaining_drops = self
                .falling_tree
                .as_mut()
                .map(|f| f.consume_trunk_drops())
                .unwrap_or(0);
            if remaining_drops > 0 {
                let break_pivot = self
                    .falling_tree
                    .as_ref()
                    .map(|f| f.break_pivot())
                    .unwrap_or(Vec3::ZERO);
                let center = break_pivot;
                let mut remaining = remaining_drops;
                while remaining > 0 {
                    let batch_count = remaining.min(64);
                    self.server_spawn_item_drop(BlockId::Wood, center, batch_count);
                    remaining -= batch_count;
                }
            }
        }

        if !is_paused {
            self.process_mining(frame_dt);
            self.update_targeted_block();
            self.update_block_preview();
            self.update_weapon(frame_dt);
            self.update_combat_state(frame_dt);
            BulletHoles::update(frame_dt);
            self.update_portal_cooldown(frame_dt);
            self.check_portal_walkthrough();
            self.process_portal_teleports();
        } else {
            self.clear_block_preview();
        }
        self.profiler.mark("Update.MiningWeaponCombat");

        // Р С™Р В°Р Т‘РЎР‚ РЎвЂћР С‘Р Р…Р В°Р В»Р С‘Р В·Р С‘РЎР‚РЎС“Р ВµРЎвЂљРЎРѓРЎРЏ Р Р† on_render (end_render_frame), РЎвЂЎРЎвЂљР С•Р В±РЎвЂ№
        // РЎРѓР ВµР С”РЎвЂ Р С‘Р С‘ "Render.*" Р С—Р С•Р С—Р В°Р В»Р С‘ Р Р† РЎвЂљР С•РЎвЂљ Р В¶Р Вµ per-frame breakdown.
        if !self.render_frame_open {
            self.profiler.end_frame();
        }
        self.render_frame_open = false;
    }

    pub fn on_close(&mut self) {
        self.restore_from_minimized_throttle();
        self.save_game();
        self.dispose();
    }

    // CPU throttling while minimized: drop update/render to ~1 Hz so a
    // background client does not burn a full core simulating and rendering.
    fn handle_minimized_throttle(&mut self, minimized: bool) {
        if minimized == self.was_minimized {
            return;
        }
        self.was_minimized = minimized;
        if minimized {
            self.minimized_prev_updates_per_second = Self::MINIMIZED_FPS;
            self.minimized_prev_frames_per_second = Self::MINIMIZED_FPS;
            self.minimized_prev_vsync = false;
            self.minimized_prev_loaded = true;
            self.minimized_active = true;
        } else {
            self.restore_from_minimized_throttle();
        }
    }

    fn restore_from_minimized_throttle(&mut self) {
        if !self.minimized_prev_loaded {
            return;
        }
        self.minimized_prev_loaded = false;
        self.minimized_active = false;
    }

    pub fn dispose(&mut self) {
        self.clear_block_preview();
        self.audio = None;
        self.ecs = None;
        self.world = None;
        self.renderer = None;
        self.rain_renderer = None;
        self.weapon_renderer = None;
        self.avatar_renderer = None;
        self.tracer_renderer = None;
        self.dropped_item_renderer = None;
        self.block_model_renderer = None;
        self.portal_renderer = None;
        self.menu = None;
        self.ui_bridge = None;
        self.last_ui_snapshot = None;
        self.ui_ready = false;
        self.ui_meta_sent = false;
        self.ui_dirty = true;
        self.preview_cache = None;
    }

    // ===================== Р вЂ™РЎРѓР С—Р С•Р СР С•Р С–Р В°РЎвЂљР ВµР В»РЎРЉР Р…РЎвЂ№Р Вµ =====================

    pub(crate) fn ecs(&self) -> &WorldFacade {
        self.ecs.as_ref().expect("ECS not initialized")
    }

    pub(crate) fn is_key_pressed(&self, code: KeyCode) -> bool {
        self.keys_down.contains(&code)
    }

    /// WebView-оверлей сейчас перехватывает ввод (меню, инвентарь, чат).
    /// В игровом HUD-режиме WebView видим, но ввод остаётся за winit.
    pub(crate) fn ui_visible(&self) -> bool {
        self.ui_bridge.is_some() && self.ui_mode().is_interactive()
    }

    /// Р вЂќРЎР‚Р ВµР Р…Р В°Р В¶ РЎвЂЎР В°РЎвЂљР С•Р Р† (Р Р†РЎвЂ№Р В·РЎвЂ№Р Р†Р В°Р ВµРЎвЂљРЎРѓРЎРЏ Р С‘ Р С‘Р В· Р С•Р В¶Р С‘Р Т‘Р В°Р Р…Р С‘РЎРЏ Р СР С‘РЎР‚Р В°, Р С‘ Р С‘Р В· Р С•РЎРѓР Р…Р С•Р Р†Р Р…Р С•Р С–Р С• РЎвЂ Р С‘Р С”Р В»Р В°).
    fn drain_chats(&mut self) -> Vec<ChatPacket> {
        let mut out = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(c) = mp.try_dequeue_chat() {
                out.push(c);
            }
        }
        out
    }

    /// Р вЂќР ВµР В»РЎРЉРЎвЂљР В° ServerState: Р С•РЎвЂљР С—РЎР‚Р В°Р Р†Р В»РЎРЏРЎР‹РЎвЂљРЎРѓРЎРЏ РЎвЂљР С•Р В»РЎРЉР С”Р С• Р С‘Р В·Р СР ВµР Р…Р С‘Р Р†РЎв‚¬Р С‘Р ВµРЎРѓРЎРЏ Р С‘Р С–РЎР‚Р С•Р С”Р С‘.
    fn build_server_state_delta(&mut self) -> Vec<ServerPlayerState> {
        let mut player_list = Vec::new();
        let ids: Vec<i32> = self.ecs.as_ref().map(|e| e.player_ids()).unwrap_or_default();
        for id in ids {
            let current = ServerPlayerState::new(
                id,
                self.ecs().get_player_position_by_id(id),
                self.ecs().get_player_velocity(id),
                self.ecs().is_player_grounded(id),
                self.ecs().is_player_dead_by_id(id),
            );
            match self.last_sent_server_state.try_get(id) {
                None => player_list.push(current),
                Some(prev) => {
                    let pos_changed = current.position.distance(prev.position)
                        > Self::STATE_SYNC_POSITION_THRESHOLD;
                    let vel_changed = current.velocity.distance(prev.velocity)
                        > Self::STATE_SYNC_VELOCITY_THRESHOLD;
                    let grounded_changed = current.is_grounded != prev.is_grounded;
                    let dead_changed = current.is_dead != prev.is_dead;
                    if pos_changed || vel_changed || grounded_changed || dead_changed {
                        player_list.push(current);
                    }
                }
            }
            self.last_sent_server_state.set(id, current);
        }
        player_list
    }
}

/// C#: `CollisionSystem.DefaultWidth/DefaultHeight` (const Р Р† C#).
fn collision_default_width() -> f32 {
    0.6
}
fn collision_default_height() -> f32 {
    1.8
}

struct GameApp {
    game: Game,
    last_update: Instant,
    last_minimized_update: Instant,
}

impl ApplicationHandler for GameApp {
    fn resumed(&mut self, event_loop: &ActiveEventLoop) {
        if self.game.window.is_some() {
            return;
        }
        let mut attrs = Window::default_attributes()
            .with_title("Factoryzation")
            .with_inner_size(LogicalSize::new(
                Game::DEFAULT_WINDOW_WIDTH,
                Game::DEFAULT_WINDOW_HEIGHT,
            ))
            .with_transparent(true);
        #[cfg(target_os = "windows")]
        {
            use winit::platform::windows::WindowAttributesExtWindows;
            attrs = attrs.with_clip_children(false);
        }
        let attrs = if self.game.is_fullscreen {
            attrs.with_fullscreen(Some(Fullscreen::Borderless(None)))
        } else {
            attrs
        };
        let window = Arc::new(event_loop.create_window(attrs).expect("window"));
        let size = window.inner_size();
        if size.height > 0 {
            self.game.aspect_ratio = size.width as f32 / size.height as f32;
        }
        self.game.window = Some(window.clone());
        self.game.on_init(&window);
        let now = Instant::now();
        self.last_update = now;
        self.last_minimized_update = now;
    }

    fn window_event(
        &mut self,
        event_loop: &ActiveEventLoop,
        _window_id: WindowId,
        event: WindowEvent,
    ) {
        match event {
            WindowEvent::CloseRequested => {
                self.game.on_close();
                event_loop.exit();
            }
            WindowEvent::Resized(size) => {
                self.game.on_resize(size.width, size.height);
            }
            WindowEvent::KeyboardInput {
                event:
                    winit::event::KeyEvent {
                        state,
                        physical_key: PhysicalKey::Code(code),
                        text,
                        ..
                    },
                ..
            } => {
                if state == ElementState::Pressed {
                    self.game.on_key_down(code);
                    if let Some(t) = text {
                        if let Some(c) = t.chars().next() {
                            self.game.on_key_char(c);
                        }
                    }
                } else {
                    self.game.on_key_up(code);
                }
            }
            WindowEvent::MouseInput { state, button, .. } => {
                if state == ElementState::Pressed {
                    self.game.on_mouse_down(button);
                } else {
                    self.game.on_mouse_up(button);
                }
            }
            WindowEvent::CursorMoved { position, .. } => {
                self.game.on_mouse_move(position.x as f32, position.y as f32);
            }
            WindowEvent::MouseWheel { delta, .. } => {
                let y = match delta {
                    MouseScrollDelta::LineDelta(_, y) => y,
                    MouseScrollDelta::PixelDelta(p) => p.y as f32 / 50.0,
                };
                self.game.on_mouse_scroll(y);
            }
            WindowEvent::RedrawRequested => {
                let dt = self.game.last_frame_dt;
                self.game.on_render(dt);
            }
            WindowEvent::Occluded(true) => {
                self.game.handle_minimized_throttle(true);
            }
            WindowEvent::Occluded(false) => {
                self.game.handle_minimized_throttle(false);
            }
            WindowEvent::Focused(false) => {
                // WebView-оверлей (инвентарь/меню) забирает фокус у дочернего
                // окна, но игра продолжает работать на фоне. Троттлим только
                // при реальной свёрнутости окна, а не при потере фокуса.
                let minimized = self
                    .game
                    .window
                    .as_ref()
                    .is_some_and(|w| w.is_minimized() == Some(true));
                if minimized {
                    self.game.handle_minimized_throttle(true);
                }
            }
            WindowEvent::Focused(true) => {
                self.game.handle_minimized_throttle(false);
            }
            _ => {}
        }
    }

    fn device_event(
        &mut self,
        _event_loop: &ActiveEventLoop,
        _device_id: DeviceId,
        event: DeviceEvent,
    ) {
        if let DeviceEvent::MouseMotion { delta } = event {
            self.game
                .on_raw_mouse_motion(delta.0 as f32, delta.1 as f32);
        }
    }

    fn about_to_wait(&mut self, event_loop: &ActiveEventLoop) {
        event_loop.set_control_flow(ControlFlow::Poll);
        if self.game.quit_requested {
            self.game.on_close();
            event_loop.exit();
            return;
        }
        let now = Instant::now();
        if self.game.minimized_active
            && now.duration_since(self.last_minimized_update)
                < Duration::from_secs_f64(1.0 / Game::MINIMIZED_FPS)
        {
            return;
        }
        self.last_minimized_update = now;
        let dt = now.duration_since(self.last_update).as_secs_f64();
        self.last_update = now;
        self.game.on_update(dt);
        if let Some(window) = self.game.window.as_ref() {
            window.request_redraw();
        }
    }
}