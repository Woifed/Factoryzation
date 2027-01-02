# Factoryzation — TODO (Rust)

## Рендеринг / шейдеры

- [x] **Шейдер ослепления (afterimage / sun exposure)** — на экране появляются треугольные артефакты (лучи-«бабочка»). Проверить `afterimage_shader.rs` / `afterimage_renderer.rs` и `sun_shader.rs`.
- [x] **Шейдер выброшенных блоков (dropped blocks)** — вместо кубов рисуется огромный разноцветный треугольник (искажённые вершины/UV/матрица). Проверить `dropped_item_batch_renderer.rs` и `mesh_builder.rs` (`append_box_verts`, `bake_model_matrix`).
- [x] **Шейдер падающего дерева (falling tree / falling blocks)** — аналогичные искажённые/треугольные артефакты при падении дерева. Проверить `falling_block_renderer.rs` и `mesh_builder.rs`.
- [ ] **LOD-чанки: вода, трава и земля** — вода в LOD выглядит как синие блоки вместо воды (в LOD-меше теряется цвет блока, по которому шейдер определяет воду), блоки травы без цвета, а земля на поверхности заменяет траву (доминантный блок супер-ячейки выбирает землю вместо травы). Проверить `chunk_mesher.rs` (LOD-ветка, `color = Vec3::ONE`) и `world_generator.rs::generate_lod_chunk`.
- [ ] **3D-модели: оружие и копья** — починить отображение 3D-моделей (оружие, копья, bbmodel-рендер). Проверить `models/` (bbmodel, weapon/tracer/item-рендеры) и привязку матриц/UV.
- [ ] **Правильный код** — починить warnings из cargo build.

