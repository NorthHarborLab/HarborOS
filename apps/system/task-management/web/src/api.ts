import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";

export const client = createDesktopClient();
export const errorMessage = (error: unknown): string =>
  error instanceof Error ? error.message : t("requestFailed");
