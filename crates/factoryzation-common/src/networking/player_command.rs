use std::io;

use glam::Vec3;

use crate::ecs::components::CMoveInput;
use crate::game_mode::GameMode;
use crate::items::item_registry::ItemId;
use crate::math::math_helper::Vector3Int;
use crate::world::block::BlockId;
use crate::world::chunk::VOLUME;

use super::binary::{BinReader, BinWriter};

fn block_id_from_u16(v: u16) -> BlockId {
    // SAFETY: BlockId — C-like enum; wire-значения совпадают с
    // дискриминантами, как в C# `(BlockId)ReadUInt16()`.
    unsafe { std::mem::transmute::<u16, BlockId>(v) }
}

fn item_id_from_u16(v: u16) -> ItemId {
    // SAFETY: ItemId — C-like enum; wire-значения совпадают с
    // дискриминантами, как в C# `(ItemId)ReadUInt16()`.
    unsafe { std::mem::transmute::<u16, ItemId>(v) }
}

#[derive(Clone, Debug)]
pub struct ChatPacket {
    pub player_id: i32,
    pub text: String,
}

#[derive(Clone, Copy, Debug)]
pub struct ShotPacket {
    pub shooter_id: i32,
    pub origin: Vec3,
    pub direction: Vec3,
    pub weapon_id: ItemId,
    pub rtt: i32,
}

impl ShotPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.shooter_id);
        w.write_f32(self.origin.x);
        w.write_f32(self.origin.y);
        w.write_f32(self.origin.z);
        w.write_f32(self.direction.x);
        w.write_f32(self.direction.y);
        w.write_f32(self.direction.z);
        w.write_u16(self.weapon_id as u16);
        w.write_i32(self.rtt);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let shooter_id = r.read_i32()?;
        let origin = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        let direction = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        let weapon_id = item_id_from_u16(r.read_u16()?);
        let rtt = r.read_i32()?;
        Ok(Self {
            shooter_id,
            origin,
            direction,
            weapon_id,
            rtt,
        })
    }
}

#[derive(Clone, Copy, Debug)]
pub struct DamagePacket {
    pub target_id: i32,
    pub amount: f32,
    pub attacker_id: i32,
}

#[derive(Clone, Copy, Debug)]
pub struct DeathPacket {
    pub player_id: i32,
    pub attacker_id: i32,
}

#[derive(Clone, Copy, Debug)]
pub struct RespawnPacket {
    pub player_id: i32,
    pub spawn: Vec3,
}

impl RespawnPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.player_id);
        w.write_f32(self.spawn.x);
        w.write_f32(self.spawn.y);
        w.write_f32(self.spawn.z);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let player_id = r.read_i32()?;
        let spawn = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        Ok(Self { player_id, spawn })
    }
}

#[derive(Clone, Copy, Debug)]
pub struct ServerPlayerState {
    pub player_id: i32,
    pub position: Vec3,
    pub velocity: Vec3,
    pub is_grounded: bool,
    pub is_dead: bool,
}

#[derive(Clone, Debug)]
pub struct ServerStatePacket {
    pub players: Vec<ServerPlayerState>,
    // Счётчик ротаций обфусцированного offset'а на момент отправки. Клиент
    // использует его, чтобы узнать о смене пространства (см. Game: при
    // изменении версии мир целиком сбрасывается).
    pub coord_offset_version: i32,
}

impl ServerStatePacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.coord_offset_version);
        w.write_i32(self.players.len() as i32);
        for p in &self.players {
            w.write_i32(p.player_id);
            w.write_f32(p.position.x);
            w.write_f32(p.position.y);
            w.write_f32(p.position.z);
            w.write_f32(p.velocity.x);
            w.write_f32(p.velocity.y);
            w.write_f32(p.velocity.z);
            w.write_bool(p.is_grounded);
            w.write_bool(p.is_dead);
        }
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let coord_offset_version = r.read_i32()?;
        let count = r.read_i32()?;
        let mut players = Vec::with_capacity(count.max(0) as usize);
        for _ in 0..count {
            let player_id = r.read_i32()?;
            let position = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
            let velocity = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
            let is_grounded = r.read_bool()?;
            let is_dead = r.read_bool()?;
            players.push(ServerPlayerState {
                player_id,
                position,
                velocity,
                is_grounded,
                is_dead,
            });
        }
        Ok(Self {
            players,
            coord_offset_version,
        })
    }
}

#[derive(Clone, Copy, Debug)]
pub struct BlockChangePacket {
    pub player_id: i32,
    pub x: i32,
    pub y: i32,
    pub z: i32,
    pub block: BlockId,
    pub variant: u16,
    pub is_material: bool,
    // Слот инвентаря актёра, который сервер должен списать при ПРИНЯТИИ
    // установки блока (-1 = ничего не списывать: двери-переключатели,
    // ломание). Списание выполняет СЕРВЕР по своей авторитетной копии
    // инвентаря — клиентское потребление является лишь предсказанием.
    pub consume_slot: i8,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Default)]
#[repr(u8)]
pub enum PlayerActionType {
    #[default]
    Break = 0,
    Use = 1,
}

impl TryFrom<u8> for PlayerActionType {
    type Error = ();

    fn try_from(value: u8) -> Result<Self, Self::Error> {
        match value {
            0 => Ok(PlayerActionType::Break),
            1 => Ok(PlayerActionType::Use),
            _ => Err(()),
        }
    }
}

#[derive(Clone, Copy, Debug)]
pub struct PlayerActionPacket {
    pub player_id: i32,
    pub action: PlayerActionType,
    pub selected_slot: i32,
}

#[derive(Clone, Copy, Debug)]
pub struct ItemDropPacket {
    pub position: Vec3,
    pub block: BlockId,
    pub item: ItemId,
    pub count: i32,
    pub velocity: Vec3,
    // Сетевой id предмета. 0 = просьба (клиент → хост, хост выдаст id),
    // >0 = авторитетный спавн с уже выданным id.
    pub net_id: i32,
}

impl ItemDropPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_f32(self.position.x);
        w.write_f32(self.position.y);
        w.write_f32(self.position.z);
        w.write_u16(self.block as u16);
        w.write_u16(self.item as u16);
        w.write_i32(self.count);
        w.write_f32(self.velocity.x);
        w.write_f32(self.velocity.y);
        w.write_f32(self.velocity.z);
        w.write_i32(self.net_id);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let position = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        let block = block_id_from_u16(r.read_u16()?);
        let item = item_id_from_u16(r.read_u16()?);
        let count = r.read_i32()?;
        let velocity = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        let net_id = r.read_i32()?;
        Ok(Self {
            position,
            block,
            item,
            count,
            velocity,
            net_id,
        })
    }
}

/// Клиент → хост: операция над СВОИМ инвентарём. Клиент не имеет права
/// менять предметы напрямую — он предсказывает результат у себя и шлёт
/// операцию; сервер применяет её к авторитетной копии и отвечает
/// InventorySnapshotPacket (он же откатывает неверные предсказания).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u8)]
pub enum InventoryOpType {
    /// Клик по слоту своей сетки: взять в руку / положить / обменять.
    ClickSlot = 0,
    /// Взять стек из каталога креатива (Slot — индекс записи каталога).
    TakeCreative = 1,
    /// Разложить из руки по слоту при драге (Count — сколько).
    DragPlace = 2,
    /// Двойной клик: собрать все такие же предметы в руку.
    Gather = 3,
    /// Креатив: клик с предметом в руке по каталогу — выбросить в никуда.
    ClearHeld = 4,
}

fn inventory_op_from_u8(v: u8) -> Option<InventoryOpType> {
    match v {
        0 => Some(InventoryOpType::ClickSlot),
        1 => Some(InventoryOpType::TakeCreative),
        2 => Some(InventoryOpType::DragPlace),
        3 => Some(InventoryOpType::Gather),
        4 => Some(InventoryOpType::ClearHeld),
        _ => None,
    }
}

#[derive(Clone, Copy, Debug)]
pub struct InventoryActionPacket {
    pub op: InventoryOpType,
    pub slot: u8,
    pub right: bool,
    pub count: i16,
}

impl InventoryActionPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_u8(self.op as u8);
        w.write_u8(self.slot);
        w.write_bool(self.right);
        w.write_i16(self.count);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let op = inventory_op_from_u8(r.read_u8()?).ok_or_else(|| {
            io::Error::new(
                io::ErrorKind::InvalidData,
                "InventoryActionPacket: bad op",
            )
        })?;
        let slot = r.read_u8()?;
        let right = r.read_bool()?;
        let count = r.read_i16()?;
        Ok(Self { op, slot, right, count })
    }
}

/// Хост → клиент: АВТОРИТЕТНОЕ содержимое инвентаря игрока (сетка + рука).
/// Единственный источник истины; перезаписывает локальное представление,
/// откатывая неверные предсказания.
#[derive(Clone, Debug)]
pub struct InventorySnapshotPacket {
    pub blocks: Vec<BlockId>,
    pub items: Vec<ItemId>,
    pub counts: Vec<i32>,
    pub held_block: BlockId,
    pub held_item: ItemId,
    pub held_count: i32,
}

impl InventorySnapshotPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.blocks.len() as i32);
        for i in 0..self.blocks.len() {
            w.write_u16(self.blocks[i] as u16);
            w.write_u16(self.items[i] as u16);
            w.write_i32(self.counts[i]);
        }
        w.write_u16(self.held_block as u16);
        w.write_u16(self.held_item as u16);
        w.write_i32(self.held_count);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let n = r.read_i32()?;
        if n < 1 || n > 256 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "InventorySnapshot: invalid size",
            ));
        }
        let n = n as usize;
        let mut blocks = Vec::with_capacity(n);
        let mut items = Vec::with_capacity(n);
        let mut counts = Vec::with_capacity(n);
        for _ in 0..n {
            blocks.push(block_id_from_u16(r.read_u16()?));
            items.push(item_id_from_u16(r.read_u16()?));
            counts.push(r.read_i32()?.clamp(0, 9999));
        }
        let held_block = block_id_from_u16(r.read_u16()?);
        let held_item = item_id_from_u16(r.read_u16()?);
        let held_count = r.read_i32()?.clamp(0, 9999);
        Ok(Self {
            blocks,
            items,
            counts,
            held_block,
            held_item,
            held_count,
        })
    }
}

/// Клиент → хост: «я подобрал предмет с таким netId». Сервер
/// проверяет, что предмет ещё лежит и игрок рядом, начисляет его
/// авторитетно и рассылает ItemRemovePacket всем.
#[derive(Clone, Copy, Debug)]
pub struct ItemPickupPacket {
    pub net_id: i32,
}

impl ItemPickupPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.net_id);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        Ok(Self {
            net_id: r.read_i32()?,
        })
    }
}

/// Хост → всем: предмет с этим netId исчез из мира (подобран).
#[derive(Clone, Copy, Debug)]
pub struct ItemRemovePacket {
    pub net_id: i32,
}

impl ItemRemovePacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.net_id);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        Ok(Self {
            net_id: r.read_i32()?,
        })
    }
}

#[derive(Clone, Copy, Debug)]
pub struct SpawnRequestPacket {
    pub player_id: i32,
}

impl SpawnRequestPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.player_id);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        Ok(Self {
            player_id: r.read_i32()?,
        })
    }
}

/// Конфигурация мира, которую хост отправляет каждому клиенту при подключении.
/// Клиент НЕ создаёт свой генератор: он лишь хранит seed (для локального
/// LOD-предсказания дальних чанков) и применяет серверную дистанцию симуляции.
/// DefaultGameMode — серверное решение о стартовом режиме клиента.
#[derive(Clone, Copy, Debug)]
pub struct ServerConfigPacket {
    pub simulation_distance: i32,
    pub default_game_mode: GameMode,
}

impl ServerConfigPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.simulation_distance);
        w.write_u8(self.default_game_mode as u8);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let simulation_distance = r.read_i32()?;
        let mode_val = r.read_u8()?;
        let default_game_mode = if mode_val <= GameMode::Spectator as u8 {
            // SAFETY: GameMode — repr(u8) enum; значение <= Spectator лежит
            // в диапазоне валидных дискриминантов 0..=Spectator.
            unsafe { std::mem::transmute::<u8, GameMode>(mode_val) }
        } else {
            GameMode::Survival
        };
        Ok(Self {
            simulation_distance,
            default_game_mode,
        })
    }
}

/// Полные воксельные данные одного чанка (32^3 uint), которые сервер шлёт
/// клиенту по собственной инициативе (клиент ничего не запрашивает).
/// Координаты сдвинуты на персональный offset получателя.
#[derive(Clone, Debug)]
pub struct ChunkDataPacket {
    pub cx: i32,
    pub cy: i32,
    pub cz: i32,
    pub voxel_data: Vec<u32>,
    // Версия обфусцированного offset'а на момент сериализации пакета. Если
    // у клиента она отличается от сохранённой — координаты всех будущих
    // чанков/позиций уже съехали, мир надо сбрасывать.
    pub coord_offset_version: i32,
}

impl ChunkDataPacket {
    pub fn coord(&self) -> Vector3Int {
        Vector3Int::new(self.cx, self.cy, self.cz)
    }

    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.cx);
        w.write_i32(self.cy);
        w.write_i32(self.cz);
        w.write_i32(self.coord_offset_version);
        // RLE-пары (значение, длина): ландшафт и воздух сжимаются в сотни байт.
        let mut runs: Vec<(u32, u16)> = Vec::new();
        let mut i = 0;
        while i < self.voxel_data.len() {
            let v = self.voxel_data[i];
            let mut run = 1usize;
            while i + run < self.voxel_data.len()
                && self.voxel_data[i + run] == v
                && run < 0xFFFF
            {
                run += 1;
            }
            i += run;
            runs.push((v, run as u16));
        }
        w.write_i32(runs.len() as i32);
        for (value, run) in runs {
            w.write_u32(value);
            w.write_u16(run);
        }
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let cx = r.read_i32()?;
        let cy = r.read_i32()?;
        let cz = r.read_i32()?;
        let coord_offset_version = r.read_i32()?;
        let runs = r.read_i32()?;
        if runs < 1 || runs > VOLUME {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "ChunkDataPacket: invalid run count",
            ));
        }
        let mut data = vec![0u32; VOLUME as usize];
        let mut idx = 0usize;
        for _ in 0..runs {
            let value = r.read_u32()?;
            let run = r.read_u16()? as usize;
            if idx + run > data.len() {
                return Err(io::Error::new(
                    io::ErrorKind::InvalidData,
                    "ChunkDataPacket: runs overflow chunk volume",
                ));
            }
            for slot in &mut data[idx..idx + run] {
                *slot = value;
            }
            idx += run;
        }
        if idx != data.len() {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "ChunkDataPacket: runs underflow chunk volume",
            ));
        }
        Ok(Self {
            cx,
            cy,
            cz,
            voxel_data: data,
            coord_offset_version,
        })
    }
}

#[derive(Clone, Copy, Debug)]
pub struct PlayerCommand {
    pub player_id: i32,
    pub input: CMoveInput,
}

impl PlayerCommand {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.player_id);
        w.write_f32(self.input.move_direction.x);
        w.write_f32(self.input.move_direction.y);
        w.write_f32(self.input.move_direction.z);
        w.write_bool(self.input.jump_pressed);
        w.write_bool(self.input.sprint_held);
        w.write_bool(self.input.crouch_held);
        w.write_bool(self.input.fly_held);
        w.write_bool(self.input.fly_up_held);
        w.write_bool(self.input.fly_down_held);
        w.write_f32(self.input.yaw);
        w.write_f32(self.input.pitch);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let player_id = r.read_i32()?;
        let input = CMoveInput {
            move_direction: Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?),
            jump_pressed: r.read_bool()?,
            sprint_held: r.read_bool()?,
            crouch_held: r.read_bool()?,
            fly_held: r.read_bool()?,
            fly_up_held: r.read_bool()?,
            fly_down_held: r.read_bool()?,
            yaw: r.read_f32()?,
            pitch: r.read_f32()?,
        };
        Ok(Self { player_id, input })
    }
}

/// Игрок сообщает выбранный аватар (файл в `Avatars/`).
/// Клиент → хост: имя своего аватара; хост → всем: авторитетная рассылка
/// с id отправителя (чтобы новый клиент увидел аватары остальных).
#[derive(Clone, Debug)]
pub struct PlayerAvatarPacket {
    pub player_id: i32,
    pub avatar: String,
}

impl PlayerAvatarPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.player_id);
        w.write_string(&self.avatar);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let player_id = r.read_i32()?;
        let avatar = r.read_string()?;
        Ok(Self { player_id, avatar })
    }
}

/// Клиент → хост: ПРОСЬБА сменить свой режим игры. Не команда: решение
/// принимает сервер (см. Game.SetPlayerGameMode — единственная точка,
/// где можно добавить права/политики). Хост отвечает GameModeSetPacket.
#[derive(Clone, Copy, Debug)]
pub struct GameModeRequestPacket {
    pub player_id: i32,
    pub mode: GameMode,
}

/// Хост → всем: АВТОРИТЕТНЫЙ режим игрока. Рассылается после того, как
/// сервер принял (или проинициализировал) режим. Клиент обязан применять
/// СВОЙ режим только из этого пакета — локальные решения игнорируются.
#[derive(Clone, Copy, Debug)]
pub struct GameModeSetPacket {
    pub player_id: i32,
    pub mode: GameMode,
}

#[derive(Clone, Copy, Debug)]
pub struct PortalTeleportPacket {
    pub player_id: i32,
    pub destination: Vec3,
    pub velocity: Vec3,
}

impl PortalTeleportPacket {
    pub fn serialize(&self, w: &mut BinWriter) {
        w.write_i32(self.player_id);
        w.write_f32(self.destination.x);
        w.write_f32(self.destination.y);
        w.write_f32(self.destination.z);
        w.write_f32(self.velocity.x);
        w.write_f32(self.velocity.y);
        w.write_f32(self.velocity.z);
    }

    pub fn deserialize(r: &mut BinReader) -> io::Result<Self> {
        let player_id = r.read_i32()?;
        let destination = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        let velocity = Vec3::new(r.read_f32()?, r.read_f32()?, r.read_f32()?);
        Ok(Self {
            player_id,
            destination,
            velocity,
        })
    }
}
// ---- Адаптеры-конструкторы пакетов (совместимость с call sites клиента) ----

impl ShotPacket {
    pub fn new(shooter_id: i32, origin: Vec3, direction: Vec3, weapon_id: ItemId) -> Self {
        Self { shooter_id, origin, direction, weapon_id, rtt: 0 }
    }
}

impl RespawnPacket {
    pub fn new(player_id: i32, spawn: Vec3) -> Self {
        Self { player_id, spawn }
    }
}

impl ServerPlayerState {
    pub fn new(
        player_id: i32,
        position: Vec3,
        velocity: Vec3,
        is_grounded: bool,
        is_dead: bool,
    ) -> Self {
        Self { player_id, position, velocity, is_grounded, is_dead }
    }
}

impl ServerStatePacket {
    pub fn new(players: Vec<ServerPlayerState>) -> Self {
        Self { players, coord_offset_version: 0 }
    }
}

impl BlockChangePacket {
    pub fn new(
        player_id: i32,
        x: i32,
        y: i32,
        z: i32,
        block: BlockId,
        variant: u16,
        is_material: bool,
        consume_slot: i8,
    ) -> Self {
        Self { player_id, x, y, z, block, variant, is_material, consume_slot }
    }
}

impl PlayerActionPacket {
    pub fn new(player_id: i32, action: PlayerActionType, selected_slot: u8) -> Self {
        Self { player_id, action, selected_slot: selected_slot as i32 }
    }
}

impl ItemDropPacket {
    pub fn new(
        position: Vec3,
        block: BlockId,
        item: ItemId,
        count: i32,
        velocity: Vec3,
        net_id: i32,
    ) -> Self {
        Self { position, block, item, count, velocity, net_id }
    }
}

impl InventoryActionPacket {
    pub fn click_slot(slot: u8, right: bool) -> Self {
        Self { op: InventoryOpType::ClickSlot, slot, right, count: 0 }
    }
    pub fn take_creative(slot: u8, right: bool) -> Self {
        Self { op: InventoryOpType::TakeCreative, slot, right, count: 0 }
    }
    pub fn drag_place(slot: u8, right: bool, count: i16) -> Self {
        Self { op: InventoryOpType::DragPlace, slot, right, count }
    }
    pub fn gather() -> Self {
        Self { op: InventoryOpType::Gather, slot: 0, right: false, count: 0 }
    }
    pub fn clear_held() -> Self {
        Self { op: InventoryOpType::ClearHeld, slot: 0, right: false, count: 0 }
    }
}

impl InventorySnapshotPacket {
    pub fn new(
        blocks: Vec<BlockId>,
        items: Vec<ItemId>,
        counts: Vec<i32>,
        held_block: BlockId,
        held_item: ItemId,
        held_count: i32,
    ) -> Self {
        Self { blocks, items, counts, held_block, held_item, held_count }
    }
}

impl ServerConfigPacket {
    pub fn new(simulation_distance: i32, default_game_mode: GameMode) -> Self {
        Self { simulation_distance, default_game_mode }
    }
}

impl PlayerCommand {
    pub fn new(player_id: i32, input: CMoveInput) -> Self {
        Self { player_id, input }
    }
}

impl PortalTeleportPacket {
    pub fn new(player_id: i32, destination: Vec3, velocity: Vec3) -> Self {
        Self { player_id, destination, velocity }
    }
}