import {
  DESKTOP_CHANNEL,
  isDesktopEnvelope,
  type DesktopAppBackendResponse,
  type DesktopAppBackendStreamTicketResponse,
  type DesktopContext,
  type DesktopMessageButton,
  type DesktopMessageOptions,
  type DesktopMessageResult,
  type DesktopMethod,
  type DesktopNotificationPage,
  type DesktopNotificationSummary,
  type DesktopProfile,
  type DesktopRequest,
  type DesktopTheme,
  type DesktopTipOptions,
  type StorageValue,
} from "@desktop/contracts";
import { createFallbackUuid } from "@desktop/core/id";
import { encodeDesktopBootstrap } from "@desktop/sdk";
import { applyTheme } from "@desktop/ui/theme";

export const PREVIEW_ACCENT_PRESETS = [
  { id: "blue", color: "#0067C0", zh: "Windows 蓝", en: "Windows Blue" },
  { id: "violet", color: "#7C3AED", zh: "紫罗兰", en: "Violet" },
  { id: "teal", color: "#0F766E", zh: "松石绿", en: "Teal" },
  { id: "rose", color: "#BE185D", zh: "玫瑰红", en: "Rose" },
  { id: "orange", color: "#C2410C", zh: "落日橙", en: "Sunset Orange" },
  { id: "slate", color: "#475569", zh: "石墨灰", en: "Slate Gray" },
] as const;

export interface DesktopPreviewOptions {
  /** Must be the bundler's development flag; never enable this in deployed applications. */
  enabled: boolean;
  appId: string;
  appName?: string;
  permissions?: readonly string[];
  theme?: "light" | "dark";
  accentColor?: string;
  locale?: "zh-CN" | "en-US";
  timeZone?: string;
  mode?: "window" | "widget";
  toolbarCollapsed?: boolean;
  handlers?: Partial<Record<DesktopMethod, (params: unknown) => unknown | Promise<unknown>>>;
}

export interface DesktopPreviewHost {
  readonly context: DesktopContext;
  setTheme(next: Partial<DesktopTheme>): void;
  setLocale(locale: "zh-CN" | "en-US"): void;
  setMode(mode: "window" | "widget"): void;
  dispose(restoreLocation?: boolean): void;
}

/** An explicit local host for module developers; it performs no authentication or external backend requests. */
export function startDesktopPreview(options: DesktopPreviewOptions): DesktopPreviewHost {
  if (!options.enabled)
    throw new Error("Desktop preview must be explicitly enabled in development");
  if (window.parent !== window)
    throw new Error("Desktop preview cannot replace an existing iframe host");
  if (!options.appId.trim()) throw new Error("Desktop preview requires an application id");
  if (document.querySelector("[data-desktop-preview]"))
    throw new Error("Desktop preview is already running");

  const stateKey = "__mistyberryDesktopPreview";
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

  const initialMode = options.mode ?? "window";
  const context: DesktopContext = {
    mode: initialMode,
    ...(initialMode === "widget"
      ? {
          widget: {
            id: "preview-widget",
            mode: "widget",
            columns: 2,
            rows: 2,
            width: 320,
            height: 200,
          },
        }
      : {}),
    accountId: "preview-user",
    environmentId: "local-preview",
    appId: options.appId,
    instanceId: createFallbackUuid(),
    sessionId: createFallbackUuid(),
    generation: 1,
    locale: options.locale ?? "zh-CN",
    timeZone: options.timeZone ?? "Asia/Shanghai",
    theme: options.theme ?? "light",
    accentColor: options.accentColor ?? "#0067C0",
  };

  if (typeof document !== "undefined" && document.documentElement?.style) {
    applyTheme({
      mode: context.theme ?? "light",
      accentColor: context.accentColor ?? "#0067C0",
    });
  }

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

  let disposed = false;
  let toolbarCollapsed = options.toolbarCollapsed ?? false;
  let clipboardBuffer = "";

  const isEn = () => context.locale === "en-US";
  const statusText = () =>
    isEn()
      ? `Local Dev Preview · ${options.appName ?? options.appId} · Ephemeral data (未连接后台)`
      : `本地开发预览 · ${options.appName ?? options.appId} · 数据为临时数据，未连接后台`;

  const emitHostEvent = (event: string, payload?: unknown) => {
    if (disposed) return;
    window.postMessage(
      {
        channel: DESKTOP_CHANNEL,
        kind: "event",
        instanceId: context.instanceId,
        sessionId: context.sessionId,
        generation: context.generation,
        event,
        payload,
      },
      location.origin,
    );
  };

  const banner = document.createElement("div");
  banner.dataset.desktopPreview = "true";
  banner.setAttribute("role", "status");

  const supportsRichDom =
    typeof banner.append === "function" &&
    typeof banner.addEventListener === "function" &&
    Boolean(document.documentElement?.style);

  let tipStack: HTMLDivElement | undefined;
  let activeModalCleanup: (() => void) | undefined;
  const tipTimers = new Set<ReturnType<typeof setTimeout>>();

  let renderToolbar = () => {
    banner.textContent = statusText();
  };

  if (!supportsRichDom) {
    banner.textContent = statusText();
    Object.assign(banner.style, {
      position: "fixed",
      left: "50%",
      bottom: "8px",
      transform: "translateX(-50%)",
      zIndex: "2147483647",
      padding: "4px 12px",
      borderRadius: "6px",
      color: "var(--text-strong)",
      background: "var(--surface-elevated)",
      border: "1px solid var(--border-strong)",
      font: "12px var(--font-sans)",
    });
  } else {
    Object.assign(banner.style, {
      position: "fixed",
      right: "12px",
      bottom: "12px",
      zIndex: "2147483646",
      display: "flex",
      flexDirection: "column",
      gap: "8px",
      maxWidth: "min(460px, calc(100vw - 24px))",
      padding: "8px 10px",
      borderRadius: "8px",
      color: "var(--text)",
      background: "var(--surface-elevated)",
      border: "1px solid var(--border-strong)",
      boxShadow: "var(--shadow-elevated)",
      font: "12px/1.4 var(--font-sans)",
    });

    const makeBtn = (label: string, active = false) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.textContent = label;
      Object.assign(btn.style, {
        minHeight: "26px",
        padding: "0 8px",
        borderRadius: "4px",
        border: active ? "1px solid var(--accent)" : "1px solid var(--border-strong)",
        background: active ? "var(--accent-soft)" : "var(--control)",
        color: active ? "var(--text-strong)" : "var(--text)",
        font: "12px/1 var(--font-sans)",
        fontWeight: active ? "600" : "400",
        cursor: "pointer",
      });
      return btn;
    };

    renderToolbar = () => {
      while (banner.firstChild) banner.removeChild(banner.firstChild);

      const header = document.createElement("div");
      Object.assign(header.style, {
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        gap: "8px",
      });

      const summary = document.createElement("span");
      summary.textContent = statusText();
      Object.assign(summary.style, {
        fontWeight: "600",
        color: "var(--text-strong)",
        overflow: "hidden",
        textOverflow: "ellipsis",
        whiteSpace: "nowrap",
      });

      const collapseBtn = makeBtn(
        toolbarCollapsed
          ? isEn()
            ? "Debug ▲"
            : "调试 ▲"
          : isEn()
            ? "Collapse ▼"
            : "收起 ▼",
      );
      collapseBtn.setAttribute(
        "aria-label",
        toolbarCollapsed
          ? isEn()
            ? "Expand preview toolbar"
            : "展开预览调试栏"
          : isEn()
            ? "Collapse preview toolbar"
            : "收起预览调试栏",
      );
      collapseBtn.setAttribute("aria-expanded", String(!toolbarCollapsed));
      collapseBtn.addEventListener("click", () => {
        toolbarCollapsed = !toolbarCollapsed;
        renderToolbar();
      });

      header.append(summary, collapseBtn);
      banner.append(header);

      if (toolbarCollapsed) return;

      const controls = document.createElement("div");
      Object.assign(controls.style, {
        display: "flex",
        flexWrap: "wrap",
        alignItems: "center",
        gap: "6px",
        paddingTop: "4px",
        borderTop: "1px solid var(--border)",
      });

      const lightBtn = makeBtn(isEn() ? "Light" : "浅色", context.theme === "light");
      lightBtn.addEventListener("click", () => setTheme({ mode: "light" }));
      const darkBtn = makeBtn(isEn() ? "Dark" : "暗色", context.theme === "dark");
      darkBtn.addEventListener("click", () => setTheme({ mode: "dark" }));

      const zhBtn = makeBtn("中文", context.locale !== "en-US");
      zhBtn.addEventListener("click", () => setLocale("zh-CN"));
      const enBtn = makeBtn("EN", context.locale === "en-US");
      enBtn.addEventListener("click", () => setLocale("en-US"));

      const winBtn = makeBtn(
        isEn() ? "Window" : "窗口",
        (context.mode ?? "window") === "window",
      );
      winBtn.addEventListener("click", () => setMode("window"));
      const widgetBtn = makeBtn(
        isEn() ? "Widget" : "小组件",
        context.mode === "widget",
      );
      widgetBtn.addEventListener("click", () => setMode("widget"));

      controls.append(lightBtn, darkBtn, zhBtn, enBtn, winBtn, widgetBtn);

      const swatches = document.createElement("div");
      Object.assign(swatches.style, {
        display: "flex",
        alignItems: "center",
        gap: "6px",
        width: "100%",
      });
      const swatchLabel = document.createElement("span");
      swatchLabel.textContent = isEn() ? "Accent:" : "强调色:";
      swatchLabel.style.color = "var(--text-muted)";
      swatches.append(swatchLabel);

      for (const preset of PREVIEW_ACCENT_PRESETS) {
        const swatch = document.createElement("button");
        swatch.type = "button";
        const isCurrent =
          (context.accentColor ?? "#0067C0").toLowerCase() === preset.color.toLowerCase();
        const title = isEn() ? preset.en : preset.zh;
        swatch.setAttribute("aria-label", `${title} (${preset.color})`);
        swatch.setAttribute("title", `${title} (${preset.color})`);
        swatch.setAttribute("aria-pressed", String(isCurrent));
        Object.assign(swatch.style, {
          width: "20px",
          height: "20px",
          padding: "0",
          borderRadius: "4px",
          border: isCurrent ? "2px solid var(--text-strong)" : "1px solid var(--border-strong)",
          background: preset.color,
          cursor: "pointer",
        });
        swatch.addEventListener("click", () => setTheme({ accentColor: preset.color }));
        swatches.append(swatch);
      }

      banner.append(controls, swatches);
    };

    renderToolbar();
  }

  document.body.append(banner);

  function setTheme(next: Partial<DesktopTheme>) {
    if (disposed) return;
    if (next.mode === "light" || next.mode === "dark") {
      context.theme = next.mode;
    }
    if (next.accentColor && /^#[0-9a-f]{6}$/i.test(next.accentColor)) {
      context.accentColor = next.accentColor;
    }
    const payload: DesktopTheme = {
      mode: context.theme ?? "light",
      accentColor: context.accentColor ?? "#0067C0",
    };
    if (typeof document !== "undefined" && document.documentElement?.style) {
      applyTheme(payload);
    }
    renderToolbar();
    emitHostEvent("theme-changed", payload);
  }

  function setLocale(nextLocale: "zh-CN" | "en-US") {
    if (disposed) return;
    context.locale = nextLocale;
    renderToolbar();
    emitHostEvent("locale-changed", { locale: nextLocale });
  }

  function setMode(nextMode: "window" | "widget") {
    if (disposed) return;
    context.mode = nextMode;
    if (nextMode === "widget") {
      context.widget = {
        id: "preview-widget",
        mode: "widget",
        columns: 2,
        rows: 2,
        width: 320,
        height: 200,
      };
      emitHostEvent("widget-resize", {
        columns: 2,
        rows: 2,
        width: 320,
        height: 200,
      });
    } else {
      delete context.widget;
    }
    renderToolbar();
    emitHostEvent("visibility", { visible: true });
  }

  const showPreviewTip = (raw: unknown): void => {
    const input = (raw ?? {}) as Partial<DesktopTipOptions>;
    const content = typeof input.content === "string" ? input.content : "";
    const type = input.type ?? "info";
    if (!supportsRichDom) return;
    if (!tipStack) {
      tipStack = document.createElement("div");
      tipStack.dataset.desktopPreviewTips = "true";
      Object.assign(tipStack.style, {
        position: "fixed",
        top: "16px",
        right: "16px",
        zIndex: "2147483647",
        display: "flex",
        flexDirection: "column",
        gap: "8px",
        width: "min(380px, calc(100vw - 32px))",
        pointerEvents: "none",
      });
      document.body.append(tipStack);
    }
    const card = document.createElement("div");
    card.setAttribute("role", type === "error" || type === "failed" ? "alert" : "status");
    const borderToken =
      type === "error" || type === "failed"
        ? "var(--danger)"
        : type === "success"
          ? "var(--success)"
          : type === "warning"
            ? "var(--warning)"
            : "var(--accent)";
    Object.assign(card.style, {
      display: "flex",
      alignItems: "center",
      justifyContent: "space-between",
      gap: "10px",
      padding: "10px 12px",
      borderRadius: "8px",
      background: "var(--surface-elevated)",
      color: "var(--text)",
      border: "1px solid var(--border-strong)",
      borderLeft: `3px solid ${borderToken}`,
      boxShadow: "var(--shadow-soft)",
      font: "13px/1.45 var(--font-sans)",
      pointerEvents: "auto",
    });
    const text = document.createElement("span");
    text.textContent = content;
    text.style.overflowWrap = "anywhere";
    const closeBtn = document.createElement("button");
    closeBtn.type = "button";
    closeBtn.textContent = "×";
    closeBtn.setAttribute("aria-label", isEn() ? "Dismiss tip" : "关闭提示");
    Object.assign(closeBtn.style, {
      width: "24px",
      height: "24px",
      border: "0",
      borderRadius: "4px",
      background: "transparent",
      color: "var(--text-muted)",
      cursor: "pointer",
      font: "16px/1 var(--font-sans)",
    });
    const durationMs =
      typeof input.durationMs === "number" && input.durationMs > 0 ? input.durationMs : 4_000;
    const removeCard = () => {
      clearTimeout(timer);
      tipTimers.delete(timer);
      card.remove();
    };
    const timer = setTimeout(removeCard, durationMs);
    tipTimers.add(timer);
    closeBtn.addEventListener("click", removeCard);
    card.append(text, closeBtn);
    tipStack.append(card);
  };

  const showPreviewMessage = (raw: unknown): Promise<DesktopMessageResult> => {
    const input = (raw ?? {}) as Partial<DesktopMessageOptions>;
    const type = input.type ?? "info";
    const defaultButtons: DesktopMessageButton[] =
      type === "question"
        ? [
            { id: "cancel", label: isEn() ? "Cancel" : "取消", variant: "secondary" },
            { id: "confirm", label: isEn() ? "Confirm" : "确认", variant: "primary" },
          ]
        : [{ id: "ok", label: isEn() ? "OK" : "知道了", variant: "primary" }];
    const buttons = input.buttons?.length ? input.buttons : defaultButtons;

    if (!supportsRichDom) {
      const preferred =
        type === "question"
          ? "confirm"
          : (buttons[buttons.length - 1]?.id ?? buttons[0]?.id ?? "ok");
      return Promise.resolve({ buttonId: preferred });
    }

    activeModalCleanup?.();
    return new Promise<DesktopMessageResult>((resolve) => {
      const backdrop = document.createElement("div");
      backdrop.dataset.desktopPreviewDialog = "true";
      Object.assign(backdrop.style, {
        position: "fixed",
        inset: "0",
        zIndex: "2147483647",
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        padding: "16px",
        background: "var(--backdrop)",
      });

      const modal = document.createElement("div");
      modal.setAttribute("role", "alertdialog");
      modal.setAttribute("aria-modal", "true");
      Object.assign(modal.style, {
        width: "min(440px, calc(100vw - 32px))",
        borderRadius: "8px",
        background: "var(--surface-elevated)",
        color: "var(--text)",
        border: "1px solid var(--border-strong)",
        boxShadow: "var(--shadow-elevated)",
        font: "14px/1.5 var(--font-sans)",
        overflow: "hidden",
      });

      const header = document.createElement("div");
      header.textContent =
        input.title?.trim() ||
        (type === "question"
          ? isEn()
            ? "Confirm"
            : "请确认"
          : isEn()
            ? "Notice"
            : "提示");
      Object.assign(header.style, {
        padding: "12px 16px",
        fontWeight: "600",
        color: "var(--text-strong)",
        background: "var(--surface-muted)",
        borderBottom: "1px solid var(--border)",
      });

      const body = document.createElement("div");
      body.textContent = typeof input.content === "string" ? input.content : "";
      Object.assign(body.style, {
        padding: "18px 16px 20px",
        whiteSpace: "pre-wrap",
        overflowWrap: "anywhere",
      });

      const footer = document.createElement("div");
      Object.assign(footer.style, {
        display: "flex",
        justifyContent: "flex-end",
        gap: "8px",
        padding: "12px 16px",
        background: "var(--surface-muted)",
        borderTop: "1px solid var(--border)",
      });

      let settled = false;
      const finish = (buttonId: string | null) => {
        if (settled) return;
        settled = true;
        window.removeEventListener("keydown", onKeydown);
        backdrop.remove();
        if (activeModalCleanup === cleanup) activeModalCleanup = undefined;
        resolve({ buttonId });
      };
      const cleanup = () => finish(null);
      const onKeydown = (ev: KeyboardEvent) => {
        if (ev.key === "Escape") {
          ev.preventDefault();
          finish(null);
        }
      };
      window.addEventListener("keydown", onKeydown);
      activeModalCleanup = cleanup;

      for (const btnDef of buttons) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.textContent = btnDef.label;
        const isPrimary = btnDef.variant === "primary";
        const isDanger = btnDef.variant === "danger";
        Object.assign(btn.style, {
          minHeight: "32px",
          padding: "0 14px",
          borderRadius: "4px",
          border: isPrimary
            ? "1px solid var(--accent)"
            : isDanger
              ? "1px solid var(--danger-solid)"
              : "1px solid var(--border-strong)",
          background: isPrimary
            ? "var(--accent)"
            : isDanger
              ? "var(--danger-solid)"
              : "var(--control)",
          color: isPrimary
            ? "var(--on-accent)"
            : isDanger
              ? "var(--on-danger)"
              : "var(--text)",
          font: "13px/1 var(--font-sans)",
          cursor: "pointer",
        });
        btn.addEventListener("click", () => finish(btnDef.id));
        footer.append(btn);
      }

      modal.append(header, body, footer);
      backdrop.append(modal);
      document.body.append(backdrop);
    });
  };

  const values = new Map<string, StorageValue>();
  const permissions = new Set(options.permissions ?? []);
  const quotaBytes = 1024 * 1024;
  let revision = 0;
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
      settingsButton.textContent = isEn() ? "Settings" : "设置";
      settingsButton.setAttribute("aria-label", isEn() ? "Settings" : "设置");
      Object.assign(settingsButton.style, {
        position: "fixed",
        top: "8px",
        right: "8px",
        zIndex: "2147483647",
        minHeight: "30px",
        padding: "0 12px",
        borderRadius: "4px",
        border: "1px solid var(--border-strong)",
        background: "var(--surface-elevated)",
        color: "var(--text-strong)",
        font: "12px var(--font-sans)",
        cursor: "pointer",
      });
      settingsButton.addEventListener("click", () => {
        emitHostEvent("window-settings");
      });
      document.body.append(settingsButton);
    }
    const fallbackLabel = isEn() ? "Settings" : "设置";
    const label =
      typeof params.label === "string" && params.label.trim() ? params.label : fallbackLabel;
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

  const emptyNotificationSummary: DesktopNotificationSummary = {
    cursor: "preview-0",
    inboxUnreadCount: 0,
    modules: [],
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
        return {
          mode: context.theme ?? "light",
          accentColor: context.accentColor ?? "#0067C0",
        };
      case "timezone.get":
        return context.timeZone ?? "Asia/Shanghai";
      case "locale.get":
        return context.locale ?? "zh-CN";
      case "permissions.can":
        return permissions.has(String(params.permission));
      case "permissions.snapshot":
        return context.permissionSnapshot;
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
          displayName: isEn() ? "Local Preview User" : "本地预览用户",
          email: null,
          hasAvatar: false,
        } satisfies DesktopProfile;
      case "profile.canEdit":
        return false;
      case "clipboard.readText":
        return clipboardBuffer;
      case "clipboard.writeText":
        clipboardBuffer = typeof params.text === "string" ? params.text : "";
        return;
      case "dialogs.openFile":
      case "dialogs.selectDirectory":
      case "dialogs.saveFile":
      case "dialogs.pickSecret":
        return null;
      case "dialogs.openFiles":
        return [];
      case "notifications.list":
        return {
          items: [],
          nextCursor: null,
          summary: emptyNotificationSummary,
        } satisfies DesktopNotificationPage;
      case "notifications.markRead":
        return emptyNotificationSummary;
      case "badge.get":
      case "badge.refresh":
        return { cursor: "preview-0", unreadCount: 0 };
      case "feedback.tip":
        showPreviewTip(params);
        return;
      case "feedback.message":
        return showPreviewMessage(params);
      case "appBackend.request": {
        const responseType = params.responseType === "bytes" ? "bytes" : "text";
        return {
          status: 200,
          headers: {
            "content-type":
              responseType === "bytes" ? "application/octet-stream" : "application/json",
            "x-mistyberry-preview": "1",
          },
          bodyText: responseType === "bytes" ? "" : "{}",
          ...(responseType === "bytes" ? { bodyBytes: new Uint8Array(0) } : {}),
        } satisfies DesktopAppBackendResponse;
      }
      case "appBackend.createStreamTicket": {
        const rawPath = typeof params.path === "string" ? params.path : "/";
        const relPath = rawPath.startsWith("/") ? rawPath : `/${rawPath}`;
        const direct = new URL(`/api/apps/${encodeURIComponent(options.appId)}${relPath}`, location.origin);
        const ws = new URL(direct.href);
        ws.protocol = direct.protocol === "https:" ? "wss:" : "ws:";
        return {
          ticket: "preview-ticket",
          directUrl: direct.href,
          wsUrl: ws.href,
          expiresAtMs: Date.now() + 60_000,
        } satisfies DesktopAppBackendStreamTicketResponse;
      }
      case "intents.list":
      case "fileHandlers.list":
      case "widgets.list":
      case "reminders.list":
        return [];
      case "intents.send":
      case "fileHandlers.openWith":
      case "widgets.openApp":
      case "widgets.openPopover":
      case "widgets.closePopover":
      case "commands.register":
      case "commands.unregister":
      case "commands.open":
      case "dataLinks.publish":
      case "dataLinks.registerGrid":
      case "dataLinks.pendingGrid":
      case "dataLinks.unregisterGrid":
        return;
      case "widgets.add":
      case "widgets.remove":
        return false;
      case "window.setTitle":
        document.title = `${String(params.title)} · ${isEn() ? "Local Dev Preview" : "本地开发预览"}`;
        return;
      case "window.setDirty":
      case "window.focus":
      case "window.open":
      case "window.snap":
        return;
      case "window.setSettings":
        updateSettingsButton(params);
        return;
      case "window.close":
        if (!supportsRichDom) {
          banner.textContent = "模块已请求关闭 · 本地开发预览";
        } else {
          showPreviewTip({
            type: "info",
            content: isEn()
              ? "Module requested window.close() in local preview"
              : "模块已请求关闭 · 本地开发预览",
          });
        }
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
    for (const timer of tipTimers) clearTimeout(timer);
    tipTimers.clear();
    activeModalCleanup?.();
    activeModalCleanup = undefined;
    tipStack?.remove();
    tipStack = undefined;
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

  const pageHidden = (event: PageTransitionEvent) => {
    if (!event.persisted) dispose(false);
  };
  window.addEventListener("pagehide", pageHidden);

  return {
    context,
    setTheme,
    setLocale,
    setMode,
    dispose,
  };
}
