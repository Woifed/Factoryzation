//! [`ModGuiRegistry`] — декларативные GUI-панели модов (виджеты + действия).
//!
//! Мод описывает панель как дерево виджетов ([`ModWidget`], serde-JSON) и
//! открывает её; React-интерфейс рендерит дерево, а действия пользователя
//! (клик кнопки, изменение слайдера) возвращаются моду как [`ModGuiAction`].
//!
//! JSON-формат виджетов (тег `type`, snake_case) позволяет описывать панели
//! и из датамодов: файлы `gui/*.json` в папке мода загружаются автоматически
//! (см. [`ModRegistry`](super::registry::ModRegistry)).
//!
//! Панель принадлежит моду (`mod_id` + `panel_id`); выгрузка мода удаляет
//! его панели и накопленные действия.

use std::cell::{Cell, RefCell};
use std::rc::Rc;

use serde::{Deserialize, Serialize};
use serde_json::Value;

/// Виджет панели. Тегирован по `type` (snake_case), например
/// `{"type": "button", "text": "Купить"}`.
///
/// Интерактивные виджеты несут `action` — строковый код события, который
/// мод получит в [`ModGuiAction::action`] вместе с `value`.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum ModWidget {
    /// Горизонтальный ряд детей.
    Row { children: Vec<ModWidget> },
    /// Вертикальная колонка детей.
    Column { children: Vec<ModWidget> },
    /// Статичная надпись.
    Label { text: String },
    /// Кнопка: клик → `value = null`.
    Button {
        text: String,
        action: String,
        #[serde(default)]
        disabled: bool,
    },
    /// Чекбокс: переключение → `value = bool`.
    Checkbox {
        label: String,
        #[serde(default)]
        checked: bool,
        action: String,
    },
    /// Слайдер: изменение → `value = f64`.
    Slider {
        #[serde(default)]
        label: String,
        min: f64,
        max: f64,
        value: f64,
        action: String,
    },
    /// Текстовое поле: ввод завершён (Enter/blur) → `value = string`.
    #[serde(rename = "textfield")]
    TextField {
        #[serde(default)]
        placeholder: String,
        #[serde(default)]
        value: String,
        action: String,
    },
    /// Индикатор прогресса 0..1 (неинтерактивный).
    Progress {
        #[serde(default = "one")]
        value: f64,
        #[serde(default)]
        label: String,
    },
    /// Картинка: URL/путь (например `fz://...`, data-URL, атлас).
    Image {
        src: String,
        #[serde(default)]
        width: Option<u32>,
        #[serde(default)]
        height: Option<u32>,
    },
    /// Отступ.
    Spacer {
        #[serde(default = "default_spacer")]
        size: f32,
    },
}

fn one() -> f64 {
    1.0
}
fn default_spacer() -> f32 {
    8.0
}

/// Панель: заголовок + корневое дерево виджетов.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct ModPanel {
    pub id: String,
    #[serde(default)]
    pub title: String,
    #[serde(default)]
    pub widgets: Vec<ModWidget>,
    /// Ширина панели в px (авто — по содержимому, если `None`).
    #[serde(default)]
    pub width: Option<u32>,
    /// Открыть панель сразу после загрузки `gui/*.json` — удобно для
    /// датамодов без кода. Программно: `ModContext::gui().open(...)`.
    #[serde(default)]
    pub open: bool,
}

impl ModPanel {
    pub fn new(id: impl Into<String>, title: impl Into<String>) -> Self {
        Self {
            id: id.into(),
            title: title.into(),
            widgets: Vec::new(),
            width: None,
            open: false,
        }
    }

    pub fn with_widget(mut self, widget: ModWidget) -> Self {
        self.widgets.push(widget);
        self
    }

    pub fn with_width(mut self, width: u32) -> Self {
        self.width = Some(width);
        self
    }

    /// Сразу открывать панель после регистрации (см. `open`).
    pub fn with_open(mut self) -> Self {
        self.open = true;
        self
    }

    /// Разбирает JSON: один объект панели или массив панелей.
    pub fn parse_list(json: &str) -> Result<Vec<ModPanel>, serde_json::Error> {
        let value: Value = serde_json::from_str(json)?;
        match value {
            Value::Array(items) => items
                .into_iter()
                .map(serde_json::from_value)
                .collect::<Result<Vec<_>, _>>(),
            other => Ok(vec![serde_json::from_value(other)?]),
        }
    }
}

/// Действие пользователя с панелью мода.
#[derive(Clone, Debug, PartialEq)]
pub struct ModGuiAction {
    pub mod_id: String,
    pub panel: String,
    /// Код события из `action` виджета.
    pub action: String,
    /// `null` (кнопка), bool, number или string.
    pub value: Value,
}

/// Панель вместе с принадлежащим модом.
#[derive(Clone, Debug)]
struct PanelEntry {
    mod_id: String,
    panel: ModPanel,
}

/// Реестр GUI-панелей модов.
///
/// Общая ячейка (`Rc<ModGuiRegistry>`), разделяемая контекстами модов,
/// реестром и клиентским UI-слоем. Модификации помечают `dirty`-флаг,
/// чтобы клиент знал, когда снапшот для React изменился.
pub struct ModGuiRegistry {
    panels: RefCell<Vec<PanelEntry>>,
    /// Открытые панели в порядке открытия: `(mod_id, panel_id)`.
    open: RefCell<Vec<(String, String)>>,
    /// Действия, накопленные и ещё не забранные модами.
    actions: RefCell<Vec<ModGuiAction>>,
    /// Флаг «что-то изменилось» (клиент ставит UI в dirty).
    dirty: Cell<bool>,
}

impl Default for ModGuiRegistry {
    fn default() -> Self {
        Self::new()
    }
}

impl ModGuiRegistry {
    pub fn new() -> Self {
        Self {
            panels: RefCell::new(Vec::new()),
            open: RefCell::new(Vec::new()),
            actions: RefCell::new(Vec::new()),
            dirty: Cell::new(true),
        }
    }

    /// Забрать флаг изменений (сброс при чтении).
    pub fn take_dirty(&self) -> bool {
        let was = self.dirty.get();
        self.dirty.set(false);
        was
    }

    pub fn mark_dirty(&self) {
        self.dirty.set(true);
    }

    // ===================== Панели =====================

    /// Зарегистрировать/заменить панель мода (по `panel.id`).
    pub fn upsert(&self, mod_id: &str, panel: ModPanel) {
        let mut panels = self.panels.borrow_mut();
        match panels
            .iter_mut()
            .find(|e| e.mod_id == mod_id && e.panel.id == panel.id)
        {
            Some(entry) => entry.panel = panel,
            None => panels.push(PanelEntry {
                mod_id: mod_id.to_string(),
                panel,
            }),
        }
        drop(panels);
        self.dirty.set(true);
    }

    /// Удалить все панели мода (закрытые и открытые).
    pub fn remove_mod(&self, mod_id: &str) {
        self.panels
            .borrow_mut()
            .retain(|e| e.mod_id != mod_id);
        self.open
            .borrow_mut()
            .retain(|(m, _)| m != mod_id);
        self.actions
            .borrow_mut()
            .retain(|a| a.mod_id != mod_id);
        self.dirty.set(true);
    }

    /// Открыть панель (по умолчанию — в конце списка открытых).
    pub fn open(&self, mod_id: &str, panel_id: &str) -> bool {
        if !self.has_panel(mod_id, panel_id) {
            return false;
        }
        let mut open = self.open.borrow_mut();
        let key = (mod_id.to_string(), panel_id.to_string());
        if !open.contains(&key) {
            open.push(key);
            drop(open);
            self.dirty.set(true);
        }
        true
    }

    /// Закрыть панель (не удаляя определение).
    pub fn close(&self, mod_id: &str, panel_id: &str) {
        let before = self.open.borrow().len();
        self.open
            .borrow_mut()
            .retain(|(m, p)| !(m == mod_id && p == panel_id));
        if self.open.borrow().len() != before {
            self.dirty.set(true);
        }
    }

    /// Закрыть все панели мода.
    pub fn close_mod(&self, mod_id: &str) {
        let before = self.open.borrow().len();
        self.open.borrow_mut().retain(|(m, _)| m != mod_id);
        if self.open.borrow().len() != before {
            self.dirty.set(true);
        }
    }

    /// Есть ли хоть одна открытая панель (переключение UI-режима).
    pub fn any_open(&self) -> bool {
        !self.open.borrow().is_empty()
    }

    /// Закрыть все открытые панели (все моды). Используется Escape в режиме
    /// `UiMode::ModGui`: закрытие последней панели само возвращает Playing.
    pub fn close_all(&self) {
        let before = self.open.borrow().len();
        self.open.borrow_mut().clear();
        if before != 0 {
            self.dirty.set(true);
        }
    }

    pub fn has_panel(&self, mod_id: &str, panel_id: &str) -> bool {
        self.panels
            .borrow()
            .iter()
            .any(|e| e.mod_id == mod_id && e.panel.id == panel_id)
    }

    /// Определение панели (для проверки/сериализации).
    pub fn panel(&self, mod_id: &str, panel_id: &str) -> Option<ModPanel> {
        self.panels
            .borrow()
            .iter()
            .find(|e| e.mod_id == mod_id && e.panel.id == panel_id)
            .map(|e| e.panel.clone())
    }

    // ===================== Действия =====================

    /// Записать действие от пользователя (вызывается клиентским UI-слоем).
    /// `false` — панель не найдена/не открыта, действие проигнорировано.
    pub fn push_action(
        &self,
        mod_id: &str,
        panel_id: &str,
        action: &str,
        value: Value,
    ) -> bool {
        if !self
            .open
            .borrow()
            .iter()
            .any(|(m, p)| m == mod_id && p == panel_id)
        {
            return false;
        }
        self.actions.borrow_mut().push(ModGuiAction {
            mod_id: mod_id.to_string(),
            panel: panel_id.to_string(),
            action: action.to_string(),
            value,
        });
        self.dirty.set(true);
        true
    }

    /// Забрать действия, адресованные моду.
    pub fn drain_actions(&self, mod_id: &str) -> Vec<ModGuiAction> {
        let mut all = self.actions.borrow_mut();
        let mut mine = Vec::new();
        let mut rest = Vec::new();
        for a in all.drain(..) {
            if a.mod_id == mod_id {
                mine.push(a);
            } else {
                rest.push(a);
            }
        }
        *all = rest;
        mine
    }

    // ===================== Снапшот для React =====================

    /// JSON открытых панелей: `[{mod, id, title, width, widgets}, ...]`.
    /// Порядок — порядок открытия; внутри — порядок регистрации.
    pub fn snapshot(&self) -> Value {
        let panels = self.panels.borrow();
        let open = self.open.borrow();
        let items: Vec<Value> = open
            .iter()
            .filter_map(|(m, p)| {
                panels
                    .iter()
                    .find(|e| &e.mod_id == m && &e.panel.id == p)
                    .and_then(|e| {
                        let mut value = serde_json::to_value(&e.panel).ok()?;
                        if let Value::Object(obj) = &mut value {
                            obj.insert("mod".to_string(), Value::String(e.mod_id.clone()));
                        }
                        Some(value)
                    })
            })
            .collect();
        Value::Array(items)
    }
}

/// Разделяемая ячейка реестра GUI.
pub type SharedModGui = Rc<ModGuiRegistry>;

#[cfg(test)]
mod tests {
    use super::*;

    fn panel_button() -> ModPanel {
        ModPanel::new("main", "Магазин").with_widget(ModWidget::Button {
            text: "Купить".into(),
            action: "buy".into(),
            disabled: false,
        })
    }

    #[test]
    fn upsert_open_close_lifecycle() {
        let gui = ModGuiRegistry::new();
        gui.upsert("mod-a", panel_button());

        // Открытие незарегистрированной панели невозможно.
        assert!(!gui.open("mod-a", "ghost"));
        assert!(!gui.any_open());

        assert!(gui.open("mod-a", "main"));
        assert!(gui.any_open());
        // Повторное открытие не дублируется.
        assert!(gui.open("mod-a", "main"));
        assert_eq!(gui.open.borrow().len(), 1);

        gui.close("mod-a", "main");
        assert!(!gui.any_open());
        // Определение панели остаётся.
        assert!(gui.has_panel("mod-a", "main"));
    }

    #[test]
    fn actions_are_scoped_per_mod() {
        let gui = ModGuiRegistry::new();
        gui.upsert("mod-a", panel_button());
        gui.upsert("mod-b", panel_button());
        gui.open("mod-a", "main");
        gui.open("mod-b", "main");

        assert!(gui.push_action("mod-a", "main", "buy", Value::Null));
        // Действие для закрытой/неуществующей панели отклоняется.
        assert!(!gui.push_action("mod-a", "nope", "buy", Value::Null));

        let a = gui.drain_actions("mod-a");
        assert_eq!(a.len(), 1);
        assert_eq!(a[0].action, "buy");
        assert!(gui.drain_actions("mod-a").is_empty());
        // Действия мода B не утекли в A.
        assert!(gui.drain_actions("mod-b").is_empty());
    }

    #[test]
    fn remove_mod_clears_everything() {
        let gui = ModGuiRegistry::new();
        gui.upsert("mod-a", panel_button());
        gui.open("mod-a", "main");
        gui.push_action("mod-a", "main", "buy", Value::Bool(true));

        gui.remove_mod("mod-a");
        assert!(!gui.any_open());
        assert!(!gui.has_panel("mod-a", "main"));
        assert!(gui.drain_actions("mod-a").is_empty());
    }

    #[test]
    fn snapshot_lists_open_panels_in_order() {
        let gui = ModGuiRegistry::new();
        gui.upsert("mod-a", ModPanel::new("p1", "Первая"));
        gui.upsert("mod-b", ModPanel::new("p2", "Вторая"));
        gui.upsert("mod-a", ModPanel::new("p3", "Третья"));

        // Открыты не все панели и не в порядке регистрации.
        assert!(gui.open("mod-b", "p2"));
        assert!(gui.open("mod-a", "p3"));

        let snap = gui.snapshot();
        let arr = snap.as_array().expect("array");
        assert_eq!(arr.len(), 2);
        assert_eq!(arr[0]["id"], "p2");
        assert_eq!(arr[0]["mod"], "mod-b");
        assert_eq!(arr[1]["id"], "p3");
        assert_eq!(arr[1]["mod"], "mod-a");
    }

    #[test]
    fn dirty_flag_is_taken_once() {
        let gui = ModGuiRegistry::new();
        assert!(gui.take_dirty());
        assert!(!gui.take_dirty());
        gui.upsert("m", panel_button());
        assert!(gui.take_dirty());
    }

    #[test]
    fn widget_json_roundtrip() {
        let json = r#"{"id":"p","title":"T","widgets":[
            {"type":"column","children":[
                {"type":"label","text":"Привет"},
                {"type":"checkbox","label":"God mode","checked":true,"action":"god"},
                {"type":"slider","label":"Speed","min":0,"max":10,"value":5.5,"action":"speed"},
                {"type":"textfield","placeholder":"IP","value":"","action":"ip"},
                {"type":"progress","value":0.25,"label":"HP"},
                {"type":"image","src":"fz://tex/icon.png","width":32,"height":32},
                {"type":"spacer","size":4}
            ]}
        ]}"#;
        let panels = ModPanel::parse_list(json).expect("parse");
        assert_eq!(panels.len(), 1);
        assert_eq!(panels[0].widgets.len(), 1);
        // Обратная сериализация стабильна.
        let back = serde_json::to_string(&panels[0]).expect("ser");
        let again: ModPanel = serde_json::from_str(&back).expect("de");
        assert_eq!(again, panels[0]);
        // Неизвестный тип виджета — ошибка (ранняя диагностика для авторов).
        assert!(
            ModPanel::parse_list(r#"{"id":"p","widgets":[{"type":"wat"}]}"#).is_err()
        );
    }

    #[test]
    fn panel_accepts_single_object_or_array() {
        let single = r#"{"id":"p","title":"T"}"#;
        assert_eq!(ModPanel::parse_list(single).expect("single").len(), 1);
        let arr = r#"[{"id":"a"},{"id":"b"}]"#;
        assert_eq!(ModPanel::parse_list(arr).expect("array").len(), 2);
        assert!(ModPanel::parse_list("not json").is_err());
    }
}
