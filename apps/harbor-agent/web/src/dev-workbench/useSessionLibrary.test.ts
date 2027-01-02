import type { DesktopDevSession, DesktopDevSessionMatches } from "@mistyberry/desktop-sdk";
import { describe, it, expect, vi } from "vitest";
import { effectScope, ref } from "vue";
import { usePromptDrafts } from "./usePromptDrafts";
import { useSessionLibrary } from "./useSessionLibrary";

const current: DesktopDevSession = {
  id: "1",
  workspaceId: "ws",
  projectId: "project",
  title: "缓存测试",
  engine: "codex",
  externalSessionId: null,
  status: "idle",
  model: null,
  effort: null,
  mode: "plan",
  pendingApproval: null,
  lastError: null,
  latestSequence: 8,
  lastSequence: 8,
  ownerAccountId: "owner",
  createdAt: "",
  updatedAt: "",
  favorite: true,
  archived: false,
  organizationRevision: 0,
  organizationEdits: ["archived", "favorite", "title"],
};
function setup() {
  const sessions = ref<DesktopDevSession[]>([
    current,
    { ...current, id: "2", title: "另一个会话", favorite: false, archived: true },
  ]);
  const scope = effectScope();
  const apply = vi.fn();
  const reload = vi.fn();
  const api = {
    organizeSession: vi.fn(async () => current),
    searchMessages: vi.fn(async (): Promise<DesktopDevSessionMatches> => ({
      items: [],
      beforeSessionId: null,
    })),
  };
  const model = scope.run(() =>
    useSessionLibrary(
      api,
      "ws",
      () => sessions.value,
      () => true,
      apply,
      reload,
    ),
  )!;
  return { model, api, scope, apply, reload, sessions };
}

describe("session organization", () => {
  it("combines local title filters with paged body hits and drops late results", async () => {
    const { scope, api, model } = setup();
    let release!: (value: DesktopDevSessionMatches) => void;
    const old = new Promise<DesktopDevSessionMatches>((done) => {
      release = done;
    });
    api.searchMessages
      .mockReturnValueOnce(old)
      .mockResolvedValueOnce({ items: [], beforeSessionId: "3" })
      .mockResolvedValueOnce({
        items: [{ sessionId: "2", sequence: 5, excerpt: "缓存" }],
        beforeSessionId: null,
      });
    model.query.value = "earlier";
    const pending = model.search();
    model.query.value = "缓存";
    await model.search();
    expect(model.rows.value.map((row) => row.session.id)).toEqual(["1"]);
    model.section.value = "archive";
    expect(model.rows.value).toHaveLength(0);
    await model.search();
    expect(api.searchMessages).toHaveBeenLastCalledWith("ws", "缓存", "3");
    release({ items: [], beforeSessionId: "wrong" });
    await pending;
    expect(model.rows.value[0]?.match?.sequence).toBe(5);
    expect(model.before.value).toBeUndefined();
    model.section.value = "favorites";
    expect(model.rows.value.map((row) => row.session.id)).toEqual(["1"]);
    scope.stop();
  });
  it("guards stale dialogs, denied fields and requests in flight", async () => {
    const { scope, model, api, apply, reload, sessions } = setup();
    const edit = { field: "title", value: "更名", revision: 0 } as const;
    sessions.value = [{ ...current, organizationRevision: 1 }];
    expect(await model.save(current, edit)).toBe(false);
    sessions.value = [{ ...current, organizationEdits: [] }];
    expect(await model.save(current, edit)).toBe(false);
    expect(api.organizeSession).not.toHaveBeenCalled();
    sessions.value = [current];
    api.organizeSession.mockRejectedValueOnce(
      Object.assign(new Error("当前会话已更新"), { status: 409 }),
    );
    expect(await model.save(current, edit)).toBe(false);
    expect(reload).toHaveBeenCalledOnce();
    const pending = model.save(current, edit);
    expect(await model.save(current, edit)).toBe(false);
    await pending;
    expect(apply).toHaveBeenCalledOnce();
    expect(api.organizeSession).toHaveBeenCalledTimes(2);
    scope.stop();
  });
  it("isolates drafts per workspace and session, clearing on permission loss", () => {
    const scope = effectScope();
    const workspace = ref("ws");
    const active = ref<string | null>(null);
    const can = ref(true);
    const draft = scope.run(() => usePromptDrafts(workspace, active, can))!;
    draft.value = "new";
    active.value = "1";
    expect(draft.value).toBe("");
    draft.value = "one";
    active.value = null;
    expect(draft.value).toBe("new");
    workspace.value = "other";
    expect(draft.value).toBe("");
    active.value = "1";
    expect(draft.value).toBe("");
    workspace.value = "ws";
    expect(draft.value).toBe("one");
    can.value = false;
    can.value = true;
    expect(draft.value).toBe("");
    scope.stop();
  });
});
