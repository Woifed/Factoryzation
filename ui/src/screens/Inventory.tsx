import { useEffect, useMemo, useState } from 'react';
import { send } from '../ipc';
import { SlotIcon, slotName } from '../icons';
import type { InventoryView, SlotStack, StorageTarget, UiMeta } from '../types';

function Slot({
  target,
  slot,
  stack,
  meta,
  view,
  tint,
  dragCount,
  hovered,
  onHover,
}: {
  target: StorageTarget;
  slot: number;
  stack: SlotStack;
  meta: UiMeta;
  view: InventoryView;
  tint?: string;
  dragCount?: number;
  hovered: boolean;
  onHover: (h: { storage: StorageTarget; slot: number } | null) => void;
}) {
  const isDragTarget = view.dragging && view.drag_slots.includes(slot);
  const name = slotName(stack, meta);
  const displayCount = dragCount ?? stack.count;

  return (
    <div
      className={`relative flex items-center justify-center border select-none ${
        isDragTarget
          ? 'border-red-400/90 bg-red-500/25'
          : hovered
            ? 'border-sky-300/80'
            : 'border-slate-500/40'
      }`}
      style={{
        width: 'var(--slot)',
        height: 'var(--slot)',
        background: tint ?? 'rgba(56, 56, 72, 0.9)',
      }}
      onPointerDown={(e) => {
        e.preventDefault();
        e.stopPropagation();
        send({ type: 'inv_slot_down', storage: target, slot, right: e.button === 2 });
      }}
      onPointerEnter={() => {
        onHover({ storage: target, slot });
        send({ type: 'inv_slot_enter', storage: target, slot });
        send({ type: 'inv_hover', storage: target, slot });
      }}
      onPointerLeave={() => onHover(null)}
      onContextMenu={(e) => e.preventDefault()}
      title={name ?? undefined}
    >
      <SlotIcon stack={stack} meta={meta} size={Math.round(38)} />
      {displayCount > 1 && (
        <span className="absolute bottom-0 right-0.5 text-[11px] font-bold text-white drop-shadow-[0_1px_2px_#000]">
          {displayCount}
        </span>
      )}
    </div>
  );
}

function CursorOverlay({
  hoverName,
  held,
  meta,
}: {
  hoverName: string | null;
  held: SlotStack;
  meta: UiMeta;
}) {
  const [cursor, setCursor] = useState({ x: -100, y: -100 });

  // Отдельный компонент слушает движение мыши, чтобы не перерисовывать
  // весь инвентарь (и его SVG-иконки) на каждый pointermove.
  useEffect(() => {
    const onMove = (e: PointerEvent) => setCursor({ x: e.clientX, y: e.clientY });
    window.addEventListener('pointermove', onMove);
    return () => window.removeEventListener('pointermove', onMove);
  }, []);

  return (
    <>
      {hoverName && (
        <div
          className="fixed z-30 px-2 py-1 bg-slate-950/90 border border-slate-500/60 text-slate-100 text-xs font-mono pointer-events-none"
          style={{ left: cursor.x + 16, top: cursor.y - 28 }}
        >
          {hoverName}
        </div>
      )}

      {(held.block !== 0 || held.item !== 0) && (
        <div
          className="fixed z-40 pointer-events-none"
          style={{ left: cursor.x - 20, top: cursor.y - 20 }}
        >
          <SlotIcon stack={held} meta={meta} size={40} />
          {held.count > 1 && (
            <span className="absolute bottom-0 right-0 text-[11px] font-bold text-white drop-shadow-[0_1px_2px_#000]">
              {held.count}
            </span>
          )}
        </div>
      )}
    </>
  );
}

export function Inventory({ view, meta }: { view: InventoryView; meta: UiMeta }) {
  const [hover, setHover] = useState<{ storage: StorageTarget; slot: number } | null>(null);

  useEffect(() => {
    const onUp = () => send({ type: 'inv_mouse_up' });
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'q' || e.key === 'Q' || e.key === 'й' || e.key === 'Й') {
        send({ type: 'inv_drop', all: e.ctrlKey });
      }
    };
    window.addEventListener('pointerup', onUp);
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('keydown', onKey);
    };
  }, []);

  const dragCounts = useMemo(() => {
    const map = new Map<number, number>();
    if (!view.dragging || view.drag_slots.length <= 1) return map;
    const held = view.held.count;
    const count = view.drag_slots.length;
    const per = Math.floor(held / count);
    const rem = held % count;
    view.drag_slots.forEach((slot, i) => {
      const c =
        per !== 0
          ? per + (i >= count - rem ? 1 : 0)
          : i < held
            ? 1
            : 0;
      map.set(slot, c);
    });
    return map;
  }, [view.dragging, view.drag_slots, view.held.count]);

  const hoverStack: SlotStack | null = useMemo(() => {
    if (!hover) return null;
    const storage = hover.storage === 'player' ? view.player : view.open;
    return storage?.slots[hover.slot] ?? null;
  }, [hover, view.player, view.open]);

  const hoverName = hoverStack ? slotName(hoverStack, meta) : null;

  const open = view.open;
  const isCreative = open?.kind === 'Creative';

  return (
    <div
      className="w-full h-full relative overflow-hidden select-none bg-black/45"
      style={
        {
          '--slot': 'clamp(34px, 4vw, 56px)',
          '--gap': 'calc(var(--slot) * 0.075)',
        } as React.CSSProperties
      }
      onWheel={(e) => {
        e.preventDefault();
        send({ type: 'inv_scroll', delta: -e.deltaY / 40 });
      }}
      onContextMenu={(e) => e.preventDefault()}
    >
      {/* Открытое хранилище: креатив-каталог или сундук */}
      {open && (
        <div
          className="absolute left-1/2 -translate-x-1/2 overflow-hidden"
          style={{
            top: isCreative ? '5%' : '20%',
            width: 'calc(9 * var(--slot) + 8 * var(--gap))',
            height: isCreative ? '100%' : 'auto',
            background: isCreative ? undefined : 'rgba(60, 40, 24, 0.85)',
            padding: isCreative ? 0 : 'var(--gap)',
            border: isCreative ? 'none' : '1px solid rgba(120, 85, 50, 0.7)',
          }}
        >
          {isCreative ? (
            <div
              className="grid grid-cols-9"
              style={{
                gap: 'var(--gap)',
                transform: `translateY(calc((0.2 * 100vh - 5vh) - ${view.open_scroll_offset} * (var(--slot) + var(--gap))))`,
              }}
            >
              {Array.from({ length: Math.ceil(open.size / 9) }).map((_, row) =>
                Array.from({ length: 9 }).map((__col, col) => {
                  const slot = row * 9 + col;
                  const stack = open.slots[slot];
                  if (!stack || (stack.block === 0 && stack.item === 0)) {
                    return <div key={slot} style={{ width: 'var(--slot)', height: 'var(--slot)' }} />;
                  }
                  return (
                    <Slot
                      key={slot}
                      target="open"
                      slot={slot}
                      stack={stack}
                      meta={meta}
                      view={view}
                      hovered={hover?.storage === 'open' && hover.slot === slot}
                      onHover={setHover}
                      dragCount={dragCounts.get(slot)}
                    />
                  );
                }),
              )}
            </div>
          ) : (
            <div
              className="grid grid-cols-9"
              style={{ gap: 'var(--gap)' }}
            >
              {Array.from({ length: open.rows }).map((_, row) =>
                Array.from({ length: 9 }).map((__, col) => {
                  const slot = (open.rows - 1 - row) * 9 + col;
                  const stack = open.slots[slot] ?? { block: 0, item: 0, count: 0 };
                  return (
                    <Slot
                      key={slot}
                      target="open"
                      slot={slot}
                      stack={stack}
                      meta={meta}
                      view={view}
                      tint="rgba(92, 62, 38, 0.9)"
                      hovered={hover?.storage === 'open' && hover.slot === slot}
                      onHover={setHover}
                      dragCount={dragCounts.get(slot)}
                    />
                  );
                }),
              )}
            </div>
          )}
        </div>
      )}

      {/* Сетка игрока: 9×4, нижний ряд — хотбар (слоты 0..8) */}
      <div
        className="absolute left-1/2 -translate-x-1/2 grid grid-cols-9"
        style={{
          top: '72.4%',
          gap: 'var(--gap)',
          background: 'rgba(38, 38, 51, 0.85)',
          padding: 'var(--gap)',
          border: '1px solid rgba(90, 90, 120, 0.5)',
        }}
      >
        {Array.from({ length: 4 }).map((_, row) =>
          Array.from({ length: 9 }).map((__, col) => {
            const slot = (3 - row) * 9 + col;
            const stack = view.player.slots[slot] ?? { block: 0, item: 0, count: 0 };
            return (
              <Slot
                key={slot}
                target="player"
                slot={slot}
                stack={stack}
                meta={meta}
                view={view}
                tint={slot < 9 ? 'rgba(46, 64, 89, 0.92)' : undefined}
                hovered={hover?.storage === 'player' && hover.slot === slot}
                onHover={setHover}
                dragCount={dragCounts.get(slot)}
              />
            );
          }),
        )}
      </div>

      <CursorOverlay hoverName={hoverName} held={view.held} meta={meta} />
    </div>
  );
}
