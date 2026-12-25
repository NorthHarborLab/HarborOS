/** Resources registered here share a module/connection lifetime. Disposal is idempotent and exhaustive. */
export function createResourceScope(
  onError: (error: unknown) => void = (error) => console.error("Resource cleanup failed", error),
) {
  const controller = new AbortController();
  const cleanups = new Set<() => void>();
  const requests = new Map<string, { controller: AbortController; generation: number }>();
  let requestGeneration = 0;
  let disposed = false;
  function onDispose(cleanup: () => void): () => void {
    let active = true;
    const release = () => {
      if (!active) return;
      active = false;
      cleanups.delete(release);
      try {
        cleanup();
      } catch (error) {
        try {
          onError(error);
        } catch {
          /* Continue disposing the remaining resources. */
        }
      }
    };
    if (disposed) release();
    else cleanups.add(release);
    return release;
  }
  function timeout(callback: () => void, delay: number) {
    if (disposed) return () => {};
    const timer = setTimeout(() => {
      release();
      if (!disposed) callback();
    }, delay);
    const release = onDispose(() => clearTimeout(timer));
    return release;
  }
  function interval(callback: () => void, delay: number) {
    if (disposed) return () => {};
    const timer = setInterval(() => {
      if (!disposed) callback();
    }, delay);
    return onDispose(() => clearInterval(timer));
  }
  return {
    signal: controller.signal,
    get disposed() {
      return disposed;
    },
    get size() {
      return cleanups.size;
    },
    onDispose,
    timeout,
    interval,
    listen(
      target: EventTarget,
      type: string,
      listener: EventListener,
      options?: AddEventListenerOptions | boolean,
    ) {
      if (disposed) return () => {};
      target.addEventListener(type, listener, options);
      return onDispose(() => target.removeEventListener(type, listener, options));
    },
    own<T extends { dispose(): void }>(resource: T): T {
      onDispose(() => resource.dispose());
      return resource;
    },
    worker(worker: Worker) {
      onDispose(() => worker.terminate());
      return worker;
    },
    objectUrl(blob: Blob) {
      if (disposed) throw new Error("Resource scope is disposed");
      const url = URL.createObjectURL(blob);
      onDispose(() => URL.revokeObjectURL(url));
      return url;
    },
    /** Runs one request per intent key and rejects results superseded by a newer request. */
    async latest<T>(key: string, task: (signal: AbortSignal) => Promise<T>): Promise<T> {
      if (disposed) throw new Error("Resource scope is disposed");
      requests.get(key)?.controller.abort();
      const current = { controller: new AbortController(), generation: ++requestGeneration };
      requests.set(key, current);
      const abortFromScope = () => current.controller.abort();
      controller.signal.addEventListener("abort", abortFromScope, { once: true });
      try {
        const result = await task(current.controller.signal);
        if (disposed || requests.get(key)?.generation !== current.generation) {
          throw supersededRequestError();
        }
        return result;
      } catch (error) {
        if (
          current.controller.signal.aborted &&
          requests.get(key)?.generation !== current.generation
        ) {
          throw supersededRequestError();
        }
        throw error;
      } finally {
        controller.signal.removeEventListener("abort", abortFromScope);
        if (requests.get(key)?.generation === current.generation) requests.delete(key);
      }
    },
    cancelLatest(key: string) {
      const current = requests.get(key);
      if (!current) return;
      requests.delete(key);
      current.controller.abort();
    },
    dispose() {
      if (disposed) return;
      disposed = true;
      controller.abort();
      requests.clear();
      for (const release of [...cleanups].reverse()) release();
      cleanups.clear();
    },
  };
}
export type ResourceScope = ReturnType<typeof createResourceScope>;

/** Identifies an intentionally discarded response from an older request. */
export function isSupersededRequest(error: unknown): boolean {
  return error instanceof Error && Reflect.get(error, "code") === "SUPERSEDED";
}

function supersededRequestError(): Error {
  return Object.assign(new Error("Request was superseded"), { code: "SUPERSEDED" });
}
