declare global {
  interface Window {
    ipc?: { postMessage: (message: string) => void };
    __FZ_SET_STATE__?: (json: string) => void;
  }
}

export function send(action: Record<string, unknown>): void {
  window.ipc?.postMessage(JSON.stringify(action));
}
