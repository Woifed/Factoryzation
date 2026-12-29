/// РЈРЅРёРІРµСЂСЃР°Р»СЊРЅС‹Р№ РёРЅРґРµРєСЃ СЃР»РѕС‚Р°: РєР»РёРµРЅС‚СЃРєРёР№ РєРѕРґ РёСЃС‚РѕСЂРёС‡РµСЃРєРё РїРµСЂРµРґР°С‘С‚ usize,
/// СЏРґСЂРѕ Рё СЃРµСЂРІРµСЂ вЂ” i32. РџРѕР·РІРѕР»СЏРµС‚ РїСЂРёРЅРёРјР°С‚СЊ РѕР±Р° Р±РµР· СЂСѓС‡РЅС‹С… РєР°СЃС‚РѕРІ.
pub trait SlotIndex {
    fn to_slot(self) -> i32;
}

impl SlotIndex for i32 {
    fn to_slot(self) -> i32 {
        self
    }
}
impl SlotIndex for usize {
    fn to_slot(self) -> i32 {
        self as i32
    }
}
impl SlotIndex for u32 {
    fn to_slot(self) -> i32 {
        self as i32
    }
}
impl SlotIndex for i16 {
    fn to_slot(self) -> i32 {
        self as i32
    }
}
impl SlotIndex for u8 {
    fn to_slot(self) -> i32 {
        self as i32
    }
}

use crate::items::item_registry::{ItemId, ItemRegistry};
use crate::world::block::{self, BlockId};

#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug)]
pub enum StorageKind {
    Player,
    Creative,
    Chest,
}

#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug)]
pub struct HeldStack {
    pub block: BlockId,
    pub item: ItemId,
    pub count: i32,
}

impl HeldStack {
    pub fn new() -> Self {
        Self {
            block: BlockId::Air,
            item: ItemId::None,
            count: 0,
        }
    }

    pub fn has(&self) -> bool {
        self.block != BlockId::Air || self.item != ItemId::None
    }

    pub fn clear(&mut self) {
        self.block = BlockId::Air;
        self.item = ItemId::None;
        self.count = 0;
    }

    pub fn set(&mut self, block: BlockId, item: ItemId, count: i32) {
        self.block = block;
        self.item = item;
        self.count = count;
    }
}

impl Default for HeldStack {
    fn default() -> Self {
        Self::new()
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug)]
pub struct CreativeEntry {
    pub block: BlockId,
    pub item: ItemId,
}

impl CreativeEntry {
    pub fn is_item(&self) -> bool {
        self.item != ItemId::None
    }
}

/// A generic grid of item/block slots. This is the "storage" abstraction used by
/// the player inventory, the creative menu and (in the future) containers like chests.
#[derive(Clone, Debug)]
pub struct Storage {
    id: u64,
    blocks: Vec<BlockId>,
    items: Vec<ItemId>,
    counts: Vec<i32>,
    rows: i32,
    is_read_only: bool,
    kind: StorageKind,
    title: Option<String>,
}

static NEXT_STORAGE_ID: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(1);

impl Storage {
    pub const HOTBAR_SIZE: i32 = 9;
    pub const GRID_COLS: i32 = 9;
    pub const DEFAULT_ROWS: i32 = 4;
    pub const MAX_STACK_SIZE: i32 = 64;

    pub fn new(kind: StorageKind) -> Self {
        Self::with_rows(kind, Self::DEFAULT_ROWS, false)
    }

    pub fn with_rows(kind: StorageKind, rows: i32, is_read_only: bool) -> Self {
        let size = (Self::GRID_COLS * rows) as usize;
        Self {
            id: NEXT_STORAGE_ID.fetch_add(1, std::sync::atomic::Ordering::Relaxed),
            blocks: vec![BlockId::Air; size],
            items: vec![ItemId::None; size],
            counts: vec![0; size],
            rows,
            is_read_only,
            kind,
            title: None,
        }
    }

    pub fn id(&self) -> u64 {
        self.id
    }

    pub fn rows(&self) -> i32 {
        self.rows
    }

    pub fn cols(&self) -> i32 {
        Self::GRID_COLS
    }

    pub fn size(&self) -> i32 {
        self.blocks.len() as i32
    }

    pub fn is_read_only(&self) -> bool {
        self.is_read_only
    }

    pub fn kind(&self) -> StorageKind {
        self.kind
    }

    pub fn title(&self) -> Option<&str> {
        self.title.as_deref()
    }

    pub fn set_title(&mut self, title: impl Into<String>) {
        self.title = Some(title.into());
    }

    fn in_range(&self, slot: i32) -> bool {
        slot >= 0 && (slot as usize) < self.blocks.len()
    }

    pub fn get_block(&self, slot: impl SlotIndex) -> BlockId {
        let slot = slot.to_slot();
        if self.in_range(slot) {
            self.blocks[slot as usize]
        } else {
            BlockId::Air
        }
    }

    pub fn get_item(&self, slot: impl SlotIndex) -> ItemId {
        let slot = slot.to_slot();
        if self.in_range(slot) {
            self.items[slot as usize]
        } else {
            ItemId::None
        }
    }

    pub fn get_count(&self, slot: impl SlotIndex) -> i32 {
        let slot = slot.to_slot();
        if self.in_range(slot) {
            self.counts[slot as usize]
        } else {
            0
        }
    }

    pub fn is_item(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.in_range(slot) && self.items[slot as usize] != ItemId::None
    }

    pub fn has_block(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        let s = slot as usize;
        self.in_range(slot) && self.blocks[s] != BlockId::Air && self.counts[s] > 0
    }

    pub fn has_item(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        let s = slot as usize;
        self.in_range(slot) && self.items[s] != ItemId::None && self.counts[s] > 0
    }

    pub fn has_content(&self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        self.has_block(slot) || self.has_item(slot)
    }

    pub fn set_slot(&mut self, slot: impl SlotIndex, block: BlockId, count: i32) {
        let slot = slot.to_slot();
        if !self.in_range(slot) {
            return;
        }
        let s = slot as usize;
        self.blocks[s] = block;
        self.items[s] = ItemId::None;
        self.counts[s] = count;
    }

    pub fn set_slot_item(&mut self, slot: impl SlotIndex, item: ItemId, count: i32) {
        let slot = slot.to_slot();
        if !self.in_range(slot) {
            return;
        }
        let s = slot as usize;
        self.blocks[s] = BlockId::Air;
        self.items[s] = item;
        self.counts[s] = count;
    }

    pub fn clear_slot(&mut self, slot: impl SlotIndex) {
        let slot = slot.to_slot();
        if !self.in_range(slot) {
            return;
        }
        let s = slot as usize;
        self.blocks[s] = BlockId::Air;
        self.items[s] = ItemId::None;
        self.counts[s] = 0;
    }

    pub fn restore_slot(&mut self, slot: impl SlotIndex, block: BlockId, item: ItemId, count: i32) {
        let slot = slot.to_slot();
        if !self.in_range(slot) {
            return;
        }
        let s = slot as usize;
        self.blocks[s] = block;
        self.items[s] = item;
        self.counts[s] = count;
    }

    pub fn set_hotbar_blocks(&mut self, blocks: &[BlockId], fill_count: i32) {
        let limit = Self::HOTBAR_SIZE.min(blocks.len() as i32);
        for i in 0..limit {
            let s = i as usize;
            self.blocks[s] = blocks[s];
            self.items[s] = ItemId::None;
            self.counts[s] = if blocks[s] == BlockId::Air {
                0
            } else {
                fill_count
            };
        }
    }

    fn same_kind(
        first_block: BlockId,
        first_item: ItemId,
        second_block: BlockId,
        second_item: ItemId,
    ) -> bool {
        first_block == second_block
            && first_item == second_item
            && (first_block != BlockId::Air || first_item != ItemId::None)
    }

    fn max_stack_of(&self, _block: BlockId, item: ItemId) -> i32 {
        if item != ItemId::None {
            let ms = ItemRegistry::get(item).max_stack;
            return if ms > 0 { ms } else { 1 };
        }
        Self::MAX_STACK_SIZE
    }

    pub fn add_block(&mut self, block: BlockId, mut count: i32) {
        if self.is_read_only {
            return;
        }

        let size = self.blocks.len();
        for i in 0..size {
            if self.blocks[i] == block
                && self.items[i] == ItemId::None
                && self.counts[i] < Self::MAX_STACK_SIZE
            {
                let can_add = count.min(Self::MAX_STACK_SIZE - self.counts[i]);
                self.counts[i] += can_add;
                count -= can_add;
                if count <= 0 {
                    return;
                }
            }
        }

        for i in 0..size {
            if self.blocks[i] == BlockId::Air && self.items[i] == ItemId::None {
                let can_add = count.min(Self::MAX_STACK_SIZE);
                self.blocks[i] = block;
                self.counts[i] = can_add;
                count -= can_add;
                if count <= 0 {
                    return;
                }
            }
        }
    }

    pub fn add_item(&mut self, item: ItemId, mut count: i32) {
        if self.is_read_only {
            return;
        }

        let mut max_stack = ItemRegistry::get(item).max_stack;
        if max_stack <= 0 {
            max_stack = 1;
        }

        let size = self.items.len();
        for i in 0..size {
            if self.items[i] == item && self.counts[i] < max_stack {
                let can_add = count.min(max_stack - self.counts[i]);
                self.counts[i] += can_add;
                count -= can_add;
                if count <= 0 {
                    return;
                }
            }
        }

        for i in 0..size {
            if self.blocks[i] == BlockId::Air && self.items[i] == ItemId::None {
                let can_add = count.min(max_stack);
                self.items[i] = item;
                self.counts[i] = can_add;
                count -= can_add;
                if count <= 0 {
                    return;
                }
            }
        }
    }

    pub fn consume_block(&mut self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        if !self.has_block(slot) {
            return false;
        }
        if self.is_read_only {
            return true;
        }
        let s = slot as usize;
        self.counts[s] -= 1;
        if self.counts[s] <= 0 {
            self.counts[s] = 0;
            self.blocks[s] = BlockId::Air;
        }
        return true;
    }

    pub fn consume_item(&mut self, slot: impl SlotIndex) -> bool {
        let slot = slot.to_slot();
        if !self.has_item(slot) {
            return false;
        }
        if self.is_read_only {
            return true;
        }
        let s = slot as usize;
        self.counts[s] -= 1;
        if self.counts[s] <= 0 {
            self.counts[s] = 0;
            self.items[s] = ItemId::None;
        }
        return true;
    }

    /// Move items between this slot and the held stack. For read-only storages
    /// (e.g. the creative menu) the slot is an infinite source: the held stack is
    /// simply filled with the slot's content without removing anything.
    pub fn take_from_slot(&mut self, slot: impl SlotIndex, right_click: bool, held: &mut HeldStack) {
        let slot = slot.to_slot();
        if !self.in_range(slot) {
            return;
        }
        let s = slot as usize;

        if self.is_read_only {
            if !self.has_content(slot) {
                held.clear();
                return;
            }
            let max = self.max_stack_of(self.blocks[s], self.items[s]);
            held.set(self.blocks[s], self.items[s], if right_click { 1 } else { max });
            return;
        }

        // Right-click: pick up half a stack when empty-handed, otherwise move a
        // single item at a time (classic inventory split behaviour).
        if right_click {
            if !held.has() {
                if !self.has_content(slot) {
                    return;
                }
                let take = (self.counts[s] + 1) / 2;
                held.block = self.blocks[s];
                held.item = self.items[s];
                held.count = take;
                self.counts[s] -= take;
                if self.counts[s] <= 0 {
                    self.clear_slot(slot);
                }
                return;
            }

            if !self.has_content(slot) {
                let place = 1.min(held.count);
                self.blocks[s] = held.block;
                self.items[s] = held.item;
                self.counts[s] = place;
                held.count -= place;
                if held.count <= 0 {
                    held.clear();
                }
                return;
            }

            if Self::same_kind(held.block, held.item, self.blocks[s], self.items[s]) {
                let max = self.max_stack_of(self.blocks[s], self.items[s]);
                let space = max - self.counts[s];
                if space > 0 {
                    let place = 1.min(space.min(held.count));
                    self.counts[s] += place;
                    held.count -= place;
                    if held.count <= 0 {
                        held.clear();
                    }
                }
                return;
            }

            std::mem::swap(&mut held.block, &mut self.blocks[s]);
            std::mem::swap(&mut held.item, &mut self.items[s]);
            std::mem::swap(&mut held.count, &mut self.counts[s]);
            return;
        }

        if !self.has_content(slot) && !held.has() {
            return;
        }

        if !held.has() {
            held.block = self.blocks[s];
            held.item = self.items[s];
            held.count = self.counts[s];
            self.clear_slot(slot);
            return;
        }

        if Self::same_kind(held.block, held.item, self.blocks[s], self.items[s]) {
            let max = self.max_stack_of(self.blocks[s], self.items[s]);
            let space = max - self.counts[s];
            if space > 0 {
                let move_count = space.min(held.count);
                self.counts[s] += move_count;
                held.count -= move_count;
                if held.count <= 0 {
                    held.clear();
                }
            }
            return;
        }

        std::mem::swap(&mut held.block, &mut self.blocks[s]);
        std::mem::swap(&mut held.item, &mut self.items[s]);
        std::mem::swap(&mut held.count, &mut self.counts[s]);
    }

    /// Drop the held stack into this slot. Read-only storages ignore the operation.
    pub fn put_to_slot(&mut self, slot: impl SlotIndex, right_click: bool, held: &mut HeldStack) {
        let slot = slot.to_slot();
        if !self.in_range(slot) || self.is_read_only {
            return;
        }
        if !held.has() {
            return;
        }

        if !self.has_content(slot) {
            let s = slot as usize;
            self.blocks[s] = held.block;
            self.items[s] = held.item;
            self.counts[s] = held.count;
            held.clear();
        } else {
            self.take_from_slot(slot, right_click, held);
        }
    }

    /// Whether the held kind of item could be placed into this slot: the slot is
    /// empty, or it already holds the same kind with free space left.
    pub fn can_accept(&self, slot: impl SlotIndex, block: BlockId, item: ItemId) -> bool {
        let slot = slot.to_slot();
        if !self.in_range(slot) || self.is_read_only {
            return false;
        }
        if !self.has_content(slot) {
            return true;
        }
        let s = slot as usize;
        if !Self::same_kind(block, item, self.blocks[s], self.items[s]) {
            return false;
        }
        let max = self.max_stack_of(self.blocks[s], self.items[s]);
        self.counts[s] < max
    }

    /// Remove up to `count` items from a slot and return a description of what
    /// was removed (used to drop items into the world). Read-only storages never
    /// yield anything.
    pub fn remove_from_slot(&mut self, slot: impl SlotIndex, count: i32) -> (BlockId, ItemId, i32) {
        let slot = slot.to_slot();
        if !self.in_range(slot) || self.is_read_only || !self.has_content(slot) {
            return (BlockId::Air, ItemId::None, 0);
        }

        let s = slot as usize;
        let take = count.min(self.counts[s]);
        let result = (self.blocks[s], self.items[s], take);
        self.counts[s] -= take;
        if self.counts[s] <= 0 {
            self.clear_slot(slot);
        }
        result
    }

    /// Move up to `count` items from the held stack into this slot, merging with an
    /// existing same-kind stack or filling an empty slot. Items are only ever moved,
    /// never created. A slot holding a different kind is skipped.
    pub fn place_count(&mut self, slot: impl SlotIndex, count: i32, held: &mut HeldStack) {
        let slot = slot.to_slot();
        if !self.in_range(slot) || self.is_read_only || !held.has() || count <= 0 {
            return;
        }
        let s = slot as usize;

        if !self.has_content(slot) {
            let give = count.min(held.count);
            self.blocks[s] = held.block;
            self.items[s] = held.item;
            self.counts[s] = give;
            held.count -= give;
            if held.count <= 0 {
                held.clear();
            }
            return;
        }

        if Self::same_kind(held.block, held.item, self.blocks[s], self.items[s]) {
            let max = self.max_stack_of(self.blocks[s], self.items[s]);
            let space = max - self.counts[s];
            let give = count.min(space.min(held.count));
            if give > 0 {
                self.counts[s] += give;
                held.count -= give;
                if held.count <= 0 {
                    held.clear();
                }
            }
        }
    }

    /// Pull every matching item from this storage into the held stack, up to the
    /// held stack's maximum size. Read-only storages contain nothing to gather, so
    /// this is a no-op for them. Items are only ever moved, never created, so this
    /// can never duplicate content.
    pub fn gather_into_held(&mut self, held: &mut HeldStack) {
        if self.is_read_only || !held.has() {
            return;
        }

        let max = self.max_stack_of(held.block, held.item);
        if held.count >= max {
            return;
        }

        let size = self.counts.len();
        for i in 0..size {
            if !Self::same_kind(held.block, held.item, self.blocks[i], self.items[i]) {
                continue;
            }

            let space = max - held.count;
            let move_count = space.min(self.counts[i]);
            if move_count <= 0 {
                continue;
            }

            held.count += move_count;
            self.counts[i] -= move_count;
            if self.counts[i] <= 0 {
                self.clear_slot(i as i32);
            }

            if held.count >= max {
                return;
            }
        }
    }

    pub fn get_blocks(&self) -> Vec<BlockId> {
        self.blocks.clone()
    }

    pub fn get_items(&self) -> Vec<ItemId> {
        self.items.clone()
    }

    pub fn get_counts(&self) -> Vec<i32> {
        self.counts.clone()
    }

    pub fn get_all_block_ids() -> Vec<BlockId> {
        block::get_all_block_ids()
            .into_iter()
            .filter(|id| *id != BlockId::Air)
            .collect()
    }

    pub fn get_all_item_ids() -> Vec<ItemId> {
        ItemRegistry::get_all_item_ids()
    }

    pub fn get_all_creative_entries() -> Vec<CreativeEntry> {
        let mut entries = Vec::new();
        for id in block::get_all_block_ids() {
            // TODO: Добавить Мультиблоки, чтобы не было DoorUp и DoorDown, а только один тип блока, Door —
            // тогда этот фильтр станет не нужен.
            if id != BlockId::Air && id != BlockId::DoorUp {
                entries.push(CreativeEntry {
                    block: id,
                    item: ItemId::None,
                });
            }
        }
        for id in ItemRegistry::get_all_item_ids() {
            if id != ItemId::None {
                entries.push(CreativeEntry {
                    block: BlockId::Air,
                    item: id,
                });
            }
        }
        entries
    }
}

/// Read-only storage that lists every block and item. Used as the creative-mode
/// menu, and structured so that future containers (chests, crafting tables) can
/// reuse the same Storage abstraction.
#[derive(Clone, Debug)]
pub struct CreativeStorage;

impl CreativeStorage {
    pub fn create() -> Storage {
        let count = Storage::get_all_creative_entries().len() as i32;
        let rows = (count as f64 / Storage::GRID_COLS as f64).ceil() as i32;

        let mut storage = Storage::with_rows(StorageKind::Creative, rows, true);
        storage.set_title("Creative");

        let entries = Storage::get_all_creative_entries();
        for (i, entry) in entries.iter().enumerate() {
            if entry.is_item() {
                storage.set_slot_item(i as i32, entry.item, 1);
            } else {
                storage.set_slot(i as i32, entry.block, 1);
            }
        }

        storage
    }
}
