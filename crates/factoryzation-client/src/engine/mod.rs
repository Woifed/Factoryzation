//! Игровой слой клиента: цикл Game (partial-файлы), рендереры, HUD, меню.

// --- Игровой цикл (partial'ы Game) ---
pub mod game;
pub mod game_chunks;
pub mod game_chat;
pub mod game_combat_mining;
pub mod game_input;
pub mod game_inventory;
pub mod game_inventory_net;
pub mod game_mining;
pub mod game_multiplayer;
pub mod game_portal_gun;
pub mod game_render;
pub mod game_weather;

// --- Рендереры/шейдеры ---
pub mod afterimage_renderer;
pub mod afterimage_shader;
pub mod block_highlight_renderer;
pub mod block_preview_renderer;
pub mod block_preview_shader;
pub mod bullet_holes;
pub mod chunk_renderer;
pub mod crosshair_renderer;
pub mod crosshair_shader;
pub mod crystal_block_baker;
pub mod dropped_item_batch_renderer;
pub mod entity_trail_field;
pub mod falling_block_renderer;
pub mod gl_renderer;
pub mod grass_renderer;
pub mod grass_shader;
pub mod highlight_shader;
pub mod mesh_builder;
pub mod player_shader;
pub mod player_wireframe_renderer;
pub mod rain_renderer;
pub mod sky_math;
pub mod sun_renderer;
pub mod sun_shader;
pub mod world_preview;
pub mod world_shader;

// --- HUD / меню / редактор ---
pub mod hud_renderer;
pub mod hud_renderer_chat;
pub mod hud_renderer_hotbar;
pub mod hud_renderer_icons;
pub mod hud_renderer_inventory;
pub mod menu_ui;
pub mod menu_ui_create_world;
pub mod menu_ui_multiplayer;
pub mod menu_ui_pause;
pub mod menu_ui_widgets;
pub mod menu_ui_world_select;
pub mod spray_editor;

// ============ Плоский реэкспорт `crate::engine::*` ============
// Partial-файлы импортируют соседей как `super::X` / `crate::engine::X`
// (в C# — общие using'и одного namespace).

pub use game::{Game, WeatherType};
pub use game_weather::WeatherManager;
pub use hud_renderer::HudRenderer;
pub use menu_ui::MenuUI;

// --- Рендереры и шейдеры ---
pub use afterimage_renderer::AfterimageRenderer;
pub use block_highlight_renderer::BlockHighlightRenderer;
pub use block_preview_renderer::BlockPreviewRenderer;
pub use block_preview_shader::BlockPreviewShader;
pub use bullet_holes::BulletHoles;
pub use chunk_renderer::ChunkRenderer;
pub use crosshair_renderer::CrosshairRenderer;
pub use crosshair_shader::CrosshairShader;
pub use crystal_block_baker::CrystalBlockBaker;
pub use dropped_item_batch_renderer::DroppedItemBatchRenderer;
pub use entity_trail_field::{EntityTrailEntry, EntityTrailField};
pub use falling_block_renderer::{FallingBlockRender, FallingBlockRenderer};
pub use gl_renderer::GlRenderer;
pub use grass_renderer::GrassRenderer;
pub use grass_shader::{GrassParams, GrassShader};
pub use highlight_shader::HighlightShader;
pub use player_shader::PlayerShader;
pub use player_wireframe_renderer::PlayerWireframeRenderer;
pub use rain_renderer::RainRenderer;
pub use sky_math::SkyMath;
pub use sun_renderer::SunRenderer;
pub use sun_shader::SunShader;
pub use world_preview::WorldPreview;
pub use world_shader::WorldShader;

// --- Общие engine-типы (factoryzation-engine) и контент (factoryzation-game) ---
pub use factoryzation_engine::rendering::text_helper;
pub use factoryzation_engine::rendering::texture_atlas::TextureAtlas;
pub mod shared_text;
pub use shared_text::SharedText;
pub use factoryzation_engine::rendering::TextRenderer;
pub use factoryzation_game::content::ChatMessage;

// --- Модели (crate::models) ---
pub use crate::models::{
    BlockModelRenderer, DroppedItemRenderer, PortalRenderer, TracerRenderer, WeaponRenderer,
};

// --- Внутренние элементы, к которым partial'ы обращаются как `super::X` ---
pub(crate) use game::Rng;
pub(crate) use hud_renderer::{HOTBAR_SIZE, OPEN_STORAGE_TOP_Y};
pub(crate) use menu_ui::{
    create_world_layout, CONFIRM_BTN_H, CONFIRM_BTN_W, CONFIRM_BTN_Y, CONFIRM_CANCEL_BTN_X,
    CONFIRM_DEL_BTN_X, CONFIRM_PANEL_H, CONFIRM_PANEL_W, CONFIRM_PANEL_X, CONFIRM_PANEL_Y,
    SLIDER_MAX_CAVE, SLIDER_MAX_FREQ, SLIDER_MAX_HEIGHT, SLIDER_MAX_LACUNARITY,
    SLIDER_MAX_OCTAVES, SLIDER_MAX_PERSISTENCE, SLIDER_MAX_SEA_LEVEL, SLIDER_MIN_CAVE,
    SLIDER_MIN_FREQ, SLIDER_MIN_HEIGHT, SLIDER_MIN_LACUNARITY, SLIDER_MIN_OCTAVES,
    SLIDER_MIN_PERSISTENCE, SLIDER_MIN_SEA_LEVEL, WORLD_LIST_DEL_BTN_H, WORLD_LIST_DEL_BTN_W,
    WORLD_LIST_DEL_BTN_X, WORLD_LIST_DEL_BTN_Y_OFF, WORLD_LIST_MAX_VISIBLE, WORLD_LIST_ROW_H,
    WORLD_LIST_W, WORLD_LIST_X,
};
