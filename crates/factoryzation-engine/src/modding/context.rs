//! [`ModContext`] — фасад API движка, который передаётся моду во всех
//! хуках жизненного цикла.
//!
//! Контекст принадлежит конкретному моду (знает свой [`ModId`]) и даёт
//! доступ к общим сервисам: планировщику ECS-систем, шине событий,
//! ресурсам мода и логированию.

use std::cell::RefCell;
use std::path::PathBuf;
use std::rc::Rc;

use serde_json::Value;

use super::events::{EventBus, ModEvent};
use super::manifest::ModId;
use super::systems::{EcsSystem, SystemScheduler};
use crate::resource_locator::ResourceLocator;

/// API-фасад, предоставляемый движком одному моду.
pub struct ModContext {
    id: ModId,
    root: Option<PathBuf>,
    scheduler: Rc<RefCell<SystemScheduler>>,
    events: Rc<RefCell<EventBus>>,
    tick: i64,
}

impl ModContext {
    pub fn new(
        id: ModId,
        root: Option<PathBuf>,
        scheduler: Rc<RefCell<SystemScheduler>>,
        events: Rc<RefCell<EventBus>>,
    ) -> Self {
        Self {
            id,
            root,
            scheduler,
            events,
            tick: 0,
        }
    }

    /// Идентификатор мода-владельца контекста.
    pub fn id(&self) -> &ModId {
        &self.id
    }

    /// Папка дискового мода (нет — для встроенных модов).
    pub fn root(&self) -> Option<&std::path::Path> {
        self.root.as_deref()
    }

    /// Номер текущего тика (для событий и логов).
    pub fn tick(&self) -> i64 {
        self.tick
    }

    pub(crate) fn set_tick(&mut self, tick: i64) {
        self.tick = tick;
    }

    /// Регистрирует ECS-систему от имени мода. Вызывается из [`Mod::init`](super::api::Mod::init).
    pub fn register_system(&self, system: impl EcsSystem + 'static) {
        self.register_system_boxed(Box::new(system));
    }

    /// То же самое для систем, уже упакованных в `Box<dyn EcsSystem>`.
    pub fn register_system_boxed(&self, system: Box<dyn EcsSystem>) {
        let mut scheduler = self.scheduler.borrow_mut();
        let name = scheduler.register(self.id.clone(), system);
        drop(scheduler);
        self.log(&format!("registered ecs system '{name}'"));
    }

    /// Публикует событие от имени мода (все остальные моды получат его
    /// в своих очередях [`EventBus::drain_for`]).
    pub fn emit(&self, kind: impl Into<String>, payload: Value) {
        let mut events = self.events.borrow_mut();
        events.emit(ModEvent::new(self.id.clone(), kind, payload, self.tick));
    }

    /// Забирает накопленные события, адресованные этому моду.
    pub fn drain_events(&self) -> Vec<ModEvent> {
        self.events.borrow_mut().drain_for(&self.id)
    }

    /// Общая ячейка планировщика (для редких операций: осмотр систем,
    /// массовая выгрузка). Регистрация систем — через [`ModContext::register_system`].
    pub fn scheduler(&self) -> Rc<RefCell<SystemScheduler>> {
        Rc::clone(&self.scheduler)
    }

    /// Общая ячейка шины событий.
    pub fn event_bus(&self) -> Rc<RefCell<EventBus>> {
        Rc::clone(&self.events)
    }

    /// Резолвит ресурс мода относительно его папки:
    ///
    /// 1. `<корень мода>/<relative>` — для дисковых модов;
    /// 2. `mods/<id>/<relative>` через [`ResourceLocator`] — для встроенных
    ///    и когда мод лежит в стандартном каталоге `mods/`;
    /// 3. глобальный ресурс игры `<relative>` — fallback.
    pub fn resource_path(&self, relative: &str) -> Option<PathBuf> {
        if let Some(root) = &self.root {
            let candidate = root.join(relative);
            if candidate.exists() {
                return Some(candidate);
            }
        }
        let scoped = format!("mods/{}/{}", self.id, relative);
        if let Some(found) = ResourceLocator::try_resolve(&scoped) {
            return Some(found);
        }
        ResourceLocator::try_resolve(relative)
    }

    /// Лог с префиксом мода.
    pub fn log(&self, message: &str) {
        println!("[mod:{}] {}", self.id, message);
    }
}
