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
        let args: &[&str] = match before.len() {
            1 => COMMAND_DEFS
                .iter()
                .find(|(name, _)| name.eq_ignore_ascii_case(before[0]))
                .map(|(_, args)| *args)
                .unwrap_or(&[]),
            2 => subcommand_args(before[0], before[1]),
            _ => &[],
        };
        args.iter()
            .filter(|a| a.len() > current.len() && a[..].eq_ignore_ascii_case_prefix(current))
            .map(|s| s.to_string())
            .collect()
    }
}

/// Аргументы третьего уровня (например, `/time set <value>`).
fn subcommand_args(command: &str, subcommand: &str) -> &'static [&'static str] {
    if command.eq_ignore_ascii_case("/time") && subcommand.eq_ignore_ascii_case("set") {
        &[
            "day", "night", "noon", "midnight", "sunrise", "sunset", "1000", "12:00",
        ]
    } else {
        &[]
    }
}

#[cfg(test)]
mod tests {
    use super::ChatCommands;

    #[test]
    fn suggests_time_set_values() {
        let all = ChatCommands::get_suggestions("/time set ");
        for expected in [
            "day", "night", "noon", "midnight", "sunrise", "sunset", "1000", "12:00",
        ] {
            assert!(all.contains(&expected.to_string()), "missing {expected}");
        }
        assert_eq!(all.len(), 8);

        let filtered = ChatCommands::get_suggestions("/time set d");
        assert_eq!(filtered, vec!["day".to_string()]);

        let numeric = ChatCommands::get_suggestions("/time set 12");
        assert_eq!(numeric, vec!["12:00".to_string()]);

        assert!(ChatCommands::get_suggestions("/time unknown ").is_empty());
        let first = ChatCommands::get_suggestions("/time ");
        assert_eq!(first, vec!["speed".to_string(), "set".to_string()]);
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
