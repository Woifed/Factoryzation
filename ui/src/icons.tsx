import { useId } from 'react';
import type { BlockMeta, SlotStack, UiMeta } from './types';

interface Vec2 {
  x: number;
  y: number;
}

interface Box {
  ox: number;
  oy: number;
  oz: number;
  sx: number;
  sy: number;
  sz: number;
}

const VIEW = 32;
const CENTER = VIEW / 2;

function iso(x: number, y: number, z: number): Vec2 {
  return {
    x: CENTER + (x - z) * 0.866 * (VIEW * 0.45),
    y: CENTER - (y - (x + z) * 0.5) * (VIEW * 0.45),
  };
}

function blockBoxes(block: BlockMeta): Box[] {
  switch (block.id) {
    case 27: // Stair (иконка повёрнута на 180°: ризер в противоположной стороне)
      return [
        { ox: 0, oy: 0, oz: 0, sx: 1, sy: 0.5, sz: 1 },
        { ox: 0, oy: 0.5, oz: 0, sx: 1, sy: 0.5, sz: 0.5 },
      ];
    case 28: // HorizontalPlate
      return [{ ox: 0, oy: 0, oz: 0, sx: 1, sy: 0.5, sz: 1 }];
    case 29: // VerticalPlate
      return [{ ox: 0, oy: 0, oz: 0, sx: 0.5, sy: 1, sz: 1 }];
    case 30: // Wire
      return [{ ox: 0.375, oy: 0, oz: 0.375, sx: 0.25, sy: 0.125, sz: 0.25 }];
    case 17: // Sapling
      return [{ ox: 0.4, oy: 0, oz: 0.4, sx: 0.2, sy: 0.6, sz: 0.2 }];
    default:
      if (block.scale_width_only && block.size < 1) {
        const halfW = block.size * 0.5;
        const ox = 0.5 - halfW;
        const height = block.trunk ? 1 : block.size;
        return [{ ox, oy: 0, oz: ox, sx: block.size, sy: height, sz: block.size }];
      }
      if (block.size < 1) {
        return [{ ox: 0, oy: 0, oz: 0, sx: block.size, sy: block.size, sz: block.size }];
      }
      return [{ ox: 0, oy: 0, oz: 0, sx: 1, sy: 1, sz: 1 }];
  }
}

interface Face {
  p0: Vec2;
  p1: Vec2;
  p3: Vec2;
  poly: string;
  tex: number;
  shade: number;
  light: number;
  /** Полигон обрезки текстуры (нужен для треугольных граней). */
  clip?: string;
}

function boxFaces(box: Box, topTex: number, sideTex: number): Face[] {
  const { ox, oy, oz, sx, sy, sz } = box;
  const y0 = oy + sy;
  // Top face (u: +x, v: +z).
  const t0 = iso(ox, y0, oz);
  const t1 = iso(ox + sx, y0, oz);
  const t3 = iso(ox, y0, oz + sz);
  const t2 = iso(ox + sx, y0, oz + sz);

  // Right face (u: +z, v: -y).
  const r0 = iso(ox + sx, oy, oz);
  const r1 = iso(ox + sx, oy + sy, oz);
  const r2 = iso(ox + sx, oy + sy, oz + sz);
  const r3 = iso(ox + sx, oy, oz + sz);

  // Left face (u: +x, v: -y).
  const l0 = iso(ox, oy, oz + sz);
  const l1 = iso(ox, oy + sy, oz + sz);
  const l2 = iso(ox + sx, oy + sy, oz + sz);
  const l3 = iso(ox + sx, oy, oz + sz);

  const pts = (a: Vec2, b: Vec2, c: Vec2, d: Vec2) =>
    `${a.x},${a.y} ${b.x},${b.y} ${c.x},${c.y} ${d.x},${d.y}`;

  return [
    { p0: t0, p1: t1, p3: t3, poly: pts(t0, t1, t2, t3), tex: topTex, shade: 0, light: 0.14 },
    { p0: r1, p1: r2, p3: r0, poly: pts(r0, r1, r2, r3), tex: sideTex, shade: 0.1, light: 0 },
    { p0: l1, p1: l2, p3: l0, poly: pts(l0, l1, l2, l3), tex: sideTex, shade: 0.38, light: 0 },
  ];
}

function TileFace({ face, meta }: { face: Face; meta: UiMeta }) {
  const { columns, rows, tile_size, url } = meta.atlas;
  const tex = Math.max(0, face.tex);
  const col = tex % columns;
  const row = Math.min(rows - 1, Math.floor(tex / columns));
  const atlasW = columns * tile_size;
  const atlasH = rows * tile_size;
  const a = face.p1.x - face.p0.x;
  const b = face.p1.y - face.p0.y;
  const c = face.p3.x - face.p0.x;
  const d = face.p3.y - face.p0.y;
  const matrix = `matrix(${a} ${b} ${c} ${d} ${face.p0.x} ${face.p0.y})`;
  const clipId = `face-clip-${useId().replace(/:/g, '')}`;

  const body = (
    <g>
      <g transform={matrix}>
        <svg
          x={0}
          y={0}
          width={1}
          height={1}
          viewBox={`${col * tile_size} ${row * tile_size} ${tile_size} ${tile_size}`}
          preserveAspectRatio="none"
          style={{ imageRendering: 'pixelated' }}
        >
          <image
            href={url}
            x={0}
            y={0}
            width={atlasW}
            height={atlasH}
            preserveAspectRatio="none"
            style={{ imageRendering: 'pixelated' }}
          />
        </svg>
      </g>
      {face.shade > 0 && (
        <polygon points={face.poly} fill="#000" fillOpacity={face.shade} />
      )}
      {face.light > 0 && (
        <polygon points={face.poly} fill="#fff" fillOpacity={face.light} />
      )}
    </g>
  );

  if (!face.clip) return body;

  return (
    <g>
      <defs>
        <clipPath id={clipId}>
          <polygon points={face.clip} />
        </clipPath>
      </defs>
      <g clipPath={`url(#${clipId})`}>{body}</g>
    </g>
  );
}

/** Изометрия для клина: чуть уплощена по вертикали, иначе склон под 45°
 *  ложится ровно вдоль луча взгляда стандартной изометрии и вырождается. */
function wedgeIso(x: number, y: number, z: number): Vec2 {
  const S = 0.36;
  return {
    x: CENTER + (x - z) * 0.866 * (VIEW * 0.45),
    y: CENTER - (y - S * (x + z)) * (VIEW * 0.45),
  };
}

/** Клин (id 45): иконка повёрнута на 180° как ступенька — высокая сторона -Z,
 *  склон спускается к +Z. */
function wedgeFaces(topTex: number, sideTex: number): Face[] {
  const pts = (arr: Vec2[]) => arr.map((p) => `${p.x},${p.y}`).join(' ');
  // Поворот канонического клина на 180° вокруг Y: (x, y, z) -> (1-x, y, 1-z).
  const wi = (x: number, y: number, z: number) => wedgeIso(1 - x, y, 1 - z);
  // Склон.
  const s0 = wi(0, 0, 0);
  const s1 = wi(0, 1, 1);
  const s2 = wi(1, 1, 1);
  const s3 = wi(1, 0, 0);
  // Левая вертикальная стенка (канонически +Z -> теперь -Z).
  const l0 = wi(0, 0, 1);
  const l1 = wi(0, 1, 1);
  const l2 = wi(1, 1, 1);
  const l3 = wi(1, 0, 1);
  // Правая боковая треугольная грань (канонически +X).
  const r0 = wi(1, 0, 1);
  const r1 = wi(1, 1, 1);
  const r2 = wi(1, 0, 0);
  const slopePoly = pts([s0, s1, s2, s3]);
  const leftPoly = pts([l0, l1, l2, l3]);
  const rightPoly = pts([r0, r1, r2]);
  return [
    {
      p0: s0,
      p1: s1,
      p3: s3,
      poly: slopePoly,
      clip: slopePoly,
      tex: topTex,
      shade: 0,
      light: 0.14,
    },
    {
      p0: l1,
      p1: l2,
      p3: l0,
      poly: leftPoly,
      clip: leftPoly,
      tex: sideTex,
      shade: 0.38,
      light: 0,
    },
    {
      p0: r0,
      p1: r1,
      p3: r2,
      poly: rightPoly,
      clip: rightPoly,
      tex: sideTex,
      shade: 0.1,
      light: 0,
    },
  ];
}

type IconSize = number | string;

function BlockIcon({ block, meta, size }: { block: BlockMeta; meta: UiMeta; size: IconSize }) {
  const topTex = block.top_tex >= 0 ? block.top_tex : 0;
  const sideTex = block.side_tex >= 0 ? block.side_tex : topTex;
  const faces =
    block.id === 45
      ? wedgeFaces(topTex, sideTex)
      : blockBoxes(block).flatMap((box) => boxFaces(box, topTex, sideTex));
  return (
    <svg
      width={size}
      height={size}
      viewBox={`0 0 ${VIEW} ${VIEW}`}
      style={{ overflow: 'visible' }}
      aria-hidden="true"
    >
      {faces.map((face, i) => (
        <TileFace key={i} face={face} meta={meta} />
      ))}
    </svg>
  );
}

function ItemIcon({ icon, size }: { icon: string; size: IconSize }) {
  if (icon === 'MP5') {
    return (
      <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true">
        <path
          d="M3 12h16l2-3h5v4l-3 1-2 5h-3l-4 1-2 8h-4l2-8H5l-1-3z"
          fill="#cbd5e1"
          stroke="#0f172a"
          strokeWidth="1.2"
        />
        <rect x="9" y="6" width="11" height="3" fill="#94a3b8" stroke="#0f172a" strokeWidth="1" />
      </svg>
    );
  }
  if (icon === 'SPEAR') {
    return (
      <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true">
        <path d="M5 27L23 9" stroke="#b08968" strokeWidth="2.4" strokeLinecap="round" />
        <path d="M20 6l6-1-1 6-5-5z" fill="#e2e8f0" stroke="#0f172a" strokeWidth="1" />
      </svg>
    );
  }
  if (icon === 'PORTAL') {
    return (
      <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true">
        <circle cx="20" cy="10" r="6" fill="none" stroke="#38bdf8" strokeWidth="3" />
        <path
          d="M15 14l-7 10h5l5-7z"
          fill="#94a3b8"
          stroke="#0f172a"
          strokeWidth="1.1"
        />
      </svg>
    );
  }
  return (
    <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true">
      <circle cx="16" cy="16" r="8" fill="#94a3b8" stroke="#0f172a" strokeWidth="1.2" />
    </svg>
  );
}

export function SlotIcon({
  stack,
  meta,
  size = 40,
}: {
  stack: SlotStack;
  meta: UiMeta;
  size?: IconSize;
}) {
  if (stack.block === 0 && stack.item === 0) return null;

  if (stack.item !== 0) {
    const item = meta.items.find((i) => i.id === stack.item);
    return <ItemIcon icon={item?.icon ?? '?'} size={size} />;
  }

  const block = meta.blocks.find((b) => b.id === stack.block);
  if (!block) return null;
  return <BlockIcon block={block} meta={meta} size={size} />;
}

export function slotName(stack: SlotStack, meta: UiMeta): string | null {
  if (stack.block === 0 && stack.item === 0) return null;
  if (stack.item !== 0) {
    return meta.items.find((i) => i.id === stack.item)?.name ?? `Item ${stack.item}`;
  }
  return meta.blocks.find((b) => b.id === stack.block)?.name ?? `Block ${stack.block}`;
}
