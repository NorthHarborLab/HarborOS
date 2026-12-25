import { computed, onScopeDispose, toValue, watch, type MaybeRefOrGetter, type Ref } from "vue";
import type { DesktopWindowSettingsState } from "@desktop/contracts";

export interface WindowSettingsClient {
  window: {
    setSettings(input: boolean | DesktopWindowSettingsState): Promise<void>;
    onSettings(listener: () => void): () => void;
  };
}

export interface UseWindowSettingsOptions {
  enabled?: MaybeRefOrGetter<boolean>;
  active?: MaybeRefOrGetter<boolean>;
  label?: MaybeRefOrGetter<string | undefined>;
  open?: Ref<boolean>;
  onTrigger?: () => void;
}

export function useWindowSettings(
  client: WindowSettingsClient,
  options: UseWindowSettingsOptions = {},
) {
  const isEnabled = computed(() => Boolean(toValue(options.enabled ?? true)));
  const isActive = computed(
    () =>
      isEnabled.value &&
      Boolean(options.active !== undefined ? toValue(options.active) : options.open?.value),
  );
  const resolvedLabel = computed(() => {
    const text = toValue(options.label)?.trim();
    return text ? text : undefined;
  });
  const stopWatch = watch(
    [isEnabled, isActive, resolvedLabel],
    ([enabled, active, label]) => {
      void client.window
        .setSettings({
          enabled,
          active,
          ...(label ? { label } : {}),
        })
        .catch(() => undefined);
    },
    { immediate: true },
  );
  const stop = client.window.onSettings(() => {
    if (!isEnabled.value) return;
    if (options.onTrigger) {
      options.onTrigger();
      return;
    }
    if (options.open) options.open.value = !options.open.value;
  });
  onScopeDispose(() => {
    stopWatch();
    stop();
  });
  return { enabled: isEnabled, active: isActive, label: resolvedLabel };
}
