# Factoryzation — TODO List

## Системные (Infrastructure)

- [x] Многопоточная генерация мешей чанков (фоновый `Thread` + `ConcurrentQueue`)
- [x] Выгрузка чанков (чанки выгружаются за пределами `RenderDistance + 2`)
- [ ] ECS архитектура (директория `Ecs/` пуста)
- [ ] Загрузка/сохранение мира (персистентность)

## Рендеринг

- [x] Загрузить все 7 текстур в атлас (grassblocktop, grassblockside, leaves, logtop)
- [x] Ambient Occlusion в `ChunkMesher.cs` (вычисляется по 3 соседям на вершину)
- [x] Прозрачность воды (alpha 0.7 для водных блоков)
- [ ] Анимация поверхности воды

## Игрок

- [x] Система добычи блоков с учётом `MiningTime` (прогресс-бар + деление на `ToolSpeedMultiplier`)
- [x] Инвентарь / хотбар для выбора блока (1-9, колёсико мыши, 9 слотов)
- [x] Убрать мёртвый код: `_miningProgress`, `_miningTarget`, `_lastGroundPosition`
- [ ] Комбат-броня — определена в `ArmorType`, но поведение не реализовано

## Мир

- [ ] Деревья, пересекающие границы чанков (сейчас обрезаются)
- [ ] Расширенные биомы (сейчас только beach по sea level)
- [ ] Фабричные механики (ConveyorBelt, Assembler, FactoryBlock — сейчас просто кубы)

## Блоки

- [x] Исправить текстуры Grass блока (top=grassblocktop, side=grassblockside, bottom=dirt)
- [x] Исправить Leaves: `IsTransparent=true`, `IsSolid=false`
- [ ] Логика взаимодействия для фабричных блоков

## Производительность

- [ ] ~~Убрать повторный вызов `SetupVertexAttribPointers()` на каждый чанк в кадре~~ (невозможно — каждый чанк имеет свой VBO)
- [ ] Greedy meshing для уменьшения количества вершин

## Мелочи

- [x] Мышь-чувствительность берётся из `Camera.Sensitivity` (было захардкожено 0.08f)
- [x] Обработка ошибок загрузки текстур (fallback на stone.png)
