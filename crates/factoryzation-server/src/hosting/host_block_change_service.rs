use std::collections::VecDeque;

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::networking::BlockChangePacket;
use factoryzation_common::world::{BlockClassifier, BlockId, CrystalAttachment};
use factoryzation_game::world::VoxelWorld;

use crate::networking::MultiplayerPeer;

use super::block_broadcast_suppressor::BlockBroadcastSuppressor;

/// СЕРВЕР — авторитетное применение BlockChange от клиентов.
/// Применяет изменение в серверных координатах (клиент шлёт свои
/// обфусцированные, но сервер решает, где реально менять мир), подавляет
/// повторную ретрансляцию через [`BlockBroadcastSuppressor`] и
/// рассылает изменение всем ОСТАЛЬНЫМ клиентам (их offset'ы прибавляются
/// per-recipient внутри peer). Возвращает список дропов сломанного блока.
#[derive(Default)]
pub struct HostBlockChangeService;

impl HostBlockChangeService {
    pub fn new() -> Self {
        Self
    }

    pub fn apply(
        &mut self,
        world: &VoxelWorld,
        peer: &MultiplayerPeer,
        suppressor: &mut BlockBroadcastSuppressor,
        block: &BlockChangePacket,
    ) -> Vec<(BlockId, Vec3, i32)> {
        let mut drops = Vec::new();
        let (x, y, z) = (block.x, block.y, block.z);
        let old_block = world.get_block(x, y, z);
        let old_material = world.get_material(x, y, z);

        suppressor.suppress(x, y, z);
        if block.is_material {
            world.set_block_material(x, y, z, block.block);
        } else if block.variant != 0 || block.block == BlockId::Air {
            world.set_block_with_variant(x, y, z, block.block, block.variant);
        } else {
            world.set_block(x, y, z, block.block);
        }
        // finally-эквивалент: подавление снимается всегда.
        suppressor.try_consume(x, y, z);

        // Retransmit: остальные клиенты должны увидеть изменение у себя.
        peer.send_block_change(&BlockChangePacket {
            player_id: block.player_id,
            x,
            y,
            z,
            block: block.block,
            variant: block.variant,
            is_material: block.is_material,
            consume_slot: block.consume_slot,
        });

        // Дроп сломанного блока: только для реального «слома» (Air, не материал).
        if block.block == BlockId::Air && !block.is_material {
            let center = Vec3::new(x as f32 + 0.5, y as f32 + 0.5, z as f32 + 0.5);
            drops.push((old_block, center, 1));
            if BlockClassifier::is_cover_target(old_block) && old_material != BlockId::Air {
                drops.push((old_material, center, 1));
            }

            // Каскад: кристаллы, крепившиеся к удалённому блоку, обваливаются
            // (и сами могут держать следующие кристаллы).
            let mut pending: VecDeque<Vector3Int> = VecDeque::new();
            pending.push_back(Vector3Int::new(x, y, z));
            while let Some(removed_cell) = pending.pop_front() {
                let crystals = CrystalAttachment::find_supported_crystals(
                    removed_cell.x,
                    removed_cell.y,
                    removed_cell.z,
                    &|cx, cy, cz| world.get_block(cx, cy, cz),
                    &|cx, cy, cz| world.get_variant(cx, cy, cz),
                );
                for c in crystals {
                    let old_crystal = world.get_block(c.x, c.y, c.z);
                    world.set_block(c.x, c.y, c.z, BlockId::Air);
                    let cc = Vec3::new(c.x as f32 + 0.5, c.y as f32 + 0.5, c.z as f32 + 0.5);
                    drops.push((old_crystal, cc, 1));
                    pending.push_back(c);
                }
            }
        }
        drops
    }
}
