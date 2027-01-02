import type { DesktopDevSessionStreamEvent } from "@mistyberry/desktop-sdk";
import type { TurnStream } from "./turnSignal";

export function turnSignalFixture() {
  const listeners = new Set<(message: DesktopDevSessionStreamEvent) => void>();
  const streams = new Map<string, string>();
  const api: TurnStream = {
    async streamSession(id, _cursor, streamId = "test") {
      streams.set(streamId, id);
      return { streamId };
    },
    onSessionStream(listener) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    async stopSessionStream(key) {
      streams.delete(key);
    },
  };
  return {
    api,
    streams,
    signal: (type: "done" | "error" = "done") => {
      for (const [streamId, sessionId] of [...streams])
        for (const listener of [...listeners]) listener({ streamId, sessionId, type });
    },
  };
}
