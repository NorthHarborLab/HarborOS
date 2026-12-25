/**
 * 零框架依赖 (<8KB) 的 .hpkg 跨源沙箱窗口客户端协议。
 * 支持第三方应用使用 Svelte 5、SolidJS、Vue 或原生 TS 与 Harbor Desktop Shell 安全通信。
 */

import { computeAccentForeground, generateSafeId } from "./safeBrowser";
import { normalizeLocale, type LocaleCode } from "./i18n";

export type ThemeMode = "light" | "dark";
export type GpuProfile = "standard" | "low";

export interface HarborAppContext {
  readonly appId: string;
  readonly instanceId: string;
  readonly locale: LocaleCode;
  readonly theme: ThemeMode;
  readonly accentColor: string;
  readonly timeZoneId: string;
  readonly gpuProfile: GpuProfile;
}

export interface HarborAppRequestInput {
  readonly method: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  readonly path: string;
  readonly body?: unknown;
}

export interface HarborBridgeEnvelope {
  readonly channel: "harbor-os:v1";
  readonly kind: "request" | "response" | "event";
  readonly id?: string;
  readonly method?: string;
  readonly payload?: unknown;
  readonly ok?: boolean;
  readonly error?: { readonly code: string; readonly message: string };
}

/**
 * 将宿主下发的主题、强调色与 GPU 毛玻璃档位同步应用到当前文档根节点。
 */
export function applyHarborDocumentTheme(options: {
  theme: ThemeMode;
  accentColor: string;
  gpuProfile?: GpuProfile;
  locale?: LocaleCode;
}): void {
  if (typeof document === "undefined") {
    return;
  }
  const root = document.documentElement;
  root.dataset.theme = options.theme;
  root.dataset.gpuProfile = options.gpuProfile ?? "standard";
  if (options.locale) {
    root.lang = options.locale;
  }
  root.style.setProperty("--accent", options.accentColor);
  root.style.setProperty("--on-accent", computeAccentForeground(options.accentColor));
}

export interface HarborAppClient {
  ready(): Promise<HarborAppContext>;
  request<TResponse = unknown>(input: HarborAppRequestInput): Promise<TResponse>;
  onContextChanged(listener: (ctx: HarborAppContext) => void): () => void;
  destroy(): void;
}

/**
 * 在 :8081 .hpkg 沙箱 iframe 内创建与 :8080 桌面宿主通信的轻量客户端。
 */
export function createHarborAppClient(hostOrigin: string): HarborAppClient {
  const pending = new Map<
    string,
    { resolve: (val: unknown) => void; reject: (err: Error) => void; timer: ReturnType<typeof setTimeout> }
  >();
  const listeners = new Set<(ctx: HarborAppContext) => void>();
  let currentContext: HarborAppContext | null = null;

  const onMessage = (event: MessageEvent<HarborBridgeEnvelope>) => {
    if (event.origin !== hostOrigin || event.data?.channel !== "harbor-os:v1") {
      return;
    }
    const msg = event.data;
    if (msg.kind === "response" && msg.id) {
      const entry = pending.get(msg.id);
      if (!entry) {
        return;
      }
      pending.delete(msg.id);
      clearTimeout(entry.timer);
      if (msg.ok) {
        entry.resolve(msg.payload);
      } else {
        entry.reject(new Error(msg.error?.message ?? "Harbor IPC error"));
      }
    } else if (msg.kind === "event" && msg.method === "context-changed" && msg.payload) {
      const next = msg.payload as HarborAppContext;
      currentContext = { ...next, locale: normalizeLocale(next.locale) };
      applyHarborDocumentTheme(currentContext);
      for (const fn of listeners) {
        fn(currentContext);
      }
    }
  };

  if (typeof window !== "undefined") {
    window.addEventListener("message", onMessage);
  }

  function sendRpc<T>(method: string, payload?: unknown, timeoutMs = 15000): Promise<T> {
    return new Promise<T>((resolve, reject) => {
      const id = generateSafeId(12);
      const timer = setTimeout(() => {
        pending.delete(id);
        reject(new Error(`Harbor RPC timeout: ${method}`));
      }, timeoutMs);
      pending.set(id, { resolve: resolve as (val: unknown) => void, reject, timer });
      const frame: HarborBridgeEnvelope = {
        channel: "harbor-os:v1",
        kind: "request",
        id,
        method,
        payload,
      };
      window.parent.postMessage(frame, hostOrigin);
    });
  }

  return {
    async ready() {
      if (currentContext) {
        return currentContext;
      }
      const ctx = await sendRpc<HarborAppContext>("app.handshake");
      currentContext = { ...ctx, locale: normalizeLocale(ctx.locale) };
      applyHarborDocumentTheme(currentContext);
      return currentContext;
    },
    request<TResponse = unknown>(input: HarborAppRequestInput) {
      return sendRpc<TResponse>("app.backend.request", input);
    },
    onContextChanged(listener) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    destroy() {
      if (typeof window !== "undefined") {
        window.removeEventListener("message", onMessage);
      }
      for (const [, entry] of pending) {
        clearTimeout(entry.timer);
        entry.reject(new Error("Client disposed"));
      }
      pending.clear();
      listeners.clear();
    },
  };
}
