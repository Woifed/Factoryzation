use crate::world::block::BlockId;
use crate::world::classifier;
use super::GetWorldBlock;

pub trait BlockConnectionStrategy: Sync + Send {
    fn connects_to(&self, id: BlockId) -> bool;

    fn get_connections(
        &self,
        get_world_block: GetWorldBlock,
        wx: i32,
        wy: i32,
        wz: i32,
    ) -> [bool; 6] {
        [
            self.connects_to(get_world_block(wx + 1, wy, wz)),
            self.connects_to(get_world_block(wx - 1, wy, wz)),
            self.connects_to(get_world_block(wx, wy + 1, wz)),
            self.connects_to(get_world_block(wx, wy - 1, wz)),
            self.connects_to(get_world_block(wx, wy, wz + 1)),
            self.connects_to(get_world_block(wx, wy, wz - 1)),
        ]
    }
}

pub struct BranchConnectionStrategy;

static BRANCH_INSTANCE: BranchConnectionStrategy = BranchConnectionStrategy;

impl BranchConnectionStrategy {
    pub fn instance() -> &'static Self {
        &BRANCH_INSTANCE
    }
}

impl BlockConnectionStrategy for BranchConnectionStrategy {
    fn connects_to(&self, id: BlockId) -> bool {
        classifier::is_branch_like(id)
    }
}

pub struct RootConnectionStrategy;

static ROOT_INSTANCE: RootConnectionStrategy = RootConnectionStrategy;

impl RootConnectionStrategy {
    pub fn instance() -> &'static Self {
        &ROOT_INSTANCE
    }
}

impl BlockConnectionStrategy for RootConnectionStrategy {
    fn connects_to(&self, id: BlockId) -> bool {
        classifier::is_root_like(id)
    }
}

pub fn for_block(block_id: BlockId) -> &'static dyn BlockConnectionStrategy {
    if classifier::is_root(block_id) {
        RootConnectionStrategy::instance()
    } else {
        BranchConnectionStrategy::instance()
    }
}