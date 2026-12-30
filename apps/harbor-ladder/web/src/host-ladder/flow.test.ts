import { expect, it } from "vitest";
import { appColumns } from "./definitions/columns";
import type { Application } from "./definitions/types";
import { flowData, flowViewport, mapSize } from "./flow";
import { appSpeeds } from "./overview";

function app(path: string, actual: string[]): Application {
  return {
    path,
    actual,
    name: path,
    icon: "",
    processes: 1,
    count: actual.length,
    trend: [],
    rate: 0,
    binding: "",
    download: 0,
    upload: 0,
    total: 0,
  };
}
const rates = [
  { path: "/app", outbound: "JP", down: 40, up: 2 },
  { path: "/app", outbound: "US", down: 60, up: 30 },
  { path: "/cli", outbound: "JP", down: 10, up: 100 },
];

it("合并应用分流状态、策略、出口、连接、延迟、累计流量与实时下载列", () => {
  expect(appColumns().map(({ title }) => title)).toEqual([
    "系统应用",
    "状态",
    "出站策略",
    "实际出口",
    "连接数",
    "延迟",
    "累计流量",
    "下载速率",
  ]);
});

it("带宽按应用合并，流向图按应用和实际出口独立汇总，配置图不使用活动流量", () => {
  expect(appSpeeds(rates)).toEqual([
    { path: "/app", down: 100, up: 32 },
    { path: "/cli", down: 10, up: 100 },
  ]);
  const apps = [app("/app", ["JP", "US"]), app("/cli", ["JP"])];
  const graph = flowData(apps, rates, false, "DIRECT", "");
  expect(graph.rows[0]).toMatchObject({ down: 100, up: 32 });
  expect(graph.links[1]).toMatchObject({ down: 60, up: 30 });
  expect(graph.exits[0]).toMatchObject({ id: "JP", down: 50, up: 102 });
  expect(flowData(apps, rates, true, "DIRECT", "").exits).toMatchObject([
    { id: "DIRECT", down: 0, up: 0 },
  ]);
  expect(flowData(apps, rates, false, "DIRECT", "US").rows).toHaveLength(1);
});

it("大量应用在不同缩放下保持行距，较少的出口跟随视口，连线只绘制可见部分", () => {
  const graph = flowData(
    Array.from({ length: 120 }, (_, i) => app(String(i), ["JP"])),
    [],
    false,
    "",
    "",
  );
  for (const zoom of [0.4, 1, 2]) {
    const size = mapSize(900, 500, 120, 1, zoom);
    expect(size.height / 120).toBeGreaterThan(72);
    const top = (size.height - size.visible) / 2;
    const layout = flowViewport(graph, size, top);
    expect(layout.right.transform).toBe("translateY(" + top + "px)");
    expect(layout.links.length).toBeGreaterThan(0);
    expect(layout.links.length).toBeLessThan(18);
    expect(layout.links[0]!.d).toContain("100 " + size.height / 2);
  }
});
