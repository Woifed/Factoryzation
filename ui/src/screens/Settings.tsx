import { send } from '../ipc';
import type { SettingsView } from '../types';
import { Button, Panel, SliderRow } from '../ui';

export function Settings({ view }: { view?: SettingsView }) {
  const s: SettingsView = view ?? {
    vsync: true,
    fov: 75,
    simulation_distance: 8,
    mouse_sensitivity: 0.3,
    master_volume: 1,
    grass_distance: 4,
    lod_distance: 64,
    world_saturation: 1,
  };
  const set = (key: string, value: number | boolean) =>
    send({ type: 'settings_set', key, value });

  return (
    <div className="w-full h-full flex items-center justify-center bg-slate-950/80 select-none">
      <Panel className="w-[620px] max-w-[94vw] max-h-[94vh] overflow-auto p-6">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-5">
          Graphics Settings
        </h2>

        <div className="flex items-center gap-3 py-2">
          <div className="w-36 text-xs font-semibold tracking-wider text-slate-300 uppercase">
            VSync
          </div>
          <Button
            variant={s.vsync ? 'primary' : 'ghost'}
            className="!px-4 !py-1"
            onClick={() => set('vsync', !s.vsync)}
          >
            {s.vsync ? 'ON' : 'OFF'}
          </Button>
        </div>

        <SliderRow
          label="FOV"
          value={s.fov}
          min={60}
          max={120}
          step={1}
          display={s.fov.toFixed(0)}
          onChange={(v) => set('fov', v)}
        />
        <SliderRow
          label="Sim Dist."
          value={s.simulation_distance}
          min={2}
          max={32}
          step={1}
          display={`${s.simulation_distance} chunks`}
          onChange={(v) => set('simulation_distance', v)}
        />
        <SliderRow
          label="Mouse Sens"
          value={s.mouse_sensitivity}
          min={0.05}
          max={1}
          step={0.01}
          display={s.mouse_sensitivity.toFixed(2)}
          onChange={(v) => set('mouse_sensitivity', v)}
        />
        <SliderRow
          label="Master Volume"
          value={s.master_volume}
          min={0}
          max={1}
          step={0.01}
          display={`${Math.round(s.master_volume * 100)}%`}
          onChange={(v) => set('master_volume', v)}
        />
        <SliderRow
          label="Grass Dist"
          value={s.grass_distance}
          min={0}
          max={s.simulation_distance}
          step={1}
          display={s.grass_distance <= 0 ? 'OFF' : `${s.grass_distance} chunks`}
          onChange={(v) => set('grass_distance', v)}
        />
        <SliderRow
          label="LOD Dist"
          value={s.lod_distance}
          min={2}
          max={128}
          step={1}
          display={`${s.lod_distance} chunks`}
          onChange={(v) => set('lod_distance', v)}
        />
        <SliderRow
          label="Saturation"
          value={s.world_saturation}
          min={0}
          max={2}
          step={0.1}
          display={s.world_saturation.toFixed(1)}
          onChange={(v) => set('world_saturation', v)}
        />

        <div className="flex justify-between gap-3 mt-6">
          <Button variant="ghost" onClick={() => send({ type: 'back' })}>
            Back
          </Button>
          <Button onClick={() => send({ type: 'settings_defaults' })}>Defaults</Button>
        </div>
      </Panel>
    </div>
  );
}
