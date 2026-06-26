# Animation Debug Log

## 26.06.2026 (v13) — Bone-local approach (elements in bone space)

### Корневая причина
Формула `T(-O)*R*T(O)` (pivot formula) **принципиально неправильная** для анимации с position keyframes в иерархических цепочках костей.

Проблема: когда position keyframe сдвигает origin, pivot-формула вращает модель-space элементы вокруг сдвинутого origin. Но элементы **не двигаются** вместе с костью — children's элементы оказываются в неправильных позициях.

### Решение: Bone-local approach
- Элементы хранятся в **bone-local** пространстве: `elem.From/BoneOrigin`
- Rest pose: `R * T(localPos)` (row-vector эквивалент Java `T*R`)
- Animation: `S * R * T(localPos)` (row-vector эквивалент Java `T*R*S`)
- `localPos = (bone.Origin - parentOrigin) / 16`
- parent chaining: `world = local * parentWorld` (уже корректно для row vectors)

### Изменения
- `BbModelMesh.Build`: элементы конвертируются в bone-local пространство `(elem.From - bone.Origin)`
- `ComputeRestPoseWorldTransforms`: `boneOriginInv * R * boneOriginMat` → `R * T(localPos)`
- `ApplyAnimation`: `boneOriginInv * S * R * boneOriginMat` → `S * R * T(animatedOriginLocal)`

### Прогноз
Без позиционного сдвига кости: rest и anim совпадают (даже лучше — нет pivot-артефактов).
С позиционным сдвигом: кость корректно перемещается, children следуют за parent, нет неверных трансляций.

---

## 26.06.2026 (v12) — Единая pivot-формула для rest и animation

### Корневая причина
Rest pose и animation использовали **разные** матричные формулы, что делало их несовместимыми:

| Формула | Rest pose | Animation (v11) |
|---------|-----------|-----------------|
| Формула | `T(-O) * R * T(O)` | `T(pos_local) * R * S` |
| Пространство | Model space (pivot) | Bone-local |
| Результат | Вращение вокруг pivot | Трансляция + вращение |

При отсутствии keyframes у кости动画公式 должна давать **тот же** результат, что и rest pose. Но `T(O_local) * R ≠ T(-O_model) * R * T(O_model)` — это принципиально разные матрицы.

### Доказательство из debug log
Для leftarm (origin=[6,-2,-2], rot=[-90,0,0], parent=Hands):
- **Rest pose**: `T(-0.375, 0.125, 0.125) * R(-90) * T(0.375, -0.125, -0.125)` = pivot around O
- **Animation (v11)**: `T(0.375, -0.125, -0.125) * R(-94.83) * S(1)` = translate then rotate

Даже при `R_anim = R_rest` и `pos = 0`, эти формулы дают **разные** матрицы.

Дополнительно: System.Numerics `Vector3.Transform` использует **row-vector** соглашение (`v * M`), а Java reference — **column-vector** (`M * v`). Порядок умножения матриц должен быть зеркальным.

### Что изменено (BbAnimationPlayer.cs)

#### ApplyAnimation — pivot formula для animation
```csharp
// Было (v11 — bone-local, несовместимо с rest pose):
Vector3 restOriginLocal = bone.Origin * (1f / 16f);
if (bone.ParentUuid != null)
{
    var parentBone = FindBone(bone.ParentUuid);
    if (parentBone != null)
        restOriginLocal -= parentBone.Origin * (1f / 16f);
}
Vector3 animatedOriginLocal = restOriginLocal + positionOffset;
Matrix4x4 worldTransform = animOriginMat * scaleMatrix * rotMatrix;

// Стало (единая pivot-формула, совпадает с rest pose):
Vector3 positionOffsetBB = delta.PositionDelta ?? Vector3.Zero;
Vector3 animatedOriginModel = (bone.Origin + positionOffsetBB) * (1f / 16f);
var animOriginMat = Matrix4x4.CreateTranslation(animatedOriginModel);
var animOriginInv = Matrix4x4.CreateTranslation(-animatedOriginModel);
Matrix4x4 worldTransform = animOriginInv * scaleMatrix * rotMatrix * animOriginMat;
```

#### Ключевые отличия от v11:
1. **Убран bone-local**: positionOffset больше не вычитает parentOrigin
2. **PositionOffset в BB units**: `(bone.Origin + positionOffsetBB) / 16` — model-space origin с анимационным смещением
3. **Pivot formula**: `T(-O) * S * R * T(O)` — вращение вокруг animated origin в model space
4. **Row-vector порядок**: `T(-O) * S * R * T(O)` для System.Numerics row-vector (v * M)
5. **Совместимость с rest pose**: при posOffset=0 и rotDelta=0, формула совпадает с rest pose (кроме scale)

### Как это работает
1. **Position keyframe** смещает bone origin в model space: `O_animated = O_rest + offset`
2. **Pivot rotation** вращает элементы вокруг animated origin: `T(-O_a) * R * T(O_a)`
3. **Parent chain** `local * parentWorld` — child трансформ применяется первым, затем parent (row-vector)
4. **Элементы** остаются в model space (без конвертации) — pivot formula корректно работает с model-space координатами

### Что НЕ изменено
- Rest pose: `T(-O) * R * T(O)` — без изменений ✓
- Rotation keyframes: additive (rest + delta) ✓
- Parent chaining: `worldTransform * parentWorld` (row-vector) ✓
- Euler order: ZYX (CreateFromEulerDegrees) ✓
- Elements: model space (без конвертации в bone-local) ✓

### Статус
- Сборка проходит, ошибок 0, предупреждений 0
- Единая pivot-формула для rest и animation
- Элементы в model space (без изменений)
- **Нужен тест визуально**

---

## 26.06.2026 (v11) — Полный переход на bone-local space (Java reference approach)

### Проблема
Руки "летают" в воздухе при анимации. Формула `T(-O)*R*T(O)` не обрабатывает position keyframes корректно. При движении bone origin, элементы не следуют за ними.

### Корневая причина
Текущий код хранил элементы в MODEL SPACE и использовал pivot-формулу `T(-O)*R*T(O)`. Но эта формула:
1. Поворачивает вокруг pivot, но НЕ транслирует bone при изменении origin
2. Не соответствует Java reference library, которая использует `T(pos)*R*S` с bone-local элементами

### Решение: Переход на Java reference approach

#### 1. Элементы в bone-local space (BbModelMesh.cs)
```csharp
// Было (model space):
Vector3 from = elem.From * Scale;
Vector3 to = elem.To * Scale;

// Стало (bone-local, relative to parent origin):
Vector3 parentOriginBB = Vector3.Zero;
if (!string.IsNullOrEmpty(elem.ParentBoneUuid))
{
    var parentBone = bones.FirstOrDefault(b => b.Uuid == elem.ParentBoneUuid);
    if (parentBone != null)
        parentOriginBB = parentBone.Origin;
}
Vector3 from = (elem.From - parentOriginBB) * Scale;
Vector3 to = (elem.To - parentOriginBB) * Scale;
```

#### 2. Rest pose: `T(origin_local) * R` (BbAnimationPlayer.cs)
```csharp
// Было (pivot formula):
Matrix4x4 worldTransform = boneOriginInv * restLocal[bone.Uuid] * boneOriginMatrix;

// Стало (local position + rotation):
Vector3 boneOrigin = bone.Origin * (1f / 16f);
if (bone.ParentUuid != null)
{
    var parentBone = FindBone(bone.ParentUuid);
    if (parentBone != null)
        boneOrigin -= parentBone.Origin * (1f / 16f);
}
Matrix4x4 worldTransform = Matrix4x4.CreateTranslation(boneOrigin) * restLocal[bone.Uuid];
```

#### 3. Animation: `T(pos) * R * S` (BbAnimationPlayer.cs)
```csharp
// Было (pivot formula):
Matrix4x4 worldTransform = animOriginInv * scaleMatrix * rotMatrix * animOriginMat;

// Стало (Java reference style):
Vector3 restOriginLocal = bone.Origin * (1f / 16f);
if (bone.ParentUuid != null)
{
    var parentBone = FindBone(bone.ParentUuid);
    if (parentBone != null)
        restOriginLocal -= parentBone.Origin * (1f / 16f);
}
Vector3 animatedOriginLocal = restOriginLocal + positionOffset;
Matrix4x4 worldTransform = Matrix4x4.CreateTranslation(animatedOriginLocal) * scaleMatrix * rotMatrix;
```

### Как это работает
1. **Elements**: хранятся относительно parent bone origin (bone-local space)
2. **Rest pose**: `T(origin_local) * R` — позиционирует bone в parent coordinate system
3. **Animation**: `T(origin_local + posOffset) * R * S` — position keyframe смещает bone
4. **Parent chain**: `local * parent_world` — стандартный hierarchical transform

### Связь с Java reference
- `BbModelImporter.postProcess()`: `element.from.sub(parent.origin)` — конвертация в bone-local
- `BbModelImporter.createBones()`: `localPos = origin - parentOrigin` — local position
- `BbModelImporter.poses()`: `T(localPos) * R * S` — bone transform

### Что НЕ изменено
- Rotation keyframes — additive (rest + delta) ✓
- Position keyframes — offset от rest origin ✓
- Parent chaining — `local * parent_world` ✓
- Euler order — ZYX (CreateFromEulerDegrees) ✓

### Статус
- Сборка проходит, ошибок 0
- Элементы в bone-local space
- Bone transforms = `T(pos) * R * S`
- **Нужен тест визуально**

---

## 26.06.2026 (v10) — Pivot formula fix + rotation回到additive

### Проблема
Руки "летают" сверху вниз. Pivot formula для bone-трансформ была перевернута: `T(-O)*R*T(O)` вместо `T(O)*R*T(-O)`.

### Доказательство
Для origin `O = [0.375, -0.125, -0.125]` с `R_x(-90°)`:
- **Старая формула** `T(-O)*R*T(O)`: origin-тока смещается на `[0, 0, 0.25]` (8 BB units!)
- **Правильная формула** `T(O)*R*T(-O)`: origin-тока **сохраняется** ✓

При rest pose ошибка незаметна (малые rotations). При анимации Hands `[-83,-61,-49]` ошибка экспоненциально растёт.

### Почему v5 не помогло
V5 тестировал pivot И parent chaining **ПО ОТДЕЛЬНОСТИ**. Parent chaining `local*parent` — **правильный** для column-major (Three.js делает то же самое: `child.matrixWorld = child.matrix * parent.matrixWorld`). Нужно было менять ТОЛЬКО pivot.

### Что изменено

#### 1. Pivot formula в ComputeRestPoseWorldTransforms
```csharp
// Было:
Matrix4x4 worldTransform = boneOriginInv * restLocal[bone.Uuid] * boneOriginMatrix;

// Стало:
Matrix4x4 worldTransform = boneOriginMatrix * restLocal[bone.Uuid] * boneOriginInv;
```

#### 2. Pivot formula в ApplyAnimation
```csharp
// Было:
Matrix4x4 worldTransform = animOriginInv * scaleMatrix * rotMatrix * animOriginMat;

// Стало:
Matrix4x4 worldTransform = animOriginMat * scaleMatrix * rotMatrix * animOriginInv;
```

#### 3. RotationDelta nullable (BbAnimationPlayer.cs:158)
```csharp
// Было:
var animDeltas = new Dictionary<string, (Vector3 RotationDelta, Vector3? PositionDelta, Vector3 Scale)>();
animDeltas[bone.Uuid] = (Vector3.Zero, null, Vector3.One);

// Стало:
var animDeltas = new Dictionary<string, (Vector3? RotationDelta, Vector3? PositionDelta, Vector3 Scale)>();
animDeltas[bone.Uuid] = (null, null, Vector3.One);
```

#### 4. Rotation — additive (возврат на v8 подход)
```csharp
// Было (v9 absolute):
Vector3 animatedRotation = delta.RotationDelta ?? bone.Rotation;

// Стало:
Vector3 animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);
```
Rotation keyframes = **delta от rest** (reference library: `triple.getMiddle().add(node.transform().rotation())`).

### Что НЕ изменено
- Parent chaining `worldTransform * parentWorld` — **правильный** (column-major)
- `BbModelMesh.RotateVertex` — уже использует `T(O)*R*T(-O)` ✓
- Position keyframes — additive ✓

### Статус
- Сборка проходит, ошибок 0
- Pivot formula исправлена в обоих местах
- Rotation — additive (rest + delta)
- **Нужен тест визуально**

---

## 26.06.2026 (v9) — Rotation keyframe = absolute, не additive

### Проблема
Руки "летают" сверху вниз головой. rest rotation leftarm/rightarm = `[-90, 0, 0]`. При аддитивном подходе (v8) keyframe value `[-85, 0, 0]` давал `[-175, 0, 0]` — руки отлетали на 85° от rest.

### Причина
В Blockbench `rotation_global: false` — keyframe rotation это **абсолютный** rotation кости, НЕ delta от rest. Position keyframes — offset (additive), rotation — абсолютное значение.

Аддитивный подход (v8) складывал rest + keyframe, что давало двойное начисление rest rotation.

### Что изменено

#### 1. RotationDelta → nullable (BbAnimationPlayer.cs:158)
```csharp
// Было:
var animDeltas = new Dictionary<string, (Vector3 RotationDelta, Vector3? PositionDelta, Vector3 Scale)>();
animDeltas[bone.Uuid] = (Vector3.Zero, null, Vector3.One);

// Стало:
var animDeltas = new Dictionary<string, (Vector3? RotationDelta, Vector3? PositionDelta, Vector3 Scale)>();
animDeltas[bone.Uuid] = (null, null, Vector3.One);
```

#### 2. Absolute rotation вместо additive (BbAnimationPlayer.cs:219)
```csharp
// Было (v8):
Vector3 animatedRotation = bone.Rotation + delta.RotationDelta;

// Стало:
Vector3 animatedRotation = delta.RotationDelta ?? bone.Rotation;
```

**Логика:** Если есть keyframes — используем keyframe value как абсолютный rotation. Если нет keyframes — оставляем rest rotation.

### Статус
- Сборка проходит, ошибок нет
- Position keyframes — оставлены как additive (rest + offset), корректно
- Rotation keyframes — теперь absolute (replacement)

---

## 26.06.2026 (v8) — Аддитивная анимация (reference library approach)

### Источник
Сравнение с `blockbench-import-library-main` (Java, Minecraft mod). Ключевые файлы:
- `BbModelImporter.java:300-329` — `poses()` метод: анимационные значения **прибавляются** к rest-pose
- `Sampler.java:60-80` — интерполяция keyframe каналов (position/rotation/scale)

### Что изменено

#### 1. Аддитивная ротация (BbAnimationPlayer.cs:219)
```csharp
// Было (v6):
animRotations[boneUuid] = value;           // заменяла rest rotation

// Стало:
delta.RotationDelta = value;               // храним как delta
...
Vector3 animatedRotation = bone.Rotation + delta.RotationDelta;  // прибавляем к rest
```

**Почему:** В Blockbench `rotation_global: false` означает, что keyframe rotation — это смещение от rest pose. Reference library: `triple.getMiddle().add(node.transform().rotation())`.

#### 2. Аддитивная позиция (BbAnimationPlayer.cs:214-217)
```csharp
// Было (v7):
Vector3 animatedOrigin = animPositions[bone.Uuid].HasValue
    ? animPositions[bone.Uuid]!.Value * (1f / 16f)   // заменяла origin
    : boneOrigin;

// Стало:
Vector3 animatedOrigin = delta.PositionDelta.HasValue
    ? restOrigin + delta.PositionDelta.Value * (1f / 16f)  // прибавляем к rest origin
    : restOrigin;
```

**Почему:** Reference library: `triple.getLeft().div(16).add(origin)` — position keyframe это offset от rest origin.

#### 3. Порядок вращения — ОТКАТ
Попытка заменить ZYX на XYZ (как в Blockbench `Utils.createQuaternion`) **сломала rest-pose** статической модели. Откачено.

**Причина:** `CreateFromEulerDegrees` используется и для rest-pose (`ComputeRestPoseWorldTransforms`), и для анимации, и для element-вращений в `BuildCube`. Rest-pose зависит от текущего ZYX порядка. Менять порядок можно только если перевести rest-pose вычисления на ту же систему, что и reference library (`translate(origin).rotate(quaternion)` вместо `originInv * R * origin`).

### Статус (ОТКАТЕНО в v9)
- Аддитивная ротация — **ОТКАТЕНА**, заменена на absolute
- Аддитивная позиция — **оставлена**
- Порядок вращения — **откат** на исходный ZYX
- Сборка проходит, rest-pose корректен

---

## 26.06.2026 (v7) — Замена position offset на absolute (BbAnimationPlayer.cs:213-215)

### Изменение
`BbAnimationPlayer.cs` ApplyAnimation, строки 213-215:
```csharp
// Было:
Vector3 positionOffset = animPositions[bone.Uuid].HasValue
    ? animPositions[bone.Uuid]!.Value * (1f / 16f)
    : Vector3.Zero;
Vector3 animatedOrigin = boneOrigin + positionOffset;

// Стало:
Vector3 animatedOrigin = animPositions[bone.Uuid].HasValue
    ? animPositions[bone.Uuid]!.Value * (1f / 16f)
    : boneOrigin;
```

**Результат:** визуально ничего не изменилось.

---

## 26.06.2026 (v6) — Замена rotation `+=` на `=`

### Изменение
`BbAnimationPlayer.cs` ApplyAnimation, строка 199:
```csharp
// Было:
animRotations[boneUuid] += value;
// Стало:
animRotations[boneUuid] = value;
```

**Результат:** визуально ничего не изменилось. Ключевые значения rotation в Blockbench — это абсолютные углы, не смещения от rest pose. Оператор `=` семантически правильный.

---

## 26.06.2026 (v5) — Исправление origin order и parent multiplication order

### Что пробовал

#### Исправление 1: Порядок T(origin) и T(-origin) в матрице мира кости
Заменил `boneOriginInv * R * boneOriginMatrix` на `boneOriginMatrix * R * boneOriginInv` в обоих местах:
- `ComputeRestPoseWorldTransforms` (строка 99)
- `ApplyAnimation` (строка 224)

**Результат:** сломало вид БЕЗ анимации. Модель отображается неправильно.

#### Исправление 2: Порядок умножения local * parent → parent * local
Заменил `worldTransform = worldTransform * parentWorld` на `worldTransform = parentWorld * worldTransform` в обоих местах.

**Результат:** тоже сломало вид.

### Вывод
Оба изменения откачены. Текущий код идентичен v4.

Текущая матрица `T(-origin) * R * T(origin)` с `local * parent` порядком — это то, что даёт ПРАВИЛЬНЫЙ вид без анимации. Значит, эта формула корректна для текущей системы координат модели (вершины хранятся в пространстве, где эта формула даёт корректный rest pose).

Вероятно, `from`/`to` в Blockbench хранятся НЕ в model space, а в bone-local space (относительно bone origin, до применения bone rotation). Тогда `T(-origin) * R * T(origin)` — это правильная формула для bone-local → model space transform.

### Статус: откатил оба изменения обратно на v4

---

## 26.06.2026 (v4) — Попытки исправления анимаций

### Что пробовал

#### Попытка 1: rotation `+=` → `=` (BbAnimationPlayer.cs:199)
- **Результат:** ничего не изменилось
- **Статус:** откатил обратно на `+=`

#### Попытка 2: delta transform в ApplyAnimation (BbModelMesh.cs)
Заменил `v.Position = Vector3.Transform(v.Position, boneWorld)` на:
```csharp
Matrix4x4.Invert(boneRestWorld, out var invRest);
Matrix4x4 delta = invRest * boneWorld;
v.Position = Vector3.Transform(v.Position, delta);
```
- **Результат:** без анимации модель сломалась (вершины сдвигались)
- **Статус:** откатил обратно к `boneWorld`

### Текущее состояние
Код идентичен v3. Ничего не изменено.

### Что известно
- `ApplyAnimation` в `BbModelMesh` применяет `boneWorld` (animated world transform) к model-space вершинам элементов
- Элементы в bbmodel хранят `from`/`to` в model space
- Вероятно проблема в том, как вычисляется `boneWorld` или в том, как вершины привязаны к костям (`ParentBoneUuid`)

### Данные mp5_bb.bbmodel

- **Формат:** Bedrock (format_version 5.0)
- **193 элемента**, 19 аниматоров (18 костей + 1 effect), 9 анимаций
- **Анимации:** idle (2.5s), hide (0.25s), take (0.54s), idle_shoot (0.17s), aim_shoot (0.17s), run (0.5s), inspection (8s), reload (2.5s), aim (4s)
- **rotation_global: false** для ВСЕХ аниматоров
- **Иерархия костей:**
  ```
  d9613d14 (Hands) [0,0,0]
    ec950625 (leftarm) [6,-2,-2] rot[-90,0,0]
      be620a69 (mp5) [6,5,-1] rot[90,0,90]
    b16ac93d (rightarm) [-6,-2,-2] rot[-90,0,0]
      7c58fde4 (Mag2) [-6.25,8.5,1] rot[90,12.5,90]
  df2ae0ad (mp2) [-3,-22,21]
  ```

### Файлы
- `Factoryzation.Core/Models/BbAnimationPlayer.cs` — rotation `+=` (v3), без изменений
- `Factoryzation.Core/Models/BbModelMesh.cs` — `boneWorld` применяется напрямую (без изменений)
- `Factoryzation.Core/Models/BbModelLoader.cs` — без изменений
- `Factoryzation.Core/Models/BbModelData.cs` — без изменений
- `Factoryzation.Core/Models/WeaponRenderer.cs` — без изменений

---

## 26.06.2026 (v3) — Исправление rotation keyframes

### rotation `=` → `+=`

Старый код заменял rest rotation на keyframe value. Новый код прибавляет keyframe value к rest rotation. Это сделано потому что rotation keyframe values в Blockbench (`rotation_global: false`) — это смещения от rest pose.

### Позиция keyframes (v2 fix) работает корректно

Position keyframes — это offset от rest origin:
- `animPositions[boneUuid] = value` → offset хранится как есть
- `animatedOrigin = boneOrigin + positionOffset` → rest + offset

---

## 26.06.2026 (v2) — Исправление анимаций Blockbench

### Исправленные баги

#### 1. Position keyframes treated as absolute координаты (BbAnimationPlayer.cs:213-216)

**Было:**
```csharp
Vector3 animatedOrigin = animPositions[bone.Uuid].HasValue
    ? animPositions[bone.Uuid]!.Value * (1f / 16f)
    : boneOrigin;
```

**Стало:**
```csharp
Vector3 positionOffset = animPositions[bone.Uuid].HasValue
    ? animPositions[bone.Uuid]!.Value * (1f / 16f)
    : Vector3.Zero;
Vector3 animatedOrigin = boneOrigin + positionOffset;
```

**Проблема:** В Blockbench position keyframe — это offset от bone origin, а не абсолютная позиция.

#### 2. Step interpolation не обрабатывалась (BbAnimationPlayer.cs:286-289)

**Добавлено:**
```csharp
if (prev.Interpolation == "step")
{
    return a;
}
```

**Проблема:** Blockbench поддерживает `"step"` interpolation (мгновенное переключение без интерполяции), но код обрабатывал только `"linear"` и `"catmullrom"`.

---

## 26.06.2026 (v14) — Расследование: анимация перевёрнута вверх ногами

### Симптом
Rest pose (без анимации) выглядит **правильно**. При воспроизведении любой анимации (idle, shoot, reload) модель отображается **перевёрнутой вверх ногами**, но motion quality (качество движения) — **идеальное**. Относительные движения костей корректны, но общая ориентация модели не та.

### Что проверено

#### 1. Порядок Эйлера CreateFromEulerDegrees
Текущий порядок: `Rx * Ry * Rz` (XYZ intrinsic, row-vector).

**Тест:** замена на `Rz * Ry * Rx` — **сломало ВСЁ** (rest pose + анимация). Вывод: порядок `Rx * Ry * Rz` **корректен**.

#### 2. Семантика keyframe значений поворота (абсолютные vs дельты)
Текущая формула (BbAnimationPlayer.cs:251):
```csharp
Vector3 animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);
```

**Тест:** замена на `delta.RotationDelta ?? bone.Rotation` (использовать keyframe как абсолютное значение) — **сломало поворот**. Вывод: keyframe значения для поворота — это **дельты от rest pose**, сложение корректно.

#### 3. Анализ данных из mp5_bb.bbmodel

**Иерархия костей (outliner):**
```
Hands (uuid=d9613d14) — origin=[0,0,0], rotation=[0,0,0], parent=none
  └── leftarm (uuid=ec950625) — origin=[6,-2,-2], rotation=[-90,0,0], parent=none*
       └── mp5 (uuid=be620a69) — origin=[6,5,-1], rotation=[90,0,90], parent=none*
```
*Все кости имеют `parent=none` в JSON groups, но иерархия задаётся через outliner.

**Анимация idle (anim 0, length=2.5s, loop):**
| Кость | Rest Rot | Keyframe Rot (t=0) | Animated Rot (rest+delta) |
|-------|----------|---------------------|---------------------------|
| Hands | (0,0,0) | (-83.05,-61.03,-49.13) | (-83.05,-61.03,-49.13) |
| leftarm | (-90,0,0) | (-4.84,7.55,-1.95) | (-94.84,7.55,-1.95) |
| mp5 | (90,0,90) | (0,0,0) | (90,0,90) |

**Ключевые world transform M44 (позиция в мире):**
- Hands: (0.604, 0.759, -0.473)
- leftarm: (0.572, 0.497, -0.007)
- mp5: (0.274, 0.183, -0.096)

#### 4. Анализ матричной цепочки

Формула rest pose: `worldTransform = R * T * parentWorld`
Формула animation: `worldTransform = S * R * T * parentWorld`

Обе используют row-vector convention (`v * M`), parent chaining через `worldTransform * parentWorld`. Математика **идентична** при S=I и delta=0.

#### 5. Upload в OpenGL

`_gl.UniformMatrix4(_modelLoc, 1, false, ...)` — `transpose=false`.

System.Numerics хранит матрицы row-major. При `transpose=false` OpenGL читает их как column-major, effectively транспонируя: `M_gl = M_cpu^T`.

**Проверено:** цепочка `P_gl * V_gl * M_gl * v = P_cpu^T * V_cpu^T * M_cpu^T * v` математически эквивалентна row-vector `v * M_cpu * V_cpu * P_cpu` — транспонирование **корректно** компенсируется.

### Что НЕ проверено (потенциальные причины)

1. **Weapon offset** (`ModelOffset`) — какие значения передаются? Если Rotation содержит не零 значения, это может переворачивать модель.
2. **View matrix** — как создаётся? Есть ли Y-flip в projection matrix?
3. **Камера** — какой Y-height? Возможно weapon offset калиброван под другой camera setup.
4. **Face winding / нормали** — отключено ли `CullFace` (да, отключено). Но нормали в шейдере вычисляются через `mat3(transpose(inverse(uModel)))` — если model matrix содержит reflection, нормали будут инвертированы.

### Выводы

- Порядок Эйлера `Rx * Ry * Rz` **корректен**
- Формула `bone.Rotation + delta.RotationDelta` **корректна** (дельты, не абсолютные)
- Формула bone world transform `S * R * T * parentWorld` **корректна**
- Матричный pipeline (System.Numerics → OpenGL transpose) **корректен**
- **Корневая причина перевёрнутой модели НЕ найдена** в коде анимации

### Следующие шаги
- Добавить debug вывод weapon offset значений и view/projection матриц
- Проверить, что `weaponOffset.Rotation` не содержит переворачивающих значений
- Сравнить матрицу model из WeaponRenderer с ожидаемой

---

## 26.06.2026 (v15) — Тест weapon offset rotation

### Тесты
Меняли `WeaponRenderer.ModelOffset.Rotation` для MP5 и наблюдали результат:

| Rotation | Результат |
|----------|-----------|
| `(0, 0, 0)` | Модель перевёрнута вверх ногами (оригинальный баг) |
| `(180, 0, 0)` | Руки смотрят **вверх** |
| `(90, 0, 90)` | Ствол смотрит **вниз** |
| `(90, -45, 90)` | Ствол смотрит **примерно в правильном направлении** |

### Наблюдения

1. **Нужен significant offset** — модель требует `(90, -45, 90)` чтобы выглядеть правильно во время анимации. Это не малая коррекция, а полный поворот модели.

2. **Rest pose корректен с `(0, 0, 0)`** — без анимации модель выглядит правильно. Проблема возникает ТОЛЬКО при воспроизведении анимации.

3. **Формулы rest и animation математически идентичны** при S=I и delta=0, но визуально дают разный результат. Это указывает на то, что:
   - Либо rest pose formula `R * T(localPos)` **некорректна**, но выглядит правильно "случайно" (модель симметрична / малые углы)
   - Либо animation formula имеет systematic offset

4. **Ключевая гипотеза:** Formula `R * T(localPos)` — это **НЕ** pivot-around-origin формула. Это bone-local approach: `v * R * T` = `(v * R) + t`. Но в Blockbench rest pose вычисляется как `T(origin) * R(rotation)` (pivot formula `T(-O) * R * T(O)` в model space). Текущий rest pose formula `R * T(localPos)` даёт правильный результат для КОНКРЕТНОЙ модели, но не является общей формулой.

5. **Корневая проблема:** При анимации, formula `S * R * T(localPos)` применяет bone-local rotation к вершинам, которые уже в bone-local space. Но вершины в `BbModelMesh.Build` конвертируются в bone-local пространство **относительно parent bone origin** (`elem.From - parentOriginBB`), а `T(localPos)` использует `bone.Origin - parentOrigin.Origin`. Эти два offset'а **могут не совпадать**, если элементы привязаны не к тому bone, что указан в `ParentBoneUuid`.

### Откат
Все изменения weapon offset откачены обратно на `Rotation = Vector3.Zero`.

### Следующие шаги
- **Проверить:** правильно ли `ParentBoneUuid` элементов совпадает с иерархией костей из outliner
- **Проверить:** совпадает ли `elem.From - parentOriginBB` с ожидаемым bone-local space для данной иерархии
- **Сравнить:** rest pose世界 transform вычисленную в коде с той, что даёт Blockbench (экспорт из Blockbench → JSON → ручной расчёт)
