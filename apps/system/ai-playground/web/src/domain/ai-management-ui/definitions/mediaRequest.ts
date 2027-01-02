import type {
  DesktopAiMediaTest,
  DesktopAiMediaTestOutput,
  DesktopAiMediaTestRequest,
  DesktopAiOption,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import type { AiTestConfiguration, AiTestDefinition, AiTestKind } from "./testTypes";

const imageSizes = new Set(["1K", "1.5K", "2K", "3K", "4K"]);
const videoRatios = new Set(["adaptive", "1:1", "4:3", "3:4", "16:9", "9:16", "21:9"]);

export function mediaConfigurationIssues(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
  candidates: readonly DesktopAiOption[] = [],
): string[] {
  const issues: string[] = [];
  const trimmed = prompt.trim();
  if (!trimmed && definition.id !== "3d-generation") issues.push(t("issue.enterMediaPrompt"));
  if (trimmed.length > 8000) issues.push(t("issue.mediaPromptTooLong"));
  if ([...trimmed].some((character) => unsupportedControl(character.codePointAt(0)!)))
    issues.push(t("issue.mediaPromptControlChars"));
  if (definition.id === "image-generation") {
    if (!imageSizeValid(configuration.mediaSize)) issues.push(t("issue.invalidImageSize"));
    else if (
      imageSizes.has(configuration.mediaSize) &&
      candidates.length > 0 &&
      !supportedImageSizePresets(candidates, configuration.model).includes(configuration.mediaSize)
    )
      issues.push(t("issue.incompatibleImageSize"));
  }
  if (definition.id === "video-generation") {
    const duration = supportedVideoDurationRange(candidates, configuration.model);
    if (!["480p", "720p", "1080p"].includes(configuration.mediaResolution))
      issues.push(t("issue.invalidVideoResolution"));
    if (!videoRatios.has(configuration.mediaRatio)) issues.push(t("issue.invalidVideoRatio"));
    if (
      !Number.isInteger(configuration.mediaDuration) ||
      configuration.mediaDuration < duration.minimum ||
      configuration.mediaDuration > duration.maximum
    )
      issues.push(t("issue.videoDurationRange", { min: duration.minimum, max: duration.maximum }));
    if (
      configuration.mediaSeed !== null &&
      (!Number.isInteger(configuration.mediaSeed) ||
        configuration.mediaSeed < -1 ||
        configuration.mediaSeed > 2_147_483_647)
    )
      issues.push(t("issue.videoSeedRange"));
  }
  if (definition.id === "3d-generation") {
    const imageIssue = mediaInputImageUrlIssue(configuration.mediaInputImageUrl);
    if (imageIssue) issues.push(imageIssue);
    return issues;
  }
  return issues;
}

export function supportedImageSizePresets(
  candidates: readonly DesktopAiOption[],
  selectedModel: string,
): string[] {
  const selected =
    selectedModel === "auto"
      ? candidates
      : candidates.filter((candidate) => candidate.id === selectedModel);
  if (!selected.length) return ["2K"];
  const supported = selected.map((candidate) => modelImageSizePresets(candidate));
  return supported[0]!.filter((size) => supported.every((items) => items.includes(size)));
}

export function supportedVideoDurationRange(
  candidates: readonly DesktopAiOption[],
  selectedModel: string,
): { minimum: number; maximum: number; modelKnown: boolean } {
  const selected =
    selectedModel === "auto"
      ? candidates[0]
      : candidates.find((candidate) => candidate.id === selectedModel);
  const upstream = selected?.upstreamModel ?? "";
  if (upstream.startsWith("doubao-seedance-1-0-pro-"))
    return { minimum: 2, maximum: 12, modelKnown: true };
  if (upstream.startsWith("doubao-seedance-2-0-"))
    return { minimum: 4, maximum: 15, modelKnown: true };
  if (upstream.startsWith("doubao-seedance-2-5-"))
    return { minimum: 4, maximum: 30, modelKnown: true };
  return { minimum: 4, maximum: 30, modelKnown: false };
}

export function buildMediaTestRequest(
  requestId: string,
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
): DesktopAiMediaTestRequest {
  if (definition.id === "3d-generation") {
    const trimmedPrompt = prompt.trim();
    return {
      inputImageUrl: configuration.mediaInputImageUrl.trim(),
      kind: "3d",
      model: configuration.model,
      ...(trimmedPrompt ? { prompt: trimmedPrompt } : {}),
      requestId,
      scene: definition.scene,
    };
  }
  const common = {
    kind: definition.id === "image-generation" ? ("image" as const) : ("video" as const),
    model: configuration.model,
    prompt: prompt.trim(),
    requestId,
    scene: definition.scene,
    watermark: configuration.mediaWatermark,
  };
  return definition.id === "image-generation"
    ? { ...common, size: configuration.mediaSize }
    : {
        ...common,
        duration: configuration.mediaDuration,
        ratio: configuration.mediaRatio,
        resolution: configuration.mediaResolution,
        seed: configuration.mediaSeed,
      };
}

export function mediaInputImageUrlIssue(value: string): string {
  const input = value.trim();
  if (!input) return t("issue.enter3dImageUrl");
  if (input.length > 2048) return t("issue.3dImageUrlTooLong");
  try {
    const url = new URL(input);
    if (url.protocol !== "https:" || url.username || url.password || url.hash)
      return t("issue.3dImageUrlCleanHttps");
  } catch {
    return t("issue.invalid3dImageUrl");
  }
  return "";
}

export function mediaTestTerminal(item: DesktopAiMediaTest): boolean {
  return item.status === "succeeded" || item.status === "failed" || item.status === "unknown";
}

export function mediaTestKind(item: DesktopAiMediaTest): AiTestKind {
  if (item.kind === "image") return "image-generation";
  if (item.kind === "video") return "video-generation";
  if (item.kind === "3d") return "3d-generation";
  throw new Error(t("issue.unsupportedMediaKind"));
}

export function safeMediaOutputs(
  item: DesktopAiMediaTest | undefined,
  readableFields: readonly string[] | undefined,
): DesktopAiMediaTestOutput[] {
  return safeMediaOutputsWithIndex(item, readableFields).map(({ output }) => output);
}

export function safeMediaOutputsWithIndex(
  item: DesktopAiMediaTest | undefined,
  readableFields: readonly string[] | undefined,
): Array<{ index: number; output: DesktopAiMediaTestOutput }> {
  if (!item || !readableFields?.includes("outputs")) return [];
  return (item.outputs ?? [])
    .map((output, index) => ({ index, output }))
    .filter(({ output }) => {
      if (output.url.length > 2048) return false;
      try {
        const url = new URL(output.url);
        return url.protocol === "https:" && !url.username && !url.password;
      } catch {
        return false;
      }
    });
}

function imageSizeValid(value: string): boolean {
  if (imageSizes.has(value)) return true;
  const match = /^(\d{3,4})x(\d{3,4})$/.exec(value);
  if (!match) return false;
  const width = Number(match[1]);
  const height = Number(match[2]);
  return width >= 512 && width <= 4096 && height >= 512 && height <= 4096;
}

function modelImageSizePresets(model: DesktopAiOption): string[] {
  const upstream = model.upstreamModel?.toLowerCase() ?? "";
  if (model.protocol === "openai-compatible" || upstream.startsWith("gpt-image"))
    return ["1024x1024", "1536x1024", "1024x1536", "1K", "2K"];
  return upstream.includes("seedream-5-0") ? ["2K", "3K", "4K"] : ["1K", "1.5K", "2K"];
}

function unsupportedControl(codePoint: number): boolean {
  return (
    (codePoint < 32 && codePoint !== 9 && codePoint !== 10 && codePoint !== 13) || codePoint === 127
  );
}
