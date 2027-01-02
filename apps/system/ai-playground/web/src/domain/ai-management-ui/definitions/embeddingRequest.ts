import type { DesktopAiEmbeddingPart, DesktopAiEmbeddingRequest } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import type { PlaygroundEmbeddingProtocol } from "./modelCatalog";
import { testDefinition, type AiTestConfiguration, type AiTestDefinition } from "./testTypes";

export const MAX_EMBEDDING_REQUEST_BYTES = 2 * 1024 * 1024;

export function embeddingConfigurationIssues(
  configuration: AiTestConfiguration,
  prompt: string,
  protocol: PlaygroundEmbeddingProtocol = "ark-multimodal",
): string[] {
  const issues: string[] = [];
  if (configuration.embeddingInputType === "text" && !prompt.trim())
    issues.push(t("issue.enterEmbeddingText"));
  if (configuration.embeddingInputType === "image" && !configuration.uploadedImage)
    issues.push(t("issue.chooseEmbeddingImage"));
  const parts = embeddingParts(configuration, prompt);
  if (
    parts.length > 0 &&
    embeddingRequestByteLength(configuration, testDefinition("embedding"), prompt, protocol) >
      MAX_EMBEDDING_REQUEST_BYTES
  )
    issues.push(t("issue.embeddingOversized"));
  return issues;
}

export function buildEmbeddingRequest(
  requestId: string,
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
  protocol: PlaygroundEmbeddingProtocol = "ark-multimodal",
): DesktopAiEmbeddingRequest {
  const request: DesktopAiEmbeddingRequest = {
    model: configuration.model,
    parts: embeddingParts(configuration, prompt),
    requestId,
    scene: definition.scene,
  };
  if (protocol === "ark-text" || protocol === "openai-text") return request;
  return {
    ...request,
    dimensions: configuration.embeddingDimensions,
    instructions: configuration.embeddingInstructions.trim() || null,
    multiVector: configuration.embeddingMultiVector,
    sparse: configuration.embeddingSparse,
  };
}

export function embeddingRequestByteLength(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
  protocol: PlaygroundEmbeddingProtocol = "ark-multimodal",
): number {
  return new TextEncoder().encode(
    JSON.stringify(
      buildEmbeddingRequest(
        "00000000-0000-4000-8000-000000000000",
        configuration,
        definition,
        prompt,
        protocol,
      ),
    ),
  ).byteLength;
}

function embeddingParts(
  configuration: AiTestConfiguration,
  prompt: string,
): DesktopAiEmbeddingPart[] {
  if (configuration.embeddingInputType === "image")
    return configuration.uploadedImage
      ? [{ dataUrl: configuration.uploadedImage.dataUrl, type: "image" }]
      : [];
  const text = prompt.trim();
  return text ? [{ text, type: "text" }] : [];
}
