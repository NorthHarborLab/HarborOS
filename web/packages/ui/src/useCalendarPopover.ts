import { nextTick, onBeforeUnmount, ref, shallowRef } from "vue";
import { calendarPosition } from "./calendarPicker";
import { useMotion } from "./useMotion";

export function useCalendarPopover() {
  const root = ref<HTMLElement>();
  const panel = ref<HTMLElement>();
  const portal = shallowRef<HTMLElement>();
  const motion = useMotion();
  let listeners: AbortController | undefined;

  function close(restoreFocus = false) {
    listeners?.abort();
    if (panel.value) {
      motion.stop(panel.value);
      panel.value.hidePopover?.();
    }
    portal.value = undefined;
    if (restoreFocus)
      root.value?.querySelector<HTMLElement>("[aria-haspopup]")?.focus({ preventScroll: true });
  }

  async function show() {
    if (!root.value) return;
    const dialog = root.value.closest("dialog[open]");
    portal.value = dialog instanceof HTMLDialogElement ? dialog : document.body;
    await nextTick();
    const popup = panel.value;
    if (!popup || !portal.value) return;
    if (popup.showPopover) popup.showPopover();
    else popup.removeAttribute("popover");
    const position = () => {
      if (!root.value) return;
      const bounds = root.value.getBoundingClientRect();
      Object.assign(
        popup.style,
        calendarPosition(
          bounds,
          { width: popup.offsetWidth, height: popup.offsetHeight },
          innerWidth,
          innerHeight,
        ),
      );
    };
    position();
    listeners = new AbortController();
    const options = { capture: true, signal: listeners.signal };
    const outside = (event: Event) => {
      if (
        event.target instanceof Node &&
        !root.value?.contains(event.target) &&
        !popup.contains(event.target)
      )
        close();
    };
    window.addEventListener("pointerdown", outside, options);
    window.addEventListener("focusin", outside, options);
    window.addEventListener("resize", position, options);
    window.addEventListener("scroll", position, options);
    window.addEventListener(
      "keydown",
      (event) => {
        if (event.key !== "Escape") return;
        event.stopPropagation();
        event.preventDefault();
        close(true);
      },
      options,
    );
    dialog?.addEventListener("close", () => close(), options);
    motion.enter(popup, position, "panel");
    popup
      .querySelector<HTMLElement>('[aria-pressed="true"]:enabled, .today:enabled')
      ?.focus({ preventScroll: true });
    if (!popup.contains(document.activeElement))
      popup.querySelector<HTMLElement>("button:enabled")?.focus({ preventScroll: true });
  }
  onBeforeUnmount(() => close());
  return { root, panel, portal, close, show };
}
