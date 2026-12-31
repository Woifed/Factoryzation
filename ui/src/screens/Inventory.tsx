import { useEffect, useMemo, useState } from 'react';
import { send } from '../ipc';
import { slotName } from '../icons';
import { SlotBox, SlotTooltip, slotVars } from '../slot';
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
  const isDragStorage = view.dragging && view.drag_storage === target;
  const isDragTarget = isDragStorage && view.drag_slots.includes(slot);
  const isHotbarSlot = target === 'player' && slot < 9;
  const selected = isHotbarSlot && slot === view.selected_slot;

  return (
    <SlotBox
      stack={stack}
      meta={meta}
      selected={selected}
      hovered={hovered}
      dragTarget={isDragTarget}
      tint={tint}
      displayCount={isDragStorage ? dragCount : undefined}
      dataHotbarSlot={isHotbarSlot ? slot : undefined}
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
    />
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
      {hoverName && <SlotTooltip name={hoverName} x={cursor.x} y={cursor.y} />}

      {(held.block !== 0 || held.item !== 0) && (
        <div
          className="fixed z-40 pointer-events-none"
          style={{
            left: cursor.x,
            top: cursor.y,
            transform: 'translate(-50%, -50%)',
          }}
        >
          <SlotBox
            stack={held}
            meta={meta}
            tint="transparent"
            style={{ border: 'none' }}
          />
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
      if (e.repeat) return;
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
      style={slotVars}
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

      {/* Сетка игрока: 9×4, нижний ряд — хотбар (слоты 0..8).
          Нижний ряд привязан к той же позиции, что и HUD-хотбар
          (нижняя граница -0.85 NDC == 7.5% высоты экрана), поэтому при
          открытии инвентаря слоты не смещаются. */}
      <div
        className="absolute left-1/2 -translate-x-1/2 grid grid-cols-9"
        style={{
          bottom: 'calc(7.5% - var(--gap) - 1px)',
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
                tint={undefined}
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
