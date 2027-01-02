import { isDesktopCliEngine, desktopCliEngines } from "@mistyberry/desktop-sdk";
import type { DesktopDevEngineCatalog, DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import { tAgent } from "../agentLocale";
import type { ComposerParameters, ApiMode } from "../definitions/types";

export type { ApiMode };
export type EngineRoute = Exclude<DesktopDevEngineKind, "custom"> | ApiMode;
export const engineRoutes: EngineRoute[] = [
  "codex",
  ...desktopCliEngines.filter((id) => id !== "codex"),
  "assistant",
  "direct",
];
export type AiSection = "engines" | "skills" | "mcp" | "sync" | "auth" | "providers";

export interface AgentCatalog extends DesktopDevEngineCatalog {
  runtime?: {
    id: Exclude<DesktopDevEngineKind, "custom"> | "api";
    protocol: string;
    features: string[];
    skills: string | null;
    mcp: string | null;
  };
  assistantPolicy?: {
    version: string;
    systemPrompt: string;
    contextChars: number;
    historyTurns: number;
    maxCalls: number;
    maxTools: number;
    maxOutputTokens: number;
    maxTokensPerCall: number;
  };
}

export function apiMode(value: object): ApiMode | undefined {
  const mode =
    "apiMode" in value
      ? value.apiMode
      : "defaultApiMode" in value
        ? value.defaultApiMode
        : undefined;
  return mode === "assistant" || mode === "direct" ? mode : undefined;
}

export function routeOf(value: { engine: DesktopDevEngineKind }): EngineRoute | undefined {
  return value.engine === "custom" ? apiMode(value) : value.engine;
}

export function routeName(route?: EngineRoute): string {
  switch (route) {
    case "direct":
      return tAgent("API 直连", "Direct API");
    case "assistant":
      return tAgent("MistyBerry 编程助手", "MistyBerry coding assistant");
    case "codex":
      return "Codex";
    case "opencode":
      return "OpenCode";
    case "deepseek-harness":
      return "DeepSeek Harness";
    case "cursor":
      return "Cursor";
    case "agy":
      return "Antigravity";
    default:
      return tAgent("请选择会话策略", "Select a session policy");
  }
}

export function selectRoute(route: EngineRoute): ComposerParameters {
  const mode = route === "direct" || route === "assistant" ? route : undefined;
  return {
    engine: isDesktopCliEngine(route) ? route : "custom",
    apiMode: mode,
    model: "",
    mode: route === "deepseek-harness" ? "default" : "plan",
    effort: route === "deepseek-harness" ? "high" : "medium",
  };
}

export function userMessage(draft: string, params: ComposerParameters): string {
  return routeOf(params) === "direct" ? draft : draft.trim();
}

export function directNotice() {
  return tAgent(
    "仅发送本轮原文。记录保存在本地，不附加提示词、历史或工具。可能计费。",
    "Only this message is sent. History stays local. No added prompts or tools. Charges may apply.",
  );
}
