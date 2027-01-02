import {
  computed,
  getCurrentScope,
  isProxy,
  isRef,
  onScopeDispose,
  readonly,
  ref,
  shallowReadonly,
  shallowRef,
  toRaw,
  watch,
  type ComputedRef,
  type Ref,
  type ShallowRef,
} from "vue";
import {
  createDesktopClient,
  parseAppIntent,
  type DesktopAppIntent,
  type DesktopClientOptions,
} from "@desktop/sdk";
import type {
  DesktopAppIntentEnvelope,
  DesktopContext,
  DesktopOpenParams,
  StorageService,
  StorageSetOptions,
} from "@desktop/contracts";
import { useDesktopTimeZone } from "./dateTime";
import { desktopLocale, type DesktopLocaleCode } from "./locale";
import { bindModuleTheme, type ThemeBindableClient } from "./theme";
import { useAppFeedback, type AppFeedbackController } from "./useAppFeedback";

export interface MistyBerryDesktopClientLike extends ThemeBindableClient {
  ready(): Promise<DesktopContext>;
  onWindowOpened(listener: (params: DesktopOpenParams) => void): () => void;
  destroy(reason?: unknown): void;
  tip?: AppFeedbackController["tip"];
  message?: AppFeedbackController["message"];
}

export interface UseMistyBerryDesktopOptions<
  TClient extends MistyBerryDesktopClientLike = ReturnType<typeof createDesktopClient>,
> extends DesktopClientOptions {
  /** 可选传入预先创建的客户端实例（例如 `createAppClient()` 或测试桩）。 */
  client?: TClient;
  /** 是否在 ready() 前自动调用 `bindModuleTheme` 同步双模主题、语言与时区，默认 `true`。 */
  bindTheme?: boolean;
  /** 作用域卸载时是否销毁客户端；内部创建时默认 `true`，外部传入时默认 `false`。 */
  destroyOnDispose?: boolean;
  /** 握手成功后的回调。 */
  onReady?: (context: DesktopContext) => void | Promise<void>;
  /** 收到宿主再次激活或传入窗口参数时的回调。 */
  onWindowOpened?: (params: DesktopOpenParams) => void;
}

export interface UseMistyBerryDesktopReturn<
  TClient extends MistyBerryDesktopClientLike = ReturnType<typeof createDesktopClient>,
> {
  readonly client: TClient;
  readonly context: Readonly<ShallowRef<DesktopContext | null>>;
  readonly params: Readonly<ShallowRef<DesktopOpenParams | undefined>>;
  readonly mode: ComputedRef<"window" | "widget" | "widget-popover">;
  readonly isWidget: ComputedRef<boolean>;
  readonly isWidgetPopover: ComputedRef<boolean>;
  readonly locale: Readonly<Ref<DesktopLocaleCode>>;
  readonly timeZone: Readonly<Ref<string>>;
  readonly resolvedTimeZone: ComputedRef<string>;
  readonly isReady: Readonly<Ref<boolean>>;
  readonly error: Readonly<ShallowRef<Error | null>>;
  readonly readyPromise: Promise<DesktopContext>;
  readonly feedback: AppFeedbackController;
  dispose(): void;
}

/**
 * 一站式桌面应用生命周期组合函数：
 * 自动封装 `createDesktopClient`、`bindModuleTheme`、`client.ready()`、`window-opened` 监听、
 * 响应式上下文/主题/语言/时区/小组件模式状态与卸载自动清理。
 */
export function useMistyBerryDesktop<
  TClient extends MistyBerryDesktopClientLike = ReturnType<typeof createDesktopClient>,
>(options: UseMistyBerryDesktopOptions<TClient> = {}): UseMistyBerryDesktopReturn<TClient> {
  const ownsClient = !options.client;
  const client = (options.client ?? createDesktopClient(options)) as TClient;
  const destroyOnDispose = options.destroyOnDispose ?? ownsClient;

  const context = shallowRef<DesktopContext | null>(null);
  const params = shallowRef<DesktopOpenParams | undefined>(undefined);
  const isReady = ref(false);
  const error = shallowRef<Error | null>(null);
  const { timeZone, resolvedTimeZone } = useDesktopTimeZone();

  const mode = computed<"window" | "widget" | "widget-popover">(
    () => context.value?.mode ?? context.value?.widget?.mode ?? "window",
  );
  const isWidget = computed(
    () => mode.value === "widget" || mode.value === "widget-popover",
  );
  const isWidgetPopover = computed(() => mode.value === "widget-popover");

  let disposed = false;
  const themeBinding = options.bindTheme !== false ? bindModuleTheme(client) : undefined;
  const stopWindowOpened = client.onWindowOpened((nextParams) => {
    if (disposed) return;
    params.value = nextParams;
    if (context.value) {
      context.value = { ...context.value, params: nextParams };
    }
    options.onWindowOpened?.(nextParams);
  });

  const readyPromise = client
    .ready()
    .then(async (ctx) => {
      if (disposed) return ctx;
      themeBinding?.initialize(ctx);
      context.value = ctx;
      if (params.value === undefined && ctx.params !== undefined) {
        params.value = ctx.params;
      }
      isReady.value = true;
      error.value = null;
      await options.onReady?.(ctx);
      return ctx;
    })
    .catch((err: unknown) => {
      const normalized = err instanceof Error ? err : new Error(String(err));
      if (!disposed) {
        error.value = normalized;
      }
      throw normalized;
    });

  // Prevent unhandled rejection noise when caller observes reactive `error` instead of awaiting `readyPromise`.
  void readyPromise.catch(() => undefined);

  const feedback = useAppFeedback(
    client.tip && client.message
      ? { tip: client.tip, message: client.message }
      : undefined,
  );

  function dispose() {
    if (disposed) return;
    disposed = true;
    stopWindowOpened();
    themeBinding?.stop();
    if (destroyOnDispose) {
      client.destroy();
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    client,
    context: shallowReadonly(context),
    params: shallowReadonly(params),
    mode,
    isWidget,
    isWidgetPopover,
    locale: desktopLocale,
    timeZone,
    resolvedTimeZone,
    isReady: readonly(isReady),
    error: shallowReadonly(error),
    readyPromise,
    feedback,
    dispose,
  };
}

export interface WindowIntentClientLike {
  ready(): Promise<DesktopContext>;
  onWindowOpened?(listener: (params: DesktopOpenParams) => void): () => void;
  window?: {
    onOpened?(listener: (params: DesktopOpenParams) => void): () => void;
  };
  intents?: {
    onReceive(listener: (envelope: DesktopAppIntentEnvelope) => void): () => void;
  };
}

export interface UseWindowIntentOptions<T = DesktopAppIntent> {
  /** 自定义启动参数解析函数，默认使用 SDK `parseAppIntent`。 */
  parse?: (params: DesktopOpenParams | undefined) => T | null;
  /** 匹配到启动意图或 `window-opened` 意图时触发。 */
  onIntent?: (intent: T, rawParams?: DesktopOpenParams) => void;
  /** 收到清单级跨应用 `intents.onReceive` 消息时触发。 */
  onEnvelope?: (envelope: DesktopAppIntentEnvelope) => void;
  /** 可选按 `intent` 名称过滤跨应用 `intents.onReceive` 消息。 */
  intentId?: string;
}

export interface UseWindowIntentReturn<T = DesktopAppIntent> {
  readonly lastIntent: Readonly<ShallowRef<T | null>>;
  readonly lastParams: Readonly<ShallowRef<DesktopOpenParams | undefined>>;
  readonly lastEnvelope: Readonly<ShallowRef<DesktopAppIntentEnvelope | null>>;
  clear(): void;
  dispose(): void;
}

/**
 * 统一订阅应用启动参数、`window-opened` 激活参数与 `client.intents.onReceive` 跨应用意图。
 */
export function useWindowIntent<T = DesktopAppIntent>(
  client: WindowIntentClientLike,
  optionsOrHandler?:
    | UseWindowIntentOptions<T>
    | ((intent: T, rawParams?: DesktopOpenParams) => void),
): UseWindowIntentReturn<T> {
  const options: UseWindowIntentOptions<T> =
    typeof optionsOrHandler === "function"
      ? { onIntent: optionsOrHandler }
      : (optionsOrHandler ?? {});
  const parser =
    options.parse ?? ((raw) => parseAppIntent(raw) as unknown as T | null);

  const lastIntent = shallowRef<T | null>(null);
  const lastParams = shallowRef<DesktopOpenParams | undefined>(undefined);
  const lastEnvelope = shallowRef<DesktopAppIntentEnvelope | null>(null);
  let disposed = false;
  let receivedWindowEventBeforeReady = false;

  const handleParams = (raw: DesktopOpenParams | undefined) => {
    if (disposed || !raw) return;
    lastParams.value = raw;
    const parsed = parser(raw);
    if (parsed !== null && parsed !== undefined) {
      lastIntent.value = parsed;
      options.onIntent?.(parsed, raw);
    }
  };

  const subscribeOpened =
    client.onWindowOpened?.bind(client) ?? client.window?.onOpened?.bind(client.window);
  const stopOpened = subscribeOpened
    ? subscribeOpened((nextParams) => {
        receivedWindowEventBeforeReady = true;
        handleParams(nextParams);
      })
    : undefined;

  const stopEnvelope = client.intents?.onReceive((envelope) => {
    if (disposed) return;
    if (options.intentId && envelope.intent !== options.intentId) return;
    lastEnvelope.value = envelope;
    options.onEnvelope?.(envelope);
  });

  void client
    .ready()
    .then((ctx) => {
      if (disposed || receivedWindowEventBeforeReady) return;
      if (ctx.params) handleParams(ctx.params);
    })
    .catch(() => undefined);

  function clear() {
    lastIntent.value = null;
    lastParams.value = undefined;
    lastEnvelope.value = null;
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    stopOpened?.();
    stopEnvelope?.();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    lastIntent: shallowReadonly(lastIntent),
    lastParams: shallowReadonly(lastParams),
    lastEnvelope: shallowReadonly(lastEnvelope),
    clear,
    dispose,
  };
}

export type DesktopStorageSource = StorageService | { readonly storage: StorageService };

export interface UseDesktopStorageOptions<T> {
  /** 状态变更时是否自动持久化到 `client.storage`，默认 `true`。 */
  autoSave?: boolean;
  /** 自动持久化的防抖延迟毫秒数，默认 `150`；设为 `0` 立即写入。 */
  debounceMs?: number;
  /** 存储项生存期（毫秒），默认 `null`（持久保存）。 */
  ttlMs?: number | null;
  /** 是否深度监听对象变更，默认 `true`。 */
  deep?: boolean;
  /** 自定义反序列化/校验函数；返回 `undefined` 时回退默认值。 */
  deserialize?: (raw: unknown) => T | undefined;
  /** 自定义序列化函数。 */
  serialize?: (value: T) => unknown;
}

export interface UseDesktopStorageReturn<T> {
  readonly state: Ref<T>;
  readonly isLoaded: Readonly<Ref<boolean>>;
  readonly isSaving: Readonly<Ref<boolean>>;
  readonly revision: Readonly<Ref<number | null>>;
  readonly error: Readonly<ShallowRef<Error | null>>;
  readonly loadPromise: Promise<T>;
  reload(): Promise<T>;
  save(nextValue?: T): Promise<void>;
  remove(): Promise<boolean>;
  dispose(): void;
}

function resolveStorage(source: DesktopStorageSource): StorageService {
  if ("storage" in source && source.storage) return source.storage;
  return source as StorageService;
}

function unwrapReactiveValue(value: unknown, seen = new Map<object, unknown>()): unknown {
  const raw: unknown = isRef(value) ? value.value : isProxy(value) ? toRaw(value) : value;
  if (raw === null || typeof raw !== "object") return raw;
  if (
    raw instanceof Date ||
    raw instanceof RegExp ||
    raw instanceof ArrayBuffer ||
    ArrayBuffer.isView(raw)
  ) {
    return raw;
  }
  if (seen.has(raw)) return seen.get(raw);
  if (Array.isArray(raw)) {
    const arr: unknown[] = [];
    seen.set(raw, arr);
    for (const item of raw) arr.push(unwrapReactiveValue(item, seen));
    return arr;
  }
  const proto: unknown = Object.getPrototypeOf(raw);
  if (proto === null || proto === Object.prototype) {
    const obj: Record<string, unknown> = {};
    seen.set(raw, obj);
    for (const [k, v] of Object.entries(raw)) {
      obj[k] = unwrapReactiveValue(v, seen);
    }
    return obj;
  }
  return raw;
}
function cloneDefault<T>(defaultValue: T | (() => T)): T {
  if (typeof defaultValue === "function") {
    return (defaultValue as () => T)();
  }
  if (defaultValue !== null && typeof defaultValue === "object") {
    try {
      return structuredClone(unwrapReactiveValue(defaultValue)) as T;
    } catch {
      return defaultValue;
    }
  }
  return defaultValue;
}

/**
 * 响应式绑定 `client.storage` 命名空间键值，支持初始异步读取、防抖自动保存与显式保存/删除。
 */
export function useDesktopStorage<T>(
  source: DesktopStorageSource,
  key: string,
  defaultValue: T | (() => T),
  options: UseDesktopStorageOptions<T> = {},
): UseDesktopStorageReturn<T> {
  const storage = resolveStorage(source);
  const autoSave = options.autoSave ?? true;
  const debounceMs = Math.max(0, options.debounceMs ?? 150);
  const ttlMs = options.ttlMs ?? null;

  const state = ref<T>(cloneDefault(defaultValue)) as Ref<T>;
  const isLoaded = ref(false);
  const isSaving = ref(false);
  const revision = ref<number | null>(null);
  const error = shallowRef<Error | null>(null);

  let disposed = false;
  let hydrating = false;
  let dirtyBeforeHydrated = false;
  let saveTimer: ReturnType<typeof setTimeout> | undefined;

  function clearSaveTimer() {
    if (saveTimer !== undefined) {
      clearTimeout(saveTimer);
      saveTimer = undefined;
    }
  }

  async function save(nextValue?: T): Promise<void> {
    clearSaveTimer();
    if (nextValue !== undefined) {
      hydrating = true;
      state.value = nextValue;
      hydrating = false;
    }
    if (disposed) return;
    isSaving.value = true;
    try {
      const rawValue = unwrapReactiveValue(state.value) as T;
      const payload = options.serialize ? options.serialize(rawValue) : rawValue;
      const setOptions: StorageSetOptions = { ttlMs };
      const result = await storage.set(key, payload, setOptions);
      if (!disposed) {
        revision.value = result.revision;
        error.value = null;
      }
    } catch (err: unknown) {
      const normalized = err instanceof Error ? err : new Error(String(err));
      if (!disposed) error.value = normalized;
      throw normalized;
    } finally {
      if (!disposed) isSaving.value = false;
    }
  }

  async function reload(): Promise<T> {
    try {
      const record = await storage.get<T>(key);
      if (disposed) return state.value;
      if (!dirtyBeforeHydrated) {
        hydrating = true;
        if (record !== null && record !== undefined) {
          const parsed = options.deserialize
            ? options.deserialize(record.value)
            : (record.value as T);
          state.value = parsed !== undefined ? parsed : cloneDefault(defaultValue);
          revision.value = record.revision;
        } else {
          state.value = cloneDefault(defaultValue);
          revision.value = null;
        }
        hydrating = false;
      }
      isLoaded.value = true;
      error.value = null;
      return state.value;
    } catch (err: unknown) {
      const normalized = err instanceof Error ? err : new Error(String(err));
      if (!disposed) {
        error.value = normalized;
        isLoaded.value = true;
      }
      return state.value;
    }
  }

  async function remove(): Promise<boolean> {
    clearSaveTimer();
    const removed = await storage.remove(key);
    if (!disposed) {
      hydrating = true;
      state.value = cloneDefault(defaultValue);
      hydrating = false;
      revision.value = null;
    }
    return removed;
  }

  const stopWatch = autoSave
    ? watch(
        state,
        () => {
          if (disposed || hydrating) return;
          if (!isLoaded.value) dirtyBeforeHydrated = true;
          clearSaveTimer();
          if (debounceMs === 0) {
            void save().catch(() => undefined);
          } else {
            saveTimer = setTimeout(() => {
              saveTimer = undefined;
              void save().catch(() => undefined);
            }, debounceMs);
          }
        },
        { deep: options.deep ?? true },
      )
    : undefined;

  const loadPromise = reload();

  function dispose() {
    if (disposed) return;
    disposed = true;
    clearSaveTimer();
    stopWatch?.();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    state,
    isLoaded: readonly(isLoaded),
    isSaving: readonly(isSaving),
    revision: readonly(revision),
    error: shallowReadonly(error),
    loadPromise,
    reload,
    save,
    remove,
    dispose,
  };
}
