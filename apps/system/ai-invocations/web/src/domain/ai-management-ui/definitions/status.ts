import { t } from "../i18n";

export function executionStatus(value: unknown): string {
  if (typeof value !== "string" || !value) return "—";
  switch (value) {
    case "cancelled":
      return t("status.cancelled");
    case "failed":
      return t("status.failed");
    case "pending":
      return t("status.pending");
    case "processing":
      return t("status.processing");
    case "succeeded":
      return t("status.succeeded");
    default:
      return value;
  }
}
