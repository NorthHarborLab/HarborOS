import { describe, expect, it } from "vitest";
import type { LadderPolicy } from "@mistyberry/desktop-sdk";
import { preset, layer, references, ruleProbe } from "./policy";
function draft(): LadderPolicy {
  return {
    settings: {
      dns: true,
      tun: false,
      fakeIp: false,
      ipv6: true,
      mixedPort: 17890,
      outbound: "DIRECT",
      resolver: "1.1.1.1",
      exclusions: [],
    },
    rules: [
      {
        id: "a",
        name: "例外",
        outbound: "JP",
        enabled: true,
        matchAll: true,
        conditions: [{ kind: "DOMAIN-SUFFIX", value: "example.org", negate: false }],
      },
    ],
    bindings: [{ name: "浏览器", path: "chrome", outbound: "US" }],
    groups: [],
    schema: 2,
  };
}
describe("Ladder policy", () => {
  it("keeps custom rules and app decisions while replacing only generated rules", () => {
    const original = draft();
    const next = preset(original, "智能分流", "JP", "");
    expect(next.rules.map((r) => layer(r))).toEqual([5, 7, 7]);
    expect(next.settings.outbound).toBe("JP");
    expect(next.bindings).toEqual(original.bindings);
    const strict = preset(next, "严格白名单", "", "");
    expect(strict.settings.outbound).toBe("REJECT");
    expect(strict.rules).toEqual(original.rules);
    expect(original.settings.outbound).toBe("DIRECT");
    expect(strict.settings.tun).toBe(false);
  });
  it("tracks references from both DNS and policy inputs", () => {
    const p = preset(draft(), "仅指定代理", "JP", "set");
    p.dnsPolicy = {
      servers: [],
      bootstrap: [],
      rules: [{ kind: "RULE-SET", value: "set", servers: [], outbound: "JP" }],
    };
    expect(references(p, "set")).toHaveLength(2);
    expect(ruleProbe(p.rules[0]!).host).toBe("example.org");
    expect(layer(p.rules[0]!)).toBe(5);
  });
});
