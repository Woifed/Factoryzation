# Каталог модов

Движок сканирует папку `mods/` во всех ресурсных корнях (рядом с `fz-client.exe`,
в `dist-rust/`, в текущей рабочей директории). Каждая подпапка с файлом `mod.json`
— это мод.

## Формат `mod.json`

```json
{
  "id": "example-mod",
  "name": "Example Mod",
  "version": "1.0.0",
  "description": "Описание мода",
  "author": "someone",
  "dependencies": ["factoryzation"],
  "entry": "example_mod.dll",
  "side": "global"
}
```

| Поле           | Обязательно | Назначение                                              |
|----------------|-------------|---------------------------------------------------------|
| `id`           | да          | Идентификатор `[a-z][a-z0-9-]*`, уникален в реестре     |
| `name`         | да          | Человекочитаемое имя                                   |
| `version`      | да          | Версия мода                                             |
| `description`  | нет         | Описание                                                |
| `author`       | нет         | Автор                                                   |
| `dependencies` | нет         | Список id модов; загружаются раньше зависимых           |
| `entry`        | нет         | Файл динамической библиотеки мода (`.dll`/`.so`)        |
| `ui`           | нет         | Путь к UI-скрипту (JS) в WebView относительно корня мода, например `ui/main.js` |
| `side`         | нет         | Сторона в мультиплеере: `client`/`server`/`global` (по умолчанию `global`) |

## Виды модов

1. **Датамод** (без `entry`) — только манифест и ресурсы. Ресурсы мода
   доступны через `ModContext::resource_path("...")` и резолвятся из папки
   мода, затем из `mods/<id>/...`, затем из общих ресурсов игры.
2. **Динамический мод** (с `entry`) — `cdylib`, экспортирующий функцию
   `fz_mod_create`:

   ```rust,ignore
   #[no_mangle]
   pub extern "C" fn fz_mod_create() -> *mut dyn factoryzation_engine::modding::Mod {
       Box::into_raw(Box::new(MyMod::new()))
   }
   ```

   Модуль и хост собираются одним тулчейном Rust. Ошибка загрузки или
   инициализации дискового мода не роняет игру: мод помечается `Failed`,
   причина пишется в лог (`[Mods] skipped: ...`).
3. **Встроенный мод** — регистрируется программно. Игра является таким
   модом: `factoryzation-game` реализует трейт `Mod` (имя — «Базовый
   мод», id `factoryzation`) и регистрируется в `ModLoader` клиентом.
   Другая игра на движке заменяет его собственным базовым модом.

## Стороны модов (мультиплеер)

Поле `side` определяет роль мода в сеансе и правила подключения:

| Сторона  | Код            | Поведение в мультиплеере                                          |
|----------|----------------|-------------------------------------------------------------------|
| `client` | шейдеры, ресурсы рендера | Хосту не нужен; игрок подключается с этим модом или без него |
| `server` | генерация мира, симуляция на хосте | Игроки подключаются **без** него: мир сеется хостом и приходит по сети |
| `global` | новые блоки/предметы, должны быть одинаковыми у всех | Игрок **не может** подключиться, если набор `id@version` не совпал с набором хоста |

Правила сверки (сетевое рукопожатие):

- При подключении клиент отправляет хосту список **глобальных** модов
  (`ModRegistry::global_mod_list`, отсортирован по id) первым пакетом
  (`ModList`, тип 26) — до выдачи сетевого id.
- Хост сравнивает его со своим (`verify_global_mods`): несовпадение по
  составу или версии → отказ (`ModReject`, тип 27) с текстом причины,
  клиент возвращается в меню со статусом `Mods mismatch: ...`.
- `client`- и `server`-моды в сверке не участвуют: клиентские шейдеры не
  влияют на мир, а генерация выполняется только на хосте.
- Упавшие (`Failed`) глобальные моды тоже участвуют в сверке: важно
  совпадение *установленных* модов, а не их состояние на машине.

## Жизненный цикл

`load` → `init` (регистрация ECS-систем и подписок) → `tick` (каждый кадр) →
`shutdown` (в обратном порядке загрузки). Зависимости всегда отрабатывают
раньше зависимых модов; системы модов исполняются над `hecs::World` общим
планировщиком движка после ядроигровых систем в стадии `Update`.

## Рендер модов (`ModContext::graphics`)

Очередь команд `ModGraphics` (CPU, без GPU-зависимостей): мод складывает
команды в `tick`, клиент забирает их в начале кадра и исполняет на wgpu.
Сервис доступен уже в `load` — GPU-ресурсы заводит клиент, когда появится
рендер.

```rust,ignore
let g = ctx.graphics();
// Текстура RGBA8 (пиксели сверху вниз) → ключ вида "имя" (Scoped именуется
// как "<mod_id>/<name>" автоматически).
g.register_texture("icon", 16, 16, &pixels);
// Квад в экранных координатах (пиксели, начало — левый верхний угол).
g.draw_quad(x, y, w, h, /*rgba*/ [1.0, 0.5, 0.2, 0.8]);
// Текстурированный кадр/полигон.
g.textured_quad("icon", x, y, w, h);
g.polygon(&[[x1, y1, r, gg, b, a], /* ... */]);      // 2D, экранные px
g.polygon3d(&[[x, y, z, u, v, r, gg, b, a], /* ... */]); // 3D в мире
g.text("Привет", x, y, 18.0, [1.0, 1.0, 1.0, 1.0]);  // только Screen
```

- `RenderSpace::Screen` — пиксели, Y вниз, без depth, nearest-сэмплер.
- `RenderSpace::World` — 3D-геометрия в surface-pass'е: depth-test
  `LessEqual` + запись, view-projection камеры, linear-сэмплер.
- `layer` — стабильная сортировка внутри пространства (больше — выше).
- `model`/`color_mul`/`params` — матрица вида/цвет/параметры для шейдера.

### Сохраняемые меши

```rust,ignore
g.create_mesh("cube", &vertices, &indices); // ModVertex: pos3 + uv2 + color4
g.draw_mesh("cube");                        // индексная отрисовка
g.destroy_mesh("cube");
```

### Свои шейдеры (WGSL)

```rust,ignore
g.register_shader("glow", include_str!("glow.wgsl"));
g.shader("glow"); // включить кастомный шейдер для следующих draw-команд
```

Контракт шейдера:

- точки входа `vs_main` и `fs_main`;
- тот же вершинный формат: `@location(0) vec3 position`,
  `@location(1) vec2 uv`, `@location(2) vec4 color`;
- `@group(0) @binding(0)` — uniform `ModUniforms`
  (`mat4 view_proj`, `mat4 model`, `vec4 color_mul`, `vec4 params`);
- `@group(1)` — `texture_2d` (`binding 0`) + `sampler` (`binding 1`).

Невалидный WGSL или пайплайн отклоняется с ошибкой в лог
(`[ModRender] shader ... rejected`), draw-call молча пропускается. Ресурсы
мода (`release_mod`) освобождаются при его выгрузке.

## GUI-панели модов (`ModContext::gui`)

Панели описываются декларативно: JSON в `<корень мода>/gui/*.json`
(загружается автоматически после `load`) или программно через
`ModContext::gui()`.

```json
{
  "id": "main",
  "title": "Настройки мода",
  "width": 340,
  "open": true,
  "widgets": [
    { "type": "label", "text": "Привет из мода!" },
    { "type": "button", "text": "Нажми", "action": "hello" },
    { "type": "slider", "label": "Скорость", "min": 0, "max": 10,
      "value": 5, "action": "speed" },
    { "type": "checkbox", "label": "Включено", "checked": true,
      "action": "toggle" },
    { "type": "row", "children": [
      { "type": "textfield", "placeholder": "Имя", "action": "name" },
      { "type": "progress", "value": 0.7 }
    ]},
    { "type": "image", "src": "ui/icon.png", "width": 32, "height": 32 }
  ]
}
```

Виджеты: `row`, `column`, `label`, `button`, `checkbox`, `slider`,
`textfield`, `progress`, `image`, `spacer`. `image.src` относительный —
отдаётся по `/mod/<id>/<path>`.

Действия пользователя возвращаются моду через
`ModContext::gui().drain_actions("<mod_id>")` →
`ModGuiAction { panel, action, value }`. Закрытие панели (крестик/Escape)
через `gui.close(id, panel)`; `gui.open(id)` / `gui.close_all()` —
программно. Открытие первой панели переводит игру в оверлей `ModGui`
(ввод уходит в WebView, Escape закрывает все панели).

### UI-скрипты модов (опциональный JS)

Манифест может указать скрипт для WebView:

```json
{ "id": "example-mod", "ui": "ui/main.js" }
```

Скрипт подгружается React-интерфейсом один раз и может регистрировать
собственные виджеты панелей:

```js
window.FZ.registerComponent('gauge', ({ widget, panel, emit }) => {
  // emit(action, value) → IPC "mod_gui_action" → drain_actions мода
  return React.createElement('div', null, 'Значение: ' + widget.value);
});
```

Неизвестные типы виджетов без регистрации игнорируются. Все ресурсы мода
доступны по URL вида `/mod/<id>/<путь>` (защита от path traversal: путь
канонизируется и сверяется с корнем мода).
