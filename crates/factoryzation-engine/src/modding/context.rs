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
use super::graphics::{DrawPayload, DrawSpec, ModGraphics, SharedModGraphics};
use super::gui::{ModGuiRegistry, ModPanel, SharedModGui};
use super::manifest::{ModError, ModId};
use super::systems::{EcsSystem, SystemScheduler};
use crate::resource_locator::ResourceLocator;

/// API-фасад, предоставляемый движком одному моду.
pub struct ModContext {
    id: ModId,
    root: Option<PathBuf>,
    scheduler: Rc<RefCell<SystemScheduler>>,
    events: Rc<RefCell<EventBus>>,
    tick: i64,
    /// Очередь команд рендера (нет — headless/серверный режим).
    graphics: Option<SharedModGraphics>,
    /// Реестр GUI-панелей (нет — headless/серверный режим).
    gui: Option<SharedModGui>,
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
            graphics: None,
            gui: None,
        }
    }

    /// Подключает сервисы рендера/GUI (вызывается реестром при создании
    /// контекста, если клиент их зарегистрировал).
    pub fn with_services(
        mut self,
        graphics: Option<SharedModGraphics>,
        gui: Option<SharedModGui>,
    ) -> Self {
        self.graphics = graphics;
        self.gui = gui;
        self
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

    // ===================== Рендер (2D/3D/шейдеры/текстуры) =====================

    /// Очередь команд рендера. Ошибка — сервис не подключён (headless).
    pub fn graphics(&self) -> Result<&ModGraphics, ModError> {
        self.graphics.as_deref().ok_or_else(|| {
            ModError::with_mod(self.id.clone(), "graphics service is not available")
        })
    }

    /// Реестр GUI-панелей. Ошибка — сервис не подключён (headless).
    pub fn gui(&self) -> Result<&ModGuiRegistry, ModError> {
        self.gui.as_deref().ok_or_else(|| {
            ModError::with_mod(self.id.clone(), "gui service is not available")
        })
    }

    /// Есть ли сервисы рендера/GUI (для условной логики мода).
    pub fn has_graphics(&self) -> bool {
        self.graphics.is_some()
    }

    /// Прямоугольник в экранных координатах (пиксели, origin top-left).
    pub fn draw_quad(
        &self,
        layer: i32,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        color: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?
            .draw_quad(self.id.as_str(), layer, x, y, w, h, color);
        Ok(())
    }

    /// Текстурированный прямоугольник (текстура — [`ModContext::register_texture`]).
    pub fn draw_textured_quad(
        &self,
        layer: i32,
        texture: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        color: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?.draw_textured_quad(
            self.id.as_str(),
            layer,
            texture,
            x,
            y,
            w,
            h,
            color,
        );
        Ok(())
    }

    /// Выпуклый полигон в экранных координатах (веерная триангуляция).
    pub fn draw_polygon(
        &self,
        layer: i32,
        points: &[[f32; 2]],
        color: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?
            .draw_polygon(self.id.as_str(), layer, points, color);
        Ok(())
    }

    /// Полигон в мировых координатах (3D).
    pub fn draw_polygon3d(
        &self,
        layer: i32,
        points: &[[f32; 3]],
        color: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?
            .draw_polygon3d(self.id.as_str(), layer, points, color);
        Ok(())
    }

    /// Текст (экран, пиксели top-left); рисуется поверх квадов мода.
    pub fn draw_text(
        &self,
        layer: i32,
        text: &str,
        x: f32,
        y: f32,
        size: f32,
        color: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?
            .draw_text(self.id.as_str(), layer, text, x, y, size, color);
        Ok(())
    }

    /// Сохраняемый меш в мировых координатах.
    pub fn draw_mesh(
        &self,
        layer: i32,
        mesh: &str,
        model: [[f32; 4]; 4],
        color_mul: [f32; 4],
    ) -> Result<(), ModError> {
        self.graphics()?
            .draw_mesh(self.id.as_str(), layer, mesh, model, color_mul);
        Ok(())
    }

    /// Полный контроль: своя спецификация + полезная нагрузка.
    pub fn draw_custom(
        &self,
        spec: DrawSpec,
        payload: DrawPayload,
    ) -> Result<(), ModError> {
        self.graphics()?.draw(self.id.as_str(), spec, payload);
        Ok(())
    }

    /// Зарегистрировать текстуру RGBA8 (`width*height*4`, top-down).
    pub fn register_texture(
        &self,
        name: &str,
        width: u32,
        height: u32,
        rgba: Vec<u8>,
    ) -> Result<(), ModError> {
        self.graphics()?
            .register_texture(self.id.as_str(), name, width, height, rgba);
        Ok(())
    }

    /// Зарегистрировать кастомный WGSL-шейдер (контракт — в
    /// [`super::graphics::GraphicsCommand::RegisterShader`]).
    pub fn register_shader(&self, name: &str, source: impl Into<String>) -> Result<(), ModError> {
        self.graphics()?
            .register_shader(self.id.as_str(), name, source);
        Ok(())
    }

    /// Создать сохраняемый индексный меш.
    pub fn create_mesh(
        &self,
        name: &str,
        vertices: Vec<super::graphics::ModVertex>,
        indices: Vec<u32>,
    ) -> Result<(), ModError> {
        self.graphics()?
            .create_mesh(self.id.as_str(), name, vertices, indices);
        Ok(())
    }

    /// Удалить сохраняемый меш.
    pub fn destroy_mesh(&self, name: &str) -> Result<(), ModError> {
        self.graphics()?.destroy_mesh(self.id.as_str(), name);
        Ok(())
    }

    /// Текущий вьюпорт в пикселях (для центрирования элементов).
    pub fn viewport(&self) -> (u32, u32) {
        self.graphics().map(|g| g.viewport()).unwrap_or((1280, 720))
    }

    // ===================== GUI-панели =====================

    /// Зарегистрировать/заменить GUI-панель (дерево виджетов).
    pub fn upsert_panel(&self, panel: ModPanel) -> Result<(), ModError> {
        self.gui()?.upsert(self.id.as_str(), panel);
        Ok(())
    }

    /// Открыть панель (переключает UI в режим ModGui, если открыта первая).
    pub fn open_panel(&self, panel_id: &str) -> Result<(), ModError> {
        self.gui()?.open(self.id.as_str(), panel_id);
        Ok(())
    }

    /// Закрыть панель.
    pub fn close_panel(&self, panel_id: &str) -> Result<(), ModError> {
        self.gui()?.close(self.id.as_str(), panel_id);
        Ok(())
    }

    /// Закрыть все панели мода.
    pub fn close_all_panels(&self) -> Result<(), ModError> {
        self.gui()?.close_mod(self.id.as_str());
        Ok(())
    }

    /// Забрать действия пользователя с панелей мода.
    pub fn drain_gui_actions(&self) -> Result<Vec<super::gui::ModGuiAction>, ModError> {
        Ok(self.gui()?.drain_actions(self.id.as_str()))
    }
}
