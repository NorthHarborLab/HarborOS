import {
  clampBounds,
  restoredDragBounds,
  type Bounds,
  type DesktopWindow,
  type Size,
} from "@desktop/core";
import type { DesktopWindowDrag } from "@desktop/contracts";

// A cross-origin iframe can lose capture when the pointer crosses the Shell's resize handles.
// Never relay Shell pointer events to the iframe. Only the owning window can be moved.
export function embeddedWindowDrag(
  item: DesktopWindow,
  viewport: () => Size,
  allowed: () => boolean,
  commit: (bounds: Bounds) => void,
) {
  let active:
    | {
        down: DesktopWindowDrag;
        initial: Bounds;
        moved: boolean;
        outside?: { screenX: number; screenY: number; released: boolean };
      }
    | undefined;
  let listeners: AbortController | undefined;
  let timer: ReturnType<typeof setTimeout> | undefined;

  function stop() {
    clearTimeout(timer);
    listeners?.abort();
    listeners = undefined;
    active = undefined;
  }

  function expire(delay: number) {
    clearTimeout(timer);
    timer = setTimeout(stop, delay);
  }

  function move(point: { screenX: number; screenY: number }) {
    if (!active || !allowed()) return stop();
    const { initial, down } = active;
    active.moved = true;
    commit(
      clampBounds(
        {
          ...initial,
          x: initial.x + Math.round(point.screenX) - down.screenX,
          y: initial.y + Math.round(point.screenY) - down.screenY,
        },
        viewport(),
        item.app.minSize,
      ),
    );
    expire(5000);
  }

  function outside(event: PointerEvent) {
    if (
      !active ||
      !event.isTrusted ||
      !event.isPrimary ||
      event.pointerId !== active.down.pointerId
    )
      return;
    if (!allowed() || event.type === "pointercancel" || event.type === "pointerdown") return stop();
    const released = event.type === "pointerup" || !(event.buttons & 1);
    active.outside = { screenX: event.screenX, screenY: event.screenY, released };
    if (active.moved) {
      move(event);
      if (released) stop();
    } else if (released) {
      // A fast release may overtake the remote confirmation of a real window drag.
      listeners?.abort();
      expire(1500);
    }
  }

  function drag(point: DesktopWindowDrag) {
    if (!allowed() || point.phase === "cancel") return stop();
    if (point.phase === "prepare") {
      stop();
      const bounds = item.bounds;
      if (point.x > bounds.width || point.y > bounds.height) return;
      const initial =
        item.maximized || item.snapped
          ? restoredDragBounds(item, viewport(), bounds.x + point.x, bounds.y + point.y, point.y)
          : { ...bounds };
      active = { down: point, initial, moved: false };
      listeners = new AbortController();
      const options = { signal: listeners.signal, capture: true };
      window.addEventListener("pointermove", outside, options);
      window.addEventListener("pointerup", outside, options);
      window.addEventListener("pointerdown", outside, options);
      window.addEventListener("pointercancel", outside, options);
      window.addEventListener("blur", stop, options);
      expire(5000);
      return;
    }
    if (!active || point.pointerId !== active.down.pointerId) return;
    const pending = !active.moved ? active.outside : undefined;
    move(pending ?? point);
    if (point.phase === "finish" || pending?.released) stop();
  }

  return { drag, stop };
}
