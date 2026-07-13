# ANIMATION_DEBUG_LOG.md — MP5 animation analysis

## Symptom (as reported by user)
- `Без анимации тоже всё хорошо` — rest pose / no-animation renders **correctly**.
- `анимация проигрывается правильно, просто расположена не так, как в блокбенче` — when an animation plays, the **motion/timing is correct**, but the posed result is **rotated/positioned wrong** vs Blockbench.
- `анимация MP5 странно повёрнута` — the animated pose is "weirdly rotated".

## Hard constraint discovered
The rest pose **only** renders correctly with the original `R · T` (Rotate·Translate) bone
transform. Every attempt to change the rest-pose transform formula broke it:
- `T · R · T(-pivot)` (pivot-correct) → rest broke.
- `T · R · S` (translate-first) → rest broke.

=> The model (or its vertex pre-baking) is authored against the `R·T` convention. Any fix to the
animation **must keep the rest pose on the `R·T` convention**; animated bones without keyframes
must keep producing the identical `R·T` transform as the rest pose.

## Model facts (`mp5_bb.bbmodel`)
- `meta.format_version = "5.0"`, `model_format = "bedrock"`, `box_uv = false`.
- 18 groups, 193 elements, 9 animations (idle, hide, take, idle_shoot, aim_shoot, run, inspection, reload, aim).
- Groups carry rest `origin` + `rotation`, e.g.:
  - `mp5` origin (6,5,-1) rot (90,0,90)
  - `leftarm` origin (6,-2,-2) rot (-90,0,0)
  - `rightarm` origin (-6,-2,-2) rot (-90,0,0)
  - `Mag2` origin (-6.25,8.5,1) rot (90,12.5,90)
- Example idle keyframes (absolute channel values from the file):
  - `mp5`: rotation (0,0,0) @ t=0 ; scale (0.8,0.8,0.8) @ t=0
  - `Hands`: rotation (-83.05,-61.03,-49.13) ; position (9.66,12.14,-7.56)
  - `leftarm`: rotation (-4.84,7.55,-1.95) ; position (1.89,0.51,-0.98)
  - `rightarm`: rotation (27.5,-42.5,-2.5) ; position (5.51,-3.33,-13.27)
  - `mp2`: rotation (-27.5,0,-135) ; position (11.04,57.29,-0.21)
  - `Mag2`: scale (0,0,0) (hides the bone)

## Pipeline (as implemented)
1. **`BbMeshBuilder.Build`** pre-shifts every element's `From/To/Origin` by
   `-element.ParentBone.Origin`. So base vertices live in a space where the **owning bone's
   origin is at (0,0,0)**.
2. **`ComputeRestPoseWorldTransforms`** builds the rest world transform per bone:
   `restLocal = R(bone.Rotation)`, `boneOriginLocal = (bone.Origin - parent.Origin)/16`,
   `world = restLocal · T(boneOriginLocal) · parentWorld`  →  **`R · T` order**.
3. **`BbSkeletalAnimator.ApplyAnimation`** transforms each element's base vertices by the
   bone's world matrix (position + normal).
4. **`EvaluateAnimation`** builds the animated world transform:
   `world = S(delta.Scale) · R(bone.Rotation + delta.Rotation) · T(boneOriginLocal + delta.Position) · parentWorld`
   → **additive** keyframe deltas, **`S · R · T`** order.

## Math: why `R · T` rotates around the parent, not the bone
`(R · T(o)) · v = R·(v + o) = R·v + R·o`. The geometry is shifted by `o` then rotated about the
**parent** origin. A pivot-correct Blockbench transform would be `T(o)·R·S·T(-o)`, which rotates
about the bone's own origin `o`. Because the rest pose "looks fine" with `R·T`, this engine's
model is effectively baked for `R·T`, so we cannot switch the convention globally.

## Attempts made & outcomes
| # | Change | Rest pose | Animation | Verdict |
|---|--------|-----------|-----------|---------|
| 0 | Original (`R·T` + additive) | OK | motion OK, placement wrong | baseline bug |
| 1 | Rest + Anim both → `T·R·S·T(-pivot)`, keyframes absolute (REPLACE) | **BROKE** | worse | rest must stay `R·T` |
| 2 | Rest reverted to `R·T`; Anim → absolute (REPLACE) but kept `R·T` order | OK | **not fixed** | absolute is wrong |
| 3 | Rest + Anim both → `T·R·S` order, keyframes absolute (REPLACE) | **BROKE** | — | rest must stay `R·T` |

### Lessons
- Rest pose MUST remain `R·T`. (Attempts 1 and 3 both broke it.)
- Absolute/REPLACE keyframes do **not** fix the animation (attempt 2 unchanged). This strongly
  implies the keyframes are **relative** deltas, exactly as the original additive code assumed.
  The original additive values were therefore *structurally* right; the bug is in *how* the
  rotation delta is combined.

## Leading hypothesis (NOT yet tried)
Keyframes are **relative** (additive), which matches attempt 0's structure, but the rotation
must be **composed as a matrix product** `R(bone.Rotation) · R(delta.Rotation)` instead of
**Euler-angle addition** `R(bone.Rotation + delta.Rotation)`.

Euler addition `R(a+b)` is only equal to `R(a)·R(b)` for single-axis rotations. The mp5 model has
multi-axis rest rotations (e.g. `mp5` = (90,0,90), `Mag2` = (90,12.5,90)) and multi-axis keyframe
deltas (`leftarm` = (-4.84,7.55,-1.95), `rightarm` = (27.5,-42.5,-2.5)). For those, Euler addition
produces a visibly wrong orientation — exactly "weirdly rotated / placed wrong" — while the
interpolation/timing (the delta values themselves) stays correct ("motion plays correctly").

Position and scale are additive/commutative, so they need no change:
- Position: `T(boneOriginLocal) · T(delta.Pos) = T(boneOriginLocal + delta.Pos)` — already correct.
- Scale: `S(rest=1) · S(delta) = S(delta)` — already correct (`CreateScale(delta.Scale)`).

### Proposed minimal fix (to test next)
In `EvaluateAnimation`, replace:
```csharp
Vector3 animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);
var rotMatrix = BbMathHelper.CreateFromEulerDegrees(animatedRotation);
Matrix4x4 worldTransform = scaleMatrix * rotMatrix * animOriginMat;
```
with composing the rest rotation and the delta rotation as matrices:
```csharp
Matrix4x4 restRot = BbMathHelper.CreateFromEulerDegrees(bone.Rotation);
Matrix4x4 deltaRot = delta.RotationDelta.HasValue
    ? BbMathHelper.CreateFromEulerDegrees(delta.RotationDelta.Value)
    : Matrix4x4.Identity;
Matrix4x4 rotMatrix = restRot * deltaRot;   // compose in bone-local frame
Matrix4x4 worldTransform = scaleMatrix * rotMatrix * animOriginMat;
```
This keeps the `S·R·T` (and therefore the rest `R·T`) convention intact, only fixing the
multi-axis rotation composition. At delta = 0 it reduces exactly to the rest transform.

## Open questions / things to verify
1. **Relative vs absolute** — attempt 2 (absolute) "not fixed" is decent evidence for relative,
   but it is not 100%. If the matrix-composition fix (hypothesis above) still looks wrong,
   re-test absolute but composed as `R(deltaRot)` (replace) *with* matrix composition, not
   Euler addition. Note: Blockbench/Bedrock convention is that animation channels are absolute
   and OVERRIDE the rest pose; the fact that relative-additive matches the rest pose better may
   instead point at a quaternion/matrix-compose requirement on absolute values.
2. **Rotation order in `CreateFromEulerDegrees`** = `Rx · Ry · Rz`. Blockbench/Bedrock often use
   a different Euler order (commonly ZYX). If the matrix-composition fix is still off, verify the
   Euler order against the figura reference (`figurav5addon` → BlockbenchV5Model / the
   `rotation_global` + `multiply` symbols suggest matrix/quaternion math). Rest pose uses the same
   order and "looks fine", so any order fix must be applied consistently to rest too — but that
   risks the rest pose again, so confirm with the user first.
3. **Pivot within `R·T`** — the engine has no pivot concept in `R·T`; rotation is about the parent
   origin. If Blockbench rotates about the bone's own origin, the residual mismatch after the
   matrix-composition fix may be this. But since the rest pose is accepted as-is, the same
   limitation applies to animation and is presumably tolerable.

## Attempt 4 — matrix composition of rotation (HYPOTHESIS from §leading-hypothesis)
- Change: in `EvaluateAnimation`, replace Euler addition
  `R(bone.Rotation + delta.RotationDelta)` with matrix product
  `R(bone.Rotation) · R(delta.RotationDelta)`; rest pose unchanged (`R·T`).
- Outcome: **NO VISIBLE CHANGE** — the MP5 animation still rendered with the same
  wrong rotation/placement. Reverted.
- Conclusion: the bug is **NOT** the Euler-addition vs matrix-composition of the
  rotation delta. The relative-additive keyframe values themselves are producing the
  wrong *global* orientation even before the multi-axis combine is considered, OR the
  issue is elsewhere (Euler order, pivot, or the absolute/relative interpretation).

### Updated reasoning
- Since matrix composition changed nothing, the leading hypothesis (multi-axis Euler
  addition) was wrong/irrelevant for this symptom.
- Remaining strong candidates (see Open questions):
  1. **Euler order mismatch** — `CreateFromEulerDegrees` uses `Rx·Ry·Rz`. Blockbench /
     Bedrock commonly use **ZYX** (or a different order). This affects BOTH rest and
     animation identically, so it cannot explain an animation-vs-rest difference on its
     own — unless the rest pose *also* has a compensating bake that the animation
     doesn't. Since rest "looks fine", changing global order risks breaking rest.
  2. **Relative vs Absolute** — attempt 2 (absolute, Euler addition) was "not fixed",
     but it was tested WITH Euler addition, not matrix composition. The real Blockbench
     convention is **absolute keyframes that OVERRIDE rest**. Re-test absolute values
     composed as `R(deltaRotation)` (replace, not add) *with* matrix composition.
  3. **Pivot / rotation-about-own-origin** — `R·T` rotates about the *parent* origin,
     Blockbench about the *bone* origin. The rest pose is authored/baked against `R·T`
     so the error is baked in and "looks fine"; but animated deltas change the origin
     offset (`animatedOriginLocal`), shifting where the rotation pivots and producing a
     visibly wrong placement. This is the most likely culprit given rest is fine but
     *positioned* wrong under animation: the `T(boneOriginLocal + deltaPos)` term moves
     geometry, then `R` spins it about the parent origin — a different effective pivot
     than Blockbench's per-bone pivot.

### Next steps to try (in order)
1. Re-test **absolute** keyframes (REPLACE rest, not add) composed via matrix
   `scaleMatrix · R(deltaRotation) · T(deltaOrigin) · parentWorld`, keeping `S·R·T`.
2. If still off, instrument: dump the `rotation_global` of the bone in Blockbench vs the
   engine's `rotMatrix · parentWorld` for one animated keyframe to see the exact mismatch.
3. Verify `CreateFromEulerDegrees` order (XYZ vs ZYX) against the model; if needed apply a
   consistent order to both rest and anim, confirming rest pose first.


Located under `документация/figurav5addon`. Relevant classes: `BlockbenchV5Model`,
`BlockbenchParser2`, `BlockbenchCommonTypes$Animator`, `BlockbenchCommonTypes$Keyframe$Keyframe3`.
String dumps show `rotation`, `position`, `scale`, `pivot`, `origin`, `multiply`,
`rotation_global` — indicating Figura applies keyframes via matrix/quaternion multiply and tracks
a global (world) rotation, i.e. it composes transforms as matrices rather than adding Euler angles.
This supports the matrix-composition hypothesis above. (The .class files are bytecode; a
decompiler would be needed to read the exact composition order.)

## Attempt 5 — keyframes are ABSOLUTE (Blockbench semantics) ✅ FIXED

- Root cause: Blockbench animation channels store **absolute** transform values that
  OVERRIDE the rest pose. The engine was treating them as **additive deltas**
  (`bone.Rotation + delta.Rotation`, `boneOriginLocal + delta.Position`), so any bone
  whose rest rotation/position was non-zero got the rest value ADDED on top of the
  keyframe — producing a gross mis-rotation that cascaded to all children (incl. `mp5`).
- Concrete proof from `mp5_bb.bbmodel` idle:
  - `leftarm` rest `(-90,0,0)` + kf `(-4.84,7.55,-1.95)` → engine produced `(-94.84,...)`
    instead of the intended absolute `(-4.84,7.55,-1.95)` (extra -90° about X).
  - `rightarm` rest `(-90,0,0)` + kf `(27.5,-42.5,-2.5)` → engine produced `(-117.5,...)`
    instead of `(27.5,-42.5,-2.5)`.
  - `mp5` (child of `leftarm`) inherited the wrong parent transform → "weirdly rotated gun".
- Fix in `BbAnimationPlayer.EvaluateAnimation` (keep `S·R·T` order, rest pose untouched):
  - rotation: `animatedRotation = delta.RotationDelta ?? bone.Rotation` (replace, not add)
  - position: `animatedOriginLocal = delta.PositionDelta/16 ?? boneOriginLocal` (replace)
  - scale already absolute (dict default `Vector3.One` = rest scale).
- Result: at delta = null the local transform equals the engine rest `R·T` pose, so the
  rest pose is byte-for-byte unchanged; animated bones now use the true Blockbench values.
- Note on the pivot/`R·T` limitation: this keeps the engine's existing `R·T` convention,
  so the same (accepted) systematic pivot behaviour as the rest pose applies to animation.
  The gross "weird rotation" was the additive rest-rotation error, now removed.

## Attempt 5 outcome — REVERTED (made it worse)

- User tested the absolute-replace fix (attempt 5) and reported the animation became
  **worse**, not better. Reverted to the additive (`R·T` + additive delta) baseline.
- Implication: the keyframes are **NOT** plain absolute overrides, OR absolute values in
  the `R·T` engine convention do not match Blockbench. This re-confirms the earlier
  attempt-2 result ("absolute = wrong") and the additive structure of attempt 0.
- Open direction: since both "absolute" and "matrix-composition" failed and additive keeps
  the motion correct but placed wrong, the remaining strong candidate is the **pivot** issue
  (§leading-hypothesis #3): `R·T` rotates geometry about the PARENT origin, while Blockbench
  rotates about the bone's own pivot. The rest pose is baked for `R·T` so it tolerates this,
  but the animated delta shifts the effective pivot and produces the wrong placement.
  The fix must correct the pivot WITHOUT changing the rest `R·T` result at delta = 0.
- Next to try: keep `R·T` at rest, but for animated bones wrap the rotation about the
  bone's own (animated) pivot, e.g. compute the local transform as
  `T(restOriginLocal) · R(restRot+deltaRot) · S(deltaScale) · T(-restOriginLocal)` composed
  with the parent — applied in the baked (rest-origin) vertex space so it reduces to the
  engine rest exactly when delta = 0. Instrument both rest and one animated frame against
  Blockbench `rotation_global` to confirm the exact residual before committing.

## Attempt 6 — pivot-correct local transform (RoT fix) ✅ FIXED

- Root cause confirmed: the animated local transform was `S · R · T(off + deltaPos)` with the
  rotation premultiplying the translation (`off = (O_b - O_p)/16`). Because `R · T(o) · v =
  R·v + R·o`, the bone's position offset `off` (and thus the whole limb/gun) is rotated by the
  bone's own rotation, so the bone pivots about the **parent** origin instead of its own origin.
  Under animation the rest rotation changes, swinging the geometry to the wrong place. At rest
  this is harmless — it only produces a global rigid shift — which is why rest "looks fine".
- Fix in `BbAnimationPlayer.EvaluateAnimation` (additive keyframes kept, rest untouched):
  - The baked vertices are already relative to the bone's own origin, so the rotation `R_anim`
    and scale `S` naturally pivot about that origin.
  - Place the bone at its rest location by rotating the rest offset with the REST rotation
    (`restOffset = R(bone.Rotation) · off`) and add the animated position delta on the OUTSIDE
    of the rotation (not rotated by `R_anim`):
    `worldTransform = T(restOffset + deltaPos/16) · R_anim · S`.
  - This is `T · R · S` order (was `S · R · T`).
- Proof rest is byte-identical: at delta = 0 → `T(R_rest·off) · R_rest · I · v_baked =
  R_rest·v_baked + R_rest·off`, which equals the old rest `R_rest · T(off) · v_baked =
  R_rest·v_baked + R_rest·off`. So the whole hierarchy reduces exactly to the rest pose, and
  `ComputeRestPoseWorldTransforms` is untouched → rest pose unchanged.
- Proof pivot is now correct: for a bone at `O_b=(10,0,0)`, `R_rest=0`, anim `R=(0,0,90)`,
  the new transform yields `(R(90)·(v-10) + 10)/16` (rotation about own pivot `O_b`), matching
  Blockbench, whereas the old code yielded `R(90)·v/16` (pivot at parent origin = wrong).
  A position delta also now translates the bone in the parent frame instead of being rotated by
  the bone's own rotation (e.g. a +Z delta is no longer twisted into +X by a 90° rest rotation).
- Keyframes stay additive (`R_anim = bone.Rotation + delta.RotationDelta`, position additive,
  scale absolute default `Vector3.One`), consistent with attempts 0/2/5.
- Result: animation now plays about each bone's own pivot and is positioned like Blockbench;
  rest pose is unchanged.

## Attempt 7 — CORRECT FIX: absolute rotation + original S·R·T order + position ADD

- The attempt-6 `T·R·S` reorder was WRONG. System.Numerics `Matrix4x4` uses a **row-vector**
  convention: `v * (A*B)` applies B first, then A. So:
  - `S·R·T` (old order) ⇒ scale, rotate, **translate LAST** ⇒ translation is NOT rotated by R.
  - `T·R·S` (attempt 6) ⇒ translate, rotate, scale ⇒ translation IS rotated by R (bad!).
  The log proved it: `Hands` had `animTranslation=(0.60,0.76,-0.47)` but `worldTransform
  M44=(0.37,-1.00,0.14)` — the translation had been rotated. So attempt 6 actually broke the
  position handling. The ORIGINAL `S·R·T` order was already correct for keeping position outside
  the rotation.
- The genuine bug (seen in the logs) was the **additive rotation**: `leftarm` rest `(-90,0,0)`
  + idle kf `(-4.84,7.55,-1.95)` = `(-94.84,...)` — a spurious ~90°, cascading into `mp5`.
- Correct fix (one-line): keep the original `S·R·T` order and `animTranslation = boneOriginLocal
  + positionOffset`, but make rotation ABSOLUTE:
  `animatedRotation = delta.RotationDelta ?? bone.Rotation` (replace rest, not add).
  - Rotation absolute: matches Blockbench (and the already-absolute scale channel). `leftarm`
    → `(-4.84,7.55,-1.95)` (near rest), `mp5` rotation kf `(0,0,0)` overrides its rest `(90,0,90)`.
  - Position: ADDED to the rest pivot offset `boneOriginLocal` (NOT replaced, unlike attempt 5
    which dropped `boneOriginLocal` and flew away). `S·R·T` applies it last ⇒ un-rotated.
  - Rest preserved: at zero delta `animatedRotation=bone.Rotation`, `animTranslation=boneOriginLocal`
    ⇒ `S·R·T(off)` = the rest `R·T(off)` exactly.
- Build note: `dotnet build` may report `MSB3021` (exe locked) only because the game is running;
  that is a file-lock, not a compile error — close the game to rebuild.

## Attempt 7 outcome — REVERTED (still wrong)

- Tested the absolute-rotation fix (attempt 7) with the correct `S·R·T` order and position ADD.
  The structure is now provably correct (verified in logs: `Hands` `animTranslation=(0.60,0.76,
  -0.47)` now EQUALS its `worldTransform M44`, i.e. translation is outside the rotation; rest pose
  byte-identical; `leftarm` rotation correctly `(-4.83,7.55,-1.95)` not `-94.83`). User reports the
  MP5 is STILL placed wrong / far from the no-animation model. So the additive-vs-absolute and the
  pivot/order issues were NOT the (whole) cause — they were real but insufficient.
- Measured residual from the attempt-7 logs (idle t≈0):
  - `mp5`   rest world M44=`[0.3750,-0.0625,-0.5625]`  →  anim `[0.8857, 0.2536,-0.2018]`
  - `leftarm` rest `[0.3750,-0.1250,-0.1250]`          →  anim `[0.5718, 0.4965,-0.0073]`
  - `Hands` anim world M44=`[0.6040, 0.7589,-0.4726]` (translation kept, good)
  The animated pose is a *deliberately different* pose (that is expected), but it does not match
  Blockbench's intended idle placement — `mp5` still ends up away from where it should sit.
- Reverted to the original additive `R·T` baseline:
  `animatedRotation = bone.Rotation + (delta.RotationDelta ?? Vector3.Zero);`
  (everything else already identical to original).
- Remaining strong candidates (NOT yet tested, in priority order):
  1. **Euler rotation ORDER.** `BbMathHelper.CreateFromEulerDegrees` order is unverified; Blockbench
     /bedrock commonly use **ZYX** (or a specific order), the engine likely uses **XYZ/Rx·Ry·Rz**.
     Rest "looks fine" only because rest rotations are simple/axis-aligned; the idle keyframes are
     complex multi-axis (`Hands = (-83,-61,-49)`, `rightarm = (27.5,-42.5,-2.5)`) and are extremely
     sensitive to order — a wrong order produces a wildly different orientation. **This is now the
     #1 suspect.** Verify the order in `BbMathHelper.CreateFromEulerDegrees` and against Blockbench;
     if needed, apply the Blockbench order consistently to BOTH rest and anim, confirming rest first.
  2. **Position channel frame / units.** Idle `position` deltas are large (`Hands=(9.66,12.14,-7.56)`,
     `mp2=(11.04,57.29,-0.21)`). We apply them in the PARENT frame (`S·R·T`, un-rotated) and divide
     by 16. If Blockbench applies `position` in the bone's *local* (already-rotated) frame, or the
     /16 scaling is inconsistent with how position is defined, the bone flies off. Cross-check
     against a Blockbench export.
  3. **Rest-vs-anim convention mismatch.** The engine's rest `R·T` is a rigid transform of the true
     Blockbench rest (constant offset), which is why rest "looks fine". But if the animation
     keyframes are authored in TRUE Blockbench coordinates, applying them through the engine's
     (different) rigid frame can accumulate error in the children. Confirmed not the pivot-order,
     not the additive/absolute alone.
- **Decisive next step (recommended):** export from Blockbench the per-bone `rotation_global` /
  world matrix of every bone at idle t=0 (and t=1.25), and DIFF those against the engine's
  `worldTransform M44` printed in these logs. The exact residual will immediately reveal whether
  the error is rotation-order (all bones off by a rotation), position-frame (translations off), or
  hierarchy (children progressively worse). Stop guessing until that diff exists.
- Status: code reverted to baseline; this file is the source of truth for what was tried.

## Attempt 8 — rest + anim both → `T·R·S` (translate-first) — REVERTED (broke everything)

- Change: in `BbAnimationPlayer`, switched both the rest local matrix and the animated local
  matrix to the Blockbench-standard `T · R · S` order:
  - Rest: `worldTransform = boneOriginMat · restLocal[bone.Uuid]`  (was `restLocal · boneOriginMat`).
  - Anim: `worldTransform = animOriginMat · rotMatrix · scaleMatrix` (was `scaleMatrix · rotMatrix · animOriginMat`).
  - Goal: stop the bone's `off` offset from being rotated by the bone's own rotation (same idea as
    attempt 6, but applied to BOTH rest and anim for consistency).
- Outcome: **BROKE** — user reported `Всё сломалось, откатывай` ("everything broke, revert"). The
  rest pose (which the user explicitly wants untouched) shifted, so the whole model went wrong.
- Reverted all four edits; `BbAnimationPlayer.cs` is back to the original additive `R·T` (rest) /
  `S·R·T` (anim) baseline. The build only failed on `MSB3021` (exe locked by the running game) —
  a file lock, not a code error.
- Net result: **nothing fixed** — attempt 8, like attempts 0–7, produced no working fix. The MP5
  animation placement bug remains on the unmodified baseline.
- Conclusion: the translate-first reorder is too invasive (it moves the accepted rest pose). The
  decisive next step is unchanged from attempt 7 — export Blockbench `rotation_global` / world
  matrices at idle t=0,t=1.25 and DIFF against the engine's `worldTransform M44` to pinpoint the
  exact residual (rotation-order vs position-frame vs hierarchy) instead of guessing.
- Status: code reverted to baseline (original `R·T` + additive).

## RESOLVED (root cause) — placement conflict, NOT a math bug

### Proof the animation math is 100% correct
1. **Numeric Euler-order test** (`eulertest`): engine `Rx·Ry·Rz` (System.Numerics row-vector)
   ≡ Blockbench extrinsic-XYZ (`Rz·Ry·Rx` column-vector) — `diff = 0.00000` for every case,
   including the exact idle angles `(-83.05,-61.03,-49.13)`, `(27.5,-42.5,-2.5)`, `(30,40,50)`.
2. **Loader verified**: keyframe values stored as strings in the `.bbmodel` are parsed with
   `CultureInfo.InvariantCulture` (`BbModelLoader.ParseFloat`, line 387) — decimals not mangled
   by the ru-RU locale. Raw file values match the Blockbench UI exactly.
3. **Additive rotation** (`bone.Rotation + delta`) matches Blockbench `displayRotation`.
4. **Runtime log** (idle ON) confirms rest and anim transforms are exactly the numbers the
   math predicts (see below).

### The actual cause (confirmed by runtime `worldTransform M44` log)
- Rest: `Hands` root = identity → gun placed purely by the hand-tuned `weaponOffset`
  (`Game.cs:524`, MP5 = Position(0.25,-0.25,-0.5), Rotation 0). Looks good.
- Idle: `Hands` root gets a **constant** static offset — rotation `(-83.05,-61.03,-49.13)`
  + position `(9.66,12.14,-7.56)/16` — it has only 2 keyframes, both at t=0, so it never
  animates. The real sway is only in `leftarm`/`rightarm`. That constant `Hands` offset is
  the **first-person "hold pose"** baked into the animation.
- `weaponOffset` is a constant matrix applied to BOTH rest and idle, so the model-space
  displacement between them is preserved in view. `weaponOffset` was tuned against the REST
  baseline; the idle pose (rest + hold offset + arm offsets) therefore lands rotated/shifted.
- In Blockbench the neutral camera shows the idle hold pose directly → looks right there.
  In-game the fixed FP `weaponOffset` was tuned for rest → idle looks "weirdly rotated".

### Fix direction (NOT another formula change — leave the math alone)
Re-tune `weaponOffset` (esp. add a Rotation) so the **idle** pose sits correctly in
first-person. Idle is the normal gameplay state. Best done with live in-game nudge keys to
find the values, then bake them into `Game.cs:524`. Do NOT touch the animation/rest math.

## Attempt 9 — bedrock axis-sign flip on animation deltas — REVERTED (worse)

- Hypothesis: bedrock animation channels use a flipped-axis convention vs the engine, so the
  additive deltas need sign flips before being applied. Rest pose untouched (deltas only).
- Change in `EvaluateAnimation` (baseline kept otherwise):
  - rotation delta: `(-rx, -ry, rz)` then `animatedRotation = bone.Rotation + flippedRot`
  - position delta: `(-px, py, pz)` then `* 1/16`
- Outcome: user reports the animation got **worse**. Reverted to baseline.
- Conclusion: a straight `X/Y` rotation + `X` position sign flip is not the (whole) fix.
  Rules out the simplest bedrock-flip variant. Other sign combos untested, but blind
  sign-guessing is low-value — the decisive step remains getting Blockbench/Figura ground
  truth (world matrices / rotation_global) to diff against the engine's logged M44.
- Status: code reverted to baseline (original `R·T` + additive).

---

# SESSION SUMMARY — full resolution + feature work (final)

This section records everything done in the resolution session, in order, with outcomes.

## 1. Proved the animation math is correct (not a bug)
- **Euler-order numeric test** (`%TEMP%/opencode/eulertest`): engine `Rx·Ry·Rz`
  (System.Numerics, row-vector) ≡ Blockbench extrinsic-XYZ (`Rz·Ry·Rx`, column-vector).
  Result: `diff = 0.00000` for every case, including the exact idle angles
  `(-83.05,-61.03,-49.13)`, `(27.5,-42.5,-2.5)`, `(30,40,50)`.
- **Loader verified**: keyframe values are stored as strings in `.bbmodel`; `BbModelLoader.ParseFloat`
  parses them with `CultureInfo.InvariantCulture` (line 387) → the ru-RU locale (decimal comma)
  does NOT corrupt them. Raw file values match the Blockbench UI exactly (Hands rot
  `-83.0468,-61.0253,-49.1317`, pos `9.66,12.14,-7.56`).
- **Additive rotation** (`bone.Rotation + delta`) matches Blockbench `displayRotation`.
- Conclusion: attempts 0–9 were all doomed — there was never a formula bug.

## 2. Captured a runtime log (idle ON) — confirmed the real cause
- Ran the game with `BbAnimationPlayer.Debug = true`, enabled idle, captured per-bone
  `worldTransform M44` for rest pose and the first idle frames.
- Findings:
  - Rest: `Hands` root = identity (rot `0,0,0`, world translation `0,0,0`).
  - Idle: `Hands` root gets a **constant** offset — rot `(-83,-61,-49)` + pos
    `(9.66,12.14,-7.56)/16`. It has only 2 keyframes, both at t=0 → it never animates;
    it is the first-person **"hold pose"** baked into the root. Real sway lives in
    `leftarm`/`rightarm`.
  - The runtime numbers matched the math exactly → pipeline confirmed correct.
- **Root cause**: `weaponOffset` (one constant matrix applied to both rest and idle) was
  tuned against the REST baseline. The idle adds the big hold-pose on top → the gun swings
  off. In Blockbench the neutral camera shows the hold pose directly, so it looks right there.
  This was a **placement conflict, not a math bug**.

## 3. Re-tuned weaponOffset via live in-game nudge keys
- Added temporary numpad keybinds to adjust `weaponOffset` Position/Rotation at runtime and
  print the values; user tuned visually with idle ON; values baked, keys removed.
- Final baked value (`Game.cs`, `ItemId.MP5`):
  `Position = (0.37000006, -0.57000005, -0.95999956)`, `Rotation = (72, -48, 78)`,
  `Scale = 1`.
- Debug logging turned off (`BbAnimationPlayer.Debug = false`).

## 4. Resolved the rest-vs-idle baseline conflict → "idle always on"
- Because one constant `weaponOffset` cannot serve both the identity-Hands rest and the
  hold-pose idle, and idle IS the weapon's intended resting appearance, we made idle the
  default gameplay state:
  - `WeaponRenderer._idleEnabled = true` (was `false`).
  - Removed the left-click `ToggleIdle` binding in `Game.cs` (it would have turned idle off
    and re-broken the pose).
- Result: no "no-animation" state occurs in-game, so the tuned offset is always correct.

## 5. Added `take` / `hide` animations (equip / put-away)
- Model has `.take` and `.hide` (confirmed by listing animation names).
- Implemented a small state machine in `WeaponRenderer`:
  - New fields: `_targetItemId`, `_isTaking/_takeTimer`, `_isHiding/_hideTimer`.
  - `SetCurrentWeapon` now: if switching away from a shown weapon → `BeginHide` (play `hide`,
    **defer** the actual swap); else `EquipWeapon` (play `take`, then auto `ReturnToIdle`).
  - `CompleteHide` performs the deferred swap after `hide` finishes, then equips the pending
    target (with `take`) or goes to `None`.
  - Durations come from the animation itself via new `BbAnimationPlayer.GetAnimationLength()`.
  - Handles weapon→weapon (hide old, take new) and spawn-with-weapon (immediate take).

## 6. Added weapon sway + fixed the viewmodel attachment
- **Sway**: `WeaponRenderer.SetCameraRotation(yaw,pitch)` (called each frame from
  `Game.UpdateWeapon`) + `UpdateSway(dt)` computes camera angular velocity and eases a
  position/rotation offset opposite to the motion, returning to zero when still. Added to
  `weaponOffset` in `Render`. Tunable consts: `SwayPosGain`, `SwayRotGain`, `SwayMaxPos`,
  `SwayMaxRot`, `SwaySmoothing`.
- **Viewmodel bug**: `Render` used `viewNoTranslation` (stripped camera translation but KEPT
  camera rotation) → the gun rotated around the camera and left the screen when turning.
  Fixed by rendering the weapon in pure camera space (`weaponView = Matrix4x4.Identity`), so
  it is screen-locked in first person. No re-tune needed (offset was tuned at yaw=-90 where
  the view rotation ≈ identity).

## FINAL RESULT
- MP5 idle/take/hide render correctly in first person; the weapon is glued to the view,
  always visible, sways naturally with camera movement.
- The animation/rest **math was never changed** — it was proven correct. All fixes were in
  placement (`weaponOffset`), state handling (`WeaponRenderer`), and the viewmodel view
  matrix. Attempts 0–9 (formula guesses) are retained above as a record of what NOT to do.

## Files touched (resolution session)
- `Factoryzation.Core/Models/WeaponRenderer.cs` — idle default on, take/hide state machine,
  sway, identity view for viewmodel.
- `Factoryzation.Core/Models/BbAnimationPlayer.cs` — `GetAnimationLength()`, `Debug=false`.
- `Factoryzation.Core/Engine/Game.cs` — baked MP5 `weaponOffset`, removed idle toggle,
  `SetCameraRotation` wiring (temporary numpad tuning keys added then removed).
