import type {
  DesktopAppBackendStreamTicketRequest,
  DesktopAppBackendStreamTicketResponse,
  DesktopAppIntentEnvelope,
  DesktopClipboard,
  DesktopOpenParams,
} from "@desktop/contracts";
import { request } from "../auth/api";

export async function createStreamTicket(
  appId: string,
  input: DesktopAppBackendStreamTicketRequest,
  signal: AbortSignal,
  origin = location.origin,
): Promise<DesktopAppBackendStreamTicketResponse> {
  const rawPath = input.path.startsWith("/") ? input.path : "/" + input.path;
  if (rawPath.includes("#")) throw new Error("invalid_backend_path");
  const queryIndex = rawPath.indexOf("?");
  const path = queryIndex >= 0 ? rawPath.slice(0, queryIndex) || "/" : rawPath;
  if (path.includes("..") || path.includes("\\") || path.startsWith("//") || path.includes("%"))
    throw new Error("invalid_backend_path");
  const root = "/api/apps/" + encodeURIComponent(appId);
  const target = new URL(root + path, origin);
  if (!target.pathname.startsWith(root + "/")) throw new Error("invalid_backend_path");

  let query = input.query;
  if (queryIndex >= 0) {
    const merged: Record<string, string | number | boolean | null | undefined> = {};
    for (const [key, value] of new URLSearchParams(rawPath.slice(queryIndex + 1))) {
      if (key.toLowerCase() !== "__mistyberry_ticket") merged[key] = value;
    }
    for (const [key, value] of Object.entries(input.query ?? {})) {
      if (key.toLowerCase() !== "__mistyberry_ticket") merged[key] = value;
    }
    query = Object.keys(merged).length > 0 ? merged : undefined;
  }

  const payload: DesktopAppBackendStreamTicketRequest = {
    ...input,
    path,
    ...(query !== undefined ? { query } : {}),
  };
  if (query === undefined) delete payload.query;

  const ticket = await request<{
    ticket: string;
    expiresAtMs: number;
    directUrl?: string;
    wsUrl?: string;
  }>(root + "/_stream-ticket", {
    method: "POST",
    body: JSON.stringify(payload),
    signal,
  });
  // The kernel may return only the opaque ticket, leaving URL construction to the host.
  for (const [key, value] of Object.entries(query ?? {})) {
    if (value != null && key.toLowerCase() !== "__mistyberry_ticket") {
      target.searchParams.set(key, String(value));
    }
  }
  target.searchParams.set("__mistyberry_ticket", ticket.ticket);
  const direct = new URL(ticket.directUrl ?? target.href, origin);
  const ws = new URL(ticket.wsUrl || direct.href, origin);
  if (
    !ticket.ticket ||
    direct.origin !== origin ||
    ws.host !== direct.host ||
    !["http:", "https:", "ws:", "wss:"].includes(ws.protocol)
  )
    throw new Error("invalid_stream_ticket");
  ws.protocol = direct.protocol === "https:" ? "wss:" : "ws:";
  return {
    ticket: ticket.ticket,
    expiresAtMs: ticket.expiresAtMs,
    directUrl: direct.href,
    wsUrl: ws.href,
  };
}

export function createSessionClipboard() {
  let buffer = "";
  function bind(check: () => void): DesktopClipboard {
    return {
      async readText() {
        check();
        let text: string | undefined;
        try {
          if (globalThis.isSecureContext) text = await navigator.clipboard?.readText();
        } catch {
          // Browser permissions can change while the desktop is open.
        }
        check();
        return text ?? buffer;
      },
      async writeText(text) {
        check();
        buffer = text;
        try {
          if (globalThis.isSecureContext) await navigator.clipboard?.writeText(text);
        } catch {
          // Keep the session copy when system clipboard access is denied.
        }
      },
    };
  }
  return {
    bind,
    clear: () => {
      buffer = "";
    },
  };
}

// Window launch parameters are flat and bounded. The intent event carries the complete payload.
export function intentParams({ intent, payload }: DesktopAppIntentEnvelope): DesktopOpenParams {
  if (intent.length > 2048) throw new Error("invalid_intent");
  const params: DesktopOpenParams = { intent };
  if (payload && typeof payload === "object" && !Array.isArray(payload)) {
    for (const key of Object.keys(payload)) {
      const value: unknown = Reflect.get(payload, key);
      if (key === "intent" || key === "__proto__" || key.length > 64) continue;
      if (Object.keys(params).length === 16) break;
      if (
        value === null ||
        typeof value === "boolean" ||
        (typeof value === "number" && Number.isFinite(value)) ||
        (typeof value === "string" && value.length <= 2048)
      )
        params[key] = value;
    }
  }
  return params;
}
