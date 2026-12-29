import { expect, it } from "vitest";
import { nodeStatus, nodeSummary } from "./health";

it("区分探测故障、待测与订阅失效，恢复后重新计入可用节点", () => {
  const nodes = ["new", "dead", "ok", "removed"].map((id) => ({
    id,
    available: id !== "removed",
  }));
  const state = {
    nodes,
    runtime: { running: true, delays: { dead: 0, ok: 122, removed: 8 } },
  };
  expect(nodes.map((n) => nodeStatus(n, state))).toEqual([
    "等待测速",
    "暂时停用",
    "122 ms",
    "订阅已失效",
  ]);
  expect(nodeSummary(state)).toEqual({ pending: 1, available: 1, offline: 1 });
  state.runtime.delays.dead = 98;
  expect(nodeSummary(state)).toEqual({ pending: 1, available: 2, offline: 0 });
  state.runtime.running = false;
  expect(nodeStatus(nodes[1]!, state)).toBe("未测速");
});
