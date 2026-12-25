import type { DesktopLocalDownloadTicket, DesktopTasks } from "@desktop/contracts";

interface DownloadOptions {
  paths: string[];
  tasks: DesktopTasks;
  ticket(): Promise<DesktopLocalDownloadTicket>;
  checkAccess(): void;
  signal: AbortSignal;
  registerCancellation?(id: string, cancel: () => void): () => void;
}

type SavePicker = (options: { suggestedName: string }) => Promise<{
  createWritable(): Promise<WritableStream<Uint8Array>>;
}>;

export async function startLocalDownload(options: DownloadOptions): Promise<void> {
  const { tasks, paths } = options;
  const name = paths.length === 1 ? paths[0]?.split("/").pop() : `${paths.length} 项（ZIP）`;
  const task = await tasks.create({ title: `下载 ${name}`.slice(0, 160), detail: "正在准备下载" });
  const controller = new AbortController();
  const signal = AbortSignal.any([options.signal, controller.signal]);
  const unregister = options.registerCancellation?.(task.id, () => controller.abort());

  async function download() {
    signal.throwIfAborted();
    const ticket = await options.ticket();
    signal.throwIfAborted();
    options.checkAccess();
    // Use a file sink where available so even an unbounded ZIP stream can go straight to disk.
    const picker = (window as Window & { showSaveFilePicker?: SavePicker }).showSaveFilePicker;
    const file =
      picker && navigator.userActivation?.isActive
        ? await picker.call(window, { suggestedName: ticket.fileName })
        : undefined;
    options.checkAccess();
    const response = await fetch(ticket.downloadUrl, {
      signal,
      redirect: "error",
      credentials: "same-origin",
    });
    if (!response.ok || !response.body) throw new Error(`下载失败 (HTTP ${response.status})`);
    const total = Number(response.headers.get("content-length"));
    let received = 0;
    let lastUpdate = -Infinity;
    const stream = response.body.pipeThrough(
      new TransformStream<Uint8Array, Uint8Array>({
        async transform(chunk, output) {
          received += chunk.byteLength;
          const now = performance.now();
          if (now - lastUpdate >= 300) {
            options.checkAccess();
            lastUpdate = now;
            await tasks.update(task.id, {
              progress: total > 0 ? Math.min(99, (received / total) * 100) : null,
              detail: `${ticket.fileName} · 已接收 ${(received / 1048576).toFixed(2)} MB`,
            });
          }
          output.enqueue(chunk);
        },
        flush() {
          signal.throwIfAborted();
          options.checkAccess();
        },
      }),
      { signal },
    );
    if (file) {
      await stream.pipeTo(await file.createWritable(), { signal });
    } else {
      const blob = await new Response(stream).blob();
      signal.throwIfAborted();
      options.checkAccess();
      const url = URL.createObjectURL(blob);
      try {
        const anchor = document.createElement("a");
        anchor.href = url;
        anchor.download = ticket.fileName;
        anchor.click();
      } finally {
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      }
    }
    await tasks.update(task.id, {
      progress: 100,
      detail: `${ticket.fileName} · ${(received / 1048576).toFixed(2)} MB`,
    });
    await tasks.complete(task.id);
  }

  void download()
    .catch(async (error: unknown) => {
      controller.abort();
      const cancelled = error instanceof DOMException && error.name === "AbortError";
      await tasks
        .fail(
          task.id,
          cancelled ? "下载已取消" : error instanceof Error ? error.message : "下载失败",
        )
        .catch(() => undefined);
    })
    .finally(unregister);
}
