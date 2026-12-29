import { t } from "./i18n";

export function errorStatus(error: unknown): number | undefined {
  const status = error instanceof Error ? Reflect.get(error, "status") : undefined;
  return typeof status === "number" ? status : undefined;
}

export function errorCode(error: unknown): string | undefined {
  const code = error instanceof Error ? Reflect.get(error, "code") : undefined;
  return typeof code === "string" ? code : undefined;
}

export function errorMessage(error: unknown, fallback = t("api.fallbackError")): string {
  const message = error instanceof Error && error.message ? error.message : fallback;
  if (errorStatus(error) === 409) return t("api.conflict409", { message });
  if (errorStatus(error) === 410) return t("api.expired410", { message });
  return message;
}
