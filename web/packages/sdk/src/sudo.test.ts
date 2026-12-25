import type { DesktopSudo, DesktopSudoStatus } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchSudo } from "./sudo";
import { createSudoClient } from "./sudoClient";

const sampleStatus: DesktopSudoStatus = {
  allowSudo: true,
  isSuperAdmin: true,
  elevated: true,
  elevatedUntil: "2026-12-19T08:00:00Z",
  remainingSeconds: 900,
  requireMfa: false,
  hostAgentConnected: true,
};

function service(): DesktopSudo {
  return {
    status: vi.fn(async () => sampleStatus),
    requestElevation: vi.fn(async () => sampleStatus),
    revoke: vi.fn(async () => ({ ...sampleStatus, elevated: false, remainingSeconds: 0 })),
  };
}

describe("sudo iframe protocol", () => {
  it("routes status, host-managed requestElevation and revoke without passing passwords across postMessage", async () => {
    const capability = service();
    const timeouts: Array<number | undefined> = [];
    const client = createSudoClient(async (method, params, timeoutMs) => {
      timeouts.push(timeoutMs);
      return (await dispatchSudo(method, params, capability)) as never;
    });

    await expect(client.status()).resolves.toEqual(sampleStatus);
    expect(capability.status).toHaveBeenCalledOnce();

    await expect(client.requestElevation("  重启 nginx.service  ")).resolves.toEqual(sampleStatus);
    expect(capability.requestElevation).toHaveBeenCalledWith("重启 nginx.service");
    expect(timeouts[1]).toBe(5 * 60_000);

    await client.requestElevation();
    expect(capability.requestElevation).toHaveBeenLastCalledWith();

    await expect(client.revoke()).resolves.toMatchObject({ elevated: false, remainingSeconds: 0 });
    expect(capability.revoke).toHaveBeenCalledOnce();
  });

  it("rejects password fields, unexpected keys and oversized reasons at the host boundary", async () => {
    const capability = service();
    for (const [method, params] of [
      ["sudo.status", { extra: true }],
      ["sudo.requestElevation", { password: "secret" }],
      ["sudo.requestElevation", { reason: 123 }],
      ["sudo.requestElevation", { reason: "x".repeat(501) }],
      ["sudo.revoke", { force: true }],
      ["sudo.elevate", { password: "secret" }],
    ] as const) {
      await expect(dispatchSudo(method as never, params, capability)).rejects.toMatchObject({
        code: "INVALID_ARGUMENT",
        status: 400,
      });
    }
    expect(capability.status).not.toHaveBeenCalled();
    expect(capability.requestElevation).not.toHaveBeenCalled();
    expect(capability.revoke).not.toHaveBeenCalled();
  });

  it("fails closed when sudo capability is unbound", async () => {
    await expect(dispatchSudo("sudo.status", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
