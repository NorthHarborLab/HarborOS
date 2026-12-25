import type { DesktopDataInvalidation, DesktopPushState } from "@desktop/contracts";

export interface TaskUpdatesClient {
  dataLinks: {
    subscribe(listener: (value: DesktopDataInvalidation) => void): () => void;
    connection(): DesktopPushState;
    subscribeConnection(listener: (value: DesktopPushState) => void): () => void;
  };
  resources?: { onDispose(cleanup: () => void): () => void };
}

/** Observes one authorised task; completion returns false and ends the observer. */
export function observeTaskUpdates(options: {
  client: TaskUpdatesClient;
  resource: string;
  taskId: string;
  refresh(): Promise<boolean | void>;
  legacyIntervalMs: number;
  active?: () => boolean;
}): () => void {
  let stopped = false;
  let running = false;
  let queued = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let state = options.client.dataLinks.connection();
  const schedule = () => {
    clearTimeout(timer);
    if (stopped) return;
    const covered = state.resources.includes(options.resource);
    // The host checks one authorised version vector for all covered resources
    // when disconnected and emits invalidations. Do not duplicate it per task.
    if (covered) return;
    timer = setTimeout(() => {
      void refresh();
    }, options.legacyIntervalMs);
  };
  const refresh = async () => {
    if (stopped) return;
    if (running) {
      queued = true;
      return;
    }
    if (options.active?.() === false || (typeof document !== "undefined" && document.hidden)) {
      schedule();
      return;
    }
    running = true;
    try {
      if ((await options.refresh()) === false) stop();
    } catch {
      // The caller reports request errors; leave the observer available for recovery.
    } finally {
      running = false;
      if (queued && !stopped) {
        queued = false;
        void refresh();
      } else schedule();
    }
  };
  const stopEvents = options.client.dataLinks.subscribe((event) => {
    if (event.resource === options.resource && (!event.taskId || event.taskId === options.taskId))
      void refresh();
  });
  const stopConnection = options.client.dataLinks.subscribeConnection((value) => {
    const wasConnected = state.connected;
    state = value;
    if (value.connected && !wasConnected) void refresh();
    else schedule();
  });
  const visible = () => {
    if (!document.hidden) void refresh();
  };
  if (typeof document !== "undefined") document.addEventListener("visibilitychange", visible);
  function stop() {
    if (stopped) return;
    stopped = true;
    clearTimeout(timer);
    stopEvents();
    stopConnection();
    stopDispose?.();
    if (typeof document !== "undefined") document.removeEventListener("visibilitychange", visible);
  }
  const stopDispose = options.client.resources?.onDispose(stop);
  void refresh();
  return stop;
}
