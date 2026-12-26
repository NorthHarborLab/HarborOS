import { expect, it } from "vitest";
import {
  buildEmbeddingRequest,
  embeddingConfigurationIssues,
  embeddingRequestByteLength,
} from "./embeddingRequest";
import { defaultConfiguration, testDefinition } from "./testTypes";

it("builds route-bound text embeddings with explicit output options", () => {
  const configuration = {
    ...defaultConfiguration(),
    embeddingDimensions: 2048 as const,
    embeddingInstructions: "用于中文语义检索",
    embeddingMultiVector: true,
    embeddingSparse: true,
    model: "embedding.primary",
  };

  expect(
    buildEmbeddingRequest(
      "00000000-0000-4000-8000-000000000001",
      configuration,
      testDefinition("embedding"),
      "  港口调度计划  ",
    ),
  ).toEqual({
    dimensions: 2048,
    instructions: "用于中文语义检索",
    model: "embedding.primary",
    multiVector: true,
    parts: [{ text: "港口调度计划", type: "text" }],
    requestId: "00000000-0000-4000-8000-000000000001",
    scene: "ai.test.embedding",
    sparse: true,
  });
});

it("omits multimodal-only fields for the Ark text embedding protocol", () => {
  const configuration = {
    ...defaultConfiguration(),
    embeddingDimensions: 2048 as const,
    embeddingInstructions: "这条指令不得发往文本协议",
    embeddingMultiVector: true,
    embeddingSparse: true,
    model: "embedding.text",
  };

  expect(
    buildEmbeddingRequest(
      "00000000-0000-4000-8000-000000000003",
      configuration,
      testDefinition("embedding"),
      "纯文本向量",
      "ark-text",
    ),
  ).toEqual({
    model: "embedding.text",
    parts: [{ text: "纯文本向量", type: "text" }],
    requestId: "00000000-0000-4000-8000-000000000003",
    scene: "ai.test.embedding",
  });
});

it("uses validated image data without silently dropping it", () => {
  const configuration = {
    ...defaultConfiguration(),
    embeddingInputType: "image" as const,
    uploadedImage: {
      dataUrl: "data:image/png;base64,AA==",
      height: 1,
      name: "source.png",
      size: 1,
      type: "image/png",
      width: 1,
    },
  };
  const request = buildEmbeddingRequest(
    "00000000-0000-4000-8000-000000000002",
    configuration,
    testDefinition("embedding"),
    "",
  );

  expect(request.parts).toEqual([{ dataUrl: configuration.uploadedImage.dataUrl, type: "image" }]);
  expect(embeddingConfigurationIssues(configuration, "")).toEqual([]);
});

it("blocks empty and oversized embedding requests before dispatch", () => {
  const empty = defaultConfiguration();
  expect(embeddingConfigurationIssues(empty, " ")).toContain("请输入要转换为向量的文本");

  const oversized = {
    ...defaultConfiguration(),
    embeddingInstructions: "x".repeat(2 * 1024 * 1024),
  };
  expect(
    embeddingRequestByteLength(oversized, testDefinition("embedding"), "文本"),
  ).toBeGreaterThan(2 * 1024 * 1024);
  expect(embeddingConfigurationIssues(oversized, "文本")).toContain(
    "向量请求超过 2 MiB 上限，请缩短文本、指令或更换较小图片",
  );
});
