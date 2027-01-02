import {
  createDesktopTrackedTask,
  type DesktopLocalArchiveJob,
  type DesktopStorageAdmin,
  type DesktopTasks,
  type DesktopTrackedTask,
} from "@mistyberry/desktop-sdk";
import { shallowReactive } from "vue";
import {
  computeArchiveJobProgressPercent,
  pollArchiveJobUntilSettled,
  runResumableUploadTask,
  type UploadFileCandidate,
  type ResumableUploadApi,
} from "./bulkOperations";
import { errorMessage, formatBytes } from "./format";
import { destinationPath, transferTarget, type TransferTarget } from "./transferTargets";

interface TransferOptions {
  api: Pick<DesktopStorageAdmin, "localArchiveJob" | "localCancelArchiveJob"> & ResumableUploadApi;
  tasks: DesktopTasks;
  refresh(): Promise<void>;
  report(message: string): void;
}

interface UploadBatch {
  directory: string;
  candidates: UploadFileCandidate[];
}

export function createFileTransfers({ api, tasks, refresh, report }: TransferOptions) {
  const active = shallowReactive(new Set<TransferTarget>());
  const cancellations = new Map<string, () => void>();
  const retries = new Map<string, UploadBatch>();
  let queue = Promise.resolve();
  const uploads = new Set<AbortController>();
  let disposed = false;

  async function track<T>(
    title: string,
    targets: TransferTarget[],
    run: (update: (progress: number | null, detail: string) => void) => Promise<T>,
    cancel?: () => void,
    retry?: UploadBatch,
  ): Promise<T> {
    for (const target of targets) active.add(target);
    let task: DesktopTrackedTask | undefined;
    let pending = Promise.resolve();
    let latest: { progress: number | null; detail: string } | undefined;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const flush = () => {
      timer = undefined;
      const current = task;
      const snapshot = latest;
      if (!snapshot || !current || disposed) return;
      latest = undefined;
      pending = pending.then(async () => {
        await current
          .update(snapshot.progress, snapshot.detail.slice(0, 1000))
          .catch(() => undefined);
      });
    };
    const update = (progress: number | null, detail: string) => {
      latest = { progress, detail };
      timer ??= setTimeout(flush, 200);
    };
    try {
      task = await createDesktopTrackedTask(tasks, {
        title: title.slice(0, 160),
        detail: targets[0]?.path.slice(0, 1000),
        cancellable: Boolean(cancel),
        retryable: Boolean(retry),
      });
      if (cancel) cancellations.set(task.task.id, cancel);
      const result = await run(update);
      clearTimeout(timer);
      await pending;
      await task
        .update(
          100,
          targets.length > 1 ? `已完成 ${targets.length} 项` : targets[0]?.path.slice(0, 1000),
        )
        .catch(() => undefined);
      await task.complete().catch(() => report("任务状态同步失败"));
      return result;
    } catch (error) {
      clearTimeout(timer);
      if (task && !disposed) {
        const canRetry = retry && retry.candidates.length > 0;
        if (canRetry) retries.set(task.task.id, retry);
        await pending;
        await task
          .fail(new Error(errorMessage(error, "传输失败").slice(0, 2000)), Boolean(canRetry))
          .catch(() => undefined);
      }
      throw error;
    } finally {
      if (task) cancellations.delete(task.task.id);
      for (const target of targets) active.delete(target);
      if (!disposed) await refresh();
    }
  }

  function upload(batch: UploadBatch) {
    const { directory, candidates } = batch;
    const roots = new Map<string, TransferTarget>();
    let total = 0;
    const entries = candidates.map((candidate) => {
      const name = candidate.relativePath.split("/")[0]!;
      let target = roots.get(name);
      if (!target) {
        target = transferTarget(
          destinationPath(directory, name),
          candidate.relativePath.includes("/") ? "directory" : "file",
          "上传",
        );
        target.progress = 0;
        roots.set(name, target);
      }
      target.sizeBytes += candidate.file.size;
      total += candidate.file.size;
      return { candidate, target };
    });
    const targets = [...roots.values()];
    const retry: UploadBatch = { directory, candidates: [] };
    const controller = new AbortController();
    uploads.add(controller);
    const previous = queue;
    let release!: () => void;
    const finished = new Promise<void>((resolve) => {
      release = resolve;
    });
    queue = previous.then(() => finished);
    void track(
      `上传 ${targets.length === 1 ? targets[0]!.name : targets.length + " 项"}`,
      targets,
      async (update) => {
        update(0, "等待上传");
        await Promise.race([
          previous,
          new Promise<void>((resolve) => {
            controller.signal.addEventListener("abort", () => resolve(), { once: true });
          }),
        ]);
        const uploaded = new Map<TransferTarget, number>();
        let completed = 0;
        let failure: string | undefined;
        for (const { candidate, target } of entries) {
          if (controller.signal.aborted || disposed) break;
          const before = uploaded.get(target) ?? 0;
          try {
            await runResumableUploadTask({
              directoryPath: directory,
              relativePath: candidate.relativePath,
              blob: candidate.file,
              api,
              signal: controller.signal,
              onProgress: (snap) => {
                const bytes = completed + snap.uploadedBytes;
                if (target.sizeBytes)
                  target.progress = Math.min(
                    99,
                    Math.floor((100 * (before + snap.uploadedBytes)) / target.sizeBytes),
                  );
                update(
                  total ? Math.min(99, Math.floor((bytes / total) * 100)) : null,
                  `${formatBytes(bytes)} / ${formatBytes(total)} · ${candidate.relativePath}`,
                );
              },
            });
            completed += candidate.file.size;
            uploaded.set(target, before + candidate.file.size);
            if (before + candidate.file.size === target.sizeBytes) target.progress = 100;
          } catch (error) {
            if (controller.signal.aborted) break;
            retry.candidates.push(candidate);
            failure ??= errorMessage(error, "分片上传中断");
          }
        }
        if (controller.signal.aborted || disposed) {
          retry.candidates = [];
          throw new Error("上传已取消");
        }
        if (failure) throw new Error(`${retry.candidates.length} 项上传失败，${failure}`);
      },
      () => controller.abort(),
      retry,
    )
      .catch((error) => {
        if (!disposed && !controller.signal.aborted) report(errorMessage(error, "上传失败"));
      })
      .finally(() => {
        uploads.delete(controller);
        release();
      });
  }

  async function archive(job: DesktopLocalArchiveJob) {
    const label = job.operation === "compress" ? "压缩" : "解压";
    const target = transferTarget(
      job.targetPath,
      job.operation === "compress" ? "file" : "directory",
      label,
    );
    await track(
      `${label} ${target.name}`,
      [target],
      async (update) => {
        const final = await pollArchiveJobUntilSettled({
          initialJob: job,
          fetchJob: (id) => api.localArchiveJob(id),
          shouldStop: () => disposed,
          onUpdate: (value) => {
            target.progress =
              value.totalBytes || value.totalEntries
                ? computeArchiveJobProgressPercent(value)
                : null;
            update(target.progress, value.targetPath);
          },
        });
        if (final.status !== "completed") throw new Error(final.error || `${label}任务已取消`);
      },
      () => {
        void api
          .localCancelArchiveJob(job.id)
          .catch((error) => report(errorMessage(error, "取消归档任务失败")));
      },
    );
  }

  return {
    active,
    track,
    upload,
    archive,
    cancel: ({ id }: { id: string }) => cancellations.get(id)?.(),
    retry(id: string) {
      const batch = retries.get(id);
      if (!batch) return false;
      retries.delete(id);
      upload(batch);
      return true;
    },
    dispose() {
      disposed = true;
      for (const controller of uploads) controller.abort();
      cancellations.clear();
      retries.clear();
    },
  };
}
