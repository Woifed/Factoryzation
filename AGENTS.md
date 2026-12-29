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
  factoryzation-engine/   рендеринг, аудио, шрифты, ResourceLocator, диагностика
  factoryzation-game/     VoxelWorld, генераторы, ECS-системы, контент, сохранения
  factoryzation-server/   Networking/MultiplayerPeer, координатная обфускация, Hosting/*
  factoryzation-client/   exe: engine (Game, рендереры, HUD, меню), models (bbmodel), main.rs
legacy-csharp/ старый C#-код (архив, не развивается)
```

## Build
```bash
cargo build --release -p factoryzation-client
cargo test
```

`dist-rust/` — локальная папка дистрибутива (exe + ассеты + saves), в git не хранится.

## Legacy C#
`legacy-csharp/` содержит старую версию на .NET 10 / Silk.NET / Arch ECS и её `AGENTS.md`.
Она полезна только как справка по перенесённым механикам.
