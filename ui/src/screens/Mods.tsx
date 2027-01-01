import { send } from '../ipc';
import type { ModEntry, ModSide, ModsView } from '../types';
import { Button, Panel } from '../ui';

// Бейдж стороны мода: цвет читает роль в мультиплеере (сверка рукопожатия).
const SIDE_LABEL: Record<ModSide, string> = {
  client: 'Client',
  server: 'Server',
  global: 'Global',
};

const SIDE_STYLE: Record<ModSide, string> = {
  client: 'bg-sky-950/80 border-sky-500/60 text-sky-300',
  server: 'bg-amber-950/80 border-amber-500/60 text-amber-300',
  global: 'bg-emerald-950/80 border-emerald-500/60 text-emerald-300',
};

function ModCard({ mod }: { mod: ModEntry }) {
  const failed = mod.state.startsWith('Failed');
  return (
    <div className="border border-slate-700/60 bg-slate-900/60 px-3 py-2">
      <div className="flex items-center gap-2">
        <span className="font-semibold text-slate-100">{mod.name}</span>
        <span className="font-mono text-xs text-slate-400">
          {mod.id}@{mod.version}
        </span>
        <span
          className={`ml-auto px-1.5 py-0.5 border text-[10px] uppercase tracking-wider rounded-sm ${
            SIDE_STYLE[mod.side] ?? SIDE_STYLE.global
          }`}
        >
          {SIDE_LABEL[mod.side] ?? mod.side}
        </span>
      </div>
      {mod.description && (
        <div className="text-xs text-slate-400 mt-1">{mod.description}</div>
      )}
      <div
        className={`text-[11px] mt-1 font-mono ${
          failed ? 'text-red-400' : 'text-slate-500'
        }`}
      >
        {mod.state}
        {mod.author ? ` · ${mod.author}` : ''}
        {mod.dependencies.length > 0 ? ` · deps: ${mod.dependencies.join(', ')}` : ''}
      </div>
    </div>
  );
}

export function Mods({ view }: { view?: ModsView }) {
  const mods = view?.mods ?? [];
  const errors = view?.errors ?? [];
  return (
    <div className="w-full h-full flex items-center justify-center bg-slate-950/80 select-none">
      <Panel className="w-[560px] max-w-[92vw] max-h-[86vh] p-6 flex flex-col">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-1">
          Mods
        </h2>
        <div className="text-center text-[11px] tracking-wider text-slate-500 uppercase mb-4">
          {mods.length} loaded · global mods must match the host
        </div>

        <div className="flex-1 min-h-0 overflow-y-auto pr-1 space-y-2">
          {mods.length === 0 && (
            <div className="text-center text-sm text-slate-400 py-6">No mods loaded</div>
          )}
          {mods.map((m) => (
            <ModCard key={m.id} mod={m} />
          ))}
          {errors.map((err, i) => (
            <div
              key={`err-${i}`}
              className="border border-red-700/60 bg-red-950/50 px-3 py-2 text-xs text-red-300 font-mono"
            >
              {err}
            </div>
          ))}
        </div>

        <Button variant="ghost" className="w-full mt-4" onClick={() => send({ type: 'back' })}>
          Back
        </Button>
      </Panel>
    </div>
  );
}
