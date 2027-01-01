//! Игра как мод движка.
//!
//! Crate `factoryzation-game` не содержит точки входа — он *подключается*
//! к движку через [`Mod`]: клиент регистрирует [`GameMod`] в
//! [`ModLoader`](factoryzation_engine::ModLoader), а дальше движок сам
//! прогоняет жизненный цикл (load → init → tick → shutdown).
//!
//! В `init` игра регистрирует свои ECS-системы
//! ([`register_core_systems`](crate::ecs::register_core_systems)) в общий
//! планировщик — внешние моды добавляют системы в тот же пайплайн и
//! исполняются после ядра в пределах стадии `Update`.

use factoryzation_engine::modding::{Mod, ModContext, ModError, ModManifest};

use crate::ecs::register_core_systems;

/// Встроенный мод «сама игра».
pub struct GameMod {
    manifest: ModManifest,
}

impl GameMod {
    /// Идентификатор игрового мода — от него зависят внешние моды
    /// (`"dependencies": ["factoryzation"]`).
    pub const ID: &'static str = "factoryzation";

    pub fn new() -> Self {
        let manifest = ModManifest::new(Self::ID, "Factoryzation", env!("CARGO_PKG_VERSION"))
            .with_description("Voxel-фабрика: воксельный мир, паркур, мультиплеер.")
            .with_author("Factoryzation team");
        Self { manifest }
    }
}

impl Default for GameMod {
    fn default() -> Self {
        Self::new()
    }
}

impl Mod for GameMod {
    fn manifest(&self) -> &ModManifest {
        &self.manifest
    }

    fn load(&mut self, ctx: &mut ModContext) -> Result<(), ModError> {
        ctx.log("game content loading");
        // Базовые ресурсы игры должны быть на месте; отсутствие — предупреждение,
        // а не фатал: ресурсы могут подтягиваться позже из каталогов модов.
        if ctx.resource_path("Textures").is_none() {
            ctx.log("warning: 'Textures' not found via resource locator");
        }
        Ok(())
    }

    fn init(&mut self, ctx: &mut ModContext) -> Result<(), ModError> {
        // Ядро симуляции становится частью ECS-пайплайна движка.
        let registered = register_core_systems(ctx);
        ctx.log(&format!(
            "game initialized: {} ecs systems in pipeline",
            registered.len()
        ));
        ctx.emit(
            "game.loaded",
            serde_json::json!({
                "id": Self::ID,
                "version": self.manifest.version,
            }),
        );
        Ok(())
    }

    fn tick(&mut self, ctx: &mut ModContext, _dt: f32) {
        // Раз в 600 тиков (~10 c при 60 Гц) — здоровье шины событий.
        if ctx.tick() % 600 == 0 && ctx.tick() > 0 {
            let _pending = ctx.drain_events();
        }
    }

    fn shutdown(&mut self, ctx: &mut ModContext) {
        ctx.log("game shutdown");
        ctx.emit("game.unloaded", serde_json::json!({ "id": Self::ID }));
    }

    fn as_any(&self) -> &dyn std::any::Any {
        self
    }

    fn as_any_mut(&mut self) -> &mut dyn std::any::Any {
        self
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use factoryzation_engine::modding::{EventBus, ModId, ModRegistry, SystemScheduler};
    use std::cell::RefCell;
    use std::rc::Rc;

    #[test]
    fn game_mod_registers_core_pipeline_and_reports_itself() {
        let mut registry = ModRegistry::new();
        registry
            .push(Box::new(GameMod::new()), None, None, true)
            .expect("push");

        registry.load_all().expect("load");
        registry.init_all().expect("init");

        assert_eq!(
            registry.state(&ModId::new(GameMod::ID)),
            Some(factoryzation_engine::ModState::Initialized)
        );

        // Все ядроигровые системы — в планировщике от имени мода.
        let names: Vec<String> = registry
            .scheduler()
            .borrow()
            .system_names()
            .into_iter()
            .map(|(name, owner)| format!("{owner}:{name}"))
            .collect();
        for core in crate::ecs::core_systems::core_system_names() {
            assert!(
                names.iter().any(|n| n.ends_with(&format!(":{core}"))),
                "core system {core} not registered: {names:?}"
            );
        }

        // Событие game.loaded дошло бы остальным модам (проверяем шину).
        let bus = registry.event_bus();
        let mut events: std::cell::RefMut<EventBus> = bus.borrow_mut();
        let other = ModId::new("other-mod");
        events.subscribe(other.clone());
        events.emit(factoryzation_engine::ModEvent::new(
            ModId::new(GameMod::ID),
            "probe",
            serde_json::Value::Null,
            0,
        ));
        assert_eq!(events.drain_for(&other).len(), 1);
        drop(events);

        registry.shutdown_all();
        assert_eq!(
            registry.state(&ModId::new(GameMod::ID)),
            Some(factoryzation_engine::ModState::Shutdown)
        );
        // После shutdown системы выгружены.
        assert!(registry.scheduler().borrow().system_names().is_empty());
    }

    #[test]
    fn world_facade_standalone_registers_same_pipeline() {
        // Одиночный режим (без реестра) обязан получить тот же пайплайн.
        let facade = crate::ecs::WorldFacade::new();
        let names: Vec<String> = facade
            .scheduler()
            .borrow()
            .system_names()
            .into_iter()
            .map(|(n, _)| n)
            .collect();
        for core in crate::ecs::core_systems::core_system_names() {
            assert!(names.contains(&core.to_string()), "missing {core}");
        }
        // Повторное создание фасада с теми же сервисами не дублирует системы.
        let facade2 = crate::ecs::WorldFacade::with_services(
            facade.scheduler(),
            Rc::new(RefCell::new(EventBus::new())),
        );
        assert_eq!(
            facade2.scheduler().borrow().system_names().len(),
            names.len()
        );
    }

    #[test]
    fn shared_scheduler_between_registry_and_facade() {
        let mut registry = ModRegistry::new();
        registry
            .push(Box::new(GameMod::new()), None, None, true)
            .expect("push");
        registry.load_all().expect("load");
        registry.init_all().expect("init");

        let facade = crate::ecs::WorldFacade::with_services(
            registry.scheduler(),
            registry.event_bus(),
        );
        let count = facade.scheduler().borrow().system_names().len();
        assert_eq!(count, crate::ecs::core_systems::core_system_names().len());

        // Пустой планировщик как Service-объект — для проверки уникальности.
        let standalone = SystemScheduler::new();
        assert!(standalone.system_names().is_empty());
    }
}
