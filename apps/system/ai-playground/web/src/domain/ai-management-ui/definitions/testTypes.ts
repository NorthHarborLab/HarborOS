import type {
  DesktopAiEmbeddingResult,
  DesktopAiMediaTest,
  DesktopAiMessagePart,
  DesktopAiOption,
} from "@mistyberry/desktop-sdk";
import type { AiTestRunResult } from "./streamResult";

export type AiTestKind =
  | "3d-generation"
  | "embedding"
  | "image-generation"
  | "text"
  | "translation"
  | "video-generation"
  | "vision";
export type AiTestTransport = "complete" | "stream";
export type ImageSource = "upload" | "url";
export type MediaRatio = "1:1" | "3:4" | "4:3" | "9:16" | "16:9" | "21:9" | "adaptive";

export interface AiTestDefinition {
  description: string;
  enabled: boolean;
  id: AiTestKind;
  label: string;
  requiredCapabilities: string[];
  scene: string;
  unavailableReason?: string;
}

export interface UploadedImage {
  dataUrl: string;
  height: number;
  name: string;
  size: number;
  type: string;
  width: number;
}

export interface AiTestConfiguration {
  contextEnabled: boolean;
  detail: "auto" | "high" | "low";
  imageSource: ImageSource;
  imageUrl: string;
  embeddingDimensions: 1024 | 2048;
  embeddingInputType: "image" | "text";
  embeddingInstructions: string;
  embeddingMultiVector: boolean;
  embeddingSparse: boolean;
  maxOutputTokens: number;
  mediaDuration: number;
  mediaInputImageUrl: string;
  mediaRatio: MediaRatio;
  mediaResolution: "480p" | "720p" | "1080p";
  mediaSeed: number | null;
  mediaSize: string;
  mediaWatermark: boolean | null;
  model: string;
  system: string;
  thinkingEnabled: boolean;
  translationSourceLanguage: string;
  translationTargetLanguage: string;
  transport: AiTestTransport;
  uploadedImage?: UploadedImage;
}

export type AiTestRunStatus =
  | "cancelled"
  | "detached"
  | "empty"
  | "failed"
  | "idle"
  | "running"
  | "succeeded"
  | "unknown";

export interface AiTestTurn {
  contextAvailable?: boolean;
  id: string;
  imageLabel?: string;
  imagePreview?: string;
  kind: AiTestKind;
  embedding?: DesktopAiEmbeddingResult;
  media?: DesktopAiMediaTest;
  mediaReadableFields?: string[];
  prompt: string;
  requestParts: DesktopAiMessagePart[];
  result: AiTestRunResult;
}

export interface AiTestCatalog {
  candidates: DesktopAiOption[];
}

export const AI_TEST_DEFINITIONS: readonly AiTestDefinition[] = [
  {
    description: "验证文字生成、思考推理与流式响应",
    enabled: true,
    id: "text",
    label: "文字 AI 测试",
    requiredCapabilities: ["Text"],
    scene: "ai.test.text",
  },
  {
    description: "通过图片 URL 或本地图片验证视觉理解",
    enabled: true,
    id: "vision",
    label: "图片识别 AI 测试",
    requiredCapabilities: ["Text", "Vision"],
    scene: "ai.test.vision",
  },
  {
    description: "按指定源语言与目标语言翻译单段文本",
    enabled: true,
    id: "translation",
    label: "翻译 AI 测试",
    requiredCapabilities: ["Text", "Translation"],
    scene: "ai.test.translation",
  },
  {
    description: "生成文本或图片向量并查看维度与成本",
    enabled: true,
    id: "embedding",
    label: "向量 AI 测试",
    requiredCapabilities: ["Embedding"],
    scene: "ai.test.embedding",
  },
  {
    description: "按提示词与尺寸生成图片并查看异步任务结果",
    enabled: true,
    id: "image-generation",
    label: "图片生成 AI 测试",
    requiredCapabilities: ["ImageGeneration"],
    scene: "ai.test.image-generation",
  },
  {
    description: "按提示词、清晰度与时长异步生成视频",
    enabled: true,
    id: "video-generation",
    label: "视频生成 AI 测试",
    requiredCapabilities: ["Video"],
    scene: "ai.test.video-generation",
  },
  {
    description: "通过输入图片异步生成 3D 模型",
    enabled: true,
    id: "3d-generation",
    label: "3D 生成 AI 测试",
    requiredCapabilities: ["ThreeDGeneration"],
    scene: "ai.test.3d-generation",
  },
] as const;

export function defaultConfiguration(kind: AiTestKind = "text"): AiTestConfiguration {
  return {
    contextEnabled: true,
    detail: "auto",
    imageSource: "url",
    imageUrl: "",
    embeddingDimensions: 1024,
    embeddingInputType: "text",
    embeddingInstructions: "",
    embeddingMultiVector: false,
    embeddingSparse: false,
    maxOutputTokens: kind === "translation" ? 3000 : 4096,
    mediaDuration: 5,
    mediaInputImageUrl: "",
    mediaRatio: "16:9",
    mediaResolution: "480p",
    mediaSeed: null,
    mediaSize: "2K",
    mediaWatermark: true,
    model: "auto",
    system: "",
    thinkingEnabled: false,
    translationSourceLanguage: "",
    translationTargetLanguage: "zh",
    transport: "complete",
  };
}

export function cloneConfiguration(value: AiTestConfiguration): AiTestConfiguration {
  return {
    ...value,
    uploadedImage: value.uploadedImage ? { ...value.uploadedImage } : undefined,
  };
}

export function testDefinition(kind: AiTestKind): AiTestDefinition {
  return AI_TEST_DEFINITIONS.find((item) => item.id === kind)!;
}

export function isMediaKind(
  kind: AiTestKind,
): kind is "3d-generation" | "image-generation" | "video-generation" {
  return kind === "3d-generation" || kind === "image-generation" || kind === "video-generation";
}

export function isEmbeddingKind(kind: AiTestKind): kind is "embedding" {
  return kind === "embedding";
}

export function isTranslationKind(kind: AiTestKind): kind is "translation" {
  return kind === "translation";
}
