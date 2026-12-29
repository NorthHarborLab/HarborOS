import { t } from "../i18n";

export function executionStatus(value: unknown): string {
  if (typeof value !== "string" || !value) return "—";
  if (value === "cancelled") return t("statusCancelled");
  if (value === "failed") return t("statusFailed");
  if (value === "pending") return t("statusPending");
  if (value === "processing") return t("statusProcessing");
  if (value === "succeeded") return t("statusSucceeded");
  return value;
}
