import type { DesktopHostFirewall } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchHostFirewall } from "./hostFirewall";
import { createHostFirewallClient } from "./hostFirewallClient";

function service(): DesktopHostFirewall {
  return {
    state: vi.fn(),
    preview: vi.fn(),
    apply: vi.fn(),
    confirm: vi.fn(),
    rollback: vi.fn(),
  };
}

const sampleMutation = {
  chains: [
    {
      name: "INPUT",
      policy: "DROP" as const,
      rules: [
        {
          target: "ACCEPT",
          protocol: "tcp",
          destinationPorts: "22,80,443",
          connectionStates: ["NEW", "ESTABLISHED"],
          comment: "Web and SSH",
        },
      ],
    },
  ],
  timeoutSeconds: 30,
  ensureAntiLockout: true,
};

describe("hostFirewall iframe protocol", () => {
  it("forwards typed state, preview, apply, confirm and rollback operations", async () => {
    const capability = service();
    const client = createHostFirewallClient(
      async (method, params) => (await dispatchHostFirewall(method, params, capability)) as never,
    );

    await client.state();
    expect(capability.state).toHaveBeenCalledOnce();

    await client.preview(sampleMutation);
    expect(capability.preview).toHaveBeenCalledExactlyOnceWith(sampleMutation);

    await client.apply(sampleMutation);
    expect(capability.apply).toHaveBeenCalledExactlyOnceWith(sampleMutation);

    await client.confirm("rb_token_123");
    expect(capability.confirm).toHaveBeenCalledExactlyOnceWith("rb_token_123");

    await client.rollback();
    expect(capability.rollback).toHaveBeenLastCalledWith();

    await client.rollback("rb_token_123");
    expect(capability.rollback).toHaveBeenLastCalledWith("rb_token_123");
  });

  it("rejects empty chains, unsafe chain names, invalid policies and malformed rollback tokens", async () => {
    const capability = service();
    for (const [method, params] of [
      ["hostFirewall.preview", { input: { chains: [] } }],
      ["hostFirewall.preview", { input: { chains: [{ name: "../INPUT", rules: [] }] } }],
      [
        "hostFirewall.preview",
        { input: { chains: [{ name: "INPUT", policy: "BYPASS", rules: [] }] } },
      ],
      ["hostFirewall.apply", { input: { ...sampleMutation, timeoutSeconds: 3 } }],
      ["hostFirewall.confirm", { rollbackToken: "bad token with spaces" }],
      ["hostFirewall.rollback", { rollbackToken: "" }],
    ] as const) {
      await expect(dispatchHostFirewall(method as never, params, capability)).rejects.toMatchObject(
        {
          code: "INVALID_ARGUMENT",
          status: 400,
        },
      );
    }
    for (const fn of Object.values(capability)) expect(fn).not.toHaveBeenCalled();
  });

  it("fails closed when hostFirewall capability is not bound", async () => {
    await expect(dispatchHostFirewall("hostFirewall.state", {}, undefined)).rejects.toMatchObject({
      code: "FORBIDDEN",
      status: 403,
    });
  });
});
