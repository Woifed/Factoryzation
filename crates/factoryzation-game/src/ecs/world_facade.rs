use std::cell::{Cell, RefCell};
use std::collections::{HashMap, HashSet};
use std::rc::Rc;
use std::sync::Arc;

use glam::{Vec2, Vec3};

use factoryzation_engine::modding::{
    EventBus, ModContext, ModId, SharedScheduler, SystemContext, SystemScheduler,
};

use factoryzation_common::ecs::components::{
    CArmor, CCamera, CCameraMatrices, CDroppedItemRender, CEyePosition,
    CHealth, CInventory, CItem, CItemTag, CMoveInput, CNetItemId, CPhysics, CPlayerScale,
    CPlayerTag, CPosition, CGravity, CParkour, CVelocity, CRemotePlayer, MovementState,
    PlayerMovementState,
};
use factoryzation_common::items::{Inventory, ItemId};
use factoryzation_common::math::MathHelper;
use factoryzation_common::world::{AABB, BlockId};

use crate::ecs::{
    camera_sync_system,
    collision_system,
    core_systems::{register_core_systems, SimParams},
    item_system,
};
use crate::world::VoxelWorld;

/// РўРёРї СЂРµРЅРґРµСЂР° РІС‹РїР°РІС€РµРіРѕ РїСЂРµРґРјРµС‚Р° (РґР»СЏ РєР°РґСЂР°).
/// Р¤Р°СЃР°Рґ РїРѕРІРµСЂС… Arch-РјРёСЂР°: РёРіСЂРѕРєРё, РёС… СЃРµС‚РµРІС‹Рµ id, Р±СѓС„РµСЂ РїСЂС‹Р¶РєРѕРІ РїРѕ С‚РёРєР°Рј Рё
/// РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Р№ РєРѕРЅРІРµР№РµСЂ СЃРёСЃС‚РµРј. РђРЅР°Р»РѕРі `WorldFacade` РёР· C#; РІСЃРµ РјРµС‚РѕРґС‹
/// `&self` (Interior Mutability), РєР°Рє Рё РІ C#-РєР»Р°СЃСЃРµ-СЃСЃС‹Р»РєРµ.
#[derive(Clone)]
pub struct WorldFacade {
    world: Rc<RefCell<archetypes::World>>,
    local_player_id: Rc<Cell<i32>>,
    players: Rc<RefCell<HashMap<i32, archetypes::Entity>>>,
    /// Р”РµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Р№ insertion-ordered СЃРїРёСЃРѕРє id: СЃРёРјСѓР»СЏС†РёСЏ РІСЃРµРіРґР°
    /// РёС‚РµСЂРёСЂСѓРµС‚ СЃСѓС‰РЅРѕСЃС‚Рё РІ РѕРґРЅРѕРј РїРѕСЂСЏРґРєРµ РЅР° РІСЃРµС… РјР°С€РёРЅР°С….
    ordered_player_ids: Rc<RefCell<Vec<i32>>>,
    /// РџСЂС‹Р¶РєРё, Р±СѓС„РµСЂРёР·РѕРІР°РЅРЅС‹Рµ РїРѕ С‚РёРєР°Рј СЃРёРјСѓР»СЏС†РёРё: РєР»СЋС‡ вЂ” РёРЅРґРµРєСЃ С‚РёРєР°,
    /// Р·РЅР°С‡РµРЅРёРµ вЂ” id РёРіСЂРѕРєРѕРІ, Р·Р°РїСЂРѕСЃРёРІС€РёС… РїСЂС‹Р¶РѕРє РёРјРµРЅРЅРѕ РІ СЌС‚РѕРј С‚РёРєРµ.
    /// Р Р°Р·РІСЏР·С‹РІР°РµС‚ СЃРµС‚РµРІРѕР№/РІРІРѕРґРЅРѕР№ С‚Р°Р№РјРёРЅРі СЃ С„РёРєСЃРёСЂРѕРІР°РЅРЅС‹Рј С€Р°РіРѕРј, С‡С‚РѕР±С‹ РІСЃРµ
    /// РїРёСЂС‹ СЂР°Р·СЂРµС€Р°Р»Рё РїСЂС‹Р¶РѕРє РІ РѕРґРЅРѕРј Рё С‚РѕРј Р¶Рµ С‚РёРєРµ.
    jump_buffer: Rc<RefCell<HashMap<i64, HashSet<i32>>>>,
    current_tick: Rc<RefCell<i64>>,
    /// Общий планировщик ECS-систем движка: ядро игры и моды регистрируют
    /// сюда свои системы, `update_systems` прогоняет их каждый фикс-тик.
    scheduler: SharedScheduler,
    /// Общая шина событий модов (для систем, публикующих/читающих события).
    events: Rc<RefCell<EventBus>>,
}

impl Default for WorldFacade {
    fn default() -> Self {
        Self::new()
    }
}

impl WorldFacade {
    /// Одиночный режим: фасад создаёт собственный планировщик и шину
    /// событий и регистрирует в них ядроигровые системы.
    pub fn new() -> Self {
        let scheduler = Rc::new(RefCell::new(SystemScheduler::new()));
        let events = Rc::new(RefCell::new(EventBus::new()));
        Self::with_services(scheduler, events)
    }

    /// Совместный режим: фасад использует общие сервисы реестра модов
    /// ([`factoryzation_engine::ModRegistry`]) — ядро игры в них уже
    /// зарегистрировано модом `factoryzation`, внешние моды добавляют
    /// свои системы в тот же пайплайн.
    pub fn with_services(scheduler: SharedScheduler, events: Rc<RefCell<EventBus>>) -> Self {
        // Идемпотентная регистрация ядра: защищает одиночный режим и
        // случай, когда фасад создан раньше мода.
        let ctx = ModContext::new(
            ModId::new(crate::game_mod::GameMod::ID),
            None,
            Rc::clone(&scheduler),
            Rc::clone(&events),
        );
        register_core_systems(&ctx);

        Self {
            world: Rc::new(RefCell::new(archetypes::World::new())),
            local_player_id: Rc::new(Cell::new(0)),
            players: Rc::new(RefCell::new(HashMap::new())),
            ordered_player_ids: Rc::new(RefCell::new(Vec::new())),
            jump_buffer: Rc::new(RefCell::new(HashMap::new())),
            current_tick: Rc::new(RefCell::new(0)),
            scheduler,
            events,
        }
    }

    /// Общий планировщик ECS-систем (его же получает реестр модов).
    pub fn scheduler(&self) -> SharedScheduler {
        Rc::clone(&self.scheduler)
    }

    /// Общая шина событий модов.
    pub fn event_bus(&self) -> Rc<RefCell<EventBus>> {
        Rc::clone(&self.events)
    }

    pub fn current_tick(&self) -> i64 {
        *self.current_tick.borrow()
    }

    pub fn set_current_tick(&self, tick: i64) {
        *self.current_tick.borrow_mut() = tick;
    }

    pub fn set_local_player(&self, player_id: i32) {
        self.local_player_id.set(player_id);
    }

    fn local_entity(&self) -> Option<archetypes::Entity> {
        self.players.borrow().get(&self.local_player_id.get()).copied()
    }

    fn entity(&self, player_id: i32) -> Option<archetypes::Entity> {
        self.players.borrow().get(&player_id).copied()
    }

    fn alive(&self, entity: archetypes::Entity) -> bool {
        self.world.borrow().contains(entity)
    }

    pub fn create_player(
        &self,
        spawn_position: Vec3,
        player_id: i32,
        mode: factoryzation_common::GameMode,
    ) -> archetypes::Entity {
        let inventory = Inventory::new(mode);
        let entity = {
            let mut world = self.world.borrow_mut();
            world.spawn((
                CPlayerTag,
                CCamera::default(),
                CPosition {
                    value: spawn_position,
                },
                CVelocity {
                    value: Vec3::ZERO,
                },
                CCameraMatrices {
                    current_fov: camera_sync_system::base_fov(),
                    ..Default::default()
                },
                CEyePosition {
                    value: spawn_position + Vec3::Y * camera_sync_system::EYE_HEIGHT,
                },
                CPhysics::default(),
                CMoveInput::default(),
                CParkour::default(),
                CArmor::default(),
                CPlayerScale::default(),
                CGravity::default(),
                CHealth::default(),
                CInventory {
                    value: inventory,
                },
            ))
        };
        self.players.borrow_mut().insert(player_id, entity);
        let mut ids = self.ordered_player_ids.borrow_mut();
        if !ids.contains(&player_id) {
            ids.push(player_id);
        }
        entity
    }

    pub fn create_player_with_mode(
        &self,
        spawn_position: Vec3,
        player_id: i32,
        mode: factoryzation_common::GameMode,
    ) -> archetypes::Entity {
        self.create_player(spawn_position, player_id, mode)
    }

    pub fn arch_world(&self) -> std::cell::RefMut<'_, archetypes::World> {
        self.world.borrow_mut()
    }

    pub fn is_entity_alive(&self, entity: archetypes::Entity) -> bool {
        self.alive(entity)
    }

    pub fn is_player_dead_id(&self, player_id: i32) -> bool {
        self.is_player_dead_by_id(player_id)
    }

    pub fn is_entity_alive_player(&self, player_id: i32) -> bool {
        self.player_exists(player_id)
    }

    pub fn get_entity_component<T: Clone + Send + Sync + 'static>(
        &self,
        entity: archetypes::Entity,
    ) -> T {
        self.world
            .borrow()
            .get::<&T>(entity)
            .ok()
            .map(|c| (*c).clone())
            .expect("component not found")
    }

    /// Возвращает компонент локального игрока (или `T::default()`, если игрока нет).
    pub fn get_local_component<T: Clone + Send + Sync + Default + 'static>(&self) -> T {
        self.local_entity()
            .filter(|&e| self.alive(e))
            .and_then(|e| {
                self.world
                    .borrow()
                    .get::<&T>(e)
                    .ok()
                    .map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    /// Возвращает компонент игрока по id (или `T::default()`, если игрока нет).
    pub fn get_player_component<T: Clone + Send + Sync + Default + 'static>(
        &self,
        player_id: i32,
    ) -> T {
        self.get_player_entity_by_id(player_id)
            .and_then(|e| {
                self.world
                    .borrow()
                    .get::<&T>(e)
                    .ok()
                    .map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn destroy_entity(&self, entity: archetypes::Entity) {
        if self.alive(entity) {
            let _ = self.world.borrow_mut().despawn(entity);
        }
    }

    pub fn add_net_item_id(&self, entity: archetypes::Entity, net_id: i32) {
        if !self.alive(entity) {
            return;
        }
        self.world
            .borrow_mut()
            .insert_one(entity, CNetItemId { value: net_id });
    }

    pub fn player_ids(&self) -> Vec<i32> {
        self.players()
    }

    pub fn is_player_grounded(&self, player_id: i32) -> bool {
        self.entity(player_id)
            .filter(|&e| self.alive(e))
            .and_then(|e| {
                self.world
                    .borrow()
                    .get::<&CPhysics>(e)
                    .ok()
                    .map(|c| c.is_grounded)
            })
            .unwrap_or(false)
    }

    pub fn get_player_respawn_timer(&self, player_id: i32) -> f32 {
        self.entity(player_id)
            .filter(|&e| self.alive(e))
            .and_then(|e| {
                self.world
                    .borrow()
                    .get::<&CHealth>(e)
                    .ok()
                    .map(|h| h.respawn_timer)
            })
            .unwrap_or(0.0)
    }

    pub fn set_player_respawn_timer(&self, player_id: i32, timer: f32) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        if let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) {
            h.respawn_timer = timer;
            world.insert_one(e, h);
        }
    }

    pub fn set_player_scale(&self, scale: f32) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world
            .borrow_mut()
            .insert_one(e, CPlayerScale { value: scale });
    }

    pub fn set_player_gravity(
        &self,
        direction: factoryzation_common::ecs::components::GravityDirection,
        gravity_vec: Vec3,
    ) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(
            e,
            CGravity {
                dir: gravity_vec,
                current: direction,
            },
        );
    }

    pub fn buffer_jump(&self, player_id: i32) {
        let current = *self.current_tick.borrow();
        self.jump_buffer
            .borrow_mut()
            .entry(current)
            .or_default()
            .insert(player_id);
    }

    fn apply_buffered_jumps_for_current_tick(&self) {
        let current = *self.current_tick.borrow();
        let Some(set) = self.jump_buffer.borrow_mut().remove(&current) else {
            return;
        };
        for id in set {
            let Some(e) = self.entity(id) else {
                continue;
            };
            if !self.alive(e) {
                continue;
            }
            let mut world = self.world.borrow_mut();
            if let Some(mut input) = world.get::<&CMoveInput>(e).ok().map(|c| (*c).clone()) {
                input.jump_pressed = true;
                world.insert_one(e, input);
            }
        }
    }

    pub fn get_player_entity(&self) -> Option<archetypes::Entity> {
        self.local_entity().filter(|&e| self.alive(e))
    }

    pub fn get_player_inventory(&self) -> Option<Inventory> {
        let e = self.local_entity()?;
        if !self.alive(e) {
            return None;
        }
        self.world.borrow().get::<&CInventory>(e).ok().map(|c| c.value.clone())
    }

    /// РђРІС‚РѕСЂРёС‚РµС‚РЅР°СЏ РєРѕРїРёСЏ РёРЅРІРµРЅС‚Р°СЂСЏ РёРіСЂРѕРєР° (РЅР° С…РѕСЃС‚Рµ вЂ” РёСЃС‚РёРЅР°).
    pub fn get_player_inventory_by_id(&self, player_id: i32) -> Option<Inventory> {
        let e = self.entity(player_id)?;
        if !self.alive(e) {
            return None;
        }
        self.world.borrow().get::<&CInventory>(e).ok().map(|c| c.value.clone())
    }

    pub fn set_player_inventory_by_id(&self, player_id: i32, inventory: Inventory) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world
            .borrow_mut()
            .insert_one(e, CInventory { value: inventory });
    }

    pub fn set_player_inventory(&self, inventory: Inventory) {
        self.set_player_inventory_by_id(self.local_player_id.get(), inventory);
    }

    pub fn get_player_scale_by_id(&self, player_id: i32) -> CPlayerScale {
        self.entity(player_id)
            .filter(|&e| self.alive(e))
            .and_then(|e| {
                self.world
                    .borrow()
                    .get::<&CPlayerScale>(e)
                    .ok()
                    .map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    /// РЈРґР°Р»СЏРµС‚ РёРіСЂРѕРєР° РёР· РјРёСЂР° ECS (СЃР°Рј РјР°РїРїРёРЅРі id в†’ entity С‡РёСЃС‚РёС‚
    /// [`remove_player_mut`](Self::remove_player_mut)).
    pub fn remove_player(&self, player_id: i32) -> bool {
        let Some(e) = self.entity(player_id) else {
            return false;
        };
        if self.alive(e) {
            self.world.borrow_mut().despawn(e).ok();
        }
        true
    }

    pub fn get_player_entity_by_id(&self, player_id: i32) -> Option<archetypes::Entity> {
        self.entity(player_id).filter(|&e| self.alive(e))
    }

    pub fn players(&self) -> Vec<i32> {
        self.ordered_player_ids.borrow().clone()
    }

    pub fn player_entities(&self) -> Vec<(i32, archetypes::Entity)> {
        self.players
            .borrow()
            .iter()
            .map(|(&id, &e)| (id, e))
            .collect()
    }

    pub fn create_item_block(
        &self,
        position: Vec3,
        block: BlockId,
        count: i32,
        initial_velocity: Vec3,
    ) -> archetypes::Entity {
        self.create_item_inner(position, block, ItemId::None, count, initial_velocity)
    }

    pub fn create_item_item(
        &self,
        position: Vec3,
        item: ItemId,
        count: i32,
        initial_velocity: Vec3,
    ) -> archetypes::Entity {
        self.create_item_inner(position, BlockId::Air, item, count, initial_velocity)
    }

    fn create_item_inner(
        &self,
        position: Vec3,
        block: BlockId,
        item: ItemId,
        count: i32,
        initial_velocity: Vec3,
    ) -> archetypes::Entity {
        let mut world = self.world.borrow_mut();
        world.spawn((
            CItemTag,
            CItem {
                block,
                item,
                count,
                age: 0.0,
            },
            CPosition {
                value: position,
            },
            CVelocity {
                value: initial_velocity,
            },
            CPhysics::default(),
        ))
    }

    #[allow(clippy::too_many_arguments)]
    pub fn update_items(
        &self,
        dt: f32,
        voxel_world: &VoxelWorld,
        player_pos: Vec3,
        inventory: &mut Inventory,
        picked_net_ids: Option<&mut Vec<i32>>,
        require_net_id: bool,
    ) {
        let mut world = self.world.borrow_mut();
        item_system::update(
            &mut world,
            dt,
            voxel_world,
            player_pos,
            inventory,
            picked_net_ids,
            require_net_id,
        );
    }

    pub fn get_dropped_items(&self, _time: f32) -> Vec<CDroppedItemRender> {
        let mut out = Vec::new();
        let world = self.world.borrow();
        let mut query = world.query::<(&CItem, &CPosition)>();
        for (_entity, (item, pos)) in query.iter() {
            let mut visible = true;
            if item.age >= item_system::BLINK_START {
                let local = item.age - item_system::BLINK_START;
                let range = item_system::ITEM_LIFETIME - item_system::BLINK_START;
                let accel = 3.0;
                let phase = local + (accel / (2.0 * range)) * local * local;
                visible = phase.rem_euclid(1.0) < 0.5;
            }
            out.push(CDroppedItemRender {
                block: item.block,
                item: item.item,
                position: pos.value,
                age: item.age,
                count: item.count,
                visible,
            });
        }
        out
    }

    pub fn get_player_position(&self) -> Vec3 {
        let Some(e) = self.local_entity() else {
            return Vec3::ZERO;
        };
        if !self.alive(e) {
            return Vec3::ZERO;
        }
        self.world
            .borrow()
            .get::<&CPosition>(e).ok()
            .map(|c| c.value)
            .unwrap_or(Vec3::ZERO)
    }

    pub fn get_player_position_by_id(&self, player_id: i32) -> Vec3 {
        let Some(e) = self.entity(player_id) else {
            return Vec3::ZERO;
        };
        if !self.alive(e) {
            return Vec3::ZERO;
        }
        self.world
            .borrow()
            .get::<&CPosition>(e).ok()
            .map(|c| c.value)
            .unwrap_or(Vec3::ZERO)
    }

    pub fn get_player_velocity(&self, player_id: i32) -> Vec3 {
        let Some(e) = self.entity(player_id) else {
            return Vec3::ZERO;
        };
        if !self.alive(e) {
            return Vec3::ZERO;
        }
        self.world
            .borrow()
            .get::<&CVelocity>(e).ok()
            .map(|c| c.value)
            .unwrap_or(Vec3::ZERO)
    }

    pub fn set_player_input(&self, input: CMoveInput) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(e, input);
    }

    pub fn set_player_input_by_id(&self, player_id: i32, input: CMoveInput) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(e, input);
    }

    pub fn tag_remote_player(&self, player_id: i32) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(e, CRemotePlayer);
    }

    pub fn set_player_position(&self, player_id: i32, position: Vec3) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(e, CPosition { value: position });
    }

    pub fn set_player_velocity(&self, player_id: i32, velocity: Vec3) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        self.world.borrow_mut().insert_one(e, CVelocity { value: velocity });
    }

    pub fn get_player_matrices(&self) -> CCameraMatrices {
        let Some(e) = self.local_entity() else {
            return CCameraMatrices::default();
        };
        if !self.alive(e) {
            return CCameraMatrices::default();
        }
        self.world
            .borrow()
            .get::<&CCameraMatrices>(e).ok()
            .map(|c| (*c).clone())
            .unwrap_or_default()
    }

    pub fn get_player_eye_position(&self) -> CEyePosition {
        self.local_entity()
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CEyePosition>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn get_player_eye_position_by_id(&self, player_id: i32) -> CEyePosition {
        self.entity(player_id)
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CEyePosition>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn get_player_input(&self) -> CMoveInput {
        self.local_entity()
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CMoveInput>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn get_player_input_by_id(&self, player_id: i32) -> CMoveInput {
        self.entity(player_id)
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CMoveInput>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn get_player_gravity(&self) -> CGravity {
        self.local_entity()
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CGravity>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn get_player_gravity_by_id(&self, player_id: i32) -> CGravity {
        self.entity(player_id)
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CGravity>(e).ok().map(|c| (*c).clone())
            })
            .unwrap_or_default()
    }

    pub fn is_player_flying(&self) -> bool {
        self.local_entity()
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CParkour>(e).ok().map(|c| (*c).clone())
            })
            .map(|p| p.state == PlayerMovementState::Flying)
            .unwrap_or(false)
    }

    pub fn set_player_flying(&self, flying: bool) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut parkour) = world.get::<&CParkour>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        if flying {
            MovementState::try_enter(&mut parkour, PlayerMovementState::Flying);
        } else {
            MovementState::exit(&mut parkour);
        }
        world.insert_one(e, parkour);
    }

    /// РЎРµС‚РµРІР°СЏ (РёРґРµРјРїРѕС‚РµРЅС‚РЅР°СЏ) СЃРёРЅС…СЂРѕРЅРёР·Р°С†РёСЏ РїРѕР»С‘С‚Р° РїРѕ id. Р’С‹Р·С‹РІР°РµС‚СЃСЏ СЃРµСЂРІРµСЂРѕРј
    /// РЅР° РєР°Р¶РґС‹Р№ Command РёРіСЂРѕРєР°: РІС…РѕРґ РІ Flying С‚РѕР»СЊРєРѕ РёР· Normal, РІС‹С…РѕРґ вЂ”
    /// С‚РѕР»СЊРєРѕ РёР· Flying, С‡С‚РѕР±С‹ РЅРµ Р»РѕРјР°С‚СЊ WallRunning Рё РЅРµ РґС‘СЂРіР°С‚СЊ СЃРѕСЃС‚РѕСЏРЅРёРµ.
    pub fn set_player_flying_by_id(&self, player_id: i32, flying: bool) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut parkour) = world.get::<&CParkour>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        if flying {
            if parkour.state != PlayerMovementState::Normal {
                return;
            }
            MovementState::try_enter(&mut parkour, PlayerMovementState::Flying);
        } else {
            if parkour.state != PlayerMovementState::Flying {
                return;
            }
            MovementState::exit(&mut parkour);
        }
        world.insert_one(e, parkour);
    }

    pub fn is_player_flying_by_id(&self, player_id: i32) -> bool {
        self.entity(player_id)
            .and_then(|e| {
                if !self.alive(e) {
                    return None;
                }
                self.world.borrow().get::<&CParkour>(e).ok().map(|c| (*c).clone())
            })
            .map(|p| p.state == PlayerMovementState::Flying)
            .unwrap_or(false)
    }

    /// Per-entity noclip (РЅР°Р±Р»СЋРґР°С‚РµР»СЊ): РєРѕР»Р»РёР·РёРё РѕС‚РєР»СЋС‡Р°СЋС‚СЃСЏ С‚РѕР»СЊРєРѕ РґР»СЏ
    /// СѓРєР°Р·Р°РЅРЅРѕРіРѕ РёРіСЂРѕРєР°, РѕСЃС‚Р°Р»СЊРЅС‹Рµ СЃРёРјСѓР»РёСЂСѓСЋС‚СЃСЏ РЅРѕСЂРјР°Р»СЊРЅРѕ.
    pub fn set_player_no_clip(&self, player_id: i32, no_clip: bool) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut phys) = world.get::<&CPhysics>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        if phys.no_clip == no_clip {
            return;
        }
        phys.no_clip = no_clip;
        world.insert_one(e, phys);
    }

    pub fn get_player_health(&self) -> f32 {
        self.local_entity()
            .filter(|&e| self.alive(e))
            .and_then(|e| self.world.borrow().get::<&CHealth>(e).ok().map(|c| (*c).clone()))
            .map(|h| h.current)
            .unwrap_or(0.0)
    }

    pub fn is_player_dead(&self) -> bool {
        self.local_entity()
            .filter(|&e| self.alive(e))
            .and_then(|e| self.world.borrow().get::<&CHealth>(e).ok().map(|c| (*c).clone()))
            .map(|h| h.dead)
            .unwrap_or(false)
    }

    pub fn set_player_health(&self, health: f32) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        h.current = MathHelper::clamp(health, 0.0, h.max);
        h.dead = h.current <= 0.0;
        world.insert_one(e, h);
    }

    pub fn apply_player_damage(&self, amount: f32) {
        let Some(e) = self.local_entity() else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        if h.dead {
            return;
        }
        h.current = MathHelper::clamp(h.current - amount, 0.0, h.max);
        if h.current <= 0.0 {
            h.dead = true;
            h.respawn_timer = 3.0;
        }
        world.insert_one(e, h);
    }

    pub fn apply_player_damage_by_id(&self, player_id: i32, amount: f32) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        if h.dead {
            return;
        }
        h.current = MathHelper::clamp(h.current - amount, 0.0, h.max);
        if h.current <= 0.0 {
            h.dead = true;
            h.respawn_timer = 3.0;
        }
        world.insert_one(e, h);
    }

    pub fn respawn_player(&self, player_id: i32, spawn: Vec3) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        world.insert_one(e, CPosition { value: spawn });
        world.insert_one(
            e,
            CVelocity {
                value: Vec3::ZERO,
            },
        );
        world.insert_one(
            e,
            CEyePosition {
                value: spawn + Vec3::Y * camera_sync_system::EYE_HEIGHT,
            },
        );
        world.insert_one(e, CPhysics::default());
        world.insert_one(e, CMoveInput::default());
        world.insert_one(e, CParkour::default());
        world.insert_one(e, CPlayerScale::default());
        world.insert_one(
            e,
            CCameraMatrices {
                current_fov: camera_sync_system::base_fov(),
                ..Default::default()
            },
        );
        if let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) {
            h.current = h.max;
            h.dead = false;
            h.respawn_timer = 0.0;
            world.insert_one(e, h);
        }
    }

    pub fn get_player_health_by_id(&self, player_id: i32) -> f32 {
        self.entity(player_id)
            .filter(|&e| self.alive(e))
            .and_then(|e| self.world.borrow().get::<&CHealth>(e).ok().map(|c| (*c).clone()))
            .map(|h| h.current)
            .unwrap_or(0.0)
    }

    /// true, РµСЃР»Рё РёРіСЂРѕРєР° РЅРµС‚ РёР»Рё РѕРЅ РјС‘СЂС‚РІ (C# `IsPlayerDead(id)`).
    pub fn is_player_dead_by_id(&self, player_id: i32) -> bool {
        match self.entity(player_id) {
            Some(e) if self.alive(e) => self
                .world
                .borrow()
                .get::<&CHealth>(e).ok()
                .map(|h| h.dead)
                .unwrap_or(true),
            _ => true,
        }
    }

    pub fn player_exists(&self, player_id: i32) -> bool {
        self.entity(player_id).is_some_and(|e| self.alive(e))
    }

    pub fn set_player_health_by_id(&self, player_id: i32, health: f32) {
        let Some(e) = self.entity(player_id) else {
            return;
        };
        if !self.alive(e) {
            return;
        }
        let mut world = self.world.borrow_mut();
        let Some(mut h) = world.get::<&CHealth>(e).ok().map(|c| (*c).clone()) else {
            return;
        };
        h.current = MathHelper::clamp(health, 0.0, h.max);
        h.dead = h.current <= 0.0;
        world.insert_one(e, h);
    }

    pub fn get_player_tool_speed_multiplier(&self) -> f32 {
        self.local_entity()
            .filter(|&e| self.alive(e))
            .and_then(|e| self.world.borrow().get::<&CArmor>(e).ok().map(|c| (*c).clone()))
            .map(|a| a.tool_speed_multiplier)
            .unwrap_or(1.0)
    }

    pub fn get_player_bounding_box(&self) -> AABB {
        let Some(e) = self.local_entity() else {
            return AABB {
                min: Vec3::ZERO,
                max: Vec3::ZERO,
            };
        };
        if !self.alive(e) {
            return AABB {
                min: Vec3::ZERO,
                max: Vec3::ZERO,
            };
        }
        let world = self.world.borrow();
        let (Some(pos), Some(input), Some(scale), Some(gravity)) = (
            world.get::<&CPosition>(e).ok(),
            world.get::<&CMoveInput>(e).ok(),
            world.get::<&CPlayerScale>(e).ok(),
            world.get::<&CGravity>(e).ok(),
        ) else {
            return AABB {
                min: Vec3::ZERO,
                max: Vec3::ZERO,
            };
        };
        let s = scale.value;
        let height = if input.crouch_held {
            collision_system::CROUCH_HEIGHT
        } else {
            collision_system::DEFAULT_HEIGHT
        } * s;
        let width = collision_system::DEFAULT_WIDTH * s;
        collision_system::get_bounding_box_with_gravity(pos.value, width, height, gravity.dir)
    }

    pub fn get_aim_direction(yaw: f32, pitch: f32) -> Vec3 {
        Self::get_aim_direction_with_up(yaw, pitch, Vec3::Y)
    }

    pub fn get_aim_direction_with_up(yaw: f32, pitch: f32, up: Vec3) -> Vec3 {
        let yaw_rad = yaw.to_radians();
        let pitch_rad = pitch.to_radians();
        camera_sync_system::orientation_forward_from_yaw_pitch(yaw_rad, pitch_rad, up.normalize())
    }

    pub fn get_player_hitbox(&self, player_id: i32) -> AABB {
        let empty = AABB {
            min: Vec3::ZERO,
            max: Vec3::ZERO,
        };
        let Some(e) = self.entity(player_id) else {
            return empty;
        };
        if !self.alive(e) {
            return empty;
        }
        let world = self.world.borrow();
        let (Some(pos), Some(input), Some(scale), Some(gravity)) = (
            world.get::<&CPosition>(e).ok(),
            world.get::<&CMoveInput>(e).ok(),
            world.get::<&CPlayerScale>(e).ok(),
            world.get::<&CGravity>(e).ok(),
        ) else {
            return empty;
        };
        let s = scale.value;
        let height = if input.crouch_held {
            collision_system::CROUCH_HEIGHT
        } else {
            collision_system::DEFAULT_HEIGHT
        } * s;
        let width = collision_system::DEFAULT_WIDTH * s;
        collision_system::get_bounding_box_with_gravity(pos.value, width, height, gravity.dir)
    }

    /// РљРѕРЅРІРµР№РµСЂ СЃРёСЃС‚РµРј С„РёРєСЃРёСЂРѕРІР°РЅРЅРѕРіРѕ С€Р°РіР°: РїСЂРёРјРµРЅСЏРµРј РїСЂС‹Р¶РєРё, Р±СѓС„РµСЂРёР·РѕРІР°РЅРЅС‹Рµ
    /// РґР»СЏ Р­РўРћР“Рћ С‚РёРєР°, РіРѕРЅСЏРµРј РґРµС‚РµСЂРјРёРЅРёСЂРѕРІР°РЅРЅС‹Р№ РїР°Р№РїР»Р°Р№РЅ Рё РІ РєРѕРЅС†Рµ С‡РёСЃС‚РёРј
    /// РѕРґРЅРѕСЂР°Р·РѕРІС‹Р№ С„Р»Р°Рі JumpPressed, С‡С‚РѕР±С‹ РѕРЅ РЅРµ СѓС‚С‘Рє РІ Р±РѕР»РµРµ РїРѕР·РґРЅРёР№ С‚РёРє.
    #[allow(clippy::too_many_arguments)]
    pub fn update_systems(
        &self,
        dt: f32,
        voxel_world: &Arc<VoxelWorld>,
        aspect_ratio: f32,
        wind: Vec2,
        move_speed_scale: f32,
        speed_scale: f32,
    ) {
        self.apply_buffered_jumps_for_current_tick();

        // Все ECS-системы (ядро игры + моды) исполняет планировщик движка:
        // стадии PreUpdate → Update → PostUpdate, порядок внутри стадии —
        // порядок регистрации (ядро регистрируется первым).
        let tick = self.current_tick();
        let mut params = SimParams {
            voxel_world: Some(voxel_world.clone()),
            wind,
            aspect_ratio,
            move_speed_scale,
            speed_scale,
        };
        {
            let mut world = self.world.borrow_mut();
            let mut events = self.events.borrow_mut();
            let mut ctx = SystemContext::new(dt, tick, &mut events, &mut params);
            self.scheduler.borrow_mut().run_all(&mut world, &mut ctx);
        }
        *self.current_tick.borrow_mut() += 1;
    }

    /// РЎРµС‚РµРІРѕР№ id РїСЂРµРґРјРµС‚Р°, РµСЃР»Рё РїСЂРёСЃРІРѕРµРЅ (РґР»СЏ РїСЂРѕРІРµСЂРєРё РїРѕРґС‚РІРµСЂР¶РґРµРЅРёСЏ СЃРїР°РІРЅР°).
    pub fn get_net_item_id(&self, entity: archetypes::Entity) -> Option<i32> {
        if !self.alive(entity) {
            return None;
        }
        self.world
            .borrow()
            .get::<&CNetItemId>(entity).ok()
            .map(|c| c.value)
    }
}

// Р”РѕРїРѕР»РЅРёС‚РµР»СЊРЅС‹Р№ РјСѓС‚Р°Р±РµР»СЊРЅС‹Р№ РґРѕСЃС‚СѓРї Рє РєРѕР»Р»РµРєС†РёСЏРј РёРіСЂРѕРєРѕРІ (remove_player).
impl WorldFacade {
    pub fn remove_player_mut(&self, player_id: i32) -> bool {
        let Some(e) = self.players.borrow().get(&player_id).copied() else {
            return false;
        };
        if self.alive(e) {
            let _ = self.world.borrow_mut().despawn(e);
        }
        self.players.borrow_mut().remove(&player_id);
        self.ordered_player_ids
            .borrow_mut()
            .retain(|&id| id != player_id);
        for set in self.jump_buffer.borrow_mut().values_mut() {
            set.remove(&player_id);
        }
        true
    }
}

/// РђР»РёР°СЃС‹-РјРѕСЃС‚С‹: РёРјРµРЅР°, РєРѕС‚РѕСЂС‹Рµ РёСЃРїРѕР»СЊР·СѓСЋС‚ СЂР°РЅРµРµ РїРµСЂРµРЅРµСЃС‘РЅРЅС‹Рµ РјРѕРґСѓР»Рё
/// (`host_shot_resolver` Рё РґСЂ.) РѕР¶РёРґР°СЋС‚ РјРµС‚РѕРґС‹ РїРѕ-РґСЂСѓРіРѕРјСѓ вЂ” РѕСЃС‚Р°РІР»СЏРµРј
/// РєРѕРјРїР°РєС‚РЅС‹Рµ РґРµР»РµРіР°С‚С‹.
impl WorldFacade {
    /// `WorldFacade::get_aim_direction(yaw, pitch, up)` (3-Р°СЂРіСѓРјРµРЅС‚РЅР°СЏ С„РѕСЂРјР°).
    pub fn aim_direction(yaw: f32, pitch: f32, up: Vec3) -> Vec3 {
        Self::get_aim_direction_with_up(yaw, pitch, up)
    }
}
