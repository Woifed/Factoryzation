# Factoryzation

Воксельная игра (Minecraft + Factorio hybrid).

## Актуальная версия — Rust

Основная кодовая база проекта теперь на **Rust**. Workspace расположен в корне репозитория:

```
Cargo.toml
crates/
  factoryzation-common/   — домен, фиксированная математика, блоки, ECS-компоненты, сетевые пакеты
  factoryzation-engine/   — рендеринг (wgpu), аудио, шрифты, диагностика
  factoryzation-game/     — симуляция мира, генераторы, ECS-системы, сохранения
  factoryzation-server/   — сетевая часть и авторитетные сервисы хоста
  factoryzation-client/   — клиент (exe): wgpu + winit, рендереры, HUD, меню, модели
```

Сборка и проверка:

```bash
cargo build --release -p factoryzation-client
cargo test
```

Готовый дистрибутив с ассетами и exe собирается в `dist-rust/` (папка не хранится в git).

## Устаревшая версия — C# (legacy)

Старая C#-версия (`.NET 10`, Silk.NET/OpenGL, Arch ECS) больше не развивается и перенесена в
[`legacy-csharp/`](legacy-csharp/README.md) как архив. Она оставлена для истории и справки;
добавлять новые функции и исправлять баги нужно в Rust-версии.
