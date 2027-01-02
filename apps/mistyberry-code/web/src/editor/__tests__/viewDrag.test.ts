import { afterEach, describe, expect, it, vi } from "vitest";
import { Files } from "lucide-vue-next";
import { createSSRApp, h, shallowRef } from "vue";
import { renderToString } from "vue/server-renderer";
import { resetFallbackLayoutStorage, useWorkspace } from "../workspace/layout";
import { useViewDrag } from "../workspace/useViewDrag";

async function workspace() {
  resetFallbackLayoutStorage();
  const keyboard = new EventTarget();
  vi.stubGlobal("window", keyboard);
  const state = useWorkspace("drag-test", [
    { id: "files", label: "文件", edge: "left", icon: Files, initial: true },
    { id: "search", label: "搜索", edge: "left", icon: Files },
    { id: "git", label: "Git", edge: "right", icon: Files, initial: true },
  ]);
  const root = {
    getBoundingClientRect: () => ({
      x: 0,
      y: 0,
      toJSON: () => ({}),
      left: 0,
      top: 0,
      right: 1200,
      bottom: 780,
      width: 1200,
      height: 780,
    }),
  } as HTMLElement;
  Object.assign(root, {
    querySelectorAll: () =>
      (["left", "right"] as const).map((edge) => ({
        dataset: { edge },
        getBoundingClientRect: () => ({
          left: edge === "left" ? 0 : 1156,
          right: edge === "left" ? 44 : 1200,
          width: 44,
          top: 0,
          bottom: 780,
        }),
        querySelectorAll: vi.fn(() =>
          state.rails.value[edge].map(({ id }, index) => ({
            dataset: { view: id },
            getBoundingClientRect: () => ({ top: index * 44, height: 44 }),
          })),
        ),
      })),
  });
  let drag!: ReturnType<typeof useViewDrag>;
  await renderToString(
    createSSRApp({
      setup() {
        drag = useViewDrag(shallowRef(root), state);
        return () => h("div");
      },
    }),
  );
  return { state, drag, keyboard };
}

function pointer(clientX: number, clientY: number, pointerId = 1) {
  const event: Partial<PointerEvent> = {
    isPrimary: true,
    button: 0,
    pointerId,
    clientX,
    clientY,
    currentTarget: Object.assign(new EventTarget(), { setPointerCapture: vi.fn() }),
    target: Object.assign(new EventTarget(), { closest: () => null }),
  };
  return event as PointerEvent;
}
const click = { detail: 1 } as MouseEvent;
afterEach(() => vi.unstubAllGlobals());

describe("活动栏指针手势", () => {
  it("跨栏插入后忽略释放带来的点击，并在其他指针抬起时保持拖动", async () => {
    const { state, drag } = await workspace();
    drag.beginDrag(pointer(20, 65), "search");
    drag.trackDrag(pointer(1170, 10));
    expect(drag.target.value).toEqual({ edge: "right", before: "git" });
    drag.endDrag(pointer(20, 10, 2));
    expect(drag.dragging.value).toBe("search");
    drag.endDrag(pointer(1170, 10));
    drag.toggleView(click, "search");
    expect(state.rails.value.right.map((view) => view.id)).toEqual(["search", "git"]);
    expect(state.active.value).toEqual({ left: "files", right: "search", bottom: "" });
  });
  it("同栏按中点排序，轻微抖动按点击处理", async () => {
    const { state, drag } = await workspace();
    drag.beginDrag(pointer(21, 60), "search");
    drag.trackDrag(pointer(20, 5));
    drag.endDrag(pointer(20, 5));
    drag.toggleView(click, "search");
    expect(state.rails.value.left.map((view) => view.id)).toEqual(["search", "files"]);
    expect(state.active.value.left).toBe("files");
    drag.beginDrag(pointer(21, 20), "search");
    drag.trackDrag(pointer(23, 22));
    drag.endDrag(pointer(23, 22));
    drag.toggleView(click, "search");
    expect(state.active.value.left).toBe("search");
  });
  it("取消、失去捕获或移出窗口都不改布局，底部空白区可以接收图标", async () => {
    const { state, drag, keyboard } = await workspace();
    for (const cancel of ["escape", "lost", "outside", "bottom"]) {
      drag.beginDrag(pointer(21, 22), "files");
      drag.trackDrag(pointer(620, 750));
      if (cancel === "escape")
        keyboard.dispatchEvent(Object.assign(new Event("keydown"), { key: "Escape" }));
      if (cancel === "lost") drag.lostDrag(pointer(620, 750));
      drag.endDrag(pointer(620, cancel === "outside" ? 900 : 750));
      expect(state.visible("files")).toBe(true);
      expect(state.active.value.bottom).toBe(cancel === "bottom" ? "files" : "");
    }
  });
});
