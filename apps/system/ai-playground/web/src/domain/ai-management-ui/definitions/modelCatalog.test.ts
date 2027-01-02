import type { DesktopAiOption } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  embeddingCatalog,
  embeddingProtocol,
  modelCatalog,
  modelLabel,
  requiredCapabilities,
  selectedCatalogModel,
} from "./modelCatalog";
import { testDefinition } from "./testTypes";

const models: DesktopAiOption[] = [
  {
    capabilities: "Text, Vision, Streaming",
    enabled: true,
    id: "vision.primary",
    provider: "provider.one",
    upstreamModel: "vision-upstream",
  },
  {
    capabilities: "Text",
    enabled: true,
    id: "text.fallback",
    provider: "provider.two",
    upstreamModel: "text-upstream",
  },
  {
    capabilities: "Text, Streaming",
    enabled: false,
    id: "disabled.model",
  },
];

it("matches enabled models directly by capability and transport without route indirection", () => {
  expect(modelCatalog(testDefinition("text"), "complete", models).candidates).toEqual([
    models[0],
    models[1],
  ]);
  expect(modelCatalog(testDefinition("text"), "stream", models).candidates).toEqual([models[0]]);
});

it("requires both text and vision for image recognition", () => {
  expect(modelCatalog(testDefinition("vision"), "complete", models).candidates).toEqual([
    models[0],
  ]);
  expect(requiredCapabilities(testDefinition("vision"), "stream")).toEqual([
    "Text",
    "Vision",
    "Streaming",
  ]);
});

it("requires the effective Thinking capability only when thinking is enabled", () => {
  const thinkingModels: DesktopAiOption[] = [
    ...models,
    { capabilities: "Text, Streaming, Thinking", enabled: true, id: "thinking.model" },
  ];

  expect(modelCatalog(testDefinition("text"), "stream", thinkingModels, true).candidates).toEqual([
    thinkingModels.at(-1),
  ]);
  expect(requiredCapabilities(testDefinition("text"), "stream", true)).toEqual([
    "Text",
    "Streaming",
    "Thinking",
  ]);
});

it("excludes disabled media models while exposing enabled capability matches", () => {
  const mediaModels: DesktopAiOption[] = [
    { capabilities: "ImageGeneration", enabled: false, id: "image.disabled" },
    { capabilities: "ImageGeneration", enabled: true, id: "image.primary" },
    { capabilities: "Video", enabled: true, id: "video.primary" },
  ];

  expect(
    modelCatalog(testDefinition("image-generation"), "complete", mediaModels).candidates,
  ).toEqual([mediaModels[1]]);
  expect(
    modelCatalog(testDefinition("video-generation"), "complete", mediaModels).candidates,
  ).toEqual([mediaModels[2]]);
});

it("matches embedding and 3D candidates directly by capability", () => {
  const candidates: DesktopAiOption[] = [
    { capabilities: "Embedding", enabled: true, id: "embedding.primary" },
    { capabilities: "ThreeDGeneration", enabled: true, id: "seed3d.primary" },
  ];

  expect(modelCatalog(testDefinition("embedding"), "complete", candidates).candidates).toEqual([
    candidates[0],
  ]);
  expect(modelCatalog(testDefinition("3d-generation"), "complete", candidates).candidates).toEqual([
    candidates[1],
  ]);
});

it("requires both text and translation capabilities for translation tests", () => {
  const translationModels: DesktopAiOption[] = [
    { capabilities: "Text", enabled: true, id: "text.only" },
    { capabilities: "Text, Translation", enabled: true, id: "translation.primary" },
  ];
  const result = modelCatalog(testDefinition("translation"), "complete", translationModels);

  expect(result.candidates).toEqual([translationModels[1]]);
  expect(requiredCapabilities(testDefinition("translation"), "complete")).toEqual([
    "Text",
    "Translation",
  ]);
});

it("keeps text embedding protocol models for text and excludes them for image input", () => {
  const embeddingModels: DesktopAiOption[] = [
    {
      capabilities: "Embedding",
      embeddingProtocol: "ark-text",
      enabled: true,
      id: "embedding.text",
    },
    {
      capabilities: "Embedding",
      embeddingProtocol: "ark-multimodal",
      enabled: true,
      id: "embedding.multimodal",
    },
    { capabilities: "Embedding", embeddingProtocol: null, enabled: true, id: "embedding.default" },
    {
      capabilities: "Embedding",
      embeddingProtocol: null,
      enabled: true,
      id: "embedding.openai",
      protocol: "openai-compatible",
    },
  ];
  const catalog = modelCatalog(testDefinition("embedding"), "complete", embeddingModels);

  expect(embeddingCatalog(catalog, "text").candidates).toEqual(embeddingModels);
  expect(embeddingCatalog(catalog, "image").candidates).toEqual([
    embeddingModels[1],
    embeddingModels[2],
  ]);
  expect(embeddingProtocol(selectedCatalogModel(catalog, "auto"))).toBe("ark-text");
  expect(embeddingProtocol(embeddingModels[2])).toBe("ark-multimodal");
  expect(embeddingProtocol(embeddingModels[3])).toBe("openai-text");
});

it("shows upstream, logical and provider identifiers without inventing a display name", () => {
  expect(modelLabel(models[0]!)).toBe("vision-upstream · vision.primary · provider.one");
});
