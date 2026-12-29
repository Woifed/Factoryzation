use std::collections::HashMap;

use factoryzation_common::items::ItemId;
use factoryzation_common::networking::InventorySnapshotPacket;
use factoryzation_common::world::BlockId;
use factoryzation_common::GameMode;
use factoryzation_game::ecs::WorldFacade;

use crate::networking::MultiplayerPeer;

/// СЕРВЕР — авторитет режимов игроков. Единственная точка изменения режима
/// на хосте: серверный реестр, физические следствия (полёт/ноклип),
/// инвентарь по режиму и рассылка авторитетного GameModeSet клиентам.
/// Клиент применяет только ответный пакет — локальная смена запрещена.
#[derive(Default)]
pub struct HostGameModeAuthority {
    modes: HashMap<i32, GameMode>,
}

impl HostGameModeAuthority {
    pub fn new() -> Self {
        Self {
            modes: HashMap::new(),
        }
    }

    /// Стартовый режим нового подключения (решение сервера).
    pub fn assign_initial(&mut self, player_id: i32, mode: GameMode) {
        self.modes.insert(player_id, mode);
    }

    /// Сменить режим игрока (авторитетно). Игнорирует повторы.
    pub fn change(
        &mut self,
        ecs: &WorldFacade,
        peer: &MultiplayerPeer,
        player_id: i32,
        mode: GameMode,
        local_player_mode: GameMode,
        local_player_id: i32,
    ) {
        if !ecs.player_exists(player_id) {
            return;
        }
        if self.resolve(player_id, local_player_mode, local_player_id) == mode {
            return;
        }
        self.modes.insert(player_id, mode);

        let can_fly = Self::allows_flight(mode);
        if !can_fly {
            // Лишаем полёта немедленно: «зависший» в воздухе игрок на сервере
            // продолжал бы летать против нового режима.
            ecs.set_player_flying_by_id(player_id, false);
        } else if mode == GameMode::Spectator {
            // Наблюдатель обязан летать: иначе упал бы сквозь мир.
            ecs.set_player_flying_by_id(player_id, true);
        }
        ecs.set_player_no_clip(player_id, mode == GameMode::Spectator);
        // Инвентарь подчиняется режиму: SetMode + стандартный набор при
        // первом креативе, затем снапшот клиенту.
        Self::setup_inventory(ecs, peer, player_id, mode);

        peer.send_game_mode_set(player_id, mode);
    }

    fn setup_inventory(
        ecs: &WorldFacade,
        peer: &MultiplayerPeer,
        player_id: i32,
        mode: GameMode,
    ) {
        let Some(mut inv) = ecs.get_player_inventory_by_id(player_id) else {
            return;
        };
        inv.set_mode(mode);
        if mode == GameMode::Creative && !inv.has_content(0) {
            // Первый вход в креатив с пустым инвентарём — стартовый набор.
            inv.set_hotbar_blocks(&[
                BlockId::Dustone,
                BlockId::Dirt,
                BlockId::Grass,
                BlockId::Wood,
                BlockId::Leaves,
                BlockId::Sand,
                BlockId::Glass,
                BlockId::Water,
                BlockId::DoorDown,
            ]);
            inv.set_slot_item(0, ItemId::MP5, 1);
        }
        ecs.set_player_inventory_by_id(player_id, inv.clone());
        let snapshot = InventorySnapshotPacket {
            blocks: inv.get_grid_blocks(),
            items: inv.get_grid_items(),
            counts: inv.get_grid_counts(),
            held_block: inv.held_block(),
            held_item: inv.held_item(),
            held_count: inv.held_count(),
        };
        peer.send_inventory_snapshot(player_id, &snapshot);
    }

    /// Режим с точки зрения хоста. Локальный игрок хоста живёт в
    /// `local_player_mode`, остальные — в реестре.
    pub fn resolve(&self, player_id: i32, local_player_mode: GameMode, local_player_id: i32) -> GameMode {
        if player_id == local_player_id {
            return local_player_mode;
        }
        self.modes
            .get(&player_id)
            .copied()
            .unwrap_or(GameMode::Survival)
    }

    pub fn remove(&mut self, player_id: i32) -> bool {
        self.modes.remove(&player_id).is_some()
    }

    pub fn allows_flight(mode: GameMode) -> bool {
        mode == GameMode::Creative || mode == GameMode::Spectator
    }
}
