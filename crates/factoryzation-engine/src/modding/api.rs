//! Публичный API мода: контракт жизненного цикла [`Mod`] и реализация
//! датамода [`DataMod`] (мод без собственного кода — только манифест
//! и ресурсы в своей папке).

use std::any::Any;
use std::path::PathBuf;

use super::context::ModContext;
use super::manifest::{ModError, ModManifest};

/// Жизненный цикл мода.
///
/// Мод — объект (ООП-контракт), который движок вызывает через реестр:
///
/// 1. [`Mod::load`] — ранняя инициализация: проверка ресурсов, чтение
///    конфигурации. Вызывается в порядке зависимостей (зависимости раньше).
/// 2. [`Mod::init`] — регистрация контента: ECS-систем ([`ModContext::register_system`]),
///    подписок, ресурсов. После `init` мод считается активным.
/// 3. [`Mod::tick`] — каждый кадр/тик игрового цикла.
/// 4. [`Mod::shutdown`] — выгрузка в обратном порядке загрузки.
///
/// Методы с реализацией по умолчанию — опциональные хуки: мод обязан
/// реализовать только [`Mod::manifest`] и `as_any`-методы.
pub trait Mod: Any {
    /// Метаданные мода (id, имя, версия, зависимости).
    fn manifest(&self) -> &ModManifest;

    /// Ранняя инициализация до [`Mod::init`].
    fn load(&mut self, _ctx: &mut ModContext) -> Result<(), ModError> {
        Ok(())
    }

    /// Регистрация контента мода (системы, события, ресурсы).
    fn init(&mut self, _ctx: &mut ModContext) -> Result<(), ModError> {
        Ok(())
    }

    /// Вызывается каждый тик, пока мод в состоянии `Initialized`.
    fn tick(&mut self, _ctx: &mut ModContext, _dt: f32) {}

    /// Выгрузка. Вызывается в обратном порядке загрузки.
    fn shutdown(&mut self, _ctx: &mut ModContext) {}

    /// Рефлексивный доступ для downcast-а ([`ModRegistry::get_typed`](super::registry::ModRegistry::get_typed)).
    fn as_any(&self) -> &dyn Any;

    /// Рефлексивный доступ для downcast-а (мутированная версия).
    fn as_any_mut(&mut self) -> &mut dyn Any;
}

/// Датамод: мод, обнаруженный на диске без динамической библиотеки.
///
/// Такой мод не исполняет собственный Rust-код, но полноценно участвует в
/// жизненном цикле: его ресурсы доступны через [`ModContext::resource_path`],
/// он может слушать события и присутствовать в реестре как зависимость.
#[derive(Debug)]
pub struct DataMod {
    manifest: ModManifest,
    root: PathBuf,
}

impl DataMod {
    pub fn new(manifest: ModManifest, root: PathBuf) -> Self {
        Self { manifest, root }
    }

    /// Корень папки мода на диске.
    pub fn root(&self) -> &std::path::Path {
        &self.root
    }
}

impl Mod for DataMod {
    fn manifest(&self) -> &ModManifest {
        &self.manifest
    }

    fn load(&mut self, ctx: &mut ModContext) -> Result<(), ModError> {
        if !self.root.is_dir() {
            return Err(ModError::with_mod(
                ctx.id().clone(),
                format!("mod folder missing: {}", self.root.display()),
            ));
        }
        ctx.log(&format!(
            "data mod '{}' v{} ({})",
            self.manifest.name,
            self.manifest.version,
            self.root.display()
        ));
        Ok(())
    }

    fn as_any(&self) -> &dyn Any {
        self
    }

    fn as_any_mut(&mut self) -> &mut dyn Any {
        self
    }
}
