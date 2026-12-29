#[derive(Copy, Clone, PartialEq, Eq, Hash, Debug, Default)]
#[repr(u8)]
pub enum GameMode {
    #[default]
    Survival = 0,
    Creative = 1,
    Spectator = 2,
}

impl TryFrom<u8> for GameMode {
    type Error = ();

    fn try_from(value: u8) -> Result<Self, Self::Error> {
        match value {
            0 => Ok(GameMode::Survival),
            1 => Ok(GameMode::Creative),
            2 => Ok(GameMode::Spectator),
            _ => Err(()),
        }
    }
}

impl std::fmt::Display for GameMode {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        let s = match self {
            GameMode::Survival => "Survival",
            GameMode::Creative => "Creative",
            GameMode::Spectator => "Spectator",
        };
        f.write_str(s)
    }
}

impl std::str::FromStr for GameMode {
    type Err = ();

    fn from_str(s: &str) -> Result<Self, Self::Err> {
        match s.trim().to_ascii_lowercase().as_str() {
            "survival" | "0" => Ok(GameMode::Survival),
            "creative" | "1" => Ok(GameMode::Creative),
            "spectator" | "2" => Ok(GameMode::Spectator),
            _ => Err(()),
        }
    }
}