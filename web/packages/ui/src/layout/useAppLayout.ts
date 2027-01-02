import {
  computed,
  getCurrentScope,
  onScopeDispose,
  readonly,
  ref,
  toValue,
  watch,
  type ComputedRef,
  type MaybeRefOrGetter,
  type Ref,
} from "vue";
import type { AppNavGroup, AppNavItem, LayoutStorageAdapter } from "./types";

const COLLAPSE_STORAGE_PREFIX = "mistyberry:layout:collapsed:";

function defaultStorageAdapter(): LayoutStorageAdapter | undefined {
  if (typeof globalThis === "undefined") return undefined;
  try {
    const candidate = (globalThis as { localStorage?: LayoutStorageAdapter }).localStorage;
    if (candidate && typeof candidate.getItem === "function" && typeof candidate.setItem === "function") {
      return candidate;
    }
  } catch {
    // Ignore restricted sandbox iframe localStorage access errors.
  }
  return undefined;
}

function readPersistedBoolean(
  persistenceKey: string | undefined,
  storage: LayoutStorageAdapter | undefined,
): boolean | undefined {
  if (!persistenceKey?.trim() || !storage) return undefined;
  try {
    const raw = storage.getItem(`${COLLAPSE_STORAGE_PREFIX}${persistenceKey.trim()}`);
    if (raw === "1" || raw === "true") return true;
    if (raw === "0" || raw === "false") return false;
  } catch {
    // Ignore read errors.
  }
  return undefined;
}

function writePersistedBoolean(
  persistenceKey: string | undefined,
  value: boolean,
  storage: LayoutStorageAdapter | undefined,
): void {
  if (!persistenceKey?.trim() || !storage) return;
  try {
    storage.setItem(`${COLLAPSE_STORAGE_PREFIX}${persistenceKey.trim()}`, value ? "1" : "0");
  } catch {
    // Ignore quota or sandbox write errors.
  }
}

export interface UseAppLayoutOptions {
  items?: MaybeRefOrGetter<readonly AppNavItem[]>;
  activeId?: MaybeRefOrGetter<string | undefined>;
  defaultActiveId?: string;
  onSelect?: (id: string, item: AppNavItem) => void;
  collapsed?: MaybeRefOrGetter<boolean | undefined>;
  defaultCollapsed?: boolean;
  collapsible?: MaybeRefOrGetter<boolean | undefined>;
  persistenceKey?: MaybeRefOrGetter<string | undefined>;
  autoCollapseWidth?: MaybeRefOrGetter<number | undefined>;
  initialContainerWidth?: number;
  storage?: LayoutStorageAdapter;
  onCollapsedChange?: (collapsed: boolean) => void;
}

export interface AppLayoutController {
  readonly visibleItems: ComputedRef<AppNavItem[]>;
  readonly enabledItems: ComputedRef<AppNavItem[]>;
  readonly groups: ComputedRef<AppNavGroup[]>;
  readonly activeId: ComputedRef<string>;
  readonly activeItem: ComputedRef<AppNavItem | undefined>;
  readonly userCollapsed: Readonly<Ref<boolean>>;
  readonly autoCollapsed: ComputedRef<boolean>;
  readonly isCollapsed: ComputedRef<boolean>;
  readonly containerWidth: Readonly<Ref<number>>;
  select(id: string): boolean;
  setCollapsed(next: boolean): void;
  toggleCollapsed(): void;
  updateContainerWidth(width: number): void;
  observeContainer(element: HTMLElement | null | undefined): () => void;
  navigateByKey(
    key: string,
    orientation?: "vertical" | "horizontal",
    currentFocusedId?: string,
  ): AppNavItem | undefined;
}

/**
 * 标准应用布局无头控制器，封装导航项过滤分组、可折叠仅图标侧栏状态记忆、
 * 窄窗自动收缩（默认 < 640px）与键盘无障碍方向键（ArrowUp/Down/Left/Right/Home/End）导航。
 */
export function useAppLayout(options: UseAppLayoutOptions = {}): AppLayoutController {
  const storage = options.storage ?? defaultStorageAdapter();
  const initialKey = toValue(options.persistenceKey);
  const persistedInitial = readPersistedBoolean(initialKey, storage);

  const internalActiveId = ref<string>(options.defaultActiveId ?? "");
  const userCollapsed = ref<boolean>(
    toValue(options.collapsed) ?? persistedInitial ?? Boolean(options.defaultCollapsed),
  );
  const containerWidth = ref<number>(
    options.initialContainerWidth ??
      (typeof window !== "undefined" && Number.isFinite(window.innerWidth) && window.innerWidth > 0
        ? window.innerWidth
        : 1024),
  );

  const visibleItems = computed<AppNavItem[]>(() =>
    (toValue(options.items) ?? []).filter((item) => !item.hidden),
  );

  const enabledItems = computed<AppNavItem[]>(() =>
    visibleItems.value.filter((item) => !item.disabled),
  );

  const groups = computed<AppNavGroup[]>(() => {
    const result: AppNavGroup[] = [];
    for (const item of visibleItems.value) {
      const label = item.group?.trim() || undefined;
      const last = result[result.length - 1];
      if (last && last.label === label) {
        last.items.push(item);
      } else {
        result.push({
          key: `${result.length}:${label ?? "__default__"}`,
          label,
          items: [item],
        });
      }
    }
    return result;
  });

  const activeId = computed<string>(() => {
    const controlled = toValue(options.activeId);
    if (controlled !== undefined && visibleItems.value.some((item) => item.id === controlled)) {
      return controlled;
    }
    if (
      internalActiveId.value &&
      visibleItems.value.some((item) => item.id === internalActiveId.value)
    ) {
      return internalActiveId.value;
    }
    return enabledItems.value[0]?.id ?? visibleItems.value[0]?.id ?? controlled ?? "";
  });

  const activeItem = computed<AppNavItem | undefined>(() =>
    visibleItems.value.find((item) => item.id === activeId.value),
  );

  const isCollapsible = computed(() => toValue(options.collapsible) ?? true);

  const autoCollapseThreshold = computed(() => {
    const raw = toValue(options.autoCollapseWidth);
    return raw === undefined ? 640 : Math.max(0, raw);
  });

  const autoCollapsed = computed<boolean>(
    () =>
      isCollapsible.value &&
      autoCollapseThreshold.value > 0 &&
      containerWidth.value > 0 &&
      containerWidth.value < autoCollapseThreshold.value,
  );

  watch(
    () => toValue(options.collapsed),
    (controlled) => {
      if (controlled !== undefined) {
        userCollapsed.value = controlled;
      }
    },
  );

  watch(
    () => toValue(options.persistenceKey),
    (nextKey) => {
      if (toValue(options.collapsed) !== undefined) return;
      const saved = readPersistedBoolean(nextKey, storage);
      if (saved !== undefined) {
        userCollapsed.value = saved;
      }
    },
  );

  function select(id: string): boolean {
    const target = visibleItems.value.find((item) => item.id === id);
    if (!target || target.disabled) return false;
    internalActiveId.value = target.id;
    options.onSelect?.(target.id, target);
    return true;
  }

  function setCollapsed(next: boolean): void {
    if (!isCollapsible.value) return;
    userCollapsed.value = next;
    // If currently narrow-window auto-collapsed and user explicitly clicks expand/collapse,
    // allow overriding auto-collapse by adjusting container threshold floor only via user toggle,
    // or persist user preference and notify parent v-model:collapsed.
    writePersistedBoolean(toValue(options.persistenceKey), next, storage);
    options.onCollapsedChange?.(next);
  }

  const manualExpandOverride = ref(false);

  const effectiveIsCollapsed = computed<boolean>(() => {
    if (!isCollapsible.value) return false;
    const controlled = toValue(options.collapsed);
    if (controlled !== undefined) {
      if (!controlled && manualExpandOverride.value) return false;
      return controlled || (autoCollapsed.value && !manualExpandOverride.value);
    }
    if (autoCollapsed.value && !manualExpandOverride.value) return true;
    return userCollapsed.value;
  });

  function updateContainerWidth(width: number): void {
    if (!Number.isFinite(width) || width <= 0) return;
    const wasNarrow =
      autoCollapseThreshold.value > 0 && containerWidth.value < autoCollapseThreshold.value;
    const isNowNarrow = autoCollapseThreshold.value > 0 && width < autoCollapseThreshold.value;
    if (wasNarrow !== isNowNarrow) {
      manualExpandOverride.value = false;
    }
    containerWidth.value = width;
  }

  function toggleCollapsed(): void {
    if (!isCollapsible.value) return;
    const currentlyCollapsed = effectiveIsCollapsed.value;
    const next = !currentlyCollapsed;
    if (autoCollapsed.value) {
      manualExpandOverride.value = !next;
    }
    setCollapsed(next);
  }

  function setExplicitCollapsed(next: boolean): void {
    if (!isCollapsible.value) return;
    if (autoCollapsed.value) {
      manualExpandOverride.value = !next;
    }
    setCollapsed(next);
  }

  let activeObserverCleanup: (() => void) | undefined;

  function observeContainer(element: HTMLElement | null | undefined): () => void {
    activeObserverCleanup?.();
    activeObserverCleanup = undefined;
    if (!element) return () => {};
    if (element.clientWidth > 0) {
      updateContainerWidth(element.clientWidth);
    }
    if (typeof ResizeObserver === "function") {
      const observer = new ResizeObserver((entries) => {
        for (const entry of entries) {
          const width = entry.contentRect?.width ?? element.clientWidth;
          if (width > 0) updateContainerWidth(width);
        }
      });
      observer.observe(element);
      const cleanup = () => observer.disconnect();
      activeObserverCleanup = cleanup;
      return cleanup;
    }
    if (typeof window !== "undefined" && typeof window.addEventListener === "function") {
      const onResize = () => updateContainerWidth(element.clientWidth || window.innerWidth);
      window.addEventListener("resize", onResize);
      const cleanup = () => window.removeEventListener("resize", onResize);
      activeObserverCleanup = cleanup;
      return cleanup;
    }
    return () => {};
  }

  function navigateByKey(
    key: string,
    orientation: "vertical" | "horizontal" = "vertical",
    currentFocusedId?: string,
  ): AppNavItem | undefined {
    const candidates = enabledItems.value;
    if (candidates.length === 0) return undefined;
    const forwardKey = orientation === "vertical" ? "ArrowDown" : "ArrowRight";
    const backwardKey = orientation === "vertical" ? "ArrowUp" : "ArrowLeft";

    const anchorId = currentFocusedId ?? activeId.value;
    const currentIndex = candidates.findIndex((item) => item.id === anchorId);
    let targetIndex = -1;

    if (key === forwardKey) {
      targetIndex = currentIndex < 0 ? 0 : (currentIndex + 1) % candidates.length;
    } else if (key === backwardKey) {
      targetIndex =
        currentIndex < 0
          ? candidates.length - 1
          : (currentIndex - 1 + candidates.length) % candidates.length;
    } else if (key === "Home") {
      targetIndex = 0;
    } else if (key === "End") {
      targetIndex = candidates.length - 1;
    } else {
      return undefined;
    }

    const nextItem = candidates[targetIndex];
    if (!nextItem) return undefined;
    select(nextItem.id);
    return nextItem;
  }

  if (getCurrentScope()) {
    onScopeDispose(() => {
      activeObserverCleanup?.();
      activeObserverCleanup = undefined;
    });
  }

  return {
    visibleItems,
    enabledItems,
    groups,
    activeId,
    activeItem,
    userCollapsed: readonly(userCollapsed),
    autoCollapsed,
    isCollapsed: effectiveIsCollapsed,
    containerWidth: readonly(containerWidth),
    select,
    setCollapsed: setExplicitCollapsed,
    toggleCollapsed,
    updateContainerWidth,
    observeContainer,
    navigateByKey,
  };
}
