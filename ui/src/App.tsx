import { useEffect, useRef, useState } from 'react';
import { send } from './ipc';
import type { ModPanelView, UiMeta, UiState } from './types';
import { Avatar } from './screens/Avatar';
import { CreateWorld } from './screens/CreateWorld';
import { Hud } from './screens/Hud';
import { Inventory } from './screens/Inventory';
import { MainMenu } from './screens/MainMenu';
import { ModGui } from './ModGui';
import { Mods } from './screens/Mods';
import { MultiplayerConnect } from './screens/MultiplayerConnect';
import { Pause } from './screens/Pause';
import { Settings } from './screens/Settings';
import { WorldSelect } from './screens/WorldSelect';

export function App() {
  const [state, setState] = useState<UiState | null>(null);
  const metaRef = useRef<UiMeta | null>(null);
  const hasStateRef = useRef(false);
  const loadedScriptsRef = useRef<Set<string>>(new Set());

  // UI-скрипты модов (manifest.ui) подгружаются один раз. Файлы отдаёт
  // custom protocol по пути `/mod/<id>/<путь>`.
  useEffect(() => {
    for (const script of state?.mod_ui_scripts ?? []) {
      const key = `${script.mod}:${script.url}`;
      if (loadedScriptsRef.current.has(key)) continue;
      loadedScriptsRef.current.add(key);
      const el = document.createElement('script');
      el.src = script.url;
      el.async = false;
      el.onerror = () => console.error('[FZ UI] mod script failed:', script.url);
      document.head.appendChild(el);
    }
  }, [state?.mod_ui_scripts]);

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
        // Escape внутри полей ввода панелей модов — не закрывает панели.
        if (e.target instanceof HTMLInputElement) return;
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
    case 'Playing': {
      const hud =
        state.hud && state.viewport ? (
          <Hud view={state.hud} meta={state.meta} viewport={state.viewport} />
        ) : null;
      const panels: ModPanelView[] = state.mod_gui ?? [];
      if (!hud && panels.length === 0) return null;
      return (
        <>
          {hud}
          {panels.length > 0 ? <ModGui panels={panels} /> : null}
        </>
      );
    }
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
    case 'Avatars':
      return <Avatar view={state.avatars} />;
    case 'Paused':
      return <Pause />;
    case 'Settings':
      return <Settings view={state.settings} />;
    default:
      return null;
  }
}
