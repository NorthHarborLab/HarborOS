import { t } from "../locale";
export const WRITE_CONFIRMATION_CODE = "db_write_confirmation_required";
export const WRITE_CONFIRMATION_STATUS = 428;

export function isWriteConfirmationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") {
    return false;
  }
  const candidate = error as {
    status?: unknown;
    statusCode?: unknown;
    code?: unknown;
    errorCode?: unknown;
    cause?: unknown;
  };
  if (
    candidate.status === WRITE_CONFIRMATION_STATUS ||
    candidate.statusCode === WRITE_CONFIRMATION_STATUS
  ) {
    return true;
  }
  if (
    candidate.code === WRITE_CONFIRMATION_CODE ||
    candidate.errorCode === WRITE_CONFIRMATION_CODE
  ) {
    return true;
  }
  if (candidate.cause && candidate.cause !== error) {
    return isWriteConfirmationRequiredError(candidate.cause);
  }
  return false;
}

export function extractErrorMessage(error: unknown, fallback = t("操作执行失败")): string {
  if (error instanceof Error && error.message.trim()) {
    return error.message.trim();
  }
  if (error && typeof error === "object") {
    const msg = (error as { message?: unknown }).message;
    if (typeof msg === "string" && msg.trim()) {
      return msg.trim();
    }
  }
  if (typeof error === "string" && error.trim()) {
    return error.trim();
  }
  return fallback;
}

export async function executeWithWriteConfirmation<T>(options: {
  attempt: (confirmWrite?: boolean) => Promise<T>;
  requestConfirmation: (serverMessage: string) => Promise<boolean>;
}): Promise<{ confirmed: true; value: T } | { confirmed: false }> {
  try {
    const value = await options.attempt(undefined);
    return { confirmed: true, value };
  } catch (error) {
    if (!isWriteConfirmationRequiredError(error)) {
      throw error;
    }
    const serverMessage = extractErrorMessage(
      error,
      t("检测到写入或结构变更操作，请确认写入风险后重新提交。"),
    );
    const approved = await options.requestConfirmation(serverMessage);
    if (!approved) {
      return { confirmed: false };
    }
    const value = await options.attempt(true);
    return { confirmed: true, value };
  }
}
