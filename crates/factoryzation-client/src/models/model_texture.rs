use factoryzation_engine::rendering::ModelTextureRegistry;

use super::bb_model_data::BbModelData;

/// Откуда брать текстуру bbmodel-модели.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ModelTextureChoice<'a> {
    External(&'a str),
    Embedded(&'a [u8]),
    None,
}

/// Выбирает источник текстуры.
///
/// Встроенные PNG-данные (`source`) приоритетнее внешнего `path`: путь в
/// bbmodel часто оказывается устаревшим абсолютным путём с машины автора.
/// Если встроенной текстуры нет, используется внешний путь; реестр сам
/// безопасно откатится на fallback-текстуру, если файл не найдётся.
pub fn choose_model_texture(model: &BbModelData) -> ModelTextureChoice<'_> {
    if let Some(data) = model.texture_data.as_deref() {
        if !data.is_empty() {
            return ModelTextureChoice::Embedded(data);
        }
    }

    if model.has_external_texture {
        if let Some(path) = model.texture_file_path.as_deref() {
            if !path.is_empty() {
                return ModelTextureChoice::External(path);
            }
        }
    }

    ModelTextureChoice::None
}

/// Регистрирует текстуру модели в общем реестре и возвращает имя, под которым
/// её нужно запрашивать у `ModelTextureRegistry` / хранить в рендерере.
pub fn register_model_texture(registry: &ModelTextureRegistry, model: &BbModelData) -> String {
    let width = model.texture_width.max(0) as u32;
    let height = model.texture_height.max(0) as u32;

    match choose_model_texture(model) {
        ModelTextureChoice::External(path) => {
            registry.register_texture(path, path, width, height);
            path.to_string()
        }
        ModelTextureChoice::Embedded(data) => {
            let name = model.name.clone();
            registry.register_texture_data(&name, data.to_vec(), width, height);
            name
        }
        ModelTextureChoice::None => model.name.clone(),
    }
}
