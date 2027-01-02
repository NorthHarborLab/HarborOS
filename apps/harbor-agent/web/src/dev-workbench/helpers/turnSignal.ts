import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import { createRequestId } from "./turnSubmission";

export type TurnStream = Pick<
  ReturnType<typeof createDesktopClient>["devWorkbench"],
  "streamSession" | "onSessionStream" | "stopSessionStream"
>;

/** Only a wake-up signal. Re-read the authorized snapshot before any new dispatch. */
export function waitForTurn(
  api: TurnStream,
  id: string,
  cursor: number,
  signal: AbortSignal,
  approvals = true,
) {
  return new Promise<void>((resolve, reject) => {
    signal.throwIfAborted();
    const key = createRequestId();
    let closed = false;
    const unsubscribe = api.onSessionStream((message) => {
      if (message.streamId !== key || message.sessionId !== id) return;
      if (message.type === "error") finish(new Error("轮次事件流已断开"));
      else if (message.type === "done" || (approvals && message.event?.kind === "approval"))
        finish();
    });
    const abort = () => finish(signal.reason);
    const close = () => void api.stopSessionStream(key).catch(() => {});
    function finish(error?: unknown) {
      if (closed) return;
      closed = true;
      unsubscribe();
      signal.removeEventListener("abort", abort);
      close();
      if (error) reject(error);
      else resolve();
    }
    signal.addEventListener("abort", abort, { once: true });
    void api.streamSession(id, cursor, key).then(() => {
      if (closed) close();
    }, finish);
  });
}
