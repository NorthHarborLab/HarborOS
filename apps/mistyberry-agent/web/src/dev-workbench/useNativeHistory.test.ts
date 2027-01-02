import type {
  DesktopDevHistoryPage,
  DesktopDevHistoryPreview,
  DesktopDevSession,
} from "@mistyberry/desktop-sdk";
import { effectScope } from "vue";
import { describe, it, expect, vi } from "vitest";
import { useNativeHistory } from "./useNativeHistory";

const entry = { externalId: "source", title: "demo", updatedAt: null };
const page: DesktopDevHistoryPage = {
  items: [entry],
  nextCursor: "next",
  canLoad: true,
  canFork: true,
};
const preview: DesktopDevHistoryPreview = {
  entry,
  revision: "D".repeat(64),
  truncated: false,
  canFork: true,
  canLoad: true,
  messages: [
    { role: "user", turnId: "one", text: "question" },
    { role: "assistant", turnId: "one", text: "answer" },
    { role: "user", turnId: "two", text: "follow" },
  ],
};
function setup() {
  const api = {
    nativeHistory: vi.fn(async () => page),
    previewHistory: vi.fn(async () => preview),
    connectHistory: vi.fn(async (): Promise<DesktopDevSession> => {
      throw new Error("网络已断开");
    }),
  };
  const opened = vi.fn();
  const scope = effectScope();
  const model = scope.run(() => useNativeHistory(api, "workspace", "codex", opened))!;
  return { api, model, scope, opened };
}
describe("本机历史预览", () => {
  it("切换引擎后丢弃迟到的旧预览", async () => {
    const { api, scope, model } = setup();
    await model.load();
    let release!: (result: DesktopDevHistoryPreview) => void;
    api.previewHistory.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          release = resolve;
        }),
    );
    const old = model.select("source");
    await model.load("agy");
    release(preview);
    await old;
    expect(model.engine.value).toBe("agy");
    expect(model.preview.value).toBeUndefined();
    await model.confirm();
    expect(api.connectHistory).not.toHaveBeenCalled();
    scope.stop();
  });
  it("翻页后保持目录游标，按已确认的轮次分支，同一操作复用请求标识", async () => {
    const { api, scope, model, opened } = setup();
    await model.load();
    api.nativeHistory.mockResolvedValueOnce({ ...page, nextCursor: null });
    await model.move(1);
    await model.select("source");
    expect(api.previewHistory).toHaveBeenCalledWith("workspace", "codex", {
      externalId: "source",
      cursor: "next",
    });
    expect(model.points.value.map((point) => point.id)).toEqual(["one", "two"]);
    model.action.value = "fork";
    model.through.value = "outside";
    await model.confirm();
    expect(api.connectHistory).not.toHaveBeenCalled();
    model.through.value = "one";
    await model.confirm();
    await model.confirm();
    const [first, second] = api.connectHistory.mock.calls;
    expect(first).toEqual(second);
    expect(first).toEqual([
      "workspace",
      "codex",
      expect.objectContaining({
        throughTurnId: "one",
        clientRequestId: expect.stringMatching(/^[0-9a-f]{32}$/),
        cursor: "next",
        revision: preview.revision,
      }),
    ]);
    expect(opened).not.toHaveBeenCalled();
    scope.stop();
  });
  it("预览过期后不重复提交，切换到不支持分支的目录时不保留分支点", async () => {
    const { api, scope, model } = setup();
    await model.load();
    await model.select("source");
    model.action.value = "fork";
    model.through.value = "one";
    api.connectHistory.mockRejectedValueOnce(Object.assign(new Error("已变化"), { status: 409 }));
    await model.confirm();
    await model.confirm();
    expect(model.preview.value).toBeUndefined();
    await model.load("agy");
    api.previewHistory.mockResolvedValueOnce({ ...preview, canFork: false });
    await model.select("source");
    expect(model.through.value).toBe("");
    expect(model.action.value).toBe("import");
    model.action.value = "fork";
    await model.confirm();
    expect(api.connectHistory).toHaveBeenCalledTimes(1);
    scope.stop();
  });
});
