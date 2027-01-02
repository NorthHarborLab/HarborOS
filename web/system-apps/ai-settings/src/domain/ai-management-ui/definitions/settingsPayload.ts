import type {
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiModel,
  DesktopAiProvider,
  DesktopAiSettingsUpdate,
} from "@mistyberry/desktop-sdk";
import { plainDto } from "./plainDto";
import type { SettingsRow, SettingsSection } from "./types";

export const DEFAULT_CLI_ENGINES: readonly DesktopAiCliEngineSetting[] = [
  { code: "agy", displayName: "Antigravity CLI", enabled: true, executablePath: null },
  { code: "codex", displayName: "Codex CLI", enabled: true, executablePath: null },
];

export function normalizeCliEngineSettings(
  configured?: readonly DesktopAiCliEngineSetting[],
): DesktopAiCliEngineSetting[] {
  const byCode = new Map<DesktopAiCliEngineCode, DesktopAiCliEngineSetting>();
  for (const item of configured ?? []) {
    if (item.code === "agy" || item.code === "codex") {
      byCode.set(item.code, {
        code: item.code,
        displayName: item.displayName?.trim() || null,
        enabled: item.enabled,
        executablePath: item.executablePath?.trim() || null,
      });
    }
  }
  return DEFAULT_CLI_ENGINES.map((fallback) => {
    const match = byCode.get(fallback.code);
    return {
      code: fallback.code,
      displayName: match?.displayName || fallback.displayName || fallback.code,
      enabled: match?.enabled ?? fallback.enabled,
      executablePath: match?.executablePath ?? null,
    };
  });
}

export function validateCliEngineSetting(setting: DesktopAiCliEngineSetting): string[] {
  const errors: string[] = [];
  if (setting.code !== "agy" && setting.code !== "codex") {
    errors.push("CLI 引擎代码必须为 agy 或 codex");
  }
  if (setting.displayName && setting.displayName.trim().length > 80) {
    errors.push("显示名称长度不能超过 80 个字符");
  }
  const executablePath = setting.executablePath?.trim() ?? "";
  if (executablePath) {
    if (executablePath.length > 1024 || /[\0\r\n]/u.test(executablePath)) {
      errors.push("可执行文件路径包含无效字符或超过长度限制");
    } else if (!executablePath.startsWith("/")) {
      errors.push("可执行文件路径覆盖值必须是以 / 开头的绝对路径");
    }
  }
  return errors;
}

export function cliEnginesUpdatePayload(
  version: string,
  rows: readonly DesktopAiCliEngineSetting[],
): DesktopAiSettingsUpdate {
  return plainDto({
    version,
    cliEngines: normalizeCliEngineSettings(rows),
  });
}

function sanitizeProviders(rows: readonly DesktopAiProvider[]): DesktopAiProvider[] {
  return rows.map((row) => {
    const provider = plainDto(row);
    Reflect.deleteProperty(provider, "apiKey");
    return provider;
  });
}

export function settingsUpdatePayload(
  version: string,
  section: SettingsSection,
  rows: SettingsRow[],
): DesktopAiSettingsUpdate {
  if (section === "providers") {
    return plainDto({
      version,
      providers: sanitizeProviders(rows as DesktopAiProvider[]),
    });
  }
  return plainDto({
    version,
    models: rows as DesktopAiModel[],
  });
}

export function settingsAtomicUpdatePayload(
  version: string,
  patch: {
    models?: readonly DesktopAiModel[];
    providers?: readonly DesktopAiProvider[];
  },
): DesktopAiSettingsUpdate {
  return plainDto({
    version,
    ...(patch.providers === undefined ? {} : { providers: sanitizeProviders(patch.providers) }),
    ...(patch.models === undefined ? {} : { models: [...patch.models] }),
  });
}
