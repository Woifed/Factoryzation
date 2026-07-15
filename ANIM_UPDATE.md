# Обновление анимаций под Blockbench 5.0

Цель: анимации, экспортированные из Blockbench 5.0, должны воспроизводиться в игре
**визуально идентично** предпросмотру в Blockbench (включая bezier-сглаживание,
повороты по нескольким осям и иерархию костей).

Эталон реализации — декомпилированные исходники `Примеры/figura` и `Примеры/figurav5addon`:
- `figura/utils/MathUtils` — `bezier(...)`, `bezierFindT(...)`, `bezierDerivative(...)`, `catmullrom(...)`.
- `figura/animation/Keyframe` — поля `bezierLeft`, `bezierRight`, `bezierLeftTime`, `bezierRightTime`, `targetA`, `targetB`.
- `figura/animation/Interpolation` — ветки `LINEAR / CATMULLROM / BEZIER / STEP`.
- `figura/animation/AnimationPlayer.tick` — **правило выбора интерполяции сегмента** (см. §5).
- `figura/math/matrix/FiguraMat4.rotateZYX` + `figura/model/PartCustomization.recalculate` — **порядок поворотов и pivot** (см. §3, §4).

> Всё в этом файле сверено с байткодом эталона. Разделы §3 и §4 (повороты, кости, родители,
> дети) — про то, что уже сделано ВЕРНО и что **нельзя ломать**. §5 — единственная реальная
> доработка (bezier + правило интерполяции).

---

## 1. Диагноз расхождения

В BB5 кейфрейм по умолчанию сохраняется как **bezier**. Ручки — это **СМЕЩЕНИЯ** (offset),
хранятся per-axis (по 3 числа). Точные имена полей JSON в BB5 (сверено по
`web.blockbench.net/docs` и `BlockbenchCommonTypes$Keyframe` в эталоне):

```json
{
  "channel": "rotation",
  "time": 1.0,
  "interpolation": "bezier",
  "data_points": [ { "x": 0, "y": 0, "z": 30 } ],
  "bezier_left_value":  [0, 0, 0],
  "bezier_right_value": [0, 0, 0],
  "bezier_left_time":   [-0.1, -0.1, -0.1],
  "bezier_right_time":  [ 0.1,  0.1,  0.1],
  "bezier_linked": true
}
```

> ⚠️ **Полевые имена**: в BB5 это `bezier_left_value` / `bezier_right_value`
> (а НЕ `bezier_left` / `bezier_right`, как в старых форматах). Если парсить
> `bezier_left` — ручки будут вечно нули и bezier выродится в линейный. **Читать
> именно `*_value` и `*_time`.**

> ⚠️ **Время ручек — это СМЕЩЕНИЯ**, не нормированные `[0..1]` сегмента:
> `bezier_left_time` отрицательный (ручка СЛЕВА от кейфрейма = раньше по времени),
> `bezier_right_time` положительный (СПРАВА = позже). Дефолты BB5: левое `-0.1`,
> правое `+0.1`. Нормировку см. в §5, Шаг B (left_time нужно сдвинуть на `+1` и
> clamp в `[0..1]`), иначе ось X безье «вылетает» за пределы сегмента.

> ⚠️ **Знак осей в BB5 изменился** (см. проверку №2 ниже): в BB5 значения больше
> НЕ инвертируются по X (position) и X/Y (rotation), как было в BB 4.x. Это самая
> частая причина, почему анимация «крутится не туда».

`data_points` у трансформ-каналов — **1 или 2** точки:
- 1 точка — обычный непрерывный кейфрейм;
- 2 точки — разрыв (pre/post): `data_points[0]` = «вход» (targetA), `data_points[1]`
  = «выход» (targetB). Сегмент `[prev→next]` берёт СТАРТ = `prev.data_points[1]`
  (или `[0]`), КОНЕЦ = `next.data_points[0]` (см. §5, Шаг D и проверку №1).

В игре (`BbAnimationPlayer.EvaluateChannel`) сейчас есть только `linear` / `catmullrom` / `step`,
поэтому любой bezier-сегмент BB5 считается линейным и анимация «ломается».
Плюс правило «какой кейфрейм задаёт интерполяцию сегмента» сейчас реализовано неверно (§5).

**Повороты, pivot и иерархия костей уже реализованы правильно** — см. §3 и §4. Их трогать не надо
(кроме, возможно, знака осей — проверка №2).

---

## 2. Как Figura строит матрицу кости (эталон)

Из `PartCustomization.recalculate()` (порядок операций, column-vector `M·v`):

```
M = T(position + animPos + pivot) · R(rotZYX) · S(scale · animScale) · T(-pivot)
```

То есть по шагам для вершины: сдвиг в pivot (−pivot) → масштаб → поворот → сдвиг из pivot
и на позицию (+pivot+position). **Поворот и масштаб происходят ВОКРУГ pivot (origin кости).**

В Factoryzation матрица собирается в `System.Numerics` (row-vector `v·M`), поэтому порядок
множителей записан «зеркально», но применяется к вершине в том же порядке:

```csharp
// BbAnimationPlayer.EvaluateAnimation
Matrix4x4 worldTransform = scaleMatrix * rotMatrix * animOriginMat; // v·S·R·T
worldTransform = worldTransform * parentWorld;                       // локаль → родитель
```

`v · S · R · T` = сначала масштаб, потом поворот, потом сдвиг — совпадает с Figura. ✅
`-pivot` в Factoryzation не нужен, потому что вершины уже запечены относительно origin кости
(см. §4). **Оставить как есть.**

---

## 3. Повороты (rotation) — НЕ МЕНЯТЬ

### Порядок осей

Эталон `FiguraMat4.rotateZYX(x, y, z)` строит матрицу `R = Rz · Ry · Rx` (column-vector),
что при применении `R·v` означает: **сначала X, затем Y, затем Z**.

Текущий `BbMathHelper.CreateFromEulerDegrees`:

```csharp
return Matrix4x4.CreateRotationX(rx) * Matrix4x4.CreateRotationY(ry) * Matrix4x4.CreateRotationZ(rz);
```

В `System.Numerics` это row-vector: `v · Rx · Ry · Rz` — тоже **сначала X, затем Y, затем Z**.
Порядок применения совпадает с Figura/Blockbench. ✅ **Не менять этот порядок.**

> Частая ловушка: НЕ «исправляйте» это на `Rz*Ry*Rx`, думая, что column-vector `rotateZYX`
> требует обратного порядка. `System.Numerics` — row-vector, поэтому `Rx*Ry*Rz` уже даёт
> корректное X→Y→Z. Проверено сравнением с байткодом `rotateZYX` (первая строка матрицы =
> `cosY·cosZ, sinX·sinY·cosZ − cosX·sinZ, cosX·sinY·cosZ + sinX·sinZ` — это ровно `Rz·Ry·Rx`).

### Знак/направление

`System.Numerics.CreateRotationX(a)` для row-vector даёт то же преобразование `(y,z) →
(c·y − s·z, s·y + c·z)`, что и `FiguraMat4.rotateX`. Знаки совпадают. ✅ Не инвертировать углы.

> ⚠️ **Но:** в BB 5.0 сам **файл** хранит значения без инверсии по X (position) и X/Y (rotation),
> тогда как в BB 4.x они инвертировались. Если код «заточен» под BB4 (читает инвертированное),
> под BB5 картинка развернётся. **Перед правкой знаков сверьтесь с BB5-превью** — см. проверку №1.
> Сама матемма `CreateRotation*` верна; вопрос только в том, инвертировать ли сырое число из файла.

### Аддитивность

Анимационный поворот прибавляется к rest-позе кости (как `rotation + animRot` в Figura):

```csharp
Vector3 animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);
```

✅ Верно. Не заменять на «перезапись» rest-позы.

### Поворот самих кубов (elem.Rotation)

`BbMeshBuilder` поворачивает вершины куба вокруг `elem.Origin` тем же
`CreateFromEulerDegrees`. ✅ Тот же порядок осей — не менять.

---

## 4. Кости, родители, дети, pivot — НЕ МЕНЯТЬ

### Иерархия (родитель → ребёнок)

Порядок обхода: `SortBonesByHierarchy()` — родитель всегда раньше детей (топологическая
сортировка). Матрица ребёнка домножается на матрицу родителя:

```csharp
worldTransform = worldTransform * parentWorld; // row-vector: локаль ребёнка → мир родителя
```

Это эквивалент Figura, где `applyToStack` кладёт трансформ родителя, затем ребёнка
(`parent · child · v`). ✅ Порядок правильный — не переставлять множители.

### pivot / origin

В Blockbench `origin` группы (кости) — это точка вращения (pivot), заданная в **модельных
(абсолютных) координатах**. В Factoryzation она обрабатывается в двух местах согласованно:

1. **`BbMeshBuilder`** — вершины куба сохраняются относительно origin родительской кости:
   ```csharp
   From = elem.From - parentOriginBB; // parentOriginBB = bone.Origin родителя элемента
   ```
   Значит в локальном пространстве кости её origin = (0,0,0), и поворот `R` вокруг нуля =
   поворот вокруг pivot. ✅

2. **`BbAnimationPlayer`** — локальный сдвиг кости = её origin минус origin родителя:
   ```csharp
   Vector3 boneOriginLocal = bone.Origin/16f;
   if (bone.ParentUuid != null) boneOriginLocal -= parentBone.Origin/16f;
   ```
   Смещения origin телескопически накапливаются вверх по цепочке костей. ✅

**Итог:** pivot реализован корректно через запекание вершин + относительные origin. Это
эквивалент Figura (`T(-pivot) … T(+pivot)`). **Ничего в этой связке менять не нужно.**
Если тронуть одну часть (например, перестать вычитать `parentOriginBB` в меше), сломается вся
связка pivot ↔ иерархия.

### position-канал

Дельта позиции — это смещение origin кости (в блоках, делить на 16):

```csharp
Vector3 positionOffset = delta.PositionDelta.HasValue ? delta.PositionDelta.Value/16f : Vector3.Zero;
var animOriginMat = Matrix4x4.CreateTranslation(boneOriginLocal + positionOffset);
```

✅ Соответствует Figura (`position + animPos + pivot`). Не менять.

### scale-канал

`scaleMatrix * rotMatrix * ...` — масштаб применяется до поворота, вокруг pivot. ✅ Как в Figura.

---

## 5. Что МЕНЯТЬ (bezier + правило интерполяции)

### Шаг A — расширить модель кейфрейма (`Models/BbModelData.cs`)

```csharp
public sealed class BbKeyframe
{
    public string Channel { get; set; } = "";
    public float Time { get; set; }
    public string Interpolation { get; set; } = "linear";
    public Vector3? Value    { get; set; }  // data_points[0] (targetA / "pre")  — значение НА ВХОДЕ в кейфрейм
    public Vector3? ValueOut { get; set; }  // data_points[1] (targetB / "end")  — значение НА ВЫХОДЕ; null => = Value
    public bool Uniform { get; set; }

    // BB5 bezier-ручки (СМЕЩЕНИЯ; значение — в градусах/блоках, время — нормировано в [0..1] сегмента, см. Шаг B)
    public Vector3 BezierLeft      { get; set; }  // bezier_left_value  — value offset левой ручки NEXT (влияет на p2)
    public Vector3 BezierRight     { get; set; }  // bezier_right_value — value offset правой ручки PREV (влияет на p1)
    public Vector3 BezierLeftTime  { get; set; }  // clamp(bezier_left_time  + 1, 0, 1)
    public Vector3 BezierRightTime { get; set; }  // clamp(bezier_right_time,     0, 1)
    public bool BezierLinked       { get; set; }
}
```

### Шаг B — парсить ручки и дефолтную интерполяцию (`Models/BbModelLoader.cs`)

В `ParseKeyframe`:

```csharp
// data_points[0] — "pre" (targetA); data_points[1] — "end" (targetB, опционален)
if (kf.TryGetProperty("data_points", out var dp) && dp.ValueKind == JsonValueKind.Array && dp.GetArrayLength() > 0)
{
    var dp0 = dp[0];
    keyframe.Value = ReadVec3XYZ(dp0);                       // x/y/z (число или molang-строка -> 0)
    if (dp.GetArrayLength() > 1)
        keyframe.ValueOut = ReadVec3XYZ(dp[1]);
}

// BB5: именно *_value и *_time (НЕ bezier_left / bezier_right!)
keyframe.BezierLeft      = TryVec3(kf, "bezier_left_value");
keyframe.BezierRight     = TryVec3(kf, "bezier_right_value");
Vector3 lt = TryVec3(kf, "bezier_left_time");   // отрицательные смещения, напр. [-0.1,-0.1,-0.1]
Vector3 rt = TryVec3(kf, "bezier_right_time");  // положительные смещения, напр. [0.1,0.1,0.1]
// Нормировка времени безье (точь-в-точь как FiguraModelPartReader):
keyframe.BezierLeftTime  = Clamp01(lt + Vector3.One);   // сдвиг на +1 -> правая ручка NEXT внутри сегмента
keyframe.BezierRightTime = Clamp01(rt);                 // правая ручка PREV уже в [0..1]
keyframe.BezierLinked    = kf.TryGetProperty("bezier_linked", out var bl) && bl.GetBoolean();
```

В `ParseAnimation` прочитать дефолт анимации и подставлять его, если у кейфрейма пусто:

```csharp
string defaultInterp = anim.TryGetProperty("interpolation", out var di) ? (di.GetString() ?? "linear") : "linear";
// в ParseKeyframe: if (string.IsNullOrEmpty(interp)) interp = defaultInterp;
```

Хелперы:

```csharp
private static Vector3 TryVec3(JsonElement e, string name)
{
    if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() < 3)
        return Vector3.Zero;
    return new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
}
private static Vector3 Clamp01(Vector3 v) =>
    new Vector3(Math.Clamp(v.X, 0f, 1f), Math.Clamp(v.Y, 0f, 1f), Math.Clamp(v.Z, 0f, 1f));
```

### Шаг C — bezier-математика (`Models/BbAnimationPlayer.cs`)

Вставить 1-в-1 из `MathUtils` (формулы сверены с байткодом):

```csharp
private static double CubicBezier(double t, double p0, double p1, double p2, double p3)
{
    double u = 1.0 - t;
    return p0 * u * u * u + 3.0 * p1 * u * u * t + 3.0 * p2 * u * t * t + p3 * t * t * t;
}
private static double CubicBezierDeriv(double t, double p0, double p1, double p2, double p3)
{
    double u = 1.0 - t;
    return 3.0 * (p1 - p0) * u * u + 6.0 * (p2 - p1) * u * t + 3.0 * (p3 - p2) * t * t;
}
private static double BezierFindT(double x, double p0, double p1, double p2, double p3)
{
    double tolerance = 1e-4;
    double t = 0.5;
    for (int i = 0; i < 100; i++)
    {
        double bx = CubicBezier(t, p0, p1, p2, p3);
        double dx = CubicBezierDeriv(t, p0, p1, p2, p3);
        if (dx == 0) break;
        double tNew = t - (bx - x) / dx;
        if (Math.Abs(tNew - t) < tolerance) return tNew;
        t = tNew;
    }
    return t;
}
```

### Шаг D — ПРАВИЛЬНОЕ правило выбора интерполяции сегмента (`EvaluateChannel`)

> ⚠️ **Главная логическая правка.** В старой версии этого файла было написано «сегмент
> определяется вторым (next) кейфреймом» — это **неверно**. По байткоду
> `AnimationPlayer.tick` (offset 312–334):
>
> ```
> interp = (next.getInterpolation() == BEZIER) ? BEZIER : prev.getInterpolation();
> ```
>
> То есть: сегмент `[prev → next]` использует **интерполяцию prev**, КРОМЕ случая, когда у
> `next` интерполяция = `bezier` (тогда сегмент bezier, ради левой ручки `next`).

Заменить хвост `EvaluateChannel` на:

```csharp
float tNorm = range > 1e-4f ? (time - prev.Time) / range : 0f;

// Концы сегмента (сверено с Figura Interpolation + FiguraModelPartReader):
//   p_start = prev.targetB = prev.data_points[1] (или [0] при одной точке)
//   p_end   = next.targetA = next.data_points[0]
Vector3 a = (prev.ValueOut ?? prev.Value) ?? Vector3.Zero;   // СТАРТ сегмента
Vector3 b = (next.Value          ?? Vector3.Zero);           // КОНЕЦ  сегмента

string segInterp = next.Interpolation == "bezier" ? "bezier" : prev.Interpolation;

if (segInterp == "step")
    return a;   // Figura: frames[current].getTargetB() -> держим значение prev до прихода next

if (segInterp == "bezier")
{
    // Время (ось X безье): [0, prev.right_time, next.left_time, 1].
    // next.left_time УЖЕ нормирован (+1, clamp) при парсинге (Шаг B).
    Vector3 rt = prev.BezierRightTime;
    Vector3 lt = next.BezierLeftTime;

    // Значение (ось Y): ручки — это СМЕЩЕНИЯ:
    //   P0 = a (prev.targetB)                  P1 = a + prev.bezier_right_value
    //   P2 = b + next.bezier_left_value        P3 = b (next.targetA)
    Vector3 p0 = a;
    Vector3 p1 = a + prev.BezierRight;
    Vector3 p2 = b + next.BezierLeft;
    Vector3 p3 = b;

    return new Vector3(
        (float)CubicBezier(BezierFindT(tNorm, 0, rt.X, lt.X, 1), p0.X, p1.X, p2.X, p3.X),
        (float)CubicBezier(BezierFindT(tNorm, 0, rt.Y, lt.Y, 1), p0.Y, p1.Y, p2.Y, p3.Y),
        (float)CubicBezier(BezierFindT(tNorm, 0, rt.Z, lt.Z, 1), p0.Z, p1.Z, p2.Z, p3.Z));
}

if (segInterp == "catmullrom")
{
    // Соседи С ЗАЦИКЛИВАНИЕМ — ровно как Figura Interpolation.CATMULLROM
    // (prevPrev==prev -> берём последний кейфрейм; nextNext==next -> первый).
    Vector3 p0 = prevIndex > 0
        ? (keyframes[prevIndex - 1].ValueOut ?? keyframes[prevIndex - 1].Value) ?? a
        : (keyframes[^1].ValueOut ?? keyframes[^1].Value) ?? a;
    Vector3 p3 = nextIndex < keyframes.Count - 1
        ? (keyframes[nextIndex + 1].Value) ?? b
        : (keyframes[0].Value) ?? b;
    return CatmullRom(p0, a, b, p3, tNorm);
}

return Vector3.Lerp(a, b, tNorm);
```

Замечания:
- `bezier_left_time` из BB5 — это **отрицательное смещение**; нормировка
  (`+1`, `clamp(0,1)`) делается один раз при парсинге (Шаг B), НЕ здесь. После неё
  `next.BezierLeftTime` лежит в `[0..1]` и корректно задаёт X-контрольную точку безье
  (дефолт 0.9), а `prev.BezierRightTime` — дефолт 0.1.
- В bezier-ветке ручки берутся ВСЕГДА как `prev.bezier_right_value` и `next.bezier_left_value`,
  независимо от того, какой кейфрейм помечен bezier. У не-bezier кейфреймов ручки = 0 →
  корректное вырождение (Blockbench сам проставляет ручки, когда нужно).
- Именованный `easing` (`easeInOutQuad`, …) BB «запекает» в ручки при экспорте — отдельно
  реализовывать не нужно. Исключение — не-кубические пресеты (elastic/bounce): точного
  совпадения без отдельной реализации не будет (известное ограничение).

---

## 6. Что НЕ менять (сводка, сверено с Figura)

- **Порядок поворотов** `Rx*Ry*Rz` в `CreateFromEulerDegrees` (§3). ✅
- **Матемматика знаков** `System.Numerics == FiguraMat4` (§3). ✅ — НО см. проверку №1:
  само число из BB5-файла больше не инвертируется (было в BB4). Если код инвертирует —
  убрать инверсию для BB5.
- **Аддитивность** `bone.Rotation + delta` и `origin + posOffset` (§3, §4). ✅
- **Иерархия** `worldTransform * parentWorld` и топосортировка костей (§4). ✅
- **pivot** через запекание вершин (`elem.From - parentOriginBB`) + относительные origin (§4). ✅
- **Порядок TRS** `scale * rot * translate` (§2). ✅
- **Формат `animators`**, каналы `position/rotation/scale`. ✅
- **`loop` / `once` / `hold`** в `Update`. ✅
- **catmullrom / step / linear** формулы — сами по себе верны (меняется только КОГДА они
  выбираются — см. §5, Шаг D).

> **МЕНЯТЬ обязательно:** имена полей bezier (`*_value`/`*_time`, §5 Шаг B), нормировку
> `bezier_left_time +1` (Шаг B), чтение `data_points[1]` → `ValueOut` (Шаг A/B/D), wrap catmullrom
> (Шаг D). **Проверить в первую очередь:** знак осей под BB5 (проверка №1).

> Одноосевые legacy-каналы (`x/y/z`, `rx/ry/rz`) — вторичны; BB5 экспортит 3-осевые
> `data_points`, которые игра уже читает.

---

## 7. Проверка

1. В BB5 сделать кость с поворотом сразу по X, Y и Z (одновременно) + кейфрейм
   `interpolation: bezier` со сдвинутыми ручками.
2. `dotnet run`, `player.Debug = true`, сравнить `M41/M42/M43` кости на времени `t`
   с предпросмотром BB.
3. Для чистого bezier значения должны совпадать до 3–4 знаков.
4. Проверить иерархию: анимировать родителя — ребёнок должен следовать за ним с правильным
   pivot. Анимировать ребёнка — родитель неподвижен.
5. Проверить микс `linear → bezier → step → catmullrom` в одной анимации: каждый сегмент
   `[prev→next]` использует интерполяцию **prev**, кроме случая `next == bezier`.
6. Проверить многоосевой поворот на предмет «выворачивания» — если модель вращается не так,
   как в BB, это НЕ порядок осей (он верный), ищите причину в bezier/pivot.

---

## 8. Относительные vs абсолютные координаты (сверено, консистентно) ✅

Проверено сопоставлением Figura ↔ Factoryzation. Всё согласовано, менять не нужно.

**Как хранит Figura** (`FiguraModelPartReader.readVec3` + `PartCustomization.recalculate`):
- `piv` (pivot/origin) и вершины кубов читаются в **абсолютных** координатах модели.
- Матрица собирается «на лету»:
  `M = T(pos+animPos+pivot) · R(rotZYX) · S(scale·animScale) · T(−pivot)`.
- То есть `T(−pivot)` переводит вершину в локаль кости прямо в момент рендера.

**Как хранит Factoryzation** (`BbMeshBuilder.Build`, строки 50–75):
- `from`/`to`/`origin` элемента абсолютны в модели, НО вершины **запекаются** в
  `BaseVertices` относительно origin владеющей кости: `elem.From − parentOriginBB`, где
  `parentOriginBB = bone.Origin` кости-владельца (`elem.ParentBoneUuid`).
- То есть запечённая вершина = `T(−pivot) · vertex_абс` — это тот же множитель, что и у Figura,
  только посчитанный один раз заранее.
- В рантайме `BbSkeletalAnimator.ApplyAnimation` умножает запечённую вершину на `boneWorld`.

**Эквивалентность.** `boneWorld = S · R · T(origin_local) · parentWorld`
(`BbAnimationPlayer` строки 261–287, row-vector: применяется S→R→T слева направо).
Композиция `boneWorld · (vertex_абс − pivot)` = Figura `T(pivot+pos)·R·S·T(−pivot)·vertex_абс`.
**Результат идентичен.**

**Иерархия относительна к родителю.** `origin_local = bone.Origin − parentBone.Origin`
(строки 100–107 и 261–268) — оба origin абсолютны, разница даёт локальное смещение кости
относительно родителя, что корректно склеивается цепочкой `* parentWorld`.

**Гарантия отсутствия «скачка» rest↔anim.** При нулевых дельтах:
- rest: `R(bone.Rot) · T(origin_local)` (строка 111);
- anim: `S(1) · R(bone.Rot) · T(origin_local + 0)` (строка 280);
- матрицы совпадают → в момент старта/стопа анимации модель не «прыгает». ✅

> Вывод: базовая геометрия (`BaseVertices`) и анимированная находятся в одной системе
> координат; относительное запекание вершин + относительные origin — рабочая и верная схема,
> полностью соответствующая Figura. **Не трогать.**

### Дополнительные проверки (по убыванию риска)

Каждая проверка сверена с эталоном (Figura `Interpolation` / `AnimationPlayer` / `FiguraModelPartReader`
и документацией BB5). Пометка ✅ = в эталоне однозначно решено, ⚠️ = требует сверки с BB5-превью.

1. **⚠️ Знак осей (BB5 сломал инверсию).** В BB 5.0 значения больше НЕ инвертируются по
   X (position) и X/Y (rotation) — это задокументированное изменение формата 5.0. Если текущий
   код «заточен» под BB 4.x (где файл хранил инвертированные числа), то под BB5 анимация
   развернётся не туда по X (позиция) и X/Y (поворот). **Что делать:** визуально сравнить с
   BB5-превью. Если position.x и rotation.x/y зеркальны относительно BB5 — НЕ инвертировать
   ничего (читать значения как есть); если совпадают с BB4-поведением старого кода — убрать
   инверсию. Порядок осей XYZ (см. §3) при этом НЕ меняется, меняется только знак.
   *Эталон:* Figura делает `invX`/`invY` negate только для миграции старых моделей, для чистого
   BB5 этого не требуется.*

2. **⚠️ `data_points[1]` (targetB / «end») не читается.** Сейчас читается только `data_points[0]`.
   По эталону сегмент `[prev→next]` берёт СТАРТ = `prev.data_points[1]` (targetB, или `[0]`),
   КОНЕЦ = `next.data_points[0]` (targetA). Для одноточечных кейфреймов они равны (видимой
   разницы нет), но для разрывных (2 точки: hold/step-переходы) старт сегмента берётся неверно.
   **Что делать:** добавить `ValueOut` (§5, Шаг A/B) и использовать `(prev.ValueOut ?? prev.Value)`
   как `a` в Шаге D. Проверить на анимации со «ступеньками»/мгновенными скачками.

3. **⚠️ Имена полей bezier.** BB5 пишет `bezier_left_value` / `bezier_right_value` (и `*_time`),
   а НЕ `bezier_left` / `bezier_right`. Если парсить старые имена — ручки всегда нули, bezier
   вырождается в линейный. **Что делать:** читать именно `*_value` / `*_time` (§5, Шаг B).

4. **⚠️ Нормировка времени безье.** `bezier_left_time` — отрицательное смещение (дефолт −0.1);
   его нужно сдвинуть на `+1` и clamp в `[0..1]` при парсинге (как Figura: `blt.add(1); clamp`).
   Если подставить сырое отрицательное значение как X-контрольную точку безье — кривая «вылетает»
   за начало сегмента и даёт неверное значение. **Что делать:** нормировать в Шаге B; в Шаге D
   `lt = next.BezierLeftTime` уже лежит в `[0..1]` (дефолт 0.9), `rt = prev.BezierRightTime`
   (дефолт 0.1).

5. **✅ catmullrom НА петле — должен ЗАЦИКЛИВАТЬСЯ.** В эталоне соседи берутся с wrap:
   `prevPrev == prev → берём последний кейфрейм`, `nextNext == next → берём первый`. Старый
   пункт говорил «нет wrap → излом» — это ошибка. **Что делать:** в Шаге D ветка catmullrom
   берёт `keyframes[^1]` когда `prevIndex==0` и `keyframes[0]` когда `nextIndex==last`. Без
   этого у зацикленных сплайнов будет излом на стыке.

6. **✅ `bezier_linked` / зеркальные ручки.** В эталоне обе ручки (`bezier_left_value` и
   `bezier_right_value`) хранятся и читаются независимо; linked-режим BB просто делает их
   симметричными при редактировании, самому ничего зеркалить не надо. Проверить, что читаются
   ОБЕ стороны (§5, Шаг B) — тогда linked работает «само».

7. **⚠️ `length = 0` / одно-кадровые.** В эталоне `Animation.tick` при `length<=0` (loop=ONCE с
   нулевой длиной) время не двигается, кейфрейм показывается как статичный. Убедиться, что
   `Update` не выходит слишком рано и одно-кадровая анимация даёт ровно значение кейфрейма
   (без деления на ноль в `tNorm` — там уже есть защита `range>1e-4`).

8. **⚠️ Molang-выражения в data_points.** BB5 может писать `x/y/z` как строку-выражение
   (`"math.sin(query.anim_time*2)"` и т.п.; в образце даже `"\n"`). Текущий `ParseFloat` для
   нечисловой строки даёт 0. Эталон компилирует molang через Lua. **Что делать:** для точного
   совпадения нужен molang-эвалюатор; минимум — не падать и трактовать нечисловое как 0 (уже
   есть). Большинство экспортированных анимаций — чистые числа, поэтому риск низкий.

9. **✅ Не-bone каналы** (particle/sound/timeline) — игнорируются; убедиться, что парсинг
   `animators` не падает на `type != "bone"` (сейчас `if (type != "bone") continue;` — ок).

10. **✅ snapping / FPS.** `snapping` (в образце 24) — это редакторская привязка времени кейфреймов
    к сетке, на воспроизведение не влияет. Время кейфреймов уже в секундах — парсить как есть,
    snapping не применять к playback.

11. **✅ Per-cube rotation** (`elem.Rotation` вокруг `elem.Origin`) — запекается в `BaseVertices`
    тем же `CreateFromEulerDegrees` (§3). Убедиться, что кубы с собственным поворотом внутри
    кости выглядят как в BB (поворот вокруг `elem.Origin`, а не центра куба).

> **Сводка что МЕНЯТЬ (по риску):** (1) знак осей под BB5 → (2) `data_points[1]` → (3) имена
> `*_value` → (4) нормировка `bezier_left_time +1` → (5) wrap catmullrom. Остальное — проверить,
> не ломая. Пункты 3/4 уже оформлены как Шаги A/B/D в §5.

---

## 9. Статус реализации (сделано)

Все правки из §5 выполнены; §3/§4/§6 оставлены без изменений (проверено — уже корректно).

### §5 Шаг A — `Models/BbModelData.cs` (`BbKeyframe`)
Добавлены поля:
- `Vector3? ValueOut` — `data_points[1]` (targetB / «end»); `null` ⇒ равно `Value`.
- `Vector3 BezierLeft` (`bezier_left_value`), `Vector3 BezierRight` (`bezier_right_value`).
- `Vector3 BezierLeftTime` (`clamp(bezier_left_time + 1, 0, 1)`),
  `Vector3 BezierRightTime` (`clamp(bezier_right_time, 0, 1)`).
- `bool BezierLinked`.

### §5 Шаг B — `Models/BbModelLoader.cs`
- `ParseAnimation` читает дефолт анимации `interpolation` (`defaultInterp`) и передаёт его
  в `ParseKeyframe`; у кейфрейма без `interpolation` берётся дефолт анимации.
- `ParseKeyframe(kf, defaultInterp)`:
  - `data_points[0]` → `Value` (через `ReadVec3XYZ`, число или molang-строка ⇒ 0);
    при наличии `data_points[1]` → `ValueOut`.
  - читает `bezier_left_value` / `bezier_right_value` (именно `*_value`, НЕ `bezier_left`!),
    `bezier_left_time` / `bezier_right_time` (НЕ `*_time` старых форматов).
  - нормировка: `BezierLeftTime = Clamp01(lt + Vector3.One)`,
    `BezierRightTime = Clamp01(rt)`; `BezierLinked` из `bezier_linked`.
- Добавлены хелперы `ReadVec3XYZ`, `TryVec3`, `Clamp01` (с `System.Math.Clamp` — чтобы не
  конфликтовать с namespace `Factoryzation.Core.Math`).

### §5 Шаг C — `Models/BbAnimationPlayer.cs`
Добавлены 1-в-1 из `MathUtils`:
- `CubicBezier(t, p0,p1,p2,p3)`, `CubicBezierDeriv(...)`, `BezierFindT(x, ...)` (Ньютон, tol 1e-4).

### §5 Шаг D — правило выбора интерполяции сегмента (`EvaluateChannel`)
- `tNorm = range > 1e-4f ? (time - prev.Time)/range : 0f` (+ `Clamp01` через `MathHelper.Clamp`).
- Старт сегмента `a = (prev.ValueOut ?? prev.Value) ?? Zero`; конец `b = next.Value ?? Zero`.
- `segInterp = next.Interpolation == "bezier" ? "bezier" : prev.Interpolation`.
- `step` → возвращает `a` (держим prev до прихода next).
- `bezier`:
  - X-время: `[0, prev.BezierRightTime.X, next.BezierLeftTime.X, 1]`; `lt` уже нормирован (+1, clamp).
  - Y-значение (ручки — смещения): `P0=a`, `P1=a+prev.BezierRight`, `P2=b+next.BezierLeft`, `P3=b`.
  - покомпонентно `CubicBezier(BezierFindT(tNorm, 0, rt, lt, 1), p0..p3)`.
- `catmullrom` — соседи С ЗАЦИКЛИВАНИЕМ:
  `p0 = prevIndex>0 ? (keyframes[prevIndex-1].ValueOut ?? Value) : keyframes[^1]...`;
  `p3 = nextIndex<last ? keyframes[nextIndex+1].Value : keyframes[0]...`.
- иначе `Vector3.Lerp(a, b, tNorm)`.

### Что НЕ трогалось (по §3/§4/§6)
Порядок осей `Rx*Ry*Rz`, математика знаков `System.Numerics == FiguraMat4`, аддитивность
`bone.Rotation + delta` и `origin + posOffset`, иерархия `worldTransform * parentWorld` и
топосортировка, pivot через запекание вершин + относительные origin, порядок TRS
`scale*rot*translate`, формат `animators`, `loop/once/hold`, формулы catmullrom/step/linear.

### Знак осей под BB5 (проверка №1)
Текущий код читает сырые значения из файла БЕЗ инверсии по X (position) и X/Y (rotation).
Поскольку в BB5 инверсия убрана, это соответствует BB5 — инверсию добавлять НЕ стали.
Требует финальной визуальной сверки с BB5-превью (§7, проверка 1).

### Сборка
`dotnet build -c Debug` — 0 ошибок (оставшиеся warning CS8602/CS8625 — доработки AGENTS.md,
не относятся к анимациям).
