import type { DesktopCreateDevSessionInput, DesktopSendDevTurnInput } from "@mistyberry/desktop-sdk";

interface PendingTurn {
  intent: string;
  clientRequestId: string;
  expectedSequence?: number;
}

export function createRequestId(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
    byte.toString(16).padStart(2, "0"),
  ).join("");
}

/** 仅在当前工作台窗口内保留未确认的请求，避免把提示词写入浏览器存储。 */
export function createTurnSubmissions() {
  const pending = new Map<string, PendingTurn>();
  return {
    prepare(
      scope: string,
      input: DesktopCreateDevSessionInput | DesktopSendDevTurnInput,
      sequence?: number,
    ) {
      const intent = JSON.stringify(input);
      const previous = pending.get(scope);
      if (previous?.intent === intent) return previous;
      const next = {
        intent,
        clientRequestId: createRequestId(),
        expectedSequence: sequence,
      };
      pending.set(scope, next);
      return next;
    },
    clear(scope: string, requestId: string) {
      if (pending.get(scope)?.clientRequestId === requestId) pending.delete(scope);
    },
  };
}
