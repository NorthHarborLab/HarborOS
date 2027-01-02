import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { t } from "./i18n";

export function connectAi() {
  const client = createDesktopClient();
  const theme = bindModuleTheme(client);
  return {
    ...client,
    async initialize() {
      const context = await client.ready();
      theme.initialize(context);
      return context;
    },
    destroy() {
      theme.stop();
      client.destroy();
    },
  };
}

export function isConflictError(error: unknown): boolean {
  return Reflect.get(Object(error), "status") === 409;
}

export function errorMessage(error: unknown): string {
  const message = error instanceof Error ? error.message : t("operationFailed");
  return isConflictError(error) ? t("draftRetainedSuffix", { message }) : message;
}

export function safeTotal(value: unknown): number {
  const total = typeof value === "number" ? value : Number(value);
  if (!Number.isSafeInteger(total) || total < 0) throw new Error(t("safeTotalOverflow"));
  return total;
}
