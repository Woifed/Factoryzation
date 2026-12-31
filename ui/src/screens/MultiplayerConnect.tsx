import { send } from '../ipc';
import type { MultiplayerView } from '../types';
import { Button, FieldLabel, Panel, TextField } from '../ui';

export function MultiplayerConnect({ view }: { view?: MultiplayerView }) {
  const ip = view?.ip ?? '127.0.0.1';
  const port = view?.port ?? '7777';
  return (
    <div className="w-full h-full flex items-center justify-center bg-slate-950/80 select-none">
      <Panel className="w-[420px] max-w-[92vw] p-6">
        <h2 className="text-center text-2xl font-bold tracking-[0.2em] text-slate-100 uppercase mb-6">
          Multiplayer
        </h2>

        <FieldLabel>IP Address</FieldLabel>
        <TextField
          value={ip}
          maxLength={64}
          onChange={(value) => send({ type: 'set_ip', value })}
          className="mb-4"
        />

        <FieldLabel>Port</FieldLabel>
        <TextField
          value={port}
          maxLength={5}
          onChange={(value) => send({ type: 'set_port', value })}
          className="mb-5"
        />

        <div className="flex gap-2">
          <Button variant="primary" className="flex-1" onClick={() => send({ type: 'connect' })}>
            Connect
          </Button>
          <Button className="flex-1" onClick={() => send({ type: 'host' })}>
            Host Game
          </Button>
        </div>

        <div className="h-8 mt-3 flex items-center justify-center text-xs tracking-wider text-sky-300 uppercase">
          {view?.status ?? ''}
        </div>

        <Button variant="ghost" className="w-full" onClick={() => send({ type: 'back' })}>
          Back
        </Button>
      </Panel>
    </div>
  );
}
