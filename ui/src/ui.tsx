import type { ReactNode } from 'react';

export function Button({
  children,
  onClick,
  variant = 'default',
  className = '',
  disabled = false,
}: {
  children: ReactNode;
  onClick?: () => void;
  variant?: 'default' | 'primary' | 'danger' | 'ghost';
  className?: string;
  disabled?: boolean;
}) {
  const styles: Record<string, string> = {
    default:
      'bg-slate-700/80 hover:bg-slate-600/90 border-slate-500/60 text-slate-100',
    primary:
      'bg-sky-700/85 hover:bg-sky-600/95 border-sky-400/70 text-white',
    danger:
      'bg-red-800/85 hover:bg-red-700/95 border-red-400/70 text-white',
    ghost:
      'bg-slate-900/50 hover:bg-slate-800/70 border-slate-600/40 text-slate-300',
  };
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={onClick}
      className={`px-4 py-2 border rounded-sm font-semibold tracking-wider uppercase text-sm transition-colors select-none cursor-pointer disabled:opacity-40 disabled:cursor-default ${styles[variant]} ${className}`}
    >
      {children}
    </button>
  );
}

export function Panel({
  children,
  className = '',
}: {
  children: ReactNode;
  className?: string;
}) {
  return (
    <div
      className={`bg-slate-950/80 border border-slate-600/50 shadow-2xl shadow-black/60 ${className}`}
    >
      {children}
    </div>
  );
}

export function FieldLabel({ children }: { children: ReactNode }) {
  return (
    <div className="text-xs font-semibold tracking-[0.18em] text-slate-400 uppercase mb-1">
      {children}
    </div>
  );
}

export function TextField({
  value,
  onChange,
  onEnter,
  placeholder = '',
  maxLength,
  className = '',
}: {
  value: string;
  onChange: (value: string) => void;
  onEnter?: () => void;
  placeholder?: string;
  maxLength?: number;
  className?: string;
}) {
  return (
    <input
      type="text"
      value={value}
      maxLength={maxLength}
      placeholder={placeholder}
      onChange={(e) => onChange(e.target.value)}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === 'Enter') onEnter?.();
      }}
      className={`w-full px-3 py-2 bg-slate-900/90 border border-slate-600/70 rounded-sm text-slate-100 font-mono text-sm outline-none focus:border-sky-400/90 ${className}`}
    />
  );
}

export function SliderRow({
  label,
  value,
  min,
  max,
  step,
  display,
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  step: number;
  display: string;
  onChange: (value: number) => void;
}) {
  return (
    <div className="flex items-center gap-3 py-1.5">
      <div className="w-36 text-xs font-semibold tracking-wider text-slate-300 uppercase">
        {label}
      </div>
      <input
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        onChange={(e) => onChange(parseFloat(e.target.value))}
        className="flex-1 accent-sky-500 cursor-pointer"
      />
      <div className="w-28 text-right font-mono text-xs text-slate-200">{display}</div>
    </div>
  );
}
