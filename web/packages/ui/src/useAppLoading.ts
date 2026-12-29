import { computed, getCurrentScope, onScopeDispose, readonly, ref, type Ref } from "vue";

export interface UseAppLoadingOptions {
  /** 防闪烁延迟毫秒数，默认 100ms；短于该时长的快速请求不会闪出遮罩。 */
  delayMs?: number;
  /** 是否在初始化时立即处于加载态。 */
  initialLoading?: boolean;
  /** 默认加载提示文案。 */
  initialText?: string;
}

export interface AppLoadingController {
  readonly isLoading: Readonly<Ref<boolean>>;
  readonly visible: Readonly<Ref<boolean>>;
  readonly pendingCount: Readonly<Ref<number>>;
  readonly text: Readonly<Ref<string | undefined>>;
  start(label?: string): () => void;
  stop(): void;
  reset(): void;
  withLoading<T>(promiseOrFn: Promise<T> | (() => Promise<T>), label?: string): Promise<T>;
}

interface LoadingToken {
  id: number;
  label?: string;
}

/**
 * 支持并发引用计数与 100ms 防闪烁延迟的统一应用加载状态控制器。
 */
export function useAppLoading(options: UseAppLoadingOptions = {}): AppLoadingController {
  const delayMs = Math.max(0, options.delayMs ?? 100);
  const defaultText = options.initialText;
  let nextTokenId = 0;

  const tokens = ref<LoadingToken[]>(
    options.initialLoading ? [{ id: ++nextTokenId, label: defaultText }] : [],
  );
  const pendingCount = computed(() => tokens.value.length);
  const isLoading = computed(() => tokens.value.length > 0);
  const visible = ref(Boolean(options.initialLoading && delayMs === 0));
  const text = computed<string | undefined>(() => {
    for (let i = tokens.value.length - 1; i >= 0; i -= 1) {
      const candidate = tokens.value[i]?.label;
      if (candidate !== undefined && candidate.trim()) return candidate;
    }
    return defaultText;
  });

  let delayTimer: ReturnType<typeof setTimeout> | undefined;

  function clearDelayTimer() {
    if (delayTimer !== undefined) {
      clearTimeout(delayTimer);
      delayTimer = undefined;
    }
  }

  function scheduleShow() {
    if (visible.value) return;
    if (delayMs === 0) {
      visible.value = true;
      return;
    }
    if (delayTimer !== undefined) return;
    delayTimer = setTimeout(() => {
      delayTimer = undefined;
      if (tokens.value.length > 0) {
        visible.value = true;
      }
    }, delayMs);
  }

  if (options.initialLoading && delayMs > 0) {
    scheduleShow();
  }

  function removeTokenById(id: number) {
    const idx = tokens.value.findIndex((item) => item.id === id);
    if (idx === -1) return;
    const copy = tokens.value.slice();
    copy.splice(idx, 1);
    tokens.value = copy;
    if (copy.length === 0) {
      clearDelayTimer();
      visible.value = false;
    }
  }

  function start(label?: string): () => void {
    const id = ++nextTokenId;
    tokens.value = [...tokens.value, { id, label }];
    scheduleShow();
    let released = false;
    return () => {
      if (released) return;
      released = true;
      removeTokenById(id);
    };
  }

  function stop(): void {
    if (tokens.value.length === 0) return;
    const last = tokens.value[tokens.value.length - 1];
    if (last) removeTokenById(last.id);
  }

  function reset(): void {
    tokens.value = [];
    clearDelayTimer();
    visible.value = false;
  }

  async function withLoading<T>(
    promiseOrFn: Promise<T> | (() => Promise<T>),
    label?: string,
  ): Promise<T> {
    const release = start(label);
    try {
      return typeof promiseOrFn === "function" ? await promiseOrFn() : await promiseOrFn;
    } finally {
      release();
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(() => {
      clearDelayTimer();
    });
  }

  return {
    isLoading,
    visible: readonly(visible),
    pendingCount,
    text,
    start,
    stop,
    reset,
    withLoading,
  };
}
