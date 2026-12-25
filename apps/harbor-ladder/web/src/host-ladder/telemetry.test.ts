import type { LadderRuntime, LadderState } from "@harbor/desktop-sdk";
import { describe, expect, it } from "vitest";
import { applications, sample } from "./telemetry";
function runtime(download: number): LadderRuntime {
  return {
    installed: true,
    running: true,
    tun: true,
    pending: "",
    activeVersion: 1,
    conflict: "",
    message: "",
    apps: [],
    delays: {},
    download,
    upload: 0,
    connections: ["a", "b"].map((outbound, i) => ({
      id: String(i),
      path: "/bin/browser",
      target: "",
      network: "TCP",
      outbound,
      rule: "ProcessPath",
      download: download / 2,
      upload: 0,
      started: "",
    })),
  };
}
describe("系统应用分流", () => {
  it("按连接标识聚合下载速度，内核重启后不产生负速度", () => {
    const h = new Map<string, number[]>();
    const first = runtime(100),
      next = runtime(500);
    next.connections.reverse();
    expect(sample(first, next, 2, h).down).toBe(200);
    expect(h.get("/bin/browser")).toEqual([200]);
    expect(sample(next, first, 1, h).down).toBe(0);
    expect(h.get("/bin/browser")).toEqual([200, 0]);
  });
  it("保留一个应用的多个实际出口，与已保存的绑定分开显示", () => {
    const state: LadderState = {
      version: 2,
      nodes: [],
      subscriptions: [],
      runtime: runtime(50),
      policy: {
        groups: [],
        rules: [],
        settings: {
          mixedPort: 17890,
          tun: true,
          dns: true,
          fakeIp: true,
          ipv6: true,
          resolver: "1.1.1.1",
          outbound: "DIRECT",
          exclusions: [],
        },
        bindings: [{ path: "/bin/browser", name: "浏览器", outbound: "REJECT" }],
      },
    };
    expect(applications(state, new Map())).toMatchObject([
      { name: "浏览器", count: 2, binding: "REJECT", actual: ["a", "b"] },
    ]);
  });
});
