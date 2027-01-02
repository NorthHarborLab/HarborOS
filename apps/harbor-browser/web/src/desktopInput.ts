import { copyTextToClipboard, type DesktopWindowDrag } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";
import type { DesktopGesture } from "./types";
import type { ViewportSessionController } from "./viewportController";
import type { KeyEventLike } from "./viewportProtocol";

interface DesktopInputOptions {
  controller: ViewportSessionController;
  native?: () => boolean;
  enabled: () => boolean;
  input: () => HTMLTextAreaElement | undefined;
  move: (dx: number, dy: number) => void;
  track?: (point: DesktopWindowDrag) => boolean;
  personal?: () => boolean;
  warn: (message: string) => void;
}

interface WindowDrag {
  id: number;
  x: number;
  y: number;
  currentX: number;
  currentY: number;
  confirmed: boolean;
  tracking?: DesktopWindowDrag;
  released?: number;
}

// Keep the trusted event and the acknowledgement in the same focused viewing connection.
export function createDesktopInput(options: DesktopInputOptions) {
  const { controller, enabled, input } = options;
  let sequence = 0;
  let copying: { id: number; expires: number } | undefined;
  let drag: WindowDrag | undefined;
  let address: { id: number; finish: (text?: string) => void } | undefined;

  function readAddress(): Promise<string | undefined> {
    address?.finish();
    if (!enabled() || !options.personal?.()) return Promise.resolve(undefined);
    return new Promise((resolve) => {
      const id = ++sequence;
      const timer = window.setTimeout(() => finish(), 1600);
      function finish(text?: string) {
        window.clearTimeout(timer);
        if (address?.id === id) address = undefined;
        resolve(text);
      }
      address = { id, finish };
      if (
        !controller.send({
          type: "desktop-address",
          text: "copy",
          gesture: id,
        })
      )
        finish();
    });
  }
  const modifiers = new Map<string, KeyEventLike>();
  const suppressed = new Set<string>();

  function cancelDrag() {
    if (drag?.tracking) options.track?.({ ...drag.tracking, phase: "cancel" });
    drag = undefined;
  }

  function reset() {
    address?.finish();
    copying = undefined;
    cancelDrag();
    modifiers.clear();
    suppressed.clear();
  }

  function blur() {
    copying = undefined;
    for (const key of modifiers.values()) controller.handleKeyUp(key);
    modifiers.clear();
    suppressed.clear();
  }

  function start(event: PointerEvent) {
    cancelDrag();
    if (!enabled() || event.button !== 0 || !event.isTrusted) return;
    const point: DesktopWindowDrag = {
      phase: "prepare",
      pointerId: event.pointerId,
      screenX: Math.round(event.screenX),
      screenY: Math.round(event.screenY),
      x: Math.round(event.clientX),
      y: Math.round(event.clientY),
    };
    drag = {
      tracking: options.track?.(point) ? point : undefined,
      id: ++sequence,
      x: event.screenX,
      y: event.screenY,
      currentX: event.screenX,
      currentY: event.screenY,
      confirmed: false,
    };
    return drag.id;
  }

  function moveWindow(active: WindowDrag) {
    if (active.tracking) {
      options.track?.({
        ...active.tracking,
        phase: active.released === undefined ? "move" : "finish",
        screenX: Math.round(active.currentX),
        screenY: Math.round(active.currentY),
      });
      return;
    }
    const dx = Math.round(active.currentX) - Math.round(active.x);
    const dy = Math.round(active.currentY) - Math.round(active.y);
    active.x = active.currentX;
    active.y = active.currentY;
    if (dx || dy) options.move(dx, dy);
  }

  function pointer(event: PointerEvent, end = false) {
    if (!drag || drag.released !== undefined) return false;
    const current = drag;
    if (event.type === "pointercancel" || event.type === "lostpointercapture") {
      cancelDrag();
      return current.confirmed;
    }
    current.currentX = event.screenX;
    current.currentY = event.screenY;
    if (end) {
      current.released = performance.now();
      if (!current.confirmed && current.currentX === current.x && current.currentY === current.y) {
        cancelDrag();
        return false;
      }
    }
    if (current.confirmed) {
      moveWindow(current);
      if (end) drag = undefined;
    }
    return current.confirmed;
  }

  async function acknowledge(message: DesktopGesture) {
    if (!enabled()) return;
    if (message.type === "desktop-drag") {
      if (!drag || drag.id !== message.gesture || drag.confirmed) return;
      if (drag.released !== undefined && performance.now() - drag.released > 1500) return;
      drag.confirmed = true;
      moveWindow(drag);
      if (drag.released !== undefined) drag = undefined;
      return;
    }
    if (address?.id === message.gesture) {
      const value = message.text;
      address.finish(
        value && /^https?:\/\//i.test(value) && !/[\r\n]/.test(value) ? value : undefined,
      );
      return;
    }
    if (!copying || message.gesture !== copying.id || performance.now() > copying.expires) return;
    copying = undefined;
    const field = input();
    if (!field || document.activeElement !== field || !document.hasFocus()) return;
    if (!message.text) {
      options.warn(t("clipboardPlainText"));
      return;
    }
    const ok = await copyTextToClipboard(message.text);
    // HTTP fallback uses a temporary textarea. Never steal focus from a new input or another session.
    if (
      field === input() &&
      enabled() &&
      document.activeElement === document.body &&
      document.hasFocus()
    )
      field.focus({ preventScroll: true });
    if (!ok) options.warn(t("clipboardUnavailableTip"));
  }

  function paste(text: string) {
    if ((!enabled() && !options.native?.()) || !text) return false;
    copying = undefined;
    if (text.includes("\0") || new TextEncoder().encode(text).length > 8192) {
      options.warn(t("clipboardPlainText"));
      return false;
    }
    if (controller.send({ type: enabled() ? "desktop-paste" : "ime", text })) return true;
    options.warn(t("viewportDisconnected"));
    return false;
  }

  function onPaste(event: ClipboardEvent) {
    if (!enabled() && !options.native?.()) return;
    event.preventDefault();
    if (!event.isTrusted || controller.isComposing()) return;
    const text = event.clipboardData?.getData("text/plain");
    if (text) paste(text);
    else options.warn(t("clipboardPlainText"));
  }

  function key(event: KeyboardEvent): KeyEventLike {
    const modifier = event.key === "Meta";
    return {
      key: modifier ? "Control" : event.key,
      code: modifier ? "ControlLeft" : event.code,
      keyCode: modifier ? 17 : event.keyCode,
      ctrlKey: event.ctrlKey || event.metaKey,
      shiftKey: event.shiftKey,
      altKey: event.altKey,
      isComposing: event.isComposing,
    };
  }

  function keyDown(event: KeyboardEvent) {
    if ((!enabled() && !options.native?.()) || controller.isComposing() || event.isComposing)
      return controller.handleKeyDown(event);
    const pressed = key(event);
    const command = pressed.ctrlKey && !event.altKey;
    const letter = event.key.toLowerCase();
    if ((command && letter === "v") || (event.shiftKey && event.key === "Insert")) {
      // Let the local trusted paste event supply the bytes. Never also paste the previous X11 selection.
      suppressed.add(event.code);
      return;
    }
    if (!enabled()) return controller.handleKeyDown(event);
    if (["Control", "Shift", "Alt", "Meta"].includes(event.key)) modifiers.set(event.code, pressed);
    if (command && !event.shiftKey && ["c", "x", "d"].includes(letter)) {
      event.preventDefault();
      if (!event.isTrusted || event.repeat) return;
      pressed.key = letter;
      if (letter === "d") {
        controller.handleKeyDown(pressed);
      } else {
        copying = { id: ++sequence, expires: performance.now() + 1500 };
        controller.handleKeyDown(pressed, copying.id);
      }
      return;
    }
    if (command && !event.shiftKey && ["a", "z", "y", "f"].includes(letter)) event.preventDefault();
    controller.handleKeyDown(event.metaKey || event.key === "Meta" ? pressed : event);
  }

  function keyUp(event: KeyboardEvent) {
    modifiers.delete(event.code);
    if (!suppressed.delete(event.code)) controller.handleKeyUp(enabled() ? key(event) : event);
  }

  return {
    readAddress,
    reset,
    blur,
    cancelDrag,
    start,
    pointer,
    acknowledge,
    onPaste,
    keyDown,
    keyUp,
  };
}
