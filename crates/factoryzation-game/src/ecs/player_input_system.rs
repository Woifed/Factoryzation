use std::sync::atomic::{AtomicU32, Ordering};

use glam::Vec3;

use factoryzation_common::ecs::components::{
    CArmor, CMoveInput, CPhysics, CParkour, CVelocity, ArmorType, MovementState,
    PlayerMovementState,
};

const FLY_TOGGLE_WINDOW: f32 = 0.3;

/// Окно двойного пробела для переключения полёта (атомарно — система
/// статическая, состояние живёт между кадрами).
static FLY_TOGGLE_WINDOW_LEFT: AtomicU32 = AtomicU32::new(0);

/// Сырой опрос устройств за кадр — заполняется клиентским слоем, никаких
/// решений о геймплее не содержит.
#[derive(Clone, Copy, Debug, Default)]
pub struct InputSnapshot {
    pub move_direction: Vec3,
    pub space_held: bool,
    pub space_pressed: bool,
    pub sprint_held: bool,
    pub crouch_held: bool,
    pub creative_mode: bool,
    pub spectator_mode: bool,
    pub yaw: f32,
    pub pitch: f32,
}

/// Переводит сырой ввод в [`CMoveInput`] локального игрока: состояние полёта
/// (двойной пробел в креативе, форс-полёт наблюдателя), вертикальные кнопки
/// полёта и перки брони. Единственная точка, где устройство-ввод превращается
/// в ECS-состояние.
pub struct PlayerInputSystem;

impl PlayerInputSystem {
    /// Перки брони; выполняется каждый кадр независимо от ввода.
    pub fn update(world: &mut archetypes::World) {
        let mut query = world.query::<(&mut CMoveInput, &mut CVelocity, &mut CPhysics, &mut CParkour, &mut CArmor)>();
        for (_entity, (_input, _vel, _phys, parkour, armor)) in query.iter() {
            armor.tool_speed_multiplier = if armor.armor_type == ArmorType::Mining {
                2.0
            } else {
                1.0
            };
            parkour.max_jumps = if armor.armor_type == ArmorType::Parkour { 2 } else { 1 };
        }
    }

    /// Применить снимок ввода к локальному игроку и вернуть итоговый
    /// [`CMoveInput`] (клиент отправляет его по сети).
    /// `allow_write == false` имитирует паузу/смерть: состояние сущности не
    /// трогается, но результат всё же возвращается.
    pub fn apply_local_input(
        world: &mut archetypes::World,
        snapshot: &InputSnapshot,
        dt: f32,
        allow_write: bool,
    ) -> CMoveInput {
        let s = *snapshot;
        let window = f32::from_bits(FLY_TOGGLE_WINDOW_LEFT.load(Ordering::Relaxed));
        let mut fly_toggle_window = (0.0f32).max(window - dt);

        let mut result = CMoveInput::default();
        let mut local_entity: Option<archetypes::Entity> = None;
        let mut found = false;
        let mut fly_held = false;

        {
            let mut query = world.query::<&mut CParkour>();
            for (entity, parkour) in query.iter() {
                if found {
                    continue;
                }
                found = true;
                local_entity = Some(entity);

                // Креатив: двойной пробел переключает полёт (вход только из
                // Normal, выход — только из Flying, чтобы не ломать WallRunning).
                if s.creative_mode && !s.spectator_mode && s.space_pressed {
                    if fly_toggle_window > 0.0 {
                        if parkour.state == PlayerMovementState::Flying {
                            MovementState::exit(parkour);
                        } else if parkour.state == PlayerMovementState::Normal {
                            MovementState::try_enter(parkour, PlayerMovementState::Flying);
                        }
                        fly_toggle_window = 0.0;
                    } else {
                        fly_toggle_window = FLY_TOGGLE_WINDOW;
                    }
                }

                // Наблюдатель обязан летать всегда.
                if s.spectator_mode && parkour.state != PlayerMovementState::Flying {
                    MovementState::try_enter(parkour, PlayerMovementState::Flying);
                }

                fly_held = s.spectator_mode || parkour.state == PlayerMovementState::Flying;
            }
        }

        FLY_TOGGLE_WINDOW_LEFT.store(fly_toggle_window.to_bits(), Ordering::Relaxed);

        let Some(local_entity) = local_entity else {
            return CMoveInput::default();
        };

        result = CMoveInput {
            move_direction: s.move_direction,
            jump_pressed: false,
            sprint_held: s.sprint_held,
            crouch_held: s.crouch_held,
            fly_held,
            fly_up_held: fly_held && s.space_held,
            fly_down_held: fly_held && s.crouch_held,
            yaw: s.yaw,
            pitch: s.pitch,
            ..Default::default()
        };
        if allow_write {
            world.insert_one(local_entity, result);
        }
        result
    }
}
