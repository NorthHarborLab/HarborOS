import type { AppManifest } from "@desktop/core";
import { canOpenApp } from "@desktop/core";
import { request } from "../auth/api";

type AppAccess = (
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
) => boolean;

// The host still passes an action name. MistyBerry grants access to the whole app.
export function appAccess(flag: (app: AppManifest) => boolean): AppAccess {
  return (running, installed, permissions) =>
    !!installed &&
    flag(running) &&
    flag(installed) &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions);
}

export function unsupported(): Promise<never> {
  return Promise.reject(
    Object.assign(new Error("unsupported_operation"), { code: "UNSUPPORTED", status: 501 }),
  );
}

export function required<T>(value: T | undefined): T {
  if (value === undefined)
    throw Object.assign(new Error("not_found"), { code: "not_found", status: 404 });
  return value;
}

export function pageOf<T>(rows: T[], { page, pageSize }: { page: number; pageSize: number }) {
  const start = (page - 1) * pageSize;
  return { items: rows.slice(start, start + pageSize), total: rows.length };
}

export function kernelClient(
  options: {
    signal: AbortSignal;
    active(): boolean;
    onChanged?(): Promise<void>;
  },
  allowed: () => boolean = () => true,
) {
  let writing = false;
  function ensure() {
    if (options.signal.aborted || !options.active() || !allowed())
      throw Object.assign(new Error("app_access_denied"), { code: "FORBIDDEN", status: 403 });
  }
  async function send<T>(
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE" = "GET",
    body?: object,
    signal = options.signal,
  ): Promise<T> {
    ensure();
    const result = await request<T>(path, {
      method,
      signal,
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    ensure();
    return result;
  }
  // Include read/merge/write sequences in the same per-window mutation guard.
  async function write<T>(operation: () => Promise<T>): Promise<T> {
    ensure();
    if (writing) throw Object.assign(new Error("busy"), { code: "BUSY", status: 409 });
    writing = true;
    try {
      const value = await operation();
      ensure();
      await options.onChanged?.();
      ensure();
      return value;
    } finally {
      writing = false;
    }
  }
  return { ensure, send, write };
}
