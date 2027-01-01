//! ECS-планировщик движка: моды регистрируют системы, планировщик гоняет
//! их по стадиям над `hecs::World` в игровом цикле.
//!
//! Система — объект, реализующий [`EcsSystem`]. Порядок внутри стадии —
//! порядок регистрации (стабильный): встроенные ядроигровые системы
//! регистрируются первыми и всегда отрабатывают раньше модовых.

use std::cell::RefCell;
use std::rc::Rc;

use super::events::EventBus;
use super::manifest::ModId;

/// Стадия исполнения системы внутри тика.
#[derive(Copy, Clone, PartialEq, Eq, PartialOrd, Ord, Debug, Default)]
pub enum SystemStage {
    /// До ядра симуляции (ввод, подготовка).
    PreUpdate,
    /// Основная симуляция (по умолчанию).
    #[default]
    Update,
    /// После ядра (камера, синхронизация, очистка).
    PostUpdate,
}

/// Контекст одного запуска системы: параметры тика, шина событий и
/// `extras` — любой дополнительный объект, который передаёт владелец
/// планировщика (в игре это `SimParams` с миром и множителями).
pub struct SystemContext<'a> {
    pub dt: f32,
    pub tick: i64,
    pub events: &'a mut EventBus,
    pub extras: &'a mut dyn std::any::Any,
}

impl<'a> SystemContext<'a> {
    pub fn new(
        dt: f32,
        tick: i64,
        events: &'a mut EventBus,
        extras: &'a mut dyn std::any::Any,
    ) -> Self {
        Self {
            dt,
            tick,
            events,
            extras,
        }
    }

    /// Доступ к дополнительным параметрам тика с проверкой типа.
    pub fn extras_mut<T: std::any::Any>(&mut self) -> Option<&mut T> {
        self.extras.downcast_mut::<T>()
    }
}

/// ECS-система: именованный объект, исполняемый над миром каждый тик.
pub trait EcsSystem {
    /// Стабильное имя системы (уникально в планировщике при
    /// [`SystemScheduler::register_unique`]). Формат — `"<мод>.<система>"`.
    fn name(&self) -> &str;

    /// Стадия исполнения. По умолчанию — [`SystemStage::Update`].
    fn stage(&self) -> SystemStage {
        SystemStage::Update
    }

    /// Один прогон системы.
    fn run(&mut self, world: &mut hecs::World, ctx: &mut SystemContext<'_>);
}

/// Система из замыкания — удобный способ завернуть свободную функцию
/// в [`EcsSystem`] без отдельного типа.
pub struct FunctionSystem {
    name: String,
    stage: SystemStage,
    f: Box<dyn FnMut(&mut hecs::World, &mut SystemContext<'_>)>,
}

impl FunctionSystem {
    pub fn new(
        name: impl Into<String>,
        f: impl FnMut(&mut hecs::World, &mut SystemContext<'_>) + 'static,
    ) -> Self {
        Self {
            name: name.into(),
            stage: SystemStage::Update,
            f: Box::new(f),
        }
    }

    pub fn with_stage(mut self, stage: SystemStage) -> Self {
        self.stage = stage;
        self
    }
}

impl EcsSystem for FunctionSystem {
    fn name(&self) -> &str {
        &self.name
    }

    fn stage(&self) -> SystemStage {
        self.stage
    }

    fn run(&mut self, world: &mut hecs::World, ctx: &mut SystemContext<'_>) {
        (self.f)(world, ctx);
    }
}

struct ScheduledSystem {
    owner: ModId,
    system: Box<dyn EcsSystem>,
    /// Порядок регистрации внутри стадии (стабильная сортировка).
    seq: usize,
}

/// Планировщик ECS-систем. Общие для всех модов ячейка —
/// `Rc<RefCell<SystemScheduler>>`, которой владеет реестр модов и
/// которая передаётся в игровой цикл.
#[derive(Default)]
pub struct SystemScheduler {
    systems: Vec<ScheduledSystem>,
    /// Регистрации, сделанные во время прогона (реентерабельность:
    /// система не может занять `RefMut` планировщика, пока тот работает).
    pending: Vec<ScheduledSystem>,
    next_seq: usize,
    running: bool,
}

impl SystemScheduler {
    pub fn new() -> Self {
        Self::default()
    }

    /// Регистрирует систему от имени мода. Возвращает имя системы.
    pub fn register(&mut self, owner: ModId, system: Box<dyn EcsSystem>) -> String {
        let name = system.name().to_string();
        let entry = ScheduledSystem {
            owner,
            system,
            seq: self.next_seq,
        };
        self.next_seq += 1;
        if self.running {
            // Система регистрирует другую систему во время прогона —
            // отложим до конца текущего прогона.
            self.pending.push(entry);
        } else {
            self.systems.push(entry);
        }
        name
    }

    /// Регистрирует систему, пропуская, если система с таким именем уже
    /// есть (идемпотентная регистрация ядровых систем).
    /// Возвращает `true`, если система была добавлена.
    pub fn register_unique(&mut self, owner: ModId, system: Box<dyn EcsSystem>) -> bool {
        let name = system.name().to_string();
        if self.system_names().iter().any(|(n, _)| *n == name) {
            return false;
        }
        self.register(owner, system);
        true
    }

    /// Все зарегистрированные системы в порядке исполнения:
    /// `(имя, владелец)`.
    pub fn system_names(&self) -> Vec<(String, ModId)> {
        let mut all: Vec<(usize, String, ModId)> = self
            .systems
            .iter()
            .map(|s| (s.seq, s.system.name().to_string(), s.owner.clone()))
            .collect();
        all.sort_by_key(|(seq, _, _)| *seq);
        all.into_iter().map(|(_, n, o)| (n, o)).collect()
    }

    /// Удаляет все системы, зарегистрированные указанным модом
    /// (вызывается при выгрузке мода).
    pub fn remove_systems_of(&mut self, owner: &ModId) {
        self.systems.retain(|s| &s.owner != owner);
        self.pending.retain(|s| &s.owner != owner);
    }

    /// Прогоняет одну стадию в порядке регистрации.
    pub fn run_stage(&mut self, world: &mut hecs::World, stage: SystemStage, ctx: &mut SystemContext<'_>) {
        struct ResetGuard<'a>(&'a mut bool);
        impl Drop for ResetGuard<'_> {
            fn drop(&mut self) {
                *self.0 = false;
            }
        }

        self.running = true;
        let _reset = ResetGuard(&mut self.running);

        // Индексы фиксируем заранее: `run` берёт `&mut` к системе, а во
        // время прогона могут добавиться отложенные записи.
        let indices: Vec<usize> = (0..self.systems.len())
            .filter(|&i| self.systems[i].system.stage() == stage)
            .collect();
        for i in indices {
            self.systems[i].system.run(world, ctx);
        }

        drop(_reset);
        self.flush_pending();
    }

    /// Прогоняет все стадии в порядке `PreUpdate → Update → PostUpdate`.
    pub fn run_all(&mut self, world: &mut hecs::World, ctx: &mut SystemContext<'_>) {
        for stage in [
            SystemStage::PreUpdate,
            SystemStage::Update,
            SystemStage::PostUpdate,
        ] {
            self.run_stage(world, stage, ctx);
        }
    }

    fn flush_pending(&mut self) {
        if self.pending.is_empty() {
            return;
        }
        let pending = std::mem::take(&mut self.pending);
        self.systems.extend(pending);
    }
}

/// Общая (для реестра модов и игрового цикла) ячейка планировщика.
pub type SharedScheduler = Rc<RefCell<SystemScheduler>>;

#[cfg(test)]
mod tests {
    use super::*;

    /// Система, записывающая порядок запусков в общий вектор.
    struct Recorder {
        name: &'static str,
        stage: SystemStage,
        log: Rc<RefCell<Vec<String>>>,
    }

    impl EcsSystem for Recorder {
        fn name(&self) -> &str {
            self.name
        }

        fn stage(&self) -> SystemStage {
            self.stage
        }

        fn run(&mut self, _world: &mut hecs::World, _ctx: &mut SystemContext<'_>) {
            self.log.borrow_mut().push(self.name.to_string());
        }
    }

    fn ctx<'a>(events: &'a mut EventBus, extras: &'a mut dyn std::any::Any) -> SystemContext<'a> {
        SystemContext::new(0.016, 0, events, extras)
    }

    #[test]
    fn stages_run_in_order_then_registration_order() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut sched = SystemScheduler::new();
        let owner = ModId::new("test");

        sched.register(
            owner.clone(),
            Box::new(Recorder {
                name: "update-1",
                stage: SystemStage::Update,
                log: log.clone(),
            }),
        );
        sched.register(
            owner.clone(),
            Box::new(Recorder {
                name: "pre",
                stage: SystemStage::PreUpdate,
                log: log.clone(),
            }),
        );
        sched.register(
            owner.clone(),
            Box::new(Recorder {
                name: "update-2",
                stage: SystemStage::Update,
                log: log.clone(),
            }),
        );
        sched.register(
            owner.clone(),
            Box::new(Recorder {
                name: "post",
                stage: SystemStage::PostUpdate,
                log: log.clone(),
            }),
        );

        let mut world = hecs::World::new();
        let mut events = EventBus::new();
        let mut extras = ();
        sched.run_all(&mut world, &mut ctx(&mut events, &mut extras));

        assert_eq!(
            *log.borrow(),
            vec!["pre", "update-1", "update-2", "post"]
        );
    }

    #[test]
    fn register_unique_skips_duplicates() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut sched = SystemScheduler::new();
        let owner = ModId::new("test");
        let make = |log: Rc<RefCell<Vec<String>>>| {
            Box::new(Recorder {
                name: "same",
                stage: SystemStage::Update,
                log,
            }) as Box<dyn EcsSystem>
        };

        assert!(sched.register_unique(owner.clone(), make(log.clone())));
        assert!(!sched.register_unique(owner.clone(), make(log.clone())));
        assert_eq!(sched.system_names().len(), 1);

        let mut world = hecs::World::new();
        let mut events = EventBus::new();
        let mut extras = ();
        sched.run_all(&mut world, &mut ctx(&mut events, &mut extras));
        assert_eq!(log.borrow().len(), 1, "дубликат не должен был запуститься");
    }

    #[test]
    fn remove_systems_of_drops_owner_systems() {
        let log = Rc::new(RefCell::new(Vec::new()));
        let mut sched = SystemScheduler::new();
        let keep = ModId::new("keep");
        let drop = ModId::new("drop");
        sched.register(
            keep.clone(),
            Box::new(Recorder {
                name: "kept",
                stage: SystemStage::Update,
                log: log.clone(),
            }),
        );
        sched.register(
            drop.clone(),
            Box::new(Recorder {
                name: "removed",
                stage: SystemStage::Update,
                log: log.clone(),
            }),
        );

        sched.remove_systems_of(&drop);
        assert_eq!(sched.system_names().len(), 1);

        let mut world = hecs::World::new();
        let mut events = EventBus::new();
        let mut extras = ();
        sched.run_all(&mut world, &mut ctx(&mut events, &mut extras));
        assert_eq!(*log.borrow(), vec!["kept"]);
    }

    #[test]
    fn extras_downcast_gives_typed_params() {
        let mut sched = SystemScheduler::new();
        let got = Rc::new(RefCell::new(None));
        struct Probe {
            got: Rc<RefCell<Option<u32>>>,
        }
        impl EcsSystem for Probe {
            fn name(&self) -> &str {
                "probe"
            }
            fn run(&mut self, _w: &mut hecs::World, ctx: &mut SystemContext<'_>) {
                *self.got.borrow_mut() = ctx.extras_mut::<u32>().copied();
            }
        }
        sched.register(ModId::new("test"), Box::new(Probe { got: got.clone() }));

        let mut world = hecs::World::new();
        let mut events = EventBus::new();
        let mut value = 42u32;
        sched.run_all(&mut world, &mut ctx(&mut events, &mut value));
        assert_eq!(*got.borrow(), Some(42));
    }
}
