import { mockReply } from "./mock";

// Talks to the tray host through WebView2. In a plain browser (vite dev) there
// is no host, so sample data is returned instead and the UI says so.

interface HostReply {
  id: string;
  ok: boolean;
  data?: unknown;
  error?: string | null;
}

interface WebView {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (event: { data: HostReply }) => void): void;
}

const webview: WebView | undefined = (window as unknown as { chrome?: { webview?: WebView } }).chrome?.webview;

export const isHosted = webview !== undefined;

const pending = new Map<string, { resolve: (v: unknown) => void; reject: (e: Error) => void }>();
let counter = 0;

webview?.addEventListener("message", (event) => {
  const reply = event.data;
  const waiter = pending.get(reply.id);
  if (!waiter) return;
  pending.delete(reply.id);
  if (reply.ok) waiter.resolve(reply.data);
  else waiter.reject(new Error(reply.error ?? "request failed"));
});

export function request<T>(command: string, arg?: string, timeoutMs = 15000): Promise<T> {
  if (!webview) return mockReply(command, arg) as Promise<T>;

  const id = `r${++counter}`;
  return new Promise<T>((resolve, reject) => {
    pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
    webview.postMessage({ id, command, arg });
    setTimeout(() => {
      if (pending.delete(id)) reject(new Error("host did not answer"));
    }, timeoutMs);
  });
}

/** Tells the host the page has drawn its first screen (written to its log). */
export function announceReady() {
  webview?.postMessage({ id: "ready", command: "ready" });
}
