import { computed, nextTick, onBeforeUnmount, shallowRef, type Ref } from "vue";
import type { DesktopWindowFrameState, UseMistyBerryDesktopReturn } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";
import type { BrowserSectionId, DesktopWindowAction } from "./types";

type WindowApi = UseMistyBerryDesktopReturn["client"]["window"];

export function useBrowserWindow(
  api: WindowApi,
  section: Ref<BrowserSectionId>,
  report: (error: unknown) => void,
) {
  const state = shallowRef<DesktopWindowFrameState>();
  const custom = computed(() => state.value?.header === false);
  const launcher = computed(() => !!state.value?.compact);
  let stop: (() => void) | undefined;
  let disposed = false;
  let moving: { id: number; x: number; y: number } | undefined;
  let dx = 0;
  let dy = 0;
  let tick = 0;

  function update(frame: DesktopWindowFrameState) {
    state.value = frame;
    if (!custom.value) endMove();
  }

  async function setFrame(compact: boolean) {
    const frame = await api.setFrame({
      header: false,
      ...(compact ? { compactSize: { width: 940, height: 604 } } : {}),
    });
    update(frame);
    await nextTick();
  }

  async function connect(compact: boolean) {
    stop?.();
    stop = api.onFrameChanged(update);
    try {
      await setFrame(compact);
    } catch (error) {
      // Handshake support can disappear on a desktop reconnect.
      if (!disposed) report(error);
    }
  }

  async function expand() {
    try {
      if (launcher.value) await setFrame(false);
      if (!disposed) section.value = "live";
      await nextTick();
    } catch (error) {
      if (!disposed) report(error);
    }
  }

  async function collapse() {
    if (!custom.value || launcher.value) return;
    try {
      await setFrame(true);
    } catch (error) {
      report(error);
    }
  }

  function move(dx: number, dy: number) {
    if (custom.value && !state.value?.maximized) void api.moveBy(dx, dy).catch(endMove);
  }

  let restoring: Promise<void> | undefined;
  function moveFromChrome(x: number, y: number) {
    if (!custom.value || launcher.value || section.value !== "live") return;
    if (state.value?.maximized && !restoring) {
      restoring = api
        .restore()
        .catch(report)
        .finally(() => {
          restoring = undefined;
        });
    }
    queueMove(x, y);
  }

  function startMove(event: PointerEvent) {
    if (!custom.value || event.button !== 0 || !event.isPrimary || state.value?.maximized) return;
    const grip = event.currentTarget as HTMLElement;
    grip.setPointerCapture(event.pointerId);
    moving = { id: event.pointerId, x: event.screenX, y: event.screenY };
  }

  function movePointer(event: PointerEvent) {
    if (!moving || moving.id !== event.pointerId) return;
    queueMove(event.screenX - moving.x, event.screenY - moving.y);
    moving.x = event.screenX;
    moving.y = event.screenY;
  }

  function queueMove(x: number, y: number) {
    dx += x;
    dy += y;
    if (!tick)
      tick = requestAnimationFrame(() => {
        tick = 0;
        if (restoring) {
          void restoring.then(() => {
            if (!disposed) queueMove(0, 0);
          });
          return;
        }
        move(Math.round(dx), Math.round(dy));
        dx = dy = 0;
      });
  }

  function endMove() {
    moving = undefined;
  }

  const grip = { pointerdown: startMove, pointermove: movePointer, lostpointercapture: endMove };
  function desktopWindow(action: DesktopWindowAction) {
    if (!custom.value || launcher.value) return;
    if (action === "minimize") void api.minimize().catch(report);
    else if (action === "maximize" && !state.value?.maximized) void api.maximize().catch(report);
    else if (action === "restore" && state.value?.maximized) void api.restore().catch(report);
  }

  async function toggleSize() {
    if (!state.value?.maximized) await api.maximize();
    else {
      await api.restore();
      if (section.value !== "live") await collapse();
    }
  }

  const controls = computed(() => ({
    minimizable: true,
    maximized: !!state.value?.maximized,
    minimizeLabel: t("minimizeWindow"),
    maximizeLabel: t("maximizeWindow"),
    restoreLabel: t("restoreWindow"),
    closeLabel: t("closeWindow"),
    onMinimize: () => void api.minimize().catch(report),
    onMaximize: () => void toggleSize().catch(report),
    onClose: () =>
      void api.close().catch((error: unknown) => {
        // Closing normally disposes the client before the reply.
        if (!disposed && (error as Error)?.message !== "Desktop session ended") report(error);
      }),
  }));
  onBeforeUnmount(() => {
    disposed = true;
    stop?.();
    if (tick) cancelAnimationFrame(tick);
  });
  return {
    custom,
    launcher,
    controls,
    desktopWindow,
    moveFromChrome,
    grip,
    move,
    connect,
    expand,
    collapse,
  };
}
