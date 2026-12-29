import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { agentFeedback } from "./agentFeedback";
import { effectScope, shallowReactive } from "vue";
import { useIsolatedAgent, type IsolatedAgentAccess } from "./useIsolatedAgent";

const stops: Array<() => void> = [];
beforeEach(() => {
  vi.spyOn(agentFeedback.tip, "error").mockResolvedValue(undefined);
  vi.spyOn(agentFeedback.tip, "info").mockResolvedValue(undefined);
  vi.spyOn(agentFeedback.tip, "success").mockResolvedValue(undefined);
});
afterEach(() => {
  vi.restoreAllMocks();
  stops.splice(0).forEach((stop) => stop());
});
const version = "B".repeat(64);

function setup() {
  const preview = vi.fn<IsolatedAgentAccess["api"]["previewIsolatedAgent"]>(
    async (workspaceId, input) => ({
      workspaceId,
      engine: input.engine,
      runId: input.runId,
      profile: "offline-test",
      network: "offline",
      revision: version,
      files: input.paths.map((path) => ({ path, sizeBytes: 3 })),
    }),
  );
  const run = vi.fn<IsolatedAgentAccess["api"]["runIsolatedAgent"]>(
    async (workspaceId, input, revision) => ({
      workspaceId,
      engine: input.engine,
      runId: input.runId,
      revision,
      output: "报告",
      changes: input.paths.map((path) => ({ path, before: "甲", after: "乙" })),
    }),
  );
  const cancel = vi.fn<IsolatedAgentAccess["api"]["cancelIsolatedAgent"]>(async () => {});
  const file = {
    rootPath: "/repo",
    relativePath: "src/a.ts",
    name: "a.ts",
    language: "typescript",
    content: "甲",
    etag: "A".repeat(64),
    sizeBytes: 3,
    isBinary: false,
    isTooLarge: false,
    readOnly: false,
    gitStatus: null,
    lineEnding: "lf" as const,
    updatedAt: "2026-12-01T00:00:00Z",
  };
  const read = vi.fn<IsolatedAgentAccess["editor"]["readFile"]>(async (_root, path) => ({
    ...file,
    relativePath: path,
  }));
  const write = vi.fn<IsolatedAgentAccess["editor"]["writeFile"]>(async (input) => ({
    ...file,
    relativePath: input.relativePath,
    etag: version,
  }));
  const props = shallowReactive<IsolatedAgentAccess>({
    workspaceId: "41",
    root: "/repo",
    api: { previewIsolatedAgent: preview, runIsolatedAgent: run, cancelIsolatedAgent: cancel },
    editor: { readFile: read, writeFile: write },
    dirty: false,
    writable: true,
    currentPath: file.relativePath,
    defaultEngine: "agy",
  });
  const scope = effectScope();
  const applied = vi.fn();
  const dialog = scope.run(() => useIsolatedAgent(props, applied))!;
  stops.push(() => scope.stop());
  dialog.prompt.value = "检查测试";
  return { dialog, scope, props, preview, run, cancel, read, write, applied, file };
}

async function completed() {
  const f = setup();
  f.dialog.paths.value = "src/a.ts\nsrc/b.ts";
  await f.dialog.preview();
  f.dialog.confirmed.value = true;
  await f.dialog.run();
  f.dialog.diffReady.value = true;
  f.dialog.confirmed.value = true;
  return f;
}

describe("隔离 Agent 单轮审批", () => {
  it.each([
    "",
    "/tmp/a",
    "a/../b",
    ".env",
    "a\\b",
    "id_rsa",
    "src/CREDENTIALS.json",
    "src/a.pem",
    "a\na",
    Array.from({ length: 17 }, (_, i) => String(i)).join("\n"),
  ])("提交前拒绝不安全或超量的路径 #%#", async (paths) => {
    const { dialog, preview } = setup();
    dialog.paths.value = paths;
    await dialog.preview();
    expect(preview).not.toHaveBeenCalled();
    expect(dialog.issue.value).toContain("相对路径");
    expect(agentFeedback.tip.error).toHaveBeenCalledWith(dialog.issue.value);
  });
  it("输入有界，重审时重新分配编号，执行只使用确认的预览快照", async () => {
    const { dialog, preview, run, write } = setup();
    dialog.prompt.value = "a".repeat(8001);
    await dialog.preview();
    expect(preview).not.toHaveBeenCalled();
    dialog.prompt.value = "检查测试";
    await dialog.preview();
    const first = dialog.review.value!.input;
    expect(first.runId).toMatch(/^[0-9a-f]{32}$/u);
    expect(first.paths).toEqual(["src/a.ts"]);
    await dialog.run();
    expect(run).not.toHaveBeenCalled();
    dialog.edit();
    dialog.engine.value = "codex";
    await Promise.all([dialog.preview(), dialog.preview()]);
    const next = dialog.review.value!.input;
    expect(preview).toHaveBeenCalledTimes(2);
    expect(next.engine).toBe("codex");
    expect(next.runId).not.toBe(first.runId);
    dialog.confirmed.value = true;
    await Promise.all([dialog.run(), dialog.run()]);
    expect(run.mock.calls).toEqual([["41", next, version]]);
    expect(dialog.result.value?.output).toBe("报告");
    expect(write).not.toHaveBeenCalled();
  });
  it.each(["路径", "大小", "工作区"])("预览拒绝与输入不符的%s", async (kind) => {
    const { dialog, preview, run } = setup();
    preview.mockImplementationOnce(async (workspaceId, input) => ({
      engine: input.engine,
      workspaceId: kind === "工作区" ? "42" : workspaceId,
      runId: input.runId,
      profile: "test",
      network: "proxy",
      revision: version,
      files: [
        { path: kind === "路径" ? "other.ts" : "src/a.ts", sizeBytes: kind === "大小" ? 65537 : 3 },
      ],
    }));
    await dialog.preview();
    dialog.confirmed.value = true;
    await dialog.run();
    expect(dialog.review.value).toBeUndefined();
    expect(run).not.toHaveBeenCalled();
  });
  it.each(["路径", "重复", "版本", "原文", "引擎"])("丢弃结果的%s异常并要求重审", async (kind) => {
    const { dialog, run } = setup();
    await dialog.preview();
    run.mockImplementationOnce(async (workspaceId, input, revision) => {
      const item = {
        path: kind === "路径" ? "else.ts" : "src/a.ts",
        before: kind === "原文" ? "mismatch" : "甲",
        after: "乙",
      };
      return {
        workspaceId,
        engine: kind === "引擎" ? "codex" : input.engine,
        runId: input.runId,
        revision: kind === "版本" ? "Z" : revision,
        output: "stale",
        changes: kind === "重复" ? [item, item] : [item],
      };
    });
    dialog.confirmed.value = true;
    await dialog.run();
    expect(dialog.review.value).toBeUndefined();
    expect(dialog.result.value).toBeUndefined();
    expect(dialog.issue.value).toContain("丢弃");
  });
  it("停止后阻止旧结果，重复停止不重复发送", async () => {
    const { dialog, cancel } = setup();
    await dialog.preview();
    const id = dialog.review.value!.input.runId;
    dialog.confirmed.value = true;
    const pending = dialog.run();
    await Promise.all([dialog.cancel(), dialog.cancel(), pending]);
    expect(cancel.mock.calls).toEqual([["41", id]]);
    expect(agentFeedback.tip.info).toHaveBeenCalledOnce();
    expect(dialog.result.value).toBeUndefined();
  });
  it.each(["卸载", "工作区", "权限"])("%s变化立即取消并清理未完成的任务", async (reason) => {
    const { dialog, props, cancel, scope } = setup();
    await dialog.preview();
    dialog.confirmed.value = true;
    const pending = dialog.run();
    if (reason === "卸载") scope.stop();
    else if (reason === "权限") props.writable = false;
    else props.workspaceId = "42";
    await pending;
    expect(cancel).toHaveBeenCalledTimes(1);
    expect(dialog.review.value).toBeUndefined();
    expect(dialog.result.value).toBeUndefined();
    expect(dialog.prompt.value).toBe("");
  });
  it("关闭后忽略迟到的预览", async () => {
    const { dialog, scope } = setup();
    const pending = dialog.preview();
    scope.stop();
    await pending;
    expect(dialog.review.value).toBeUndefined();
  });
  it("运行前版本冲突清除确认，不自动重试", async () => {
    const { dialog, run } = setup();
    run.mockRejectedValueOnce({ status: 409, message: "private" });
    await dialog.preview();
    dialog.confirmed.value = true;
    await dialog.run();
    await dialog.run();
    expect(dialog.review.value).toBeUndefined();
    expect(dialog.issue.value).toContain("重新预览");
    expect(run).toHaveBeenCalledOnce();
  });
  it("展示差异后逐项确认，带当前 etag 写入，阻止连击", async () => {
    const { dialog, write, applied, file } = await completed();
    await Promise.all([dialog.write(), dialog.write()]);
    expect(write.mock.calls).toEqual([
      [{ rootPath: "/repo", relativePath: "src/a.ts", content: "乙", expectedEtag: file.etag }],
    ]);
    expect(applied).toHaveBeenCalledOnce();
    expect(agentFeedback.tip.success).toHaveBeenCalledOnce();
    dialog.confirmed.value = true;
    await dialog.write();
    dialog.selected.value = "src/b.ts";
    expect(dialog.confirmed.value).toBe(false);
    expect(dialog.diffReady.value).toBe(false);
    dialog.confirmed.value = true;
    await dialog.write();
    expect(write).toHaveBeenCalledOnce();
    dialog.diffReady.value = true;
    await dialog.write();
    expect(write).toHaveBeenCalledTimes(2);
    expect(dialog.saved.value.size).toBe(2);
  });
  it.each([
    { content: "new" },
    { sizeBytes: 6 },
    { relativePath: "other.ts" },
    { rootPath: "/else" },
    { etag: "" },
    { isBinary: true },
    { isTooLarge: true },
    { readOnly: true },
  ])("写回前复核磁盘状态 %o", async (invalid) => {
    const { dialog, read, file, write } = await completed();
    read.mockResolvedValueOnce({ ...file, ...invalid });
    await dialog.write();
    expect(write).not.toHaveBeenCalled();
    expect(dialog.issue.value).toContain("未写回");
  });
  it.each(["草稿", "撤权", "切换"])("读取磁盘过程中%s不允许继续写回", async (kind) => {
    const { dialog, props, write } = await completed();
    const pending = dialog.write();
    if (kind === "草稿") props.dirty = true;
    else if (kind === "撤权") props.writable = false;
    else props.root = "/other";
    await pending;
    expect(write).not.toHaveBeenCalled();
    if (kind !== "草稿") expect(dialog.result.value).toBeUndefined();
  });
  it("写入竞态冲突要求重新确认，拒绝强制覆盖", async () => {
    const { dialog, write, applied } = await completed();
    write.mockRejectedValueOnce({ status: 409 });
    await dialog.write();
    await dialog.write();
    expect(write).toHaveBeenCalledOnce();
    expect(applied).not.toHaveBeenCalled();
    expect(dialog.issue.value).toContain("重新预览");
  });
});
