import { afterEach, describe, expect, it, vi } from "vitest";
import { authApi, desktopSession, request, requestStream } from "./api";

afterEach(() => {
  desktopSession.set(null);
  vi.unstubAllGlobals();
});

describe("MistyBerry authApi (HttpOnly cookie session)", () => {
  it("checks bootstrap status and logs in with cookie credentials", async () => {
    const fetcher = vi.fn(async (path: string, init?: RequestInit) => {
      expect(init?.credentials).toBe("same-origin");
      if (path === "/api/auth/bootstrap-status") {
        return Response.json({ initialized: true });
      }
      if (path === "/api/auth/login") {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        expect(body.username).toBe("admin");
        expect(body.password).toBe("secret123");
        return Response.json({ id: "1", username: "admin" });
      }
      throw new Error(`Unexpected path: ${path}`);
    });
    vi.stubGlobal("fetch", fetcher);

    expect(await authApi.bootstrapStatus()).toEqual({ initialized: true });
    const result = await authApi.login("admin", "secret123");
    expect(result.step).toBe("authenticated");
  });

  it("synthesizes permissions from authorized catalog apps", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (path: string) => {
        if (path === "/api/auth/me") {
          return Response.json({
            id: "2",
            username: "dev",
            displayName: "Dev",
            isAdmin: false,
            allowSudo: true,
            sudoActive: false,
            totpEnabled: false,
            allowedAppIds: ["builtin-package-manager", "local-files"],
          });
        }
        if (path === "/api/desktop/catalog") {
          return Response.json({
            apps: [
              {
                id: "local-files",
                permissions: ["storage.local-file/read"],
                optionalPermissions: ["storage.local-file/edit"],
              },
            ],
          });
        }
        throw new Error(`Unexpected path: ${path}`);
      }),
    );

    const access = await authApi.access();
    expect(access.isHighestAdministrator).toBe(false);
    const flat = access.permissions.flatMap((p) => p.actions.map((a) => `${p.resource}/${a}`));
    expect(flat).toContain("desktop.package/read");
    expect(flat).toContain("desktop.package/manage");
    expect(flat).toContain("storage.local-file/read");
    expect(flat).toContain("storage.local-file/edit");
  });

  it("streams response frames with same-origin cookie credentials", async () => {
    const encoder = new TextEncoder();
    const fetcher = vi.fn(async (_path: string, init: RequestInit) => {
      expect(init.credentials).toBe("same-origin");
      expect(init.redirect).toBe("error");
      return new Response(
        new ReadableStream({
          start(controller) {
            controller.enqueue(encoder.encode("data: ok\n\n"));
            controller.close();
          },
        }),
        { headers: { "Content-Type": "text/event-stream" } },
      );
    });
    vi.stubGlobal("fetch", fetcher);

    const got = await requestStream("/api/system/ai/chat", { method: "POST" }, async (stream) => {
      const reader = stream.getReader();
      const first = await reader.read();
      return new TextDecoder().decode(first.value);
    });
    expect(got).toContain("data: ok");
  });

  it("handles 204 NoContent cleanly", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(null, { status: 204 })),
    );
    expect(await request("/api/auth/logout", { method: "POST" })).toBeUndefined();
  });
});

it.each([true, false])(
  "synthesizes device, vault and task actions for granted apps (admin %s)",
  async (isAdmin) => {
    vi.stubGlobal("fetch", async (path: string) =>
      Response.json(
        path === "/api/auth/me"
          ? {
              id: "1",
              username: "dev",
              isAdmin,
              allowedAppIds: isAdmin ? [] : ["secret-management", "system-audit", "ai-invocations"],
            }
          : { apps: [] },
      ),
    );
    const { permissions } = await authApi.access();
    const flat = permissions.flatMap(({ resource, actions }) =>
      actions.map((action) => resource + "/" + action),
    );
    expect(flat).toEqual(
      expect.arrayContaining([
        "host.audio/read",
        "host.audio/manage",
        "host.wifi/read",
        "host.wifi/manage",
        "secret.vault/manage-device",
        "ai.job/read",
        "audit.event/export",
        "audit.system/export",
      ]),
    );
  },
);
