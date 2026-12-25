import { onBeforeUnmount, ref, type Ref } from "vue";

type Modifiers = Pick<MouseEvent, "ctrlKey" | "metaKey" | "shiftKey">;

export function combineSelection(previous: string[], hits: string[], event: Modifiers): string[] {
  const toggle = event.ctrlKey || event.metaKey;
  if (!toggle && !event.shiftKey) return hits;
  const next = new Set(previous);
  for (const path of hits) {
    if (toggle && !event.shiftKey && next.has(path)) next.delete(path);
    else next.add(path);
  }
  return [...next];
}

export function useFileSelection(paths: Readonly<Ref<string[]>>) {
  const selectedPaths = ref<string[]>([]);
  const marquee = ref<Record<string, string>>();
  let anchor: string | undefined;
  let cancelDrag: (() => void) | undefined;
  let suppressClick = false;

  function select(next: string[], origin = next.at(-1)) {
    selectedPaths.value = next;
    anchor = origin;
  }

  function selectItem(path: string, event: Modifiers) {
    const start = anchor ? paths.value.indexOf(anchor) : -1;
    const end = paths.value.indexOf(path);
    if (end < 0) return;
    if (event.shiftKey && start >= 0) {
      const range = paths.value.slice(Math.min(start, end), Math.max(start, end) + 1);
      select(
        event.ctrlKey || event.metaKey
          ? combineSelection(selectedPaths.value, range, event)
          : range,
        anchor,
      );
    } else {
      select(combineSelection(selectedPaths.value, [path], event), path);
    }
  }

  function retainSelection() {
    const available = new Set(paths.value);
    select(
      selectedPaths.value.filter((path) => available.has(path)),
      anchor && available.has(anchor) ? anchor : undefined,
    );
  }

  function startDrag(event: PointerEvent) {
    if (event.button !== 0 || event.pointerType === "touch" || !event.isPrimary) return;
    suppressClick = false;
    const target = event.target;
    if (!(target instanceof HTMLElement || target instanceof SVGElement)) return;
    if (
      target.closest(
        ".lf-ghost, .vxe-cell--checkbox, .col--checkbox, .table-row-actions, button:not(.lf-card), input, a",
      )
    )
      return;
    const viewport = target.closest<HTMLElement>(".lf-cards-wrap, .vxe-table--body-wrapper");
    if (!viewport || event.clientX >= viewport.getBoundingClientRect().left + viewport.clientWidth)
      return;
    cancelDrag?.();
    const before = selectedPaths.value;
    const oldAnchor = anchor;
    const origin = viewport.getBoundingClientRect();
    const x = event.clientX;
    const y = event.clientY + viewport.scrollTop;
    let mouse = event;
    let frame = 0;
    let dragging = false;
    let boxes: { path: string; left: number; right: number; top: number; bottom: number }[] = [];

    function draw() {
      if (!viewport || !dragging) return;
      const delta =
        mouse.clientY < origin.top + 16 ? -10 : mouse.clientY > origin.bottom - 16 ? 10 : 0;
      const scroll = viewport.scrollTop;
      if (delta) viewport.scrollTop += delta;
      const endX = Math.max(origin.left, Math.min(origin.right, mouse.clientX));
      const endY =
        Math.max(origin.top, Math.min(origin.bottom, mouse.clientY)) + viewport.scrollTop;
      const left = Math.min(x, endX);
      const right = Math.max(x, endX);
      const top = Math.min(y, endY);
      const bottom = Math.max(y, endY);
      const visibleTop = Math.max(origin.top, top - viewport.scrollTop);
      marquee.value = {
        left: left + "px",
        top: visibleTop + "px",
        width: Math.max(1, right - left) + "px",
        height:
          Math.max(1, Math.min(origin.bottom, bottom - viewport.scrollTop) - visibleTop) + "px",
      };
      const hits = boxes
        .filter((b) => b.left <= right && b.right >= left && b.top <= bottom && b.bottom >= top)
        .map((b) => b.path);
      const next = combineSelection(before, hits, event);
      if (
        next.length !== selectedPaths.value.length ||
        next.some((path, i) => path !== selectedPaths.value[i])
      ) {
        select(next, endY >= y ? hits[0] : hits.at(-1));
      }
      if (scroll !== viewport.scrollTop) frame = requestAnimationFrame(draw);
    }

    function move(e: PointerEvent) {
      if (!viewport || e.pointerId !== event.pointerId) return;
      if (!dragging) {
        if (Math.hypot(e.clientX - x, e.clientY - event.clientY) < 4) return;
        dragging = true;
        viewport.setPointerCapture(event.pointerId);
        boxes = Array.from(viewport.querySelectorAll<HTMLElement>("[data-file-path]"), (item) => {
          const rect = (item.closest(".lf-file-row") ?? item).getBoundingClientRect();
          return {
            path: item.dataset.filePath!,
            left: rect.left,
            right: rect.right,
            top: rect.top + viewport.scrollTop,
            bottom: rect.bottom + viewport.scrollTop,
          };
        });
      }
      mouse = e;
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(draw);
    }

    function finish(e?: PointerEvent) {
      if (e && event.pointerId !== e.pointerId) return;
      if (dragging) {
        cancelAnimationFrame(frame);
        if (e?.type === "pointerup") {
          mouse = e;
          draw();
          cancelAnimationFrame(frame);
        } else select(before, oldAnchor);
        suppressClick = true;
        if (viewport?.hasPointerCapture(event.pointerId))
          viewport.releasePointerCapture(event.pointerId);
      } else if (
        e?.type === "pointerup" &&
        !(event.target as Element).closest(".lf-file-row, .lf-card") &&
        !event.shiftKey &&
        !event.ctrlKey &&
        !event.metaKey
      ) {
        select([]);
      }
      dragging = false;
      marquee.value = undefined;
      cancelDrag = undefined;
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", finish);
      window.removeEventListener("pointercancel", finish);
      window.removeEventListener("blur", cancel);
    }
    function cancel() {
      finish();
    }
    cancelDrag = cancel;
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", finish);
    window.addEventListener("pointercancel", finish);
    window.addEventListener("blur", cancel);
  }

  function guardClick(event: MouseEvent) {
    if (suppressClick && event.detail > 0) {
      suppressClick = false;
      event.stopPropagation();
      event.preventDefault();
    }
  }

  onBeforeUnmount(() => cancelDrag?.());
  return {
    selectedPaths,
    marquee,
    select,
    selectItem,
    retainSelection,
    startDrag,
    guardClick,
    cancelDrag: () => cancelDrag?.(),
  };
}
