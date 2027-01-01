//! Ядроигровые ECS-системы как объекты планировщика движка.
//!
//! Симуляция игрока (ввод → прыжки → гравитация → движение → коллизии →
//! камера → очистка буфера прыжков) зарегистрирована в общем
//! [`SystemScheduler`] через [`register_core_systems`]: и ядро игры, и
//! внешние моды живут в одном ECS-пайплайне и исполняются в одном порядке.
//!
//! Системы получают параметры тика через [`SimParams`] (передаётся владельцем
//! планировщика в `SystemContext::extras` — движок не знает игровых типов,
//! поэтому мир и множители приходят как «дополнительный» объект).

use std::sync::Arc;

use glam::Vec2;

use factoryzation_common::ecs::components::CMoveInput;
use factoryzation_engine::modding::{EcsSystem, ModContext, SystemContext};

use crate::ecs::{
    camera_sync_system, collision_system, gravity_system, jump_system, movement_system,
    player_input_system,
};
use crate::world::VoxelWorld;

/// Параметры тика симуляции. Владелец планировщика (см.
/// [`crate::ecs::WorldFacade::update_systems`]) создаёт их на каждый шаг и
/// передаёт системам через `SystemContext::extras`.
#[derive(Default)]
pub struct SimParams {
    /// Мир, над которым идёт симуляция (пока мир не создан — `None`,
    /// системы пропускают шаг).
    pub voxel_world: Option<Arc<VoxelWorld>>,
    pub wind: Vec2,
    pub aspect_ratio: f32,
    pub move_speed_scale: f32,
    pub speed_scale: f32,
}

// ===================== Адаптеры свободных функций =====================

/// `game.player_input` — применяет ввод к компонентам игроков.
struct PlayerInputAdapter;

impl EcsSystem for PlayerInputAdapter {
    fn name(&self) -> &str {
        "game.player_input"
    }

    fn run(&mut self, world: &mut archetypes::World, _ctx: &mut SystemContext<'_>) {
        player_input_system::PlayerInputSystem::update(world);
    }
}

/// `game.jump` — прыжки и parkour-состояния.
struct JumpAdapter;

impl EcsSystem for JumpAdapter {
    fn name(&self) -> &str {
        "game.jump"
    }

    fn run(&mut self, world: &mut archetypes::World, ctx: &mut SystemContext<'_>) {
        jump_system::update(world, ctx.dt);
    }
}

/// `game.gravity` — интеграция гравитации с учётом множителя скорости.
struct GravityAdapter;

impl EcsSystem for GravityAdapter {
    fn name(&self) -> &str {
        "game.gravity"
    }

    fn run(&mut self, world: &mut archetypes::World, ctx: &mut SystemContext<'_>) {
        let dt = ctx.dt;
        let Some(params) = ctx.extras_mut::<SimParams>() else {
            return;
        };
        let speed_scale = params.speed_scale;
        gravity_system::update(world, dt, speed_scale);
    }
}

/// `game.movement` — перемещение, ветер, стены, пристенные бега.
struct MovementAdapter;

impl EcsSystem for MovementAdapter {
    fn name(&self) -> &str {
        "game.movement"
    }

    fn run(&mut self, world: &mut archetypes::World, ctx: &mut SystemContext<'_>) {
        let dt = ctx.dt;
        let Some(params) = ctx.extras_mut::<SimParams>() else {
            return;
        };
        let Some(voxel_world) = params.voxel_world.as_deref() else {
            return;
        };
        let wind = params.wind;
        let move_speed_scale = params.move_speed_scale;
        let speed_scale = params.speed_scale;
        movement_system::update(world, dt, voxel_world, wind, move_speed_scale, speed_scale);
    }
}

/// `game.collision` — столкновения с воксельным миром.
struct CollisionAdapter;

impl EcsSystem for CollisionAdapter {
    fn name(&self) -> &str {
        "game.collision"
    }

    fn run(&mut self, world: &mut archetypes::World, ctx: &mut SystemContext<'_>) {
        let dt = ctx.dt;
        let Some(params) = ctx.extras_mut::<SimParams>() else {
            return;
        };
        let Some(voxel_world) = params.voxel_world.as_deref() else {
            return;
        };
        collision_system::update(world, dt, voxel_world);
    }
}

/// `game.camera_sync` — позиция камеры, FOV, матрицы вида.
struct CameraSyncAdapter;

impl EcsSystem for CameraSyncAdapter {
    fn name(&self) -> &str {
        "game.camera_sync"
    }

    fn run(&mut self, world: &mut archetypes::World, ctx: &mut SystemContext<'_>) {
        let dt = ctx.dt;
        let aspect_ratio = ctx
            .extras_mut::<SimParams>()
            .map(|p| p.aspect_ratio)
            .unwrap_or(1.777_777_8);
        camera_sync_system::update(world, dt, aspect_ratio);
    }
}

/// `game.clear_jump_pressed` — одноразовый флаг прыжка сбрасывается в конце
/// шага, чтобы он не «утёк» в следующий тик.
struct ClearJumpPressedAdapter;

impl EcsSystem for ClearJumpPressedAdapter {
    fn name(&self) -> &str {
        "game.clear_jump_pressed"
    }

    fn run(&mut self, world: &mut archetypes::World, _ctx: &mut SystemContext<'_>) {
        // CMoveInput есть только у игроков (локальных и удалённых) —
        // запрос по миру эквивалентен прежнему обходу списка id.
        let mut query = world.query::<&mut CMoveInput>();
        for (_, input) in query.iter() {
            input.jump_pressed = false;
        }
    }
}

// ===================== Регистрация =====================

/// Порядок ядроигровых систем внутри стадии `Update` (важен для
/// детерминизма мультиплеера): ввод, прыжки, гравитация, движение,
/// коллизии, камера, очистка буфера прыжков.
const CORE_SYSTEMS: &[&str] = &[
    "game.player_input",
    "game.jump",
    "game.gravity",
    "game.movement",
    "game.collision",
    "game.camera_sync",
    "game.clear_jump_pressed",
];

/// Регистрирует ядроигровые ECS-системы в планировщик от имени мода
/// `factoryzation`. Идемпотентно: повторный вызов (модом и одиночным
/// [`crate::ecs::WorldFacade`]) не создаёт дубликатов.
///
/// Возвращает имена *ново* зарегистрированных систем.
pub fn register_core_systems(ctx: &ModContext) -> Vec<String> {
    let existing: Vec<String> = ctx
        .scheduler()
        .borrow()
        .system_names()
        .into_iter()
        .map(|(name, _)| name)
        .collect();

    let systems: Vec<Box<dyn EcsSystem>> = vec![
        Box::new(PlayerInputAdapter),
        Box::new(JumpAdapter),
        Box::new(GravityAdapter),
        Box::new(MovementAdapter),
        Box::new(CollisionAdapter),
        Box::new(CameraSyncAdapter),
        Box::new(ClearJumpPressedAdapter),
    ];

    let mut registered = Vec::new();
    for system in systems {
        let name = system.name().to_string();
        if existing.contains(&name) {
            continue;
        }
        ctx.register_system_boxed(system);
        registered.push(name);
    }
    registered
}

/// Имена ядроигровых систем (для диагностики и тестов).
pub fn core_system_names() -> &'static [&'static str] {
    CORE_SYSTEMS
}
