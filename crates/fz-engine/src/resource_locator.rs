use std::path::PathBuf;

pub struct ResourceLocator;

impl ResourceLocator {
    pub fn try_resolve(relative_path: &str) -> Option<PathBuf> {
        let base = base_directory()?;

        let candidate = base.join(relative_path);
        if candidate.is_file() {
            return Some(candidate);
        }

        let project_dir = base.join("../../..");
        let candidate = project_dir.join(relative_path);
        if candidate.is_file() {
            return Some(candidate);
        }

        None
    }

    pub fn resolve(relative_path: &str) -> PathBuf {
        Self::try_resolve(relative_path).unwrap_or_else(|| panic!("Resource not found: {relative_path}"))
    }

    pub fn exists(relative_path: &str) -> bool {
        Self::try_resolve(relative_path).is_some()
    }
}

fn base_directory() -> Option<PathBuf> {
    std::env::current_exe()
        .ok()
        .and_then(|exe| exe.parent().map(PathBuf::from))
}