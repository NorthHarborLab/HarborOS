import { afterEach, expect, it, vi } from "vitest";
import type { DesktopTasks } from "@desktop/contracts";
import { startLocalDownload } from "./localDownload";

afterEach(() => vi.unstubAllGlobals());

function setup() {
  const tasks = {
    create: vi.fn().mockResolvedValue({ id: "task-1" }),
    update: vi.fn().mockResolvedValue({}),
    fail: vi.fn().mockResolvedValue({}),
    complete: vi.fn().mockResolvedValue({}),
    list: vi.fn(),
    open: vi.fn(),
  } satisfies DesktopTasks;
  const write = vi.fn();
  const close = vi.fn();
  const abort = vi.fn();
  const unregister = vi.fn();
  const registerCancellation = vi.fn<(id: string, cancel: () => void) => () => void>(
    () => unregister,
  );
  const picker = vi.fn().mockResolvedValue({
    createWritable: async () => new WritableStream<Uint8Array>({ write, close, abort }),
  });
  vi.stubGlobal("window", { showSaveFilePicker: picker });
  vi.stubGlobal("navigator", { userActivation: { isActive: true } });
  const ticket = {
    downloadUrl: "https://desktop.example/api/storage/local-files/download/ticket",
    fileName: "folder.zip",
    ticket: "ticket",
    expiresAt: "",
    isArchiveStream: true,
  };
  const options = {
    tasks,
    ticket: async () => ticket,
    paths: ["/home/test/folder"],
    checkAccess: vi.fn(),
    registerCancellation,
    signal: new AbortController().signal,
  };
  return { options, tasks, write, close, abort, unregister, registerCancellation };
}

it("streams a ZIP to the chosen file and keeps progress indeterminate until the sink closes", async () => {
  const { options, tasks, write, close, unregister } = setup();
  const bytes = new Uint8Array([1, 2, 3, 4]);
  vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(bytes)));
  await startLocalDownload(options);
  await vi.waitFor(() => expect(unregister).toHaveBeenCalledOnce());
  expect(write.mock.calls[0]?.[0]).toEqual(bytes);
  expect(tasks.update).toHaveBeenNthCalledWith(
    1,
    "task-1",
    expect.objectContaining({ progress: null }),
  );
  expect(tasks.update).toHaveBeenLastCalledWith(
    "task-1",
    expect.objectContaining({ progress: 100 }),
  );
  expect(close).toHaveBeenCalledBefore(tasks.complete);
  expect(tasks.fail).not.toHaveBeenCalled();
});

it("cancels a pending transfer in the task center and discards partially written bytes", async () => {
  const { options, tasks, write, close, abort, unregister, registerCancellation } = setup();
  const body = new ReadableStream<Uint8Array>({
    start(controller) {
      controller.enqueue(new Uint8Array(4));
    },
  });
  vi.stubGlobal(
    "fetch",
    vi.fn().mockResolvedValue(new Response(body, { headers: { "Content-Length": "10" } })),
  );
  await startLocalDownload(options);
  await vi.waitFor(() => expect(write).toHaveBeenCalledOnce());
  expect(tasks.update).toHaveBeenCalledWith("task-1", expect.objectContaining({ progress: 40 }));
  registerCancellation.mock.calls[0]![1]();
  await vi.waitFor(() => expect(unregister).toHaveBeenCalledOnce());
  expect(abort).toHaveBeenCalledOnce();
  expect(close).not.toHaveBeenCalled();
  expect(tasks.complete).not.toHaveBeenCalled();
  expect(tasks.fail).toHaveBeenCalledWith("task-1", "下载已取消");
});
