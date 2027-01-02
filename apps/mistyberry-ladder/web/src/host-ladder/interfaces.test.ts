import { describe, expect, it } from "vitest";
import type { LadderPolicy } from "@mistyberry/desktop-sdk";
import { changes, draftPeers, interfaceAdvice } from "./interfaces";

const device = {
  name: "wg1",
  kind: "wireguard",
  up: true,
  defaultRoute: false,
  networks: ["11.0.0.0/24"],
  missing: [],
  peers: [],
};
const draft: LadderPolicy = {
  bindings: [],
  groups: [],
  settings: {
    tun: true,
    dns: true,
    fakeIp: false,
    ipv6: true,
    mixedPort: 17890,
    exclusions: ["203.0.113.8/32"],
    resolver: "1.1.1.1",
    outbound: "DIRECT",
  },
  rules: [
    {
      id: "prior",
      name: "wg1 · WireGuard UDP",
      enabled: true,
      matchAll: true,
      outbound: "Auto",
      conditions: [
        { kind: "DST-PORT", value: "51820", negate: false },
        { kind: "NETWORK", value: "UDP", negate: false },
        { kind: "IP-CIDR", value: "203.0.113.8/32", negate: false },
      ],
    },
  ],
};
describe("虚拟网卡快捷配置", () => {
  it("优先提示接管冲突，忽略已保护的桥接网卡", () => {
    expect(interfaceAdvice([device])).toContain("wg1");
    expect(
      interfaceAdvice([
        { ...device, peers: [{ address: "203.0.113.8", port: 51820, outbound: "", handshake: 0 }] },
      ]),
    ).toMatch(/握手|handshake/);
    expect(interfaceAdvice([{ ...device, kind: "bridge" }])).toBe("");
    expect(
      interfaceAdvice([
        device,
        { ...device, name: "tailscale0", kind: "tailscale", defaultRoute: true },
      ]),
    ).toContain("tailscale0");
    expect(interfaceAdvice([device, { ...device, name: "tun0", kind: "tun" }])).not.toContain(
      "wg1",
    );
  });
  it("仅回填同名的完整 WireGuard UDP 规则", () => {
    expect(draftPeers(draft, "wg1")).toEqual([
      { address: "203.0.113.8", port: 51820, outbound: "Auto" },
    ]);
    expect(draftPeers(draft, "wg2")).toEqual([]);
    const other = structuredClone(draft);
    other.rules[0]!.conditions[2]!.value = "203.0.113.0/24";
    expect(draftPeers(other, "wg1")).toEqual([]);
  });
  it("预览包含排除变化、旧出口和绑定，重复保存不产生变更", () => {
    const after = structuredClone(draft);
    after.settings.exclusions = ["11.0.0.0/24"];
    after.rules[0]!.outbound = "us";
    after.bindings = [{ name: "Tailscale", path: "tailscaled", outbound: "DIRECT", forced: true }];
    const diff = changes(draft, after, (v) => v);
    expect(diff).toHaveLength(4);
    expect(diff[0]).toContain("11.0.0.0/24");
    expect(diff[1]).toContain("203.0.113.8/32");
    expect(diff[2]).toContain("Auto → us");
    expect(diff[3]).toContain("tailscaled");
    expect(changes(after, after, (v) => v)).toEqual([]);
  });
});
