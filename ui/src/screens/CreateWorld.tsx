import { send } from '../ipc';
import type { CreateWorldView, UiMeta } from '../types';
import { Button, FieldLabel, Panel, SliderRow, TextField } from '../ui';

const LABELS = [
  'FREQUENCY',
  'HEIGHT',
  'CAVES',
  'PERSISTENCE',
  'LACUNARITY',
  'SEA LEVEL',
  'OCTAVES',
];

const STEPS = [0.0005, 1, 0.1, 0.01, 0.1, 1, 1];

function formatSlider(i: number, v: number): string {
  switch (i) {
    case 0:
      return v.toFixed(3);
    case 1:
      return v.toFixed(0);
    case 2:
      return v <= 0 ? 'OFF' : v.toFixed(1);
    case 3:
      return v.toFixed(2);
    case 4:
      return v.toFixed(2);
    case 5:
      return v.toFixed(0);
    case 6:
      return v.toFixed(0);
    default:
      return v.toFixed(1);
  }
}

export function CreateWorld({
  view,
  meta,
}: {
  view?: CreateWorldView;
  meta?: UiMeta;
}) {
  const name = view?.name ?? 'New World';
  const seed = view?.seed ?? '42';
  const mode = view?.mode ?? 'Survival';
  const sliders = view?.sliders ?? [0.005, 64, 1, 0.5, 2, 32, 6];
  const ranges = meta?.slider_ranges ?? [
    [0.001, 0.02],
    [16, 128],
    [0, 3],
    [0.1, 0.9],
    [1, 4],
    [8, 64],
    [1, 10],
  ];

  return (
    <div className="w-full h-full flex items-center justify-center bg-slate-950/80 select-none">
      <Panel className="w-[860px] max-w-[95vw] max-h-[94vh] overflow-auto p-6">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-5">
          Create World
        </h2>

        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
          <div>
            <FieldLabel>Game Mode</FieldLabel>
            <div className="flex gap-2 mb-4">
              {(['Survival', 'Creative'] as const).map((m) => (
                <Button
                  key={m}
                  variant={mode === m ? 'primary' : 'ghost'}
                  className="flex-1"
                  onClick={() => send({ type: 'set_mode', mode: m })}
                >
                  {m}
                </Button>
              ))}
            </div>

            <FieldLabel>World Name</FieldLabel>
            <TextField
              value={name}
              maxLength={24}
              onChange={(value) => send({ type: 'set_name', value })}
              onEnter={() => send({ type: 'create_world' })}
              className="mb-4"
            />

            <FieldLabel>Seed</FieldLabel>
            <div className="flex gap-2 mb-4">
              <TextField
                value={seed}
                maxLength={12}
                onChange={(value) => send({ type: 'set_seed', value })}
                onEnter={() => send({ type: 'create_world' })}
              />
              <Button onClick={() => send({ type: 'random_seed' })}>Rnd</Button>
            </div>

            <div className="border-t border-slate-700/60 pt-3">
              {LABELS.map((label, i) => {
                const [min, max] = ranges[i] ?? [0, 1];
                return (
                  <SliderRow
                    key={label}
                    label={label}
                    value={sliders[i] ?? min}
                    min={min}
                    max={max}
                    step={STEPS[i]}
                    display={formatSlider(i, sliders[i] ?? min)}
                    onChange={(value) => send({ type: 'slider', index: i, value })}
                  />
                );
              })}
            </div>
          </div>

          <div className="flex flex-col">
            <FieldLabel>Preview</FieldLabel>
            <div className="flex-1 flex items-start justify-center bg-slate-900/90 border border-slate-700/70 p-2">
              {view?.preview ? (
                <img
                  src={view.preview}
                  alt="World preview"
                  className="w-full max-w-[320px] aspect-square object-cover"
                  style={{ imageRendering: 'pixelated' }}
                />
              ) : (
                <div className="w-full aspect-square bg-slate-800/50" />
              )}
            </div>
          </div>
        </div>

        <div className="flex justify-between gap-3 mt-6">
          <Button variant="ghost" onClick={() => send({ type: 'back' })}>
            Back
          </Button>
          <Button variant="primary" onClick={() => send({ type: 'create_world' })}>
            Create World
          </Button>
        </div>
      </Panel>
    </div>
  );
}
