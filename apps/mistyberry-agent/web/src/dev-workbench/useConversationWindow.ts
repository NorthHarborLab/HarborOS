import {
  computed,
  ref,
  nextTick,
  watch,
  onScopeDispose,
  type ComponentPublicInstance,
  type Ref,
} from "vue";
import { useVirtualizer } from "@tanstack/vue-virtual";
import type { CoalescedSessionBlock } from "./definitions/types";

export function useConversationWindow(
  container: Ref<HTMLElement | undefined>,
  blocks: Readonly<Ref<readonly CoalescedSessionBlock[]>>,
  session: Readonly<Ref<string | undefined>>,
  target: Readonly<Ref<{ id: string; sequence: number } | undefined>>,
) {
  const sticky = ref(true);
  const options = computed(() => {
    const list = blocks.value;
    const id = session.value ?? "draft";
    return {
      count: list.length,
      getScrollElement: () => container.value ?? null,
      getItemKey: (i: number) => id + "/" + list[i]!.id,
      estimateSize: (i: number) => (list[i]?.kind === "status" ? 44 : 120),
      overscan: 6,
      initialRect: { width: 500, height: 560 },
    };
  });
  const virtual = useVirtualizer<HTMLElement, HTMLElement>(options);
  virtual.value.shouldAdjustScrollPositionOnItemSizeChange = (item, _, list) =>
    !sticky.value && item.start < (list.scrollOffset ?? 0);
  const height = computed(() => virtual.value.getTotalSize());
  const visible = computed(() =>
    virtual.value.getVirtualItems().flatMap((item) => {
      const block = blocks.value[item.index];
      return block ? [{ block, index: item.index, start: item.start, key: String(item.key) }] : [];
    }),
  );
  function measure(el: Element | ComponentPublicInstance | null) {
    if (el instanceof HTMLElement) virtual.value.measureElement(el);
    else if (!el) virtual.value.measureElement(null);
  }
  const index = computed(() => {
    const hit = target.value;
    if (!hit || hit.id !== session.value) return -1;
    return blocks.value.findIndex(
      (block) => block.startSequence <= hit.sequence && hit.sequence <= block.endSequence,
    );
  });
  const focused = computed(() => blocks.value[index.value]?.id);
  function onScroll() {
    const el = container.value;
    if (frame && sticky.value) return;
    if (el) sticky.value = el.scrollHeight - el.scrollTop - el.clientHeight < 64;
  }
  let frame = 0;
  // 切换布局可能只改变画布高度，虚拟列表和末条消息都不会变化。
  watch(
    container,
    (el, _, cleanup) => {
      if (!el) return;
      const resized = () => {
        if (sticky.value) follow();
      };
      resized();
      if (typeof ResizeObserver !== "function") return;
      const observer = new ResizeObserver(resized);
      observer.observe(el);
      cleanup(() => observer.disconnect());
    },
    { immediate: true, flush: "post" },
  );
  function follow() {
    if (frame) return;
    frame = requestAnimationFrame(() => {
      frame = 0;
      const el = container.value;
      if (el && sticky.value) el.scrollTop = el.scrollHeight;
    });
  }
  function onWheel(event: WheelEvent) {
    if (event.deltaY < 0) sticky.value = false;
  }
  function bottom() {
    sticky.value = true;
    follow();
  }
  watch(session, () => {
    sticky.value = true;
    virtual.value.measure();
    follow();
  });
  watch(
    [height, () => blocks.value.at(-1)?.endSequence],
    () => {
      if (sticky.value) follow();
    },
    { flush: "post" },
  );
  watch(
    [target, index],
    async ([hit, i]) => {
      if (i < 0) return;
      sticky.value = false;
      await nextTick();
      if (hit === target.value && i === index.value && container.value)
        virtual.value.scrollToIndex(i, { align: "start" });
    },
    { flush: "post", immediate: true },
  );
  onScopeDispose(() => {
    if (frame) cancelAnimationFrame(frame);
  });
  return { measure, visible, height, focused, sticky, onScroll, onWheel, bottom };
}
