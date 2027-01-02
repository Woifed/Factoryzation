use std::collections::{HashMap, VecDeque};
use std::net::SocketAddr;
use std::sync::{Arc, Mutex};
use std::time::Instant;

use glam::Vec3;

use factoryzation_common::math::Vector3Int;
use factoryzation_common::networking::{
    BlockChangePacket, ChatPacket, ChunkDataPacket, DamagePacket, DeathPacket, GameModeRequestPacket,
    GameModeSetPacket, InventoryActionPacket, InventorySnapshotPacket, ItemDropPacket,
    PlayerActionPacket, PlayerAvatarPacket, PlayerCommand, PortalTeleportPacket, RespawnPacket,
    ServerConfigPacket,
    ServerStatePacket, ShotPacket, SpawnRequestPacket,
};
use factoryzation_common::networking::binary::{BinReader, BinWriter};
use factoryzation_common::GameMode;

use super::coord_obfuscator::CoordObfuscator;

/// Порядок доставки (аналог `DeliveryMethod` в LiteNetLib).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Delivery {
    Unreliable,
    ReliableUnordered,
    ReliableOrdered,
}

fn make_packet(addr: SocketAddr, payload: Vec<u8>, delivery: Delivery) -> laminar::Packet {
    match delivery {
        Delivery::Unreliable => laminar::Packet::unreliable(addr, payload),
        Delivery::ReliableUnordered => laminar::Packet::reliable_unordered(addr, payload),
        Delivery::ReliableOrdered => laminar::Packet::reliable_ordered(addr, payload, None),
    }
}

/// Типы пакетов (значения байта — один-в-один с C# `PacketType`).
#[repr(u8)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PacketType {
    Command = 1,
    AssignId = 2,
    PlayerLeft = 3,
    Chat = 4,
    BlockChange = 5,
    JumpEvent = 6,
    Damage = 8,
    Shot = 9,
    Death = 10,
    Respawn = 11,
    ServerState = 12,
    ItemDrop = 13,
    Action = 14,
    SpawnRequest = 15,
    ServerConfig = 16,
    // 17 — раньше был ChunkRequest, больше не используется: сервер сам шлёт чанки.
    ChunkData = 18,
    GameModeRequest = 19,
    GameModeSet = 20,
    InventorySnapshot = 21,
    InventoryAction = 22,
    ItemPickup = 23,
    ItemRemove = 24,
    PortalTeleport = 25,
    /// Клиент → хост: список глобальных модов (`id@version`) — сверка до
    /// выдачи сетевого id. Первый пакет клиента, открывает сессию.
    ModList = 26,
    /// Хост → клиент: отказ в подключении из-за несовпадения глобальных
    /// модов (текст причины в теле).
    ModReject = 27,
    /// Клиент → хост / хост → всем: выбранный аватар игрока.
    PlayerAvatar = 28,
}

/// Потокобезопасная очередь входящих пакетов (замена `ConcurrentQueue<T>`).
#[derive(Default)]
struct IncomingQueue<T>(Mutex<VecDeque<T>>);

impl<T> IncomingQueue<T> {
    fn new() -> Self {
        Self(Mutex::new(VecDeque::new()))
    }

    fn enqueue(&self, value: T) {
        self.0.lock().unwrap().push_back(value);
    }

    pub fn try_dequeue(&self) -> Option<T> {
        self.0.lock().unwrap().pop_front()
    }
}

/// Антифлуд-бюджет: скользящее 1-секундное окно на игрока.
#[derive(Clone, Copy)]
struct Budget {
    window_start: Instant,
    count: i32,
}

fn try_consume_budget(budget: &mut HashMap<i32, Budget>, player_id: i32, max_per_second: i32) -> bool {
    let now = Instant::now();
    if let Some(entry) = budget.get(&player_id) {
        if now.duration_since(entry.window_start).as_secs_f64() < 1.0 {
            if entry.count >= max_per_second {
                return false;
            }
            budget.get_mut(&player_id).unwrap().count += 1;
            return true;
        }
    }
    budget.insert(
        player_id,
        Budget {
            window_start: now,
            count: 1,
        },
    );
    true
}

fn cleanup_budget(budget: &mut HashMap<i32, Budget>, now: Instant) {
    budget.retain(|_, v| now.duration_since(v.window_start).as_secs_f64() < 2.0);
}

const MIN_COMMAND_SEND_INTERVAL: f32 = 0.05;
const MAX_BLOCK_CHANGES_PER_SECOND: i32 = 40;
const MAX_ITEM_DROPS_PER_SECOND: i32 = 10;
const MAX_SPAWN_REQUESTS_PER_SECOND: i32 = 2;
const MAX_ITEM_PICKUPS_PER_SECOND: i32 = 20;
const CONNECTION_KEY: &str = "factoryzation";

/// Сетевой транспорт мультиплеера (аналог `MultiplayerPeer` + LiteNetLib).
///
/// Один класс обслуживает обе роли (`is_host`), как и в C# — полный сплит на
/// `HostPeer`/`ClientPeer` отложен до появления runtime-тестов неткода.
/// Вместо `NetManager` — `laminar::Socket` (UDP, reliable/unreliable каналы),
/// вместо `ConcurrentQueue` — `Mutex<VecDeque<_>>`.
pub struct MultiplayerPeer {
    is_host: bool,
    local_player_id: i32,
    connected: bool,
    host_lost: bool,
    status: String,
    join_world_ready: bool,

    socket: Option<Mutex<laminar::Socket>>,
    /// Адрес хоста (для клиента).
    host_addr: Option<SocketAddr>,
    /// Ключ — адрес клиента (аналог `Dictionary<NetPeer, int>`).
    peer_ids: HashMap<SocketAddr, i32>,
    player_rtt: HashMap<i32, u32>,
    next_id: i32,
    next_net_item_id: i32,

    // Дедупликация команд: последнее отправленное состояние ввода.
    last_command_send: Option<Instant>,
    last_sent_move_dir: Vec3,
    last_sent_sprint: bool,
    last_sent_crouch: bool,
    last_sent_fly: bool,
    last_sent_fly_up: bool,
    last_sent_fly_down: bool,
    last_sent_yaw: f32,
    last_sent_pitch: f32,
    has_sent_command: bool,

    // Очереди входящих пакетов (замена ConcurrentQueue).
    incoming_commands: IncomingQueue<PlayerCommand>,
    disconnected_players: IncomingQueue<i32>,
    incoming_chat: IncomingQueue<ChatPacket>,
    incoming_blocks: IncomingQueue<BlockChangePacket>,
    incoming_jumps: IncomingQueue<i32>,
    incoming_damage: IncomingQueue<DamagePacket>,
    incoming_deaths: IncomingQueue<DeathPacket>,
    incoming_respawns: IncomingQueue<RespawnPacket>,
    incoming_shots: IncomingQueue<ShotPacket>,
    incoming_server_states: IncomingQueue<ServerStatePacket>,
    incoming_item_drops: IncomingQueue<ItemDropPacket>,
    incoming_actions: IncomingQueue<PlayerActionPacket>,
    incoming_spawn_requests: IncomingQueue<SpawnRequestPacket>,
    incoming_server_configs: IncomingQueue<ServerConfigPacket>,
    // Клиент → хост: просьбы сменить режим (валидация на сервере).
    incoming_game_mode_requests: IncomingQueue<GameModeRequestPacket>,
    // Хост → клиент: авторитетные режимы игроков.
    incoming_game_mode_sets: IncomingQueue<GameModeSetPacket>,
    // Клиент → хост: запрос телепорта через портал.
    incoming_portal_teleports: IncomingQueue<PortalTeleportPacket>,
    // Клиент → хост: операции над своим инвентарём (с атрибуцией peer'а).
    incoming_inventory_actions: IncomingQueue<(i32, InventoryActionPacket)>,
    // Хост → клиент: авторитетные снапшоты инвентаря (персональные).
    incoming_inventory_snapshots: IncomingQueue<(i32, InventorySnapshotPacket)>,
    // Клиент → хост: заявки на подбор предмета.
    incoming_item_pickups: IncomingQueue<(i32, i32)>,
    // Хост → всем: предметы, исчезнувшие из мира.
    incoming_item_removes: IncomingQueue<i32>,
    // Хост: клиентские заявки на дроп предметов (нужна атрибуция отправителя).
    incoming_item_drop_requests: IncomingQueue<(i32, ItemDropPacket)>,
    // Клиент → хост / хост → клиент: выбранные аватары игроков.
    incoming_player_avatars: IncomingQueue<PlayerAvatarPacket>,
    // Клиент: полученные от сервера чанки (с локальными координатами).
    incoming_chunks: IncomingQueue<ChunkDataPacket>,

    // Хост: пер-игроковая координатная обфускация (ротация 5 мин).
    obfuscator: CoordObfuscator,
    // Клиент: состояние обфускации кадра.
    remote_coord_offset_version: i32,

    // Антифлуд (только хост).
    block_change_budget: HashMap<i32, Budget>,
    item_drop_budget: HashMap<i32, Budget>,
    spawn_request_budget: HashMap<i32, Budget>,
    item_pickup_budget: HashMap<i32, Budget>,
    last_budget_cleanup: Instant,

    /// Host-only: отклонять пакеты от мёртвых игроков.
    pub is_player_dead_callback: Option<Box<dyn Fn(i32) -> bool + Send + Sync>>,
    /// Хост: хук нового игрока (после выдачи id).
    pub on_player_joined_callback: Option<Box<dyn Fn(i32) + Send + Sync>>,

    // ===== Моддинг: сверка глобальных модов при подключении =====
    /// Глобальные моды этого пира (`side: "global"`) как `(id, version)`.
    /// Хост сравнивает свой список с клиентским ([`verify_global_mods`]).
    mod_list: Vec<(String, String)>,
    /// Клиент: причина отказа хоста (пакет `ModReject`). `Some` — подключение
    /// запрещено, реестр модов не совпал.
    mod_reject: Option<String>,
    /// Хост: адреса, отклонённые по `ModList` (время + причина) — ленивое
    /// приветствие не должно выдавать им id повторно.
    rejected_peers: HashMap<SocketAddr, (Instant, String)>,
}

impl MultiplayerPeer {
    pub fn new(is_host: bool) -> Self {
        Self {
            is_host,
            local_player_id: if is_host { 0 } else { -1 },
            connected: false,
            host_lost: false,
            status: "Idle".to_string(),
            join_world_ready: false,
            socket: None,
            host_addr: None,
            peer_ids: HashMap::new(),
            player_rtt: HashMap::new(),
            next_id: 1,
            next_net_item_id: 0,
            last_command_send: None,
            last_sent_move_dir: Vec3::ZERO,
            last_sent_sprint: false,
            last_sent_crouch: false,
            last_sent_fly: false,
            last_sent_fly_up: false,
            last_sent_fly_down: false,
            last_sent_yaw: 0.0,
            last_sent_pitch: 0.0,
            has_sent_command: false,
            incoming_commands: IncomingQueue::new(),
            disconnected_players: IncomingQueue::new(),
            incoming_chat: IncomingQueue::new(),
            incoming_blocks: IncomingQueue::new(),
            incoming_jumps: IncomingQueue::new(),
            incoming_damage: IncomingQueue::new(),
            incoming_deaths: IncomingQueue::new(),
            incoming_respawns: IncomingQueue::new(),
            incoming_shots: IncomingQueue::new(),
            incoming_server_states: IncomingQueue::new(),
            incoming_item_drops: IncomingQueue::new(),
            incoming_actions: IncomingQueue::new(),
            incoming_spawn_requests: IncomingQueue::new(),
            incoming_server_configs: IncomingQueue::new(),
            incoming_game_mode_requests: IncomingQueue::new(),
            incoming_game_mode_sets: IncomingQueue::new(),
            incoming_portal_teleports: IncomingQueue::new(),
            incoming_inventory_actions: IncomingQueue::new(),
            incoming_inventory_snapshots: IncomingQueue::new(),
            incoming_item_pickups: IncomingQueue::new(),
            incoming_item_removes: IncomingQueue::new(),
            incoming_item_drop_requests: IncomingQueue::new(),
            incoming_player_avatars: IncomingQueue::new(),
            incoming_chunks: IncomingQueue::new(),
            obfuscator: CoordObfuscator::new(),
            remote_coord_offset_version: -1,
            block_change_budget: HashMap::new(),
            item_drop_budget: HashMap::new(),
            spawn_request_budget: HashMap::new(),
            item_pickup_budget: HashMap::new(),
            last_budget_cleanup: Instant::now(),
            is_player_dead_callback: None,
            on_player_joined_callback: None,
            mod_list: Vec::new(),
            mod_reject: None,
            rejected_peers: HashMap::new(),
        }
    }

    /// Задаёт список глобальных модов этого пира для сетевого
    /// рукопожатия (`ModRegistry::global_mod_list`).
    pub fn set_mod_list(&mut self, list: Vec<(String, String)>) {
        self.mod_list = list;
    }

    /// Клиент: причина отказа хоста по несовпадению глобальных модов.
    pub fn mod_reject(&self) -> Option<&str> {
        self.mod_reject.as_deref()
    }

    pub fn local_player_id(&self) -> i32 {
        self.local_player_id
    }

    pub fn set_local_player_id(&mut self, id: i32) {
        self.local_player_id = id;
    }

    pub fn connected(&self) -> bool {
        self.connected
    }

    pub fn host_lost(&self) -> bool {
        self.host_lost
    }

    pub fn status(&self) -> &str {
        &self.status
    }

    /// Клиент: true, когда уже пришло хотя бы одно авторитетное
    /// сетевое состояние мира (ServerState или ChunkData). До этого момента
    /// Game не должна запускать мир — без ID/позиции/спавна локальный игрок
    /// появляется в координатах (0,0,0) и проваливается в пустоту.
    pub fn join_world_ready(&self) -> bool {
        self.join_world_ready
    }

    /// Счётчик ротаций offset'а. На хосте — авторитетное значение; на клиенте —
    /// последняя версия, присланная хостом внутри ChunkData/ServerState.
    pub fn coord_offset_version(&self) -> i32 {
        if self.is_host {
            self.obfuscator.version()
        } else {
            self.remote_coord_offset_version
        }
    }

    /// Текущий offset указанного игрока, если уже выдан (только хост).
    pub fn try_get_coord_offset(&self, player_id: i32) -> Option<Vec3> {
        self.obfuscator.try_get(player_id)
    }

    /// Текущий координатный сдвиг игрока для отправки (только хост).
    pub fn get_chunk_send_offset(&mut self, player_id: i32) -> Vec3 {
        self.obfuscator.get(player_id)
    }

    /// Хост: выдача сетевых id предметам (монотонный счётчик).
    pub fn next_net_item_id(&mut self) -> i32 {
        self.next_net_item_id += 1;
        self.next_net_item_id
    }

    pub fn start_host(&mut self, port: u16) -> bool {
        self.local_player_id = 0;
        self.status = format!("Starting server...");
        let addr: SocketAddr = format!("0.0.0.0:{port}").parse().unwrap();
        match laminar::Socket::bind(addr) {
            Ok(socket) => {
                self.socket = Some(Mutex::new(socket));
                self.status = format!("Hosting on port {port}");
                self.connected = true;
                true
            }
            Err(_) => {
                self.status = format!("Failed to bind port {port}");
                false
            }
        }
    }

    pub fn connect(&mut self, ip: &str, port: u16) -> bool {
        self.status = format!("Connecting to {ip}:{port} ...");
        let local: SocketAddr = "0.0.0.0:0".parse().unwrap();
        let socket = match laminar::Socket::bind(local) {
            Ok(s) => s,
            Err(_) => {
                self.status = "Failed to start network".to_string();
                return false;
            }
        };
        let remote: SocketAddr = format!("{ip}:{port}").parse().unwrap();
        // laminar соединяется лениво — отправка первого пакета открывает
        // сессию. Первым уходит список глобальных модов: хост сверяет его
        // ДО выдачи сетевого id (раньше здесь был безликий "hello").
        let mut socket = socket;
        let payload = Self::encode_mod_list(&self.mod_list);
        let _ = socket.send(laminar::Packet::reliable_unordered(remote, payload));
        self.socket = Some(Mutex::new(socket));
        self.host_addr = Some(remote);

        let start = Instant::now();
        while self.local_player_id < 0
            && self.mod_reject.is_none()
            && start.elapsed().as_millis() < 5000
        {
            self.update();
            std::thread::sleep(std::time::Duration::from_millis(10));
        }
        if let Some(reason) = self.mod_reject.clone() {
            // Хост отклонил набор глобальных модов — сообщаем причину.
            self.status = format!("Mods mismatch: {reason}");
            return false;
        }
        if self.local_player_id < 0 {
            self.status = "Failed to receive player id from host".to_string();
            return false;
        }
        true
    }

    /// Опрос сети (аналог `NetManager.PollEvents`) + ленивая чистка
    /// бюджетов антифлуда (~раз в секунду).
    pub fn update(&mut self) {
        self.poll_events();
        if self.last_budget_cleanup.elapsed().as_secs_f64() >= 1.0 {
            self.last_budget_cleanup = Instant::now();
            self.cleanup_budgets();
        }
    }

    fn cleanup_budgets(&mut self) {
        let now = Instant::now();
        cleanup_budget(&mut self.block_change_budget, now);
        cleanup_budget(&mut self.item_drop_budget, now);
        cleanup_budget(&mut self.spawn_request_budget, now);
        cleanup_budget(&mut self.item_pickup_budget, now);
        // Отклонённые адреса держим недолго: UDP и так пересылает отказ.
        self.rejected_peers
            .retain(|_, (at, _)| now.duration_since(*at).as_secs() < 60);
    }

    fn is_player_dead(&self, player_id: i32) -> bool {
        self.is_player_dead_callback
            .as_ref()
            .map(|cb| cb(player_id))
            .unwrap_or(false)
    }

    // ---------- отправка ----------

    pub fn send_command(&mut self, command: &PlayerCommand) {
        if self.local_player_id < 0 {
            return;
        }
        if self.is_host {
            let payload = encode_command(command);
            self.send_to_all(&payload, Delivery::Unreliable, None);
            return;
        }
        // Клиент: дедупликация — шлём только при изменении ввода либо по таймеру.
        let inp = &command.input;
        let now = Instant::now();
        let elapsed = self
            .last_command_send
            .map(|t| now.duration_since(t).as_secs_f32())
            .unwrap_or(f32::MAX);
        let interval_expired = elapsed >= MIN_COMMAND_SEND_INTERVAL;
        let changed = !self.has_sent_command
            || inp.move_direction != self.last_sent_move_dir
            || inp.sprint_held != self.last_sent_sprint
            || inp.crouch_held != self.last_sent_crouch
            || inp.fly_held != self.last_sent_fly
            || inp.fly_up_held != self.last_sent_fly_up
            || inp.fly_down_held != self.last_sent_fly_down
            || inp.yaw != self.last_sent_yaw
            || inp.pitch != self.last_sent_pitch;
        if !changed && !interval_expired {
            return;
        }
        self.last_command_send = Some(now);
        self.has_sent_command = true;
        self.last_sent_move_dir = inp.move_direction;
        self.last_sent_sprint = inp.sprint_held;
        self.last_sent_crouch = inp.crouch_held;
        self.last_sent_fly = inp.fly_held;
        self.last_sent_fly_up = inp.fly_up_held;
        self.last_sent_fly_down = inp.fly_down_held;
        self.last_sent_yaw = inp.yaw;
        self.last_sent_pitch = inp.pitch;

        let payload = encode_command(command);
        self.send_to_host(&payload, Delivery::Unreliable);
    }

    pub fn send_jump(&self) {
        if self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::JumpEvent as u8);
        w.write_i32(self.local_player_id);
        self.send_all_or_host(&w.into_vec(), Delivery::ReliableUnordered);
    }

    pub fn send_chat(&self, text: &str, player_id: i32) {
        if self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::Chat as u8);
        w.write_i32(player_id);
        w.write_string(text);
        self.send_all_or_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    pub fn send_block_change(&self, block: &BlockChangePacket) {
        if self.local_player_id < 0 || !self.is_host {
            return;
        }
        // Per-recipient: координаты передаются в пространстве КАЖДОГО клиента
        // (с его персональным offset). Иначе клиент применяет чужое «серверное»
        // изменение в своём обфусцированном мире — и пробивает дыры в своих
        // чанках (мир «моргает» перестройками под ногами).
        let targets: Vec<(SocketAddr, i32)> = self
            .peer_ids
            .iter()
            .map(|(addr, id)| (*addr, *id))
            .collect();
        for (addr, id) in targets {
            let offset = self.obfuscator.try_get(id).unwrap_or(Vec3::ZERO);
            let mut w = BinWriter::new();
            w.write_u8(PacketType::BlockChange as u8);
            w.write_i32(block.player_id);
            w.write_i32(block.x + offset.x.round() as i32);
            w.write_i32(block.y + offset.y.round() as i32);
            w.write_i32(block.z + offset.z.round() as i32);
            w.write_i32(block.block as i32);
            w.write_u16(block.variant);
            w.write_bool(block.is_material);
            w.write_i8(-1);
            self.send_raw(addr, &w.into_vec(), Delivery::ReliableOrdered);
        }
    }

    /// Клиент → хост: предложение об изменении блока (в обфусцированных
    /// координатах клиента — хост сам снимет сдвиг).
    pub fn send_block_change_request(&self, block: &BlockChangePacket) {
        if self.local_player_id < 0 || self.is_host {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::BlockChange as u8);
        w.write_i32(block.player_id);
        w.write_i32(block.x);
        w.write_i32(block.y);
        w.write_i32(block.z);
        w.write_i32(block.block as i32);
        w.write_u16(block.variant);
        w.write_bool(block.is_material);
        w.write_i8(block.consume_slot);
        self.send_to_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    /// Хост: переводит BlockChange из пространства клиента-отправителя
    /// в серверные координаты (вычитает его персональный offset).
    pub fn unobfuscate_block_change(&mut self, packet: BlockChangePacket, player_id: i32) -> BlockChangePacket {
        let offset = self.obfuscator.get(player_id);
        BlockChangePacket {
            player_id: packet.player_id,
            x: packet.x - offset.x.round() as i32,
            y: packet.y - offset.y.round() as i32,
            z: packet.z - offset.z.round() as i32,
            ..packet
        }
    }

    fn broadcast_to_clients(&self, payload: &[u8], except: SocketAddr) {
        for addr in self.peer_ids.keys().copied().collect::<Vec<_>>() {
            if addr == except {
                continue;
            }
            self.send_raw(addr, payload, Delivery::Unreliable);
        }
    }

    fn send_id_assignment(&self, addr: SocketAddr, id: i32) {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::AssignId as u8);
        w.write_i32(id);
        self.send_raw(addr, &w.into_vec(), Delivery::ReliableOrdered);
    }

    fn broadcast_player_left(&self, id: i32) {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::PlayerLeft as u8);
        w.write_i32(id);
        self.send_to_all(&w.into_vec(), Delivery::ReliableOrdered, None);
    }

    fn encode_chat(packet: &ChatPacket) -> Vec<u8> {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::Chat as u8);
        w.write_i32(packet.player_id);
        w.write_string(&packet.text);
        w.into_vec()
    }

    fn encode_block(block: &BlockChangePacket) -> Vec<u8> {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::BlockChange as u8);
        w.write_i32(block.player_id);
        w.write_i32(block.x);
        w.write_i32(block.y);
        w.write_i32(block.z);
        w.write_i32(block.block as i32);
        w.write_u16(block.variant);
        w.write_bool(block.is_material);
        // Ретрансляция другим клиентам: списание инвентаря — дело актёра,
        // им ConsumeSlot не нужен.
        w.write_i8(-1);
        w.into_vec()
    }

    // ---------- очереди ----------

    pub fn try_dequeue_command(&self) -> Option<PlayerCommand> {
        self.incoming_commands.try_dequeue()
    }

    pub fn try_dequeue_disconnected_player(&self) -> Option<i32> {
        self.disconnected_players.try_dequeue()
    }

    pub fn try_dequeue_chat(&self) -> Option<ChatPacket> {
        self.incoming_chat.try_dequeue()
    }

    pub fn try_dequeue_block_change(&self) -> Option<BlockChangePacket> {
        self.incoming_blocks.try_dequeue()
    }

    pub fn try_dequeue_jump(&self) -> Option<i32> {
        self.incoming_jumps.try_dequeue()
    }

    pub fn try_dequeue_damage(&self) -> Option<DamagePacket> {
        self.incoming_damage.try_dequeue()
    }

    pub fn try_dequeue_death(&self) -> Option<DeathPacket> {
        self.incoming_deaths.try_dequeue()
    }

    pub fn try_dequeue_respawn(&self) -> Option<RespawnPacket> {
        self.incoming_respawns.try_dequeue()
    }

    pub fn try_dequeue_shot(&self) -> Option<ShotPacket> {
        self.incoming_shots.try_dequeue()
    }

    pub fn try_dequeue_server_state(&self) -> Option<ServerStatePacket> {
        self.incoming_server_states.try_dequeue()
    }

    pub fn try_dequeue_item_drop(&self) -> Option<ItemDropPacket> {
        self.incoming_item_drops.try_dequeue()
    }

    pub fn try_dequeue_action(&self) -> Option<PlayerActionPacket> {
        self.incoming_actions.try_dequeue()
    }

    pub fn try_dequeue_game_mode_request(&self) -> Option<GameModeRequestPacket> {
        self.incoming_game_mode_requests.try_dequeue()
    }

    pub fn try_dequeue_game_mode_set(&self) -> Option<GameModeSetPacket> {
        self.incoming_game_mode_sets.try_dequeue()
    }

    pub fn try_dequeue_inventory_action(&self) -> Option<(i32, InventoryActionPacket)> {
        self.incoming_inventory_actions.try_dequeue()
    }

    pub fn try_dequeue_inventory_snapshot(&self) -> Option<(i32, InventorySnapshotPacket)> {
        self.incoming_inventory_snapshots.try_dequeue()
    }

    pub fn try_dequeue_item_pickup_claim(&self) -> Option<(i32, i32)> {
        self.incoming_item_pickups.try_dequeue()
    }

    pub fn try_dequeue_item_remove(&self) -> Option<i32> {
        self.incoming_item_removes.try_dequeue()
    }

    /// Хост: клиентская заявка на дроп предметов.
    pub fn try_dequeue_item_drop_request(&self) -> Option<(i32, ItemDropPacket)> {
        self.incoming_item_drop_requests.try_dequeue()
    }

    pub fn try_dequeue_player_avatar(&self) -> Option<PlayerAvatarPacket> {
        self.incoming_player_avatars.try_dequeue()
    }

    pub fn try_dequeue_spawn_request(&self) -> Option<SpawnRequestPacket> {
        self.incoming_spawn_requests.try_dequeue()
    }

    pub fn try_dequeue_server_config(&self) -> Option<ServerConfigPacket> {
        self.incoming_server_configs.try_dequeue()
    }

    pub fn try_dequeue_chunk_data(&self) -> Option<ChunkDataPacket> {
        self.incoming_chunks.try_dequeue()
    }

    pub fn try_dequeue_portal_teleport(&self) -> Option<PortalTeleportPacket> {
        self.incoming_portal_teleports.try_dequeue()
    }

    // ---------- остальная отправка ----------

    pub fn send_item_drop(&mut self, drop: &ItemDropPacket) {
        if self.local_player_id < 0 {
            return;
        }
        if self.is_host {
            // Хост сам спавнит предмет у себя (его дроп уже авторитетен):
            // выдаём сетевой id и рассылаем ВСЕМ клиентам с этим id.
            // Отправитель-клиент при этом тоже получает эхо со своим id —
            // по нему он «усыновляет» своё предсказанное существо.
            let targets: Vec<(SocketAddr, i32)> = self
                .peer_ids
                .iter()
                .map(|(addr, id)| (*addr, *id))
                .collect();
            for (addr, id) in targets {
                let offset = self.obfuscator.get(id);
                let shifted = ItemDropPacket {
                    position: drop.position + offset,
                    ..*drop
                };
                let payload = encode_packet_body(PacketType::ItemDrop, |w| {
                    shifted.serialize(w);
                });
                self.send_raw(addr, &payload, Delivery::ReliableOrdered);
            }
            return;
        }
        // Клиент → хост: ЗАЯВКА на дроп (NetId=0). Хост проверит, что у
        // игрока реально есть эти предметы, спишет их и разошлёт спавн
        // с настоящим id.
        let payload = encode_packet_body(PacketType::ItemDrop, |w| {
            drop.serialize(w);
        });
        self.send_to_host(&payload, Delivery::ReliableOrdered);
    }

    /// Отправить выбранный аватар: клиент → хосту, хост → всем клиентам
    /// (и в собственную очередь, чтобы локальная логика видела тот же снимок).
    pub fn send_player_avatar(&self, player_id: i32, avatar: &str) {
        if self.local_player_id < 0 {
            return;
        }
        let packet = PlayerAvatarPacket {
            player_id,
            avatar: avatar.chars().take(128).collect(),
        };
        let payload = encode_packet_body(PacketType::PlayerAvatar, |w| {
            packet.serialize(w);
        });
        if self.is_host {
            self.send_to_all(&payload, Delivery::ReliableOrdered, None);
            self.incoming_player_avatars.enqueue(packet);
        } else {
            self.send_to_host(&payload, Delivery::ReliableOrdered);
        }
    }

    /// Хост → всем клиентам: разослать известный аватар без локальной
    /// постановки в очередь (используется для догоняющей синхронизации
    /// новому клиенту, чтобы не зациклить обработку на хосте).
    pub fn broadcast_player_avatar(&self, player_id: i32, avatar: &str) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        let packet = PlayerAvatarPacket {
            player_id,
            avatar: avatar.chars().take(128).collect(),
        };
        let payload = encode_packet_body(PacketType::PlayerAvatar, |w| {
            packet.serialize(w);
        });
        self.send_to_all(&payload, Delivery::ReliableOrdered, None);
    }

    pub fn send_action(&self, action: &PlayerActionPacket) {
        if self.local_player_id < 0 || self.is_host {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::Action as u8);
        w.write_i32(action.player_id);
        w.write_u8(action.action as u8);
        w.write_i32(action.selected_slot);
        self.send_to_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    pub fn send_game_mode_request(&self, mode_: GameMode) {
        if self.local_player_id < 0 || self.is_host {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::GameModeRequest as u8);
        w.write_i32(self.local_player_id);
        w.write_u8(mode_ as u8);
        self.send_to_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    /// Хост: рассылает всем авторитетный режим игрока (и себе локально его
    /// не нужно — хост применил его сам).
    pub fn send_game_mode_set(&self, player_id: i32, mode_: GameMode) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::GameModeSet as u8);
        w.write_i32(player_id);
        w.write_u8(mode_ as u8);
        self.send_to_all(&w.into_vec(), Delivery::ReliableOrdered, None);
    }

    pub fn send_inventory_action(&self, action: &InventoryActionPacket) {
        if self.local_player_id < 0 || self.is_host {
            return;
        }
        let payload = encode_packet_body(PacketType::InventoryAction, |w| {
            action.serialize(w);
        });
        self.send_to_host(&payload, Delivery::ReliableOrdered);
    }

    /// Хост: персональный авторитетный снапшот инвентаря игроку.
    pub fn send_inventory_snapshot(&self, player_id: i32, snapshot: &InventorySnapshotPacket) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        for (addr, id) in self.peer_ids.clone() {
            if id != player_id {
                continue;
            }
            let payload = encode_packet_body(PacketType::InventorySnapshot, |w| {
                snapshot.serialize(w);
            });
            self.send_raw(addr, &payload, Delivery::ReliableOrdered);
            return;
        }
    }

    pub fn send_item_pickup_claim(&self, net_id: i32) {
        if self.local_player_id < 0 || self.is_host {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::ItemPickup as u8);
        w.write_i32(net_id);
        self.send_to_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    /// Хост: всем, что предмет netId исчез из мира.
    pub fn send_item_remove(&self, net_id: i32) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::ItemRemove as u8);
        w.write_i32(net_id);
        self.send_to_all(&w.into_vec(), Delivery::ReliableOrdered, None);
    }

    pub fn send_spawn_request(&mut self, player_id: i32) {
        if self.local_player_id < 0 {
            return;
        }
        if self.is_host {
            // Локальный путь: хост сам себе ставит заявку в очередь.
            self.incoming_spawn_requests
                .enqueue(SpawnRequestPacket { player_id });
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::SpawnRequest as u8);
        w.write_i32(player_id);
        self.send_to_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    /// Round-trip time (ms) to the given player, or 0 for the local/host player.
    /// Used by the host for shot lag compensation.
    pub fn get_rtt(&self, player_id: i32) -> i32 {
        self.player_rtt.get(&player_id).copied().unwrap_or(0) as i32
    }

    pub fn send_shot(&mut self, shot: &ShotPacket) {
        if self.local_player_id < 0 {
            return;
        }
        if self.is_host {
            // Хост обрабатывает свой выстрел локально (server-authoritative)
            // и рассылает трейсер клиентам с ИХ персональными сдвигами.
            self.incoming_shots.enqueue(*shot);
            self.broadcast_shot(*shot, shot.shooter_id);
            return;
        }
        let payload = encode_packet_body(PacketType::Shot, |w| {
            shot.serialize(w);
        });
        self.send_to_host(&payload, Delivery::ReliableUnordered);
    }

    pub fn send_portal_teleport(&mut self, teleport: &PortalTeleportPacket) {
        if self.local_player_id < 0 {
            return;
        }
        if self.is_host {
            self.incoming_portal_teleports.enqueue(*teleport);
            return;
        }
        let payload = encode_packet_body(PacketType::PortalTeleport, |w| {
            teleport.serialize(w);
        });
        self.send_to_host(&payload, Delivery::ReliableOrdered);
    }

    /// Хост: рассылает выстрел всем подключённым клиентам (кроме стрелка),
    /// сдвигая origin на персональный offset каждого получателя.
    fn broadcast_shot(&mut self, shot: ShotPacket, exclude_id: i32) {
        let targets: Vec<(SocketAddr, i32)> = self
            .peer_ids
            .iter()
            .map(|(addr, id)| (*addr, *id))
            .collect();
        for (addr, id) in targets {
            if id == exclude_id {
                continue;
            }
            let offset = self.obfuscator.get(id);
            let shifted = ShotPacket {
                origin: shot.origin + offset,
                ..shot
            };
            let payload = encode_packet_body(PacketType::Shot, |w| {
                shifted.serialize(w);
            });
            self.send_raw(addr, &payload, Delivery::ReliableUnordered);
        }
    }

    pub fn send_damage(&self, target_id: i32, amount: f32, attacker_id: i32) {
        if self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::Damage as u8);
        w.write_i32(target_id);
        w.write_f32(amount);
        w.write_i32(attacker_id);
        self.send_all_or_host(&w.into_vec(), Delivery::ReliableUnordered);
    }

    pub fn send_death(&self, player_id: i32, attacker_id: i32) {
        if self.local_player_id < 0 {
            return;
        }
        let mut w = BinWriter::new();
        w.write_u8(PacketType::Death as u8);
        w.write_i32(player_id);
        w.write_i32(attacker_id);
        self.send_all_or_host(&w.into_vec(), Delivery::ReliableOrdered);
    }

    pub fn send_respawn(&mut self, player_id: i32, spawn: Vec3) {
        if self.local_player_id < 0 {
            return;
        }
        let payload = encode_packet_body(PacketType::Respawn, |w| {
            RespawnPacket {
                player_id,
                spawn,
            }
            .serialize(w);
        });
        if self.is_host {
            // Per-recipient: точка спавна сдвигается на offset получателя.
            let targets: Vec<(SocketAddr, i32)> = self
                .peer_ids
                .iter()
                .map(|(addr, id)| (*addr, *id))
                .collect();
            for (addr, id) in targets {
                let offset = self.obfuscator.get(id);
                let shifted = encode_packet_body(PacketType::Respawn, |w| {
                    RespawnPacket {
                        player_id,
                        spawn: spawn + offset,
                    }
                    .serialize(w);
                });
                self.send_raw(addr, &shifted, Delivery::ReliableOrdered);
            }
            return;
        }
        self.send_to_host(&payload, Delivery::ReliableOrdered);
    }

    pub fn send_server_state(&mut self, packet: &ServerStatePacket) {
        if !self.is_host {
            return;
        }
        // Каждому клиенту отправляем позиции, сдвинутые на ЕГО персональный
        // обфусцированный offset — так клиент (и его F3-экран) видит только
        // обфусцированные координаты, а реальные остаются на сервере.
        let targets: Vec<(SocketAddr, i32)> = self
            .peer_ids
            .iter()
            .map(|(addr, id)| (*addr, *id))
            .collect();
        for (addr, id) in targets {
            let offset = self.obfuscator.get(id);
            let shifted: Vec<_> = packet
                .players
                .iter()
                .map(|p| factoryzation_common::networking::ServerPlayerState {
                    player_id: p.player_id,
                    position: p.position + offset,
                    ..*p
                })
                .collect();
            // Версия сдвига: клиент ей отличает пришедший пакет от возможной
            // ротации offset'а, случившейся в полёте (полный ресет пространства).
            let payload = encode_packet_body(PacketType::ServerState, |w| {
                ServerStatePacket {
                    players: shifted.clone(),
                    coord_offset_version: self.obfuscator.version(),
                }
                .serialize(w);
            });
            self.send_raw(addr, &payload, Delivery::Unreliable);
        }
    }

    /// Хост: сообщает клиенту параметры мира (дистанцию симуляции и др.),
    /// которые тот обязан применить вместо своих настроек.
    pub fn send_server_config(&self, player_id: i32, config: &ServerConfigPacket) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        for (addr, id) in self.peer_ids.clone() {
            if id != player_id {
                continue;
            }
            let payload = encode_packet_body(PacketType::ServerConfig, |w| {
                config.serialize(w);
            });
            self.send_raw(addr, &payload, Delivery::ReliableOrdered);
            return;
        }
    }

    /// Хост: отправляет клиенту полные воксельные данные чанка, сдвинув
    /// координаты на персональный offset получателя. Инициатива всегда у
    /// сервера — клиент ничего не запрашивает.
    pub fn send_chunk_data(&mut self, player_id: i32, server_coord: Vector3Int, voxel_data: Vec<u32>) {
        if !self.is_host || self.local_player_id < 0 {
            return;
        }
        let addr = match self
            .peer_ids
            .iter()
            .find(|(_, id)| **id == player_id)
            .map(|(a, _)| *a)
        {
            Some(a) => a,
            None => return,
        };
        let offset = self.obfuscator.get(player_id);
        let ox = (offset.x / 32.0).round() as i32;
        let oy = (offset.y / 32.0).round() as i32;
        let oz = (offset.z / 32.0).round() as i32;
        // Храним версию ротации offset'а рядом с чанком: клиент, увидев
        // несовпадение с прошлым значением, бросает старое пространство до
        // того, как успеет отрендерить кусок «чужого» мира поверх своего.
        let packet = ChunkDataPacket {
            cx: server_coord.x + ox,
            cy: server_coord.y + oy,
            cz: server_coord.z + oz,
            voxel_data,
            coord_offset_version: self.obfuscator.version(),
        };
        let payload = encode_packet_body(PacketType::ChunkData, |w| {
            packet.serialize(w);
        });
        self.send_raw(addr, &payload, Delivery::ReliableOrdered);
    }

    // ---------- внутренняя отправка ----------

    /// Кодирует пакет `ModList`: счётчик пар `(id, version)`.
    fn encode_mod_list(list: &[(String, String)]) -> Vec<u8> {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::ModList as u8);
        w.write_i32(list.len() as i32);
        for (id, version) in list {
            w.write_string(id);
            w.write_string(version);
        }
        w.into_vec()
    }

    /// Хост: отказ в подключении из-за несовпадения глобальных модов.
    fn send_mod_reject(&self, addr: SocketAddr, reason: &str) {
        let mut w = BinWriter::new();
        w.write_u8(PacketType::ModReject as u8);
        w.write_string(reason);
        self.send_raw(addr, &w.into_vec(), Delivery::ReliableOrdered);
    }

    fn send_raw(&self, addr: SocketAddr, payload: &[u8], delivery: Delivery) {
        if let Some(socket) = &self.socket {
            let packet = make_packet(addr, payload.to_vec(), delivery);
            let _ = socket.lock().unwrap().send(packet);
        }
    }

    fn send_to_all(&self, payload: &[u8], delivery: Delivery, except: Option<SocketAddr>) {
        for addr in self.peer_ids.keys().copied().collect::<Vec<_>>() {
            if Some(addr) == except {
                continue;
            }
            self.send_raw(addr, payload, delivery);
        }
    }

    fn send_to_host(&self, payload: &[u8], delivery: Delivery) {
        if let Some(addr) = self.host_addr {
            self.send_raw(addr, payload, delivery);
        }
    }

    fn send_all_or_host(&self, payload: &[u8], delivery: Delivery) {
        if self.is_host {
            self.send_to_all(payload, delivery, None);
        } else {
            self.send_to_host(payload, delivery);
        }
    }

    // ---------- приём ----------

    /// Опрос laminar-событий (аналог `INetEventListener` колбэков).
    fn poll_events(&mut self) {
        let events: Vec<laminar::SocketEvent> = {
            let Some(socket) = self.socket.as_ref() else {
                return;
            };
            let mut guard = socket.lock().unwrap();
            guard.manual_poll(Instant::now());
            let mut out = Vec::new();
            while let Some(ev) = guard.recv() {
                out.push(ev);
            }
            out
        };
        for ev in events {
            self.handle_event(ev);
        }
    }

    fn handle_event(&mut self, event: laminar::SocketEvent) {
        match event {
            laminar::SocketEvent::Packet(packet) => {
                let addr = packet.addr();
                let payload = packet.payload().to_vec();
                if let Err(e) = self.on_receive(addr, &payload) {
                    eprintln!("[Multiplayer] Receive error: {e}");
                }
            }
            laminar::SocketEvent::Disconnect(addr) => self.on_peer_disconnected(addr),
            laminar::SocketEvent::Timeout(addr) => self.on_peer_disconnected(addr),
            laminar::SocketEvent::Connect(_) => {}
        }
    }

    /// Хост: сверка глобальных модов клиента (пакет `ModList`).
    ///
    /// Успех — выдаёт сетевой id (если ещё не выдан) и пускает пира в
    /// сеанс; отказ — шлёт `ModReject` с причиной и запоминает адрес,
    /// чтобы ленивое приветствие не пустило его дальше.
    fn on_mod_list(
        &mut self,
        addr: SocketAddr,
        r: &mut BinReader,
    ) -> Result<(), Box<dyn std::error::Error>> {
        let count = r.read_i32()?.clamp(0, 1024);
        let mut client_list = Vec::with_capacity(count as usize);
        for _ in 0..count {
            let id = r.read_string()?;
            let version = r.read_string()?;
            client_list.push((id, version));
        }
        if let Err(err) =
            factoryzation_engine::verify_global_mods(&self.mod_list, &client_list)
        {
            let reason = err.to_string();
            eprintln!("[Net] rejecting {addr}: {reason}");
            self.send_mod_reject(addr, &reason);
            if self.peer_ids.contains_key(&addr) {
                // id уже выдан (порядок пакетов нарушен) — кикаем пира.
                self.on_peer_disconnected(addr);
            }
            self.rejected_peers.insert(addr, (Instant::now(), reason));
            return Ok(());
        }
        self.rejected_peers.remove(&addr);
        if !self.peer_ids.contains_key(&addr) {
            // Первый пакет — обычный путь входа: выдаём id.
            self.on_peer_connected(addr);
        }
        Ok(())
    }

    fn on_peer_connected(&mut self, addr: SocketAddr) {
        if self.is_host {
            let assigned_id = self.next_id;
            self.next_id += 1;
            self.peer_ids.insert(addr, assigned_id);
            // сразу выдаём персональный сдвиг
            let _ = self.obfuscator.get(assigned_id);
            self.send_id_assignment(addr, assigned_id);
            if let Some(cb) = self.on_player_joined_callback.as_ref() {
                cb(assigned_id);
            }
            self.status = format!("Player {assigned_id} connected");
        } else {
            self.connected = true;
            self.status = "Connected".to_string();
        }
    }

    fn on_peer_disconnected(&mut self, addr: SocketAddr) {
        if self.is_host {
            if let Some(left_id) = self.peer_ids.remove(&addr) {
                self.player_rtt.remove(&left_id);
                self.obfuscator.remove(left_id);
                self.block_change_budget.remove(&left_id);
                self.item_drop_budget.remove(&left_id);
                self.spawn_request_budget.remove(&left_id);
                self.item_pickup_budget.remove(&left_id);
                self.disconnected_players.enqueue(left_id);
                self.broadcast_player_left(left_id);
                self.status = format!("Player {left_id} disconnected");
            }
        } else {
            self.connected = false;
            self.host_lost = true;
            self.status = "Disconnected".to_string();
        }
    }

    /// Диспетчер входящих пакетов (аналог тела `OnNetworkReceive`).
    fn on_receive(&mut self, addr: SocketAddr, data: &[u8]) -> Result<(), Box<dyn std::error::Error>> {
        let mut r = BinReader::new(data);
        let type_ = r.read_u8()?;

        // Сверка глобальных модов — до выдачи id: `ModList` это обычно
        // самый первый пакет клиента (открывает laminar-сессию вместо
        // прежнего "hello"), поэтому ленивое приветствие не срабатывает.
        if self.is_host && type_ == PacketType::ModList as u8 {
            return self.on_mod_list(addr, &mut r);
        }

        // Ленивое приветствие: laminar шлёт ConnectionRequest на handshake,
        // но подстрахуемся — первый пакет от неизвестного адреса тоже
        // считаем подключением (аналог OnPeerConnected).
        if self.is_host && !self.peer_ids.contains_key(&addr) {
            if let Some((_, reason)) = self.rejected_peers.get(&addr).cloned() {
                // Повторная доставка после отказа — отвечаем отказом снова.
                self.send_mod_reject(addr, &reason);
                return Ok(());
            }
            self.on_peer_connected(addr);
        }
        let assigned_id = self.peer_ids.get(&addr).copied();

        match type_ {
            x if x == PacketType::AssignId as u8 => {
                let id = r.read_i32()?;
                if !self.is_host {
                    self.local_player_id = id;
                    self.status = format!("Assigned id {id}");
                }
            }
            x if x == PacketType::ModReject as u8 => {
                // Хост отклонил подключение: набор глобальных модов не
                // совпал. Поднимаем `host_lost` — существующие обработчики
                // (ожидание мира и игровой цикл) уводят в меню со статусом.
                if !self.is_host {
                    let reason = r.read_string()?;
                    self.mod_reject = Some(reason.clone());
                    self.status = format!("Mods mismatch: {reason}");
                    self.connected = false;
                    self.host_lost = true;
                }
            }
            x if x == PacketType::PlayerLeft as u8 => {
                let left_id = r.read_i32()?;
                if !self.is_host {
                    self.disconnected_players.enqueue(left_id);
                }
            }
            x if x == PacketType::Chat as u8 => {
                let mut sender_id = r.read_i32()?;
                let mut text = r.read_string()?;
                if self.is_host {
                    // Rewrite sender to prevent impersonation.
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    sender_id = assigned;
                    // Cap chat length to prevent abuse.
                    if text.len() > 500 {
                        text.truncate(500);
                    }
                    let packet = ChatPacket {
                        player_id: sender_id,
                        text: text.clone(),
                    };
                    let payload = Self::encode_chat(&packet);
                    self.send_to_all(&payload, Delivery::ReliableOrdered, Some(addr));
                    self.incoming_chat.enqueue(packet);
                } else {
                    self.incoming_chat.enqueue(ChatPacket {
                        player_id: sender_id,
                        text,
                    });
                }
            }
            x if x == PacketType::BlockChange as u8 => {
                let player_id = r.read_i32()?;
                let bx = r.read_i32()?;
                let by = r.read_i32()?;
                let bz = r.read_i32()?;
                let block = r.read_i32()?;
                let variant = r.read_u16()?;
                let is_material = r.read_bool()?;
                let consume_slot = r.read_i8()?;
                let packet = BlockChangePacket {
                    player_id,
                    x: bx,
                    y: by,
                    z: bz,
                    block: block.try_into().unwrap_or(factoryzation_common::world::BlockId::Air),
                    variant,
                    is_material,
                    consume_slot,
                };
                if self.is_host {
                    // Server-authoritative: клиент присылает ПРЕДЛОЖЕНИЕ об
                    // изменении блока. Берём его id из peer'а (не позволяем
                    // подделать чужой) и кладём в очередь. Обработку и
                    // ретрансляцию делает Game.ApplyClientBlockChange.
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    // Антифлуд: лимит изменений блоков на игрока в секунду.
                    if !try_consume_budget(
                        &mut self.block_change_budget,
                        assigned,
                        MAX_BLOCK_CHANGES_PER_SECOND,
                    ) {
                        return Ok(());
                    }
                    self.incoming_blocks.enqueue(BlockChangePacket {
                        player_id: assigned,
                        ..packet
                    });
                    return Ok(());
                }
                self.incoming_blocks.enqueue(packet);
            }
            x if x == PacketType::JumpEvent as u8 => {
                let mut jump_id = r.read_i32()?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    if self.is_player_dead(assigned) {
                        return Ok(());
                    }
                    jump_id = assigned;
                    let mut w = BinWriter::new();
                    w.write_u8(PacketType::JumpEvent as u8);
                    w.write_i32(jump_id);
                    self.send_to_all(&w.into_vec(), Delivery::ReliableUnordered, Some(addr));
                }
                self.incoming_jumps.enqueue(jump_id);
            }
            x if x == PacketType::Command as u8 => {
                let body = r.read_remaining();
                let cmd = PlayerCommand::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    if self.is_player_dead(assigned) {
                        return Ok(());
                    }
                    let rewritten = PlayerCommand {
                        player_id: assigned,
                        ..cmd
                    };
                    let payload = encode_command(&rewritten);
                    self.broadcast_to_clients(&payload, addr);
                    self.incoming_commands.enqueue(rewritten);
                } else {
                    self.incoming_commands.enqueue(cmd);
                }
            }
            x if x == PacketType::Shot as u8 => {
                let body = r.read_remaining();
                let mut shot = ShotPacket::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    if assigned != shot.shooter_id || self.is_player_dead(assigned) {
                        return Ok(());
                    }
                    // Capture the shooter's RTT so the host can rewind victim
                    // positions to match what the shooter saw (lag compensation).
                    let rtt = self.player_rtt.get(&assigned).copied().unwrap_or(0);
                    shot.rtt = rtt as i32;
                    // Клиент присылает origin в своём обфусцированном пространстве —
                    // снимаем его персональный сдвиг, чтобы попасть в реальные координаты.
                    let offset = self.obfuscator.get(assigned);
                    shot.origin -= offset;
                    // Server resolves the hit authoritatively and rebroadcasts
                    // the resulting damage to every client (including the shooter).
                    self.incoming_shots.enqueue(shot);
                    // Трейсер для остальных клиентов — с их персональными сдвигами.
                    self.broadcast_shot(shot, assigned);
                    return Ok(());
                }
                self.incoming_shots.enqueue(shot);
            }
            x if x == PacketType::Damage as u8 => {
                let target_id = r.read_i32()?;
                let amount = r.read_f32()?;
                let attacker_id = r.read_i32()?;
                if self.is_host {
                    // Server-authoritative: damage is ONLY applied via
                    // ResolveShots (server raycast). Ignore all client-sent
                    // damage packets.
                    return Ok(());
                }
                self.incoming_damage.enqueue(DamagePacket {
                    target_id,
                    amount,
                    attacker_id,
                });
            }
            x if x == PacketType::Death as u8 => {
                let dead_id = r.read_i32()?;
                let killer_id = r.read_i32()?;
                if self.is_host {
                    // Server-authoritative: death is only determined by
                    // ResolveShots when health drops to 0.
                    return Ok(());
                }
                self.incoming_deaths.enqueue(DeathPacket {
                    player_id: dead_id,
                    attacker_id: killer_id,
                });
            }
            x if x == PacketType::Respawn as u8 => {
                if self.is_host {
                    // Server-authoritative: respawns are only triggered by
                    // TickRespawn on the host.
                    return Ok(());
                }
                let body = r.read_remaining();
                let respawn = RespawnPacket::deserialize(&mut BinReader::new(body))?;
                self.join_world_ready = true;
                self.incoming_respawns.enqueue(respawn);
            }
            x if x == PacketType::ServerState as u8 => {
                let body = r.read_remaining();
                let state = ServerStatePacket::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    // Host does not receive its own server state; ignore.
                    return Ok(());
                }
                if state.coord_offset_version > self.remote_coord_offset_version {
                    self.remote_coord_offset_version = state.coord_offset_version;
                }
                self.join_world_ready = true;
                self.incoming_server_states.enqueue(state);
            }
            x if x == PacketType::ItemDrop as u8 => {
                let body = r.read_remaining();
                let drop = ItemDropPacket::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    // Клиентская ЗАЯВКА на дроп: сервер проверит по
                    // авторитетному инвентарю отправителя, спишет предметы и
                    // сам разошлёт спавн с выданным id.
                    let Some(dropper) = assigned_id else {
                        return Ok(());
                    };
                    if !try_consume_budget(&mut self.item_drop_budget, dropper, MAX_ITEM_DROPS_PER_SECOND) {
                        return Ok(());
                    }
                    self.incoming_item_drop_requests.enqueue((dropper, drop));
                    return Ok(());
                }
                // Клиент: авторитетный спавн от хоста (с сетевым id).
                self.incoming_item_drops.enqueue(drop);
            }
            x if x == PacketType::Action as u8 => {
                let _action_player_id = r.read_i32()?;
                let action_type = r.read_u8()?;
                let selected_slot = r.read_i32()?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    if self.is_player_dead(assigned) {
                        return Ok(());
                    }
                    // Антифлуд: ломание — тяжёлая операция на сервере
                    // (raycast + падение дерева + дропы).
                    if !try_consume_budget(
                        &mut self.block_change_budget,
                        assigned,
                        MAX_BLOCK_CHANGES_PER_SECOND,
                    ) {
                        return Ok(());
                    }
                    self.incoming_actions.enqueue(PlayerActionPacket {
                        player_id: assigned,
                        action: action_type.try_into().unwrap_or_default(),
                        selected_slot,
                    });
                }
            }
            x if x == PacketType::PlayerAvatar as u8 => {
                let body = r.read_remaining();
                let mut packet = PlayerAvatarPacket::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    // Авторитетная атрибуция: имя игрока берём из peer'а.
                    packet.player_id = assigned;
                    packet.avatar = packet.avatar.chars().take(128).collect();
                    let payload = encode_packet_body(PacketType::PlayerAvatar, |w| {
                        packet.serialize(w);
                    });
                    self.send_to_all(&payload, Delivery::ReliableOrdered, Some(addr));
                    self.incoming_player_avatars.enqueue(packet);
                } else {
                    packet.avatar = packet.avatar.chars().take(128).collect();
                    self.incoming_player_avatars.enqueue(packet);
                }
            }
            x if x == PacketType::SpawnRequest as u8 => {
                let _request_id = r.read_i32()?;
                if self.is_host {
                    let Some(assigned) = assigned_id else {
                        return Ok(());
                    };
                    // Спам спавн-запросами заставляет сервер ресетить поток
                    // чанков и рассылку состояния — лимитируем.
                    if !try_consume_budget(
                        &mut self.spawn_request_budget,
                        assigned,
                        MAX_SPAWN_REQUESTS_PER_SECOND,
                    ) {
                        return Ok(());
                    }
                    self.incoming_spawn_requests
                        .enqueue(SpawnRequestPacket { player_id: assigned });
                }
            }
            x if x == PacketType::ServerConfig as u8 => {
                if self.is_host {
                    // конфиг отправляет только хост, самому он не нужен
                    return Ok(());
                }
                let body = r.read_remaining();
                let cfg = ServerConfigPacket::deserialize(&mut BinReader::new(body))?;
                self.incoming_server_configs.enqueue(cfg);
            }
            x if x == PacketType::GameModeRequest as u8 => {
                // Клиент → хост. Id берём из peer'а: клиент не может попросить
                // смену режима для кого-то другого.
                let _claimed_id = r.read_i32()?;
                let requested_mode = r.read_u8()?;
                let requested: GameMode = match requested_mode.try_into() {
                    Ok(m) if matches!(m, GameMode::Survival | GameMode::Creative | GameMode::Spectator) => m,
                    _ => return Ok(()),
                };
                if !self.is_host {
                    return Ok(());
                }
                let Some(requester) = assigned_id else {
                    return Ok(());
                };
                self.incoming_game_mode_requests
                    .enqueue(GameModeRequestPacket {
                        player_id: requester,
                        mode: requested,
                    });
            }
            x if x == PacketType::GameModeSet as u8 => {
                // Хост → клиент. Хост сам знает свои режимы — игнорируем.
                if self.is_host {
                    return Ok(());
                }
                let mode_player_id = r.read_i32()?;
                let set_mode = r.read_u8()?;
                let set: GameMode = match set_mode.try_into() {
                    Ok(m) if matches!(m, GameMode::Survival | GameMode::Creative | GameMode::Spectator) => m,
                    _ => return Ok(()),
                };
                self.incoming_game_mode_sets
                    .enqueue(GameModeSetPacket {
                        player_id: mode_player_id,
                        mode: set,
                    });
            }
            x if x == PacketType::InventoryAction as u8 => {
                // Клиент → хост: операция над инвентарём. Id берём из peer'а:
                // клиент не может менять чужой инвентарь.
                if !self.is_host {
                    return Ok(());
                }
                let Some(actor) = assigned_id else {
                    return Ok(());
                };
                if self.is_player_dead(actor) {
                    return Ok(());
                }
                let body = r.read_remaining();
                let action = InventoryActionPacket::deserialize(&mut BinReader::new(body))?;
                self.incoming_inventory_actions.enqueue((actor, action));
            }
            x if x == PacketType::InventorySnapshot as u8 => {
                if self.is_host {
                    // снапшоты пишет только хост
                    return Ok(());
                }
                let snap_player_id = r.read_i32()?;
                let body = r.read_remaining().to_vec();
                match InventorySnapshotPacket::deserialize(&mut BinReader::new(&body)) {
                    Ok(snapshot) => {
                        self.incoming_inventory_snapshots
                            .enqueue((snap_player_id, snapshot));
                    }
                    Err(ex) => {
                        eprintln!("[Multiplayer] Bad inventory snapshot: {ex}");
                    }
                }
            }
            x if x == PacketType::ItemPickup as u8 => {
                if !self.is_host {
                    return Ok(());
                }
                let Some(claimer) = assigned_id else {
                    return Ok(());
                };
                let net_id = r.read_i32()?;
                if net_id <= 0 {
                    return Ok(());
                }
                if !try_consume_budget(&mut self.item_pickup_budget, claimer, MAX_ITEM_PICKUPS_PER_SECOND) {
                    return Ok(());
                }
                self.incoming_item_pickups.enqueue((claimer, net_id));
            }
            x if x == PacketType::ItemRemove as u8 => {
                if self.is_host {
                    return Ok(());
                }
                self.incoming_item_removes.enqueue(r.read_i32()?);
            }
            x if x == PacketType::PortalTeleport as u8 => {
                let body = r.read_remaining();
                let teleport = PortalTeleportPacket::deserialize(&mut BinReader::new(body))?;
                if self.is_host {
                    let Some(pid) = assigned_id.filter(|p| *p == teleport.player_id) else {
                        return Ok(());
                    };
                    if self.is_player_dead(pid) {
                        return Ok(());
                    }
                }
                self.incoming_portal_teleports.enqueue(teleport);
            }
            x if x == PacketType::ChunkData as u8 => {
                if self.is_host {
                    // хост сам гоняет мир, по сети чанки не получает
                    return Ok(());
                }
                let body = r.read_remaining();
                let chunk = ChunkDataPacket::deserialize(&mut BinReader::new(body))?;
                // Версия offset'а жёстко из пакета: даже если до этого не пришёл
                // ни один ServerState, первый же чанк сообщит о ротации.
                if chunk.coord_offset_version > self.remote_coord_offset_version {
                    self.remote_coord_offset_version = chunk.coord_offset_version;
                }
                self.join_world_ready = true;
                self.incoming_chunks.enqueue(chunk);
            }
            _ => {}
        }
        Ok(())
    }

    /// Аналог `Dispose()`.
    pub fn dispose(&mut self) {
        let _ = self.socket.take();
    }
}

// ---------- сериализация на проводе ----------

/// Замена `NetDataWriter` (LiteNetLib): little-endian байты + строка как
/// `int length + UTF8` (как `NetDataWriter.Put(string)`).
fn encode_packet_body(type_: PacketType, body: impl FnOnce(&mut BinWriter)) -> Vec<u8> {
    let mut w = BinWriter::new();
    w.write_u8(type_ as u8);
    body(&mut w);
    w.into_vec()
}

fn encode_command(command: &PlayerCommand) -> Vec<u8> {
    encode_packet_body(PacketType::Command, |w| {
        command.serialize(w);
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn addr(port: u16) -> SocketAddr {
        format!("127.0.0.1:{port}").parse().expect("addr")
    }

    /// Хост с заданным списком глобальных модов.
    fn host_with_mods(list: &[(&str, &str)]) -> MultiplayerPeer {
        let mut peer = MultiplayerPeer::new(true);
        peer.set_mod_list(
            list.iter()
                .map(|(id, ver)| (id.to_string(), ver.to_string()))
                .collect(),
        );
        peer
    }

    fn client_mods(list: &[(&str, &str)]) -> Vec<(String, String)> {
        list.iter()
            .map(|(id, ver)| (id.to_string(), ver.to_string()))
            .collect()
    }

    #[test]
    fn matching_mod_list_assigns_id() {
        let mut host = host_with_mods(&[("core", "1.0")]);
        let client_addr = addr(11111);
        let payload = MultiplayerPeer::encode_mod_list(&client_mods(&[("core", "1.0")]));
        host.on_receive(client_addr, &payload).expect("receive");
        // Совпавшие глобальные моды — пир получает сетевой id.
        assert_eq!(host.peer_ids.get(&client_addr), Some(&1));
        assert!(host.rejected_peers.is_empty());
    }

    #[test]
    fn mismatching_mod_list_is_rejected_before_id() {
        let mut host = host_with_mods(&[("core", "1.0")]);
        let client_addr = addr(11112);
        // Другая версия + лишний мод: обе причины ведут к отказу.
        let payload = MultiplayerPeer::encode_mod_list(&client_mods(&[
            ("core", "2.0"),
            ("extra", "1.0"),
        ]));
        host.on_receive(client_addr, &payload).expect("receive");
        assert!(
            !host.peer_ids.contains_key(&client_addr),
            "id не должен выдаваться до (и без) сверки"
        );
        assert!(host.rejected_peers.contains_key(&client_addr));

        // Повторный пакет от отклонённого адреса не пускается в сеанс:
        // ни повторный ModList, ни ленивое приветствие не выдают id.
        let empty = MultiplayerPeer::encode_mod_list(&[]);
        host.on_receive(client_addr, &empty).expect("receive");
        assert!(!host.peer_ids.contains_key(&client_addr));

        let chat = encode_packet_body(PacketType::Chat, |w| {
            w.write_i32(0);
            w.write_string("hi");
        });
        host.on_receive(client_addr, &chat).expect("receive");
        assert!(
            !host.peer_ids.contains_key(&client_addr),
            "отклонённый адрес не должен получить id по ленивому приветствию"
        );
    }

    #[test]
    fn client_stores_mod_reject_and_flags_host_lost() {
        let mut client = MultiplayerPeer::new(false);
        let host_addr = addr(22222);
        client.host_addr = Some(host_addr);
        let reason = "global mod 'core' version mismatch: host 1.0, client 2.0";
        let payload = encode_packet_body(PacketType::ModReject, |w| {
            w.write_string(reason);
        });
        client.on_receive(host_addr, &payload).expect("receive");
        assert_eq!(client.mod_reject(), Some(reason));
        // Существующие обработчики смотрят на host_lost → уводят в меню.
        assert!(client.host_lost());
        assert!(
            client.status().contains("Mods mismatch"),
            "{}",
            client.status()
        );
    }

    #[test]
    fn empty_mod_lists_match() {
        // Без глобальных модов у обоих сторон рукопожатие проходит.
        let mut host = host_with_mods(&[]);
        let client_addr = addr(11113);
        let payload = MultiplayerPeer::encode_mod_list(&[]);
        host.on_receive(client_addr, &payload).expect("receive");
        assert_eq!(host.peer_ids.get(&client_addr), Some(&1));
    }
}
