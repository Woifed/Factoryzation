# AGENTS.md - Factoryzation

## Repository Overview
Воксельная игра (Minecraft + Factorio hybrid). **Основная и актуальная версия — Rust**
(`Cargo.toml`, `crates/`). Старая C#-версия перенесена в `legacy-csharp/` как архив и не
поддерживается — изменения нужно вносить в Rust-код.

## Tech Stack (Rust)
- Rust edition 2024, Cargo workspace
- `wgpu` 0.20 + `winit` 0.30 — рендеринг и окно
- `hecs` 0.10 (в workspace также алиасы `arch`/`archetypes`) — ECS
- `glam`, `image`, `serde`, `rodio`, `fontdue`, `rayon`, `flate2`

## Project Structure
```
Cargo.toml / Cargo.lock
crates/
  factoryzation-common/   домен, Fix64/математика, блоки, Chunk, мешеры, ECS-компоненты, сетевые пакеты
  factoryzation-engine/   рендеринг, аудио, шрифты, ResourceLocator, диагностика,
                          моддинг: ModLoader/Mod/ModRegistry/SystemScheduler/EventBus (src/modding/)
  factoryzation-game/     VoxelWorld, генераторы, ECS-системы, контент, сохранения,
                          игра как мод движка (game_mod.rs, ecs/core_systems.rs)
  factoryzation-server/   Networking/MultiplayerPeer, координатная обфускация, Hosting/*
  factoryzation-client/   exe: engine (Game, рендереры, HUD, меню), models (bbmodel), main.rs
mods/                     каталог дисковых модов (см. mods/README.md)
legacy-csharp/ старый C#-код (архив, не развивается)
```

## Modding
- Движок (`factoryzation-engine::modding`) не содержит игровой логики: всё «игровое»
  подключается как мод — объект, реализующий трейт `Mod` (жизненный цикл
  `load → init → tick → shutdown`, манифест `ModManifest`/`ModId`, `mod.json`).
- У манифеста есть сторона `side` (`client`/`server`/`global`, по умолчанию
  `global`): глобальные моды сверяются в сетевом рукопожатии (`ModList`/`ModReject`
  в `MultiplayerPeer`), клиент с несовпадающим набором не подключается.
- Игра — встроенный глобальный мод `factoryzation` («Базовый мод»,
  `factoryzation-game::GameMod`): в `init`
  регистрирует ядроигровые ECS-системы (`ecs/core_systems.rs`) в общий
  `SystemScheduler`; внешние моды добавляют свои системы в тот же пайплайн
  (стадии PreUpdate/Update/PostUpdate, порядок внутри стадии — порядок регистрации).
- Общие сервисы (`SystemScheduler`, `EventBus`) владеет `ModRegistry`; клиент
  (`Game::boot_mods`) бутстрапит реестр, `WorldFacade::with_services` переиспользует
  те же ячейки. Дисковые моды из `mods/` (датамоды и `cdylib` с символом
  `fz_mod_create`) — ошибки нефатальны, игра продолжает без них.
- Демо: `cargo run -p factoryzation-engine --example modding_demo`.

## Build
```bash
cargo build --release -p factoryzation-client
cargo test
```

`dist-rust/` — локальная папка дистрибутива (exe + ассеты + saves), в git не хранится.

## Legacy C#
`legacy-csharp/` содержит старую версию на .NET 10 / Silk.NET / Arch ECS и её `AGENTS.md`.
Она полезна только как справка по перенесённым механикам.
