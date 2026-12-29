use glam::{Mat4, Vec3};

use crate::inventory::Inventory;
use crate::items::item_registry::ItemId;
pub use crate::math::types::ArmorType;
use crate::world::block::BlockId;

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CPosition {
    pub value: Vec3,
}

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CVelocity {
    pub value: Vec3,
}

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub struct CPlayerTag;

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub struct CRemotePlayer;

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub struct CCamera;

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub enum PlayerMovementState {
    #[default]
    Normal,
    Flying,
    WallRunning,
}

pub struct MovementState;

impl MovementState {
    pub fn try_enter(parkour: &mut CParkour, next: PlayerMovementState) -> bool {
        if next == PlayerMovementState::Normal {
            return false;
        }
        if parkour.state != PlayerMovementState::Normal {
            return false;
        }
        parkour.state = next;
        true
    }

    pub fn exit(parkour: &mut CParkour) {
        parkour.state = PlayerMovementState::Normal;
    }
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CPhysics {
    pub is_grounded: bool,
    pub was_crouch_held: bool,
    pub is_force_crouching: bool,
    // Per-entity noclip (spectator). Раньше noclip был глобальным флагом
    // машины-хоста и распространялся на ВСЕХ игроков на сервере.
    pub no_clip: bool,
    pub gravity: f32,
    pub terminal_velocity: f32,
}

impl Default for CPhysics {
    fn default() -> Self {
        Self {
            is_grounded: false,
            was_crouch_held: false,
            is_force_crouching: false,
            no_clip: false,
            gravity: -30.0,
            terminal_velocity: -50.0,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CMoveInput {
    pub move_direction: Vec3,
    pub jump_pressed: bool,
    pub sprint_held: bool,
    pub crouch_held: bool,
    pub fly_held: bool,
    pub fly_up_held: bool,
    pub fly_down_held: bool,
    pub yaw: f32,
    pub pitch: f32,
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CParkour {
    pub jump_count: i32,
    pub max_jumps: i32,
    pub wall_run_timer: f32,
    pub state: PlayerMovementState,
    pub wall_normal: Vec3,
    pub last_wall_normal: Vec3,
    pub time_since_grounded: f32,
    pub wall_sprint_active: bool,
    pub is_sprinting: bool,
    pub wall_run_tilt: f32,
    pub wall_jump_kick_velocity: Vec3,
    pub wall_jump_boost_timer: f32,
    pub wall_run_fov_buffer_timer: f32,
}

impl Default for CParkour {
    fn default() -> Self {
        Self {
            jump_count: 0,
            max_jumps: 1,
            wall_run_timer: 0.0,
            state: PlayerMovementState::Normal,
            wall_normal: Vec3::ZERO,
            last_wall_normal: Vec3::ZERO,
            time_since_grounded: 0.0,
            wall_sprint_active: false,
            is_sprinting: false,
            wall_run_tilt: 0.0,
            wall_jump_kick_velocity: Vec3::ZERO,
            wall_jump_boost_timer: 0.0,
            wall_run_fov_buffer_timer: 0.0,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CArmor {
    pub armor_type: ArmorType,
    pub tool_speed_multiplier: f32,
}

impl Default for CArmor {
    fn default() -> Self {
        Self {
            armor_type: ArmorType::None,
            tool_speed_multiplier: 1.0,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CEyePosition {
    pub value: Vec3,
}

#[derive(Copy, Clone, Debug, Default)]
pub struct CCameraMatrices {
    pub view: Mat4,
    pub projection: Mat4,
    pub current_fov: f32,
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CPlayerScale {
    pub value: f32,
}

impl Default for CPlayerScale {
    fn default() -> Self {
        Self { value: 1.0 }
    }
}

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub enum GravityDirection {
    #[default]
    Down,
    Up,
    North,
    South,
    East,
    West,
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CGravity {
    pub dir: Vec3,
    pub current: GravityDirection,
}

impl Default for CGravity {
    fn default() -> Self {
        Self {
            dir: Vec3::new(0.0, -1.0, 0.0),
            current: GravityDirection::Down,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Debug)]
pub struct CHealth {
    pub current: f32,
    pub max: f32,
    pub dead: bool,
    pub respawn_timer: f32,
}

impl Default for CHealth {
    fn default() -> Self {
        Self {
            current: 100.0,
            max: 100.0,
            dead: false,
            respawn_timer: 0.0,
        }
    }
}

#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub struct CItemTag;

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CItem {
    pub block: BlockId,
    pub item: ItemId,
    pub count: i32,
    pub age: f32,
}

#[derive(Copy, Clone, PartialEq, Debug, Default)]
pub struct CDroppedItemRender {
    pub block: BlockId,
    pub item: ItemId,
    pub position: Vec3,
    pub age: f32,
    pub count: i32,
    pub visible: bool,
}

#[derive(Clone, Debug)]
pub struct CInventory {
    pub value: Inventory,
}

/// Сетевой id заспавненного предмета (выдаёт хост). -1 = ещё не
/// выдан (клиентский предсказанный дроп в ожидании эха). По этому id сервер
/// подтверждает подбор и рассылает удаление предмета всем клиентам.
#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
pub struct CNetItemId {
    pub value: i32,
}