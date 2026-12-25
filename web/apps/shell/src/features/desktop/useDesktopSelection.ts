import { computed, onBeforeUnmount, ref, watch } from "vue";
import type { DesktopEntry } from "./layout";
export function useDesktopSelection(entries: () => DesktopEntry[]) {
  const selected = ref<string[]>([]);
  const area = ref<{ x: number; y: number; width: number; height: number }>();
  let cleanup: (() => void) | undefined;
  const style = computed(() =>
    area.value
      ? {
          left: `${area.value.x}px`,
          top: `${area.value.y}px`,
          width: `${area.value.width}px`,
          height: `${area.value.height}px`,
        }
      : {},
  );
  watch(
    () => entries().map((entry) => entry.id),
    (ids) => {
      selected.value = selected.value.filter((id) => ids.includes(id));
    },
  );
  function select(id: string, event?: MouseEvent) {
    if (event?.ctrlKey || event?.metaKey || event?.shiftKey)
      selected.value = selected.value.includes(id)
        ? selected.value.filter((value) => value !== id)
        : [...selected.value, id];
    else selected.value = [id];
  }
  function prepare(id: string) {
    if (!selected.value.includes(id)) selected.value = [id];
  }
  function start(event: PointerEvent) {
    if (
      event.button !== 0 ||
      !(event.target instanceof Element) ||
      !event.target.matches(".desktop-grid, .desktop-grid-cell, .desktop-grid-scroll")
    )
      return;
    cleanup?.();
    event.preventDefault();
    const initial = event.ctrlKey || event.metaKey ? [...selected.value] : [];
    selected.value = initial;
    const x = event.clientX,
      y = event.clientY;
    const root = event.currentTarget as HTMLElement;
    root.focus({ preventScroll: true });
    const move = (value: PointerEvent) => {
      if (value.pointerId !== event.pointerId) return;
      const rect = {
        x: Math.min(x, value.clientX),
        y: Math.min(y, value.clientY),
        width: Math.abs(value.clientX - x),
        height: Math.abs(value.clientY - y),
      };
      if (rect.width + rect.height < 5) return;
      area.value = rect;
      const ids = Array.from(root.querySelectorAll<HTMLElement>(".shortcut-group"))
        .filter((element) => {
          const bounds = element.getBoundingClientRect();
          return (
            bounds.right >= rect.x &&
            bounds.left <= rect.x + rect.width &&
            bounds.bottom >= rect.y &&
            bounds.top <= rect.y + rect.height
          );
        })
        .flatMap((element) => element.dataset.entryId ?? []);
      selected.value = [...new Set([...initial, ...ids])];
    };
    const stop = () => {
      area.value = undefined;
      cleanup?.();
    };
    cleanup = () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerup", stop);
      window.removeEventListener("pointercancel", stop);
      window.removeEventListener("blur", stop);
      cleanup = undefined;
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", stop, { once: true });
    window.addEventListener("pointercancel", stop, { once: true });
    window.addEventListener("blur", stop, { once: true });
  }
  function all() {
    selected.value = entries().map((entry) => entry.id);
  }
  onBeforeUnmount(() => cleanup?.());
  return { selected, area, style, select, prepare, start, all };
}
