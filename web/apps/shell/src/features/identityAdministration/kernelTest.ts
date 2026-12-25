import { afterEach, beforeEach, expect, vi } from "vitest";
import type { AppManifest } from "@desktop/core";

export const http = vi.fn<typeof fetch>();
beforeEach(() => {
  http.mockReset();
  vi.stubGlobal("fetch", http);
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});
export function reply(...values: unknown[]) {
  for (const value of values)
    http.mockResolvedValueOnce(
      value instanceof Response
        ? value
        : value === undefined
          ? new Response(null, { status: 204 })
          : Response.json(value),
    );
}
export function check(index: number, method: string, url: string, body?: unknown) {
  const [path, init] = http.mock.calls[index]!;
  expect([init?.method, path]).toEqual([method, url]);
  expect(init?.credentials).toBe("same-origin");
  expect(init?.body ? JSON.parse(String(init.body)) : undefined).toEqual(body);
}
export function options() {
  const controller = new AbortController();
  return {
    controller,
    signal: controller.signal,
    active: () => true,
    can: () => true,
    onChanged: vi.fn(async () => {}),
    onSignedOut: vi.fn(async () => {}),
    emitStream: vi.fn(),
  };
}
export function manifest(fields: Partial<AppManifest>): AppManifest {
  return {
    id: "test",
    name: "test",
    description: "",
    icon: "test",
    version: "1.0.0",
    entryUrl: "https://test.example/",
    protocolVersion: 1,
    permissions: ["read"],
    defaultSize: { width: 900, height: 600 },
    minSize: { width: 500, height: 300 },
    ...fields,
  };
}
