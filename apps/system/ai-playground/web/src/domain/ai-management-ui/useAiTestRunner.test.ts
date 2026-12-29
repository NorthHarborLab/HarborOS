import { beforeEach, expect, it, vi } from "vitest";

const sdk = vi.hoisted(() => ({
  batch: vi.fn().mockResolvedValue(undefined),
  createMediaTest: vi.fn(),
  destroy: vi.fn(),
  initialize: vi.fn().mockResolvedValue({}),
  list: vi.fn().mockResolvedValue({ cursor: null, items: [] }),
  mediaTest: vi.fn(),
  models: vi.fn().mockResolvedValue({ items: [] }),
  permissionsCan: vi.fn().mockResolvedValue(true),
  question: vi.fn().mockResolvedValue(true),
  status: vi.fn().mockResolvedValue({ backend: "opfs-sqlite", persistent: true }),
  tipError: vi.fn().mockResolvedValue(undefined),
  tipFailed: vi.fn().mockResolvedValue(undefined),
  tipInfo: vi.fn().mockResolvedValue(undefined),
  tipShow: vi.fn().mockResolvedValue(undefined),
  tipSuccess: vi.fn().mockResolvedValue(undefined),
  tipWarning: vi.fn().mockResolvedValue(undefined),
}));

vi.mock("./api", () => ({
  connectAi: () => ({
    aiAdmin: {
      createMediaTest: sdk.createMediaTest,
      mediaTest: sdk.mediaTest,
      models: sdk.models,
    },
    destroy: sdk.destroy,
    initialize: sdk.initialize,
    message: {
      confirm: vi.fn(),
      error: vi.fn(),
      failed: vi.fn(),
      info: vi.fn(),
      question: sdk.question,
      show: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    },
    permissions: { can: sdk.permissionsCan },
    storage: {
      batch: sdk.batch,
      get: vi.fn(),
      list: sdk.list,
      remove: vi.fn(),
      set: vi.fn(),
      status: sdk.status,
    },
    tip: {
      error: sdk.tipError,
      failed: sdk.tipFailed,
      info: sdk.tipInfo,
      show: sdk.tipShow,
      success: sdk.tipSuccess,
      warning: sdk.tipWarning,
    },
  }),
  errorMessage: (reason: unknown) => (reason instanceof Error ? reason.message : "操作失败"),
}));

import { useAiTestRunner } from "./useAiTestRunner";

beforeEach(() => {
  vi.clearAllMocks();
  sdk.initialize.mockResolvedValue({});
  sdk.permissionsCan.mockResolvedValue(true);
  sdk.models.mockResolvedValue({ items: [] });
  sdk.list.mockResolvedValue({ cursor: null, items: [] });
  sdk.status.mockResolvedValue({ backend: "opfs-sqlite", persistent: true });
});

it("switches a direct composer image to the vision route while preserving text configuration", () => {
  const runner = useAiTestRunner();
  runner.updateConfiguration({
    ...runner.configuration.value,
    contextEnabled: false,
    system: "保留的系统提示",
  });

  runner.attachComposerImage({
    dataUrl: "data:image/png;base64,AAAA",
    height: 64,
    name: "sample.png",
    size: 128,
    type: "image/png",
    width: 64,
  });

  expect(runner.selectedKind.value).toBe("vision");
  expect(runner.configuration.value.system).toBe("保留的系统提示");
  expect(runner.configuration.value.contextEnabled).toBe(false);
  expect(runner.configuration.value.uploadedImage?.name).toBe("sample.png");
});

it("restores a completed video task through GET without submitting a new generation", async () => {
  sdk.mediaTest.mockResolvedValue({
    item: {
      createdAt: "2026-10-18T03:00:00Z",
      id: "17f3e6e6-6c15-4702-9997-757fbf9def75",
      kind: "video",
      outputs: [{ type: "video", url: "https://cdn.example.com/result.mp4" }],
      requestId: "72ac121a-3500-45c6-9642-0c74298f5aa1",
      status: "succeeded",
    },
    readableFields: ["outputs"],
  });
  const runner = useAiTestRunner();
  await runner.initialize();

  await runner.restoreMediaTest("17f3e6e6-6c15-4702-9997-757fbf9def75");

  expect(sdk.mediaTest).toHaveBeenCalledOnce();
  expect(sdk.createMediaTest).not.toHaveBeenCalled();
  expect(runner.selectedKind.value).toBe("video-generation");
  expect(runner.turns.value).toHaveLength(1);
  expect(runner.turns.value[0]?.media?.id).toBe("17f3e6e6-6c15-4702-9997-757fbf9def75");
  expect(runner.turns.value[0]?.result.status).toBe("succeeded");
});

it("blocks an out-of-range automatic video request before calling the provider bridge and notifies via host tip", async () => {
  sdk.models.mockResolvedValue({
    items: [
      {
        id: "video.fast",
        upstreamModel: "doubao-seedance-1-0-pro-fast-251015",
        capabilities: "Video",
      },
    ],
  });
  const runner = useAiTestRunner();
  await runner.initialize();
  runner.selectKind("video-generation");
  runner.updateComposer("海浪缓慢移动");
  runner.updateConfiguration({ ...runner.configuration.value, mediaDuration: 20 });
  await runner.run();
  expect(runner.canRun.value).toBe(false);
  expect(runner.error.value).toBe("视频时长须为 2 到 12 秒的整数");
  expect(sdk.tipWarning).toHaveBeenCalledWith("视频时长须为 2 到 12 秒的整数");
  expect(sdk.createMediaTest).not.toHaveBeenCalled();
  expect(runner.configuration.value.mediaDuration).toBe(20);
  runner.updateConfiguration({ ...runner.configuration.value, mediaDuration: 12 });
  expect(runner.canRun.value).toBe(true);
});

it("notifies host feedback on catalog errors, restore failures, and conversation deletion", async () => {
  sdk.models.mockRejectedValueOnce(new Error("模型服务暂不可用"));
  const runner = useAiTestRunner();
  await runner.initialize();

  expect(sdk.tipError).toHaveBeenCalledWith("模型服务暂不可用");

  sdk.tipError.mockClear();
  sdk.mediaTest.mockRejectedValueOnce(new Error("任务不存在"));
  await expect(runner.restoreMediaTest("17f3e6e6-6c15-4702-9997-757fbf9def75")).rejects.toThrow(
    "任务不存在",
  );
  expect(sdk.tipError).toHaveBeenCalledWith("任务不存在");

  await runner.removeConversation({
    chunkCount: 1,
    conversationId: "conv-1",
    createdAt: "2026-10-18T01:00:00Z",
    kind: "text",
    storageId: "storage-1",
    title: "测试会话",
    updatedAt: "2026-10-18T01:00:00Z",
  });
  expect(sdk.question).toHaveBeenCalledOnce();
  expect(sdk.tipSuccess).toHaveBeenCalledOnce();
});
