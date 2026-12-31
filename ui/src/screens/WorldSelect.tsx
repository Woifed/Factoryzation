import { send } from '../ipc';
import type { WorldSelectView } from '../types';
import { Button, Panel } from '../ui';

export function WorldSelect({ view }: { view?: WorldSelectView }) {
  const worlds = view?.worlds ?? [];
  const scroll = view?.scroll ?? 0;
  const maxVisible = view?.max_visible ?? 10;
  const visible = worlds.slice(scroll, scroll + maxVisible);
  const confirm = view?.confirm_delete;

  return (
    <div className="w-full h-full flex items-center justify-center bg-slate-950/75 select-none">
      <Panel className="w-[540px] max-w-[92vw] p-6">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-5">
          Select World
        </h2>

        <div className="bg-slate-900/80 border border-slate-700/60 min-h-[280px] p-2">
          {visible.length === 0 ? (
            <div className="h-full flex items-center justify-center text-slate-500 text-sm tracking-wider uppercase">
              No saved worlds
            </div>
          ) : (
            <div className="flex flex-col gap-1">
              {visible.map((name) => (
                <div
                  key={name}
                  className="flex items-center gap-2 px-2 py-2 bg-slate-800/60 hover:bg-slate-700/70 border border-slate-700/50 rounded-sm"
                >
                  <button
                    type="button"
                    onClick={() => send({ type: 'select_world', name })}
                    className="flex-1 text-left text-sm font-mono text-slate-100 truncate cursor-pointer hover:text-sky-300"
                  >
                    {name}
                  </button>
                  <Button
                    variant="danger"
                    className="!px-2 !py-1 !text-[11px]"
                    onClick={() => send({ type: 'delete_ask', name })}
                  >
                    Del
                  </Button>
                </div>
              ))}
            </div>
          )}
        </div>

        {(scroll > 0 || scroll + maxVisible < worlds.length) && (
          <div className="mt-2 flex justify-center gap-4 text-xs text-slate-400">
            <button
              type="button"
              disabled={scroll <= 0}
              onClick={() => send({ type: 'world_scroll', delta: 1 })}
              className="cursor-pointer disabled:opacity-30 hover:text-sky-300"
            >
              ▲ UP
            </button>
            <button
              type="button"
              disabled={scroll + maxVisible >= worlds.length}
              onClick={() => send({ type: 'world_scroll', delta: -1 })}
              className="cursor-pointer disabled:opacity-30 hover:text-sky-300"
            >
              ▼ DOWN
            </button>
          </div>
        )}

        <div className="h-6 mt-2 text-center text-xs tracking-wider text-red-400 uppercase">
          {view?.status ?? ''}
        </div>

        <div className="flex justify-between gap-3 mt-3">
          <Button variant="ghost" onClick={() => send({ type: 'back' })}>
            Back
          </Button>
          <Button variant="primary" onClick={() => send({ type: 'open_create_world' })}>
            Create
          </Button>
        </div>
      </Panel>

      {confirm && (
        <div className="absolute inset-0 flex items-center justify-center bg-black/70">
          <Panel className="w-80 p-6 text-center">
            <div className="text-lg font-bold tracking-widest text-red-300 uppercase mb-2">
              Delete World?
            </div>
            <div className="text-sm font-mono text-slate-200 mb-1">{confirm}</div>
            <div className="text-[11px] tracking-wider text-slate-400 uppercase mb-5">
              This cannot be undone
            </div>
            <div className="flex justify-center gap-3">
              <Button variant="danger" onClick={() => send({ type: 'delete_confirm' })}>
                Delete
              </Button>
              <Button variant="ghost" onClick={() => send({ type: 'delete_cancel' })}>
                Cancel
              </Button>
            </div>
          </Panel>
        </div>
      )}
    </div>
  );
}
