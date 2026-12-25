import { effectScope, nextTick, ref } from "vue";
import { describe, expect, it, vi } from "vitest";
import { useWindowSettings } from "./useWindowSettings";

describe("useWindowSettings", () => {
  it("syncs reactive enabled, active, and label states and handles trigger events", async () => {
    const listeners = new Set<() => void>();
    const setSettings = vi.fn(async () => undefined);
    const client = {
      window: {
        setSettings,
        onSettings(listener: () => void) {
          listeners.add(listener);
          return () => listeners.delete(listener);
        },
      },
    };
    const enabled = ref(true);
    const open = ref(false);
    const label = ref<string | undefined>("维护计划");
    const scope = effectScope();
    scope.run(() => {
      useWindowSettings(client, { enabled, open, label });
    });

    expect(setSettings).toHaveBeenLastCalledWith({
      enabled: true,
      active: false,
      label: "维护计划",
    });

    listeners.forEach((fn) => fn());
    await nextTick();
    expect(open.value).toBe(true);
    expect(setSettings).toHaveBeenLastCalledWith({
      enabled: true,
      active: true,
      label: "维护计划",
    });

    enabled.value = false;
    await nextTick();
    expect(setSettings).toHaveBeenLastCalledWith({
      enabled: false,
      active: false,
      label: "维护计划",
    });

    listeners.forEach((fn) => fn());
    await nextTick();
    expect(open.value).toBe(true);

    scope.stop();
    expect(listeners.size).toBe(0);
  });

  it("prefers onTrigger over toggling open when provided", () => {
    const listeners = new Set<() => void>();
    const onTrigger = vi.fn();
    const open = ref(false);
    const scope = effectScope();
    scope.run(() => {
      useWindowSettings(
        {
          window: {
            setSettings: async () => undefined,
            onSettings(listener) {
              listeners.add(listener);
              return () => listeners.delete(listener);
            },
          },
        },
        { enabled: true, open, onTrigger },
      );
    });
    listeners.forEach((fn) => fn());
    expect(onTrigger).toHaveBeenCalledTimes(1);
    expect(open.value).toBe(false);
    scope.stop();
  });
});
