import { reply } from "../hostServices/nativeTest";
import type { AppManifest } from "@desktop/core";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request } from "../auth/api";
import { canUseHostFirewall, createHostFirewallBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const read = "host.firewall/read";
const manage = "host.firewall/manage";

const app: AppManifest = {
  id: "host-firewall",
  name: "防火墙管理",
  description: "管理宿主机 iptables 防火墙",
  icon: "Shield",
  version: "1.0.0",
  entryUrl: "https://host-firewall.example/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [manage],
  hostFirewall: true,
  defaultSize: { width: 1180, height: 740 },
  minSize: { width: 820, height: 520 },
};

beforeEach(() => vi.resetAllMocks());

describe("hostFirewall shell bridge", () => {
  it("enforces hostFirewall capability and read/manage permissions", () => {
    expect(canUseHostFirewall(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostFirewall(app, app, [read], read)).toBe(true);
    expect(canUseHostFirewall(app, app, [read], manage)).toBe(false);
    expect(canUseHostFirewall(app, { ...app, hostFirewall: false }, [read, manage], read)).toBe(
      false,
    );
  });

  const root = "host/firewall";
  const rule = {
    priority: 1,
    direction: "INPUT",
    action: "ACCEPT",
    protocol: "tcp",
    portRange: "8080",
    sourceCidr: "",
    comment: "",
    enabled: true,
  };
  const state = {
    defaultInputPolicy: "ACCEPT",
    protectedPorts: [22, 81, 82, 83],
    liveBackend: "iptables",
    generatedRuleset: "",
    rules: [
      { ...rule, id: "1" },
      { ...rule, id: "2" },
    ],
  };
  const draft = {
    chains: [
      {
        name: "INPUT",
        policy: "DROP" as const,
        rules: [
          { id: "1", target: "DROP", protocol: "tcp", destinationPorts: "8080" },
          { target: "ACCEPT", protocol: "tcp", destinationPorts: "8081" },
        ],
      },
    ],
  };
  it("previews rules without writing and enforces management access", async () => {
    const bridge = createHostFirewallBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: (p) => p === read,
    });
    reply(root, state);
    expect((await bridge.preview(draft)).compiledRestoreText).toContain("--dport 81 -j ACCEPT");
    await expect(bridge.apply(draft)).rejects.toMatchObject({ code: "FORBIDDEN" });
    expect(request).toHaveBeenCalledTimes(1);
  });
  it("synchronizes the draft before applying, then confirms the pending change", async () => {
    const bridge = createHostFirewallBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });
    const pending = {
      ...state,
      pendingConfirmation: { changeId: "pending", remainingSeconds: 30, expiresAtMs: 60000 },
    };
    reply(root, state);
    reply(root + "/rules/1", {}, "PUT", { ...rule, action: "DROP" });
    reply(root + "/rules", {}, "POST", { ...rule, priority: 2, portRange: "8081" });
    reply(root + "/rules/2", undefined, "DELETE");
    reply(root + "/apply", pending, "POST", { defaultInputPolicy: "DROP" });
    expect((await bridge.apply(draft)).rollbackToken).toBe("pending");
    reply(root, pending);
    reply(root + "/confirm", state, "POST");
    expect((await bridge.confirm("pending")).confirmed).toBe(true);
    reply(root + "/rollback", state, "POST");
    expect((await bridge.rollback()).rolledBack).toBe(true);
  });
  it("does not delete rules added after preview or confirm a different pending change", async () => {
    const bridge = createHostFirewallBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });
    reply(root, state);
    await bridge.preview(draft);
    reply(root, { ...state, rules: [...state.rules, { ...rule, id: "3" }] });
    await expect(bridge.apply(draft)).rejects.toMatchObject({ status: 409 });
    reply(root, { ...state, pendingConfirmation: { changeId: "new" } });
    await expect(bridge.confirm("old")).rejects.toThrow("firewall_no_pending_change");
    expect(request).toHaveBeenCalledTimes(3);
  });
  it("stops on an unsupported match before modifying the firewall", async () => {
    const bridge = createHostFirewallBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => true,
    });
    reply(root, state);
    await expect(
      bridge.apply({
        chains: [{ name: "INPUT", rules: [{ sourcePorts: "80", target: "ACCEPT" }] }],
      }),
    ).rejects.toThrow();
    expect(request).toHaveBeenCalledTimes(1);
  });
});
