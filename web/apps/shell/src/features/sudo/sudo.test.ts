import { afterEach, describe, expect, it, vi } from "vitest";
import { elevateSudo, getSudoStatus, revokeSudo } from "./api";

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("MistyBerry sudo api", () => {
  it("reads /api/auth/me, elevates via POST /api/auth/sudo, and revokes via DELETE", async () => {
    const calls: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (path: string, init?: RequestInit) => {
        calls.push(`${init?.method ?? "GET"} ${path}`);
        if (path === "/api/auth/me") {
          return Response.json({
            allowSudo: true,
            isAdmin: true,
            sudoActive: init?.method === "POST",
            sudoExpiresAtMs: Date.now() + 900_000,
            totpEnabled: false,
          });
        }
        if (path === "/api/system/status") return Response.json({ hostAgent: true });
        if (path === "/api/system/settings") return Response.json({ requireMfaForSudo: false });
        if (path === "/api/auth/sudo" && init?.method === "POST") {
          return Response.json({
            allowSudo: true,
            isAdmin: true,
            sudoActive: true,
            sudoExpiresAtMs: Date.now() + 900_000,
            totpEnabled: false,
          });
        }
        if (path === "/api/auth/sudo" && init?.method === "DELETE") {
          return new Response(null, { status: 204 });
        }
        throw new Error(`Unexpected: ${init?.method} ${path}`);
      }),
    );

    const status = await getSudoStatus();
    expect(status.allowSudo).toBe(true);
    const elevated = await elevateSudo({ password: "secret" });
    expect(elevated.elevated).toBe(true);
    await revokeSudo();
    expect(calls).toContain("POST /api/auth/sudo");
    expect(calls).toContain("DELETE /api/auth/sudo");
  });
});
