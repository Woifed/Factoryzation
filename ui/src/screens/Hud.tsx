import { memo, useEffect, useMemo, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { send } from '../ipc';
import { SlotIcon, slotName } from '../icons';
import type { HudView, SlotStack, UiMeta, Viewport } from '../types';

// Геометрия повторяет старый Rust-рендер HUD в NDC-координатах
// (x ∈ [-1, 1] слева направо, y ∈ [-1, 1] снизу вверх).
const SLOT_W = 0.08;
const SLOT_GAP = 0.006;
const SLOT_H = (SLOT_W * 8) / 5;
const HOTBAR_COUNT = 9;
const HOTBAR_TOTAL_W = HOTBAR_COUNT * SLOT_W + (HOTBAR_COUNT - 1) * SLOT_GAP;
const HOTBAR_START_X = -HOTBAR_TOTAL_W / 2;
const HOTBAR_START_Y = -0.85;

const CHAT_PX = 0.006;
const CHAT_LINE_H = 6 * CHAT_PX;
const CHAT_LINE_GAP = 2.5 * CHAT_PX;
const CHAT_ROW_H = CHAT_LINE_H + CHAT_LINE_GAP;
const CHAT_X = -0.97;
const CHAT_BASE_Y = -0.66;
const CHAT_PANEL_X = -0.98;
const CHAT_PANEL_W = 1.62;
const CHAT_PANEL_BOTTOM = CHAT_BASE_Y - CHAT_LINE_H - 0.01;
const CHAT_MAX_LINES_OPEN = 12;
const CHAT_MAX_LINES_CLOSED = 8;
const CHAT_FADE_TIME = 10.0;

/** Приблизительная ширина текста как в Rust text_helper (4*scale на символ, 2*scale на пробел). */
function measureNdc(text: string, scale: number): number {
  let width = 0;
  for (const ch of text) {
    width += ch === ' ' ? scale * 2 : scale * 4;
  }
  return width;
}

function ndcColor(color: [number, number, number]): string {
  const r = Math.round(Math.min(1, Math.max(0, color[0])) * 255);
  const g = Math.round(Math.min(1, Math.max(0, color[1])) * 255);
  const b = Math.round(Math.min(1, Math.max(0, color[2])) * 255);
  return `rgb(${r}, ${g}, ${b})`;
}

interface CoordMap {
  W: number;
  H: number;
  x: (v: number) => number;
  yb: (v: number) => number;
  w: (v: number) => number;
  h: (v: number) => number;
}

function makeCoords(viewport: Viewport): CoordMap {
  const W = Math.max(1, viewport.width);
  const H = Math.max(1, viewport.height);
  return {
    W,
    H,
    x: (v) => ((v + 1) / 2) * W,
    yb: (v) => ((v + 1) / 2) * H,
    w: (v) => (v / 2) * W,
    h: (v) => (v / 2) * H,
  };
}

interface HotbarSlotProps {
  index: number;
  stack: SlotStack;
  selected: boolean;
  meta: UiMeta;
  coords: CoordMap;
  onSelect: (slot: number) => void;
  onHover: (slot: number | null) => void;
}

const HotbarSlot = memo(function HotbarSlot({
  index,
  stack,
  selected,
  meta,
  coords,
  onSelect,
  onHover,
}: HotbarSlotProps) {
  const sx = HOTBAR_START_X + index * (SLOT_W + SLOT_GAP);
  const widthPx = coords.w(SLOT_W);
  const heightPx = coords.h(SLOT_H);
  const iconSize = Math.max(16, Math.min(widthPx, heightPx) * 0.72);
  const hasContent = stack.block !== 0 || stack.item !== 0;

  const style: CSSProperties = {
    position: 'absolute',
    left: coords.x(sx),
    bottom: coords.yb(HOTBAR_START_Y),
    width: widthPx,
    height: heightPx,
    background: selected ? 'rgba(230, 230, 230, 0.9)' : 'rgba(51, 51, 51, 0.7)',
    display: 'flex',
    alignItems: 'center',
    justifyContent: 'center',
    userSelect: 'none',
    cursor: 'pointer',
  };

  return (
    <div
      style={style}
      data-hotbar-slot={index}
      onPointerDown={(e) => {
        e.preventDefault();
        e.stopPropagation();
        onSelect(index);
      }}
      onPointerEnter={() => onHover(index)}
      onPointerLeave={() => onHover(null)}
      onContextMenu={(e) => e.preventDefault()}
    >
      {hasContent && <SlotIcon stack={stack} meta={meta} size={Math.round(iconSize)} />}
      {stack.count > 1 && (
        <span
          style={{
            position: 'absolute',
            right: widthPx * 0.05,
            bottom: heightPx * 0.02,
            fontSize: Math.max(10, heightPx * 0.2),
            lineHeight: 1,
            fontWeight: 700,
            color: '#fff',
            textShadow: '0 1px 2px #000',
            pointerEvents: 'none',
          }}
        >
          {stack.count}
        </span>
      )}
    </div>
  );
});

function Hotbar({
  view,
  meta,
  coords,
}: {
  view: HudView['hotbar'];
  meta: UiMeta;
  coords: CoordMap;
}) {
  const [hovered, setHovered] = useState<number | null>(null);

  const slots = useMemo(() => {
    const out: SlotStack[] = [];
    for (let i = 0; i < HOTBAR_COUNT; i += 1) {
      out.push(view.slots[i] ?? { block: 0, item: 0, count: 0 });
    }
    return out;
  }, [view.slots]);

  const handleSelect = (slot: number) => {
    send({ type: 'select_slot', slot });
  };

  const hoveredStack = hovered != null ? slots[hovered] : null;
  const hoveredName = hoveredStack ? slotName(hoveredStack, meta) : null;
  const hoveredX =
    hovered != null
      ? HOTBAR_START_X + hovered * (SLOT_W + SLOT_GAP) + SLOT_W / 2
      : 0;

  const showBar = view.mining_time > 0 && view.mining_progress > 0;
  const fill = showBar ? Math.min(1, view.mining_progress / view.mining_time) : 0;
  const barW = 0.12;
  const barH = 0.008;
  const barX = -barW / 2;
  const barY = HOTBAR_START_Y + SLOT_H + 0.02;

  return (
    <>
      {slots.map((stack, i) => (
        <HotbarSlot
          key={i}
          index={i}
          stack={stack}
          selected={i === view.selected_slot}
          meta={meta}
          coords={coords}
          onSelect={handleSelect}
          onHover={setHovered}
        />
      ))}

      {hoveredName && (
        <div
          style={{
            position: 'absolute',
            left: coords.x(hoveredX),
            bottom: coords.yb(HOTBAR_START_Y + SLOT_H) + 6,
            transform: 'translateX(-50%)',
            padding: '2px 6px',
            background: 'rgba(20, 20, 31, 0.92)',
            color: '#fff',
            fontSize: Math.max(11, coords.h(0.016)),
            lineHeight: 1.2,
            whiteSpace: 'nowrap',
            pointerEvents: 'none',
            zIndex: 10,
          }}
        >
          {hoveredName}
        </div>
      )}

      {showBar && (
        <>
          <div
            style={{
              position: 'absolute',
              left: coords.x(barX),
              bottom: coords.yb(barY),
              width: coords.w(barW),
              height: Math.max(2, coords.h(barH)),
              background: 'rgba(25, 25, 25, 0.8)',
              pointerEvents: 'none',
            }}
          />
          <div
            style={{
              position: 'absolute',
              left: coords.x(barX),
              bottom: coords.yb(barY),
              width: coords.w(barW) * fill,
              height: Math.max(2, coords.h(barH)),
              background: 'rgb(230, 76, 26)',
              pointerEvents: 'none',
            }}
          />
        </>
      )}
    </>
  );
}

function Chat({
  view,
  coords,
}: {
  view: HudView['chat'];
  coords: CoordMap;
}) {
  const open = view.open;
  const [draft, setDraft] = useState(view.input);
  const lastSentRef = useRef(view.input);
  const inputRef = useRef<HTMLInputElement>(null);

  // Синхронизация с Rust-состоянием (Tab-подстановка, стрелки/история),
  // не откатывая только что набранный текст на эхо снапшота.
  useEffect(() => {
    if (view.input !== lastSentRef.current) {
      lastSentRef.current = view.input;
      setDraft(view.input);
    }
  }, [view.input]);

  useEffect(() => {
    if (open) {
      lastSentRef.current = view.input;
      setDraft(view.input);
      requestAnimationFrame(() => {
        inputRef.current?.focus();
      });
    } else {
      inputRef.current?.blur();
    }
    // Реагируем только на открытие/закрытие чата.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  if (!open && view.messages.length === 0) return null;
  if (!open) {
    const last = view.messages[view.messages.length - 1];
    if (view.game_time - last.time >= CHAT_FADE_TIME) return null;
  }

  const maxLines = open ? CHAT_MAX_LINES_OPEN : CHAT_MAX_LINES_CLOSED;
  const visibleMessages = view.messages.slice(-maxLines);
  const suggestions = open ? view.suggestions : [];
  const sugCount = suggestions.length;
  const totalLines = visibleMessages.length + sugCount + (open ? 1 : 0);
  if (totalLines === 0) return null;

  const panelH = totalLines * CHAT_ROW_H + 0.02 + CHAT_ROW_H;
  const fontSize = Math.max(10, coords.h(CHAT_LINE_H) * 1.05);
  const lineBoxH = coords.h(CHAT_LINE_H);

  // Позиции подсказок (как в старом рендере: над строкой ввода у курсора).
  let sugBox: {
    left: number;
    bottom: number;
    width: number;
    height: number;
    rows: { label: string; color: string; bottom: number }[];
  } | null = null;
  if (sugCount > 0) {
    const caretX = CHAT_X + measureNdc(`> ${view.input}`, CHAT_PX);
    const labels = suggestions.map((name) => name.replace(/^\//, ''));
    let maxLabelW = 0;
    for (const label of labels) {
      maxLabelW = Math.max(maxLabelW, measureNdc(label, CHAT_PX));
    }
    const sugW = Math.min(maxLabelW + 0.02, 0.6);
    let sugX = Math.min(caretX, 0.64 - sugW);
    if (sugX < -0.97) sugX = -0.97;

    const bottomAnchor = CHAT_BASE_Y + CHAT_ROW_H + CHAT_LINE_H * 0.5;
    const anchors = labels.map(
      (_, s) => bottomAnchor + (sugCount - 1 - s) * CHAT_ROW_H,
    );
    const padY = 0.006;
    const boxTop = anchors[0] + padY;
    const boxBottom = anchors[sugCount - 1] - CHAT_LINE_H - padY;
    const sugH = boxTop - boxBottom;
    sugBox = {
      left: coords.x(sugX),
      bottom: coords.yb(boxBottom),
      width: coords.w(sugW),
      height: coords.h(sugH),
      rows: labels.map((label, s) => ({
        label,
        color: s === view.selected_index ? 'rgb(255, 255, 153)' : 'rgb(179, 217, 255)',
        bottom: anchors[s],
      })),
    };
  }

  return (
    <>
      <div
        style={{
          position: 'absolute',
          left: coords.x(CHAT_PANEL_X),
          bottom: coords.yb(CHAT_PANEL_BOTTOM),
          width: coords.w(CHAT_PANEL_W),
          height: coords.h(panelH),
          background: 'rgba(0, 0, 0, 0.5)',
          pointerEvents: 'none',
        }}
      />
      {visibleMessages
        .map((m, idx) => ({ m, k: visibleMessages.length - 1 - idx }))
        .reverse()
        .map(({ m, k }) => {
          const y = CHAT_BASE_Y + (sugCount + 1 + k) * CHAT_ROW_H;
          return (
            <div
              key={`${k}-${m.time}`}
              style={{
                position: 'absolute',
                left: coords.x(CHAT_X),
                bottom: coords.yb(y),
                fontSize,
                lineHeight: 1,
                color: ndcColor(m.color),
                whiteSpace: 'pre',
                pointerEvents: 'none',
              }}
            >
              {m.text}
            </div>
          );
        })}

      {sugBox && (
        <>
          <div
            style={{
              position: 'absolute',
              left: sugBox.left,
              bottom: sugBox.bottom,
              width: sugBox.width,
              height: sugBox.height,
              background: 'rgba(13, 26, 46, 0.85)',
              pointerEvents: 'none',
            }}
          />
          {sugBox.rows.map((row, i) => (
            <div
              key={i}
              style={{
                position: 'absolute',
                left: sugBox!.left + coords.w(0.02),
                bottom: coords.yb(row.bottom),
                fontSize,
                lineHeight: 1,
                color: row.color,
                whiteSpace: 'pre',
                pointerEvents: 'none',
              }}
            >
              {row.label}
            </div>
          ))}
        </>
      )}

      {open && (
        <div
          style={{
            position: 'absolute',
            left: coords.x(CHAT_X),
            bottom: coords.yb(CHAT_BASE_Y),
            width: coords.w(1.61),
            height: lineBoxH * 1.25,
            display: 'flex',
            alignItems: 'flex-end',
            fontSize,
            lineHeight: 1,
            color: '#fff',
            zIndex: 5,
          }}
        >
          <span style={{ whiteSpace: 'pre' }}>&gt; </span>
          <input
            ref={inputRef}
            value={draft}
            maxLength={100}
            spellCheck={false}
            autoComplete="off"
            autoCorrect="off"
            autoCapitalize="off"
            style={{
              flex: 1,
              minWidth: 0,
              background: 'transparent',
              border: 'none',
              outline: 'none',
              padding: 0,
              margin: 0,
              font: 'inherit',
              lineHeight: 1,
              color: '#fff',
              caretColor: '#fff',
            }}
            onChange={(e) => {
              const next = e.target.value;
              lastSentRef.current = next;
              setDraft(next);
              send({ type: 'chat_input', value: next });
            }}
            onKeyDown={(e) => {
              e.stopPropagation();
              if (e.key === 'Enter') {
                e.preventDefault();
                send({ type: 'chat_submit', value: draft });
              } else if (e.key === 'Escape') {
                e.preventDefault();
                send({ type: 'chat_close' });
              } else if (e.key === 'Tab') {
                e.preventDefault();
                send({ type: 'chat_tab' });
              } else if (e.key === 'ArrowUp') {
                e.preventDefault();
                send({ type: 'chat_arrow', direction: -1 });
              } else if (e.key === 'ArrowDown') {
                e.preventDefault();
                send({ type: 'chat_arrow', direction: 1 });
              }
            }}
          />
        </div>
      )}
    </>
  );
}

export function Hud({
  view,
  meta,
  viewport,
}: {
  view: HudView;
  meta: UiMeta;
  viewport: Viewport;
}) {
  const coords = useMemo(() => makeCoords(viewport), [viewport.width, viewport.height]);
  const chatOpen = view.chat.open;
  const activeButtons = useRef<Set<number>>(new Set());

  // В игровом режиме WebView занимает нижнюю полосу окна и не забирает
  // фокус: клики/колесо в этой полосе пробрасываем в winit-игру.
  useEffect(() => {
    if (chatOpen) return;
    const onDown = (e: PointerEvent) => {
      if (e.button > 2) return;
      activeButtons.current.add(e.button);
      send({ type: 'game_mouse_down', button: e.button });
    };
    const onUp = (e: PointerEvent) => {
      if (!activeButtons.current.has(e.button)) return;
      activeButtons.current.delete(e.button);
      send({ type: 'game_mouse_up', button: e.button });
    };
    const onWheel = (e: WheelEvent) => {
      send({ type: 'game_scroll', delta: -e.deltaY / 100 });
    };
    const onContext = (e: Event) => e.preventDefault();
    window.addEventListener('pointerdown', onDown);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('wheel', onWheel, { passive: true });
    window.addEventListener('contextmenu', onContext);
    return () => {
      window.removeEventListener('pointerdown', onDown);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('wheel', onWheel);
      window.removeEventListener('contextmenu', onContext);
    };
  }, [chatOpen]);

  return (
    <div
      className="relative w-full h-full overflow-hidden select-none"
      style={{ background: 'transparent' }}
      onContextMenu={(e) => e.preventDefault()}
    >
      <Chat view={view.chat} coords={coords} />
      <Hotbar view={view.hotbar} meta={meta} coords={coords} />
    </div>
  );
}
