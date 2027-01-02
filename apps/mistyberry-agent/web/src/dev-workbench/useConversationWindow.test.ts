import { afterEach, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref, shallowRef } from "vue";
import { useConversationWindow } from "./useConversationWindow";

// 消息与虚拟轨道高度保持不变，只改变可见窗口。
vi.mock("@tanstack/vue-virtual", () => ({
  useVirtualizer: () => ({ value: { getTotalSize: () => 5000 } }),
}));

const stops: Array<() => void> = [];
afterEach(() => {
  stops.splice(0).forEach((stop) => stop());
  vi.unstubAllGlobals();
});

function canvas() {
  let top = 0;
  return {
    clientHeight: 560,
    scrollHeight: 5084,
    get scrollTop() {
      return top;
    },
    set scrollTop(value: number) {
      top = Math.min(value, this.scrollHeight - this.clientHeight);
    },
  };
}

async function mount(supported = true) {
  let pending: (() => void) | undefined;
  const schedule = vi.fn((cb: () => void) => {
    pending = cb;
    return 1;
  });
  const flush = () => {
    const run = pending;
    pending = undefined;
    run?.();
  };
  vi.stubGlobal("requestAnimationFrame", schedule);
  vi.stubGlobal("cancelAnimationFrame", () => {
    pending = undefined;
  });
  const observe = vi.fn();
  const disconnect = vi.fn();
  let resize = () => {};
  class Observer {
    constructor(cb: () => void) {
      resize = cb;
    }
    observe = observe;
    disconnect = disconnect;
  }
  vi.stubGlobal("ResizeObserver", supported ? Observer : undefined);
  const el = canvas();
  const container = shallowRef<HTMLElement>();
  const scope = effectScope();
  stops.push(() => scope.stop());
  const view = scope.run(() => useConversationWindow(container, ref([]), ref("1"), ref()))!;
  container.value = el as HTMLElement;
  await nextTick();
  flush();
  schedule.mockClear();
  return {
    view,
    container,
    el,
    flush,
    observe,
    disconnect,
    resize: () => resize(),
    schedule,
    scope,
  };
}

it.each([22, 32])("布局缩短 %i 像素时跟随到状态条底部并合并同帧刷新", async (delta) => {
  const { el, observe, resize, flush, schedule } = await mount();
  expect(observe).toHaveBeenCalledWith(el);
  el.clientHeight -= delta;
  expect(el.scrollHeight - el.scrollTop - el.clientHeight).toBe(delta);
  resize();
  resize();
  expect(schedule).toHaveBeenCalledOnce();
  flush();
  expect(el.scrollHeight - el.scrollTop).toBe(el.clientHeight);
});

it("上翻后保留阅读位置，即使已经排入下一帧", async () => {
  const { el, view, resize, flush, schedule } = await mount();
  resize();
  view.onWheel({ deltaY: -10 } as WheelEvent);
  el.scrollTop = 1100;
  el.clientHeight -= 32;
  flush();
  resize();
  flush();
  expect(schedule).toHaveBeenCalledOnce();
  expect(el.scrollTop).toBe(1100);
  view.bottom();
  flush();
  expect(el.scrollHeight - el.scrollTop).toBe(el.clientHeight);
});

it("画布替换与卸载时断开观察并取消待处理帧", async () => {
  const { container, observe, disconnect, scope, flush } = await mount();
  const next = canvas();
  container.value = next as HTMLElement;
  await nextTick();
  expect(disconnect).toHaveBeenCalledOnce();
  expect(observe).toHaveBeenLastCalledWith(next);
  scope.stop();
  expect(disconnect).toHaveBeenCalledTimes(2);
  flush();
  expect(next.scrollTop).toBe(0);
});

it("没有 ResizeObserver 时初次定位和回到底部仍可用", async () => {
  const { el, flush, view } = await mount(false);
  expect(el.scrollHeight - el.scrollTop).toBe(el.clientHeight);
  el.scrollTop = 900;
  view.onScroll();
  expect(view.sticky.value).toBe(false);
  view.bottom();
  flush();
  expect(el.scrollHeight - el.scrollTop).toBe(el.clientHeight);
});
