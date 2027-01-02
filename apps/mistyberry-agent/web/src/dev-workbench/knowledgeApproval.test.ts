import { describe, it, expect } from "vitest";
import { findRequestedKnowledge, knowledgeDecision } from "./helpers/knowledge";
const model = "A".repeat(64);
const snapshot = {
  projectId: "99",
  revision: 4,
  items: [
    { id: "a", kind: "memory", title: "ROADMAP", text: "one", pinned: true },
    { id: "b", kind: "rule", title: "private", text: "two", pinned: true },
    { id: "c", kind: "memory", title: "draft", text: "Roadmap notes", pinned: false },
  ] as const,
};
const source = { ...snapshot, items: [...snapshot.items] };
describe("knowledge approval", () => {
  it("searches title and body literally without including unrelated pins", () => {
    expect(findRequestedKnowledge(source.items, "roadmap").map((x) => x.id)).toEqual(["a", "c"]);
    expect(findRequestedKnowledge(source.items, ".*")).toEqual([]);
    expect(findRequestedKnowledge(source.items, " ")).toEqual([]);
  });
  it("confirms only identifiers in displayed order and preserves an explicit empty choice", () => {
    expect(knowledgeDecision(source, "Roadmap", model, ["c", "a"])).toEqual({
      projectId: "99",
      revision: 4,
      model,
      ids: ["a", "c"],
    });
    expect(knowledgeDecision(source, "none", model, [])?.ids).toEqual([]);
  });
  it("rejects stale, hidden, duplicated, oversized and unbound selections", () => {
    for (const ids of [["b"], ["z"], ["a", "a"]])
      expect(knowledgeDecision(source, "roadmap", model, ids)).toBeUndefined();
    expect(knowledgeDecision(source, "roadmap", "", ["a"])).toBeUndefined();
    const items = Array.from({ length: 5 }, (_, i) => ({
      ...source.items[0]!,
      id: String(i),
      text: "x".repeat(1993),
    }));
    expect(
      knowledgeDecision({ ...source, items }, "Roadmap", model, ["0", "1", "2", "3"])?.ids,
    ).toHaveLength(4);
    items[0]!.text += "!";
    expect(
      knowledgeDecision({ ...source, items }, "Roadmap", model, ["0", "1", "2", "3"]),
    ).toBeUndefined();
    expect(
      knowledgeDecision(
        { ...source, items },
        "Roadmap",
        model,
        items.map((i) => i.id),
      ),
    ).toBeUndefined();
  });
});
