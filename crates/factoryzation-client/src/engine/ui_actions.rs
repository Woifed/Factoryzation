#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Мост между JSON-состоянием React и авторитетной игровой логикой Rust.
// `build_ui_snapshot` собирает полный снапшот экрана, `process_ui` разбирает
// действия из IPC, `sync_ui` управляет видимостью WebView и sends changes.

use std::io::Cursor;

use base64::Engine as _;
use serde_json::{Value, json};

use factoryzation_common::items::{ItemId, ItemRegistry, Storage, StorageKind};
use factoryzation_common::world::BlockRegistry;
use factoryzation_engine::modding::ModState;
use factoryzation_game::content::{ChatCommands, GameMode, GameSettings};

use crate::engine::game_inventory::StorageTarget;
use crate::engine::ui_state::{UiAction, UiMode};
use crate::engine::menu_ui::{
    SLIDER_MAX_CAVE, SLIDER_MAX_FREQ, SLIDER_MAX_HEIGHT, SLIDER_MAX_LACUNARITY,
    SLIDER_MAX_OCTAVES, SLIDER_MAX_PERSISTENCE, SLIDER_MAX_SEA_LEVEL, SLIDER_MIN_CAVE,
    SLIDER_MIN_FREQ, SLIDER_MIN_HEIGHT, SLIDER_MIN_LACUNARITY, SLIDER_MIN_OCTAVES,
    SLIDER_MIN_PERSISTENCE, SLIDER_MIN_SEA_LEVEL,
};
use crate::engine::world_preview::WorldPreview;
use crate::engine::{Game, GlRenderer};

/// Метаданные атласа и реестров, передаваемые React один раз при инициализации.
pub struct UiMeta {
    pub json: Value,
}

pub fn build_ui_meta(renderer: &GlRenderer) -> UiMeta {
    let (tile_size, columns, rows) = renderer
        .atlas_png()
        .map(|(_, t, c, r)| (t, c, r))
        .unwrap_or((16, 3, 7));

    let blocks: Vec<Value> = BlockRegistry::get_all_block_ids()
        .into_iter()
        .filter(|id| *id != factoryzation_common::world::BlockId::Air)
        .map(|id| {
            let data = BlockRegistry::get(id);
            json!({
                "id": id.as_u16(),
                "name": data.name,
                "top_tex": data.top_tex,
                "side_tex": data.side_tex,
                "bottom_tex": data.bottom_tex,
                "size": data.size,
                "scale_width_only": data.scale_width_only,
                "trunk": factoryzation_common::world::BlockClassifier::is_trunk(id),
            })
        })
        .collect();

    let items: Vec<Value> = ItemRegistry::all_items()
        .into_iter()
        .map(|data| {
            json!({
                "id": data.id as u16,
                "name": data.name,
                "icon": item_icon(data.id),
            })
        })
        .collect();

    let json = json!({
        "atlas": {
            "url": "/atlas.png",
            "tile_size": tile_size,
            "columns": columns,
            "rows": rows,
        },
        "blocks": blocks,
        "items": items,
        "slider_ranges": [
            [SLIDER_MIN_FREQ, SLIDER_MAX_FREQ],
            [SLIDER_MIN_HEIGHT, SLIDER_MAX_HEIGHT],
            [SLIDER_MIN_CAVE, SLIDER_MAX_CAVE],
            [SLIDER_MIN_PERSISTENCE, SLIDER_MAX_PERSISTENCE],
            [SLIDER_MIN_LACUNARITY, SLIDER_MAX_LACUNARITY],
            [SLIDER_MIN_SEA_LEVEL, SLIDER_MAX_SEA_LEVEL],
            [SLIDER_MIN_OCTAVES, SLIDER_MAX_OCTAVES],
        ],
    });
    UiMeta { json }
}

fn item_icon(id: ItemId) -> &'static str {
    match id {
        ItemId::MP5 => "MP5",
        ItemId::Spear => "SPEAR",
        ItemId::PortalGun => "PORTAL",
        _ => "?",
    }
}

fn storage_json(storage: &Storage) -> Value {
    let slots: Vec<Value> = (0..storage.size())
        .map(|i| {
            json!({
                "block": storage.get_block(i).as_u16(),
                "item": storage.get_item(i) as u16,
                "count": storage.get_count(i),
            })
        })
        .collect();
    json!({
        "id": storage.id(),
        "kind": format!("{:?}", storage.kind()),
        "title": storage.title(),
        "rows": storage.rows(),
        "cols": storage.cols(),
        "size": storage.size(),
        "read_only": storage.is_read_only(),
        "slots": slots,
    })
}

/// Текстовый ключ всех параметров превью: позволяет не перекодировать PNG
/// каждый кадр, даже если `dirty` уже сброшен.
fn preview_key(p: &WorldPreview) -> String {
    format!(
        "{}|{}|{}|{}|{}|{}|{}|{}",
        p.frequency,
        p.height,
        p.cave_threshold as f64,
        p.octaves,
        p.persistence,
        p.lacunarity,
        p.seed,
        p.sea_level
    )
}

fn encode_preview_png(p: &WorldPreview) -> Option<String> {
    let img = image::RgbaImage::from_raw(
        WorldPreview::PREVIEW_SIZE as u32,
        WorldPreview::PREVIEW_SIZE as u32,
        p.pixels().to_vec(),
    )?;
    let mut cursor = Cursor::new(Vec::new());
    img.write_to(&mut cursor, image::ImageFormat::Png).ok()?;
    Some(format!(
        "data:image/png;base64,{}",
        base64::engine::general_purpose::STANDARD.encode(cursor.into_inner())
    ))
}

/// Данные экрана Mods: реестр загруженных модов + ошибки нефатальных модов.
/// Собирается только при `UiMode::Mods` — в обычном снапшоте не нужен.
fn mods_json(game: &Game) -> Value {
    let mods: Vec<Value> = game
        .mods
        .list()
        .into_iter()
        .map(|m| {
            let state = m.mod_id().ok().and_then(|id| game.mods.state(&id));
            let state_str = match state {
                Some(ModState::Failed(reason)) => format!("Failed: {reason}"),
                Some(s) => format!("{s:?}"),
                None => "Unknown".to_string(),
            };
            json!({
                "id": m.id,
                "name": m.name,
                "version": m.version,
                "author": m.author,
                "description": m.description,
                "side": m.side.as_str(),
                "state": state_str,
                "dependencies": m.dependencies,
            })
        })
        .collect();
    let errors: Vec<String> = game
        .mods
        .errors()
        .iter()
        .map(|e| e.to_string())
        .collect();
    json!({ "mods": mods, "errors": errors })
}

/// Доступные аватары: все `.bbmodel` из каталогов `Avatars/` во всех
/// ресурсных корнях (рядом с exe, dist-rust, корень проекта).
fn available_avatars() -> Vec<String> {
    let mut names = std::collections::BTreeSet::new();
    for dir in factoryzation_engine::ResourceLocator::try_resolve_all("Avatars") {
        let Ok(entries) = std::fs::read_dir(&dir) else {
            continue;
        };
        for entry in entries.flatten() {
            let path = entry.path();
            if path
                .extension()
                .and_then(|e| e.to_str())
                .map(|e| e.eq_ignore_ascii_case("bbmodel"))
                .unwrap_or(false)
            {
                if let Some(name) = path.file_name().and_then(|n| n.to_str()) {
                    names.insert(name.to_string());
                }
            }
        }
    }
    names.into_iter().collect()
}

/// Данные экрана Avatar: список доступных моделей и выбранная.
fn avatars_json(game: &Game) -> Value {
    let mut available = available_avatars();
    let selected = game.game_settings.avatar.clone();
    if !selected.is_empty() && !available.iter().any(|n| n == &selected) {
        available.push(selected.clone());
    }
    json!({ "available": available, "selected": selected })
}

/// Собрать JSON-снапшот текущего состояния для React.
/// `include_meta` добавляет крупный статический блок метаданных (атлас/блоки)
/// только по запросу страницы (`ui_ready`) или при первом показе, чтобы не
/// гонять его через evaluate_script каждый кадр.
pub fn build_ui_snapshot(game: &mut Game, include_meta: bool) -> String {
    let mode = game.ui_mode();
    let state = format!("{:?}", mode.screen_game_state());

    let mut snapshot = json!({
        "screen": state,
        "inventory_open": mode.inventory_open(),
        // Открытые панели модов (массив {mod, id, title, width, widgets}).
        "mod_gui": game.mod_gui.snapshot(),
        // UI-скрипты модов из манифестов: React подгружает их один раз.
        "mod_ui_scripts": game
            .mods
            .ui_scripts()
            .into_iter()
            .map(|(id, path)| json!({ "mod": id, "url": format!("/mod/{id}/{path}") }))
            .collect::<Vec<_>>(),
    });
    if include_meta {
        snapshot["meta"] = game.ui_meta.clone().unwrap_or(Value::Null);
    }

    if let Some(menu) = game.menu.as_mut() {
        let world_select = json!({
            "worlds": menu.saved_world_names,
            "scroll": menu.world_list_scroll,
            "max_visible": 10,
            "confirm_delete": menu.confirm_delete_world,
            "status": menu.world_list_status,
        });
        let mut preview_url: Option<String> = None;
        if mode == UiMode::CreateWorld {
            menu.preview.regenerate_if_needed();
            let key = preview_key(&menu.preview);
            let refresh = game
                .preview_cache
                .as_ref()
                .map(|(k, _)| k != &key)
                .unwrap_or(true);
            if refresh {
                if let Some(data_url) = encode_preview_png(&menu.preview) {
                    game.preview_cache = Some((key, data_url));
                }
            }
            preview_url = game.preview_cache.as_ref().map(|(_, url)| url.clone());
        }
        let create_world = json!({
            "name": menu.name_input,
            "seed": menu.seed_input,
            "mode": format!("{:?}", menu.selected_game_mode),
            "sliders": [
                menu.gen_frequency(),
                menu.gen_height(),
                menu.gen_cave_scale,
                menu.gen_persistence(),
                menu.gen_lacunarity(),
                menu.gen_sea_level() as f32,
                menu.gen_octaves() as f32,
            ],
            "preview": preview_url,
        });
        let multiplayer = json!({
            "ip": menu.connect_ip,
            "port": menu.connect_port,
            "status": menu.multiplayer_status,
        });
        snapshot["world_select"] = world_select;
        snapshot["create_world"] = create_world;
        snapshot["multiplayer"] = multiplayer;
        snapshot["settings"] = settings_json(&game.game_settings);
        snapshot["avatars"] = avatars_json(game);
    }

    if mode == UiMode::Mods {
        snapshot["mods"] = mods_json(game);
    }

    if let Some(inv) = game.inventory.as_ref() {
        let held = json!({
            "block": inv.held_block().as_u16(),
            "item": inv.held_item() as u16,
            "count": inv.held_count(),
        });
        snapshot["inventory"] = json!({
            "selected_slot": game.selected_slot,
            "open_scroll_offset": game.open_scroll_offset,
            "creative": inv.is_creative(),
            "held": held,
            "player": storage_json(inv.grid()),
            "open": game.open_storage.as_ref().map(storage_json),
            "dragging": game.is_dragging,
            "drag_slots": game.drag_slots,
            "drag_storage": game.drag_storage.as_ref().map(|s| match s.kind() {
                StorageKind::Player => "player",
                StorageKind::Creative | StorageKind::Chest => "open",
            }),
            "hover": game.hover_slot.as_ref().map(|(s, slot)| json!({
                "storage": s.as_str(),
                "slot": slot,
            })),
        });
    }

    // Логический размер окна в CSS-пикселях (WebView2 масштабирует физический
    // размер по DPI) — нужен React-HUD для точной раскладки в NDC-координатах.
    let (phys_w, phys_h) = game.window_size();
    let scale = game
        .window
        .as_ref()
        .map(|w| w.scale_factor())
        .unwrap_or(1.0) as f32;
    let vw = phys_w as f32 / scale.max(0.01);
    let vh = phys_h as f32 / scale.max(0.01);
    snapshot["viewport"] = json!({ "width": vw, "height": vh });

    // HUD: хотбар, чат и прогресс добычи (рендерятся React в WebView).
    let hotbar_slots: Vec<Value> = match game.inventory.as_ref() {
        Some(inv) => {
            let blocks = inv.get_hotbar_blocks();
            let items = inv.get_hotbar_items();
            let counts = inv.get_hotbar_counts();
            (0..Game::HOTBAR_SIZE)
                .map(|i| {
                    json!({
                        "block": blocks.get(i).copied().unwrap_or(factoryzation_common::world::BlockId::Air).as_u16(),
                        "item": items.get(i).copied().unwrap_or(ItemId::None) as u16,
                        "count": counts.get(i).copied().unwrap_or(0),
                    })
                })
                .collect()
        }
        None => Vec::new(),
    };

    let chat_open = mode == UiMode::Chat;
    let chat_input = game.chat.input();
    let suggestions: Vec<String> = if chat_open && chat_input.starts_with('/') {
        ChatCommands::get_suggestions(&chat_input)
    } else {
        Vec::new()
    };
    let selected_suggestion = if suggestions.is_empty() {
        0
    } else {
        game.chat_suggestion_index
            .clamp(0, suggestions.len() as i32 - 1) as usize
    };
    let messages = game.chat.messages();
    let visible_from = messages.len().saturating_sub(12);
    let chat_messages: Vec<Value> = messages[visible_from..]
        .iter()
        .map(|m| {
            json!({
                "text": m.text,
                "color": [m.color.x, m.color.y, m.color.z],
                "time": m.time,
            })
        })
        .collect();

    let (mining_time, mining_progress) = match (
        game.mining_target,
        game.world.as_ref(),
        game.ecs.as_ref(),
    ) {
        (Some(t), Some(world), Some(ecs)) => {
            let time = if game.game_mode != GameMode::Creative {
                world.get_block_mining_time(
                    t.x,
                    t.y,
                    t.z,
                    ecs.get_player_tool_speed_multiplier(),
                )
            } else {
                0.01
            };
            (time, game.mining_progress)
        }
        _ => (0.0, 0.0),
    };

    // Отладочный оверлей (show_fps): рендерит React, данные кладём сюда.
    let fps_overlay = if game.show_fps {
        match (game.ecs.as_ref(), game.world.as_ref()) {
            (Some(ecs), Some(world)) => {
                let p = ecs.get_player_position();
                json!({
                    "fps": game.current_fps,
                    "x": p.x,
                    "y": p.y,
                    "z": p.z,
                    "speed": game.player_speed,
                    "chunks": world.loaded_chunk_count() as i32,
                    "time": game.day_time,
                })
            }
            _ => Value::Null,
        }
    } else {
        Value::Null
    };

    snapshot["hud"] = json!({
        "chat": {
            "open": chat_open,
            "input": chat_input,
            "messages": chat_messages,
            "suggestions": suggestions,
            "selected_index": selected_suggestion,
            "game_time": game.total_time,
        },
        "hotbar": {
            "selected_slot": game.selected_slot,
            "slots": hotbar_slots,
            "mining_progress": mining_progress,
            "mining_time": mining_time,
        },
        "fps": fps_overlay,
    });

    snapshot.to_string()
}

fn settings_json(s: &GameSettings) -> Value {
    json!({
        "vsync": s.vsync,
        "fov": s.fov,
        "simulation_distance": s.simulation_distance,
        "mouse_sensitivity": s.mouse_sensitivity,
        "master_volume": s.master_volume,
        "grass_distance": s.grass_distance,
        "lod_distance": s.lod_distance,
        "world_saturation": s.world_saturation,
        "avatar": s.avatar,
    })
}

fn str_field<'a>(v: &'a Value, key: &str) -> Option<&'a str> {
    v.get(key).and_then(|x| x.as_str())
}

fn f32_field(v: &Value, key: &str) -> Option<f32> {
    v.get(key).and_then(|x| x.as_f64()).map(|x| x as f32)
}

fn i32_field(v: &Value, key: &str) -> Option<i32> {
    v.get(key).and_then(|x| x.as_i64()).map(|x| x as i32)
}

fn bool_field(v: &Value, key: &str) -> Option<bool> {
    v.get(key).and_then(|x| x.as_bool())
}

/// Общая обработка Escape: и из React (IPC), и из winit-ввода, чтобы клавиша
/// работала даже если WebView не получил фокус клавиатуры.
pub(crate) fn handle_escape(game: &mut Game) {
    // Одно нажатие Escape может прийти и из winit, и из WebView (React IPC).
    // Обрабатываем только первое событие, иначе пауза тут же снимается вторым.
    let now = game.total_time;
    if now - game.last_escape_action_time < 0.2 {
        return;
    }
    game.last_escape_action_time = now;

    // Открытый диалог подтверждения удаления перехватывает Escape.
    if game.ui_mode() == UiMode::WorldSelect {
        if let Some(menu) = game.menu.as_mut() {
            if menu.cancel_pending_delete() {
                game.ui_dirty = true;
                return;
            }
        }
    }

    // Escape в оверлее GUI модов закрывает все открытые панели; когда
    // панелей не остаётся, auto-switch в `sync_ui` возвращает Playing.
    if game.ui_mode() == UiMode::ModGui {
        game.mod_gui.close_all();
        game.ui_dirty = true;
        return;
    }

    game.send_ui_action(UiAction::Escape);
}

/// Разобрать и исполнить все накопленные IPC-действия от React.
pub fn process_ui(game: &mut Game) {
    let Some(bridge) = game.ui_bridge.as_ref() else {
        return;
    };
    let messages = bridge.drain_ipc();
    if !messages.is_empty() {
        game.ui_dirty = true;
    }
    for msg in messages {
        let Ok(action) = serde_json::from_str::<Value>(&msg) else {
            continue;
        };
        let Some(kind) = str_field(&action, "type") else {
            continue;
        };
        apply_action(game, kind, &action);
    }
}

fn apply_action(game: &mut Game, kind: &str, a: &Value) {
    let mode = game.ui_mode();
    match kind {
        // React сообщает, что страница загружена и готова принимать состояние.
        "ui_ready" => {
            game.ui_ready = true;
            game.ui_meta_sent = false;
            game.last_ui_snapshot = None;
            game.ui_dirty = true;
        }
        // ===================== Общие переходы =====================
        "escape" => handle_escape(game),
        // Действие пользователя с панелью мода → моду (drain в его tick).
        "mod_gui_action" => {
            let Some(mod_id) = str_field(a, "mod") else {
                return;
            };
            let Some(panel) = str_field(a, "panel") else {
                return;
            };
            let Some(action) = str_field(a, "action") else {
                return;
            };
            let value = a.get("value").cloned().unwrap_or(Value::Null);
            game.mod_gui.push_action(mod_id, panel, action, value);
            game.ui_dirty = true;
        }
        // Закрытие панели крестиком из React.
        "mod_gui_close" => {
            let Some(mod_id) = str_field(a, "mod") else {
                return;
            };
            let Some(panel) = str_field(a, "panel") else {
                return;
            };
            game.mod_gui.close(mod_id, panel);
            game.ui_dirty = true;
        }
        "play" | "open_world_select" => {
            if mode == UiMode::MainMenu {
                if let Some(menu) = game.menu.as_mut() {
                    menu.refresh_saved_worlds();
                }
                game.send_ui_action(UiAction::Play);
            }
        }
        "open_create_world" => {
            if mode == UiMode::WorldSelect {
                game.send_ui_action(UiAction::OpenCreateWorld);
            }
        }
        "open_multiplayer" => {
            if mode == UiMode::MainMenu {
                game.send_ui_action(UiAction::OpenMultiplayer);
            }
        }
        "open_mods" => {
            if mode == UiMode::MainMenu {
                game.send_ui_action(UiAction::OpenMods);
            }
        }
        "open_avatars" => {
            if mode == UiMode::MainMenu {
                game.send_ui_action(UiAction::OpenAvatars);
            }
        }
        "select_avatar" => {
            if mode == UiMode::Avatars {
                if let Some(name) = str_field(a, "name") {
                    if available_avatars().iter().any(|n| n == name) {
                        game.game_settings.avatar = name.to_string();
                        game.game_settings.save();
                        if let Some(menu) = game.menu.as_mut() {
                            menu.settings.avatar = name.to_string();
                        }
                        game.ui_dirty = true;
                    }
                }
            }
        }
        "back" => {
            if matches!(
                mode,
                UiMode::WorldSelect
                    | UiMode::CreateWorld
                    | UiMode::MultiplayerConnect
                    | UiMode::Mods
                    | UiMode::Avatars
                    | UiMode::Settings
            ) {
                game.send_ui_action(UiAction::Back);
            }
        }
        "quit" => game.quit_requested = true,
        "resume" => {
            if mode == UiMode::Paused {
                game.send_ui_action(UiAction::Resume);
            }
        }
        "exit_to_menu" => {
            if matches!(mode, UiMode::Paused | UiMode::Settings) {
                game.save_game();
                if let Some(audio) = game.audio.as_mut() {
                    audio.stop_playlist();
                }
                game.send_ui_action(UiAction::ExitToMenu);
            }
        }
        "open_settings" => {
            if mode == UiMode::Paused {
                game.send_ui_action(UiAction::OpenSettings);
            }
        }
        "toggle_fullscreen" => game.toggle_fullscreen(),

        // ===================== Выбор мира =====================
        "select_world" => {
            if mode == UiMode::WorldSelect {
                let delete_pending = game
                    .menu
                    .as_ref()
                    .and_then(|m| m.confirm_delete_world.as_ref())
                    .is_some();
                if !delete_pending {
                    if let Some(name) = str_field(a, "name") {
                        game.load_game(name);
                    }
                }
            }
        }
        "delete_ask" => {
            if mode == UiMode::WorldSelect {
                if let Some(name) = str_field(a, "name") {
                    if let Some(menu) = game.menu.as_mut() {
                        menu.confirm_delete_world = Some(name.to_string());
                    }
                }
            }
        }
        "delete_cancel" => {
            if mode == UiMode::WorldSelect {
                if let Some(menu) = game.menu.as_mut() {
                    menu.cancel_pending_delete();
                }
            }
        }
        "delete_confirm" => {
            if mode == UiMode::WorldSelect {
                if let Some(menu) = game.menu.as_mut() {
                    menu.confirm_delete_world();
                }
            }
        }
        "refresh_worlds" => {
            if mode == UiMode::WorldSelect {
                if let Some(menu) = game.menu.as_mut() {
                    menu.refresh_saved_worlds();
                }
            }
        }
        "world_scroll" => {
            if mode == UiMode::WorldSelect {
                if let Some(delta) = f32_field(a, "delta") {
                    if let Some(menu) = game.menu.as_mut() {
                        if menu.confirm_delete_world.is_none() {
                            let max = (menu.saved_world_names.len() as i32 - 10).max(0);
                            menu.world_list_scroll =
                                (menu.world_list_scroll - delta.signum() as i32).clamp(0, max);
                        }
                    }
                }
            }
        }

        // ===================== Создание мира =====================
        "set_name" => {
            if mode == UiMode::CreateWorld {
                if let Some(value) = str_field(a, "value") {
                    if let Some(menu) = game.menu.as_mut() {
                        let filtered: String = value.chars().take(24).collect();
                        menu.name_input = filtered;
                        menu.apply_name_input();
                    }
                }
            }
        }
        "set_seed" => {
            if mode == UiMode::CreateWorld {
                if let Some(value) = str_field(a, "value") {
                    if let Some(menu) = game.menu.as_mut() {
                        let filtered: String = value
                            .chars()
                            .filter(|c| c.is_ascii_digit() || *c == '-')
                            .take(12)
                            .collect();
                        menu.seed_input = filtered;
                        menu.apply_seed_input();
                    }
                }
            }
        }
        "random_seed" => {
            if mode == UiMode::CreateWorld {
                if let Some(menu) = game.menu.as_mut() {
                    menu.randomize_seed();
                }
            }
        }
        "set_mode" => {
            if mode == UiMode::CreateWorld {
                if let Some(mode_str) = str_field(a, "mode") {
                    if let Some(menu) = game.menu.as_mut() {
                        menu.selected_game_mode = match mode_str {
                            "Creative" => GameMode::Creative,
                            _ => GameMode::Survival,
                        };
                    }
                }
            }
        }
        "slider" => {
            if mode == UiMode::CreateWorld {
                if let (Some(index), Some(value)) = (i32_field(a, "index"), f32_field(a, "value")) {
                    if let Some(menu) = game.menu.as_mut() {
                        menu.apply_slider_value(index as usize, value);
                    }
                }
            }
        }
        "create_world" => {
            if mode == UiMode::CreateWorld {
                let seed = game.menu.as_ref().map(|m| m.world_seed).unwrap_or(42);
                let game_mode = game
                    .menu
                    .as_ref()
                    .map(|m| m.selected_game_mode)
                    .unwrap_or(GameMode::Survival);
                game.start_game(seed, game_mode);
            }
        }

        // ===================== Мультиплеер =====================
        "set_ip" => {
            if mode == UiMode::MultiplayerConnect {
                if let Some(value) = str_field(a, "value") {
                    if let Some(menu) = game.menu.as_mut() {
                        menu.connect_ip = value.chars().take(64).collect();
                    }
                }
            }
        }
        "set_port" => {
            if mode == UiMode::MultiplayerConnect {
                if let Some(value) = str_field(a, "value") {
                    if let Some(menu) = game.menu.as_mut() {
                        menu.connect_port = value
                            .chars()
                            .filter(|c| c.is_ascii_digit())
                            .take(5)
                            .collect();
                    }
                }
            }
        }
        "connect" | "host" => {
            if mode == UiMode::MultiplayerConnect {
                let ip = game
                    .menu
                    .as_ref()
                    .map(|m| m.connect_ip.clone())
                    .unwrap_or_else(|| "127.0.0.1".to_string());
                let port_text = game
                    .menu
                    .as_ref()
                    .map(|m| m.connect_port.clone())
                    .unwrap_or_else(|| "7777".to_string());
                let port = port_text.trim().parse::<u16>().unwrap_or(25565);
                let host = kind == "host";
                game.start_multiplayer(host, &ip, port);
            }
        }

        // ===================== Настройки =====================
        "settings_set" => {
            if mode != UiMode::Settings {
                return;
            }
            if let Some(key) = str_field(a, "key") {
                let mut settings = game.game_settings.clone();
                match key {
                    "vsync" => {
                        if let Some(v) = bool_field(a, "value") {
                            settings.vsync = v;
                        }
                    }
                    "fov" => {
                        if let Some(v) = f32_field(a, "value") {
                            settings.fov = v.clamp(60.0, 120.0);
                        }
                    }
                    "simulation_distance" => {
                        if let Some(v) = i32_field(a, "value") {
                            settings.simulation_distance = v.clamp(2, 32);
                            settings.grass_distance =
                                settings.grass_distance.min(settings.simulation_distance);
                        }
                    }
                    "mouse_sensitivity" => {
                        if let Some(v) = f32_field(a, "value") {
                            settings.mouse_sensitivity = v.clamp(0.05, 1.0);
                        }
                    }
                    "master_volume" => {
                        if let Some(v) = f32_field(a, "value") {
                            settings.master_volume = v.clamp(0.0, 1.0);
                        }
                    }
                    "grass_distance" => {
                        if let Some(v) = i32_field(a, "value") {
                            settings.grass_distance =
                                v.clamp(0, settings.simulation_distance);
                        }
                    }
                    "lod_distance" => {
                        if let Some(v) = i32_field(a, "value") {
                            settings.lod_distance = v.clamp(2, 128);
                        }
                    }
                    "world_saturation" => {
                        if let Some(v) = f32_field(a, "value") {
                            settings.world_saturation = v.clamp(0.0, 2.0);
                        }
                    }
                    _ => {}
                }
                game.apply_settings(settings.clone());
                if let Some(menu) = game.menu.as_mut() {
                    menu.settings = settings;
                }
            }
        }
        "settings_defaults" => {
            if mode == UiMode::Settings {
                let mut settings = GameSettings::default();
                settings.fullscreen = game.is_fullscreen;
                // Сброс графики не должен сбрасывать выбранного игроком аватара.
                settings.avatar = game.game_settings.avatar.clone();
                game.apply_settings(settings.clone());
                if let Some(menu) = game.menu.as_mut() {
                    menu.settings = settings;
                }
            }
        }

        // ===================== Инвентарь =====================
        "inv_toggle" => {
            if matches!(mode, UiMode::Playing | UiMode::Inventory) {
                game.send_ui_action(UiAction::ToggleInventory);
            }
        }
        "inv_close" => {
            if mode == UiMode::Inventory {
                game.send_ui_action(UiAction::CloseInventory);
            }
        }
        "inv_slot_down" => {
            if mode == UiMode::Inventory {
                if let (Some(storage), Some(slot), Some(right)) = (
                    str_field(a, "storage").and_then(StorageTarget::from_str),
                    i32_field(a, "slot"),
                    bool_field(a, "right"),
                ) {
                    game.handle_inventory_slot_down(storage, slot, right);
                }
            }
        }
        "inv_slot_enter" => {
            if mode == UiMode::Inventory {
                if let (Some(storage), Some(slot)) = (
                    str_field(a, "storage").and_then(StorageTarget::from_str),
                    i32_field(a, "slot"),
                ) {
                    game.inventory_drag_enter(storage, slot);
                }
            }
        }
        "inv_mouse_up" => {
            if mode == UiMode::Inventory {
                game.finalize_drag();
            }
        }
        "inv_hover" => {
            if mode == UiMode::Inventory {
                game.hover_slot = str_field(a, "storage")
                    .and_then(StorageTarget::from_str)
                    .zip(i32_field(a, "slot"));
            }
        }
        "inv_scroll" => {
            if mode == UiMode::Inventory {
                if let Some(delta) = f32_field(a, "delta") {
                    game.inventory_scroll(delta);
                }
            }
        }
        "inv_drop" => {
            if mode == UiMode::Inventory {
                game.handle_drop_key_with(bool_field(a, "all").unwrap_or(false));
            }
        }
        "select_slot" => {
            if mode == UiMode::Playing {
                if let Some(slot) = i32_field(a, "slot") {
                    if (0..Game::HOTBAR_SIZE as i32).contains(&slot) {
                        game.selected_slot = slot;
                        game.ui_dirty = true;
                        // В HUD-режиме клик по слоту не должен забирать фокус у winit.
                        if let Some(bridge) = game.ui_bridge.as_ref() {
                            bridge.focus_parent();
                        }
                    }
                }
            }
        }

        // ===================== Чат (React-ввод) =====================
        "chat_input" => {
            if mode == UiMode::Chat {
                if let Some(value) = str_field(a, "value") {
                    game.chat.set_input(value);
                    game.chat_suggestion_index = 0;
                    game.chat_history_index = -1;
                    game.chat_player_typing = true;
                    game.ui_dirty = true;
                }
            }
        }
        "chat_submit" => {
            if mode == UiMode::Chat {
                if let Some(value) = str_field(a, "value") {
                    game.chat.set_input(value);
                }
                let submitted_text = game.chat.submit();
                game.send_ui_action(UiAction::CloseChat);
                if !submitted_text.trim().is_empty() {
                    game.add_chat_history(&submitted_text);
                    game.execute_chat_command(&submitted_text);
                }
                game.chat_history_index = -1;
                game.chat_player_typing = false;
                game.ui_dirty = true;
            }
        }
        "chat_close" => {
            if mode == UiMode::Chat {
                game.send_ui_action(UiAction::CloseChat);
            }
        }
        "chat_tab" => {
            if mode == UiMode::Chat {
                game.insert_selected_suggestion();
                game.ui_dirty = true;
            }
        }
        "chat_pick_suggestion" => {
            if mode == UiMode::Chat {
                if let Some(index) = i32_field(a, "index") {
                    if index >= 0 {
                        game.chat_suggestion_index = index;
                        game.insert_selected_suggestion();
                        game.ui_dirty = true;
                    }
                }
            }
        }
        "chat_arrow" => {
            if mode == UiMode::Chat {
                let dir = i32_field(a, "direction").unwrap_or(0);
                if dir < 0 {
                    chat_history_or_suggestion_step(game, -1);
                } else if dir > 0 {
                    chat_history_or_suggestion_step(game, 1);
                }
                game.ui_dirty = true;
            }
        }

        // ===================== Ввод из HUD (F1: свободный курсор) =====================
        "game_mouse_down" => {
            if mode == UiMode::Playing {
                let button = parse_mouse_button(a);
                if let Some(bridge) = game.ui_bridge.as_ref() {
                    bridge.focus_parent();
                }
                game.on_mouse_down(button);
            }
        }
        "game_mouse_up" => {
            // Снятие кнопки безопасно в любом режиме — очищает залипания.
            let button = parse_mouse_button(a);
            if mode == UiMode::Playing {
                if let Some(bridge) = game.ui_bridge.as_ref() {
                    bridge.focus_parent();
                }
            }
            game.on_mouse_up(button);
        }
        "game_scroll" => {
            if mode == UiMode::Playing {
                if let Some(delta) = f32_field(a, "delta") {
                    game.on_mouse_scroll(delta);
                }
            }
        }
        _ => {}
    }
}

fn parse_mouse_button(a: &Value) -> winit::event::MouseButton {
    match i32_field(a, "button").unwrap_or(0) {
        0 => winit::event::MouseButton::Left,
        1 => winit::event::MouseButton::Middle,
        2 => winit::event::MouseButton::Right,
        _ => winit::event::MouseButton::Other(0),
    }
}

pub(crate) fn chat_history_or_suggestion_step(game: &mut Game, dir: i32) {
    if !game.chat_player_typing {
        if dir < 0 {
            if !game.chat_history.is_empty() {
                if game.chat_history_index == -1 {
                    game.chat_history_draft = game.chat.input();
                    game.chat_history_index = game.chat_history.len() as i32 - 1;
                } else if game.chat_history_index > 0 {
                    game.chat_history_index -= 1;
                }
                let entry = game.chat_history[game.chat_history_index as usize].clone();
                game.chat.set_input(&entry);
                game.chat_player_typing = false;
            }
        } else if game.chat_history_index != -1 {
            if (game.chat_history_index as usize) < game.chat_history.len() - 1 {
                game.chat_history_index += 1;
                let entry = game.chat_history[game.chat_history_index as usize].clone();
                game.chat.set_input(&entry);
            } else {
                game.chat_history_index = -1;
                let draft = game.chat_history_draft.clone();
                game.chat.set_input(&draft);
            }
            game.chat_player_typing = false;
        }
    } else {
        let suggestions = ChatCommands::get_suggestions(&game.chat.input());
        if !suggestions.is_empty() {
            game.chat_suggestion_index += dir;
            let len = suggestions.len() as i32;
            if game.chat_suggestion_index < 0 {
                game.chat_suggestion_index = len - 1;
            } else if game.chat_suggestion_index >= len {
                game.chat_suggestion_index = 0;
            }
        }
    }
}

/// Вызывается раз в кадр: обрабатывает IPC и синхронизирует видимость/снапшот.
pub fn sync_ui(game: &mut Game) {
    process_ui(game);
    if game.ui_bridge.is_none() {
        return;
    }

    // WebView видим всегда: в меню/инвентаре/чате — на всё окно и с фокусом,
    // в геймплее — нижняя полоса HUD (хотбар/чат), ввод остаётся у winit.
    //
    // Панели модов переключают Playing ↔ ModGui по своему наличию: открытие
    // первой панели уводит в оверлей, закрытие последней — возвращает назад.
    if game.mod_gui.take_dirty() {
        game.ui_dirty = true;
    }
    let any_mod_panel = game.mod_gui.any_open();
    match game.ui_mode() {
        UiMode::Playing if any_mod_panel => game.force_ui_mode(UiMode::ModGui),
        UiMode::ModGui if !any_mod_panel => game.force_ui_mode(UiMode::Playing),
        _ => {}
    }

    let mode = game.ui_mode();
    let interactive = mode.is_interactive();
    let (win_w, win_h) = game.window_size();
    let was_interactive = game.ui_bridge.as_ref().unwrap().is_interactive();
    {
        let bridge = game.ui_bridge.as_ref().unwrap();
        bridge.set_layout(win_w, win_h, interactive);
        if interactive != was_interactive {
            if interactive {
                bridge.focus_webview();
            } else {
                bridge.focus_parent();
            }
        }
    }
    if interactive != was_interactive {
        if interactive {
            // Интерактивный UI открыт — курсор свободен для React-интерфейса.
            game.release_mouse();
        } else {
            // Игра без интерактивного UI — вернуть захват мыши.
            game.capture_mouse();
        }
        game.last_ui_snapshot = None;
        game.ui_dirty = true;
    }

    // Смена экрана/инвентаря/чата/слота из winit-ввода должна попасть в UI
    // немедленно, не дожидаясь поллинг-тиков.
    let state_key = (game.ui_mode(), game.selected_slot);
    if game.last_ui_state != Some(state_key) {
        game.last_ui_state = Some(state_key);
        game.ui_dirty = true;
    }
    if game.ui_mode() == UiMode::Playing && game.mining_target.is_some() {
        // Полоса добычи анимируется каждый кадр.
        game.ui_dirty = true;
    }

    // Снапшот пересобираем только по событиям IPC/смены состояния и с
    // небольшим поллингом (для асинхронных статусов), а не каждый кадр.
    game.ui_tick = game.ui_tick.wrapping_add(1);
    let poll_due = game.ui_tick % 6 == 0;
    if game.ui_dirty || poll_due {
        let include_meta = !game.ui_meta_sent;
        let snapshot = build_ui_snapshot(game, include_meta);
        let changed = include_meta || game.last_ui_snapshot.as_deref() != Some(&snapshot);
        if changed {
            game.ui_bridge
                .as_ref()
                .unwrap()
                .push_snapshot(&snapshot);
            game.last_ui_snapshot = Some(snapshot);
            if include_meta {
                game.ui_meta_sent = true;
            }
        }
        game.ui_dirty = false;
    }
}
