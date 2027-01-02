import type { DesktopAiOption } from "@mistyberry/desktop-sdk";
import type { AiTestCatalog, AiTestDefinition, AiTestTransport } from "./testTypes";

export function capabilityTokens(value?: string): string[] {
  return (value ?? "")
    .split(",")
    .map((item) => item.trim().toLowerCase())
    .filter(Boolean);
}

export function requiredCapabilities(
  definition: AiTestDefinition,
  transport: AiTestTransport,
  thinkingEnabled = false,
): string[] {
  return [
    ...definition.requiredCapabilities,
    ...(transport === "stream" ? ["Streaming"] : []),
    ...(thinkingEnabled ? ["Thinking"] : []),
  ];
}

export function modelCatalog(
  definition: AiTestDefinition,
  transport: AiTestTransport,
  models: readonly DesktopAiOption[],
  thinkingEnabled = false,
): AiTestCatalog {
  const required = requiredCapabilities(definition, transport, thinkingEnabled).map((item) =>
    item.toLowerCase(),
  );
  const candidates = models.filter((model) => {
    if (model.enabled === false) return false;
    const capabilities = capabilityTokens(model.capabilities);
    return required.every((capability) => capabilities.includes(capability));
  });
  return { candidates };
}

export type PlaygroundEmbeddingProtocol = "ark-multimodal" | "ark-text" | "openai-text";

export function supportsThinking(model: DesktopAiOption | undefined): boolean {
  return capabilityTokens(model?.capabilities).includes("thinking");
}

export function embeddingProtocol(model: DesktopAiOption | undefined): PlaygroundEmbeddingProtocol {
  if (model?.protocol === "openai-compatible") return "openai-text";
  return model?.embeddingProtocol === "ark-text" ? "ark-text" : "ark-multimodal";
}

export function embeddingCatalog(
  catalog: AiTestCatalog,
  inputType: "image" | "text",
): AiTestCatalog {
  if (inputType === "text") return catalog;
  return {
    ...catalog,
    candidates: catalog.candidates.filter((model) => embeddingProtocol(model) === "ark-multimodal"),
  };
}

export function selectedCatalogModel(
  catalog: AiTestCatalog,
  selection: string,
): DesktopAiOption | undefined {
  return selection === "auto"
    ? catalog.candidates[0]
    : catalog.candidates.find((model) => model.id === selection);
}

export function modelLabel(model: DesktopAiOption): string {
  const primary = model.upstreamModel?.trim() || model.id;
  const details = [model.id, model.provider].filter(
    (value, index, values) =>
      Boolean(value) && value !== primary && values.indexOf(value) === index,
  );
  return details.length ? `${primary} · ${details.join(" · ")}` : primary;
}
