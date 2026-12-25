import type { StorageService } from "@desktop/contracts";
import { desktopFrameworkStorage } from "@desktop/sdk";
import { computed, onBeforeUnmount, ref, watch, type ComputedRef, type Ref } from "vue";

const STORAGE_PREFIX = "framework:form-draft:v1:";

interface StoredFormDraft<T> {
  schemaVersion: number;
  savedAt: string;
  value: T;
}

export interface FormDraftIdentity {
  app: string;
  entity: string;
  form: string;
}

export interface UseFormDraftOptions<T, Stored> {
  open: Readonly<Ref<boolean>>;
  value: Readonly<Ref<T>>;
  identity: Readonly<Ref<FormDraftIdentity>>;
  schemaVersion: number;
  select: (value: T) => Stored;
  validate: (value: unknown) => Stored | undefined;
  fingerprint?: (value: T) => unknown;
  restore: (value: Stored) => void;
  storage?: StorageService | false;
  debounceMs?: number;
}

export interface FormDraftRecovery<Stored> {
  savedAt: string;
  value: Stored;
}

export interface FormDraftState<Stored> {
  dirty: ComputedRef<boolean>;
  recoverable: ComputedRef<boolean>;
  error: Ref<string>;
  recovery: Ref<FormDraftRecovery<Stored> | undefined>;
  restoreRecovery(): void;
  discardRecovery(): Promise<void>;
  clearAfterSuccessfulSave(): Promise<void>;
  flush(): Promise<void>;
}

/** Persists only the fields explicitly returned by select and offers opt-in recovery. */
export function useFormDraft<T, Stored>(
  options: UseFormDraftOptions<T, Stored>,
): FormDraftState<Stored> {
  const storage =
    options.storage === false ? undefined : (options.storage ?? desktopFrameworkStorage());
  const recovery = ref<FormDraftRecovery<Stored>>();
  const error = ref("");
  const initialSerialized = ref("");
  const initialFingerprint = ref("");
  const currentKey = ref("");
  let timer: ReturnType<typeof setTimeout> | undefined;
  let generation = 0;
  let pendingWrite: Promise<void> | undefined;
  let recoveryPending = false;

  const selected = computed(() => options.select(options.value.value));
  const serialized = computed(() => JSON.stringify(selected.value));
  const fingerprint = computed(() =>
    JSON.stringify(options.fingerprint?.(options.value.value) ?? selected.value),
  );
  const dirty = computed(() =>
    Boolean(
      options.open.value &&
      initialFingerprint.value &&
      fingerprint.value !== initialFingerprint.value,
    ),
  );
  const recoverable = computed(() =>
    Boolean(
      options.open.value && initialSerialized.value && serialized.value !== initialSerialized.value,
    ),
  );

  watch(
    [options.open, options.identity],
    ([open]) => {
      generation += 1;
      cancelTimer();
      recovery.value = undefined;
      recoveryPending = false;
      error.value = "";
      if (!open) return;
      initialSerialized.value = serialized.value;
      initialFingerprint.value = fingerprint.value;
      currentKey.value = formDraftStorageKey(options.identity.value);
      void loadRecovery(generation, currentKey.value);
    },
    { deep: true, immediate: true },
  );

  watch(
    fingerprint,
    () => {
      if (
        !options.open.value ||
        !recoverable.value ||
        recoveryPending ||
        recovery.value ||
        !storage
      )
        return;
      cancelTimer();
      const expectedGeneration = generation;
      const key = currentKey.value;
      timer = setTimeout(() => {
        timer = undefined;
        if (expectedGeneration !== generation || !options.open.value || key !== currentKey.value)
          return;
        queuePersist(key, selected.value, expectedGeneration);
      }, options.debounceMs ?? 500);
    },
    { flush: "post" },
  );

  onBeforeUnmount(() => {
    if (storage && options.open.value && recoverable.value && !recoveryPending && !recovery.value)
      queuePersist(currentKey.value, selected.value, generation);
    cancelTimer();
  });

  async function loadRecovery(expectedGeneration: number, key: string): Promise<void> {
    if (!storage) return;
    recoveryPending = true;
    try {
      const saved = await storage.get<unknown>(key);
      if (expectedGeneration !== generation || key !== currentKey.value || !options.open.value)
        return;
      const parsed = parseStoredFormDraft(saved?.value, options.schemaVersion, options.validate);
      if (parsed && JSON.stringify(parsed.value) !== initialSerialized.value)
        recovery.value = parsed;
    } catch (caught) {
      if (expectedGeneration === generation) error.value = storageError("读取", caught);
    } finally {
      if (expectedGeneration === generation) {
        recoveryPending = false;
        if (dirty.value && !recovery.value) scheduleCurrentValue();
      }
    }
  }

  function restoreRecovery(): void {
    const candidate = recovery.value;
    if (!candidate) return;
    recovery.value = undefined;
    options.restore(candidate.value);
  }

  async function discardRecovery(): Promise<void> {
    const key = currentKey.value;
    const expectedGeneration = generation;
    cancelTimer();
    recovery.value = undefined;
    await pendingWrite;
    await remove(key, expectedGeneration);
    if (expectedGeneration === generation && key === currentKey.value && recoverable.value)
      scheduleCurrentValue();
  }

  async function clearAfterSuccessfulSave(): Promise<void> {
    const key = currentKey.value;
    cancelTimer();
    const expectedGeneration = ++generation;
    recovery.value = undefined;
    await pendingWrite;
    await remove(key, expectedGeneration);
  }

  async function flush(): Promise<void> {
    cancelTimer();
    if (storage && options.open.value && recoverable.value && !recovery.value) {
      queuePersist(currentKey.value, selected.value, generation);
      await pendingWrite;
    } else await pendingWrite;
  }

  function scheduleCurrentValue(): void {
    if (!storage || !options.open.value || !recoverable.value || recovery.value) return;
    cancelTimer();
    const expectedGeneration = generation;
    const key = currentKey.value;
    timer = setTimeout(() => {
      timer = undefined;
      queuePersist(key, selected.value, expectedGeneration);
    }, options.debounceMs ?? 500);
  }

  function queuePersist(key: string, value: Stored, expectedGeneration: number): void {
    const previous = pendingWrite ?? Promise.resolve();
    pendingWrite = previous.then(() => persist(key, value, expectedGeneration));
  }

  async function persist(key: string, value: Stored, expectedGeneration: number): Promise<void> {
    if (!storage || !key || expectedGeneration !== generation) return;
    try {
      await storage.set(
        key,
        {
          schemaVersion: options.schemaVersion,
          savedAt: new Date().toISOString(),
          value,
        } satisfies StoredFormDraft<Stored>,
        { ttlMs: null },
      );
      if (expectedGeneration === generation) error.value = "";
    } catch (caught) {
      if (expectedGeneration === generation) error.value = storageError("保存", caught);
    }
  }

  async function remove(key: string, expectedGeneration = generation): Promise<void> {
    if (!storage || !key) return;
    try {
      await storage.remove(key);
      if (expectedGeneration === generation) error.value = "";
    } catch (caught) {
      if (expectedGeneration === generation) error.value = storageError("删除", caught);
    }
  }

  function cancelTimer(): void {
    if (timer) clearTimeout(timer);
    timer = undefined;
  }

  return {
    dirty,
    recoverable,
    error,
    recovery,
    restoreRecovery,
    discardRecovery,
    clearAfterSuccessfulSave,
    flush,
  };
}

export function formDraftStorageKey(identity: FormDraftIdentity): string {
  return `${STORAGE_PREFIX}${[identity.app, identity.form, identity.entity]
    .map(normalizeIdentity)
    .join(":")}`;
}

export function parseStoredFormDraft<T>(
  value: unknown,
  schemaVersion: number,
  validate: (value: unknown) => T | undefined,
): FormDraftRecovery<T> | undefined {
  if (!isRecord(value) || value.schemaVersion !== schemaVersion || !isRecord(value.value)) return;
  if (typeof value.savedAt !== "string" || !Number.isFinite(Date.parse(value.savedAt))) return;
  const validated = validate(value.value);
  if (validated === undefined) return;
  return { savedAt: value.savedAt, value: validated };
}

function normalizeIdentity(value: string): string {
  const source = value.trim() || "default";
  const encoded = encodeURIComponent(source);
  return `${encoded.slice(0, 80)}-${hash(source)}`;
}

function hash(value: string): string {
  let result = 2_166_136_261;
  for (let index = 0; index < value.length; index += 1) {
    result ^= value.charCodeAt(index);
    result = Math.imul(result, 16_777_619);
  }
  return (result >>> 0).toString(36);
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}

function storageError(action: string, caught: unknown): string {
  const detail = caught instanceof Error ? caught.message : String(caught);
  return `无法${action}表单草稿：${detail}`;
}
