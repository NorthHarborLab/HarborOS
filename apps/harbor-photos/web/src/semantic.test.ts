import { describe, expect, it, vi } from "vitest";
import {
  categories,
  downloadModel,
  indexStatus,
  modelSize,
  sendParts,
  verifyModel,
} from "./semantic";

describe("Chinese CLIP download", () => {
  const partial = { enabled: false, installed: false, offset: 131072 };
  const installed = { enabled: false, installed: true, offset: 0 };
  const next = { ...partial, offset: 4194304 };

  it("resumes from the last acknowledged offset and never enables analysis", async () => {
    const call = vi
      .fn()
      .mockResolvedValueOnce(partial)
      .mockResolvedValueOnce(next)
      .mockResolvedValueOnce(installed);
    const progress = vi.fn();
    await expect(
      downloadModel(new AbortController().signal, call, progress),
    ).resolves.toBeUndefined();
    expect(call.mock.calls).toEqual([
      ["status"],
      ["download", { offset: partial.offset }],
      ["download", { offset: next.offset }],
    ]);
    expect(progress.mock.calls).toEqual([[partial], [next], [installed]]);
  });

  it("does not download if another window has installed the model", async () => {
    const call = vi.fn().mockResolvedValue(installed);
    await downloadModel(new AbortController().signal, call, vi.fn());
    expect(call).toHaveBeenCalledExactlyOnceWith("status");
  });

  it("keeps the final receipt on pause without starting another batch", async () => {
    const controller = new AbortController();
    const call = vi
      .fn()
      .mockResolvedValueOnce(partial)
      .mockImplementationOnce(async () => {
        controller.abort();
        return next;
      });
    const progress = vi.fn();
    await downloadModel(controller.signal, call, progress);
    expect(progress).toHaveBeenLastCalledWith(next);
    expect(call).toHaveBeenCalledTimes(2);
    await downloadModel(controller.signal, call, progress);
    expect(call).toHaveBeenCalledTimes(2);
  });

  it("recovers a lost final receipt by checking status once", async () => {
    const call = vi
      .fn()
      .mockResolvedValueOnce(next)
      .mockRejectedValueOnce(Error("timeout"))
      .mockResolvedValueOnce(installed);
    const progress = vi.fn();
    await expect(
      downloadModel(new AbortController().signal, call, progress),
    ).resolves.toBeUndefined();
    expect(call.mock.calls).toEqual([
      ["status"],
      ["download", { offset: next.offset }],
      ["status"],
    ]);
    expect(progress).toHaveBeenLastCalledWith(installed);
  });

  it.each(["network", "storage", "invalid", "conflict"])(
    "refreshes after %s and waits for a new click",
    async (error) => {
      const call = vi
        .fn()
        .mockResolvedValueOnce(partial)
        .mockResolvedValueOnce({ ...partial, error })
        .mockResolvedValueOnce(next);
      const progress = vi.fn();
      await expect(downloadModel(new AbortController().signal, call, progress)).resolves.toBe(
        error,
      );
      expect(call).toHaveBeenCalledTimes(3);
      expect(progress).toHaveBeenLastCalledWith(next);
    },
  );

  it.each([0, 131072, 131073, modelSize])(
    "stops on a stale or malformed receipt at %i",
    async (offset) => {
      const call = vi
        .fn()
        .mockResolvedValueOnce(partial)
        .mockResolvedValueOnce({ ...partial, offset })
        .mockResolvedValueOnce(partial);
      await expect(
        downloadModel(new AbortController().signal, call, vi.fn()),
      ).resolves.toBeDefined();
      expect(call).toHaveBeenCalledTimes(3);
      expect(call).toHaveBeenLastCalledWith("status");
    },
  );
});

describe("local Chinese CLIP import", () => {
  it("rejects the wrong file before upload", async () => {
    await expect(
      verifyModel(new Blob(["unrelated"]), new AbortController().signal),
    ).rejects.toThrow("size");
    expect(modelSize).toBe(190951944);
    expect(categories).toHaveLength(28);
  });
  it("only resends the remaining tail from an acknowledged boundary", async () => {
    const blob = new Blob([new Uint8Array(131072), "tail"]);
    const send = vi.fn(async (offset: number, data: string) => offset + atob(data).length);
    const progress = vi.fn();
    await sendParts(blob, 131072, new AbortController().signal, send, progress);
    expect(send).toHaveBeenCalledExactlyOnceWith(131072, btoa("tail"));
    expect(progress).toHaveBeenCalledWith(blob.size);
  });
  it("does not continue after cancellation or an incorrect receipt", async () => {
    const blob = new Blob([new Uint8Array(131073)]);
    const controller = new AbortController();
    const progress = vi.fn();
    await expect(sendParts(blob, 0, controller.signal, async () => 1, progress)).rejects.toThrow(
      "part",
    );
    expect(progress).not.toHaveBeenCalled();
    const send = vi.fn(async () => {
      controller.abort();
      return 131072;
    });
    await expect(sendParts(blob, 0, controller.signal, send, progress)).rejects.toThrow();
    expect(send).toHaveBeenCalledTimes(1);
  });
});

describe("semantic index status", () => {
  it("keeps 64-bit tickets exact and rejects invalid progress", () => {
    const status = { phase: "building", ticket: "-9223372036854775808", ready: 2, total: 3 };
    expect(indexStatus(status)).toEqual({ ...status, unreadable: 0 });
    expect(indexStatus({ ...status, unreadable: 2 })?.unreadable).toBe(2);
    expect(() => indexStatus({ ...status, unreadable: -1 })).toThrow("index");
    for (const bad of [{ phase: "idle" }, { ticket: 1 }, { ready: -1 }, { total: 1 }])
      expect(() => indexStatus({ ...status, ...bad })).toThrow("index");
  });
});
