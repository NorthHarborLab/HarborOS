import type { DesktopAiOption } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  buildTestRequest,
  configurationIssues,
  imageFileIssue,
  imageUrlIssue,
  requestByteLength,
} from "./testRequest";
import { runningResult } from "./streamResult";
import { defaultConfiguration, testDefinition } from "./testTypes";

const candidates: DesktopAiOption[] = [
  { capabilities: "Text, Vision, Streaming", enabled: true, id: "route.model" },
];

it("builds a bounded text request for the fixed business route", () => {
  const configuration = {
    ...defaultConfiguration(),
    maxOutputTokens: 1024,
    model: "route.model",
    system: "回答简洁",
    thinkingEnabled: true,
    transport: "stream" as const,
  };

  expect(buildTestRequest(configuration, testDefinition("text"), [], "总结这段文字")).toEqual({
    maxOutputTokens: 1024,
    messages: [
      { role: "System", parts: [{ type: "text", text: "回答简洁" }] },
      { role: "User", parts: [{ type: "text", text: "总结这段文字" }] },
    ],
    mode: "stream",
    model: "route.model",
    requiredCapabilities: "Text, Streaming, Thinking",
    scene: "ai.test.text",
    thinkingEnabled: true,
  });
});

it("adds a validated image only for the vision business route", () => {
  const configuration = {
    ...defaultConfiguration(),
    detail: "high" as const,
    imageUrl: "https://example.com/public/test.png",
  };
  const request = buildTestRequest(configuration, testDefinition("vision"), [], "图片里有什么？");

  expect(request.scene).toBe("ai.test.vision");
  expect(request.requiredCapabilities).toBe("Text, Vision");
  expect(request.messages.at(-1)?.parts).toEqual([
    { type: "text", text: "图片里有什么？" },
    { type: "image", url: configuration.imageUrl, detail: "high" },
  ]);
  expect(request.thinkingEnabled).toBe(false);
  expect(request.requiredCapabilities).toBe("Text, Vision");
});

it("rejects mismatched models, invalid output limits and missing vision input", () => {
  const configuration = {
    ...defaultConfiguration(),
    maxOutputTokens: 1.5,
    model: "unmatched.model",
  };
  expect(
    configurationIssues(configuration, testDefinition("vision"), { candidates }, "识别图片", []),
  ).toEqual(
    expect.arrayContaining([
      "所选模型不可用或不满足当前所需能力",
      "最大输出 Tokens 须为 1 到 1000000 的整数",
      "请输入图片 HTTPS URL",
    ]),
  );
});

it("validates public HTTPS image URLs and the inline upload boundary", () => {
  expect(imageUrlIssue("https://example.com/image.png")).toBe("");
  expect(imageUrlIssue("http://example.com/image.png")).toContain("公网 HTTPS URL");
  expect(imageUrlIssue("https://127.0.0.1/image.png")).toContain("公网 HTTPS URL");
  expect(imageUrlIssue("https://user:secret@example.com/image.png")).toContain("公网 HTTPS URL");
  expect(imageUrlIssue(`https://example.com/${"a".repeat(10_000)}`)).toContain("10000 个字符");
  expect(imageFileIssue({ size: 1_500_000, type: "image/webp" })).toBe("");
  expect(imageFileIssue({ size: 1_500_001, type: "image/png" })).toBe("图片不能超过 1.5 MB");
  expect(imageFileIssue({ size: 100, type: "image/svg+xml" })).toBe("仅支持 PNG、JPG 或 WebP 图片");
});

it("blocks media submission when no enabled model matches the required capability", () => {
  const configuration = defaultConfiguration();
  expect(
    configurationIssues(
      configuration,
      testDefinition("image-generation"),
      { candidates: [] },
      "生成一张海景图片",
      [],
    ),
  ).toContain("当前没有满足所选能力与响应方式的启用模型");
});

it("blocks image history that exceeds the 2 MiB gateway request limit", () => {
  const configuration = {
    ...defaultConfiguration(),
    imageUrl: `data:image/png;base64,${"a".repeat(1_100_000)}`,
    imageSource: "upload" as const,
    uploadedImage: {
      dataUrl: `data:image/png;base64,${"a".repeat(1_100_000)}`,
      height: 1,
      name: "current.png",
      size: 825_000,
      type: "image/png",
      width: 1,
    },
  };
  const history = [
    {
      id: "previous",
      imageLabel: "previous.png",
      kind: "vision" as const,
      prompt: "上一张图",
      requestParts: [
        { text: "上一张图", type: "text" as const },
        {
          detail: "auto" as const,
          type: "image" as const,
          url: `data:image/png;base64,${"b".repeat(1_100_000)}`,
        },
      ],
      result: { ...runningResult(), output: "上一张图的回答", status: "succeeded" as const },
    },
  ];

  expect(
    requestByteLength(configuration, testDefinition("vision"), history, "继续追问"),
  ).toBeGreaterThan(2 * 1024 * 1024);
  expect(
    configurationIssues(
      configuration,
      testDefinition("vision"),
      { candidates },
      "继续追问",
      history,
    ),
  ).toContain("图片上下文超过请求大小上限，请新建会话或减少图片");
});

it("allows a vision follow-up without a new image when usable image context exists", () => {
  const configuration = {
    ...defaultConfiguration("vision"),
    imageSource: "upload" as const,
    uploadedImage: undefined,
  };
  const history = [
    {
      id: "previous",
      kind: "vision" as const,
      prompt: "图中有什么",
      requestParts: [
        { text: "图中有什么", type: "text" as const },
        { detail: "auto" as const, type: "image" as const, url: "data:image/png;base64,AAAA" },
      ],
      result: { ...runningResult(), output: "一只猫", status: "succeeded" as const },
    },
  ];

  expect(
    configurationIssues(
      configuration,
      testDefinition("vision"),
      { candidates },
      "它是什么颜色",
      history,
    ),
  ).not.toContain("请选择 PNG、JPG 或 WebP 图片");
});
