import { onUnmounted, ref } from "vue";
import type { DesktopAppBackend } from "@mistyberry/desktop-sdk";

type State = "off" | "waiting" | "idle" | "read" | "scroll";
interface ChromePort {
  disconnect(): void;
  onDisconnect: { addListener(cb: () => void): void };
  onMessage: { addListener(cb: (message: { kind: string; mode?: string }) => void): void };
  postMessage(value: unknown): void;
}
interface ExtensionHost {
  chrome?: {
    runtime?: { connect(id: string, options: { name: string }): ChromePort; lastError?: unknown };
  };
}

// The one-time code crosses only the local extension boundary. The server sees a device name.
export function useConnect(backend: DesktopAppBackend, report: () => void) {
  const pairName = ref("Chrome");
  const pairToken = ref("");
  const pairState = ref<State>("off");
  let port: ChromePort | undefined, socket: WebSocket | undefined;
  let timer: number | undefined;
  let attempt = 0;
  function unpair() {
    attempt++;
    window.clearTimeout(timer);
    const p = port,
      s = socket;
    port = undefined;
    socket = undefined;
    pairState.value = "off";
    pairToken.value = "";
    p?.disconnect();
    s?.close();
  }
  async function pair() {
    const runtime = (window as ExtensionHost).chrome?.runtime;
    const name = pairToken.value.trim();
    unpair();
    const request = attempt;
    function fail() {
      if (attempt !== request) return;
      unpair();
      report();
    }
    if (!pairName.value || !runtime?.connect || !/^[a-p]{32}\.[a-f0-9-]{36}$/.test(name))
      return fail();
    pairState.value = "waiting";
    timer = window.setTimeout(fail, 12000);
    try {
      const ticket = await backend.createStreamTicket({ path: "/_stream/connect" });
      if (attempt !== request) return;
      const ws = (socket = new WebSocket(ticket.wsUrl));
      ws.onclose = ws.onerror = fail;
      ws.onopen = () => {
        if (attempt === request) ws.send(JSON.stringify({ kind: "hello", name: pairName.value }));
      };
      ws.onmessage = (event) => {
        if (attempt !== request) return;
        try {
          const message = JSON.parse(event.data);
          if (message.kind === "command" && port) return port.postMessage(message);
          if (message.kind !== "ready" || port) return fail();
          const local = (port = runtime.connect(name.slice(0, 32), { name }));
          local.onDisconnect.addListener(() => {
            void runtime.lastError;
            fail();
          });
          local.onMessage.addListener((response) => {
            if (attempt !== request || response.kind === "ping") return;
            if (response.kind === "paired") {
              window.clearTimeout(timer);
              pairState.value = "idle";
              return;
            }
            if (
              response.kind === "state" &&
              (response.mode === "idle" || response.mode === "scroll" || response.mode === "read")
            )
              pairState.value = response.mode;
            else if (response.kind !== "reply") return fail();
            if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(response));
          });
        } catch {
          fail();
        }
      };
    } catch {
      fail();
    }
  }
  onUnmounted(unpair);
  return { pairName, pairToken, pairState, pair, unpair };
}
