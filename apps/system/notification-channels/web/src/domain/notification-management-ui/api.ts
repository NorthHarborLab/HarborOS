import {
  isMistyBerryBackendError,
  type AppFeedbackController,
  type AppLoadingController,
  type DesktopNotificationsAdmin,
} from "@mistyberry/desktop-sdk";
import { t } from "./i18n";

export interface PaneProps {
  admin: DesktopNotificationsAdmin;
  feedback: AppFeedbackController;
  loading?: AppLoadingController;
  canEdit: boolean;
  canTest: boolean;
}

function resolveStatus(error: unknown): unknown {
  if (isMistyBerryBackendError(error)) return error.status;
  if (error && typeof error === "object" && "status" in error) {
    return (error as { status?: unknown }).status;
  }
  return undefined;
}

export function errorMessage(error: unknown): string {
  const status = resolveStatus(error);
  if (error instanceof Error && error.message.trim()) {
    const base = error.message.trim();
    return status === 409 ? t("conflictSuffix", { message: base }) : base;
  }
  if (typeof error === "string" && error.trim()) {
    return error.trim();
  }
  return t("operationFailed");
}

export async function notifyAdminError(
  feedback: Pick<AppFeedbackController, "notifyError" | "tip">,
  error: unknown,
  fallbackMessage?: string,
): Promise<void> {
  if (resolveStatus(error) === 409 && error instanceof Error && error.message.trim()) {
    await feedback.tip.error(errorMessage(error));
    return;
  }
  await feedback.notifyError(error, fallbackMessage ?? t("operationFailed"));
}

export async function gridPage<T>(
  load: () => Promise<T[]>,
  feedback: Pick<AppFeedbackController, "notifyError" | "tip">,
) {
  try {
    const result = await load();
    return { result, page: { total: result.length } };
  } catch (error) {
    await notifyAdminError(feedback, error).catch(() => undefined);
    return { result: [], page: { total: 0 } };
  }
}
