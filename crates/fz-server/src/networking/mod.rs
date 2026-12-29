//! Сетевой транспорт сервера: пир (обе роли) и обфускация координат.

pub mod coord_obfuscator;
pub mod multiplayer_peer;

pub use multiplayer_peer::MultiplayerPeer;
// История дельт живёт в hosting, но клиентский код импортирует её отсюда.
pub use crate::hosting::ServerStateDeltaHistory;
