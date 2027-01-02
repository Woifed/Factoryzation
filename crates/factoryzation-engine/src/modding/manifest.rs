//! Манифест мода: идентификатор, метаданные, зависимости и ошибки моддинга.
//!
//! Манифест — это то, что движок читает *до* загрузки кода мода: встроенные
//! моды отдают его из [`crate::modding::Mod::manifest`], дисковые моды — из
//! файла `mod.json` в корне своей папки.

use std::fmt;
use std::path::Path;

use serde::{Deserialize, Serialize};

/// Ошибка подсистемы моддинга. Носит причину (`message`) и, если известен,
/// идентификатор виновного мода.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ModError {
    mod_id: Option<ModId>,
    message: String,
}

impl ModError {
    pub fn new(message: impl Into<String>) -> Self {
        Self {
            mod_id: None,
            message: message.into(),
        }
    }

    pub fn with_mod(mod_id: ModId, message: impl Into<String>) -> Self {
        Self {
            mod_id: Some(mod_id),
            message: message.into(),
        }
    }

    pub fn mod_id(&self) -> Option<&ModId> {
        self.mod_id.as_ref()
    }

    pub fn message(&self) -> &str {
        &self.message
    }
}

impl fmt::Display for ModError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match &self.mod_id {
            Some(id) => write!(f, "[{id}] {}", self.message),
            None => f.write_str(&self.message),
        }
    }
}

impl std::error::Error for ModError {}

impl From<std::io::Error> for ModError {
    fn from(value: std::io::Error) -> Self {
        Self::new(value.to_string())
    }
}

impl From<serde_json::Error> for ModError {
    fn from(value: serde_json::Error) -> Self {
        Self::new(value.to_string())
    }
}

/// Сторона (роль) мода в мультиплеере.
///
/// Поле `side` в [`ModManifest`] определяет, где и как мод применяется:
///
/// - [`ModSide::Client`] — только клиентские шейдеры/ресурсы. Хосту не нужен,
///   клиент подключается к любому хосту с этим модом (или без него).
/// - [`ModSide::Server`] — меняет генерацию/логику сервера. Игроки
///   подключаются *без* этого мода — мир сеется хостом и приходит по сети.
/// - [`ModSide::Global`] — новые блоки/предметы, которые должны быть
///   одинаковыми у всех. Игрок **не может** подключиться, если его набор
///   глобальных модов (id@version) не совпадает с набором хоста.
///
/// По умолчанию — [`ModSide::Global`]: это безопасный выбор, гарантирующий
/// согласованность мира.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Default, Serialize, Deserialize)]
pub enum ModSide {
    /// Только клиент: шейдеры, ресурсы рендера. Сетевая сверка не требуется.
    #[serde(rename = "client")]
    Client,
    /// Сервер: генерация мира и симуляция на хосте. Клиентам не обязателен.
    #[serde(rename = "server")]
    Server,
    /// Глобальный: обязан совпадать у всех участников сеанса.
    #[serde(rename = "global")]
    #[default]
    Global,
}

impl ModSide {
    /// Сериализуемое имя стороны (для `mod.json`).
    pub fn as_str(&self) -> &'static str {
        match self {
            ModSide::Client => "client",
            ModSide::Server => "server",
            ModSide::Global => "global",
        }
    }

    /// Разбирает имя стороны; неизвестное значение — ошибка.
    pub fn parse(s: &str) -> Result<Self, ModError> {
        match s {
            "client" => Ok(ModSide::Client),
            "server" => Ok(ModSide::Server),
            "global" => Ok(ModSide::Global),
            other => Err(ModError::new(format!(
                "unknown mod side '{other}': expected client|server|global"
            ))),
        }
    }

    /// Мод этой стороны должен быть одинаков у всех участников сеанса
    /// (сверяется в сетевом рукопожатии).
    pub fn is_global(&self) -> bool {
        matches!(self, ModSide::Global)
    }
}

impl fmt::Display for ModSide {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(self.as_str())
    }
}

/// Идентификатор мода: строчные латинские буквы, цифры и дефисы,
/// обязательно начинается с буквы. Примеры: `factoryzation`, `my-mod`.
#[derive(Clone, PartialEq, Eq, Hash, PartialOrd, Ord, Debug)]
pub struct ModId(String);

impl ModId {
    /// Создаёт идентификатор, валидируя формат. Ошибка — при нарушении
    /// правил ([`ModError`] без привязки к моду: идентификатор ещё не известен).
    pub fn try_new(id: impl Into<String>) -> Result<Self, ModError> {
        let id = id.into();
        let valid = !id.is_empty()
            && id
                .chars()
                .all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || c == '-')
            && id.starts_with(|c: char| c.is_ascii_lowercase());
        if !valid {
            return Err(ModError::new(format!(
                "invalid mod id '{id}': expected [a-z][a-z0-9-]*"
            )));
        }
        Ok(Self(id))
    }

    /// Создаёт идентификатор из константы; паникует при опечатке.
    /// Для встроенных модов ошибка — ошибка программиста, не пользователя.
    pub fn new(id: &str) -> Self {
        Self::try_new(id).expect("invalid built-in mod id")
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

impl fmt::Display for ModId {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl From<&str> for ModId {
    fn from(value: &str) -> Self {
        Self::new(value)
    }
}

/// Манифест мода. Формат дискового файла — `mod.json` в корне папки мода.
///
/// ```json
/// {
///   "id": "example-mod",
///   "name": "Example Mod",
///   "version": "1.0.0",
///   "description": "Демонстрационный мод",
///   "author": "someone",
///   "dependencies": ["factoryzation"],
///   "entry": "example_mod.dll",
///   "side": "global"
/// }
/// ```
///
/// Поле `entry` необязательно: если оно указано, движок загрузит указанный
/// динамический файл (`.dll`/`.so`/`.dylib`) и получит из него код мода.
/// Без `entry` папка считается датамодом (только ресурсы и манифест).
///
/// Поле `side` определяет роль в мультиплеере (см. [`ModSide`]); по
/// умолчанию `global` — глобальный мод, сверяемый при подключении.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ModManifest {
    pub id: String,
    pub name: String,
    pub version: String,
    #[serde(default)]
    pub description: String,
    #[serde(default)]
    pub author: String,
    #[serde(default)]
    pub dependencies: Vec<String>,
    #[serde(default)]
    pub entry: Option<String>,
    /// Путь к UI-скрипту мода относительно корня (например `ui/main.js`).
    ///
    /// Скрипт подгружается React-интерфейсом через custom protocol
    /// `fz://mod/<id>/<path>` и может вызывать `window.FZ.registerComponent`
    /// для собственных виджетов панелей. Необязательно — панели полностью
    /// декларативны (JSON в `gui/*.json`).
    #[serde(default)]
    pub ui: Option<String>,
    /// Роль мода; по умолчанию [`ModSide::Global`].
    #[serde(default)]
    pub side: ModSide,
}

impl ModManifest {
    pub fn new(id: impl Into<String>, name: impl Into<String>, version: impl Into<String>) -> Self {
        Self {
            id: id.into(),
            name: name.into(),
            version: version.into(),
            description: String::new(),
            author: String::new(),
            dependencies: Vec::new(),
            entry: None,
            ui: None,
            side: ModSide::default(),
        }
    }

    pub fn with_ui(mut self, ui: impl Into<String>) -> Self {
        self.ui = Some(ui.into());
        self
    }

    pub fn with_description(mut self, description: impl Into<String>) -> Self {
        self.description = description.into();
        self
    }

    pub fn with_author(mut self, author: impl Into<String>) -> Self {
        self.author = author.into();
        self
    }

    /// Задаёт версию мода (используется в сетевой сверке `id@version`).
    pub fn with_version(mut self, version: impl Into<String>) -> Self {
        self.version = version.into();
        self
    }

    pub fn with_dependency(mut self, id: impl Into<String>) -> Self {
        self.dependencies.push(id.into());
        self
    }

    pub fn with_entry(mut self, entry: impl Into<String>) -> Self {
        self.entry = Some(entry.into());
        self
    }

    /// Задаёт сторону мода ([`ModSide`]) — по умолчанию `global`.
    pub fn with_side(mut self, side: ModSide) -> Self {
        self.side = side;
        self
    }

    /// Валидирует `id` манифеста и возвращает его как [`ModId`].
    pub fn mod_id(&self) -> Result<ModId, ModError> {
        ModId::try_new(&self.id)
    }

    /// Разбирает содержимое `mod.json`.
    pub fn parse(json: &str) -> Result<Self, ModError> {
        Ok(serde_json::from_str(json)?)
    }

    /// Читает и разбирает `mod.json` по пути к файлу.
    pub fn load_file(path: &Path) -> Result<Self, ModError> {
        let text = std::fs::read_to_string(path)
            .map_err(|e| ModError::new(format!("cannot read {}: {e}", path.display())))?;
        Self::parse(&text)
            .map_err(|e| ModError::new(format!("invalid {}: {e}", path.display())))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn mod_id_validation() {
        assert!(ModId::try_new("factoryzation").is_ok());
        assert!(ModId::try_new("my-mod-2").is_ok());
        assert!(ModId::try_new("").is_err());
        assert!(ModId::try_new("Bad").is_err());
        assert!(ModId::try_new("1st").is_err());
        assert!(ModId::try_new("with_underscore").is_err());
    }

    #[test]
    fn manifest_roundtrip() {
        let json = r#"{
            "id": "example-mod",
            "name": "Example",
            "version": "0.1.0",
            "dependencies": ["factoryzation"],
            "entry": "example_mod.dll"
        }"#;
        let manifest = ModManifest::parse(json).expect("parse");
        assert_eq!(manifest.id, "example-mod");
        assert_eq!(manifest.dependencies, vec!["factoryzation"]);
        assert_eq!(manifest.entry.as_deref(), Some("example_mod.dll"));
        assert_eq!(manifest.mod_id().expect("id").as_str(), "example-mod");
        // Необязательные поля.
        let minimal = ModManifest::parse(r#"{"id":"m","name":"M","version":"1"}"#).expect("parse");
        assert!(minimal.dependencies.is_empty());
        assert!(minimal.entry.is_none());
    }

    #[test]
    fn invalid_manifest_id_is_error() {
        let manifest = ModManifest::new("Bad Id", "M", "1");
        assert!(manifest.mod_id().is_err());
    }

    #[test]
    fn side_defaults_to_global() {
        let minimal = ModManifest::parse(r#"{"id":"m","name":"M","version":"1"}"#).expect("parse");
        assert_eq!(minimal.side, ModSide::Global);
        assert!(minimal.side.is_global());
    }

    #[test]
    fn side_parses_from_json() {
        for (text, expected) in [
            (r#"{"id":"m","name":"M","version":"1","side":"client"}"#, ModSide::Client),
            (r#"{"id":"m","name":"M","version":"1","side":"server"}"#, ModSide::Server),
            (r#"{"id":"m","name":"M","version":"1","side":"global"}"#, ModSide::Global),
        ] {
            let manifest = ModManifest::parse(text).expect("parse");
            assert_eq!(manifest.side, expected);
            // Сериализация возвращает то же имя.
            let back = serde_json::to_string(&manifest.side).expect("ser");
            assert!(back.contains(expected.as_str()));
        }
        assert!(ModManifest::parse(r#"{"id":"m","name":"M","version":"1","side":"both"}"#).is_err());
    }

    #[test]
    fn side_parse_rejects_unknown() {
        assert_eq!(ModSide::parse("client").expect("client"), ModSide::Client);
        assert_eq!(ModSide::parse("server").expect("server"), ModSide::Server);
        assert_eq!(ModSide::parse("global").expect("global"), ModSide::Global);
        assert!(ModSide::parse("both").is_err());
        assert!(!ModSide::Client.is_global());
        assert!(!ModSide::Server.is_global());
    }
}
