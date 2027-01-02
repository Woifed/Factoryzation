//! Реестр модов: хранит загруженные моды, их состояния и порядок
//! зависимостей, рассылает события жизненного цикла.
//!
//! Реестр — владелец общих сервисов ([`SystemScheduler`], [`EventBus`]),
//! которыми пользуются и моды (через [`ModContext`]), и игровой цикл
//! (через [`ModRegistry::scheduler`] / [`ModRegistry::event_bus`]).

use std::cell::RefCell;
use std::collections::HashMap;
use std::path::PathBuf;
use std::rc::Rc;

use super::api::Mod;
use super::context::ModContext;
use super::events::EventBus;
use super::graphics::SharedModGraphics;
use super::gui::{ModPanel, SharedModGui};
use super::manifest::{ModError, ModId, ModManifest};
use super::systems::{SharedScheduler, SystemScheduler};

/// Состояние мода в реестре.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ModState {
    /// Зарегистрирован, ещё не загружался.
    Registered,
    /// [`Mod::load`] завершился успешно.
    Loaded,
    /// [`Mod::init`] завершился успешно — мод активен.
    Initialized,
    /// Прошёл [`Mod::shutdown`].
    Shutdown,
    /// Ошибка жизненного цикла; текст — причина.
    Failed(String),
}

impl ModState {
    pub fn is_failed(&self) -> bool {
        matches!(self, ModState::Failed(_))
    }
}

/// Запись реестра: объект мода + его метаданные и служебные поля.
///
/// Порядок полей важен: `module` объявлен до `library`, поэтому `Box<dyn Mod>`
/// (чей код может жить в динамической библиотеке) уничтожается раньше,
/// чем библиотека выгружается из памяти.
struct LoadedMod {
    id: ModId,
    state: ModState,
    module: Box<dyn Mod>,
    root: Option<PathBuf>,
    /// Динамическая библиотека, из которой загружен мод (держит код живым).
    library: Option<libloading::Library>,
    /// Встроенный мод (зарегистрирован программно, а не найден на диске).
    builtin: bool,
}

impl LoadedMod {
    fn manifest(&self) -> &ModManifest {
        self.module.manifest()
    }
}

/// Реестр загруженных модов — центр подсистемы моддинга.
pub struct ModRegistry {
    mods: Vec<LoadedMod>,
    /// Порядок загрузки (топологический по зависимостям), индексы в `mods`.
    load_order: Vec<usize>,
    scheduler: SharedScheduler,
    events: Rc<RefCell<EventBus>>,
    /// Накопленные ошибки нефатальных модов (дисковые).
    errors: Vec<ModError>,
    /// Тик, на котором мы находимся (для контекстов и событий).
    tick: i64,
    /// Сервис рендера модов (подключает клиент до `boot`).
    graphics: Option<SharedModGraphics>,
    /// Сервис GUI-панелей (подключает клиент до `boot`).
    gui: Option<SharedModGui>,
}

impl Default for ModRegistry {
    fn default() -> Self {
        Self::new()
    }
}

impl ModRegistry {
    pub fn new() -> Self {
        Self {
            mods: Vec::new(),
            load_order: Vec::new(),
            scheduler: Rc::new(RefCell::new(SystemScheduler::new())),
            events: Rc::new(RefCell::new(EventBus::new())),
            errors: Vec::new(),
            tick: 0,
            graphics: None,
            gui: None,
        }
    }

    // ===================== Общие сервисы =====================

    /// Общая ячейка ECS-планировщика (её же получает игровой цикл).
    pub fn scheduler(&self) -> SharedScheduler {
        Rc::clone(&self.scheduler)
    }

    /// Общая ячейка шины событий.
    pub fn event_bus(&self) -> Rc<RefCell<EventBus>> {
        Rc::clone(&self.events)
    }

    /// Подключает сервисы рендера/GUI. Вызывается клиентом **до** `boot`
    /// (тогда моды получают их в контекстах уже при `load`/`init`); без
    /// вызова моды работают headless — методы `ctx.graphics()` вернут ошибку.
    pub fn set_services(&mut self, graphics: SharedModGraphics, gui: SharedModGui) {
        self.graphics = Some(graphics);
        self.gui = Some(gui);
    }

    /// Подключённый сервис рендера (для игрового цикла/рендера).
    pub fn graphics(&self) -> Option<SharedModGraphics> {
        self.graphics.clone()
    }

    /// Подключённый реестр GUI (для UI-слоя).
    pub fn gui(&self) -> Option<SharedModGui> {
        self.gui.clone()
    }

    /// Корни каталогов дисковых модов (`mod_id → путь`) — для раздачи файлов
    /// мода через custom protocol (`fz://mod/<id>/<path>`).
    pub fn roots(&self) -> HashMap<String, PathBuf> {
        self.mods
            .iter()
            .filter_map(|m| m.root.clone().map(|r| (m.id.as_str().to_string(), r)))
            .collect()
    }

    /// UI-скрипты модов (`mod_id → путь относительно корня`) из манифестов —
    /// React подгружает их как `fz://mod/<id>/<путь>`.
    pub fn ui_scripts(&self) -> Vec<(String, String)> {
        self.mods
            .iter()
            .filter_map(|m| {
                let ui = m.manifest().ui.clone()?;
                Some((m.id.as_str().to_string(), ui))
            })
            .collect()
    }

    // ===================== Регистрация =====================

    /// Добавляет мод в реестр (состояние `Registered`).
    pub fn push(
        &mut self,
        module: Box<dyn Mod>,
        root: Option<PathBuf>,
        library: Option<libloading::Library>,
        builtin: bool,
    ) -> Result<(), ModError> {
        let id = module.manifest().mod_id()?;
        if self.mods.iter().any(|m| m.id == id) {
            return Err(ModError::with_mod(
                id,
                "duplicate mod id: already registered",
            ));
        }
        self.events.borrow_mut().subscribe(id.clone());
        self.mods.push(LoadedMod {
            id,
            state: ModState::Registered,
            module,
            root,
            library,
            builtin,
        });
        Ok(())
    }

    // ===================== Жизненный цикл =====================

    /// Топологический порядок загрузки по зависимостям (Кан).
    /// Ошибка — неизвестная зависимость или цикл.
    fn resolve_order(&self) -> Result<Vec<usize>, ModError> {
        let n = self.mods.len();
        let mut indeg = vec![0usize; n];
        let mut dependents: Vec<Vec<usize>> = vec![Vec::new(); n];

        for (i, entry) in self.mods.iter().enumerate() {
            for dep in &entry.manifest().dependencies {
                let dep_id = ModId::try_new(dep).map_err(|e| {
                    ModError::with_mod(entry.id.clone(), format!("bad dependency: {e}"))
                })?;
                let j = self
                    .mods
                    .iter()
                    .position(|m| m.id == dep_id)
                    .ok_or_else(|| {
                        ModError::with_mod(
                            entry.id.clone(),
                            format!("missing dependency '{dep}'"),
                        )
                    })?;
                dependents[j].push(i);
                indeg[i] += 1;
            }
        }

        let mut queue: Vec<usize> = (0..n).filter(|&i| indeg[i] == 0).collect();
        let mut order = Vec::with_capacity(n);
        let mut head = 0;
        while head < queue.len() {
            let i = queue[head];
            head += 1;
            order.push(i);
            for &d in &dependents[i] {
                indeg[d] -= 1;
                if indeg[d] == 0 {
                    queue.push(d);
                }
            }
        }

        if order.len() != n {
            return Err(ModError::new("dependency cycle between mods"));
        }
        Ok(order)
    }

    /// [`Mod::load`] для всех модов в порядке зависимостей.
    ///
    /// Ошибка встроенного мода — фатальна (игра без него не работает);
    /// ошибка дискового мода — накапливается в [`ModRegistry::errors`],
    /// мод переходит в `Failed`, а его зависимые — пропускаются.
    pub fn load_all(&mut self) -> Result<(), ModError> {
        let order = self.resolve_order()?;
        self.load_order = order.clone();

        for &idx in &order {
            let builtin = self.mods[idx].builtin;
            if let Err(dep) = self.deps_satisfied(idx, |s| matches!(s, ModState::Loaded)) {
                self.fail(
                    idx,
                    &format!("skipped: dependency '{dep}' failed to load"),
                    builtin,
                )?;
                continue;
            }

            let mut ctx = self.context_for(idx);
            match self.mods[idx].module.load(&mut ctx) {
                Ok(()) => {
                    self.mods[idx].state = ModState::Loaded;
                    // Декларативные GUI-панели дискового мода: `gui/*.json`
                    // в папке мода. Ошибки нефатальны — мод продолжает жить.
                    self.load_gui_files(idx);
                }
                Err(err) => self.record_failure(idx, &err, builtin)?,
            }
        }
        Ok(())
    }

    /// Авто-загрузка панелей из `<корень мода>/gui/*.json` (после `load`).
    ///
    /// Каждый файл — один объект [`ModPanel`] или массив панелей. Панель с
    /// уже существующим id заменяется. Ошибка парсинга попадает в лог, но
    /// не валит мод.
    fn load_gui_files(&self, idx: usize) {
        let Some(gui) = self.gui.as_ref() else {
            return; // headless — некому рисовать
        };
        let Some(root) = self.mods[idx].root.as_ref() else {
            return; // встроенный мод — панели регистрирует кодом
        };
        let dir = root.join("gui");
        let Ok(entries) = std::fs::read_dir(&dir) else {
            return;
        };
        let mod_id = self.mods[idx].id.as_str();
        let mut files: Vec<_> = entries.flatten().map(|e| e.path()).collect();
        files.sort();
        for path in files {
            if path.extension().and_then(|e| e.to_str()) != Some("json") {
                continue;
            }
            let text = match std::fs::read_to_string(&path) {
                Ok(t) => t,
                Err(err) => {
                    eprintln!("[Mods] cannot read {}: {err}", path.display());
                    continue;
                }
            };
            match ModPanel::parse_list(&text) {
                Ok(panels) => {
                    for panel in panels {
                        // `"open": true` — показать панель сразу (датамоды
                        // без кода не могут открыть её сами).
                        let open_now = panel.open;
                        let panel_id = panel.id.clone();
                        gui.upsert(mod_id, panel);
                        if open_now {
                            gui.open(mod_id, &panel_id);
                        }
                    }
                }
                Err(err) => {
                    eprintln!("[Mods] invalid {}: {err}", path.display());
                }
            }
        }
    }

    /// [`Mod::init`] для всех загруженных модов в порядке зависимостей.
    pub fn init_all(&mut self) -> Result<(), ModError> {
        let order = self.load_order.clone();
        for &idx in &order {
            let builtin = self.mods[idx].builtin;
            if self.mods[idx].state != ModState::Loaded {
                continue; // уже Failed — пропуск
            }
            if let Err(dep) = self.deps_satisfied(idx, |s| *s == ModState::Initialized) {
                self.fail(
                    idx,
                    &format!("skipped: dependency '{dep}' failed to initialize"),
                    builtin,
                )?;
                continue;
            }

            let mut ctx = self.context_for(idx);
            match self.mods[idx].module.init(&mut ctx) {
                Ok(()) => self.mods[idx].state = ModState::Initialized,
                Err(err) => {
                    // Начатая инициализация должна быть развернута.
                    self.mods[idx].module.shutdown(&mut ctx);
                    self.record_failure(idx, &err, builtin)?;
                }
            }
        }
        Ok(())
    }

    /// [`Mod::tick`] для активных модов в порядке зависимостей.
    pub fn tick_all(&mut self, dt: f32) {
        self.tick += 1;
        let order = self.load_order.clone();
        for &idx in &order {
            if self.mods[idx].state != ModState::Initialized {
                continue;
            }
            let mut ctx = self.context_for(idx);
            ctx.set_tick(self.tick);
            self.mods[idx].module.tick(&mut ctx, dt);
        }
    }

    /// [`Mod::shutdown`] в обратном порядке загрузки + выгрузка систем.
    pub fn shutdown_all(&mut self) {
        let mut order = self.load_order.clone();
        order.reverse();
        for &idx in &order {
            if self.mods[idx].state != ModState::Initialized {
                continue;
            }
            let mut ctx = self.context_for(idx);
            ctx.set_tick(self.tick);
            self.mods[idx].module.shutdown(&mut ctx);
            self.mods[idx].state = ModState::Shutdown;
            self.release_mod(&self.mods[idx].id.clone());
        }
    }

    // ===================== Доступ =====================

    /// Мод по идентификатору (как `&dyn Mod`).
    pub fn get(&self, id: &ModId) -> Option<&dyn Mod> {
        self.mods
            .iter()
            .find(|m| &m.id == id)
            .map(|m| m.module.as_ref())
    }

    /// Мод по идентификатору (мутируемая версия).
    pub fn get_mut(&mut self, id: &ModId) -> Option<&mut dyn Mod> {
        self.mods
            .iter_mut()
            .find(|m| &m.id == id)
            .map(|m| m.module.as_mut())
    }

    /// Типизированный доступ к моду (downcast к конкретной структуре).
    pub fn get_typed<T: Mod + 'static>(&self, id: &ModId) -> Option<&T> {
        self.get(id)?.as_any().downcast_ref::<T>()
    }

    /// Типизированный доступ (мутируемая версия).
    pub fn get_typed_mut<T: Mod + 'static>(&mut self, id: &ModId) -> Option<&mut T> {
        self.get_mut(id)?.as_any_mut().downcast_mut::<T>()
    }

    /// Состояние мода.
    pub fn state(&self, id: &ModId) -> Option<ModState> {
        self.mods.iter().find(|m| &m.id == id).map(|m| m.state.clone())
    }

    /// Манифесты всех модов в порядке регистрации.
    pub fn list(&self) -> Vec<&ModManifest> {
        self.mods.iter().map(|m| m.manifest()).collect()
    }

    /// Идентификаторы в порядке загрузки (зависимости раньше зависимых).
    pub fn load_order_ids(&self) -> Vec<ModId> {
        self.load_order.iter().map(|&i| self.mods[i].id.clone()).collect()
    }

    /// Ошибки нефатальных модов, накопленные при загрузке/инициализации.
    pub fn errors(&self) -> &[ModError] {
        &self.errors
    }

    /// Список глобальных модов (`side: "global"`) как `(id, version)`,
    /// отсортированный по id.
    ///
    /// Именно этот список уходит в сетевое рукопожатие: он должен совпасть
    /// у всех участников сеанса ([`verify_global_mods`]). Список включает и
    /// упавшие моды: важно совпадение *установленных* глобальных модов, а не
    /// их состояние на конкретной машине.
    pub fn global_mod_list(&self) -> Vec<(String, String)> {
        let mut list: Vec<(String, String)> = self
            .mods
            .iter()
            .filter(|m| m.manifest().side.is_global())
            .map(|m| {
                let manifest = m.manifest();
                (manifest.id.clone(), manifest.version.clone())
            })
            .collect();
        list.sort();
        list
    }

    /// Краткая сводка для лога: `id@version [state] side`.
    pub fn summary(&self) -> Vec<String> {
        self.mods
            .iter()
            .map(|m| {
                let manifest = m.manifest();
                let state = match &m.state {
                    ModState::Failed(reason) => format!("Failed({reason})"),
                    other => format!("{other:?}"),
                };
                format!(
                    "{}@{} [{state}] side={}",
                    manifest.id, manifest.version, manifest.side
                )
            })
            .collect()
    }

    // ===================== Внутреннее =====================

    fn context_for(&self, idx: usize) -> ModContext {
        ModContext::new(
            self.mods[idx].id.clone(),
            self.mods[idx].root.clone(),
            Rc::clone(&self.scheduler),
            Rc::clone(&self.events),
        )
        .with_services(self.graphics.clone(), self.gui.clone())
    }

    /// Проверяет, что все зависимости мода в состоянии, удовлетворяющем `ok`.
    /// Возвращает id первой «плохой» зависимости.
    fn deps_satisfied(&self, idx: usize, ok: impl Fn(&ModState) -> bool) -> Result<(), ModId> {
        for dep in &self.mods[idx].manifest().dependencies {
            // parse не может упасть: resolve_order уже валидировал зависимости.
            let dep_id = ModId::try_new(dep).expect("validated dependency");
            let state = self
                .mods
                .iter()
                .find(|m| m.id == dep_id)
                .map(|m| m.state.clone());
            match state {
                Some(s) if ok(&s) => {}
                _ => return Err(dep_id),
            }
        }
        Ok(())
    }

    /// Помечает мод неудачным; для встроенного мода ошибка фатальна.
    fn fail(&mut self, idx: usize, reason: &str, builtin: bool) -> Result<(), ModError> {
        let err = ModError::with_mod(self.mods[idx].id.clone(), reason);
        if builtin {
            self.errors.push(err.clone());
            return Err(err);
        }
        self.errors.push(err);
        self.mods[idx].state = ModState::Failed(reason.to_string());
        Ok(())
    }

    /// То же для ошибок из [`Mod::load`]/[`Mod::init`].
    fn record_failure(&mut self, idx: usize, err: &ModError, builtin: bool) -> Result<(), ModError> {
        self.errors.push(err.clone());
        if builtin {
            return Err(err.clone());
        }
        self.mods[idx].state = ModState::Failed(err.message().to_string());
        Ok(())
    }

    /// Убирает системы, очередь событий и ресурсы рендера/GUI выгруженного мода.
    fn release_mod(&mut self, id: &ModId) {
        self.scheduler.borrow_mut().remove_systems_of(id);
        self.events.borrow_mut().unsubscribe(id);
        if let Some(gui) = self.gui.as_ref() {
            gui.remove_mod(id.as_str());
        }
        if let Some(graphics) = self.graphics.as_ref() {
            graphics.release_mod(id.as_str());
        }
    }
}

/// Сверка списков глобальных модов хоста и клиента при подключении.
///
/// Оба списка — результат [`ModRegistry::global_mod_list`] (отсортированы
/// по id). При любом расхождении клиент получает отказ с понятной причиной:
///
/// - мод есть у хоста, но отсутствует у клиента (и наоборот);
/// - версии одного мода различаются.
///
/// `server`- и `client`-моды в списке не участвуют: генерация приходит с
/// хоста, а клиентские шейдеры не влияют на мир.
pub fn verify_global_mods(
    host: &[(String, String)],
    client: &[(String, String)],
) -> Result<(), ModError> {
    for (id, host_ver) in host {
        match client.iter().find(|(cid, _)| cid == id) {
            None => {
                return Err(ModError::new(format!(
                    "global mod '{id}@{host_ver}' is missing on client"
                )))
            }
            Some((_, client_ver)) if client_ver != host_ver => {
                return Err(ModError::new(format!(
                    "global mod '{id}' version mismatch: host {host_ver}, client {client_ver}"
                )))
            }
            Some(_) => {}
        }
    }
    for (id, client_ver) in client {
        if !host.iter().any(|(hid, _)| hid == id) {
            return Err(ModError::new(format!(
                "global mod '{id}@{client_ver}' is missing on host"
            )));
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use std::cell::RefCell;
    use std::rc::Rc;

    use super::super::api::Mod;
    use super::super::manifest::{ModError, ModManifest};
    use super::*;

    /// Тестовый мод: пишет вызовы жизненного цикла в общий журнал.
    struct TestMod {
        manifest: ModManifest,
        log: Rc<RefCell<Vec<String>>>,
        fail_load: bool,
        fail_init: bool,
    }

    impl TestMod {
        fn new(id: &str, log: Rc<RefCell<Vec<String>>>) -> Self {
            Self {
                manifest: ModManifest::new(id, id, "1.0.0"),
                log,
                fail_load: false,
                fail_init: false,
            }
        }

        fn with_dependency(mut self, dep: &str) -> Self {
            self.manifest = self.manifest.with_dependency(dep);
            self
        }
    }

    impl Mod for TestMod {
        fn manifest(&self) -> &ModManifest {
            &self.manifest
        }

        fn load(&mut self, ctx: &mut ModContext) -> Result<(), ModError> {
            if self.fail_load {
                return Err(ModError::with_mod(ctx.id().clone(), "load boom"));
            }
            self.log.borrow_mut().push(format!("load:{}", ctx.id()));
            Ok(())
        }

        fn init(&mut self, ctx: &mut ModContext) -> Result<(), ModError> {
            if self.fail_init {
                return Err(ModError::with_mod(ctx.id().clone(), "init boom"));
            }
            self.log.borrow_mut().push(format!("init:{}", ctx.id()));
            Ok(())
        }

        fn tick(&mut self, ctx: &mut ModContext, _dt: f32) {
            self.log.borrow_mut().push(format!("tick:{}", ctx.id()));
        }

        fn shutdown(&mut self, ctx: &mut ModContext) {
            self.log.borrow_mut().push(format!("shutdown:{}", ctx.id()));
        }

        fn as_any(&self) -> &dyn std::any::Any {
            self
        }

        fn as_any_mut(&mut self) -> &mut dyn std::any::Any {
            self
        }
    }

    fn push(registry: &mut ModRegistry, module: TestMod) {
        registry
            .push(Box::new(module), None, None, true)
            .expect("push");
    }

    #[test]
    fn dependencies_load_and_shutdown_in_order() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();
        // Регистрируем зависимое раньше зависимости — порядок обязан
        // выправиться топологической сортировкой.
        push(
            &mut registry,
            TestMod::new("app", log.clone()).with_dependency("base"),
        );
        push(&mut registry, TestMod::new("base", log.clone()));

        registry.load_all().expect("load");
        registry.init_all().expect("init");
        registry.tick_all(0.016);
        registry.shutdown_all();

        assert_eq!(
            *log.borrow(),
            vec![
                "load:base",
                "load:app",
                "init:base",
                "init:app",
                "tick:base",
                "tick:app",
                // shutdown — в обратном порядке загрузки
                "shutdown:app",
                "shutdown:base",
            ]
        );
        assert_eq!(registry.state(&ModId::new("base")), Some(ModState::Shutdown));
    }

    #[test]
    fn missing_dependency_is_fatal() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();
        push(
            &mut registry,
            TestMod::new("app", log.clone()).with_dependency("ghost"),
        );
        let err = registry.load_all().expect_err("must fail");
        assert!(err.message().contains("ghost"), "{err}");
    }

    #[test]
    fn dependency_cycle_is_fatal() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();
        push(
            &mut registry,
            TestMod::new("a", log.clone()).with_dependency("b"),
        );
        push(
            &mut registry,
            TestMod::new("b", log.clone()).with_dependency("a"),
        );
        let err = registry.load_all().expect_err("must fail");
        assert!(err.message().contains("cycle"), "{err}");
    }

    #[test]
    fn builtin_failure_is_fatal_and_disk_failure_degrades() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();

        // Дисковой (не встроенный) мод с падающим init.
        let mut broken = TestMod::new("broken", log.clone());
        broken.fail_init = true;
        registry
            .push(Box::new(broken), Some(PathBuf::from("mods/broken")), None, false)
            .expect("push");
        // Его зависимый (тоже дисковой) тоже должен быть пропущен.
        let dependent = TestMod::new("client-of-broken", log.clone()).with_dependency("broken");
        registry
            .push(Box::new(dependent), None, None, false)
            .expect("push");

        registry.load_all().expect("load");
        registry.init_all().expect("init — дисковая ошибка не фатальна");

        assert_eq!(
            registry.state(&ModId::new("broken")),
            Some(ModState::Failed("init boom".to_string()))
        );
        assert!(registry
            .state(&ModId::new("client-of-broken"))
            .expect("state")
            .is_failed());
        assert_eq!(registry.errors().len(), 2);

        // Встроенный мод с падающим load — фатально.
        let mut bad_builtin = TestMod::new("core", log.clone());
        bad_builtin.fail_load = true;
        let mut registry2 = ModRegistry::new();
        registry2
            .push(Box::new(bad_builtin), None, None, true)
            .expect("push");
        assert!(registry2.load_all().is_err());
    }

    #[test]
    fn typed_access_downcasts() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();
        push(&mut registry, TestMod::new("app", log));
        let id = ModId::new("app");
        assert!(registry.get_typed::<TestMod>(&id).is_some());
        assert!(registry.get_typed::<super::super::api::DataMod>(&id).is_none());
    }

    #[test]
    fn summary_lists_states() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut registry = ModRegistry::new();
        push(&mut registry, TestMod::new("app", log));
        registry.load_all().expect("load");
        let summary = registry.summary();
        assert_eq!(summary.len(), 1);
        assert!(summary[0].starts_with("app@1.0.0 [Loaded]"), "{summary:?}");
    }

    /// Мод с заданной стороной и версией.
    fn side_mod(id: &str, version: &str, side: super::super::manifest::ModSide) -> TestMod {
        let mut m = TestMod::new(id, Rc::new(RefCell::new(Vec::new())));
        m.manifest = m.manifest.with_side(side).with_version(version);
        m
    }

    #[test]
    fn global_mod_list_contains_only_global_sorted() {
        let mut registry = ModRegistry::new();
        push(
            &mut registry,
            side_mod("zeta", "2.0", super::super::manifest::ModSide::Global),
        );
        push(
            &mut registry,
            side_mod("alpha", "1.0", super::super::manifest::ModSide::Global),
        );
        push(
            &mut registry,
            side_mod("gfx", "1.0", super::super::manifest::ModSide::Client),
        );
        push(
            &mut registry,
            side_mod("gen", "1.0", super::super::manifest::ModSide::Server),
        );
        registry.load_all().expect("load");
        registry.init_all().expect("init");

        assert_eq!(
            registry.global_mod_list(),
            vec![
                ("alpha".to_string(), "1.0".to_string()),
                ("zeta".to_string(), "2.0".to_string()),
            ]
        );
    }

    #[test]
    fn global_mod_list_includes_failed_mods() {
        // Важен установленный набор, а не состояние: упавший глобальный мод
        // всё равно требует одинаковой установки у всех участников.
        let mut registry = ModRegistry::new();
        let mut broken = side_mod("broken-global", "1.0", super::super::manifest::ModSide::Global);
        broken.fail_load = true;
        registry
            .push(Box::new(broken), None, None, false)
            .expect("push");
        registry.load_all().expect("load — дисковая ошибка не фатальна");
        assert_eq!(
            registry.global_mod_list(),
            vec![("broken-global".to_string(), "1.0".to_string())]
        );
    }

    #[test]
    fn verify_global_mods_accepts_equal_lists() {
        let list = vec![("a".to_string(), "1.0".to_string())];
        assert!(verify_global_mods(&list, &list).is_ok());
        assert!(verify_global_mods(&[], &[]).is_ok());
        // Порядок не важен — списки сравниваются как множества.
        let unordered = vec![
            ("b".to_string(), "2.0".to_string()),
            ("a".to_string(), "1.0".to_string()),
        ];
        let mut sorted = unordered.clone();
        sorted.sort();
        assert!(verify_global_mods(&sorted, &unordered).is_ok());
    }

    #[test]
    fn verify_global_mods_reports_mismatches() {
        let host = vec![("shared".to_string(), "1.0".to_string())];
        // Клиенту не хватает мода.
        let err = verify_global_mods(&host, &[]).expect_err("must fail");
        assert!(err.message().contains("missing on client"), "{err}");
        // Версии различаются.
        let other_ver = vec![("shared".to_string(), "1.1".to_string())];
        let err = verify_global_mods(&host, &other_ver).expect_err("must fail");
        assert!(err.message().contains("version mismatch"), "{err}");
        // У клиента лишний мод.
        let extra = vec![
            ("shared".to_string(), "1.0".to_string()),
            ("extra".to_string(), "3.0".to_string()),
        ];
        let err = verify_global_mods(&host, &extra).expect_err("must fail");
        assert!(err.message().contains("missing on host"), "{err}");
    }
}
