import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { effectScope } from "vue";
import { describe, expect, it, vi } from "vitest";
import { useLadder } from "./api";
import { navigation } from "./definitions/constants";
import type { Client } from "./definitions/types";

const srcRoot = resolve(fileURLToPath(new URL("..", import.meta.url)));

function walkSourceFiles(dir: string): string[] {
  const results: string[] = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const fullPath = join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...walkSourceFiles(fullPath));
    } else if (/\.(?:vue|ts|css)$/.test(entry.name) && !/\.(?:test|spec|d)\.ts$/.test(entry.name)) {
      results.push(fullPath);
    }
  }
  return results;
}

function createFakeClient(overrides?: { status?: number; bodyText?: string }): {
  client: Client;
  tipErrors: unknown[];
  sudoReasons: string[];
} {
  const tipErrors: unknown[] = [];
  const sudoReasons: string[] = [];
  const client = {
    appBackend: {
      request: vi.fn(async ({ path }: { method: string; path: string }) => {
        if (path === "/traffic/history") {
          return {
            status: 200,
            bodyText: JSON.stringify({ now: 1_000_000, points: [] }),
          };
        }
        return {
          status: overrides?.status ?? 200,
          bodyText:
            overrides?.bodyText ??
            JSON.stringify({
              version: 3,
              nodes: [],
              subscriptions: [],
              policy: {
                schema: 2,
                sets: [],
                groups: [],
                bindings: [],
                rules: [],
                settings: {
                  tun: false,
                  dns: true,
                  fakeIp: true,
                  ipv6: true,
                  mixedPort: 17890,
                  exclusions: [],
                  resolver: "1.1.1.1",
                  outbound: "DIRECT",
                },
              },
              runtime: {
                installed: true,
                running: false,
                tun: false,
                conflict: "",
                message: "",
                pending: "",
                activeVersion: 3,
                apps: [],
                upload: 0,
                download: 0,
                delays: {},
                connections: [],
              },
            }),
        };
      }),
    },
    tip: {
      show: vi.fn(async () => undefined),
      info: vi.fn(async () => undefined),
      success: vi.fn(async () => undefined),
      warning: vi.fn(async () => undefined),
      error: vi.fn(async (msg: unknown) => {
        tipErrors.push(msg);
      }),
      failed: vi.fn(async () => undefined),
    },
    message: {
      show: vi.fn(async () => ({ action: "ok" })),
      info: vi.fn(async () => ({ action: "ok" })),
      success: vi.fn(async () => ({ action: "ok" })),
      warning: vi.fn(async () => ({ action: "ok" })),
      error: vi.fn(async () => ({ action: "ok" })),
      failed: vi.fn(async () => ({ action: "ok" })),
      question: vi.fn(async () => ({ action: "ok" })),
      confirm: vi.fn(async () => true),
    },
    sudo: {
      requestElevation: vi.fn(async (reason: string) => {
        sudoReasons.push(reason);
        return { elevated: true };
      }),
    },
  } as unknown as Client;
  return { client, tipErrors, sudoReasons };
}

describe("AppSidebarLayout navigation and zero-inline-feedback compliance", () => {
  it("declares standard lucide icon keys for all 11 sidebar items", () => {
    expect(navigation).toHaveLength(11);
    expect(navigation[2]?.key).toBe("navInterfaces");
    for (const item of navigation) {
      expect(item.iconName).toMatch(/^lucide:[a-z0-9-]+$/);
      expect(item.key).toMatch(/^nav[A-Z]/);
    }
  });

  it("enforces zero FeedbackToast, .banner, role=alert, <h1>, hardcoded colors, and unsafe Web APIs", () => {
    const files = walkSourceFiles(srcRoot);
    expect(files.length).toBeGreaterThan(20);
    for (const file of files) {
      const text = readFileSync(file, "utf8");
      expect(text, file).not.toMatch(/\bFeedbackToast\b/);
      expect(text, file).not.toMatch(/\buseToastFeedback\b/);
      expect(text, file).not.toMatch(/\bwindow\.(?:alert|confirm)\b/);
      expect(text, file).not.toMatch(/\bbanner\b/);
      expect(text, file).not.toMatch(/role=["']alert["']/);
      expect(text, file).not.toMatch(/<h1\b/);
      expect(text, file).not.toMatch(/#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(/);
      expect(text, file).not.toMatch(/crypto\.randomUUID/);
      expect(text, file).not.toMatch(/navigator\.clipboard/);
    }
  });

  it("retries the initial state with backoff and resumes snapshots after recovery", async () => {
    vi.useFakeTimers();
    const scope = effectScope();
    try {
      const response = { status: 503 };
      const { client } = createFakeClient(response);
      const ladder = scope.run(() => useLadder(client))!;
      await expect(ladder.reload()).rejects.toMatchObject({ status: 503 });
      expect(ladder.retrying.value).toBe(true);
      await ladder.tick();
      expect(client.appBackend.request).toHaveBeenCalledTimes(1);
      vi.advanceTimersByTime(1000);
      await ladder.tick();
      expect(client.appBackend.request).toHaveBeenCalledTimes(2);
      response.status = 200;
      vi.advanceTimersByTime(1000);
      await ladder.tick();
      expect(ladder.state.value).toBeUndefined();
      vi.advanceTimersByTime(1000);
      await ladder.tick();
      expect(ladder.state.value?.version).toBe(3);
      expect(ladder.retrying.value).toBe(false);
      await ladder.tick();
      expect(client.appBackend.request).toHaveBeenCalledWith(
        expect.objectContaining({ path: "/snapshot" }),
      );
    } finally {
      scope.stop();
      vi.useRealTimers();
    }
  });

  it("does not automatically repeat denied state requests", async () => {
    const scope = effectScope();
    try {
      const { client } = createFakeClient({ status: 403 });
      const ladder = scope.run(() => useLadder(client))!;
      await expect(ladder.reload()).rejects.toMatchObject({ status: 403 });
      expect(ladder.retrying.value).toBe(false);
      await ladder.tick();
      expect(client.appBackend.request).toHaveBeenCalledTimes(1);
    } finally {
      scope.stop();
    }
  });

  it("routes action errors to host client.tip.error and retries after sudo elevation", async () => {
    const { client, tipErrors, sudoReasons } = createFakeClient();
    const scope = effectScope();
    const ladder = scope.run(() => useLadder(client))!;
    try {
      const ok = await ladder.execute(async () => {
        throw new Error("backend_unreachable");
      });
      expect(ok).toBe(false);
      expect(tipErrors).toEqual(["backend_unreachable"]);

      let attempts = 0;
      const result = await ladder.elevated(async () => {
        attempts += 1;
        if (attempts === 1) {
          throw Object.assign(new Error("sudo required"), { code: "sudo_elevation_required" });
        }
        return "applied";
      });
      expect(result).toBe("applied");
      expect(attempts).toBe(2);
      expect(sudoReasons).toHaveLength(1);
    } finally {
      scope.stop();
    }
  });
});
