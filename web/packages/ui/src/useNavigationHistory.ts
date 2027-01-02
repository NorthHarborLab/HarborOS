import { computed, onScopeDispose, ref, watch, type Ref } from "vue";
import type { DesktopNavigationDirection, DesktopNavigationEvent } from "@desktop/contracts";

export interface NavigationEventClient {
  navigation: {
    onNavigate(listener: (event: DesktopNavigationEvent) => void): () => void;
  };
}

export interface UseNavigationHistoryOptions<T> {
  /** Reactive getter returning the current navigable state snapshot. */
  source: () => T;
  /** Applies a previously visited snapshot when navigating back or forward. Return false to cancel. */
  apply: (value: T) => void | boolean | Promise<void | boolean>;
  /** Optional equality check to ignore redundant state updates. Defaults to Object.is. */
  equals?: (left: T, right: T) => boolean;
  /** Maximum entries retained in the back stack. Defaults to 50. */
  limit?: number;
  /** Optional desktop client to subscribe to mouse back/forward navigation events automatically. */
  client?: NavigationEventClient;
  /** Optional guard predicate; navigation is ignored when it returns false. */
  enabled?: () => boolean;
}

export interface NavigationHistoryController<T> {
  backStack: Ref<T[]>;
  forwardStack: Ref<T[]>;
  canGoBack: Ref<boolean>;
  canGoForward: Ref<boolean>;
  goBack: () => Promise<boolean>;
  goForward: () => Promise<boolean>;
  navigate: (direction: DesktopNavigationDirection) => Promise<boolean>;
  handleNavigation: (event: DesktopNavigationEvent) => Promise<boolean>;
  reset: (snapshot?: T) => void;
  dispose: () => void;
}

/**
 * Tracks a reactive UI view/tab/path state into back/forward stacks and optionally binds it to
 * MistyBerry desktop navigation events (mouse side buttons and Alt+Arrow shortcuts).
 */
export function useNavigationHistory<T>(
  options: UseNavigationHistoryOptions<T>,
): NavigationHistoryController<T> {
  const equals = options.equals ?? Object.is;
  const limit = Math.max(1, options.limit ?? 50);
  const backStack = ref<T[]>([]) as Ref<T[]>;
  const forwardStack = ref<T[]>([]) as Ref<T[]>;
  let current = options.source();
  let applying = false;
  let disposed = false;

  const canGoBack = computed(() => backStack.value.length > 0);
  const canGoForward = computed(() => forwardStack.value.length > 0);

  const stopWatch = watch(
    options.source,
    (next) => {
      if (disposed) return;
      if (applying) {
        current = next;
        return;
      }
      if (equals(current, next)) return;
      const nextBack = [...backStack.value, current];
      backStack.value = nextBack.length > limit ? nextBack.slice(nextBack.length - limit) : nextBack;
      forwardStack.value = [];
      current = next;
    },
    { flush: "sync" },
  );

  async function goBack(): Promise<boolean> {
    if (disposed || applying || (options.enabled && !options.enabled())) return false;
    if (!backStack.value.length) return false;
    const previous = backStack.value[backStack.value.length - 1] as T;
    const prevBack = backStack.value;
    const prevForward = forwardStack.value;
    const prevCurrent = current;
    backStack.value = prevBack.slice(0, -1);
    forwardStack.value = [...prevForward, prevCurrent];
    applying = true;
    try {
      const applied = await options.apply(previous);
      const after = options.source();
      if (applied === false || (!equals(previous, prevCurrent) && equals(after, prevCurrent))) {
        backStack.value = prevBack;
        forwardStack.value = prevForward;
        current = prevCurrent;
        return false;
      }
      current = after;
      return true;
    } catch {
      backStack.value = prevBack;
      forwardStack.value = prevForward;
      current = prevCurrent;
      return false;
    } finally {
      applying = false;
    }
  }

  async function goForward(): Promise<boolean> {
    if (disposed || applying || (options.enabled && !options.enabled())) return false;
    if (!forwardStack.value.length) return false;
    const next = forwardStack.value[forwardStack.value.length - 1] as T;
    const prevBack = backStack.value;
    const prevForward = forwardStack.value;
    const prevCurrent = current;
    forwardStack.value = prevForward.slice(0, -1);
    const updatedBack = [...prevBack, prevCurrent];
    backStack.value =
      updatedBack.length > limit ? updatedBack.slice(updatedBack.length - limit) : updatedBack;
    applying = true;
    try {
      const applied = await options.apply(next);
      const after = options.source();
      if (applied === false || (!equals(next, prevCurrent) && equals(after, prevCurrent))) {
        backStack.value = prevBack;
        forwardStack.value = prevForward;
        current = prevCurrent;
        return false;
      }
      current = after;
      return true;
    } catch {
      backStack.value = prevBack;
      forwardStack.value = prevForward;
      current = prevCurrent;
      return false;
    } finally {
      applying = false;
    }
  }

  function navigate(direction: DesktopNavigationDirection): Promise<boolean> {
    return direction === "back" ? goBack() : goForward();
  }

  function handleNavigation(event: DesktopNavigationEvent): Promise<boolean> {
    return navigate(event.direction);
  }

  function reset(snapshot?: T): void {
    backStack.value = [];
    forwardStack.value = [];
    current = snapshot !== undefined ? snapshot : options.source();
  }

  const stopClient = options.client?.navigation.onNavigate((event) => {
    void handleNavigation(event);
  });

  function dispose(): void {
    if (disposed) return;
    disposed = true;
    stopWatch();
    stopClient?.();
  }

  onScopeDispose(dispose);

  return {
    backStack,
    forwardStack,
    canGoBack,
    canGoForward,
    goBack,
    goForward,
    navigate,
    handleNavigation,
    reset,
    dispose,
  };
}
