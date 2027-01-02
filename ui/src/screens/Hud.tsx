import { useEffect, useMemo, useRef, useState } from 'react';
import { send } from '../ipc';
import { slotName } from '../icons';
import { SlotBox, SlotTooltip, slotVars } from '../slot';
import type { FpsView, HudView, SlotStack, UiMeta, Viewport } from '../types';

// Нижняя граница хотбара в NDC-координатах (переводится в пиксели экрана).
const HOTBAR_COUNT = 9;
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

function Hotbar({
  view,
  meta,
  coords,
  interactive,
}: {
  view: HudView['hotbar'];
  meta: UiMeta;
  coords: CoordMap;
  interactive: boolean;
}) {
  const [hovered, setHovered] = useState<{
    slot: number;
    x: number;
    y: number;
  } | null>(null);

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

  const hoveredStack = hovered ? slots[hovered.slot] : null;
  const hoveredName = hoveredStack ? slotName(hoveredStack, meta) : null;

  const showBar = view.mining_time > 0 && view.mining_progress > 0;
  const fill = showBar ? Math.min(1, view.mining_progress / view.mining_time) : 0;
  const barW = 0.12;
  const barH = 0.008;

  return (
    <>
      <div
        style={{
          position: 'absolute',
          left: '50%',
          bottom: coords.yb(HOTBAR_START_Y),
          transform: 'translateX(-50%)',
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          gap: 8,
        }}
      >
        {showBar && (
          <div
            style={{
              position: 'relative',
              width: coords.w(barW),
              height: Math.max(2, coords.h(barH)),
              background: 'rgba(25, 25, 25, 0.8)',
              pointerEvents: 'none',
            }}
          >
            <div
              style={{
                position: 'absolute',
                left: 0,
                top: 0,
                bottom: 0,
                width: `${fill * 100}%`,
                background: 'rgb(230, 76, 26)',
              }}
            />
          </div>
        )}

        <div style={{ display: 'flex', gap: 'var(--gap)' }}>
          {slots.map((stack, i) => (
            <SlotBox
              key={i}
              stack={stack}
              meta={meta}
              selected={i === view.selected_slot}
              hovered={hovered?.slot === i}
              interactive={interactive}
              dataHotbarSlot={i}
              onPointerDown={(e) => {
                if (!interactive) return;
                e.preventDefault();
                e.stopPropagation();
                handleSelect(i);
              }}
              onPointerEnter={(e) => {
                if (!interactive) return;
                setHovered({ slot: i, x: e.clientX, y: e.clientY });
              }}
              onPointerMove={(e) => {
                if (!interactive) return;
                setHovered({ slot: i, x: e.clientX, y: e.clientY });
              }}
              onPointerLeave={() =>
                setHovered((cur) => (cur?.slot === i ? null : cur))
              }
              onContextMenu={(e) => e.preventDefault()}
            />
          ))}
        </div>
      </div>

      {interactive && hovered && hoveredName && (
        <SlotTooltip name={hoveredName} x={hovered.x} y={hovered.y} />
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
  const [hoveredSuggestion, setHoveredSuggestion] = useState<number | null>(null);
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
      lastSentRef.current = '';
      setDraft('');
    }
    // Реагируем только на открытие/закрытие чата.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  // Сбрасываем hover при изменении списка подсказок или закрытии чата.
  const sugKey = view.suggestions.join('\n');
  useEffect(() => {
    setHoveredSuggestion(null);
  }, [sugKey, open]);

  if (!open && view.messages.length === 0) return null;
  if (!open) {
    const last = view.messages[view.messages.length - 1];
    if (view.game_time - last.time >= CHAT_FADE_TIME) return null;
  }

  const maxLines = open ? CHAT_MAX_LINES_OPEN : CHAT_MAX_LINES_CLOSED;
  const visibleMessages = view.messages.slice(-maxLines);
  const suggestions = open ? view.suggestions : [];
  const sugCount = suggestions.length;
  const totalLines = visibleMessages.length + (open ? 1 : 0);
  if (totalLines === 0) return null;

  // Считаем вертикальную раскладку в пикселях от фактического размера шрифта:
  // при маленьком окне min-размер шрифта больше NDC-строки, и старые
  // NDC-константы перестают вмещать текст в панель.
  const fontPx = Math.max(10, coords.h(CHAT_LINE_H) * 1.05);
  const rowStepPx = Math.max(coords.h(CHAT_ROW_H), fontPx * 1.3);
  const padYPx = Math.max(2, fontPx * 0.25);
  const baseBottomPx = coords.yb(CHAT_BASE_Y);

  const panelLeftPx = coords.x(CHAT_PANEL_X);
  const textLeftPx = coords.x(CHAT_X);
  // Ширина панели — по самой длинной строке (сообщения + строка ввода),
  // а не на всё окно: чат больше не растягивается через весь экран.
  // Шрифт моноширинный, символ ≈ 0.62em (как в подсказках ниже).
  const CHAR_W = 0.62;
  let maxChars = 0;
  for (const m of visibleMessages) {
    maxChars = Math.max(maxChars, Array.from(m.text).length);
  }
  if (open) {
    maxChars = Math.max(maxChars, Array.from(`> ${draft}_`).length);
  }
  const padXPx = Math.max(6, fontPx * 0.8);
  const panelWidthPx = Math.min(
    coords.w(CHAT_PANEL_W),
    Math.max(fontPx * 8 + padXPx * 2, maxChars * fontPx * CHAR_W + padXPx * 2),
  );
  const panelRightPx = panelLeftPx + panelWidthPx;
  const messageMaxW = Math.max(
    fontPx * 4,
    panelWidthPx - (textLeftPx - panelLeftPx) - coords.w(0.01),
  );

  const panelBottomPx = baseBottomPx - padYPx;
  const panelTopPx =
    baseBottomPx + visibleMessages.length * rowStepPx + fontPx + padYPx;
  const panelH = panelTopPx - panelBottomPx;

  // Позиции подсказок (как в старом рендере: над строкой ввода у курсора).
  let sugBox: {
    left: number;
    bottom: number;
    width: number;
    height: number;
    padX: number;
    padY: number;
    rowStep: number;
    rows: { label: string; color: string }[];
  } | null = null;
  if (sugCount > 0) {
    const labels = suggestions.map((name) => name.replace(/^\//, ''));
    let maxChars = 0;
    for (const label of labels) {
      maxChars = Math.max(maxChars, Array.from(label).length);
    }
    // Ширина моноширинного символа ~0.62em — с запасом, чтобы текст не
    // выходил за правый край плашки.
    const maxLabelW = maxChars * fontPx * 0.62;
    const padX = Math.max(4, fontPx * 0.45);
    const padY = Math.max(2, fontPx * 0.2);
    const maxBoxW = Math.max(fontPx * 4, coords.w(0.6));
    const width = Math.min(maxLabelW + padX * 2, maxBoxW);
    const caretX =
      textLeftPx + (Array.from(view.input).length + 2) * fontPx * 0.61;
    let left = Math.min(caretX, panelRightPx - width);
    if (left < panelLeftPx + coords.w(0.01)) {
      left = panelLeftPx + coords.w(0.01);
    }
    const bottom = baseBottomPx + rowStepPx;
    sugBox = {
      left,
      bottom,
      width,
      height: sugCount * rowStepPx + padY * 2,
      padX,
      padY,
      rowStep: rowStepPx,
      rows: labels.map((label, s) => ({
        label,
        color: s === view.selected_index ? 'rgb(255, 255, 153)' : 'rgb(179, 217, 255)',
      })),
    };
  }

  return (
    <>
      <div
        style={{
          position: 'absolute',
          left: panelLeftPx,
          bottom: panelBottomPx,
          width: panelWidthPx,
          height: panelH,
          background: 'rgba(0, 0, 0, 0.5)',
          pointerEvents: 'none',
        }}
      />
      {visibleMessages
        .map((m, idx) => ({ m, k: visibleMessages.length - 1 - idx }))
        .reverse()
        .map(({ m, k }) => {
          const y = baseBottomPx + (1 + k) * rowStepPx;
          return (
            <div
              key={`${k}-${m.time}`}
              style={{
                position: 'absolute',
                left: textLeftPx,
                bottom: y,
                width: messageMaxW,
                fontSize: fontPx,
                lineHeight: 1,
                height: fontPx,
                color: ndcColor(m.color),
                whiteSpace: 'nowrap',
                overflow: 'hidden',
                textOverflow: 'ellipsis',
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
              zIndex: 6,
            }}
          />
          {sugBox.rows.map((row, i) => {
            const hovered = hoveredSuggestion === i;
            return (
              <div
                key={i}
                onMouseEnter={() => setHoveredSuggestion(i)}
                onMouseLeave={() =>
                  setHoveredSuggestion((cur) => (cur === i ? null : cur))
                }
                onMouseDown={(e) => {
                  // Не даём клику забрать фокус у поля ввода.
                  e.preventDefault();
                  e.stopPropagation();
                }}
                onClick={(e) => {
                  e.stopPropagation();
                  send({ type: 'chat_pick_suggestion', index: i });
                }}
                style={{
                  position: 'absolute',
                  left: sugBox!.left,
                  bottom:
                    sugBox!.bottom +
                    sugBox!.padY +
                    (sugCount - 1 - i) * sugBox!.rowStep,
                  width: sugBox!.width,
                  height: sugBox!.rowStep,
                  lineHeight: `${sugBox!.rowStep}px`,
                  paddingLeft: sugBox!.padX,
                  paddingRight: sugBox!.padX,
                  boxSizing: 'border-box',
                  fontSize: fontPx,
                  color: hovered ? 'rgb(255, 255, 255)' : row.color,
                  background: hovered ? 'rgba(255, 255, 255, 0.14)' : 'transparent',
                  whiteSpace: 'nowrap',
                  overflow: 'hidden',
                  textOverflow: 'ellipsis',
                  cursor: 'pointer',
                  pointerEvents: 'auto',
                  zIndex: 6,
                }}
              >
                {row.label}
              </div>
            );
          })}
        </>
      )}

      {open && (
        <div
          style={{
            position: 'absolute',
            left: textLeftPx,
            bottom: baseBottomPx,
            width: messageMaxW,
            height: fontPx * 1.25,
            display: 'flex',
            alignItems: 'flex-end',
            fontSize: fontPx,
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
              // Escape намеренно не обрабатываем и не глушим: его ловит
              // глобальный обработчик App и отправляет единственное действие
              // `escape` (Rust сам закроет чат, не открывая паузу).
              if (e.key === 'Enter') {
                e.preventDefault();
                e.stopPropagation();
                send({ type: 'chat_submit', value: draft });
              } else if (e.key === 'Tab') {
                e.preventDefault();
                e.stopPropagation();
                send({ type: 'chat_tab' });
              } else if (e.key === 'ArrowUp') {
                e.preventDefault();
                e.stopPropagation();
                send({ type: 'chat_arrow', direction: -1 });
              } else if (e.key === 'ArrowDown') {
                e.preventDefault();
                e.stopPropagation();
                send({ type: 'chat_arrow', direction: 1 });
              }
            }}
          />
        </div>
      )}
    </>
  );
}

/** Отладочный оверлей: FPS, координаты, скорость, чанки, время суток. */
function Fps({ view, viewport }: { view: FpsView; viewport: Viewport }) {
  const fontPx = Math.max(12, Math.round(viewport.height * 0.016));
  const lineH = Math.round(fontPx * 1.35);
  const hours = Math.trunc(view.time);
  const minutes = Math.trunc((view.time - hours) * 60);
  const pad = (n: number) => n.toString().padStart(2, '0');
  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: 0,
        padding: '4px 8px',
        background: 'rgba(0, 0, 0, 0.55)',
        color: '#fff',
        fontSize: fontPx,
        lineHeight: `${lineH}px`,
        whiteSpace: 'pre',
        pointerEvents: 'none',
      }}
    >
      <div>
        <span style={{ color: 'rgb(77, 255, 77)' }}>FPS</span> {view.fps}
      </div>
      <div>
        XYZ {view.x.toFixed(1)}  {view.y.toFixed(1)}  {view.z.toFixed(1)}
      </div>
      <div>
        <span style={{ color: 'rgb(255, 153, 51)' }}>Speed</span>: {view.speed.toFixed(1)}
      </div>
      <div>Chunks {view.chunks}</div>
      <div>
        <span style={{ color: 'rgb(255, 230, 77)' }}>TIME</span> {pad(hours)}:{pad(minutes)}
      </div>
    </div>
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
      style={{ background: 'transparent', ...slotVars }}
      onContextMenu={(e) => e.preventDefault()}
    >
      {view.fps ? <Fps view={view.fps} viewport={viewport} /> : null}
      <Chat view={view.chat} coords={coords} />
      <Hotbar view={view.hotbar} meta={meta} coords={coords} interactive={!chatOpen} />
    </div>
  );
}
