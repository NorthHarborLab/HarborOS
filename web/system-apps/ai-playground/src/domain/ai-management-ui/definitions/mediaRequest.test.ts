import type { DesktopAiMediaTest } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  buildMediaTestRequest,
  mediaConfigurationIssues,
  mediaInputImageUrlIssue,
  mediaTestKind,
  mediaTestTerminal,
  safeMediaOutputs,
  safeMediaOutputsWithIndex,
  supportedImageSizePresets,
  supportedVideoDurationRange,
} from "./mediaRequest";
import { defaultConfiguration, testDefinition } from "./testTypes";

it("builds kind-specific media requests without sending unrelated parameters", () => {
  const configuration = defaultConfiguration();
  configuration.model = "image.primary";
  configuration.mediaSeed = -1;

  expect(
    buildMediaTestRequest(
      "00000000-0000-4000-8000-000000000001",
      configuration,
      testDefinition("image-generation"),
      "  一艘海边的小船  ",
    ),
  ).toEqual({
    kind: "image",
    model: "image.primary",
    prompt: "一艘海边的小船",
    requestId: "00000000-0000-4000-8000-000000000001",
    scene: "ai.test.image-generation",
    size: "2K",
    watermark: true,
  });
  expect(
    buildMediaTestRequest(
      "00000000-0000-4000-8000-000000000002",
      configuration,
      testDefinition("video-generation"),
      "海浪缓慢移动",
    ),
  ).not.toHaveProperty("size");
  expect(
    buildMediaTestRequest(
      "00000000-0000-4000-8000-000000000002",
      configuration,
      testDefinition("video-generation"),
      "海浪缓慢移动",
    ),
  ).toHaveProperty("seed", -1);
});

it("builds a 3D request with only the required source image", () => {
  const configuration = {
    ...defaultConfiguration(),
    mediaInputImageUrl: "https://cdn.example.com/source.png",
    model: "seed3d.primary",
  };
  expect(
    buildMediaTestRequest(
      "00000000-0000-4000-8000-000000000003",
      configuration,
      testDefinition("3d-generation"),
      "",
    ),
  ).toEqual({
    inputImageUrl: configuration.mediaInputImageUrl,
    kind: "3d",
    model: "seed3d.primary",
    requestId: "00000000-0000-4000-8000-000000000003",
    scene: "ai.test.3d-generation",
  });
  expect(mediaInputImageUrlIssue(configuration.mediaInputImageUrl)).toBe("");
  expect(mediaInputImageUrlIssue("http://example.com/source.png")).toContain("绝对 HTTPS URL");
});

it("offers only the image sizes shared by the selected route order", () => {
  const candidates = [
    {
      capabilities: "ImageGeneration",
      id: "seedream.lite",
      upstreamModel: "doubao-seedream-5-0-260128",
    },
    {
      capabilities: "ImageGeneration",
      id: "seedream.pro",
      upstreamModel: "doubao-seedream-4-0",
    },
  ];

  expect(supportedImageSizePresets(candidates, "auto")).toEqual(["2K"]);
  expect(supportedImageSizePresets(candidates, "seedream.lite")).toEqual(["2K", "3K", "4K"]);
});

it("validates image and video parameter boundaries without inventing provider defaults", () => {
  const image = defaultConfiguration();
  image.mediaSize = "511x1024";
  expect(mediaConfigurationIssues(image, testDefinition("image-generation"), "生成图片")).toContain(
    "图片尺寸须为 1K、1.5K、2K、3K、4K 或 512–4096 的宽x高",
  );

  const video = defaultConfiguration();
  video.mediaDuration = 31;
  video.mediaSeed = 2_147_483_648;
  expect(mediaConfigurationIssues(video, testDefinition("video-generation"), "生成视频")).toEqual(
    expect.arrayContaining([
      "视频时长须为 4 到 30 秒的整数",
      "随机种子须为 -1 到 2147483647 的整数，或留空使用供应商默认值",
    ]),
  );
});

it("uses the resolved route order and explicit upstream model for video duration", () => {
  const candidates = [
    { id: "video.fast", upstreamModel: "doubao-seedance-1-0-pro-fast-251015" },
    { id: "video.long", upstreamModel: "doubao-seedance-2-5-pro-test" },
    { id: "video.medium", upstreamModel: "doubao-seedance-2-0-pro-test" },
  ];
  expect(supportedVideoDurationRange(candidates, "auto")).toEqual({
    minimum: 2,
    maximum: 12,
    modelKnown: true,
  });
  expect(supportedVideoDurationRange(candidates, "video.long").maximum).toBe(30);
  expect(supportedVideoDurationRange(candidates, "video.medium").maximum).toBe(15);
  expect(supportedVideoDurationRange([...candidates].reverse(), "auto").maximum).toBe(15);
  expect(supportedVideoDurationRange([{ id: "unknown" }], "auto").modelKnown).toBe(false);
});

it("rejects 15 and 20 seconds for Seedance 1.0 while keeping the user's draft", () => {
  const candidates = [{ id: "video.fast", upstreamModel: "doubao-seedance-1-0-pro-fast-251015" }];
  const configuration = { ...defaultConfiguration(), model: "video.fast" };
  for (const duration of [15, 20]) {
    configuration.mediaDuration = duration;
    expect(
      mediaConfigurationIssues(
        configuration,
        testDefinition("video-generation"),
        "生成视频",
        candidates,
      ),
    ).toContain("视频时长须为 2 到 12 秒的整数");
    expect(configuration.mediaDuration).toBe(duration);
  }
  for (const duration of [2, 12]) {
    configuration.mediaDuration = duration;
    expect(
      mediaConfigurationIssues(
        configuration,
        testDefinition("video-generation"),
        "生成视频",
        candidates,
      ),
    ).toEqual([]);
  }
});

it("accepts only projected absolute HTTPS outputs and treats unknown as terminal", () => {
  const item = {
    createdAt: "2026-10-18T00:00:00Z",
    id: "media.one",
    kind: "image",
    outputs: [
      { type: "image", url: "https://cdn.example.com/generated.png" },
      { type: "image", url: "http://cdn.example.com/insecure.png" },
    ],
    requestId: "00000000-0000-4000-8000-000000000001",
    status: "unknown",
  } satisfies DesktopAiMediaTest;

  expect(mediaTestTerminal(item)).toBe(true);
  expect(mediaTestKind(item)).toBe("image-generation");
  expect(safeMediaOutputs(item, ["outputs"])).toEqual([item.outputs?.[0]]);
  expect(safeMediaOutputsWithIndex(item, ["outputs"])).toEqual([
    { index: 0, output: item.outputs?.[0] },
  ]);
  expect(safeMediaOutputs(item, [])).toEqual([]);
});

it("preserves the original output index after unsafe entries are filtered", () => {
  const item = {
    createdAt: "2026-10-18T00:00:00Z",
    id: "media.video",
    kind: "video",
    outputs: [
      { type: "video", url: "http://cdn.example.com/rejected.mp4" },
      { type: "video", url: "https://cdn.example.com/accepted.mp4" },
    ],
    requestId: "00000000-0000-4000-8000-000000000002",
    status: "succeeded",
  } satisfies DesktopAiMediaTest;

  expect(safeMediaOutputsWithIndex(item, ["outputs"])).toEqual([
    { index: 1, output: item.outputs?.[1] },
  ]);
});
