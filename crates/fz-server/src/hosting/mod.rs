//! Авторитетные сервисы хоста (политика сервера, готова к headless).

pub mod block_broadcast_suppressor;
pub mod chunk_broadcast_tracker;
pub mod host_block_change_service;
pub mod host_break_validator;
pub mod host_game_mode_authority;
pub mod host_shot_resolver;
pub mod new_player_queue;
pub mod server_state_delta_history;

pub use block_broadcast_suppressor::BlockBroadcastSuppressor;
pub use chunk_broadcast_tracker::ChunkBroadcastTracker;
pub use host_block_change_service::HostBlockChangeService;
pub use host_break_validator::HostBreakValidator;
pub use host_game_mode_authority::HostGameModeAuthority;
pub use host_shot_resolver::HostShotResolver;
pub use new_player_queue::NewPlayerQueue;
pub use server_state_delta_history::ServerStateDeltaHistory;
