import type { CSSProperties, PointerEvent as ReactPointerEvent } from 'react';
import { SlotIcon } from './icons';
import type { SlotStack, UiMeta } from './types';

// Общая геометрия слотов для HUD-хотбара и сетки игрока в инвентаре:
// один и тот же размер, отступы и внешний вид.
export const slotVars = {
  '--slot': 'clamp(34px, 4vw, 56px)',
  '--gap': 'calc(var(--slot) * 0.075)',
} as CSSProperties;

const DEFAULT_BG = 'rgba(51, 51, 51, 0.7)';
const SELECTED_BG = 'rgba(230, 230, 230, 0.9)';
const GHOST_BG = 'rgba(239, 68, 68, 0.25)';
const DEFAULT_BORDER = 'rgba(148, 163, 184, 0.35)';
const HOVER_BORDER = 'rgba(125, 211, 252, 0.85)';
const SELECTED_BORDER = 'rgba(255, 255, 255, 0.85)';
const GHOST_BORDER = 'rgba(248, 113, 113, 0.9)';

export interface SlotBoxProps {
  stack: SlotStack;
  meta: UiMeta;
  selected?: boolean;
  hovered?: boolean;
  dragTarget?: boolean;
  tint?: string;
  displayCount?: number;
  interactive?: boolean;
  dataHotbarSlot?: number;
  style?: CSSProperties;
  onPointerDown?: (e: ReactPointerEvent<HTMLDivElement>) => void;
  onPointerMove?: (e: ReactPointerEvent<HTMLDivElement>) => void;
  onPointerEnter?: (e: ReactPointerEvent<HTMLDivElement>) => void;
  onPointerLeave?: () => void;
  onContextMenu?: (e: React.MouseEvent<HTMLDivElement>) => void;
}

/** Единый слот для хотбара (HUD) и сетки игрока в меню инвентаря. */
export function SlotBox({
  stack,
  meta,
  selected = false,
  hovered = false,
  dragTarget = false,
  tint,
  displayCount,
  interactive = true,
  dataHotbarSlot,
  style,
  onPointerDown,
  onPointerMove,
  onPointerEnter,
  onPointerLeave,
  onContextMenu,
}: SlotBoxProps) {
  const hasContent = stack.block !== 0 || stack.item !== 0;
  const count = displayCount ?? stack.count;

  const background = dragTarget
    ? GHOST_BG
    : selected
      ? SELECTED_BG
      : tint ?? DEFAULT_BG;
  const borderColor = dragTarget
    ? GHOST_BORDER
    : hovered
      ? HOVER_BORDER
      : selected
        ? SELECTED_BORDER
        : DEFAULT_BORDER;

  return (
    <div
      data-hotbar-slot={dataHotbarSlot}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerEnter={onPointerEnter}
      onPointerLeave={onPointerLeave}
      onContextMenu={onContextMenu}
      style={{
        position: 'relative',
        flex: '0 0 auto',
        width: 'var(--slot)',
        height: 'var(--slot)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        background,
        border: `1px solid ${borderColor}`,
        boxSizing: 'border-box',
        userSelect: 'none',
        cursor: interactive ? 'pointer' : 'default',
        pointerEvents: interactive ? undefined : 'none',
        ...style,
      }}
    >
      {hasContent && (
        <div
          style={{
            width: '72%',
            height: '72%',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            pointerEvents: 'none',
          }}
        >
          <SlotIcon stack={stack} meta={meta} size="100%" />
        </div>
      )}
      {count > 1 && (
        <span
          style={{
            position: 'absolute',
            right: '5%',
            bottom: '2%',
            fontSize: 'max(10px, calc(var(--slot) * 0.2))',
            lineHeight: 1,
            fontWeight: 700,
            color: '#fff',
            textShadow: '0 1px 2px #000',
            pointerEvents: 'none',
          }}
        >
          {count}
        </span>
      )}
    </div>
  );
}

/** Единая всплывающая подсказка у курсора для слотов хотбара и инвентаря. */
export function SlotTooltip({
  name,
  x,
  y,
}: {
  name: string;
  x: number;
  y: number;
}) {
  return (
    <div
      className="fixed z-50 px-2 py-1 bg-slate-950/90 border border-slate-500/60 text-slate-100 text-xs font-mono pointer-events-none"
      style={{ left: x + 16, top: y - 28, whiteSpace: 'nowrap' }}
    >
      {name}
    </div>
  );
}
