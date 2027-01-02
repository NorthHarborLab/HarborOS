import type { LadderRuntime, LadderState } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import { applications, nodeTraffic, sample } from "./telemetry";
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

it("多连接按应用和出口分别累计上下行，连接顺序变化和计数归零不会串线", () => {
  const prev = runtime(100);
  const next = runtime(500);
  prev.connections[1]!.upload = 90;
  next.connections[1]!.upload = 50;
  next.connections.push({ ...next.connections[0]!, id: "3", download: 100, upload: 80 });
  expect(sample(prev, next, 2, new Map()).routes).toEqual([
    { path: "/bin/browser", outbound: "a", down: 150, up: 40 },
    { path: "/bin/browser", outbound: "b", down: 100, up: 0 },
  ]);
  expect(sample(next, next, 1, new Map()).routes).toEqual([]);
});

it("汇总持久化的节点与应用累计流量，已退出应用的历史流量记录不会丢失", () => {
  const base = runtime(50);
  const meteredRuntime = {
    ...base,
    usage: {
      updated: 1700000005000,
      nodes: {
        a: { download: 8192, upload: 2048 },
      },
      apps: {
        "/bin/browser": { download: 4096, upload: 1024 },
        "/usr/bin/curl": { download: 2048, upload: 512 },
      },
    },
  };
  expect(nodeTraffic(meteredRuntime, "a")).toEqual({
    download: 8192,
    upload: 2048,
    total: 10240,
  });
  expect(nodeTraffic(meteredRuntime, "unused")).toEqual({
    download: 0,
    upload: 0,
    total: 0,
  });
  const apps = applications(
    {
      version: 2,
      nodes: [],
      subscriptions: [],
      runtime: meteredRuntime,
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
        bindings: [{ path: "/bin/browser", name: "浏览器", outbound: "a" }],
      },
    },
    new Map(),
  );
  expect(apps).toMatchObject([
    { name: "浏览器", download: 4096, upload: 1024, total: 5120 },
    { name: "curl", path: "/usr/bin/curl", download: 2048, upload: 512, total: 2560 },
  ]);
});
