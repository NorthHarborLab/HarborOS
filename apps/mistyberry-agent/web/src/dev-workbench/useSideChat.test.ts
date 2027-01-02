import type {
  DesktopDevSession,
  DesktopDevEngineKind,
  DesktopDevEngineCatalog,
  DesktopDevSessionDetail,
} from "@mistyberry/desktop-sdk";
import { effectScope, ref, nextTick } from "vue";
import { describe, it, expect, vi } from "vitest";
import { newAttachment } from "./helpers/attachmentDraft";
import { useSideChat } from "./useSideChat";
import { originalRange, eventQuotes, quoteSize, type DraftQuote } from "./helpers/messageQuotes";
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
function createCatalog(engine: DesktopDevEngineKind): DesktopDevEngineCatalog {
  return {
    engine,
    protocol: engine === "agy" ? "acp" : "app-server",
    accountType: null,
    models: [
      {
        id: "model",
        name: "Model",
        isDefault: true,
        efforts: ["high", "max"],
        defaultEffort: "high",
        inputs: ["text"],
        serviceTiers: ["priority"],
      },
    ],
    modes: ["plan"],
    commands: [],
    quotas: [],
    capturedAt: "2026-12-20T10:00:00Z",
    warnings: ["usage"],
  };
}

const quote: DraftQuote = {
  label: "摘录",
  destination: "codex",
  reference: {
    sessionId: "9",
    startSequence: 2,
    endSequence: 3,
    offset: 0,
    length: 3,
    revision: "A".repeat(64),
  },
};
function detail(session = current): DesktopDevSessionDetail {
  return {
    session,
    latestSequence: 1,
    nextSeq: 2,
    events: [
      {
        sequence: 1,
        kind: "assistant",
        content: "回复",
        role: null,
        toolName: null,
        approvalId: null,
        payload: null,
        metadata: null,
        createdAt: "",
      },
    ],
  };
}
async function setup() {
  const scope = effectScope();
  const workspace = ref("ws"),
    main = ref("9"),
    allowed = ref(true),
    visible = ref(true);
  const publish = vi.fn();
  const api = {
    sessionDetail: vi.fn(async () => detail()),
    sessionEvents: vi.fn(),
    createSession: vi.fn(async () => current),
    sendTurn: vi.fn(async () => current),
    discoverEngine: vi.fn(async () => createCatalog("codex")),
    interruptSession: vi.fn(async () => current),
  };
  const customAllowed = ref(false);
  const state = scope.run(() =>
    useSideChat(api, workspace, main, allowed, visible, publish, customAllowed),
  )!;
  await nextTick();
  return { scope, api, workspace, main, allowed, visible, publish, state, customAllowed };
}
describe("侧聊与引用", () => {
  it("待上传和失败状态禁止侧聊发送，完成后仅提交引用并清空卡片", async () => {
    const { state, api, scope } = await setup();
    const item = newAttachment(new File(["secret"], "test.txt"), "codex", "model");
    state.attachments.value = [item];
    state.prompt.value = "review";
    await state.refresh();
    for (const phase of ["upload", "failed", "select", "prepare"] as const) {
      item.phase = phase;
      await state.send();
      expect(state.canSend.value).toBe(false);
    }
    expect(api.createSession).not.toHaveBeenCalled();
    const reference = { attachmentId: "a", kind: "text" as const, revision: "stamp" };
    item.preview = {
      reference,
      mimeType: "text/plain",
      relativePath: item.name,
      size: item.size,
      lineCount: 1,
      content: "secret",
    };
    item.phase = "ready";
    await state.send();
    expect(api.createSession).toHaveBeenCalledWith(
      "ws",
      expect.objectContaining({ attachments: [reference] }),
    );
    expect(JSON.stringify(api.createSession.mock.calls)).not.toContain("secret");
    expect(state.attachments.value).toEqual([]);
    scope.stop();
  });
  it("切换会话后新草稿和在途附件隔离，撤权清空", async () => {
    const { state, scope, allowed } = await setup();
    const item = newAttachment(new File(["draft"], "draft.txt"), "codex", "model");
    state.attachments.value = [item];
    state.select("1");
    await nextTick();
    expect(state.attachments.value).toEqual([]);
    item.phase = "failed";
    state.select(null);
    expect(state.attachments.value[0]).toBe(item);
    allowed.value = false;
    allowed.value = true;
    expect(state.attachments.value).toEqual([]);
    scope.stop();
  });
  it("侧聊只提交已确认的代码范围，成功后清空草稿", async () => {
    const { state, api, scope } = await setup();
    const reference = {
      kind: "file" as const,
      path: "src/main.ts",
      startLine: 2,
      endLine: 3,
      revision: "A".repeat(64),
    };
    state.sources.value = [{ reference, size: 20 }];
    state.prompt.value = "review";
    await state.refresh();
    expect(state.sourceSize.value).toBe(20);
    await state.send();
    expect(api.createSession).toHaveBeenCalledWith(
      "ws",
      expect.objectContaining({ references: [reference] }),
    );
    expect(state.sources.value).toEqual([]);
    scope.stop();
  });
  it("自定义 AI 须明确选择场景，忽略默认模型，不发送本机参数，撤权即停", async () => {
    const { state, scope, api, customAllowed } = await setup();
    const catalog = createCatalog("custom");
    catalog.protocol = "mistyberry-ai";
    catalog.models[0]!.efforts = [];
    api.discoverEngine.mockResolvedValue(catalog);
    api.createSession.mockRejectedValueOnce(new Error("服务不可用"));
    state.select(null, "custom");
    state.params.value.apiMode = "assistant";
    state.prompt.value = "只聊天";
    expect(state.canSend.value).toBe(false);
    customAllowed.value = true;
    await nextTick();
    expect(state.discovery.issue.value).toContain("请选择");
    state.params.value.model = "model";
    await state.send();
    expect(api.createSession).toHaveBeenCalledWith("ws", {
      model: "model",
      engine: "custom",
      initialPrompt: "只聊天",
      apiMode: "assistant",
      mode: "plan",
      native: true,
      clientRequestId: expect.any(String),
    });
    customAllowed.value = false;
    expect(state.canSend.value).toBe(false);
    expect(state.discovery.catalog.value).toBeUndefined();
    scope.stop();
  });
  it("直连侧聊保留原文并拒绝引用或隐式指令", async () => {
    const { state, scope, api, customAllowed } = await setup();
    const catalog = createCatalog("custom");
    catalog.models[0]!.efforts = [];
    api.discoverEngine.mockResolvedValue(catalog);
    api.createSession.mockRejectedValueOnce(new Error("offline"));
    customAllowed.value = true;
    state.select(null, "custom");
    state.params.value.apiMode = "direct";
    state.params.value.model = "model";
    state.prompt.value = "  /compact\n";
    await nextTick();
    state.quotes.value = [{ ...quote, destination: "custom" }];
    expect(state.canSend.value).toBe(false);
    state.quotes.value = [];
    await state.send();
    expect(api.createSession).toHaveBeenCalledWith("ws", {
      model: "model",
      engine: "custom",
      apiMode: "direct",
      mode: "plan",
      native: true,
      initialPrompt: "  /compact\n",
      clientRequestId: expect.any(String),
    });
    scope.stop();
  });
  it("将 textarea 选区还原到 UTF16 原文坐标，跳过畸形历史数据", () => {
    const text = "😃\r\nA\r\nBC";
    expect(originalRange(text, 3, 6)).toEqual({ offset: 4, length: 4 });
    expect(originalRange(text, 1, 1)).toEqual({ offset: 0, length: text.length });
    expect(quoteSize([quote])).toBe(3);
    expect(eventQuotes([null, { startSequence: "1" }, quote.reference])).toEqual([
      "摘录 #2–3 · 3 字符",
    ]);
  });
  it("独立创建和续发，仅发送确认过的坐标，并固定本机规划模式", async () => {
    const { state, scope, main, api } = await setup();
    state.prompt.value = "问题";
    state.quotes.value = [quote];
    api.createSession.mockRejectedValueOnce(new Error("网络异常"));
    await state.send();
    expect(state.prompt.value).toBe("问题");
    await state.send();
    expect(api.createSession.mock.calls[0]).toEqual(api.createSession.mock.calls[1]);
    expect(api.createSession).toHaveBeenCalledWith(
      "ws",
      expect.objectContaining({
        initialPrompt: "问题",
        quotes: [quote.reference],
        native: true,
        mode: "plan",
        effort: "high",
      }),
    );
    expect(main.value).toBe("9");
    expect(state.id.value).toBe("1");
    expect(state.prompt.value).toBe("");
    expect(state.quotes.value).toEqual([]);
    state.prompt.value = "继续";
    await state.send();
    expect(api.sendTurn).toHaveBeenCalledWith(
      "1",
      expect.objectContaining({ prompt: "继续", expectedSequence: 1 }),
    );
    state.prompt.value = "/compact";
    expect(state.canSend.value).toBe(false);
    scope.stop();
  });
  it("收起停止轮询，恢复后同步，撤权清除草稿和摘录", async () => {
    vi.useFakeTimers();
    const { state, api, scope, visible, allowed } = await setup();
    try {
      api.sessionDetail.mockResolvedValue(detail({ ...current, status: "running" }));
      state.select("1");
      await nextTick();
      expect(state.running.value).toBe(true);
      state.prompt.value = "待发";
      state.quotes.value = [quote];
      visible.value = false;
      await vi.advanceTimersByTimeAsync(2200);
      expect(api.sessionEvents).not.toHaveBeenCalled();
      expect(state.messages.value).toHaveLength(0);
      visible.value = true;
      await nextTick();
      expect(state.messages.value).toHaveLength(1);
      expect(state.prompt.value).toBe("待发");
      expect(api.sessionDetail).toHaveBeenCalledTimes(2);
      await state.interrupt();
      expect(api.interruptSession).toHaveBeenCalledWith("1");
      allowed.value = false;
      allowed.value = true;
      state.select("1");
      expect(state.prompt.value).toBe("");
      expect(state.quotes.value).toEqual([]);
    } finally {
      scope.stop();
      vi.useRealTimers();
    }
  });
  it("忽略切换工作区后迟到的回执，不把主会话用作侧聊", async () => {
    const { state, api, scope, workspace, publish, main } = await setup();
    state.select(main.value);
    expect(api.sessionDetail).not.toHaveBeenCalled();
    let finish!: (s: DesktopDevSession) => void;
    api.createSession.mockReturnValueOnce(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    state.prompt.value = "旧草稿";
    const request = state.send();
    workspace.value = "ws2";
    state.prompt.value = "新草稿";
    finish(current);
    await request;
    expect(state.id.value).toBeNull();
    expect(state.prompt.value).toBe("新草稿");
    expect(publish).not.toHaveBeenCalled();
    scope.stop();
  });
});
