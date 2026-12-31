use crate::game_mode::GameMode;
use crate::items::item_registry::ItemId;
use crate::storage::{HeldStack, SlotIndex, Storage, StorageKind};
use crate::world::block::BlockId;

#[derive(Clone, Debug)]
pub struct Inventory {
    storage: Storage,
    held: HeldStack,
    mode: GameMode,
    is_creative: bool,
}

impl Inventory {
    pub const HOTBAR_SIZE: i32 = Storage::HOTBAR_SIZE;
    pub const GRID_COLS: i32 = Storage::GRID_COLS;
    pub const GRID_ROWS: i32 = Storage::DEFAULT_ROWS;
    pub const GRID_SIZE: i32 = Self::GRID_COLS * Self::GRID_ROWS;
    pub const MAX_STACK_SIZE: i32 = Storage::MAX_STACK_SIZE;

    pub fn new(mode: GameMode) -> Self {
        Self {
            mode,
            is_creative: mode == GameMode::Creative,
            storage: Storage::new(StorageKind::Player),
            held: HeldStack::new(),
        }
    }

    pub fn mode(&self) -> GameMode {
        self.mode
    }

    pub fn is_creative(&self) -> bool {
        self.is_creative
    }

    /// The player's own grid storage.
    pub fn grid(&self) -> &Storage {
        &self.storage
    }

    pub fn grid_mut(&mut self) -> &mut Storage {
        &mut self.storage
    }

    pub fn set_mode(&mut self, mode: GameMode) {
        self.mode = mode;
        self.is_creative = mode == GameMode::Creative;
    }

    pub fn held_block(&self) -> BlockId {
        self.held.block
    }

    pub fn held_item(&self) -> ItemId {
        self.held.item
    }

    pub fn held_count(&self) -> i32 {
        self.held.count
    }

    pub fn has_held_item(&self) -> bool {
        self.held.has()
    }

    pub fn set_held(&mut self, block: BlockId, count: i32) {
        self.held.set(block, ItemId::None, count);
    }

    pub fn set_held_item(&mut self, item: ItemId, count: i32) {
        self.held.set(BlockId::Air, item, count);
    }

    pub fn get_block(&self, slot: impl SlotIndex) -> BlockId {
        let slot = slot.to_slot();
        self.storage.get_block(slot)
    }

    pub fn get_item(&self, slot: impl SlotIndex) -> ItemId {
        let slot = slot.to_slot();
        self.storage.get_item(slot)
    }

    pub fn get_count(&self, slot: impl SlotIndex) -> i32 {
        let slot = slot.to_slot();
        self.storage.get_count(slot)
    }

    pub fn is_item(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.storage.is_item(slot)
    }

    pub fn has_block(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.storage.has_block(slot)
    }

    pub fn has_item(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.storage.has_item(slot)
    }

    pub fn has_content(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.storage.has_content(slot)
    }

    pub fn set_slot(&mut self, slot: impl SlotIndex, block: BlockId, count: i32) {
        let slot = slot.to_slot();
        self.storage.set_slot(slot, block, count);
    }

    pub fn set_slot_item(&mut self, slot: impl SlotIndex, item: ItemId, count: i32) {
        let slot = slot.to_slot();
        self.storage.set_slot_item(slot, item, count);
    }

    pub fn set_hotbar_blocks(&mut self, blocks: &[BlockId]) {
        self.storage.set_hotbar_blocks(
            blocks,
            if self.is_creative {
                Self::MAX_STACK_SIZE
            } else {
                0
            },
        );
    }

    pub fn pick_up_slot(&mut self, slot: impl SlotIndex) {
        let slot = slot.to_slot();
        self.storage.take_from_slot(slot, false, &mut self.held);
    }

    pub fn pick_up_slot_right(&mut self, slot: impl SlotIndex) {
        let slot = slot.to_slot();
        self.storage.take_from_slot(slot, true, &mut self.held);
    }

    pub fn place_held(&mut self, slot: impl SlotIndex) {
        let slot = slot.to_slot();
        self.storage.put_to_slot(slot, false, &mut self.held);
    }

    /// Drag-to-distribute: move up to `count` held items into the given slot
    /// of the target storage (player grid or an open container).
    pub fn place_drag(&mut self, target: &mut Storage, slot: impl SlotIndex, count: i32) {
        let slot = slot.to_slot();
        target.place_count(slot, count, &mut self.held);
    }

    /// Drag-to-distribute into the player's own grid.
    pub fn place_drag_grid(&mut self, slot: impl SlotIndex, count: i32) {
        let slot = slot.to_slot();
        self.storage.place_count(slot, count, &mut self.held);
    }

    /// Collect every matching item from the player's own grid into the held
    /// stack (double-click behaviour). Items are only moved, never created,
    /// so this can never duplicate content.
    pub fn gather_held(&mut self) {
        self.storage.gather_into_held(&mut self.held);
    }

    /// Collect every matching item from an external storage (e.g. a chest)
    /// into the held stack (double-click behaviour).
    pub fn gather_from_other(&mut self, other: &mut Storage) {
        other.gather_into_held(&mut self.held);
    }

    pub fn clear_held(&mut self) {
        self.held.clear();
    }

    /// Remove up to `count` items from the held (cursor) stack and return a
    /// description of what was removed so it can be dropped into the world.
    /// The held stack is left with whatever remains.
    pub fn take_from_held(&mut self, count: i32) -> (BlockId, ItemId, i32) {
        if !self.held.has() {
            return (BlockId::Air, ItemId::None, 0);
        }
        let take = count.min(self.held.count);
        let result = (self.held.block, self.held.item, take);
        self.held.count -= take;
        if self.held.count <= 0 {
            self.held.clear();
        }
        result
    }

    pub fn drop_held(&mut self) {
        if !self.held.has() {
            return;
        }

        if self.is_creative {
            self.held.clear();
            return;
        }

        if self.held.block != BlockId::Air {
            self.add_block(self.held.block, self.held.count);
        } else if self.held.item != ItemId::None {
            self.add_item(self.held.item, self.held.count);
        }

        self.held.clear();
    }

    pub fn consume_block(&mut self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        if !self.has_block(slot) {
            return false;
        }
        if self.is_creative {
            return true;
        }
        self.storage.consume_block(slot)
    }

    pub fn consume_item(&mut self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        if !self.has_item(slot) {
            return false;
        }
        if self.is_creative {
            return true;
        }
        self.storage.consume_item(slot)
    }

    pub fn add_block(&mut self, block: BlockId, count: i32) {
        if self.is_creative {
            return;
        }
        self.storage.add_block(block, count);
    }

    pub fn add_item(&mut self, item: ItemId, count: i32) {
        if self.is_creative {
            return;
        }
        self.storage.add_item(item, count);
    }

    /// Take items out of an open storage (creative menu, chest, ...) into the
    /// held stack. Read-only storages act as infinite sources.
    pub fn take_from_storage(&mut self, other: &mut Storage, slot: impl SlotIndex, right_click: bool) {
        let slot = slot.to_slot();
        other.take_from_slot(slot, right_click, &mut self.held);
    }

    /// Drop the held stack into an open storage.
    pub fn place_into_storage(&mut self, other: &mut Storage, slot: impl SlotIndex) {
        let slot = slot.to_slot();
        other.put_to_slot(slot, false, &mut self.held);
    }

    pub fn get_hotbar_blocks(&self) -> Vec<BlockId> {
        self.storage.get_blocks()[..Self::HOTBAR_SIZE as usize].to_vec()
    }

    pub fn get_hotbar_items(&self) -> Vec<ItemId> {
        self.storage.get_items()[..Self::HOTBAR_SIZE as usize].to_vec()
    }

    pub fn get_hotbar_counts(&self) -> Vec<i32> {
        self.storage.get_counts()[..Self::HOTBAR_SIZE as usize].to_vec()
    }

    pub fn get_grid_blocks(&self) -> Vec<BlockId> {
        self.storage.get_blocks()
    }

    pub fn get_grid_items(&self) -> Vec<ItemId> {
        self.storage.get_items()
    }

    pub fn get_grid_counts(&self) -> Vec<i32> {
        self.storage.get_counts()
    }

    pub fn restore_grid(&mut self, blocks: &[BlockId], items: &[ItemId], counts: &[i32]) {
        let size = blocks.len().min(items.len()).min(counts.len());
        for i in 0..size {
            if i as i32 >= self.storage.size() {
                break;
            }
            self.storage
                .restore_slot(i as i32, blocks[i], items[i], counts[i]);
        }
    }

    /// Применить АВТОРИТЕТНЫЙ снапшот с сервера. Пишет напрямую, минуя
    /// креативные guard'ы: это не предсказание, а навязанное сервером
    /// состояние (откат неверных предсказаний в том числе).
    pub fn apply_snapshot(
        &mut self,
        blocks: &[BlockId],
        items: &[ItemId],
        counts: &[i32],
        held_block: BlockId,
        held_item: ItemId,
        held_count: i32,
    ) {
        let size = blocks.len().min(items.len()).min(counts.len());
        for i in 0..size {
            if i as i32 >= self.storage.size() {
                break;
            }
            self.storage
                .restore_slot(i as i32, blocks[i], items[i], counts[i].max(0));
        }
        for i in size as i32..self.storage.size() {
            self.storage.clear_slot(i);
        }
        self.held.set(held_block, held_item, held_count.max(0));
    }

    /// Сколько всего предметов такого типа лежит во всех слотах И в руке.
    /// Используется сервером для валидации дропов.
    pub fn count_of(&self, block: BlockId, item: ItemId) -> i32 {
        let mut total = if self.held.has()
            && self.held.block == block
            && self.held.item == item
        {
            self.held.count
        } else {
            0
        };
        let blocks = self.storage.get_blocks();
        let items = self.storage.get_items();
        let counts = self.storage.get_counts();
        for i in 0..blocks.len() {
            if blocks[i] == block && items[i] == item && counts[i] > 0 {
                total += counts[i];
            }
        }
        total
    }

    /// Списать до count предметов такого типа (сначала из руки, затем по
    /// слотам). Возвращает сколько реально списано.
    pub fn deduct_items(&mut self, block: BlockId, item: ItemId, count: i32) -> i32 {
        let mut count = count;
        if self.held.has() && self.held.block == block && self.held.item == item {
            let take = count.min(self.held.count);
            self.held.count -= take;
            count -= take;
            if self.held.count <= 0 {
                self.held.clear();
            }
        }
        let counts = self.storage.get_counts();
        let mut i = 0;
        while i < self.storage.size() && count > 0 {
            if self.storage.get_block(i) != block || self.storage.get_item(i) != item {
                i += 1;
                continue;
            }
            let have = counts[i as usize];
            if have <= 0 {
                i += 1;
                continue;
            }
            let take = count.min(have);
            let left = have - take;
            if left > 0 {
                self.storage.restore_slot(i, block, item, left);
            } else {
                self.storage.clear_slot(i);
            }
            count -= take;
            i += 1;
        }
        if count <= 0 {
            0
        } else {
            count
        }
    }

    pub fn get_held(&self) -> (BlockId, ItemId, i32) {
        (self.held.block, self.held.item, self.held.count)
    }
}
