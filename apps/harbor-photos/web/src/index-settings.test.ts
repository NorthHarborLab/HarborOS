import { ref } from "vue";
import { describe, expect, it, vi } from "vitest";
import {
  pipelineStats,
  indexStages,
  initialSettings,
  parseIndexSettings,
  useIndexDraft,
} from "./index-settings";

describe("background indexing progress", () => {
  it("reports each enabled stage using its own eligible media count", () => {
    const progress = {
      ...initialSettings,
      flags: 126,
      privacyTotal: 10011,
      privacyPending: 7286,
      thumbTotal: 2718,
      thumbs: 995,
      classified: 14,
      details: 6,
      ocr: 2,
      ocrTotal: 2700,
      semantic: 3,
      semanticTotal: 610,
    };
    expect(
      indexStages(parseIndexSettings(JSON.stringify(progress))).map((s) => [
        s.key,
        s.done,
        s.total,
      ]),
    ).toEqual([
      ["privacy", 2725, 10011],
      ["thumbs", 995, 2718],
      ["classified", 14, 2700],
      ["details", 6, 2700],
      ["semantic", 3, 610],
      ["ocr", 2, 2700],
    ]);
    const keys = (flags: number) => indexStages({ ...initialSettings, flags }).map((s) => s.key);
    expect(keys(0)).toEqual(["thumbs"]);
    for (const bit of [2, 4, 8]) expect(keys(bit)).toEqual(["thumbs", "classified"]);
    for (const bit of [16, 32]) expect(keys(bit)).toEqual(["thumbs", "details"]);
    expect(keys(64)).toEqual(["thumbs", "ocr"]);
  });

  it("tracks successful reads even if unfinished counts stay unchanged, preserving draft edits", () => {
    const state = ref({ ...initialSettings, flags: 126, pending: 9998, thumbs: 995 });
    const editor = useIndexDraft(state);
    editor.draft.flags = 0;
    const now = vi.spyOn(Date, "now");
    try {
      now.mockReturnValue(1000);
      editor.receive({ ...state.value });
      expect(editor.lastRead.value).toBe(1000);
      now.mockReturnValue(4000);
      editor.receive({ ...state.value, thumbs: 1012 });
      expect(editor.lastRead.value).toBe(4000);
      expect(state.value).toMatchObject({ pending: 9998, thumbs: 1012 });
      expect(editor.draft.flags).toBe(0);
      expect(indexStages(state.value)).toHaveLength(4);
      now.mockReturnValue(7000);
      for (const key of ["classified", "details", "semantic", "semanticTotal"]) {
        for (const invalid of [undefined, -1, 1.1, "10"]) {
          expect(() =>
            editor.receive(parseIndexSettings(JSON.stringify({ ...state.value, [key]: invalid }))),
          ).toThrow();
        }
      }
      expect(editor.lastRead.value).toBe(4000);
    } finally {
      now.mockRestore();
    }
  });
});

describe("background indexing limits", () => {
  it("starts at two jobs per queue and accepts independent integer limits", () => {
    const state = ref({ ...initialSettings });
    const editor = useIndexDraft(state);
    expect(editor.draft).toMatchObject({ concurrency: 2, scanConcurrency: 2 });
    expect(editor.dirty.value).toBe(false);
    editor.draft.concurrency = 4;
    expect(editor.dirty.value).toBe(true);
    expect(editor.changes(false)).toEqual({ concurrency: 4 });
    editor.draft.scanConcurrency = 1;
    expect(editor.valid.value).toBe(true);
    const payload = editor.changes(false);
    expect(payload).toEqual({
      concurrency: 4,
      scanConcurrency: 1,
    });
    editor.receive(parseIndexSettings(JSON.stringify({ ...state.value, ...payload })));
    expect(editor.dirty.value).toBe(false);
    editor.draft.scanConcurrency = 3;
    expect(editor.dirty.value).toBe(true);
    expect(editor.changes(false)).toEqual({ scanConcurrency: 3 });
  });

  it("merges untouched controls from another window without sending its limits back", () => {
    const state = ref({ ...initialSettings });
    const editor = useIndexDraft(state);
    editor.draft.flags = 64;
    editor.draft.concurrency = 4;
    editor.receive({ ...state.value, flags: 8, quota: 8192, scanConcurrency: 1 });
    expect(editor.draft).toMatchObject({
      flags: 72,
      quota: 8192,
      concurrency: 4,
      scanConcurrency: 1,
    });
    expect(editor.changes(false)).toEqual({
      flags: 72,
      quota: 8192,
      concurrency: 4,
      reset: false,
      retry: false,
    });
  });

  it("keeps both drafts across polling, pause and resume and discards them on reopen", () => {
    const state = ref({ ...initialSettings });
    const editor = useIndexDraft(state);
    editor.receive({ ...state.value, flags: 126, quota: 8192, scanConcurrency: 3 }, true);
    editor.draft.concurrency = 3;
    editor.draft.scanConcurrency = 4;
    editor.receive({ ...state.value, pending: 500 });
    expect(editor.changes(true)).toEqual({ paused: true });
    editor.receive({ ...state.value, paused: true });
    expect(editor.changes(true)).toEqual({ paused: false });
    editor.receive({ ...state.value, paused: false });
    expect(state.value).toMatchObject({ concurrency: 2, scanConcurrency: 3, pending: 500 });
    expect(editor.changes(false)).toEqual({ concurrency: 3, scanConcurrency: 4 });
    expect(editor.draft).toMatchObject({ flags: 126, quota: 8192 });
    editor.receive(state.value, true);
    expect(editor.dirty.value).toBe(false);
    expect(editor.draft).toMatchObject({ concurrency: 2, scanConcurrency: 3 });
  });

  it("rejects invalid limits from either queue while keeping pause independent", () => {
    const editor = useIndexDraft(ref({ ...initialSettings }));
    for (const key of ["concurrency", "scanConcurrency"] as const) {
      for (const value of [0, -1, 1.5, 5, "2", null, undefined]) {
        expect(() =>
          parseIndexSettings(JSON.stringify({ ...initialSettings, [key]: value })),
        ).toThrow();
        if (typeof value === "number") {
          editor.draft[key] = value;
          expect(editor.valid.value).toBe(false);
          expect(editor.changes(true)).toEqual({ paused: true });
        }
      }
      editor.draft[key] = 2;
      expect(editor.valid.value).toBe(true);
    }
  });
});

it("keeps runtime counters separate from user settings and ignores invalid samples", () => {
  expect(pipelineStats(initialSettings)).toBeUndefined();
  const stats = pipelineStats({
    pipeline: {
      permitPause: { active: true, count: 2, ms: 1750 },
      classification: { attempts: 2, committed: 1, workMs: 321, cancelled: 1, modelReuses: 1 },
      thumbnail: { attempts: 0, committed: -1, modelStarts: "8" },
    },
  });
  expect(stats).toMatchObject({ blocked: true, pauses: 2, seconds: 2 });
  expect(stats?.stage.classified).toMatchObject({
    averageMs: 161,
    cancelled: 1,
    committed: 1,
    reused: 1,
  });
  expect(stats?.stage.thumbs).toMatchObject({ averageMs: 0, committed: 0, starts: 0 });
});
