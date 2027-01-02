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
  name: "MistyBerry FW",
  description: "管理宿主机 iptables 防火墙",
  icon: "mistyberry:host-firewall",
  version: "1.1.0",
  entryUrl: "https://host-firewall.example/",
  protocolVersion: 1,
  permissions: [read],
  optionalPermissions: [manage],
  hostFirewall: true,
  defaultSize: { width: 1220, height: 760 },
  minSize: { width: 900, height: 560 },
};

const sampleState = {
  hostAgentConnected: true,
  available: true,
  backend: "iptables",
  canManage: true,
  protectedPorts: [22, 81, 82, 83],
  managementClientIp: "10.99.0.1",
  preservedTables: ["mangle", "raw", "nat"],
  preservedChains: ["FORWARD", "DOCKER", "DOCKER-USER"],
  pendingRollback: {
    active: false,
    rollbackToken: null,
    expiresAt: null,
    remainingSeconds: 0,
  },
  chains: [
    {
      name: "INPUT",
      table: "filter",
      policy: "ACCEPT",
      packets: 1200,
      bytes: 96000,
      editable: true,
      rules: [
        {
          id: "INPUT-1",
          chain: "INPUT",
          index: 1,
          target: "ACCEPT",
          protocol: "tcp",
          destinationPorts: "22,81,82,83",
          connectionStates: ["NEW", "ESTABLISHED"],
          rawSpec: "-A INPUT -p tcp -m multiport --dports 22,81,82,83 -j ACCEPT",
          packets: 50,
          bytes: 4200,
          editable: true,
          protected: true,
          humanSummary: "允许 任意来源 访问 TCP 22,81,82,83 端口",
        },
      ],
    },
  ],
};

beforeEach(() => vi.resetAllMocks());

describe("hostFirewall shell bridge", () => {
  it("checks the hostFirewall capability and app grant under MistyBerry moduleAccess", () => {
    expect(canUseHostFirewall(app, app, [read, manage], manage)).toBe(true);
    expect(canUseHostFirewall(app, app, [read], read)).toBe(true);
    expect(canUseHostFirewall(app, app, [read], manage)).toBe(true);
    expect(canUseHostFirewall(app, { ...app, hostFirewall: false }, [read, manage], read)).toBe(
      false,
    );
  });

  it("allows preview with read permission while gating apply/confirm/rollback on manage", async () => {
    const signal = new AbortController().signal;
    let allowManage = false;
    const bridge = createHostFirewallBridge({
      signal,
      active: () => true,
      can: (p) => p === read || (allowManage && p === manage),
    });

    const draft = {
      chains: [{ name: "INPUT", policy: "DROP" as const, rules: [{ target: "ACCEPT" }] }],
      timeoutSeconds: 30,
    };

    await expect(bridge.apply(draft)).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
    await expect(bridge.confirm("rb-1")).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });
    await expect(bridge.rollback()).rejects.toMatchObject({ code: "FORBIDDEN", status: 403 });

    vi.mocked(request).mockImplementation(async (path, options, parser) => {
      if (path === "/api/host/firewall/state" && options?.method === "GET") {
        return parser!(JSON.stringify(sampleState)) as never;
      }
      if (path === "/api/host/firewall/preview" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            valid: true,
            antiLockoutPassed: true,
            warnings: [],
            blockingReasons: [],
            humanSummaries: ["允许 任意来源 访问所有流量"],
            compiledRestoreText: "*filter\n:INPUT DROP [0:0]\nCOMMIT\n",
          }),
        ) as never;
      }
      if (path === "/api/host/firewall/apply" && options?.method === "POST") {
        return parser!(
          JSON.stringify({
            applied: true,
            rollbackToken: "rb-token-30s",
            expiresAt: "2026-12-25T12:00:30Z",
            timeoutSeconds: 30,
            warnings: [],
            state: {
              ...sampleState,
              pendingRollback: {
                active: true,
                rollbackToken: "rb-token-30s",
                expiresAt: "2026-12-25T12:00:30Z",
                remainingSeconds: 30,
              },
            },
          }),
        ) as never;
      }
      if (path === "/api/host/firewall/confirm" && options?.method === "POST") {
        expect(options.body).toBe('{"rollbackToken":"rb-token-30s"}');
        return parser!(JSON.stringify({ confirmed: true, rollbackToken: "rb-token-30s" })) as never;
      }
      if (path === "/api/host/firewall/rollback" && options?.method === "POST") {
        return parser!(JSON.stringify({ rolledBack: true, state: sampleState })) as never;
      }
      throw new Error(`Unexpected request: ${options?.method} ${path}`);
    });

    const state = await bridge.state();
    expect(state.protectedPorts).toEqual([22, 81, 82, 83]);
    expect(state.preservedTables).toEqual(["mangle", "raw", "nat"]);
    expect(state.preservedChains).toContain("DOCKER");
    expect(state.chains[0]?.packets).toBe(1200);
    expect(state.chains[0]?.rules[0]?.humanSummary).toContain("81,82,83");

    const preview = await bridge.preview(draft);
    expect(preview.antiLockoutPassed).toBe(true);

    allowManage = true;
    const applied = await bridge.apply(draft);
    expect(applied.rollbackToken).toBe("rb-token-30s");
    expect(applied.state.pendingRollback.active).toBe(true);

    const confirmed = await bridge.confirm("rb-token-30s");
    expect(confirmed.confirmed).toBe(true);

    const rolledBack = await bridge.rollback("rb-token-30s");
    expect(rolledBack.rolledBack).toBe(true);
  });
});
