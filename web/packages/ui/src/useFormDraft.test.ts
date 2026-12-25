import type { StorageService } from "@desktop/contracts";
import { effectScope, nextTick, ref } from "vue";
import { afterEach, describe, expect, it, vi } from "vitest";
import { formDraftStorageKey, useFormDraft, type FormDraftIdentity } from "./useFormDraft";

interface Draft {
  name: string;
  secret: string;
}

function storage(getValue: unknown = null) {
  const get = vi.fn().mockResolvedValue(getValue);
  const set = vi.fn().mockResolvedValue({ revision: 1 });
  const remove = vi.fn().mockResolvedValue(true);
  return {
    get,
    set,
    remove,
    service: { get, set, remove } as unknown as StorageService,
  };
}

function setup(store = storage(), debounceMs = 100) {
  const open = ref(false);
  const value = ref<Draft>({ name: "initial", secret: "server-secret" });
  const identity = ref<FormDraftIdentity>({ app: "settings", form: "editor", entity: "one" });
  const scope = effectScope();
  const state = scope.run(() =>
    useFormDraft<Draft, { name: string }>({
      open,
      value,
      identity,
      schemaVersion: 2,
      select: (draft) => ({ name: draft.name }),
      validate: (candidate) => {
        if (!candidate || typeof candidate !== "object" || Array.isArray(candidate)) return;
        const value = candidate as Record<string, unknown>;
        return typeof value.name === "string" ? { name: value.name } : undefined;
      },
      fingerprint: (draft) => draft,
      restore: (draft) => (value.value = { ...value.value, ...draft }),
      storage: store.service,
      debounceMs,
    }),
  )!;
  return { identity, open, scope, state, store, value };
}

afterEach(() => {
  vi.useRealTimers();
});

describe("useFormDraft", () => {
  it("debounces autosave and persists only selected safe fields", async () => {
    vi.useFakeTimers();
    const context = setup();
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { name: "first", secret: "credential" };
    await nextTick();
    context.value.value = { name: "final", secret: "new-credential" };
    await nextTick();
    await vi.advanceTimersByTimeAsync(99);
    expect(context.store.set).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1);
    expect(context.store.set).toHaveBeenCalledTimes(1);
    expect(context.store.set.mock.calls[0]?.[1]).toMatchObject({
      schemaVersion: 2,
      value: { name: "final" },
    });
    expect(JSON.stringify(context.store.set.mock.calls[0]?.[1])).not.toContain("credential");
    context.scope.stop();
  });

  it("offers timestamped recovery and restores it only after an explicit choice", async () => {
    const savedAt = "2026-10-12T08:30:00.000Z";
    const context = setup(
      storage({ value: { schemaVersion: 2, savedAt, value: { name: "recovered" } } }),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    expect(context.value.value.name).toBe("initial");
    expect(context.state.recovery.value?.savedAt).toBe(savedAt);
    context.state.restoreRecovery();
    expect(context.value.value).toEqual({ name: "recovered", secret: "server-secret" });
    context.scope.stop();
  });

  it("flushes a pending draft for cancel and clears it only after successful save", async () => {
    vi.useFakeTimers();
    const context = setup();
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { ...context.value.value, name: "cancelled" };
    await nextTick();
    await context.state.flush();
    expect(context.store.set).toHaveBeenCalledTimes(1);
    expect(context.store.remove).not.toHaveBeenCalled();
    await context.state.clearAfterSuccessfulSave();
    expect(context.store.remove).toHaveBeenCalledWith(
      formDraftStorageKey({ app: "settings", form: "editor", entity: "one" }),
    );
    context.scope.stop();
  });

  it("keeps the draft when persistence fails and exposes a recoverable error", async () => {
    const store = storage();
    store.set.mockRejectedValueOnce(new Error("quota denied"));
    const context = setup(store);
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { ...context.value.value, name: "changed" };
    await nextTick();
    await context.state.flush();
    expect(context.state.error.value).toContain("quota denied");
    expect(context.state.dirty.value).toBe(true);
    context.scope.stop();
  });

  it("ignores a late recovery read after the editor identity changes", async () => {
    let resolveFirst: ((value: unknown) => void) | undefined;
    const store = storage();
    store.get
      .mockImplementationOnce(() => new Promise((resolve) => (resolveFirst = resolve)))
      .mockResolvedValueOnce(null);
    const context = setup(store);
    context.open.value = true;
    await nextTick();
    context.identity.value = { app: "settings", form: "editor", entity: "two" };
    await nextTick();
    resolveFirst?.({
      value: {
        schemaVersion: 2,
        savedAt: "2026-10-12T08:30:00.000Z",
        value: { name: "wrong entity" },
      },
    });
    await Promise.resolve();
    expect(context.state.recovery.value).toBeUndefined();
    context.scope.stop();
  });

  it("discards incompatible schema versions without prompting", async () => {
    const context = setup(
      storage({
        value: {
          schemaVersion: 1,
          savedAt: "2026-10-12T08:30:00.000Z",
          value: { name: "stale" },
        },
      }),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    expect(context.state.recovery.value).toBeUndefined();
    context.scope.stop();
  });

  it("keeps case, unicode and long identities collision resistant", () => {
    const upper = formDraftStorageKey({ app: "设置", form: "Editor", entity: "A".repeat(120) });
    const lower = formDraftStorageKey({ app: "设置", form: "editor", entity: "a".repeat(120) });
    expect(upper).not.toBe(lower);
    expect(upper).toContain("%E8%AE%BE%E7%BD%AE");
  });

  it("does not overwrite a visible recovery candidate while the user types", async () => {
    vi.useFakeTimers();
    const context = setup(
      storage({
        value: {
          schemaVersion: 2,
          savedAt: "2026-10-12T08:30:00.000Z",
          value: { name: "saved" },
        },
      }),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { ...context.value.value, name: "new typing" };
    await nextTick();
    await vi.runAllTimersAsync();
    expect(context.store.set).not.toHaveBeenCalled();
    expect(context.state.recovery.value?.value).toEqual({ name: "saved" });
    context.scope.stop();
  });

  it("discards the old recovery before saving newer safe edits", async () => {
    vi.useFakeTimers();
    const context = setup(
      storage({
        value: {
          schemaVersion: 2,
          savedAt: "2026-10-12T08:30:00.000Z",
          value: { name: "saved" },
        },
      }),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { ...context.value.value, name: "new typing" };
    await nextTick();
    await context.state.discardRecovery();
    expect(context.store.remove).toHaveBeenCalledTimes(1);
    expect(context.store.set).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(100);
    expect(context.store.set.mock.calls[0]?.[1]).toMatchObject({ value: { name: "new typing" } });
    context.scope.stop();
  });

  it("clears the captured saved entity without deleting a newly opened entity", async () => {
    let resolveWrite: (() => void) | undefined;
    const context = setup();
    context.store.set.mockImplementationOnce(
      () => new Promise((resolve) => (resolveWrite = () => resolve({ revision: 1 }))),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    context.value.value = { ...context.value.value, name: "saved entity" };
    await nextTick();
    const flush = context.state.flush();
    await Promise.resolve();
    const clear = context.state.clearAfterSuccessfulSave();
    context.open.value = false;
    await nextTick();
    context.identity.value = { app: "settings", form: "editor", entity: "two" };
    context.open.value = true;
    await nextTick();
    resolveWrite?.();
    await flush;
    await clear;
    expect(context.store.remove).toHaveBeenCalledWith(
      formDraftStorageKey({ app: "settings", form: "editor", entity: "one" }),
    );
    expect(context.store.remove).not.toHaveBeenCalledWith(
      formDraftStorageKey({ app: "settings", form: "editor", entity: "two" }),
    );
    context.scope.stop();
  });

  it("rejects stored values that fail the caller validator", async () => {
    const context = setup(
      storage({
        value: {
          schemaVersion: 2,
          savedAt: "2026-10-12T08:30:00.000Z",
          value: { name: 42 },
        },
      }),
    );
    context.open.value = true;
    await nextTick();
    await Promise.resolve();
    expect(context.state.recovery.value).toBeUndefined();
    context.scope.stop();
  });
});
