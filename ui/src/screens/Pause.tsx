import { send } from '../ipc';
import { Button } from '../ui';

export function Pause() {
  return (
    <div className="w-full h-full flex flex-col items-center justify-center bg-black/55 select-none">
      <h2 className="text-4xl font-black tracking-[0.25em] text-slate-100 uppercase mb-8 drop-shadow-[0_3px_8px_rgba(0,0,0,0.9)]">
        Paused
      </h2>
      <div className="flex flex-col gap-3 w-64">
        <Button variant="primary" onClick={() => send({ type: 'resume' })}>
          Resume
        </Button>
        <Button onClick={() => send({ type: 'open_settings' })}>Settings</Button>
        <Button variant="danger" onClick={() => send({ type: 'exit_to_menu' })}>
          Exit
        </Button>
      </div>
    </div>
  );
}
