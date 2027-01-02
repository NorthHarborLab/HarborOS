import { effectScope } from "vue";
import { describe, it, expect, vi } from "vitest";
import type {
  DesktopDevSession,
  DesktopDevSessionDetail,
  DesktopDevEngineCatalog,
  DesktopCreateDevSessionInput,
} from "@mistyberry/desktop-sdk";
import { parseNextPatch } from "./helpers/nextEdit";
import { useInlineEdit, type EditContext } from "./useInlineEdit";
import { checkEditSession, editingModel, editInput, replacementFrom } from "./helpers/inlineEdit";
const receiver = {
  engine: "codex",
  model: "m",
  name: "M",
  effort: "low",
  account: "local",
} as const;
const session: DesktopDevSession = {
  id: "1",
  workspaceId: "ws",
  projectId: "p",
  title: "Edit",
  engine: "codex",
  externalSessionId: null,
  status: "completed",
  model: "m",
  effort: "low",
  mode: "plan",
  pendingApproval: null,
  lastError: null,
  latestSequence: 3,
  lastSequence: 3,
  ownerAccountId: "o",
  createdAt: "",
  updatedAt: "",
};
function detail(...parts: string[]): DesktopDevSessionDetail {
  return {
    session,
    latestSequence: 3,
    nextSeq: 4,
    events: ["prompt", ...parts].map((content, index) => ({
      kind: index ? "assistant" : "user",
      sequence: index + 1,
      sessionId: "1",
      content,
      role: null,
      toolName: null,
      approvalId: null,
      payload: null,
      metadata: null,
      createdAt: "",
    })),
  };
}
function setup(next = false) {
  const scope = effectScope();
  const file = {
    etag: "v1",
    language: "typescript",
    start: 1,
    end: 2,
    path: "x.ts",
    dirty: true,
    text: "old",
    cursor: next ? { line: 1, column: 2, changedLines: [1] } : undefined,
    valid: vi.fn(() => true),
    apply: vi.fn(() => true),
  };
  const disk = {
    relativePath: file.path,
    rootPath: "root",
    name: file.path,
    content: "disk",
    etag: file.etag,
    isBinary: false,
    isTooLarge: false,
    language: file.language,
    readOnly: false,
    lineEnding: "lf" as const,
    sizeBytes: 4,
    gitStatus: null,
    updatedAt: "2026-12-20T00:00:00Z",
  };
  const readFile = vi.fn(async () => disk);
  const createSession = vi.fn<
    (workspace: string, input?: DesktopCreateDevSessionInput) => Promise<DesktopDevSession>
  >(async () => session);
  const sessionDetail = vi.fn(async () => detail('{"replacement":', '"new"}'));
  const interruptSession = vi.fn(async () => ({ ...session, status: "interrupted" as const }));
  const context: EditContext = {
    workspace: { key: "key", root: "root", id: "ws" },
    receiver,
    file,
    client: {
      devEditor: { readFile },
      devWorkbench: { createSession, sessionDetail, interruptSession },
    },
  };
  const applied = vi.fn(),
    publish = vi.fn();
  const edit = scope.run(() => useInlineEdit(context, publish, applied))!;
  edit.instruction.value = "replace";
  return {
    scope,
    file,
    disk,
    readFile,
    createSession,
    sessionDetail,
    interruptSession,
    edit,
    applied,
    publish,
  };
}
describe("编辑器提议", () => {
  it("合并乱序分片、保留空格、允许清空并拒绝额外文字和多轮", () => {
    const d = detail('```json\n{"replacement":', '"  x\\n"}\n```');
    d.events.reverse();
    expect(replacementFrom(d, "x")).toBe("  x\n");
    expect(replacementFrom(detail('{"replacement":""}'), "old")).toBe("");
    for (const invalid of [
      'try {"replacement":"x"}',
      "{}",
      '{"replacement":"a","replacement":"b"}',
      '{"replacement":null}',
      '{"replacement":"old"}',
      JSON.stringify({ replacement: "x".repeat(16001) }),
    ]) {
      expect(() => replacementFrom(detail(invalid), "old")).toThrow();
    }
    d.events.push({ ...d.events[0]!, kind: "user", sequence: 4 });
    expect(() => replacementFrom(d, "x")).toThrow();
  });
  it("拒绝其他会话、工作区、模型或升级模式的结果", () => {
    for (const row of [
      { ...session, workspaceId: "other" },
      { ...session, id: "other" },
      { ...session, model: "other" },
      { ...session, mode: "auto" as const },
    ]) {
      expect(() => checkEditSession(row, "ws", receiver, "1")).toThrow();
    }
  });
  it("自定义 AI 需要明确目标与可用额度，未开启工具和加速", () => {
    const catalog: DesktopDevEngineCatalog = {
      engine: "custom",
      protocol: "mistyberry-ai",
      accountType: null,
      models: [
        {
          id: "route",
          name: "scene",
          isDefault: true,
          efforts: [],
          defaultEffort: null,
          inputs: ["text"],
          serviceTiers: [],
        },
      ],
      modes: ["plan"],
      quotas: [],
      commands: [],
      capturedAt: "",
      warnings: [],
    };
    const params = {
      engine: "custom",
      effort: "low",
      model: "route",
      mode: "accept-edits",
      workspaceTools: true,
      serviceTier: "fast",
    } as const;
    expect(editingModel(params, catalog, false)).toBeUndefined();
    expect(editingModel({ ...params, model: "" }, catalog, true)).toBeUndefined();
    const custom = editingModel(params, catalog, true)!;
    expect(editingModel({ ...params, apiMode: "direct" }, catalog, true)).toBeUndefined();
    catalog.quotas.push({ name: "zero", remainingPercent: 0, resetsAt: null });
    expect(editingModel(params, catalog, true)).toBeUndefined();
    const f = setup();
    const input = editInput(f.file, "change", custom);
    expect(input).toEqual({
      mode: "plan",
      engine: "custom",
      apiMode: "assistant",
      model: "route",
      native: true,
      title: "AI 编辑选区",
      initialPrompt: expect.stringContaining('"unsaved":true'),
    });
    f.scope.stop();
  });
  it("两次核对磁盘且只有确认才替换，阻挡并发操作", async () => {
    const f = setup();
    await Promise.all([f.edit.generate(), f.edit.generate()]);
    expect(f.createSession).toHaveBeenCalledOnce();
    expect(f.file.apply).not.toHaveBeenCalled();
    expect(f.edit.replacement.value).toBe("new");
    await Promise.all([f.edit.apply(), f.edit.apply()]);
    expect(f.readFile).toHaveBeenCalledTimes(2);
    expect(f.file.apply).toHaveBeenCalledExactlyOnceWith("new");
    expect(f.applied).toHaveBeenCalledOnce();
    f.scope.stop();
  });
  it("磁盘冲突和内存变化均不允许覆盖", async () => {
    const f = setup();
    await f.edit.generate();
    f.disk.etag = "v2";
    await f.edit.apply();
    expect(f.edit.issue.value).toContain("核对磁盘");
    f.file.valid.mockReturnValue(false);
    await f.edit.apply();
    expect(f.edit.issue.value).toContain("编辑缓冲区");
    expect(f.file.apply).not.toHaveBeenCalled();
    f.scope.stop();
  });
  it("发送前撤权或对话框关闭会阻止后续发送和应用", async () => {
    const f = setup();
    f.disk.readOnly = true;
    await f.edit.generate();
    f.disk.readOnly = false;
    const pending = f.edit.generate();
    f.scope.stop();
    await pending;
    expect(f.createSession).not.toHaveBeenCalled();
    const g = setup();
    await g.edit.generate();
    const apply = g.edit.apply();
    g.scope.stop();
    await apply;
    expect(g.file.apply).not.toHaveBeenCalled();
  });
  it("派发失败时重用请求标识，主动重新生成会创建另一个请求", async () => {
    const f = setup();
    f.createSession.mockRejectedValueOnce(new Error("lost"));
    await f.edit.generate();
    await f.edit.generate();
    f.edit.revise();
    await f.edit.generate();
    const ids = f.createSession.mock.calls.map((row) => row[1]!.clientRequestId);
    expect(ids[0]).toBeTruthy();
    expect(ids[0]).toBe(ids[1]);
    expect(ids[2]).not.toBe(ids[1]);
    f.scope.stop();
  });
  it("轮询失败后只读取原会话，停止后不应用", async () => {
    const f = setup();
    f.sessionDetail
      .mockRejectedValueOnce(new Error("offline"))
      .mockResolvedValueOnce({ ...detail(), session: { ...session, status: "running" } })
      .mockResolvedValueOnce({ ...detail(), session: { ...session, status: "interrupted" } });
    await f.edit.generate();
    expect(f.edit.issue.value).toBeTruthy();
    f.edit.resume();
    await Promise.resolve();
    await f.edit.interrupt();
    expect(f.interruptSession).toHaveBeenCalledWith("1");
    expect(f.createSession).toHaveBeenCalledOnce();
    expect(f.edit.running.value).toBe(false);
    expect(f.edit.replacement.value).toBeUndefined();
    f.scope.stop();
  });
});

describe("预测下一处编辑", () => {
  it("只传明确预览的上下文和行号，定位 CRLF 和表情后的多行原文", () => {
    const f = setup(true);
    const file = {
      ...f.file,
      text: "first\r\n🏠 old\r\nend",
      start: 8,
      end: 10,
      cursor: { line: 9, column: 4, changedLines: [9] },
    };
    const request = editInput(file, "rename", receiver);
    expect(request.title).toBe("AI 下一处编辑");
    expect(request.initialPrompt).toContain('"changedLines":[9]');
    expect(request.initialPrompt).not.toContain("v1");
    expect(request.workspaceTools).toBeUndefined();
    expect(request.mode).toBe("plan");
    expect(
      parseNextPatch(file, JSON.stringify({ before: "old\nend", replacement: "new" })).range,
    ).toEqual({ startLineNumber: 9, startColumn: 4, endLineNumber: 10, endColumn: 4 });
    f.scope.stop();
  });
  it("插入限定在原光标，不接受半个代理对", () => {
    const f = setup(true);
    const source = JSON.stringify({ before: "", replacement: "todo" });
    expect(parseNextPatch(f.file, source).range).toEqual({
      startLineNumber: 1,
      startColumn: 2,
      endLineNumber: 1,
      endColumn: 2,
    });
    expect(() => parseNextPatch({ ...f.file, text: "🏠" }, source)).toThrow();
    f.scope.stop();
  });
  it("无法定位、重叠匹配、无变化、多字段和超长内容拒绝应用", () => {
    const f = setup(true);
    const file = { ...f.file, text: "aaaaa" };
    for (const raw of [
      '{"before":"aa","replacement":"t"}',
      '{"before":"xyz","replacement":"t"}',
      '{"before":"","replacement":""}',
      '{"before":"aaaaa","replacement":"aaaaa"}',
      '{"before":"","replacement":"t","replacement":"u"}',
      '{"before":"","replacement":"t","path":"other"}',
      JSON.stringify({ before: "", replacement: "t".repeat(4097) }),
      JSON.stringify({ before: "", replacement: "\n".repeat(60) }),
      JSON.stringify({ before: "", replacement: "\ud800" }),
      JSON.stringify({ before: "", replacement: "\0" }),
    ])
      expect(() => parseNextPatch(file, raw)).toThrow();
    f.scope.stop();
  });
  it("只应用本次补丁，调整要求清除旧建议", async () => {
    const f = setup(true);
    f.sessionDetail.mockResolvedValue(detail('{"before":"old","replacement":"new"}'));
    await f.edit.generate();
    expect(f.file.apply).not.toHaveBeenCalled();
    const patch = f.edit.patch.value;
    expect(patch?.before).toBe("old");
    await f.edit.apply();
    expect(f.file.apply).toHaveBeenCalledWith("new", patch);
    f.edit.revise();
    expect(f.edit.patch.value).toBeUndefined();
    f.scope.stop();
  });
  it("应用前磁盘或缓冲区变化均拒绝", async () => {
    for (const disk of [true, false]) {
      const f = setup(true);
      f.sessionDetail.mockResolvedValue(detail('{"before":"old","replacement":"new"}'));
      await f.edit.generate();
      if (disk) f.disk.etag = "changed";
      else f.file.valid.mockReturnValue(false);
      await f.edit.apply();
      expect(f.file.apply).not.toHaveBeenCalled();
      expect(f.edit.issue.value).toBeTruthy();
      f.scope.stop();
    }
  });
});
