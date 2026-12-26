import { onBeforeUnmount, ref, type Ref } from "vue";
import { edges, type Edge, type WorkspaceState } from "./layout";

interface Destination {
  edge: Edge;
  before?: string;
}

export function useViewDrag(root: Ref<HTMLElement | undefined>, state: WorkspaceState) {
  const dragging = ref("");
  const target = ref<Destination>();
  let start: { id: string; pointer: number; x: number; y: number } | undefined;
  let suppressClick = false;

  function locate(event: PointerEvent): Destination | undefined {
    const shell = root.value;
    if (!shell) return;
    const x = event.clientX;
    const y = event.clientY;
    // 仅命中当前工作区，内嵌编辑器和外层工作台各自处理拖动。
    for (const rail of shell.querySelectorAll<HTMLElement>(":scope > .hw-rail")) {
      const rect = rail.getBoundingClientRect();
      if (!rect.width || x < rect.left || x > rect.right || y < rect.top || y > rect.bottom)
        continue;
      const edge = edges.find((item) => item === rail.dataset.edge);
      if (!edge) continue;
      const buttons = rail.querySelectorAll<HTMLElement>("[data-view]");
      const next = Array.from(buttons).find((button) => {
        const box = button.getBoundingClientRect();
        return edge === "bottom" ? x < box.left + box.width / 2 : y < box.top + box.height / 2;
      });
      return { edge, before: next?.dataset.view ?? "" };
    }
    const area = shell.getBoundingClientRect();
    if (x < area.left || x > area.right || y < area.top || y > area.bottom) return;
    const edge =
      y > area.bottom - area.height / 3
        ? "bottom"
        : x < area.left + area.width / 2
          ? "left"
          : "right";
    return { edge };
  }

  function cancel() {
    start = undefined;
    dragging.value = "";
    target.value = undefined;
    window.removeEventListener("keydown", escape);
  }
  function escape(event: KeyboardEvent) {
    if (event.key === "Escape") cancel();
  }
  onBeforeUnmount(cancel);

  function beginDrag(event: PointerEvent, id: string) {
    if (!event.isPrimary || event.button !== 0 || start) return;
    const handle = event.currentTarget as HTMLElement;
    suppressClick = false;
    handle.setPointerCapture(event.pointerId);
    start = { id, pointer: event.pointerId, x: event.clientX, y: event.clientY };
    window.addEventListener("keydown", escape);
  }
  function trackDrag(event: PointerEvent) {
    if (start?.pointer !== event.pointerId) return;
    if (!dragging.value && Math.hypot(event.clientX - start.x, event.clientY - start.y) < 5) return;
    dragging.value = start.id;
    suppressClick = true;
    target.value = locate(event);
  }
  function endDrag(event: PointerEvent) {
    if (start?.pointer !== event.pointerId) return;
    const destination = dragging.value && locate(event);
    if (destination) state.move(start.id, destination.edge, destination.before);
    cancel();
  }
  function lostDrag(event: PointerEvent) {
    if (start?.pointer === event.pointerId) cancel();
  }
  function toggleView(event: MouseEvent, id: string) {
    // 指针捕获会在释放后触发一次原按钮 click，不能再开关刚放下的面板。
    if (!suppressClick || event.detail === 0) state.toggle(id);
    suppressClick = false;
  }
  return { dragging, target, beginDrag, trackDrag, endDrag, lostDrag, toggleView };
}
