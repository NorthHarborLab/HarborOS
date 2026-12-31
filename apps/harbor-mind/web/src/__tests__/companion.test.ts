import { describe, expect, it } from "vitest";
import { predictionStats, replayDraft, validReplay, type CompanionReport } from "../companion";
import { companionPreview } from "../companionMock";

const draft = {
  ...replayDraft(),
  memoryId: "preview-note",
  memoryVersion: 1,
  commit: "abc1234",
  committed: "2024-05-01",
  incident: "OPS-1",
  occurred: "2024-05-02",
  samples: "80,40,40,80",
  deadline: 160,
};

describe("history and choice review", () => {
  it("validates evidence dates and bounded samples", () => {
    expect(validReplay(draft)).toBe(true);
    for (const patch of [
      { committed: "2024-05-03" },
      { occurred: "2024-02-31" },
      { commit: "main" },
      { samples: "echo 3" },
      { samples: "1,,8" },
      { samples: Array(65).fill("1").join(",") },
      { alternative: 1 },
      { original: 65 },
      { deadline: 0 },
      { incident: "https://host" },
    ])
      expect(validReplay({ ...draft, ...patch })).toBe(false);
  });
  it("keeps results blind until an explicit choice, learns and erases by project", () => {
    const projectId = "alpha";
    const read = (project: string) =>
      companionPreview("GET", "/companion?projectId=" + project, {}) as CompanionReport;
    const post = (action: string, params: Record<string, unknown> = {}) =>
      companionPreview("POST", "/companion", {
        ...params,
        action,
        projectId,
        version: read(projectId).version,
      }) as CompanionReport;
    expect(read(projectId).enabled).toBe(false);
    post("enable");
    for (let i = 0; i < 2; i++) {
      const before = post("replay", { ...draft, incident: "BUG-" + i }).rows[0]!;
      expect(before.a).toEqual({ duration: 240, wait: 160, late: 1 });
      expect(before.b).toEqual({ duration: 160, wait: 80, late: 0 });
      expect(before.predicted).toBeUndefined();
      const choice = { id: before.id, chosen: false };
      expect(post("choose", choice).rows[0]?.predicted).toBe(i === 0);
      expect(() => post("choose", choice)).toThrow();
    }
    expect(predictionStats(read(projectId).rows)).toEqual({ count: 2, hits: 1 });
    expect(read("beta").rows).toHaveLength(0);
    post("replay", draft);
    expect(post("disable").rows[0]?.pending).toBeUndefined();
    expect(predictionStats(post("clearPredictions").rows)).toEqual({ count: 0, hits: 0 });
    expect(post("clear").rows).toHaveLength(0);
  });
});
