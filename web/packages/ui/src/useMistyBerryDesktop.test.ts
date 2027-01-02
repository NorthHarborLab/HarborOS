import { effectScope, nextTick } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { encodeAppIntent, MistyBerryBackendError } from "@desktop/sdk";
import type {
  DesktopAppIntentEnvelope,
  DesktopContext,
  DesktopOpenParams,
  StorageService,
  StorageValue,
} from "@desktop/contracts";
import { setDesktopTimeZone } from "./dateTime";
import { setDesktopLocale } from "./locale";
import { useAppFeedback } from "./useAppFeedback";
import {
  useDesktopStorage,
  useMistyBerryDesktop,
  useWindowIntent,
  type MistyBerryDesktopClientLike,
} from "./useMistyBerryDesktop";

describe("useMistyBerryDesktop, useWindowIntent, useDesktopStorage & useAppFeedback", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal("document", {
      documentElement: {
        dataset: {} as Record<string, string>,
        style: { setProperty: vi.fn() },
      },
    });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    setDesktopLocale();
    setDesktopTimeZone("Asia/Shanghai");
  });

  it("initializes theme, locale, timeZone, widget mode, window-opened updates and cleans up on dispose", async () => {
    const openedListeners = new Set<(params: DesktopOpenParams) => void>();
    const intentListeners = new Set<(env: DesktopAppIntentEnvelope) => void>();
    const tipError = vi.fn(async () => undefined);
    const tipSuccess = vi.fn(async () => undefined);
    const messageQuestion = vi.fn(async () => true);
    const destroy = vi.fn();

    const ctx: DesktopContext = {
      mode: "widget",
      widget: { id: "cpu", mode: "widget", columns: 2, rows: 1, width: 200, height: 100 },
      accountId: "u1",
      environmentId: "prod",
      appId: "demo-app",
      instanceId: "i1",
      sessionId: "s1",
      generation: 1,
      locale: "en-US",
      timeZone: "UTC",
      theme: "dark",
      accentColor: "#0067C0",
      params: encodeAppIntent({ intent: "open-service-logs", unitName: "nginx.service" }),
    };

    const fakeClient: MistyBerryDesktopClientLike & {
      intents: { onReceive: (fn: (env: DesktopAppIntentEnvelope) => void) => () => void };
    } = {
      ready: vi.fn(async () => ctx),
      theme: { subscribe: () => () => {} },
      locale: { subscribe: () => () => {} },
      timeZone: { subscribe: () => () => {} },
      on: () => () => {},
      onWindowOpened: (fn) => {
        openedListeners.add(fn);
        return () => openedListeners.delete(fn);
      },
      intents: {
        onReceive: (fn) => {
          intentListeners.add(fn);
          return () => intentListeners.delete(fn);
        },
      },
      tip: {
        show: vi.fn(async () => undefined),
        info: vi.fn(async () => undefined),
        success: tipSuccess,
        warning: vi.fn(async () => undefined),
        error: tipError,
        failed: vi.fn(async () => undefined),
      },
      message: {
        show: vi.fn(async () => ({ buttonId: "ok" })),
        info: vi.fn(async () => ({ buttonId: "ok" })),
        success: vi.fn(async () => ({ buttonId: "ok" })),
        warning: vi.fn(async () => ({ buttonId: "ok" })),
        error: vi.fn(async () => ({ buttonId: "ok" })),
        failed: vi.fn(async () => ({ buttonId: "ok" })),
        question: messageQuestion,
        confirm: vi.fn(async () => ({ buttonId: "ok" })),
      },
      destroy,
    };

    const receivedIntents: unknown[] = [];
    const receivedEnvelopes: DesktopAppIntentEnvelope[] = [];
    const scope = effectScope();
    const { desktop, intentState, feedback } = scope.run(() => {
      const desktop = useMistyBerryDesktop({ client: fakeClient, destroyOnDispose: true });
      const intentState = useWindowIntent(fakeClient, {
        intentId: "open-item",
        onIntent: (intent) => receivedIntents.push(intent),
        onEnvelope: (env) => receivedEnvelopes.push(env),
      });
      const feedback = useAppFeedback(desktop);
      return { desktop, intentState, feedback };
    })!;

    await desktop.readyPromise;
    await nextTick();

    expect(desktop.isReady.value).toBe(true);
    expect(desktop.isWidget.value).toBe(true);
    expect(desktop.mode.value).toBe("widget");
    expect(desktop.locale.value).toBe("en-US");
    expect(desktop.resolvedTimeZone.value).toBe("UTC");
    expect(receivedIntents).toEqual([
      { intent: "open-service-logs", unitName: "nginx.service" },
    ]);

    // Live window-opened update
    const nextParams = encodeAppIntent({
      intent: "open-service-logs",
      unitName: "caddy.service",
    });
    openedListeners.forEach((fn) => fn(nextParams));
    expect(desktop.params.value).toEqual(nextParams);
    expect(intentState.lastIntent.value).toEqual({
      intent: "open-service-logs",
      unitName: "caddy.service",
    });

    // Filtered package intent envelope
    intentListeners.forEach((fn) => fn({ appId: "demo-app", intent: "ignored" }));
    intentListeners.forEach((fn) =>
      fn({ appId: "demo-app", intent: "open-item", payload: { id: 9 } }),
    );
    expect(receivedEnvelopes).toEqual([
      { appId: "demo-app", intent: "open-item", payload: { id: 9 } },
    ]);

    // Host feedback & notifyError
    await feedback.notifyError(
      new MistyBerryBackendError({ status: 400, code: "BAD_INPUT", message: "Invalid port range" }),
    );
    expect(tipError).toHaveBeenCalledWith("Invalid port range");
    await feedback.notifyError(null, "Custom fallback");
    expect(tipError).toHaveBeenCalledWith("Custom fallback");
    expect(await feedback.message.question("Proceed?")).toBe(true);

    scope.stop();
    expect(openedListeners.size).toBe(0);
    expect(intentListeners.size).toBe(0);
    expect(destroy).toHaveBeenCalledOnce();
  });

  it("hydrates and auto-saves typed storage keys with debounce via useDesktopStorage", async () => {
    const storeMap = new Map<string, StorageValue>([
      ["prefs", { value: { view: "grid", density: 2 }, revision: 3, expiresAt: null }],
    ]);
    const getMock = vi.fn(async (key: string) => storeMap.get(key) ?? null);
    const storage: StorageService = {
      get: (<T>(key: string) => getMock(key) as Promise<StorageValue<T> | null>),
      set: vi.fn(async (key: string, value: unknown) => {
        const revision = (storeMap.get(key)?.revision ?? 0) + 1;
        storeMap.set(key, { value: structuredClone(value), revision, expiresAt: null });
        return { revision };
      }),
      remove: vi.fn(async (key: string) => storeMap.delete(key)),
      list: async () => ({ items: [], cursor: null }),
      batch: async () => undefined,
      clear: async () => storeMap.clear(),
      status: async () => ({
        persistent: false,
        backend: "memory",
        usedBytes: 0,
        quotaBytes: 1024,
      }),
    };

    const scope = effectScope();
    const prefs = scope.run(() =>
      useDesktopStorage(storage, "prefs", { view: "list", density: 1 }, { debounceMs: 100 }),
    )!;

    await prefs.loadPromise;
    expect(prefs.isLoaded.value).toBe(true);
    expect(prefs.state.value).toEqual({ view: "grid", density: 2 });
    expect(prefs.revision.value).toBe(3);

    prefs.state.value.view = "compact";
    await nextTick();
    expect(storage.set).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(100);
    expect(storage.set).toHaveBeenCalledWith(
      "prefs",
      { view: "compact", density: 2 },
      { ttlMs: null },
    );
    expect(prefs.revision.value).toBe(4);

    await prefs.remove();
    expect(prefs.state.value).toEqual({ view: "list", density: 1 });
    expect(prefs.revision.value).toBeNull();
    scope.stop();
  });
});
