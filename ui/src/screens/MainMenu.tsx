import { send } from '../ipc';
import { Button } from '../ui';

export function MainMenu() {
  return (
    <div className="w-full h-full flex flex-col items-center justify-center bg-gradient-to-b from-slate-950/80 via-slate-900/60 to-slate-950/90 select-none">
      <div className="mb-10 text-center">
        <h1 className="text-5xl md:text-6xl font-black tracking-[0.22em] text-slate-100 drop-shadow-[0_4px_12px_rgba(0,0,0,0.9)]">
          FACTORYZATION
        </h1>
        <div className="mt-2 text-xs tracking-[0.4em] text-sky-400/80 uppercase">v0.1</div>
      </div>

      <div className="flex flex-col gap-3 w-64">
        <Button variant="primary" onClick={() => send({ type: 'play' })}>
          Play
        </Button>
        <Button onClick={() => send({ type: 'open_multiplayer' })}>Multiplayer</Button>
        <Button onClick={() => send({ type: 'open_avatars' })}>Avatar</Button>
        <Button onClick={() => send({ type: 'open_mods' })}>Mods</Button>
        <Button variant="danger" onClick={() => send({ type: 'quit' })}>
          Quit
        </Button>
      </div>

      <div className="absolute bottom-5 text-center text-[11px] leading-relaxed tracking-wider text-slate-400/80 uppercase">
        WASD move · SPACE jump · E inventory · T chat · Q drop · ESC pause
      </div>
    </div>
  );
}
