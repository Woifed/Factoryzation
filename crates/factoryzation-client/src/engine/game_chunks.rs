#![allow(dead_code, unused_variables, clippy::too_many_arguments)]
// Перенос `Engine/Game.Chunks.cs` — стриминг чанков в мультиплеере.
//
// Модель: сервер (хост) — единственный генератор и рассылающий. Клиент НЕ
// генерирует чанки сам и НЕ запрашивает их у сервера: сервер сам следит за
// позициями всех игроков и шлёт им все чанки в радиусе хостового
// SimulationDistance + LodDistance (в локальных координатах каждого клиента,
// обфусцированных персональным offset). Клиент просто складывает пришедшие
// чанки в мир (apply_server_chunk). Дальние LOD-чанки клиент экстраполирует
// из кэша (build_client_lod_chunk_core) — без seed мира.
// SimulationDistance на клиенте — только видимость: серверное значение
// авторитетно, клиентское влияет лишь на то, сколько клиент отрисует.

use factoryzation_common::networking::ServerConfigPacket;
use factoryzation_common::world::Vector3Int;
use factoryzation_game::world::VoxelWorld;

use super::Game;

/// Сколько чанков хост пересылает одному клиенту за один кадр.
const CHUNK_SENDS_PER_PLAYER_PER_FRAME: i32 = 16;
/// Каждые столько секунд хост повторно рассылает чанки игрокам (ловит
/// новые чанки, догенерированные с прошлого прохода).
const CHUNK_BROADCAST_TICK_INTERVAL: f32 = 0.10;
/// Ближайшая зона (кольца r <= 2) шлём в первую очередь.
const NEAR_CHUNK_RINGS: i32 = 2;

impl Game {
    /// Хост: для каждого подключённого клиента идём по Евклид-кольцам
    /// вокруг его позиции (в серверных координатах) и шлём те чанки,
    /// которые уже есть в мире. Отсутствующие догреет мир своим
    /// стримингом — следующая волна (раз в 0.10 с) их подхватит.
    pub(crate) fn host_broadcast_chunks(&mut self, delta_time: f32) {
        let (is_host, multiplayer_present, world_present, ecs_present) = (
            self.is_host,
            self.multiplayer.is_some(),
            self.world.is_some(),
            self.ecs.is_some(),
        );
        if !is_host || !multiplayer_present || !world_present || !ecs_present {
            return;
        }

        self.chunk_broadcast_timer -= delta_time;
        if self.chunk_broadcast_timer > 0.0 {
            return;
        }
        self.chunk_broadcast_timer = CHUNK_BROADCAST_TICK_INTERVAL;

        // Радиус, который хост гарантированно держит вокруг каждого игрока.
        // Серверное LOD нарочно НЕ участвует: сервер отдаёт только рабочую
        // зону (SimulationDistance).
        let max_r = self.world.as_ref().unwrap().simulation_distance();

        let local_id = self
            .multiplayer
            .as_ref()
            .map(|m| m.local_player_id())
            .unwrap_or(0);

        // Обфусцированный offset (в чанках), на который сдвигаются
        // координаты при отправке: у каждого клиента свой.
        let known: Vec<i32> = self.known_players.iter().copied().collect();
        for player_id in known {
            if player_id == local_id {
                continue; // хосту не шлём самому себе
            }
            if !self.ecs().player_exists(player_id) {
                continue;
            }

            let player_pos = self.ecs().get_player_position_by_id(player_id);
            let player_chunk = Vector3Int::from_position(player_pos, VoxelWorld::CHUNK_SIZE);
            let min_y = VoxelWorld::MIN_CHUNK_Y.max(player_chunk.y - 2);
            let max_y = VoxelWorld::MAX_CHUNK_Y.min(player_chunk.y + 2);

            let offset = self
                .multiplayer
                .as_mut()
                .unwrap()
                .get_chunk_send_offset(player_id);
            let ox = (offset.x / VoxelWorld::CHUNK_SIZE as f32).round() as i32;
            let oy = (offset.y / VoxelWorld::CHUNK_SIZE as f32).round() as i32;
            let oz = (offset.z / VoxelWorld::CHUNK_SIZE as f32).round() as i32;

            let mut sent = 0;
            // Центр (0,0) + близкие кольца — в приоритете, чтобы игрок
            // сразу оказался хоть над чем-то, пока дальние кольца едут.
            for y in min_y..=max_y {
                if sent >= CHUNK_SENDS_PER_PLAYER_PER_FRAME {
                    break;
                }
                let coord = Vector3Int::new(player_chunk.x, y, player_chunk.z);
                sent += self.try_send_chunk_to(player_id, coord, ox, oy, oz);
            }
            for r in 1..=max_r {
                if sent >= CHUNK_SENDS_PER_PLAYER_PER_FRAME {
                    break;
                }
                for dx in -r..=r {
                    if sent >= CHUNK_SENDS_PER_PLAYER_PER_FRAME {
                        break;
                    }
                    for dz in -r..=r {
                        if sent >= CHUNK_SENDS_PER_PLAYER_PER_FRAME {
                            break;
                        }
                        // Периметр кольца (внутренние точки были на r-1).
                        if dx.abs().max(dz.abs()) != r {
                            continue;
                        }
                        if dx * dx + dz * dz > r * r + r {
                            continue; // Евклид-диск
                        }
                        for y in min_y..=max_y {
                            if sent >= CHUNK_SENDS_PER_PLAYER_PER_FRAME {
                                break;
                            }
                            let coord = Vector3Int::new(
                                player_chunk.x + dx,
                                y,
                                player_chunk.z + dz,
                            );
                            sent += self.try_send_chunk_to(player_id, coord, ox, oy, oz);
                        }
                    }
                }
                // Кольца сканируются полностью (без раннего break): бюджет
                // ограничивает только фактическую отправку (новые/изменённые
                // блоки), скан всегда доходит до max_r — иначе дальний
                // радиус никогда не досканируется и игрок провалится.
            }
        }
        let _ = NEAR_CHUNK_RINGS;
    }

    /// Возвращает 1, если чанк реально отправлен. Шлём только при
    /// изменении: новый воксельный DataVersion или сменился
    /// offset-пространство клиента.
    fn try_send_chunk_to(
        &mut self,
        player_id: i32,
        server_coord: Vector3Int,
        ox: i32,
        oy: i32,
        oz: i32,
    ) -> i32 {
        let Some(world) = self.world.as_ref() else {
            return 0;
        };
        let Some(chunk) = world.get_chunk(server_coord) else {
            return 0;
        };
        let data_version = chunk.data_version;
        let voxel_data = chunk.get_voxel_data();

        let current_off_ver = self
            .multiplayer
            .as_ref()
            .map(|m| m.coord_offset_version())
            .unwrap_or(0);
        if !self
            .chunk_broadcast
            .should_send(player_id, &server_coord, data_version, current_off_ver)
        {
            return 0; // не изменилось, повтор не нужен
        }

        if let Some(mp) = self.multiplayer.as_mut() {
            mp.send_chunk_data(player_id, server_coord, voxel_data.to_vec());
        }
        self.chunk_broadcast
            .mark_sent(player_id, &server_coord, data_version, current_off_ver);
        // ox/oy/oz не используется: сдвиг делает SendChunkData сам (на
        // своей стороне через GetCoordOffset). Аргументы осознанно
        // выброшены для симметрии интерфейса.
        let _ = (ox, oy, oz);
        1
    }

    /// Клиент: раскладывает пришедшие с сервера чанки по своему миру.
    /// Координаты в пакете уже обфусцированы (хост сдвинул их на наш
    /// offset), поэтому они сразу ложатся в локальное пространство мира.
    pub(crate) fn drain_chunk_data_packets(&mut self) {
        if !self.is_multiplayer || self.is_host || self.multiplayer.is_none() || self.world.is_none()
        {
            return;
        }

        let mut packets = Vec::new();
        if let Some(mp) = self.multiplayer.as_mut() {
            while let Some(p) = mp.try_dequeue_chunk_data() {
                packets.push(p);
            }
        }

        for packet in packets {
            let coord = packet.coord();
            let hash = Self::compute_voxel_hash(&packet.voxel_data);
            if let Some(last_hash) = self.client_chunk_hash_gate.get(&coord) {
                if *last_hash == hash {
                    let existing = self
                        .world
                        .as_ref()
                        .and_then(|w| w.get_chunk(coord));
                    if let Some(existing) = existing {
                        if existing.is_modified {
                            continue; // настоящий серверный чанк идентичен — дубликат
                        }
                    }
                    // Пустышка или LOD-подъём из кэша: пропускаем, чтобы
                    // настоящий серверный чанк встал на место.
                }
            }
            self.client_chunk_hash_gate.insert(coord, hash);
            if let Some(world) = self.world.as_ref() {
                world.apply_server_chunk(coord, packet.voxel_data);
            }
        }
    }

    /// FNV-1a по воксельным данным (C#: `unchecked` uint-оверфлоу →
    /// wrapping в Rust).
    fn compute_voxel_hash(data: &[u32]) -> i32 {
        let mut h: u32 = 2_166_136_261;
        for &word in data {
            h ^= word;
            h = h.wrapping_mul(16_777_619);
        }
        h as i32
    }

    /// Хост: абонентская доставка ServerConfig. Хост отправляет его
    /// каждому игроку при входе, а также всем при изменении настроек
    /// симуляции на хосте.
    pub(crate) fn tick_server_config_broadcast(&mut self) {
        if !self.is_host || self.multiplayer.is_none() {
            return;
        }
        // Подписчики добавляются с сетевого потока (OnPeerConnected) —
        // разбираем очередь на главном потоке хоста.
        let Some(snapshot) = self.new_players.try_drain() else {
            return;
        };
        for id in snapshot {
            // Стартовый режим клиента — решение сервера (режим мира хоста).
            if let Some(authority) = self.game_mode_authority.as_mut() {
                authority.assign_initial(id, self.game_mode);
            }
            let config = ServerConfigPacket::new(
                self.game_settings.simulation_distance,
                self.game_mode,
            );
            if let Some(mp) = self.multiplayer.as_mut() {
                mp.send_server_config(id, &config);
            }
        }

        // Только что подключился новый клиент. Дельта-сжатие ServerState
        // держит ОДНУ общую историю, и для нового получателя она врёт —
        // сброс заставляет следующий тик синхронизации уйти ПОЛНЫМ
        // снимком всем (иначе клиент навечно висит на «Assigned id»).
        self.last_sent_server_state.clear();
    }
}
