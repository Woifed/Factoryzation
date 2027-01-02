// Публичный API модов в WebView: регистрирует кастомные виджеты панелей.
//
// Мод подключает свой JS через `manifest.ui` (файл отдаётся по
// `/mod/<id>/<path>`) и вызывает `window.FZ.registerComponent(kind, factory)`,
// чтобы дорисовать собственный виджет там, где в JSON панели стоит
// `{"type": "<kind>"}`. Незнакомый тип без регистрации игнорируется.
import type { ReactNode } from 'react';
import { send } from './ipc';
import type { ModPanelView, ModWidget } from './types';

export interface ModComponentProps {
  widget: ModWidget;
  panel: ModPanelView;
  /** Отправить моду событие: код из `action` виджета + значение. */
  emit: (action: string, value: unknown) => void;
}

export type ModComponentFactory = (props: ModComponentProps) => ReactNode;

const registry = new Map<string, ModComponentFactory>();

export function registerComponent(kind: string, factory: ModComponentFactory): void {
  registry.set(kind, factory);
}

export function getComponent(kind: string): ModComponentFactory | undefined {
  return registry.get(kind);
}

declare global {
  interface Window {
    FZ?: {
      registerComponent: (kind: string, factory: ModComponentFactory) => void;
      send: (action: Record<string, unknown>) => void;
    };
  }
}

// Объявляется до загрузки скриптов модов (они подгружаются после первого
// снапшота состояния, т.е. строго после выполнения этого модуля).
window.FZ = { registerComponent, send };
