import type { DesktopDevEngineCatalog, DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import { effectScope, ref } from "vue";
import { describe, expect, it, vi } from "vitest";
import type { ComposerParameters } from "./definitions/types";
import {
  segmentRequest,
  useHandoff,
  canStageHandoff,
  type Handoff,
  type HandoffSource,
} from "./useHandoff";
import { usePromptDrafts } from "./usePromptDrafts";
import { useEngineCatalog } from "./useEngineCatalog";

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

function pendingCatalog() {
  let resolve!: (catalog: DesktopDevEngineCatalog) => void;
  const promise = new Promise<DesktopDevEngineCatalog>((finish) => {
    resolve = finish;
  });
  return { promise, resolve };
}

describe("原生引擎目录", () => {
  it("自定义模型必须明确声明工作区工具能力", async () => {
    const params = ref<ComposerParameters>({
      engine: "custom",
      apiMode: "assistant",
      model: "model",
      mode: "plan",
      effort: "high",
      workspaceTools: true,
    });
    const catalog = createCatalog("custom");
    catalog.protocol = "mistyberry-ai";
    const scope = effectScope();
    const state = scope.run(() =>
      useEngineCatalog(
        () => "1",
        ref(true),
        params,
        async () => catalog,
      ),
    )!;
    await Promise.resolve();
    expect(state.issue.value).toContain("不支持工作区工具");
    catalog.models[0]!.workspaceTools = true;
    state.refresh();
    await Promise.resolve();
    expect(state.issue.value).toBe("");
    params.value.mode = "accept-edits";
    expect(state.issue.value).toContain("执行模式");
    catalog.modes.push("accept-edits");
    state.refresh();
    await Promise.resolve();
    expect(state.issue.value).toBe("");
    params.value.workspaceTools = false;
    expect(state.issue.value).toContain("确认本轮编辑权限");
    scope.stop();
  });
  it("切换工作区、撤权或离开后丢弃晚到的旧响应", async () => {
    const workspace = ref("1");
    const execute = ref(false);
    const params = ref<ComposerParameters>({
      engine: "agy",
      model: "",
      effort: "high",
      mode: "plan",
    });
    const first = pendingCatalog();
    const second = pendingCatalog();
    const discover = vi
      .fn()
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise)
      .mockResolvedValue(createCatalog("agy"));
    const scope = effectScope();
    const state = scope.run(() =>
      useEngineCatalog(() => workspace.value, execute, params, discover),
    )!;
    expect(discover).not.toHaveBeenCalled();
    execute.value = true;
    workspace.value = "2";
    expect(discover).toHaveBeenLastCalledWith("2", "agy");
    first.resolve(createCatalog("agy"));
    await first.promise;
    expect(state.catalog.value).toBeUndefined();
    expect(state.loading.value).toBe(true);
    execute.value = false;
    second.resolve(createCatalog("agy"));
    await second.promise;
    expect(state.catalog.value).toBeUndefined();
    expect(state.loading.value).toBe(false);
    execute.value = true;
    scope.stop();
    await Promise.resolve();
    expect(state.catalog.value).toBeUndefined();
  });

  it("错误必须手动刷新，缺少可选额度不阻断，未核验的参数禁止发送", async () => {
    const params = ref<ComposerParameters>({
      engine: "codex",
      model: "",
      effort: "max",
      mode: "plan",
    });
    const discover = vi
      .fn()
      .mockRejectedValueOnce(new Error("未登录"))
      .mockResolvedValue(createCatalog("codex"));
    const scope = effectScope();
    const state = scope.run(() => useEngineCatalog(() => "7", ref(true), params, discover))!;
    await Promise.resolve();
    expect(state.issue.value).toBe("未登录");
    expect(params.value.projectKey).toBeUndefined();
    state.refresh();
    await Promise.resolve();
    expect(discover).toHaveBeenLastCalledWith("7", "codex", true);
    expect(state.issue.value).toBe("");
    expect(state.selected.value?.id).toBe("model");
    params.value.serviceTier = "ultrafast";
    expect(state.issue.value).toContain("加速档");
    params.value.serviceTier = "priority";
    expect(state.issue.value).toBe("");
    params.value.effort = "ultra";
    expect(state.issue.value).toContain("强度");
    params.value.mode = "auto";
    expect(state.issue.value).toContain("执行模式");
    params.value.model = "expired";
    expect(state.issue.value).toContain("模型");
    scope.stop();
  });
});

describe("跨引擎交接", () => {
  const session = { id: "11", workspaceId: "22", engine: "agy" } as HandoffSource["session"];
  it("不能接收上次引擎的延迟结果，不替用户选择，撤权后清空", async () => {
    const slow = pendingCatalog();
    const custom = ref(true);
    const scope = effectScope();
    const state = scope.run(() =>
      useHandoff(() => ({
        session,
        sequence: 3,
        custom: custom.value,
        api: {
          discoverEngine: async (_, engine) =>
            engine === "codex" ? slow.promise : createCatalog(engine),
        },
      })),
    )!;
    expect(state.options.value).toEqual(["codex", "opencode", "cursor", "custom"]);
    state.engine.value = "codex";
    state.engine.value = "custom";
    slow.resolve(createCatalog("codex"));
    await vi.waitFor(() => expect(state.catalog.value?.engine).toBe("custom"));
    expect(state.target.value).toBeUndefined();
    state.model.value = "model";
    expect(state.target.value).toEqual({
      engine: "custom",
      apiMode: "assistant",
      mode: "plan",
      model: "model",
      effort: "high",
    });
    custom.value = false;
    expect(state.target.value).toBeUndefined();
    expect(state.options.value).toEqual(["codex", "opencode", "cursor"]);
    expect(state.catalog.value).toBeUndefined();
    scope.stop();
  });
  it("额度用尽时不给出目标，刷新后仍须选择", async () => {
    const scope = effectScope(),
      catalog = createCatalog("custom");
    catalog.quotas = [{ name: "day", remainingPercent: 0, resetsAt: null }];
    const state = scope.run(() =>
      useHandoff(() => ({
        session,
        sequence: 3,
        custom: true,
        api: { discoverEngine: async () => catalog },
      })),
    )!;
    state.engine.value = "custom";
    await vi.waitFor(() => expect(state.issue.value).toContain("额度"));
    expect(state.catalog.value).toBeUndefined();
    catalog.quotas = [];
    state.refresh();
    await vi.waitFor(() => expect(state.catalog.value).toBeDefined());
    expect(state.target.value).toBeUndefined();
    scope.stop();
  });
  it("拒绝来源错位、未授权目标、项目密钥或携带工具", () => {
    const item: Handoff = {
      destination: "custom",
      reference: {
        sessionId: "11",
        startSequence: 3,
        endSequence: 3,
        offset: 0,
        length: 3,
        revision: "rev",
      },
      label: "摘录",
      target: { engine: "custom", mode: "plan", model: "model", effort: "medium" },
    };
    const next = { ...item, sourceEngine: session.engine, prompt: " go ", expectedSequence: 4 };
    expect(segmentRequest(next, session, true, 4)).toEqual({
      engine: "custom",
      apiMode: "assistant",
      sourceEngine: "agy",
      model: "model",
      prompt: "go",
      expectedSequence: 4,
      reference: item.reference,
    });
    expect(() => segmentRequest(next, session, true, 5)).toThrow();
    expect(() => segmentRequest(next, session, false, 4)).toThrow();
    expect(() => segmentRequest({ ...next, prompt: " " }, session, true, 4)).toThrow();
    expect(() => segmentRequest(next, { ...session, engine: "codex" }, true, 4)).toThrow();
    expect(canStageHandoff(item, session, true)).toBe(true);
    expect(canStageHandoff(item, { ...session, id: "12" }, true)).toBe(false);
    expect(canStageHandoff(item, session, false)).toBe(false);
    for (const option of [{ projectKey: true }, { workspaceTools: true }])
      expect(
        canStageHandoff({ ...item, target: { ...item.target, ...option } }, session, true),
      ).toBe(false);
  });
  it("在来源会话检测同工作区未发草稿，撤权清空", () => {
    const scope = effectScope(),
      workspace = ref("22"),
      selected = ref<string | null>(null),
      allowed = ref(true);
    const text = scope.run(() => usePromptDrafts(workspace, selected, allowed))!;
    text.value = "保留";
    selected.value = "11";
    expect(text.hasNewDraft()).toBe(true);
    expect(text.value).toBe("");
    workspace.value = "23";
    expect(text.hasNewDraft()).toBe(false);
    workspace.value = "22";
    selected.value = null;
    expect(text.value).toBe("保留");
    allowed.value = false;
    allowed.value = true;
    expect(text.hasNewDraft()).toBe(false);
    scope.stop();
  });
});

describe("MistyBerry.AI 统一缓存透传与跨引擎刷新", () => {
  it("useHandoff 手动刷新向 discoverEngine 透传 refresh 标志", async () => {
    const handoffSession = {
      id: "11",
      workspaceId: "22",
      engine: "agy",
    } as HandoffSource["session"];
    const discoverEngine = vi.fn(async () => createCatalog("codex"));
    const scope = effectScope();
    const state = scope.run(() =>
      useHandoff(() => ({
        session: handoffSession,
        sequence: 3,
        custom: false,
        api: { discoverEngine },
      })),
    )!;
    state.engine.value = "codex";
    await vi.waitFor(() => expect(state.catalog.value?.engine).toBe("codex"));
    expect(discoverEngine).toHaveBeenLastCalledWith("22", "codex");
    state.refresh();
    await vi.waitFor(() => expect(discoverEngine).toHaveBeenCalledTimes(2));
    expect(discoverEngine).toHaveBeenLastCalledWith("22", "codex", { refresh: true });
    scope.stop();
  });
});
