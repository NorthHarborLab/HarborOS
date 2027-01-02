import { describe, expect, it } from "vitest";
import { describeLog } from "./logs";

describe("connection log detail", () => {
  it("keeps process, IPv6 target, rule and the actual group selection", () => {
    const id = "abcdef0123456789abcdef0123456789";
    const line =
      "[TCP] 127.0.0.1:3411(browser, uid=1000) --> [2001:db8::1]:443 match Match using Auto[" +
      id +
      "]";
    const result = describeLog(line, (key) => (key === id ? "JP 01" : key));
    expect(result).toMatchObject({
      source: "127.0.0.1:3411(browser, uid=1000)",
      target: "[2001:db8::1]:443",
      protocol: "TCP",
      detail: "match Match using Auto[JP 01]",
    });
    expect(result.display).toContain("JP 01");
  });

  it("does not drop diagnostics outside the normal request format", () => {
    const line = "[DNS] resolve example.test from udp://resolver";
    expect(describeLog(line, String)).toEqual({ display: line });
  });

  it("uses the alias and verified region of the actual node selected by the group", () => {
    const id = "abcdef0123456789abcdef0123456789";
    const line = "[UDP] app --> dns.test:53 using Auto[" + id + "]";
    const region = { flag: "🇯🇵", code: "JP", country: "日本", ip: "192.0.2.3", tag: "fixture" };
    const name = (key: string) => (key === id ? "东京一" : key);
    expect(describeLog(line, name, () => region).detail).toBe("using Auto[东京一 🇯🇵 日本]");
    expect(describeLog(line, name, () => ({ ...region, code: "" })).detail).toBe(
      "using Auto[东京一]",
    );
    expect(describeLog(line, String, () => region).display).toBe(line);
  });
});
