use std::collections::HashMap;

use glam::Vec3;

use factoryzation_common::ecs::components::CMoveInput;
use factoryzation_common::items::ItemRegistry;
use factoryzation_common::networking::{DamagePacket, ShotPacket};
use factoryzation_common::world::AABB;
use factoryzation_game::ecs::{collision_system, WorldFacade};
use factoryzation_game::world::VoxelWorld;

use crate::networking::MultiplayerPeer;

/// Результат авторитетного выстрела: чем закончился рейкаст хоста.
/// `alive == false` — стрелок мёртв, пакет игнорируется целиком.
#[derive(Clone, Copy, Debug, Default)]
pub struct ShotResolution {
    pub alive: bool,
    pub hit: bool,
    pub victim_id: i32,
    pub damage: f32,
    pub origin: Vec3,
    pub direction: Vec3,
    pub trace_end: Vec3,
}

const MAX_HISTORY_SECONDS: f32 = 1.0;
const MAX_SHOT_DISTANCE: f32 = 1000.0;

/// Снимок позиции для лаг-компенсации: (время, позиция, высота, ширина).
#[derive(Clone, Copy, Debug)]
struct Snapshot {
    time: f32,
    pos: Vec3,
    height: f32,
    width: f32,
}

/// СЕРВЕР — авторитетное разрешение выстрелов.
/// Игнорирует клиентские origin/direction: луч строится из серверного
/// состояния стрелка (глаза + прицел). Жертвы отматываются на момент
/// выстрела (lag compensation по истории позиций), стены блокируют попадания.
/// Применяет урон и рассылает Damage/Death; визуал (трассеры, локальные
/// сообщения) остаётся в клиенте через колбэки.
pub struct HostShotResolver {
    /// playerId → история снимков (время, позиция, высота, ширина).
    history: HashMap<i32, Vec<Snapshot>>,

    /// Урон засчитан локальному игроку-хосту (для его UI-сообщения).
    pub local_damage_applied: Option<Box<dyn Fn(DamagePacket)>>,
    /// Кто-то умер от выстрела (после применения урона).
    pub player_killed: Option<Box<dyn Fn(i32, i32)>>,
}

impl Default for HostShotResolver {
    fn default() -> Self {
        Self::new()
    }
}

impl HostShotResolver {
    pub fn new() -> Self {
        Self {
            history: HashMap::new(),
            local_damage_applied: None,
            player_killed: None,
        }
    }

    /// Записать снимок позиции игрока для лаг-компенсации (каждый тик).
    pub fn record(&mut self, player_id: i32, time: f32, pos: Vec3, height: f32, width: f32) {
        let list = self.history.entry(player_id).or_default();
        list.push(Snapshot {
            time,
            pos,
            height,
            width,
        });
        while !list.is_empty() && time - list[0].time > MAX_HISTORY_SECONDS {
            list.remove(0);
        }
    }

    pub fn remove_player(&mut self, player_id: i32) {
        self.history.remove(&player_id);
    }

    /// Авторитетно разрешить выстрел: урон применяется здесь.
    pub fn resolve(
        &mut self,
        ecs: &WorldFacade,
        world: Option<&VoxelWorld>,
        peer: &MultiplayerPeer,
        shot: &ShotPacket,
        server_time: f32,
    ) -> ShotResolution {
        if ecs.is_player_dead_by_id(shot.shooter_id) {
            return ShotResolution::default();
        }

        // Серверный луч: полностью игнорируем слова клиента о позиции/прицеле.
        let shooter_eye = ecs.get_player_eye_position_by_id(shot.shooter_id);
        let shooter_input: CMoveInput = ecs.get_player_input_by_id(shot.shooter_id);
        let origin = shooter_eye.value;
        let direction = WorldFacade::get_aim_direction_with_up(
            shooter_input.yaw,
            shooter_input.pitch,
            -ecs.get_player_gravity_by_id(shot.shooter_id).dir,
        );

        // Момент выстрела с точки зрения хоста: текущее время минус половина RTT.
        let shot_time = (server_time - shot.rtt as f32 * 0.0005).max(0.0);

        let mut best_t = f32::INFINITY;
        let mut hit_id = -1;
        for player_id in ecs.players() {
            if player_id == shot.shooter_id {
                continue;
            }
            if ecs.is_player_dead_by_id(player_id) {
                continue;
            }
            let box_ = self.get_historical_hitbox(ecs, player_id, shot_time);
            if box_.min == box_.max {
                continue;
            }
            let Some((t, _)) = box_.raycast(origin, direction, MAX_SHOT_DISTANCE) else {
                continue;
            };
            // Стены блокируют: игроки за твёрдыми блоками неуязвимы.
            if let Some(w) = world {
                if w.raycast(origin, direction, t - 0.01).is_some() {
                    continue;
                }
            }
            if t < best_t {
                best_t = t;
                hit_id = player_id;
            }
        }

        if hit_id < 0 {
            return ShotResolution::default();
        }

        let dmg = ItemRegistry::get(shot.weapon_id).damage;
        let was_alive = !ecs.is_player_dead_by_id(hit_id);
        ecs.apply_player_damage_by_id(hit_id, dmg);
        peer.send_damage(hit_id, dmg, shot.shooter_id);
        if hit_id == peer.local_player_id() {
            if let Some(cb) = self.local_damage_applied.as_ref() {
                cb(DamagePacket {
                    target_id: hit_id,
                    amount: dmg,
                    attacker_id: shot.shooter_id,
                });
            }
        }
        if was_alive && ecs.is_player_dead_by_id(hit_id) {
            peer.send_death(hit_id, shot.shooter_id);
            if let Some(cb) = self.player_killed.as_ref() {
                cb(hit_id, shot.shooter_id);
            }
        }

        ShotResolution {
            alive: true,
            hit: true,
            victim_id: hit_id,
            damage: dmg,
            origin,
            direction,
            trace_end: origin + direction * best_t,
        }
    }

    fn get_historical_hitbox(&self, ecs: &WorldFacade, player_id: i32, time: f32) -> AABB {
        if let Some(list) = self.history.get(&player_id) {
            if !list.is_empty() {
                let mut best = list[0];
                for snap in list {
                    if snap.time <= time {
                        best = *snap;
                    } else {
                        break;
                    }
                }
                return collision_system::get_bounding_box(best.pos, best.width, best.height);
            }
        }
        ecs.get_player_hitbox(player_id)
    }
}
