import { describe, expect, it } from "vitest";
import { activeOutbounds, compactExitLabel } from "./overview";

describe("概览图表", () => {
  it("按实际出口统计连接数，小流量出口归入其他，未知出口不与其他混淆", () => {
    const connections = ["", "DIRECT", "a", "b", "c", "", "a", "a", "DIRECT"].map((outbound) => ({
      outbound,
    }));
    expect(activeOutbounds(connections)).toEqual([
      { id: "a", value: 3 },
      { id: "", value: 2 },
      { id: "DIRECT", value: 2 },
      { id: null, value: 2 },
    ]);
    expect(activeOutbounds([])).toEqual([]);
  });
  it("保留长节点名中用于区分出口的编号", () => {
    const names = ["subscription-42@example-1.org", "subscription-42@example-2.org", "DIRECT"];
    expect(names.map((name) => compactExitLabel(name, names))).toEqual([
      "…le-1.org",
      "…le-2.org",
      "DIRECT",
    ]);
  });
});
