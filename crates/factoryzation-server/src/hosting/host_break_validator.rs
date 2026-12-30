use glam::Vec3;

use factoryzation_common::world::{BlockId, BlockRegistry};
use factoryzation_common::*;
use factoryzation_game::ecs::WorldFacade;
use factoryzation_game::world::VoxelWorld;

/// Итог серверной валидации ломания (аналог `BreakValidation` в C#).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct BreakValidation {
    pub allowed: bool,
    /// Блок был фактически разрушен (в креативе — да, но без дропов).
    pub did_break: bool,
    pub x: i32,
    pub y: i32,
    pub z: i32,
    pub block: BlockId,
    pub material: BlockId,
}

const MAX_BREAK_DISTANCE: f32 = 8.0;

/// СЕРВЕР — валидация ломания блоков по Action(Break) от клиента.
/// Луч строится из СЕРВЕРНОЙ позиции/прицела игрока, дистанция ≤ 8,
/// проверяется breakable и защита «мировых» блоков (корни/дерево с корнями).
/// Само разрушение (с падением дерева) выполняет клиент-хост по `did_break`.
pub struct HostBreakValidator;

impl Default for HostBreakValidator {
    fn default() -> Self {
        Self::new()
    }
}

impl HostBreakValidator {
    pub fn new() -> Self {
        Self
    }

    /// Валидирует ломание. Возвращает данные для разрушения/дропов
    /// (креатив дропов не создаёт — как и в одиночной игре).
    pub fn validate_and_break(
        &self,
        ecs: &WorldFacade,
        world: Option<&VoxelWorld>,
        actor_mode: impl Fn(i32) -> GameMode,
        is_protected: impl Fn(BlockId, i32, i32, i32, GameMode) -> bool,
        player_id: i32,
    ) -> BreakValidation {
        let Some(world) = world else {
            return BreakValidation::default();
        };

        let eye = ecs.get_player_eye_position_by_id(player_id);
        let input = ecs.get_player_input_by_id(player_id);
        let gravity = ecs.get_player_gravity_by_id(player_id);
        let aim_dir = WorldFacade::get_aim_direction_with_up(input.yaw, input.pitch, -gravity.dir);

        let Some(hit) = world.raycast(eye.value, aim_dir, 6.0) else {
            return BreakValidation::default();
        };
        // Мультиблоки хранятся якорем: ломание любой части (например,
        // верхней половины двери) адресуется к якорю.
        let hit_block = world.resolve_multiblock_anchor(hit.block.x, hit.block.y, hit.block.z);

        let player_pos = ecs.get_player_position_by_id(player_id);
        let block_center = Vec3::new(
            hit_block.x as f32 + 0.5,
            hit_block.y as f32 + 0.5,
            hit_block.z as f32 + 0.5,
        );
        if player_pos.distance(block_center) > MAX_BREAK_DISTANCE {
            return BreakValidation::default();
        }

        let block = world.get_block(hit_block.x, hit_block.y, hit_block.z);
        if !BlockRegistry::is_breakable(block) {
            return BreakValidation::default();
        }

        let mode = actor_mode(player_id);
        if is_protected(block, hit_block.x, hit_block.y, hit_block.z, mode) {
            return BreakValidation::default();
        }

        let broken = block;
        let material = world.get_material(hit_block.x, hit_block.y, hit_block.z);

        if mode == GameMode::Creative {
            return BreakValidation {
                allowed: false,
                did_break: true,
                x: hit_block.x,
                y: hit_block.y,
                z: hit_block.z,
                block: broken,
                material,
            };
        }

        BreakValidation {
            allowed: true,
            did_break: true,
            x: hit_block.x,
            y: hit_block.y,
            z: hit_block.z,
            block: broken,
            material,
        }
    }
}
