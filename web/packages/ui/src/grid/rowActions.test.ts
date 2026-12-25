import { afterEach, describe, expect, it, vi } from "vitest";
import { bindRowActionWidths } from "./rowActions";

function fixture(initialWidth = 70, innerPadding = 0) {
  let width = initialWidth;
  let contentWidth = 200;
  let mutation: MutationCallback;
  let resize: ResizeObserverCallback;
  let frame: FrameRequestCallback | undefined;
  const disconnectMutations = vi.fn();
  const disconnectResize = vi.fn();
  vi.stubGlobal(
    "MutationObserver",
    class {
      constructor(callback: MutationCallback) {
        mutation = callback;
      }
      observe() {}
      disconnect = disconnectMutations;
    },
  );
  vi.stubGlobal(
    "ResizeObserver",
    class {
      constructor(callback: ResizeObserverCallback) {
        resize = callback;
      }
      observe() {}
      disconnect = disconnectResize;
    },
  );
  vi.stubGlobal("requestAnimationFrame", (callback: FrameRequestCallback) => {
    frame = callback;
    return 1;
  });
  vi.stubGlobal("cancelAnimationFrame", () => {
    frame = undefined;
  });
  const cell = { getAttribute: () => "actions", contains: () => true, parentElement: null };
  const inner = { parentElement: cell };
  vi.stubGlobal("getComputedStyle", (element: object) => ({
    paddingLeft: element === inner ? `${innerPadding}px` : "8px",
    paddingRight: element === inner ? `${innerPadding}px` : "8px",
  }));
  const root = {
    querySelectorAll: () => [
      {
        closest: () => cell,
        parentElement: innerPadding ? inner : cell,
        scrollWidth: contentWidth,
        getBoundingClientRect: () => ({ width: contentWidth }),
      },
    ],
  } as unknown as HTMLElement;
  const column = { id: "actions" };
  const table = {
    getColumnById: vi.fn(() => column),
    getColumnWidth: vi.fn(() => width),
    setColumnWidth: vi.fn(async (_column, nextWidth: number) => {
      width = nextWidth;
      return { status: true };
    }),
    recalculate: vi.fn(async () => {}),
  } as unknown as Parameters<typeof bindRowActionWidths>[1];
  const onError = vi.fn();
  const stop = bindRowActionWidths(root, table, onError);
  return {
    table,
    onError,
    stop,
    disconnectMutations,
    disconnectResize,
    change: (value: number) => {
      contentWidth = value;
      mutation([{ type: "childList" }] as MutationRecord[], {} as MutationObserver);
    },
    resize: () => resize([], {} as ResizeObserver),
    flush: async () => {
      const callback = frame;
      frame = undefined;
      callback?.(0);
      await new Promise<void>((resolve) => setTimeout(resolve, 0));
    },
  };
}

afterEach(() => vi.unstubAllGlobals());

describe("native table row actions", () => {
  it("expands an old menu column to fit real action text and recalculates fixed columns", async () => {
    const f = fixture();
    await f.flush();
    expect(f.table.setColumnWidth).toHaveBeenCalledWith({ id: "actions" }, 218);
    expect(f.table.recalculate).toHaveBeenCalledWith(true);
    f.stop();
  });

  it("keeps a wider saved column and never shrinks it after actions disappear", async () => {
    const f = fixture(400);
    await f.flush();
    f.change(100);
    await f.flush();
    expect(f.table.setColumnWidth).not.toHaveBeenCalled();
    f.stop();
  });

  it("includes Vxe inner-cell padding as well as the table-cell padding", async () => {
    const f = fixture(70, 8);
    await f.flush();
    expect(f.table.setColumnWidth).toHaveBeenCalledWith({ id: "actions" }, 234);
    f.stop();
  });

  it("coalesces row mutations and responds to newly granted actions", async () => {
    const f = fixture();
    f.change(240);
    f.change(320);
    f.resize();
    await f.flush();
    expect(f.table.setColumnWidth).toHaveBeenCalledTimes(1);
    expect(f.table.setColumnWidth).toHaveBeenLastCalledWith({ id: "actions" }, 338);
    f.change(420);
    await f.flush();
    expect(f.table.setColumnWidth).toHaveBeenLastCalledWith({ id: "actions" }, 438);
    f.stop();
  });

  it("disconnects both observers and cancels queued work when its grid unmounts", async () => {
    const f = fixture();
    f.stop();
    f.change(500);
    f.resize();
    await f.flush();
    expect(f.disconnectMutations).toHaveBeenCalledOnce();
    expect(f.disconnectResize).toHaveBeenCalledOnce();
    expect(f.table.setColumnWidth).not.toHaveBeenCalled();
  });
});
