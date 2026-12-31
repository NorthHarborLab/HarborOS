import { describe, expect, it } from "vitest";
import type { MindMemoryItemDto } from "../types";
import { selectable } from "../workshop";

const item: MindMemoryItemDto = {
  memoryId: "sample",
  title: "Fixture",
  content: "Sample",
  sourceRef: "manual-crystal",
  kind: "fact",
  projectId: "project",
  status: "active",
  purpose: "chat",
  sensitivity: "normal",
  evidenceCount: 1,
  version: 1,
  updatedAtMs: 100,
  locked: false,
};

describe("offline selection", () => {
  it("requires an in-scope manual source or explicit user statement", () => {
    expect(selectable(item, "project")).toBe(true);
    expect(selectable({ ...item, sourceRef: "explicit-chat:123" }, "project")).toBe(true);
    expect(selectable(item, "")).toBe(false);
    expect(selectable({ ...item, sourceRef: "external" }, "project")).toBe(false);
  });
  it("excludes temporary, private, pending, journal and locked memories", () => {
    const blocked: Partial<MindMemoryItemDto>[] = [
      { kind: "ephemeral" },
      { expiresAtMs: Date.now() + 60_000 },
      { status: "pending" },
      { locked: true },
      { purpose: "journal" },
      { sensitivity: "local_only" },
    ];
    for (const change of blocked) {
      expect(selectable({ ...item, ...change }, "project")).toBe(false);
    }
  });
});
