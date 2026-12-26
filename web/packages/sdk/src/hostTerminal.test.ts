import type { DesktopHostTerminal } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostTerminal } from "./hostTerminal";
import { createHostTerminalClient } from "./hostTerminalClient";

function service(): DesktopHostTerminal {
  return {
    remoteHosts: vi.fn(),
    secretOptions: vi.fn(),
    createRemoteHost: vi.fn(),
    updateRemoteHost: vi.fn(),
    deleteRemoteHost: vi.fn(),
    probeRemoteHost: vi.fn(),
    createTerminalTicket: vi.fn(),
  };
}

describe("hostTerminal iframe protocol", () => {
  it("forwards typed remote host CRUD, probe and terminal ticket creation", async () => {
    const capability = service();
    const client = createHostTerminalClient(
      async (method, params) => (await dispatchHostTerminal(method, params, capability)) as never,
    );

    await client.remoteHosts();
    expect(capability.remoteHosts).toHaveBeenCalledOnce();

    await client.secretOptions();
    expect(capability.secretOptions).toHaveBeenCalledOnce();

    await client.createRemoteHost({
      name: "Prod App 01",
      host: "10.99.0.12",
      port: 22,
      username: "ubuntu",
      authType: "private-key",
      secretReference: "vault:kv:cHJvZC1zc2g",
      tags: ["prod", "linux"],
    });
    expect(capability.createRemoteHost).toHaveBeenCalledOnce();

    await client.updateRemoteHost("188000000000000001", {
      name: "Prod App 01",
      host: "10.99.0.12",
      port: 2222,
      username: "ubuntu",
      authType: "private-key",
      secretReference: "personal:ssh/test_key",
      version: 1_798_270_371_253,
    });
    expect(capability.updateRemoteHost).toHaveBeenCalledExactlyOnceWith("188000000000000001", {
      name: "Prod App 01",
      host: "10.99.0.12",
      port: 2222,
      username: "ubuntu",
      authType: "private-key",
      secretReference: "personal:ssh/test_key",
      version: 1_798_270_371_253,
    });

    await client.deleteRemoteHost("188000000000000001", 1_798_270_371_253);
    expect(capability.deleteRemoteHost).toHaveBeenCalledExactlyOnceWith(
      "188000000000000001",
      1_798_270_371_253,
    );

    await client.probeRemoteHost("188000000000000001", { trustFingerprint: "SHA256:abc123" });
    expect(capability.probeRemoteHost).toHaveBeenCalledExactlyOnceWith("188000000000000001", {
      trustFingerprint: "SHA256:abc123",
    });

    await client.createTerminalTicket({
      targetKind: "local",
      sudo: true,
      cwd: "/var/log",
      cols: 120,
      rows: 36,
    });
    expect(capability.createTerminalTicket).toHaveBeenLastCalledWith({
      targetKind: "local",
      sudo: true,
      cwd: "/var/log",
      cols: 120,
      rows: 36,
    });

    await client.createTicket({
      targetKind: "local",
      cwd: null,
      cols: 100,
      rows: 30,
    });
    expect(capability.createTerminalTicket).toHaveBeenLastCalledWith({
      targetKind: "local",
      cwd: null,
      cols: 100,
      rows: 30,
    });
  });

  it("rejects plaintext credential fields, missing target identifiers and invalid geometry", async () => {
    const capability = service();
    for (const [method, params] of [
      [
        "hostTerminal.createRemoteHost",
        {
          input: {
            name: "Leak",
            host: "10.0.0.2",
            username: "root",
            authType: "password",
            secretReference: "vault:kv:abc",
            password: "plaintext-not-allowed",
          },
        },
      ],
      ["hostTerminal.createTerminalTicket", { input: { targetKind: "remote" } }],
      ["hostTerminal.createTerminalTicket", { input: { targetKind: "docker-exec" } }],
      ["hostTerminal.createTerminalTicket", { input: { targetKind: "local", cols: 2, rows: 40 } }],
      ["hostTerminal.deleteRemoteHost", { id: "not-an-entity-id" }],
    ] as const) {
      await expect(dispatchHostTerminal(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostTerminal capability is not bound", async () => {
    await expect(
      dispatchHostTerminal("hostTerminal.remoteHosts", {}, undefined),
    ).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
