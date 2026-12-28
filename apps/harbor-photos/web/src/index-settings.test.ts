import { ref } from "vue";
import { describe, expect, it } from "vitest";
import { initialSettings, parseIndexSettings, useIndexDraft } from "./index-settings";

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
