import { send } from '../ipc';
import type { AvatarView } from '../types';
import { Button, Panel } from '../ui';

export function Avatar({ view }: { view?: AvatarView }) {
  const available = view?.available ?? [];
  const selected = view?.selected ?? '';

  return (
    <div className="w-full h-full flex items-center justify-center bg-gradient-to-b from-slate-950/85 via-slate-900/75 to-slate-950/90 select-none">
      <Panel className="w-[620px] max-w-[94vw] max-h-[90vh] overflow-auto p-6">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-2">
          Avatar
        </h2>
        <p className="text-center text-xs tracking-wider text-slate-400 mb-5">
          Выберите модель персонажа для себя. Другие игроки увидят её в мультиплеере.
        </p>

        <div className="flex flex-col gap-2 mb-6">
          {available.length === 0 ? (
            <div className="text-center text-sm text-slate-400 py-8">
              Модели не найдены. Поместите .bbmodel файлы в папку Avatars.
            </div>
          ) : (
            available.map((name) => {
              const active = name === selected;
              return (
                <button
                  key={name}
                  onClick={() => send({ type: 'select_avatar', name })}
                  className={`flex items-center justify-between px-4 py-3 rounded-lg border transition-colors text-left ${
                    active
                      ? 'border-sky-400/80 bg-sky-500/20 text-slate-50'
                      : 'border-slate-700/70 bg-slate-900/60 text-slate-300 hover:border-slate-500 hover:bg-slate-800/70'
                  }`}
                >
                  <div>
                    <div className="text-sm font-semibold tracking-wide">
                      {name.replace(/\.bbmodel$/i, '')}
                    </div>
                    <div className="text-[11px] text-slate-400">{name}</div>
                  </div>
                  <span
                    className={`text-[11px] font-bold tracking-widest uppercase ${
                      active ? 'text-sky-300' : 'text-slate-500'
                    }`}
                  >
                    {active ? 'Selected' : 'Select'}
                  </span>
                </button>
              );
            })
          )}
        </div>

        <div className="flex justify-between gap-3">
          <Button variant="ghost" onClick={() => send({ type: 'back' })}>
            Back
          </Button>
          <div className="text-xs self-center text-slate-400 tracking-wider">
            {selected ? `Текущий: ${selected}` : 'Не выбран'}
          </div>
        </div>
      </Panel>
    </div>
  );
}
