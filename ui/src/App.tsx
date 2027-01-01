import { useEffect, useRef, useState } from 'react';
import { send } from './ipc';
import type { UiMeta, UiState } from './types';
import { CreateWorld } from './screens/CreateWorld';
import { Hud } from './screens/Hud';
import { Inventory } from './screens/Inventory';
import { MainMenu } from './screens/MainMenu';
import { Mods } from './screens/Mods';
import { MultiplayerConnect } from './screens/MultiplayerConnect';
import { Pause } from './screens/Pause';
import { Settings } from './screens/Settings';
import { WorldSelect } from './screens/WorldSelect';

export function App() {
  const [state, setState] = useState<UiState | null>(null);
  const metaRef = useRef<UiMeta | null>(null);
  const hasStateRef = useRef(false);

  useEffect(() => {
    window.__FZ_SET_STATE__ = (json: string) => {
      try {
        const next = JSON.parse(json) as UiState;
        if (next.meta) {
          metaRef.current = next.meta;
        } else if (metaRef.current) {
          // Регулярные снапшоты не содержат статичные метаданные — сохраняем
          // ранее полученные метаданные, чтобы иконки/слайдеры не пропадали.
          next.meta = metaRef.current;
        }
        hasStateRef.current = true;
        setState(next);
      } catch (e) {
        console.error('[FZ UI] invalid state', e);
      }
    };

    // Сообщаем Rust, что обработчик состояния установлен и готов принять
    // первый полный снапшот (с meta). Повторяем до первого ответа на случай,
    // если IPC ещё не успел инициализироваться.
    send({ type: 'ui_ready' });
    let attempts = 0;
    const timer = window.setInterval(() => {
      attempts += 1;
      if (hasStateRef.current || attempts > 25) {
        window.clearInterval(timer);
        return;
      }
      send({ type: 'ui_ready' });
    }, 120);

    return () => {
      window.clearInterval(timer);
      delete window.__FZ_SET_STATE__;
    };
  }, []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      // Автоповтор удерживаемой клавиши не должен превращаться в поток
      // переключений состояний (пауза/инвентарь/чат).
      if (e.repeat) return;
      if (e.key === 'Escape') {
        e.preventDefault();
        send({ type: 'escape' });
        return;
      }
      if (e.key === 'F11') {
        e.preventDefault();
        send({ type: 'toggle_fullscreen' });
        return;
      }
      const inInput = e.target instanceof HTMLInputElement;
      if (
        !inInput &&
        !state?.hud?.chat.open &&
        (e.key === 'e' || e.key === 'E' || e.key === 'у' || e.key === 'У')
      ) {
        if (state?.screen === 'Playing') {
          e.preventDefault();
          send({ type: 'inv_toggle' });
        }
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [state?.screen, state?.hud?.chat.open]);

  if (!state || !state.meta) return null;

  if (state.inventory_open && state.screen === 'Playing' && state.inventory) {
    return <Inventory view={state.inventory} meta={state.meta} />;
  }

  switch (state.screen) {
    case 'Playing':
      return state.hud && state.viewport ? (
        <Hud view={state.hud} meta={state.meta} viewport={state.viewport} />
      ) : null;
    case 'MainMenu':
      return <MainMenu />;
    case 'WorldSelect':
      return <WorldSelect view={state.world_select} />;
    case 'CreateWorld':
      return <CreateWorld view={state.create_world} meta={state.meta} />;
    case 'MultiplayerConnect':
      return <MultiplayerConnect view={state.multiplayer} />;
    case 'Mods':
      return <Mods view={state.mods} />;
    case 'Paused':
      return <Pause />;
    case 'Settings':
      return <Settings view={state.settings} />;
    default:
      return null;
  }
}
