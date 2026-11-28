import type { HostMessage } from '../types/ipc';

interface WebViewHostBridge {
  postMessage(message: unknown): void;
  postMessageWithAdditionalObjects?(message: unknown, additionalObjects: unknown[]): void;
  addEventListener(type: 'message', listener: (ev: { data: HostMessage }) => void): void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebViewHostBridge;
    };
  }
}

export function postToHost(action: string, payload: Record<string, unknown> = {}): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  wv.postMessage({ action, payload });
}

export function postFilesToHost(
  action: string,
  payload: Record<string, unknown>,
  files: FileList | File[],
): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  const list = Array.from(files);
  if (wv.postMessageWithAdditionalObjects) {
    wv.postMessageWithAdditionalObjects(JSON.stringify({ action, payload }), list);
  } else {
    wv.postMessage({ action, payload });
  }
}

export function onHostMessage(handler: (msg: HostMessage) => void): void {
  const wv = window.chrome?.webview;
  if (!wv) return;
  wv.addEventListener('message', (ev) => {
    if (ev.data && typeof ev.data === 'object' && 'type' in ev.data) {
      handler(ev.data);
    }
  });
}
