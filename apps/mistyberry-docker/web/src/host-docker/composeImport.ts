import { t } from "./i18n";
import { isMap, parseDocument } from "yaml";
import type { DesktopHostDockerSaveStackInput } from "@mistyberry/desktop-sdk";

export const composeLimits = { compose: 524288, env: 131072 } as const;

export async function readComposeFile(file: File, kind: keyof typeof composeLimits) {
  if (file.size > 4 * composeLimits[kind]) throw new Error(t("所选文件过大，请检查文件内容。"));
  const buffer = await file.arrayBuffer();
  let text: string;
  try {
    text = new TextDecoder("utf-8", { fatal: true }).decode(buffer);
  } catch {
    throw new Error(t("请选择 UTF-8 编码的文本文件。"));
  }
  if (text.includes("\0") || text.length > composeLimits[kind]) {
    throw new Error(t("文件不能含空字符，长度须在 {0} 字符以内。", composeLimits[kind]));
  }
  return text;
}

// Inspect syntax only. Never resolve includes, expand aliases or substitute local environment values.
export function previewCompose(content: string, env: string) {
  if (!content.trim()) throw new Error(t("请选择或粘贴 Compose 文件。"));
  if (
    content.length > composeLimits.compose ||
    env.length > composeLimits.env ||
    (content + env).includes("\0")
  ) {
    throw new Error(t("编排内容过长或包含空字符，请检查文件。"));
  }
  const doc = parseDocument(content, { prettyErrors: false });
  const error = doc.errors[0];
  if (error) {
    const line = content.slice(0, error.pos[0]).split("\n").length;
    throw new Error(t("第 {0} 行附近的 YAML 格式有误，请检查缩进或重复的键。", line));
  }
  const services = doc.get("services", true);
  if (!isMap(services) || !services.items.length)
    throw new Error(t("需要包含非空 services 的完整 Compose 文件。"));
  const declared = doc.get("name");
  const input: DesktopHostDockerSaveStackInput = { content };
  if (env.trim()) input.envContent = env;
  return {
    input,
    count: services.items.length,
    declared: typeof declared === "string" ? declared : "",
  };
}
