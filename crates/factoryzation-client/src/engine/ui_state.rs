#![allow(dead_code)]
//! Авторитетная машина состояний интерфейса.
//!
//! Вся игровая навигация (меню → мир → чат/инвентарь → пауза → настройки)
//! проходит через `UiMode` и таблицу переходов `UiAction -> Option<UiMode>`.
//! winit-ввод и IPC-действия из React только *предлагают* действие; если
//! действие недопустимо в текущем режиме, оно игнорируется. Побочные эффекты
//! перехода (курсор, сброс залипшего ввода, закрытие чата/инвентаря)
//! централизованы в `Game::apply_ui_transition`.

use factoryzation_game::content::GameState;

use super::Game;

/// Состояние UI/ввода. Единственный источник истины для того, какой экран
/// показан и какой ввод сейчас допустим.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub(crate) enum UiMode {
    MainMenu,
    WorldSelect,
    CreateWorld,
    MultiplayerConnect,
    Mods,
    Avatars,
    Playing,
    /// Оверлей GUI-панелей модов поверх геймплея (см. `ModGuiRegistry`).
    ModGui,
    Chat,
    Inventory,
    Paused,
    Settings,
}

impl UiMode {
    /// Экран, который видит React. Чат и инвентарь — оверлеи поверх `Playing`.
    pub(crate) fn screen_game_state(self) -> GameState {
        match self {
            UiMode::MainMenu => GameState::MainMenu,
            UiMode::WorldSelect => GameState::WorldSelect,
            UiMode::CreateWorld => GameState::CreateWorld,
            UiMode::MultiplayerConnect => GameState::MultiplayerConnect,
            UiMode::Mods => GameState::Mods,
            UiMode::Avatars => GameState::Avatars,
            UiMode::Playing | UiMode::Chat | UiMode::Inventory | UiMode::ModGui => {
                GameState::Playing
            }
            UiMode::Paused => GameState::Paused,
            UiMode::Settings => GameState::Settings,
        }
    }

    /// Мир загружен и симуляция идёт (в паузе/настройках — с остановленным
    /// управлением, но кадр мира продолжает отрисовываться).
    pub(crate) fn in_world(self) -> bool {
        matches!(
            self,
            UiMode::Playing
                | UiMode::Chat
                | UiMode::Inventory
                | UiMode::Paused
                | UiMode::Settings
                | UiMode::ModGui
        )
    }

    pub(crate) fn is_playing(self) -> bool {
        self == UiMode::Playing
    }

    /// WebView перехватывает ввод на весь экран и с фокусом.
    pub(crate) fn is_interactive(self) -> bool {
        self != UiMode::Playing
    }

    pub(crate) fn chat_open(self) -> bool {
        self == UiMode::Chat
    }

    pub(crate) fn inventory_open(self) -> bool {
        self == UiMode::Inventory
    }

    /// В этих режимах симуляция мира стоит на паузе.
    pub(crate) fn is_paused(self) -> bool {
        matches!(self, UiMode::Paused | UiMode::Settings)
    }
}

/// Намерение пользователя/интерфейса. Не все комбинации (режим, действие)
/// допустимы — см. `next_mode`.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub(crate) enum UiAction {
    Escape,
    Play,
    OpenCreateWorld,
    OpenMultiplayer,
    OpenMods,
    OpenAvatars,
    Back,
    OpenSettings,
    Resume,
    ExitToMenu,
    ToggleInventory,
    CloseInventory,
    OpenChat,
    CloseChat,
    Pause,
}

/// Чистая таблица переходов: `None` означает, что действие в этом режиме
/// недопустимо и должно быть проигнорировано.
pub(crate) fn next_mode(from: UiMode, action: UiAction) -> Option<UiMode> {
    use UiAction::*;
    use UiMode::*;
    match (from, action) {
        // Escape — контекстный «назад/закрыть/пауза».
        (MainMenu, Escape) => None,
        (WorldSelect | CreateWorld | MultiplayerConnect | Mods | Avatars, Escape) => Some(MainMenu),
        (Playing, Escape | Pause) => Some(Paused),
        (Chat | Inventory | Paused, Escape) => Some(Playing),
        (ModGui, Escape) => Some(Playing),
        (Settings, Escape) => Some(Paused),

        // Главное меню и навигация по экранам.
        (MainMenu, Play) => Some(WorldSelect),
        (WorldSelect, OpenCreateWorld) => Some(CreateWorld),
        (MainMenu, OpenMultiplayer) => Some(MultiplayerConnect),
        (MainMenu, OpenMods) => Some(Mods),
        (MainMenu, OpenAvatars) => Some(Avatars),
        (WorldSelect | CreateWorld | MultiplayerConnect | Mods | Avatars, Back) => {
            Some(MainMenu)
        }
        (Settings, Back) => Some(Paused),

        // Пауза/настройки.
        (Paused, OpenSettings) => Some(Settings),
        (Paused, Resume) => Some(Playing),
        (Paused | Settings, ExitToMenu) => Some(MainMenu),

        // Инвентарь и чат — взаимоисключающие оверлеи над геймплеем.
        (Playing, ToggleInventory) => Some(Inventory),
        (Inventory, ToggleInventory | CloseInventory) => Some(Playing),
        (Playing, OpenChat) => Some(Chat),
        (Chat, CloseChat) => Some(Playing),

        _ => None,
    }
}

/// Обёртка-хранилище текущего режима.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct UiMachine {
    mode: UiMode,
}

impl Default for UiMachine {
    fn default() -> Self {
        Self::new()
    }
}

impl UiMachine {
    pub(crate) fn new() -> Self {
        Self { mode: UiMode::MainMenu }
    }

    pub(crate) fn mode(&self) -> UiMode {
        self.mode
    }

    pub(crate) fn set_mode(&mut self, mode: UiMode) {
        self.mode = mode;
    }

    /// Применить действие. Возвращает новый режим, если переход произошёл.
    pub(crate) fn transition(&mut self, action: UiAction) -> Option<UiMode> {
        let next = next_mode(self.mode, action)?;
        self.mode = next;
        Some(next)
    }
}

impl Game {
    pub(crate) fn ui_mode(&self) -> UiMode {
        self.ui_state.mode()
    }

    /// Предложить действие машине состояний. Возвращает `true`, если режим
    /// изменился. Все проверки допустимости — в таблице `next_mode`.
    pub(crate) fn send_ui_action(&mut self, action: UiAction) -> bool {
        let from = self.ui_state.mode();
        let Some(next) = self.ui_state.transition(action) else {
            return false;
        };
        self.apply_ui_transition(from, next);
        true
    }

    /// Принудительный переход (загрузка мира, дисконнект, старт игры).
    /// Не является пользовательским действием и не проверяется таблицей.
    pub(crate) fn force_ui_mode(&mut self, to: UiMode) {
        let from = self.ui_state.mode();
        self.apply_ui_transition(from, to);
    }

    fn apply_ui_transition(&mut self, from: UiMode, to: UiMode) {
        if from == to {
            self.sync_ui_mode();
            return;
        }
        self.ui_state.set_mode(to);

        if from == UiMode::Inventory && to != UiMode::Inventory {
            self.cleanup_inventory_leave();
        }
        if to == UiMode::Inventory {
            // Повторное открытие всегда начинается с чистого drag/клика.
            self.cancel_drag();
            self.last_inventory_click_time = -1.0;
            self.last_click_started_empty_handed = false;
            self.hover_slot = None;
        }

        if to == UiMode::Chat {
            self.chat.open();
            self.chat_suggestion_index = 0;
            self.chat_history_index = -1;
            self.chat_player_typing = false;
            self.chat_suppress_next_char = true;
        } else if from == UiMode::Chat {
            self.chat.close();
            self.chat_history_index = -1;
            self.chat_player_typing = false;
            self.chat_suppress_next_char = false;
        }

        // Вне Playing геймплейный ввод не должен «залипать»: отпускания клавиш
        // и кнопок мыши могли уйти в WebView, а не в winit.
        if from == UiMode::Playing || to == UiMode::Playing {
            self.clear_gameplay_input();
        }

        if to == UiMode::Playing {
            self.capture_mouse();
        } else {
            self.release_mouse();
        }

        self.sync_ui_mode();
    }

    fn sync_ui_mode(&mut self) {
        let mode = self.ui_state.mode();
        self.game_state = mode.screen_game_state();
        self.inventory_open = mode.inventory_open();
        self.ui_dirty = true;
    }

    fn cleanup_inventory_leave(&mut self) {
        self.cancel_drag();
        if let Some(inv) = self.inventory.as_mut() {
            inv.drop_held();
        }
        self.last_inventory_click_time = -1.0;
        self.last_click_started_empty_handed = false;
        self.hover_slot = None;
    }

    fn clear_gameplay_input(&mut self) {
        self.keys_down.clear();
        self.mouse_buttons_down.clear();
        self.mouse_scroll = 0.0;
        self.last_left_button = false;
        self.last_right_button = false;
        self.mining_target = None;
        self.mining_progress = 0.0;
        self.last_space_state = false;
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use UiAction::*;
    use UiMode::*;

    fn step(from: UiMode, action: UiAction) -> Option<UiMode> {
        next_mode(from, action)
    }

    #[test]
    fn escape_from_chat_returns_to_playing_not_pause() {
        assert_eq!(step(Chat, Escape), Some(Playing));
        assert_eq!(step(Inventory, Escape), Some(Playing));
        assert_eq!(step(Paused, Escape), Some(Playing));
        assert_eq!(step(Playing, Escape), Some(Paused));
        assert_eq!(step(Settings, Escape), Some(Paused));
        assert_eq!(step(MainMenu, Escape), None);
        // ModGui — оверлей над Playing: Escape возвращает в геймплей,
        // геймплейные действия из него недопустимы (закрытие панелей —
        // отдельное действие, оно гасит режим через auto-switch).
        assert_eq!(step(ModGui, Escape), Some(Playing));
        assert_eq!(step(ModGui, ToggleInventory), None);
        assert_eq!(step(ModGui, OpenChat), None);
        assert_eq!(step(ModGui, Pause), None);
        assert_eq!(step(ModGui, Resume), None);
        assert_eq!(step(Playing, Escape), Some(Paused));
    }

    #[test]
    fn menu_navigation_transitions() {
        assert_eq!(step(MainMenu, Play), Some(WorldSelect));
        assert_eq!(step(WorldSelect, OpenCreateWorld), Some(CreateWorld));
        assert_eq!(step(MainMenu, OpenMultiplayer), Some(MultiplayerConnect));
        assert_eq!(step(MainMenu, OpenMods), Some(Mods));
        assert_eq!(step(MainMenu, OpenAvatars), Some(Avatars));
        assert_eq!(step(Avatars, Back), Some(MainMenu));
        assert_eq!(step(Avatars, Escape), Some(MainMenu));
        assert_eq!(step(Avatars, Play), None);
        assert_eq!(step(WorldSelect, Back), Some(MainMenu));
        assert_eq!(step(CreateWorld, Back), Some(MainMenu));
        assert_eq!(step(MultiplayerConnect, Back), Some(MainMenu));
        assert_eq!(step(Mods, Back), Some(MainMenu));
        assert_eq!(step(WorldSelect, Escape), Some(MainMenu));
        assert_eq!(step(CreateWorld, Escape), Some(MainMenu));
        assert_eq!(step(MultiplayerConnect, Escape), Some(MainMenu));
        assert_eq!(step(Mods, Escape), Some(MainMenu));
        assert_eq!(step(CreateWorld, Play), None);
        // Mods открывается только из главного меню и ничего не запускает.
        assert_eq!(step(WorldSelect, OpenMods), None);
        assert_eq!(step(Mods, Play), None);
        assert_eq!(step(Mods, OpenMultiplayer), None);
    }

    #[test]
    fn overlays_are_exclusive_and_guarded() {
        assert_eq!(step(Playing, ToggleInventory), Some(Inventory));
        assert_eq!(step(Inventory, ToggleInventory), Some(Playing));
        assert_eq!(step(Inventory, CloseInventory), Some(Playing));
        assert_eq!(step(Playing, OpenChat), Some(Chat));
        assert_eq!(step(Chat, CloseChat), Some(Playing));

        // Нельзя открыть чат/инвентарь поверх друг друга или из паузы.
        assert_eq!(step(Chat, ToggleInventory), None);
        assert_eq!(step(Inventory, OpenChat), None);
        assert_eq!(step(Inventory, CloseChat), None);
        assert_eq!(step(Chat, CloseInventory), None);
        assert_eq!(step(Paused, OpenChat), None);
        assert_eq!(step(Paused, ToggleInventory), None);
        assert_eq!(step(MainMenu, OpenChat), None);
    }

    #[test]
    fn stale_actions_are_ignored() {
        assert_eq!(step(Playing, CloseChat), None);
        assert_eq!(step(Playing, CloseInventory), None);
        assert_eq!(step(Playing, Resume), None);
        assert_eq!(step(Playing, OpenSettings), None);
        assert_eq!(step(Chat, Escape), Some(Playing));
        // Повторный Escape из Playing после закрытия чата — это уже пауза
        // только если действие действительно новое; дубликат гасится в
        // handle_escape, а таблица просто отражает валидный переход.
        assert_eq!(step(Paused, Play), None);
        assert_eq!(step(WorldSelect, CloseChat), None);
        assert_eq!(step(Inventory, Resume), None);
        // Экран модов — не игра: геймплейные действия из него недопустимы.
        assert_eq!(step(Mods, ToggleInventory), None);
        assert_eq!(step(Mods, OpenChat), None);
        assert_eq!(step(Mods, Resume), None);
        assert_eq!(step(Paused, OpenMods), None);
    }

    #[test]
    fn pause_settings_and_exit() {
        assert_eq!(step(Playing, Pause), Some(Paused));
        assert_eq!(step(Paused, Resume), Some(Playing));
        assert_eq!(step(Paused, OpenSettings), Some(Settings));
        assert_eq!(step(Settings, Back), Some(Paused));
        assert_eq!(step(Settings, Escape), Some(Paused));
        assert_eq!(step(Paused, ExitToMenu), Some(MainMenu));
        assert_eq!(step(Settings, ExitToMenu), Some(MainMenu));
        assert_eq!(step(Playing, ExitToMenu), None);
        assert_eq!(step(Settings, Resume), None);
    }
}
