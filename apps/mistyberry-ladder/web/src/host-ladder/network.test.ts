import { expect, it } from "vitest";
import { dnsFields, dnsOptions, shouldRestart } from "./network";

it("keeps DNS fields optional and handles separate node and fallback resolvers", () => {
  const draft = dnsFields({ servers: ["1.1.1.1"], bootstrap: ["1.1.1.1"], rules: [] });
  draft.fields.nodes = "223.5.5.5\n119.29.29.29 ";
  draft.fields.fallback = "https://dns.example/dns-query";
  draft.fields.bypass = "+.local";
  expect(dnsOptions(draft)).toEqual({
    cache: "lru",
    nodes: ["223.5.5.5", "119.29.29.29"],
    direct: [],
    fallback: ["https://dns.example/dns-query"],
    domains: [],
    bypass: ["+.local"],
  });
});

it("restarts only a running service on a verified version change, including rollback", () => {
  expect(shouldRestart(true, "1", "2")).toBe(true);
  expect(shouldRestart(true, "2", "1")).toBe(true);
  expect(shouldRestart(true, "2", "2")).toBe(false);
  expect(shouldRestart(true, "2", "")).toBe(false);
  expect(shouldRestart(false, "1", "2")).toBe(false);
});
