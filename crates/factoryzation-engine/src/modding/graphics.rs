//! [`ModGraphics`] — очередь команд рендера для модов.
//!
//! Движок не знает о GPU: сервис только *накапливает* команды
//! (текстуры, шейдеры, меши, отрисовку), а клиентский рендер-бэкенд
//! забирает их каждый кадр через [`ModGraphics::drain`] и исполняет.
//! Поэтому сервис работает без устройства wgpu и безопасно создаётся
//! до инициализации рендера (`Game::new` → `boot_mods`).
//!
//! Два пространства координат ( [`RenderSpace` ]):
//!
//! - **Screen** — 2D-HUD в пикселях окна, origin top-left, ось Y вниз;
//!   без depth-теста, текстуры — nearest;
//! - **World** — 3D-сцена в мировых координатах, проекция камеры;
//!   depth-test `LessEqual` + запись, linear-сэмплер.
//!
//! Отрисовка сортируется по слою [`DrawSpec::layer`] (стабильная сортировка:
//! равные слои сохраняют порядок постановки в очередь).

use std::cell::{Cell, RefCell};
use std::rc::Rc;

use bytemuck::{Pod, Zeroable};

/// Единый вершинный формат для всей геометрии модов (2D и 3D).
///
/// 36 байт: позиция (3) + UV (2) + цвет вершины (4, premultiply не нужен —
/// альфа-блендинг обычный). `color` умножается на `DrawSpec::color_mul`.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Pod, Zeroable)]
pub struct ModVertex {
    pub position: [f32; 3],
    pub uv: [f32; 2],
    pub color: [f32; 4],
}

impl ModVertex {
    pub fn new(position: [f32; 3], uv: [f32; 2], color: [f32; 4]) -> Self {
        Self {
            position,
            uv,
            color,
        }
    }

    /// Вершина без текстуры (UV = 0, текстурный сэмпл — белый пиксель).
    pub fn colored(position: [f32; 3], color: [f32; 4]) -> Self {
        Self {
            position,
            uv: [0.0, 0.0],
            color,
        }
    }
}

/// Пространство координат отрисовки.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum RenderSpace {
    /// Экранный оверлей: пиксели окна, origin top-left, Y вниз, без depth.
    Screen,
    /// Мировая сцена: координаты мира, проекция камеры, depth-test.
    World,
}

/// Что именно рисовать одной командой [`DrawPayload::Draw`].
#[derive(Clone, Debug)]
pub enum DrawPayload {
    /// Произвольная геометрия (полигоны, квады) — вершины уже в нужном
    /// пространстве координат, рисуются как TriangleList.
    Geometry(Vec<ModVertex>),
    /// Сохранённый меш ([`GraphicsCommand::CreateMesh`]) по имени
    /// (имена scoped: `имя_мода/имя_меша`).
    Mesh(String),
    /// Текст через шрифтовой рендерер движка. Только [`RenderSpace::Screen`]:
    /// `x`/`y` — пиксели (top-left), `size` — размер в пикселях (высота
    /// строки ≈ `size`), рисуется поверх квадов того же кадра.
    Text {
        text: String,
        x: f32,
        y: f32,
        size: f32,
        color: [f32; 4],
    },
}

/// Спецификация одного вызова отрисовки.
#[derive(Clone, Debug)]
pub struct DrawSpec {
    pub space: RenderSpace,
    /// Слой сортировки: больше — позже (поверх). Стабильная сортировка.
    pub layer: i32,
    /// Имя зарегистрированной текстуры (`имя_мода/имя`); `None` — белая.
    pub texture: Option<String>,
    /// Имя зарегистрированного шейдера (`имя_мода/имя`); `None` — встроенный.
    pub shader: Option<String>,
    /// Множитель цвета, умножается на цвета вершин.
    pub color_mul: [f32; 4],
    /// Свободные параметры для кастомного шейдера (передаются в uniform'ы).
    pub params: [f32; 4],
    /// Матрица модели (мировые трансформации меша). Для Screen — обычно
    /// единичная, координаты уже в пикселях.
    pub model: [[f32; 4]; 4],
}

impl Default for DrawSpec {
    fn default() -> Self {
        Self {
            space: RenderSpace::Screen,
            layer: 0,
            texture: None,
            shader: None,
            color_mul: [1.0, 1.0, 1.0, 1.0],
            params: [0.0; 4],
            model: identity_matrix(),
        }
    }
}

impl DrawSpec {
    /// Экранный слой с указанным порядком.
    pub fn screen(layer: i32) -> Self {
        Self {
            space: RenderSpace::Screen,
            layer,
            ..Default::default()
        }
    }

    /// Мировой слой с указанным порядком.
    pub fn world(layer: i32) -> Self {
        Self {
            space: RenderSpace::World,
            layer,
            ..Default::default()
        }
    }

    pub fn with_texture(mut self, texture: impl Into<String>) -> Self {
        self.texture = Some(texture.into());
        self
    }

    pub fn with_shader(mut self, shader: impl Into<String>) -> Self {
        self.shader = Some(shader.into());
        self
    }

    pub fn with_color_mul(mut self, color: [f32; 4]) -> Self {
        self.color_mul = color;
        self
    }

    pub fn with_params(mut self, params: [f32; 4]) -> Self {
        self.params = params;
        self
    }

    pub fn with_model(mut self, model: [[f32; 4]; 4]) -> Self {
        self.model = model;
        self
    }
}

/// Команда, ставимая модом в очередь рендера.
#[derive(Clone, Debug)]
pub enum GraphicsCommand {
    /// Зарегистрировать текстуру RGBA8 (полные данные пикселей).
    RegisterTexture {
        mod_id: String,
        /// Имя внутри мода (scoped-ключ — `mod_id/name`).
        name: String,
        width: u32,
        height: u32,
        /// `width * height * 4` байт, row-major, top-down.
        rgba: Vec<u8>,
    },
    /// Зарегистрировать кастомный шейдер WGSL.
    ///
    /// Контракт шейдера: точки входа `vs_main`/`fs_main`, тот же вершинный
    /// формат `ModVertex` (location 0 = pos: vec3, 1 = uv: vec2, 2 = color:
    /// vec4), group(0) binding(0) — uniform `ModUniforms`, group(1) —
    /// текстура+sampler (как у встроенного шейдера).
    RegisterShader {
        mod_id: String,
        name: String,
        source: String,
    },
    /// Создать сохраняемый меш (индексный).
    CreateMesh {
        mod_id: String,
        name: String,
        vertices: Vec<ModVertex>,
        indices: Vec<u32>,
    },
    /// Удалить сохранённый меш.
    DestroyMesh { mod_id: String, name: String },
    /// Выгрузить все GPU-ресурсы мода (вызывается при `release_mod`).
    ReleaseMod { mod_id: String },
    /// Отрисовать.
    Draw(DrawCommand),
}

/// Одна команда отрисовки.
#[derive(Clone, Debug)]
pub struct DrawCommand {
    pub mod_id: String,
    pub spec: DrawSpec,
    pub payload: DrawPayload,
}

/// Единые uniform-данные одного draw call'а (клиентская сторона, 160 байт;
/// в буфере выравнивается до 256 под dynamic offset).
#[repr(C)]
#[derive(Clone, Copy, Debug, Pod, Zeroable)]
pub struct ModUniforms {
    pub view_proj: [[f32; 4]; 4],
    pub model: [[f32; 4]; 4],
    pub color_mul: [f32; 4],
    pub params: [f32; 4],
}

/// Максимум команд в очереди за кадр (защита от «залипшей» модовой петли).
const DEFAULT_MAX_PENDING: usize = 4096;
/// Максимум текстуры по одной стороне.
pub const MAX_TEXTURE_SIZE: u32 = 4096;
/// Максимум вершин в одной геометрии/меше.
pub const MAX_MESH_VERTICES: usize = 1 << 20;

/// Общая очередь команд рендера модов (одна на процесс, `Rc`-разделяемая).
///
/// Мод получает сервис через [`ModContext::graphics`](super::context::ModContext::graphics)
/// и вызывает convenience-методы (`draw_quad`, `draw_text`, …); игровые
/// цикл/рендер забирают команды через [`ModGraphics::drain`].
pub struct ModGraphics {
    commands: RefCell<Vec<GraphicsCommand>>,
    /// Отсчёт вьюпорта (пиксели) — обновляется клиентом в начале кадра,
    /// чтобы моды могли центрировать элементы (`viewport()`).
    viewport: Cell<(u32, u32)>,
    max_pending: usize,
    /// Счётчик отброшенных команд (лимит исчерпан).
    dropped: Cell<u64>,
}

impl Default for ModGraphics {
    fn default() -> Self {
        Self::new()
    }
}

impl ModGraphics {
    pub fn new() -> Self {
        Self {
            commands: RefCell::new(Vec::new()),
            viewport: Cell::new((1280, 720)),
            max_pending: DEFAULT_MAX_PENDING,
            dropped: Cell::new(0),
        }
    }

    /// Текущий вьюпорт в пикселях (физический размер окна/поверхности).
    pub fn viewport(&self) -> (u32, u32) {
        self.viewport.get()
    }

    /// Установить вьюпорт (вызывается клиентом в начале кадра).
    pub fn set_viewport(&self, width: u32, height: u32) {
        self.viewport.set((width.max(1), height.max(1)));
    }

    /// Количество отброшенных из-за лимита команд.
    pub fn dropped(&self) -> u64 {
        self.dropped.get()
    }

    /// Поставить команду в очередь. `false` — отброшено (лимит или
    /// невалидные данные: слишком большая текстура/геометрия).
    pub fn push(&self, command: GraphicsCommand) -> bool {
        // Валидация габаритов до постановки.
        match &command {
            GraphicsCommand::RegisterTexture { width, height, rgba, .. } => {
                if *width == 0
                    || *height == 0
                    || *width > MAX_TEXTURE_SIZE
                    || *height > MAX_TEXTURE_SIZE
                    || rgba.len() != (*width as usize) * (*height as usize) * 4
                {
                    self.dropped.set(self.dropped.get() + 1);
                    return false;
                }
            }
            GraphicsCommand::CreateMesh { vertices, .. } => {
                if vertices.is_empty() || vertices.len() > MAX_MESH_VERTICES {
                    self.dropped.set(self.dropped.get() + 1);
                    return false;
                }
            }
            GraphicsCommand::Draw(d) => {
                if let DrawPayload::Geometry(v) = &d.payload {
                    if v.is_empty() || v.len() > MAX_MESH_VERTICES {
                        self.dropped.set(self.dropped.get() + 1);
                        return false;
                    }
                }
            }
            _ => {}
        }

        let mut commands = self.commands.borrow_mut();
        if commands.len() >= self.max_pending {
            self.dropped.set(self.dropped.get() + 1);
            return false;
        }
        commands.push(command);
        true
    }

    /// Забрать все накопленные команды (вызывается клиентом раз в кадр).
    pub fn drain(&self) -> Vec<GraphicsCommand> {
        std::mem::take(&mut *self.commands.borrow_mut())
    }

    /// Удалить из очереди все команды мода (вызывается при выгрузке мода
    /// до того, как клиент успел исполнить очереди этого кадра).
    pub fn remove_pending_of(&self, mod_id: &str) {
        self.commands
            .borrow_mut()
            .retain(|c| !command_belongs_to(c, mod_id));
    }

    // ===================== Регистрация ресурсов =====================

    /// Зарегистрировать текстуру RGBA8 (`width*height*4` байт, top-down).
    pub fn register_texture(
        &self,
        mod_id: &str,
        name: &str,
        width: u32,
        height: u32,
        rgba: Vec<u8>,
    ) -> bool {
        self.push(GraphicsCommand::RegisterTexture {
            mod_id: mod_id.to_string(),
            name: name.to_string(),
            width,
            height,
            rgba,
        })
    }

    /// Зарегистрировать кастомный WGSL-шейдер (см. [`GraphicsCommand::RegisterShader`]).
    pub fn register_shader(&self, mod_id: &str, name: &str, source: impl Into<String>) -> bool {
        self.push(GraphicsCommand::RegisterShader {
            mod_id: mod_id.to_string(),
            name: name.to_string(),
            source: source.into(),
        })
    }

    /// Создать сохраняемый индексный меш.
    pub fn create_mesh(
        &self,
        mod_id: &str,
        name: &str,
        vertices: Vec<ModVertex>,
        indices: Vec<u32>,
    ) -> bool {
        self.push(GraphicsCommand::CreateMesh {
            mod_id: mod_id.to_string(),
            name: name.to_string(),
            vertices,
            indices,
        })
    }

    /// Удалить сохраняемый меш.
    pub fn destroy_mesh(&self, mod_id: &str, name: &str) -> bool {
        self.push(GraphicsCommand::DestroyMesh {
            mod_id: mod_id.to_string(),
            name: name.to_string(),
        })
    }

    /// Полная выгрузка ресурсов мода (текстуры/шейдеры/меши/очередь).
    pub fn release_mod(&self, mod_id: &str) {
        self.remove_pending_of(mod_id);
        // Команда идёт последней: клиент сначала вычистит старые ресурсы
        // этого кадра, затем удалит их на GPU.
        let mut commands = self.commands.borrow_mut();
        if commands.len() < self.max_pending {
            commands.push(GraphicsCommand::ReleaseMod {
                mod_id: mod_id.to_string(),
            });
        }
    }

    // ===================== Отличные convenience-методы =====================

    /// Поставить команду отрисовки от имени мода.
    pub fn draw(&self, mod_id: &str, spec: DrawSpec, payload: DrawPayload) -> bool {
        self.push(GraphicsCommand::Draw(DrawCommand {
            mod_id: mod_id.to_string(),
            spec,
            payload,
        }))
    }

    /// Прямоугольник в экранных координатах (пиксели, origin top-left).
    pub fn draw_quad(
        &self,
        mod_id: &str,
        layer: i32,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        color: [f32; 4],
    ) -> bool {
        let spec = DrawSpec::screen(layer);
        self.draw(mod_id, spec, DrawPayload::Geometry(quad_vertices(x, y, w, h, color)))
    }

    /// Текстурированный прямоугольник (UV 0..1 по всей текстуре).
    pub fn draw_textured_quad(
        &self,
        mod_id: &str,
        layer: i32,
        texture: &str,
        x: f32,
        y: f32,
        w: f32,
        h: f32,
        color: [f32; 4],
    ) -> bool {
        let spec = DrawSpec::screen(layer).with_texture(texture);
        self.draw(mod_id, spec, DrawPayload::Geometry(quad_vertices(x, y, w, h, color)))
    }

    /// Выпуклый полигон в экранных координатах (триангуляция веером).
    /// `points` — обход по часовой/против часовой, минимум 3 точки.
    pub fn draw_polygon(
        &self,
        mod_id: &str,
        layer: i32,
        points: &[[f32; 2]],
        color: [f32; 4],
    ) -> bool {
        let geometry = fan_triangulate_2d(points, color);
        if geometry.is_empty() {
            return false;
        }
        self.draw(mod_id, DrawSpec::screen(layer), DrawPayload::Geometry(geometry))
    }

    /// Полигон в мировых координатах (3D, без текстуры).
    pub fn draw_polygon3d(
        &self,
        mod_id: &str,
        layer: i32,
        points: &[[f32; 3]],
        color: [f32; 4],
    ) -> bool {
        let geometry = fan_triangulate_3d(points, color);
        if geometry.is_empty() {
            return false;
        }
        self.draw(mod_id, DrawSpec::world(layer), DrawPayload::Geometry(geometry))
    }

    /// Текст (экран, пиксели top-left). Рисуется поверх квадов мода.
    pub fn draw_text(
        &self,
        mod_id: &str,
        layer: i32,
        text: &str,
        x: f32,
        y: f32,
        size: f32,
        color: [f32; 4],
    ) -> bool {
        if text.is_empty() {
            return false;
        }
        self.draw(
            mod_id,
            DrawSpec::screen(layer),
            DrawPayload::Text {
                text: text.to_string(),
                x,
                y,
                size,
                color,
            },
        )
    }

    /// Сохраняемый меш в мировых координатах.
    pub fn draw_mesh(
        &self,
        mod_id: &str,
        layer: i32,
        mesh: &str,
        model: [[f32; 4]; 4],
        color_mul: [f32; 4],
    ) -> bool {
        let spec = DrawSpec::world(layer)
            .with_model(model)
            .with_color_mul(color_mul);
        self.draw(mod_id, spec, DrawPayload::Mesh(mesh.to_string()))
    }

    /// Полный контроль: своя спецификация + полезная нагрузка.
    pub fn draw_custom(&self, mod_id: &str, spec: DrawSpec, payload: DrawPayload) -> bool {
        self.draw(mod_id, spec, payload)
    }
}

/// Разделяемая ячейка очереди рендера.
pub type SharedModGraphics = Rc<ModGraphics>;

// ===================== Вспомогательные функции =====================

fn command_belongs_to(command: &GraphicsCommand, mod_id: &str) -> bool {
    match command {
        GraphicsCommand::RegisterTexture { mod_id: m, .. }
        | GraphicsCommand::RegisterShader { mod_id: m, .. }
        | GraphicsCommand::CreateMesh { mod_id: m, .. }
        | GraphicsCommand::DestroyMesh { mod_id: m, .. }
        | GraphicsCommand::ReleaseMod { mod_id: m } => m == mod_id,
        GraphicsCommand::Draw(d) => d.mod_id == mod_id,
    }
}

/// Единичная матрица 4×4 (column-major, как у glam/wgpu).
pub fn identity_matrix() -> [[f32; 4]; 4] {
    [
        [1.0, 0.0, 0.0, 0.0],
        [0.0, 1.0, 0.0, 0.0],
        [0.0, 0.0, 1.0, 0.0],
        [0.0, 0.0, 0.0, 1.0],
    ]
}

/// Два треугольника прямоугольника; UV 0..1 (для цветных квадов текстура
/// всё равно сэмплится, но при `texture: None` клиент подставляет белую).
fn quad_vertices(x: f32, y: f32, w: f32, h: f32, color: [f32; 4]) -> Vec<ModVertex> {
    let (x0, y0, x1, y1) = (x, y, x + w, y + h);
    // Экранное пространство: Y вниз; UV — v=0 сверху (текстура top-down).
    let corners = [
        ([x0, y0, 0.0], [0.0, 0.0]),
        ([x1, y0, 0.0], [1.0, 0.0]),
        ([x1, y1, 0.0], [1.0, 1.0]),
        ([x0, y0, 0.0], [0.0, 0.0]),
        ([x1, y1, 0.0], [1.0, 1.0]),
        ([x0, y1, 0.0], [0.0, 1.0]),
    ];
    corners
        .into_iter()
        .map(|(position, uv)| ModVertex::new(position, uv, color))
        .collect()
}

/// Веерная триангуляция выпуклого 2D-полигона.
fn fan_triangulate_2d(points: &[[f32; 2]], color: [f32; 4]) -> Vec<ModVertex> {
    if points.len() < 3 {
        return Vec::new();
    }
    let mut out = Vec::with_capacity((points.len() - 2) * 3);
    for i in 1..points.len() - 1 {
        for p in [points[0], points[i], points[i + 1]] {
            out.push(ModVertex::colored([p[0], p[1], 0.0], color));
        }
    }
    out
}

/// Веерная триангуляция выпуклого 3D-полигона.
fn fan_triangulate_3d(points: &[[f32; 3]], color: [f32; 4]) -> Vec<ModVertex> {
    if points.len() < 3 {
        return Vec::new();
    }
    let mut out = Vec::with_capacity((points.len() - 2) * 3);
    for i in 1..points.len() - 1 {
        for p in [points[0], points[i], points[i + 1]] {
            out.push(ModVertex::colored(p, color));
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    fn graphics() -> ModGraphics {
        ModGraphics::new()
    }

    #[test]
    fn quad_produces_two_triangles() {
        let g = graphics();
        assert!(g.draw_quad("m", 0, 10.0, 20.0, 30.0, 40.0, [1.0; 4]));
        let cmds = g.drain();
        assert_eq!(cmds.len(), 1);
        match &cmds[0] {
            GraphicsCommand::Draw(d) => {
                assert_eq!(d.mod_id, "m");
                assert_eq!(d.spec.space, RenderSpace::Screen);
                match &d.payload {
                    DrawPayload::Geometry(v) => {
                        assert_eq!(v.len(), 6);
                        assert_eq!(v[0].position, [10.0, 20.0, 0.0]);
                        assert_eq!(v[2].position, [40.0, 60.0, 0.0]);
                    }
                    other => panic!("expected geometry, got {other:?}"),
                }
            }
            other => panic!("expected draw, got {other:?}"),
        }
    }

    #[test]
    fn drain_empties_queue() {
        let g = graphics();
        g.draw_quad("m", 0, 0.0, 0.0, 1.0, 1.0, [1.0; 4]);
        assert_eq!(g.drain().len(), 1);
        assert!(g.drain().is_empty());
    }

    #[test]
    fn pending_limit_drops_extra_commands() {
        let g = ModGraphics {
            commands: RefCell::new(Vec::new()),
            viewport: Cell::new((1280, 720)),
            max_pending: 4,
            dropped: Cell::new(0),
        };
        for i in 0..10 {
            g.draw_quad("m", i, 0.0, 0.0, 1.0, 1.0, [1.0; 4]);
        }
        assert_eq!(g.drain().len(), 4);
        assert_eq!(g.dropped(), 6);
    }

    #[test]
    fn invalid_texture_is_rejected() {
        let g = graphics();
        // Размер не совпадает с данными.
        assert!(!g.register_texture("m", "t", 4, 4, vec![0; 8]));
        // Нулевой размер.
        assert!(!g.register_texture("m", "t", 0, 0, Vec::new()));
        // Валидная текстура проходит.
        assert!(g.register_texture("m", "t", 1, 1, vec![255; 4]));
        assert_eq!(g.drain().len(), 1);
    }

    #[test]
    fn release_mod_cleans_pending_and_appends_command() {
        let g = graphics();
        g.draw_quad("a", 0, 0.0, 0.0, 1.0, 1.0, [1.0; 4]);
        g.draw_quad("b", 0, 0.0, 0.0, 1.0, 1.0, [1.0; 4]);
        g.register_texture("a", "t", 1, 1, vec![0; 4]);

        g.release_mod("a");
        let cmds = g.drain();
        // Команды `a` удалены, `b` остался, ReleaseMod — последней.
        assert_eq!(cmds.len(), 2);
        assert!(matches!(&cmds[0], GraphicsCommand::Draw(d) if d.mod_id == "b"));
        assert!(matches!(&cmds[1], GraphicsCommand::ReleaseMod { mod_id } if mod_id == "a"));
    }

    #[test]
    fn polygon_fan_triangulation() {
        let g = graphics();
        // Квад из 4 точек → 2 треугольника = 6 вершин.
        assert!(g.draw_polygon(
            "m",
            1,
            &[[0.0, 0.0], [10.0, 0.0], [10.0, 10.0], [0.0, 10.0]],
            [1.0; 4]
        ));
        // Меньше 3 точек — отклоняется.
        assert!(!g.draw_polygon("m", 1, &[[0.0, 0.0], [1.0, 1.0]], [1.0; 4]));

        let cmds = g.drain();
        match &cmds[0] {
            GraphicsCommand::Draw(d) => match &d.payload {
                DrawPayload::Geometry(v) => assert_eq!(v.len(), 6),
                other => panic!("expected geometry, got {other:?}"),
            },
            other => panic!("expected draw, got {other:?}"),
        }
    }

    #[test]
    fn text_and_mesh_payloads() {
        let g = graphics();
        assert!(g.draw_text("m", 2, "привет", 5.0, 6.0, 16.0, [1.0; 4]));
        assert!(g.draw_mesh("m", 3, "cube", identity_matrix(), [1.0; 4]));
        // Пустой текст отклоняется.
        assert!(!g.draw_text("m", 2, "", 0.0, 0.0, 16.0, [1.0; 4]));

        let cmds = g.drain();
        assert_eq!(cmds.len(), 2);
        match &cmds[0] {
            GraphicsCommand::Draw(d) => {
                assert_eq!(d.spec.layer, 2);
                assert!(matches!(&d.payload, DrawPayload::Text { text, .. } if text == "привет"));
            }
            other => panic!("expected draw, got {other:?}"),
        }
        match &cmds[1] {
            GraphicsCommand::Draw(d) => {
                assert_eq!(d.spec.space, RenderSpace::World);
                assert!(matches!(&d.payload, DrawPayload::Mesh(name) if name == "cube"));
            }
            other => panic!("expected draw, got {other:?}"),
        }
    }

    #[test]
    fn viewport_roundtrip() {
        let g = graphics();
        g.set_viewport(1920, 1080);
        assert_eq!(g.viewport(), (1920, 1080));
        // Нулевой размер не сохраняется.
        g.set_viewport(0, 0);
        assert_eq!(g.viewport(), (1, 1));
    }

    #[test]
    fn vertex_layout_is_pod_36_bytes() {
        assert_eq!(std::mem::size_of::<ModVertex>(), 36);
        assert_eq!(std::mem::size_of::<ModUniforms>(), 160);
    }
}
