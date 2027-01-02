import type { Frame } from "@playwright/test";

export async function directCall(frame: Frame, method: string, params: unknown) {
  return frame.evaluate(
    async ({ method, params }) => {
      const encoded = new URLSearchParams(location.hash.slice(1)).get("desktop")!;
      const bootstrap = JSON.parse(atob(encoded.replaceAll("-", "+").replaceAll("_", "/"))) as {
        hostOrigin: string;
        instanceId: string;
        sessionId: string;
        generation: number;
      };
      const requestId = crypto.randomUUID();
      return new Promise<{ ok: boolean; result?: unknown; error?: { message: string } }>(
        (resolve) => {
          const receive = (event: MessageEvent) => {
            if (event.data.requestId === requestId) {
              window.removeEventListener("message", receive);
              resolve(event.data);
            }
          };
          window.addEventListener("message", receive);
          parent.postMessage(
            {
              ...bootstrap,
              channel: "mistyberry.desktop.v1",
              kind: "request",
              requestId,
              method,
              params,
            },
            bootstrap.hostOrigin,
          );
        },
      );
    },
    { method, params },
  );
}
