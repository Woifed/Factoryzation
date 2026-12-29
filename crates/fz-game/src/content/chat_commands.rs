/// Автодополнение чат-команд (аналог `ChatCommands` из C#).
const COMMAND_DEFS: [(&str, &[&str]); 8] = [
    ("/weather", &["clear", "rain", "thunder", "superrain"]),
    ("/time", &["speed", "set"]),
    ("/gm", &["0", "1", "2"]),
    ("/scale", &["set"]),
    ("/speed", &["0.5", "1", "2", "3"]),
    (
        "/gravity",
        &["down", "up", "north", "south", "east", "west"],
    ),
    ("/genworld", &["64", "256", "1024", "stop"]),
    ("/tp", &[]),
];

pub struct ChatCommands;

impl ChatCommands {
    /// Подсказки для текущего слова ввода: либо имена команд (до первого
    /// пробела), либо аргументы уже названной команды. Точное совпадение
    /// не возвращается (как в C#: `n.Length > current.Length`).
    pub fn get_suggestions(input: &str) -> Vec<String> {
        let last_space = input.rfind(' ');
        let current = match last_space {
            Some(i) => &input[i + 1..],
            None => input,
        };

        if last_space.is_none() {
            return COMMAND_DEFS
                .iter()
                .map(|(name, _)| *name)
                .filter(|n| {
                    n.len() > current.len() && n[..].eq_ignore_ascii_case_prefix(current)
                })
                .map(|s| s.to_string())
                .collect();
        }

        let before: Vec<&str> = input[..last_space.unwrap()]
            .split(' ')
            .filter(|s| !s.is_empty())
            .collect();
        if before.len() != 1 {
            return Vec::new();
        }
        let Some((_, args)) = COMMAND_DEFS
            .iter()
            .find(|(name, _)| name.eq_ignore_ascii_case(before[0]))
        else {
            return Vec::new();
        };
        args.iter()
            .filter(|a| a.len() > current.len() && a[..].eq_ignore_ascii_case_prefix(current))
            .map(|s| s.to_string())
            .collect()
    }
}

/// `string.StartsWith(other, OrdinalIgnoreCase)` без лишних аллокаций.
trait EqIgnoreCaseAsciiPrefix {
    fn eq_ignore_ascii_case_prefix(&self, prefix: &str) -> bool;
}

impl EqIgnoreCaseAsciiPrefix for str {
    fn eq_ignore_ascii_case_prefix(&self, prefix: &str) -> bool {
        self.len() >= prefix.len() && self[..prefix.len()].eq_ignore_ascii_case(prefix)
    }
}
