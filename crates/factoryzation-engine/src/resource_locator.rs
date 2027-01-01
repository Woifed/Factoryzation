use std::path::PathBuf;

pub struct ResourceLocator;

impl ResourceLocator {
    pub fn try_resolve(relative_path: &str) -> Option<PathBuf> {
        for root in resource_roots() {
            let candidate = root.join(relative_path);
            if candidate.exists() {
                return Some(candidate);
            }
        }

        None
    }

    pub fn resolve(relative_path: &str) -> PathBuf {
        Self::try_resolve(relative_path).unwrap_or_else(|| panic!("Resource not found: {relative_path}"))
    }

    /// Все существующие кандидаты ресурса по всем корням (не только первый).
    /// Удобно для каталогов модов: `mods/` может лежать и рядом с exe,
    /// и в `dist-rust`, и в текущей директории — сканируем все.
    pub fn try_resolve_all(relative_path: &str) -> Vec<PathBuf> {
        let mut found = Vec::new();
        for root in resource_roots() {
            let candidate = root.join(relative_path);
            if candidate.exists() && !found.contains(&candidate) {
                found.push(candidate);
            }
        }
        found
    }

    pub fn exists(relative_path: &str) -> bool {
        Self::try_resolve(relative_path).is_some()
    }
}

fn resource_roots() -> Vec<PathBuf> {
    // 1. Рядом с exe (dist-папка / dist-rust).
    // 2. dist-rust в корне проекта — чтобы `target/release/factoryzation-client.exe`
    //    запускался напрямую без копирования ассетов.
    // 3. Старый fallback на каталог проекта и текущую рабочую директорию.
    let mut roots = Vec::new();
    if let Some(base) = base_directory() {
        roots.push(base.clone());
        roots.push(base.join("../../dist-rust"));
        roots.push(base.join("../../../dist-rust"));
        roots.push(base.join("../../.."));
    }
    if let Ok(cwd) = std::env::current_dir() {
        roots.push(cwd.clone());
        roots.push(cwd.join("dist-rust"));
    }
    roots
}

fn base_directory() -> Option<PathBuf> {
    std::env::current_exe()
        .ok()
        .and_then(|exe| exe.parent().map(PathBuf::from))
}