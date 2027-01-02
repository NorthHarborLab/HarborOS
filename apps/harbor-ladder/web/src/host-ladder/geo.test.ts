import { expect, it } from "vitest";
import type { LadderPolicy } from "@mistyberry/desktop-sdk";
import { geoPolicy, missing, single } from "./geo";

it("keeps app bindings, orders domains ahead of CIDRs and preserves rule identities", () => {
  const base: LadderPolicy = {
    settings: {
      dns: true,
      tun: true,
      fakeIp: true,
      ipv6: false,
      mixedPort: 20171,
      outbound: "Auto",
      resolver: "223.5.5.5",
      exclusions: [],
    },
    rules: [],
    groups: [],
    bindings: [{ name: "Editor", path: "/bin/editor", outbound: "US" }],
    schema: 2,
  };
  const first = geoPolicy(base, {
    "GEOIP,cn": "DIRECT",
    "GEOSITE,gfw": "Auto",
    "GEOSITE,google@ads": "REJECT",
  });
  expect(first.rules.map(single)).toEqual(["GEOSITE,gfw", "GEOSITE,google@ads", "GEOIP,cn"]);
  first.rules[0]!.id = "stable";
  const edit = geoPolicy(first, { "GEOSITE,gfw": "JP", "GEOSITE,google@ads": "" });
  expect(edit.rules[0]).toMatchObject({ id: "stable", outbound: "JP" });
  expect(missing(edit, { "GEOSITE,gfw": 1 })).toEqual(["GEOIP,cn"]);
  expect(edit.bindings).toEqual(base.bindings);
  expect(first.rules[1]!.enabled).toBe(true);
  expect(base.rules).toEqual([]);
});
