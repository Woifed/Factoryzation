/// Состояние игры/меню (аналог `GameState` из C#).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Default)]
pub enum GameState {
    #[default]
    MainMenu,
    WorldSelect,
    CreateWorld,
    MultiplayerConnect,
    /// Экран списка модов (реестр движка + ошибки загрузки).
    Mods,
    Playing,
    Paused,
    Settings,
}
