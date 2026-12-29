import { describe, expect, it } from "vitest";
import { itemStatus, runBatches } from "./batch";
import { aliasDraft, originalName } from "./nodes";

describe("batch progress", () => {
  it("passes the committed revision through bounded chunks even after partial failure", async () => {
    const calls: [string[], number][] = [];
    const progress: number[] = [];
    await runBatches(
      "subscriptions",
      ["a", "b", "c", "d"],
      6,
      async (ids, version) => {
        calls.push([ids, version]);
        return {
          version: version + 1,
          items: ids.map((id) => ({
            id,
            value: id === "c" ? 0 : 5,
            error: id === "c" ? ("invalid" as const) : ("" as const),
          })),
        };
      },
      (items) => progress.push(items.length),
      () => false,
    );
    expect(calls).toEqual([
      [["a", "b", "c"], 6],
      [["d"], 7],
    ]);
    expect(progress).toEqual([3, 1]);
  });

  it("stops scheduling after the current node", async () => {
    let done = 0;
    await runBatches(
      "nodes",
      ["a", "b", "c", "d", "e"],
      4,
      async (ids, version) => ({
        version,
        items: ids.map((id) => ({ id, value: 55, error: "" as const })),
      }),
      (items) => {
        done += items.length;
      },
      () => done > 0,
    );
    expect(done).toBe(1);
  });

  it("updates each status before starting the following probe", async () => {
    const events: string[] = [];
    await runBatches(
      "nodes",
      ["first", "next", "last"],
      2,
      async (ids, version) => {
        expect(ids).toHaveLength(1);
        events.push(...ids);
        return { version, items: ids.map((id) => ({ id, value: 17, error: "" as const })) };
      },
      (items) => events.push(itemStatus("nodes", items[0]!)),
      () => false,
    );
    expect(events).toEqual(["first", "17 ms", "next", "17 ms", "last", "17 ms"]);
  });

  it("captures the stable ID and previous alias while keeping the original name", () => {
    const node = { id: "demo", name: "JP", originalName: "Tokyo 1", alias: "JP" };
    const draft = aliasDraft(node, 42);
    draft.alias = "";
    expect(draft).toEqual({ version: 42, id: "demo", alias: "", previousAlias: "JP" });
    expect(originalName(node)).toBe("Tokyo 1");
    expect(originalName({ name: "London", id: "uk" })).toBe("London");
  });
});
