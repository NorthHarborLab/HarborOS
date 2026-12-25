import {
  DESKTOP_CHANNEL,
  isDesktopEnvelope,
  type DesktopContext,
  type DesktopMethod,
  type DesktopRequest,
  type DesktopProfile,
  type StorageValue,
} from "@desktop/contracts";
import { encodeDesktopBootstrap } from "@desktop/sdk";

export interface DesktopPreviewOptions {
  /** Must be the bundler's development flag; never enable this in deployed applications. */
  enabled: boolean;
  appId: string;
  appName?: string;
  permissions?: readonly string[];
  handlers?: Partial<Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>>;
}

/** An explicit local host for module developers; it performs no authentication or HTTP requests. */
export function startDesktopPreview(options: DesktopPreviewOptions) {
  if (!options.enabled)
    throw new Error("Desktop preview must be explicitly enabled in development");
  if (window.parent !== window)
    throw new Error("Desktop preview cannot replace an existing iframe host");
  if (!options.appId.trim()) throw new Error("Desktop preview requires an application id");
  if (document.querySelector("[data-desktop-preview]"))
    throw new Error("Desktop preview is already running");
  const stateKey = "__harborDesktopPreview";
  const state: unknown = history.state;
  const stateRecord = state && typeof state === "object" ? (state as Record<string, unknown>) : {};
  const marker = stateRecord[stateKey] as
    | {
        version?: number;
        appId?: string;
        location?: string;
        bootstrap?: string;
        originalHash?: string;
        originalState?: unknown;
      }
    | undefined;
  const existingBootstrap = new URLSearchParams(location.hash.replace(/^#/, "")).get("desktop");
  let originalHash = location.hash;
  let originalState = state;
  if (existingBootstrap !== null) {
    if (
      marker?.version !== 1 ||
      marker.appId !== options.appId ||
      marker.location !== `${location.origin}${location.pathname}${location.search}` ||
      marker.bootstrap !== existingBootstrap ||
      typeof marker.originalHash !== "string" ||
      new URLSearchParams(marker.originalHash.replace(/^#/, "")).has("desktop")
    )
      throw new Error("Desktop preview cannot replace an existing desktop bootstrap");
    originalHash = marker.originalHash;
    originalState = marker.originalState;
  }
  const makeUuid = (): string => {
    if (typeof globalThis.crypto?.randomUUID === "function") return globalThis.crypto.randomUUID();
    const bytes = new Uint8Array(16);
    if (typeof globalThis.crypto?.getRandomValues === "function") {
      globalThis.crypto.getRandomValues(bytes);
    } else {
      for (let i = 0; i < 16; i += 1) bytes[i] = Math.floor(Math.random() * 256);
    }
    bytes[6] = (bytes[6]! & 0x0f) | 0x40;
    bytes[8] = (bytes[8]! & 0x3f) | 0x80;
    const h = Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
    return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20, 32)}`;
  };
  const context: DesktopContext = {
    accountId: "preview-user",
    environmentId: "local-preview",
    appId: options.appId,
    instanceId: makeUuid(),
    sessionId: makeUuid(),
    generation: 1,
    locale: "zh-CN",
    timeZone: "Asia/Shanghai",
    theme: "light",
    accentColor: "#2674df",
  };
  const fragment = new URLSearchParams(originalHash.replace(/^#/, ""));
  fragment.set("desktop", encodeDesktopBootstrap({ ...context, hostOrigin: location.origin }));
  history.replaceState(
    {
      ...stateRecord,
      [stateKey]: {
        version: 1,
        appId: options.appId,
        location: `${location.origin}${location.pathname}${location.search}`,
        bootstrap: fragment.get("desktop"),
        originalHash,
        originalState,
      },
    },
    "",
    `${location.pathname}${location.search}#${fragment}`,
  );
  const banner = document.createElement("div");
  banner.dataset.desktopPreview = "true";
  banner.setAttribute("role", "status");
  banner.textContent = `本地开发预览 · ${options.appName ?? options.appId} · 数据为临时数据，未连接后台`;
  Object.assign(banner.style, {
    position: "fixed",
    left: "50%",
    bottom: "4px",
    transform: "translateX(-50%)",
    zIndex: "2147483647",
    padding: "4px 12px",
    borderRadius: "4px",
    color: "#fff",
    background: "#754b12",
    font: "12px sans-serif",
    pointerEvents: "none",
  });
  document.body.append(banner);
  const values = new Map<string, StorageValue>();
  const permissions = new Set(options.permissions ?? []);
  const quotaBytes = 1024 * 1024;
  let revision = 0;
  let disposed = false;
  let settingsButton: HTMLButtonElement | undefined;
  const removeSettingsButton = () => {
    settingsButton?.remove();
    settingsButton = undefined;
  };
  const updateSettingsButton = (params: Record<string, unknown>) => {
    if (params.enabled !== true) {
      removeSettingsButton();
      return;
    }
    if (!settingsButton) {
      const candidate = document.createElement("button");
      if (typeof candidate.addEventListener !== "function") return;
      settingsButton = candidate;
      settingsButton.type = "button";
      settingsButton.dataset.desktopPreviewSettings = "true";
      settingsButton.textContent = "设置";
      settingsButton.setAttribute("aria-label", "设置");
      Object.assign(settingsButton.style, {
        position: "fixed",
        top: "8px",
        right: "8px",
        zIndex: "2147483647",
        minHeight: "30px",
        padding: "0 12px",
        borderRadius: "4px",
        border: "1px solid var(--border-strong, #ccc)",
        background: "var(--surface-elevated, #fff)",
        color: "var(--text-strong, #1b1b1b)",
        font: "12px var(--font-sans, sans-serif)",
        cursor: "pointer",
      });
      settingsButton.addEventListener("click", () => {
        if (disposed) return;
        window.postMessage(
          {
            channel: DESKTOP_CHANNEL,
            kind: "event",
            instanceId: context.instanceId,
            sessionId: context.sessionId,
            generation: context.generation,
            event: "window-settings",
          },
          location.origin,
        );
      });
      document.body.append(settingsButton);
    }
    const label = typeof params.label === "string" && params.label.trim() ? params.label : "设置";
    settingsButton.setAttribute("title", label);
    settingsButton.setAttribute("aria-pressed", String(params.active === true));
  };
  const storage = (method: DesktopMethod, raw: unknown) => {
    const input = (raw ?? {}) as {
      key?: string;
      value?: unknown;
      options?: {
        prefix?: string;
        cursor?: string;
        limit?: number;
        ttlMs?: number | null;
        expectedRevision?: number | null;
      };
      operations?: {
        type: "set" | "remove";
        key: string;
        value?: unknown;
        ttlMs?: number | null;
        expectedRevision?: number | null;
      }[];
    };
    for (const [key, value] of values)
      if (value.expiresAt !== null && value.expiresAt <= Date.now()) values.delete(key);
    if (method === "storage.get") return structuredClone(values.get(input.key ?? "") ?? null);
    if (method === "storage.clear") {
      values.clear();
      return;
    }
    if (method === "storage.status")
      return {
        persistent: false,
        backend: "memory",
        usedBytes: new TextEncoder().encode(JSON.stringify([...values])).length,
        quotaBytes,
        reason: "Local development preview",
      };
    if (method === "storage.list") {
      const entries = [...values]
        .sort(([left], [right]) => left.localeCompare(right))
        .filter(
          ([key]) =>
            key.startsWith(input.options?.prefix ?? "") &&
            (!input.options?.cursor || key > input.options.cursor),
        );
      const limit = Math.max(1, Math.min(1000, input.options?.limit ?? 100));
      const page = entries.slice(0, limit);
      return {
        items: page.map(([key, value]) => ({ key, ...structuredClone(value) })),
        cursor: entries.length > limit ? (page.at(-1)?.[0] ?? null) : null,
      };
    }
    const operations =
      method === "storage.batch"
        ? (input.operations ?? [])
        : [
            {
              type: method === "storage.remove" ? "remove" : "set",
              key: input.key ?? "",
              value: input.value,
              ...input.options,
            },
          ];
    const draft = new Map(values);
    let removed = false;
    for (const operation of operations) {
      if (!operation.key || operation.key.length > 500)
        throw new Error("Invalid preview storage key");
      const previous = draft.get(operation.key);
      if (
        operation.expectedRevision !== undefined &&
        operation.expectedRevision !== (previous?.revision ?? null)
      )
        throw Object.assign(new Error("Preview storage revision conflict"), {
          code: "CONFLICT",
          status: 409,
        });
      if (operation.type === "remove") removed = draft.delete(operation.key);
      else
        draft.set(operation.key, {
          value: structuredClone(operation.value),
          revision: ++revision,
          expiresAt: operation.ttlMs == null ? null : Date.now() + operation.ttlMs,
        });
    }
    if (new TextEncoder().encode(JSON.stringify([...draft])).length > quotaBytes)
      throw new Error("Preview storage quota exceeded");
    values.clear();
    for (const [key, value] of draft) values.set(key, value);
    return method === "storage.batch"
      ? undefined
      : method === "storage.remove"
        ? removed
        : { revision };
  };
  const dispatch = (request: DesktopRequest) => {
    const handler = options.handlers?.[request.method];
    if (handler) return handler(request.params);
    const params = (request.params ?? {}) as Record<string, unknown>;
    if (request.method.startsWith("storage.")) return storage(request.method, request.params);
    switch (request.method) {
      case "ready":
        return context;
      case "theme.get":
        return { mode: context.theme, accentColor: context.accentColor };
      case "timezone.get":
        return context.timeZone ?? "Asia/Shanghai";
      case "permissions.can":
        return permissions.has(String(params.permission));
      case "permissions.exportFields":
        return [];
      case "resourceQueries.schema":
        return null;
      case "resourceQueries.optionSources":
        return [];
      case "profile.get":
        return {
          id: context.accountId,
          username: "preview",
          displayName: "本地预览用户",
          email: null,
          hasAvatar: false,
        } satisfies DesktopProfile;
      case "profile.canEdit":
        return false;
      case "window.setTitle":
        document.title = `${String(params.title)} · 本地开发预览`;
        return;
      case "window.setDirty":
      case "window.focus":
      case "window.open":
        return;
      case "window.setSettings":
        updateSettingsButton(params);
        return;
      case "window.close":
        banner.textContent = "模块已请求关闭 · 本地开发预览";
        return;
      default:
        throw Object.assign(new Error(`本地预览未配置 ${request.method}；请提供显式业务 fixture`), {
          code: "PREVIEW_NOT_CONFIGURED",
        });
    }
  };
  const receive = async (event: MessageEvent) => {
    if (
      disposed ||
      event.source !== window ||
      event.origin !== location.origin ||
      !isDesktopEnvelope(event.data) ||
      event.data.kind !== "request"
    )
      return;
    const request = event.data;
    if (
      request.instanceId !== context.instanceId ||
      request.sessionId !== context.sessionId ||
      request.generation !== context.generation
    )
      return;
    const envelope = {
      channel: DESKTOP_CHANNEL,
      kind: "response",
      instanceId: context.instanceId,
      sessionId: context.sessionId,
      generation: context.generation,
      requestId: request.requestId,
    };
    try {
      const result = await dispatch(request);
      if (!disposed) window.postMessage({ ...envelope, ok: true, result }, location.origin);
    } catch (error) {
      const failure = error as { code?: string; message?: string; status?: number };
      if (!disposed)
        window.postMessage(
          {
            ...envelope,
            ok: false,
            error: {
              code: failure.code ?? "PREVIEW_ERROR",
              message: failure.message ?? "Preview request failed",
              status: failure.status,
            },
          },
          location.origin,
        );
    }
  };
  const listener = (event: MessageEvent) => {
    void receive(event);
  };
  window.addEventListener("message", listener);
  const dispose = (restoreLocation = true) => {
    if (disposed) return;
    disposed = true;
    window.removeEventListener("message", listener);
    window.removeEventListener("pagehide", pageHidden);
    values.clear();
    removeSettingsButton();
    banner.remove();
    if (
      restoreLocation &&
      new URLSearchParams(location.hash.replace(/^#/, "")).get("desktop") ===
        fragment.get("desktop")
    )
      history.replaceState(
        originalState,
        "",
        `${location.pathname}${location.search}${originalHash}`,
      );
  };
  // A reload snapshots the URL before pagehide. Keep its matching history marker until
  // the next document starts; HMR/manual disposal instead restores the original URL.
  const pageHidden = (event: PageTransitionEvent) => {
    if (!event.persisted) dispose(false);
  };
  window.addEventListener("pagehide", pageHidden);
  return { context, dispose };
}
