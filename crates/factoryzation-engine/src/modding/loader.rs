//! Загрузчик модов: сбор встроенных модов + сканирование дисковых
//! каталогов (`mod.json`, при необходимости — динамическая библиотека).
//!
//! Загрузчик ничего не знает о конкретной игре — он принимает готовые
//! объекты [`Mod`] и папки для сканирования, а [`ModLoader::boot`]
//! собирает из них [`ModRegistry`] с пройденным жизненным циклом.

use std::path::{Path, PathBuf};

use super::api::{DataMod, Mod};
use super::graphics::SharedModGraphics;
use super::gui::SharedModGui;
use super::manifest::{ModError, ModManifest};
use super::registry::ModRegistry;

/// Имя файла манифеста дискового мода.
pub const MOD_MANIFEST_FILE: &str = "mod.json";

/// Точка входа динамического мода: экспортируемая из `.dll`/`.so` функция
/// `fz_mod_create`, возвращающая `Box<dyn Mod>` в виде сырых указателей.
///
/// Мод пишется как обычный Rust-крейт с `crate-type = ["cdylib"]`:
///
/// ```rust,ignore
/// #[no_mangle]
/// pub extern "C" fn fz_mod_create() -> *mut dyn factoryzation_engine::modding::Mod {
///     Box::into_raw(Box::new(MyMod::new()))
/// }
/// ```
///
/// Код мода и хост обязаны собираться одним тулчейном Rust (ABI объектов
/// нестабилен между версиями компилятора).
#[allow(improper_ctypes_definitions)] // dyn-объекты не имеют C-эквивалента — это осознанный контракт
pub type ModCreateFn = extern "C" fn() -> *mut dyn Mod;

/// Символ, который ищет загрузчик в динамической библиотеке мода.
pub const MOD_CREATE_SYMBOL: &[u8] = b"fz_mod_create";

/// Собирает моды воедино: встроенные (программно) + дисковые (каталоги).
#[derive(Default)]
pub struct ModLoader {
    builtins: Vec<Box<dyn Mod>>,
    roots: Vec<PathBuf>,
    /// Сервисы рендера/GUI — подключаются в реестр до жизненного цикла.
    graphics: Option<SharedModGraphics>,
    gui: Option<SharedModGui>,
}

impl ModLoader {
    pub fn new() -> Self {
        Self::default()
    }

    /// Подключает сервисы рендера/GUI, которые моды получат в контекстах
    /// при `load`/`init` (вызывать до [`ModLoader::boot`]).
    pub fn with_services(&mut self, graphics: SharedModGraphics, gui: SharedModGui) -> &mut Self {
        self.graphics = Some(graphics);
        self.gui = Some(gui);
        self
    }

    /// Регистрирует встроенный мод (например — саму игру).
    pub fn register(&mut self, module: impl Mod + 'static) {
        self.builtins.push(Box::new(module));
    }

    /// То же для мода, уже упакованного в `Box<dyn Mod>`.
    pub fn register_boxed(&mut self, module: Box<dyn Mod>) {
        self.builtins.push(module);
    }

    /// Добавляет каталог для сканирования дисковых модов.
    /// Несуществующий каталог пропускается молча.
    pub fn add_search_root(&mut self, dir: impl Into<PathBuf>) {
        let dir = dir.into();
        if !self.roots.contains(&dir) {
            self.roots.push(dir);
        }
    }

    /// Каталоги, которые будут сканироваться.
    pub fn search_roots(&self) -> &[PathBuf] {
        &self.roots
    }

    /// Загружает все моды и проходит жизненный цикл до `Initialized`.
    ///
    /// Фатальны: дубликаты id, неизвестные зависимости, циклы, а также
    /// ошибки *встроенных* модов. Ошибки дисковых модов накапливаются
    /// в [`ModRegistry::errors`] — такие моды помечаются `Failed`,
    /// а игра продолжает работу без них.
    pub fn boot(self) -> Result<ModRegistry, ModError> {
        let Self {
            builtins,
            roots,
            graphics,
            gui,
        } = self;
        let mut registry = ModRegistry::new();
        // Сервисы — до load_all: моды получают их в контекстах при load/init.
        if let (Some(graphics), Some(gui)) = (graphics, gui) {
            registry.set_services(graphics, gui);
        }

        for module in builtins {
            registry.push(module, None, None, true)?;
        }

        for root in &roots {
            Self::scan_root(root, &mut registry);
        }

        registry.load_all()?;
        registry.init_all()?;
        Ok(registry)
    }

    /// Сканирует один каталог: каждая подпапка с `mod.json` — мод.
    fn scan_root(root: &Path, registry: &mut ModRegistry) {
        let Ok(entries) = std::fs::read_dir(root) else {
            return;
        };
        let mut dirs: Vec<PathBuf> = entries
            .flatten()
            .map(|e| e.path())
            .filter(|p| p.is_dir())
            .collect();
        dirs.sort();

        for dir in dirs {
            let manifest_path = dir.join(MOD_MANIFEST_FILE);
            if !manifest_path.is_file() {
                continue;
            }
            let manifest = match ModManifest::load_file(&manifest_path) {
                Ok(m) => m,
                Err(err) => {
                    eprintln!("[Mods] skipping {}: {err}", dir.display());
                    continue;
                }
            };
            let display = dir.display().to_string();
            // Манифест из кода динамического мода должен совпадать с
            // `mod.json` папки по id и стороне: от side зависит сетевая
            // сверка, а источник истины — файл, который читает загрузчик.
            if let Some(entry) = manifest.entry.clone() {
                let lib_path = dir.join(entry);
                let (module, library) = match Self::load_dynamic_mod(&lib_path) {
                    Ok(v) => v,
                    Err(err) => {
                        eprintln!("[Mods] skipping {display}: {err}");
                        continue;
                    }
                };
                if module.manifest().id != manifest.id {
                    eprintln!(
                        "[Mods] skipping {display}: manifest id mismatch: mod.json says '{}', code says '{}'",
                        manifest.id,
                        module.manifest().id
                    );
                    continue;
                }
                if module.manifest().side != manifest.side {
                    eprintln!(
                        "[Mods] skipping {display}: manifest side mismatch: mod.json says '{}', code says '{}'",
                        manifest.side,
                        module.manifest().side
                    );
                    continue;
                }
                if let Err(err) = registry.push(module, Some(dir), Some(library), false) {
                    eprintln!("[Mods] skipping {display}: {err}");
                }
            } else {
                // Датамод: только манифест и ресурсы.
                if let Err(err) = registry.push(
                    Box::new(DataMod::new(manifest, dir.clone())),
                    Some(dir),
                    None,
                    false,
                ) {
                    eprintln!("[Mods] skipping {display}: {err}");
                }
            }
        }
    }

    /// Загружает `cdylib` мода и создаёт из него `Box<dyn Mod>`.
    ///
    /// # Безопасность
    /// Вызываем `fz_mod_create`: символ должен существовать и возвращать
    /// валидный указатель, созданный `Box::into_raw` тем же тулчейном
    /// (контракт документирован в [`ModCreateFn`]). Возвращённая
    /// библиотека хранится рядом с объектом мода и выгружается только
    /// после уничтожения мода.
    fn load_dynamic_mod(
        lib_path: &Path,
    ) -> Result<(Box<dyn Mod>, libloading::Library), ModError> {
        let library = unsafe { libloading::Library::new(lib_path) }.map_err(|e| {
            ModError::new(format!("cannot load {}: {e}", lib_path.display()))
        })?;
        let create = unsafe { library.get::<ModCreateFn>(MOD_CREATE_SYMBOL) }.map_err(|e| {
            ModError::new(format!(
                "symbol '{}' not found in {}: {e}",
                std::str::from_utf8(MOD_CREATE_SYMBOL).unwrap_or("?"),
                lib_path.display()
            ))
        })?;
        let raw = create();
        if raw.is_null() {
            return Err(ModError::new(format!(
                "fz_mod_create returned null in {}",
                lib_path.display()
            )));
        }
        // SAFETY: null-проверка выше; `Box::from_raw` снимает владение,
        // освобождение пойдёт до выгрузки библиотеки (порядок полей
        // `LoadedMod`: module → library).
        let module = unsafe { Box::from_raw(raw) };
        Ok((module, library))
    }
}

#[cfg(test)]
mod tests {
    use std::cell::RefCell;
    use std::rc::Rc;

    use super::super::api::Mod;
    use super::super::manifest::{ModError, ModId, ModManifest};
    use super::*;

    struct EchoMod {
        manifest: ModManifest,
        log: Rc<RefCell<Vec<String>>>,
    }

    impl Mod for EchoMod {
        fn manifest(&self) -> &ModManifest {
            &self.manifest
        }

        fn init(&mut self, ctx: &mut super::super::context::ModContext) -> Result<(), ModError> {
            self.log.borrow_mut().push(ctx.id().to_string());
            Ok(())
        }

        fn as_any(&self) -> &dyn std::any::Any {
            self
        }

        fn as_any_mut(&mut self) -> &mut dyn std::any::Any {
            self
        }
    }

    /// Временный каталог для теста (внутри системного temp).
    fn temp_dir(tag: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!(
            "fz-modloader-{tag}-{}-{}",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_nanos())
                .unwrap_or(0)
        ));
        std::fs::create_dir_all(&dir).expect("temp dir");
        dir
    }

    #[test]
    fn discovers_disk_data_mods_and_boots() {
        let root = temp_dir("discover");
        let mod_dir = root.join("hello-mod");
        std::fs::create_dir_all(&mod_dir).expect("mod dir");
        std::fs::write(
            mod_dir.join(MOD_MANIFEST_FILE),
            r#"{"id":"hello-mod","name":"Hello","version":"0.2.0"}"#,
        )
        .expect("manifest");

        let log = Rc::new(RefCell::new(Vec::new()));
        let mut loader = ModLoader::new();
        loader.register(EchoMod {
            manifest: ModManifest::new("host", "Host", "1"),
            log: log.clone(),
        });
        loader.add_search_root(&root);

        let registry = loader.boot().expect("boot");
        // Журнал ведёт только EchoMod; датамод просто проходит цикл.
        assert_eq!(log.borrow().as_slice(), &["host".to_string()]);
        assert_eq!(registry.list().len(), 2);
        assert_eq!(
            registry.state(&ModId::new("hello-mod")),
            Some(super::super::registry::ModState::Initialized)
        );
        assert!(registry.errors().is_empty(), "{:?}", registry.errors());

        // Ресурсы датамода резолвятся относительно его папки.
        std::fs::write(mod_dir.join("data.txt"), "hi").expect("resource");
        let id = ModId::new("hello-mod");
        let module = registry.get_typed::<DataMod>(&id).expect("data mod");
        let root_path = module.root().to_path_buf();
        let ctx = super::super::context::ModContext::new(
            id,
            Some(root_path),
            registry.scheduler(),
            registry.event_bus(),
        );
        let resolved = ctx.resource_path("data.txt").expect("resolve");
        assert!(resolved.ends_with("data.txt"));
    }

    #[test]
    fn broken_manifest_is_skipped_not_fatal() {
        let root = temp_dir("broken");
        let bad = root.join("bad-mod");
        std::fs::create_dir_all(&bad).expect("mod dir");
        std::fs::write(bad.join(MOD_MANIFEST_FILE), "{not json").expect("manifest");
        let good = root.join("good-mod");
        std::fs::create_dir_all(&good).expect("mod dir");
        std::fs::write(
            good.join(MOD_MANIFEST_FILE),
            r#"{"id":"good-mod","name":"Good","version":"1"}"#,
        )
        .expect("manifest");

        let mut loader = ModLoader::new();
        loader.add_search_root(&root);
        let registry = loader.boot().expect("boot — плохой мод пропущен");
        assert_eq!(registry.list().len(), 1);
        assert_eq!(registry.list()[0].id, "good-mod");
    }

    #[test]
    fn missing_search_root_is_fine() {
        let mut loader = ModLoader::new();
        loader.add_search_root(std::env::temp_dir().join("definitely-not-existing-mods-dir"));
        let registry = loader.boot().expect("boot");
        assert!(registry.list().is_empty());
    }
}
