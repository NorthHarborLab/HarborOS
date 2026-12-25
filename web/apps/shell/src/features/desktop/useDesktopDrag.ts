import { onBeforeUnmount } from "vue";

export type ResizeEdge = "n" | "ne" | "e" | "se" | "s" | "sw" | "w" | "nw";

interface DragOptions {
  edge?: ResizeEdge;
  threshold: number;
  start: (point: PointerEvent) => void;
  update: (point: PointerEvent) => void;
  finish: (released: boolean) => void;
  click?: () => void;
}

/** One captured pointer owns the desktop shield. Flush the last sample even on a short flick. */
export function useDesktopDrag() {
  let cancel: (() => void) | undefined;
  onBeforeUnmount(() => cancel?.());
  return (down: PointerEvent, options: DragOptions) => {
    const element = down.currentTarget;
    const root = document.documentElement;
    if (
      !(element instanceof HTMLElement) ||
      down.button !== 0 ||
      cancel ||
      root.dataset.desktopDragging
    )
      return;
    element.setPointerCapture(down.pointerId);
    let frame = 0;
    let active = false;
    let latest = down;
    const listeners = new AbortController();
    const capture = { signal: listeners.signal, capture: true };
    function sample(point: PointerEvent) {
      latest = point;
      if (
        active ||
        Math.hypot(point.clientX - down.clientX, point.clientY - down.clientY) <= options.threshold
      )
        return;
      active = true;
      options.start(point);
    }
    function move(point: PointerEvent) {
      if (point.pointerId !== down.pointerId) return;
      sample(point);
      if (!active || frame) return;
      frame = requestAnimationFrame(() => {
        frame = 0;
        options.update(latest);
      });
    }
    function stop(event?: Event) {
      if (event instanceof PointerEvent && event.pointerId !== down.pointerId) return;
      listeners.abort();
      cancelAnimationFrame(frame);
      cancel = undefined;
      delete root.dataset.desktopDragging;
      if (element instanceof HTMLElement && element.hasPointerCapture(down.pointerId))
        element.releasePointerCapture(down.pointerId);
      if (!event) return; // Unmount only releases capture, never schedules another save.
      const released = event instanceof PointerEvent && event.type === "pointerup";
      if (released) sample(event);
      if (active) {
        if (released || frame) options.update(latest);
        options.finish(released);
      } else if (released) options.click?.();
    }
    root.dataset.desktopDragging = options.edge ? "resize-" + options.edge : "move";
    cancel = stop;
    window.addEventListener("pointermove", move, capture);
    window.addEventListener("pointerup", stop, capture);
    window.addEventListener("pointercancel", stop, capture);
    window.addEventListener("blur", stop, { signal: listeners.signal });
    element.addEventListener("lostpointercapture", stop, capture);
  };
}
