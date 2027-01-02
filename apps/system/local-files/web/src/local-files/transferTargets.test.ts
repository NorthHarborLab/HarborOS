import type { DesktopLocalFileEntry, DesktopLocalFileProperties } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it, vi } from "vitest";
import { mergeTargets, observeTransfer, planTargets, transferTarget } from "./transferTargets";

const file = {
  name: "data.bin",
  path: "/src/data.bin",
  entryKind: "file",
  sizeBytes: 100,
} as const;
const folder = { name: "v1.0", path: "/src/v1.0", entryKind: "directory", sizeBytes: 0 } as const;

afterEach(() => vi.useRealTimers());

describe("transfer targets", () => {
  it("preserves directory suffixes and resolves file conflicts in host order", () => {
    const targets = planTargets(
      [file, folder, { ...file, path: "/other/data.bin" }],
      "/",
      "复制",
      new Set(["data.bin", "data (副本).bin", "v1.0"]),
    );
    expect(targets.map((row) => row.path)).toEqual([
      "/data (副本 2).bin",
      "/v1.0 (副本)",
      "/data (副本 3).bin",
    ]);
    expect(targets[1]?.entryKind).toBe("directory");
  });

  it("keeps a partially materialized target inert until refresh", () => {
    const target = transferTarget("/dst/data.bin", "file", "上传");
    const entry = { ...file, path: target.path } as DesktopLocalFileEntry;
    expect(mergeTargets([entry], [target, target])).toEqual([target]);
    expect(mergeTargets([entry], [])).toEqual([entry]);
  });

  it("samples file bytes and directory children without claiming completion before the response", async () => {
    vi.useFakeTimers();
    const sources = [file, folder];
    const targets = planTargets(sources, "/dst", "复制", new Set());
    const localProperties = vi
      .fn<() => Promise<DesktopLocalFileProperties>>()
      .mockRejectedValueOnce(new Error("not yet present"))
      .mockResolvedValueOnce({ entry: { sizeBytes: 60 } } as DesktopLocalFileProperties)
      .mockResolvedValueOnce({ entry: { sizeBytes: 100 } } as DesktopLocalFileProperties)
      .mockResolvedValueOnce({ directChildCount: 4 } as DesktopLocalFileProperties)
      .mockResolvedValueOnce({ directChildCount: 1 } as DesktopLocalFileProperties);
    const update = vi.fn();
    const stop = observeTransfer({ localProperties }, sources, targets, false, update);
    await vi.advanceTimersToNextTimerAsync();
    expect(update).not.toHaveBeenCalled();
    await vi.advanceTimersToNextTimerAsync();
    expect(targets[0]?.progress).toBe(60);
    expect(update).toHaveBeenLastCalledWith(30, "/dst/data.bin");
    await vi.advanceTimersToNextTimerAsync();
    await vi.advanceTimersToNextTimerAsync();
    expect(targets[1]?.progress).toBe(25);
    expect(update).toHaveBeenLastCalledWith(62, "直属项 1/4 · /dst/v1.0");
    stop();
    await vi.advanceTimersByTimeAsync(10000);
    expect(localProperties).toHaveBeenCalledTimes(5);
  });
});
