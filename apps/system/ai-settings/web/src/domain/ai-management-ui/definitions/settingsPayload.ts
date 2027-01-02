import { isDesktopCliEngine } from "@mistyberry/desktop-sdk";
import type {
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiModel,
  DesktopAiProvider,
  DesktopAiSettingsUpdate,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import { plainDto } from "./plainDto";
import type { SettingsRow, SettingsSection } from "./types";

export const DEFAULT_CLI_ENGINES: readonly DesktopAiCliEngineSetting[] = [
  { code: "agy", displayName: "Antigravity CLI", enabled: true, executablePath: null },
  { code: "codex", displayName: "Codex CLI", enabled: true, executablePath: null },
  { code: "opencode", displayName: "OpenCode", enabled: true, executablePath: null },
  {
    code: "deepseek-harness",
    displayName: "DeepSeek Harness",
    enabled: true,
    executablePath: null,
  },
  { code: "cursor", displayName: "Cursor", enabled: true, executablePath: null },
];

export function normalizeCliEngineSettings(
  configured?: readonly DesktopAiCliEngineSetting[],
): DesktopAiCliEngineSetting[] {
  const byCode = new Map<DesktopAiCliEngineCode, DesktopAiCliEngineSetting>();
  for (const item of configured ?? []) {
    if (isDesktopCliEngine(item.code)) {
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
  if (!isDesktopCliEngine(setting.code)) {
    errors.push(t("errCliCodeInvalid"));
  }
  if (setting.displayName && setting.displayName.trim().length > 80) {
    errors.push(t("errCliDisplayNameTooLong"));
  }
  const executablePath = setting.executablePath?.trim() ?? "";
  if (executablePath) {
    if (executablePath.length > 1024 || /[\0\r\n]/u.test(executablePath)) {
      errors.push(t("errCliPathInvalidChars"));
    } else if (!executablePath.startsWith("/")) {
      errors.push(t("errCliPathMustBeAbsolute"));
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
