// Оверлей GUI-панели модов: рендер декларативного дерева виджетов.
//
// Данные приходят из `ModGuiRegistry::snapshot()` (поле `mod_gui` снапшота),
// действия уходят назад через IPC `mod_gui_action`/`mod_gui_close`. Панель
// закрывается крестиком или Escape (Escape обрабатывает Rust и закрывает все
// панели разом).
import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { send } from './ipc';
import { getComponent } from './modapi';
import type { ModPanelView, ModWidget } from './types';

const panelStyle: CSSProperties = {
  background: 'rgba(18, 20, 28, 0.94)',
  border: '1px solid rgba(120, 140, 180, 0.45)',
  borderRadius: 8,
  boxShadow: '0 10px 34px rgba(0, 0, 0, 0.55)',
  color: '#e8ecf5',
  fontFamily: 'system-ui, "Segoe UI", sans-serif',
  fontSize: 14,
  minWidth: 260,
  maxWidth: 460,
  padding: '10px 12px 12px',
};

const labelStyle: CSSProperties = { color: '#aeb8cc' };

const buttonStyle: CSSProperties = {
  background: '#2c3550',
  border: '1px solid #46527a',
  borderRadius: 5,
  color: '#e8ecf5',
  cursor: 'pointer',
  padding: '5px 12px',
  font: 'inherit',
};

const inputStyle: CSSProperties = {
  background: '#141824',
  border: '1px solid #3a4463',
  borderRadius: 4,
  color: '#e8ecf5',
  padding: '4px 6px',
  font: 'inherit',
};

/** Путь к ресурсу мода: абсолютный/внешний — как есть, иначе `/mod/<id>/…`. */
function resolveSrc(panel: ModPanelView, src: string): string {
  if (/^[a-z][a-z0-9+.-]*:/i.test(src) || src.startsWith('/')) return src;
  return `/mod/${panel.mod}/${src}`;
}

function Slider({
  w,
  panel,
  emit,
}: {
  w: Extract<ModWidget, { type: 'slider' }>;
  panel: ModPanelView;
  emit: (action: string, value: unknown) => void;
}) {
  const [value, setValue] = useState(w.value ?? 0);
  // Снапшот с нового значения подхватываем только когда не тянем ползунок.
  const dragging = useRef(false);
  useEffect(() => {
    if (!dragging.current) setValue(w.value ?? 0);
  }, [w.value]);
  return (
    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
      {w.label ? <span style={{ ...labelStyle, minWidth: 90 }}>{w.label}</span> : null}
      <input
        type="range"
        min={w.min}
        max={w.max}
        step={(w.max - w.min) / 200 || 0.01}
        value={value}
        onPointerDown={() => (dragging.current = true)}
        onPointerUp={() => (dragging.current = false)}
        onChange={(e) => {
          const next = Number(e.target.value);
          setValue(next);
          emit(w.action, next);
        }}
        style={{ flex: 1 }}
      />
      <span style={{ ...labelStyle, minWidth: 44, textAlign: 'right' }}>
        {Number(value.toFixed(3))}
      </span>
    </label>
  );
}

function TextField({
  w,
  panel,
  emit,
}: {
  w: Extract<ModWidget, { type: 'textfield' }>;
  panel: ModPanelView;
  emit: (action: string, value: unknown) => void;
}) {
  const [text, setText] = useState(w.value ?? '');
  const last = useRef(w.value ?? '');
  useEffect(() => {
    const next = w.value ?? '';
    // Подхватываем внешнее значение (например, мод сбросил поле), только
    // когда пользователь сейчас не редактирует.
    if (next !== last.current && document.activeElement?.tagName !== 'INPUT') {
      last.current = next;
      setText(next);
    }
  }, [w.value]);
  const commit = () => {
    if (text === last.current) return;
    last.current = text;
    emit(w.action, text);
  };
  return (
    <input
      style={{ ...inputStyle, width: '100%' }}
      placeholder={w.placeholder ?? ''}
      value={text}
      onChange={(e) => setText(e.target.value)}
      onKeyDown={(e) => {
        // Не даём Escape/E дойти до глобальных обработчиков игры.
        e.stopPropagation();
        if (e.key === 'Enter') commit();
      }}
      onBlur={commit}
    />
  );
}

function Widget({ w, panel }: { w: ModWidget; panel: ModPanelView }) {
  const emit = (action: string, value: unknown) =>
    send({ type: 'mod_gui_action', mod: panel.mod, panel: panel.id, action, value });

  const custom = getComponent(w.type);
  if (custom) return <>{custom({ widget: w, panel, emit })}</>;

  switch (w.type) {
    case 'row':
      return (
        <div style={{ display: 'flex', flexDirection: 'row', gap: 8, alignItems: 'center' }}>
          {w.children.map((child, i) => (
            <Widget key={i} w={child} panel={panel} />
          ))}
        </div>
      );
    case 'column':
      return (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
          {w.children.map((child, i) => (
            <Widget key={i} w={child} panel={panel} />
          ))}
        </div>
      );
    case 'label':
      return <div>{w.text}</div>;
    case 'button':
      return (
        <button
          type="button"
          style={{
            ...buttonStyle,
            opacity: w.disabled ? 0.45 : 1,
            cursor: w.disabled ? 'default' : 'pointer',
          }}
          disabled={!!w.disabled}
          onClick={() => emit(w.action, null)}
        >
          {w.text}
        </button>
      );
    case 'checkbox':
      return (
        <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
          <input
            type="checkbox"
            defaultChecked={!!w.checked}
            onChange={(e) => emit(w.action, e.target.checked)}
          />
          <span>{w.label}</span>
        </label>
      );
    case 'slider':
      return <Slider w={w} panel={panel} emit={emit} />;
    case 'textfield':
      return <TextField w={w} panel={panel} emit={emit} />;
    case 'progress': {
      const frac = Math.max(0, Math.min(1, w.value ?? 1));
      return (
        <div>
          {w.label ? <div style={{ ...labelStyle, marginBottom: 3 }}>{w.label}</div> : null}
          <div
            style={{
              background: '#141824',
              border: '1px solid #3a4463',
              borderRadius: 4,
              height: 12,
              overflow: 'hidden',
            }}
          >
            <div
              style={{
                background: '#5b8cff',
                height: '100%',
                width: `${frac * 100}%`,
                transition: 'width 120ms linear',
              }}
            />
          </div>
        </div>
      );
    }
    case 'image':
      return (
        <img
          src={resolveSrc(panel, w.src)}
          width={w.width ?? undefined}
          height={w.height ?? undefined}
          alt=""
          draggable={false}
          style={{ imageRendering: 'pixelated', borderRadius: 3 }}
        />
      );
    case 'spacer':
      return <div style={{ height: w.size ?? 8 }} />;
    default:
      return null;
  }
}

function Panel({ panel }: { panel: ModPanelView }) {
  const close = () =>
    send({ type: 'mod_gui_close', mod: panel.mod, panel: panel.id });
  return (
    <section
      style={{
        ...panelStyle,
        width: panel.width ? `${panel.width}px` : undefined,
        boxSizing: 'border-box',
      }}
    >
      <header
        style={{
          alignItems: 'center',
          borderBottom: '1px solid rgba(120, 140, 180, 0.28)',
          display: 'flex',
          justifyContent: 'space-between',
          marginBottom: 8,
          paddingBottom: 6,
        }}
      >
        <strong style={{ fontSize: 15 }}>{panel.title || panel.id}</strong>
        <button
          type="button"
          onClick={close}
          aria-label="Закрыть"
          style={{
            ...buttonStyle,
            background: 'transparent',
            border: 'none',
            color: '#93a0bb',
            fontSize: 16,
            lineHeight: 1,
            padding: '0 4px',
          }}
        >
          ×
        </button>
      </header>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        {panel.widgets.map((w, i) => (
          <Widget key={i} w={w} panel={panel} />
        ))}
      </div>
    </section>
  );
}

export function ModGui({ panels }: { panels: ModPanelView[] }) {
  return (
    <div
      style={{
        alignItems: 'flex-start',
        display: 'flex',
        flexWrap: 'wrap',
        gap: 14,
        inset: 0,
        justifyContent: 'center',
        overflow: 'auto',
        padding: '10vh 24px 24px',
        pointerEvents: 'auto',
        position: 'absolute',
        zIndex: 40,
      }}
    >
      {panels.map((p) => (
        <Panel key={`${p.mod}/${p.id}`} panel={p} />
      ))}
    </div>
  );
}
