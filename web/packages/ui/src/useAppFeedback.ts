import {
  desktopFrameworkFeedback,
  isMistyBerryBackendError,
  type DesktopFeedbackBinding,
  type DesktopMessageConfirmOptions,
} from "@desktop/sdk";
import type {
  DesktopMessageOptions,
  DesktopMessageResult,
  DesktopTipOptions,
} from "@desktop/contracts";
import { createTranslator } from "./locale";

export type AppFeedbackClientLike =
  | DesktopFeedbackBinding
  | { readonly feedback: DesktopFeedbackBinding }
  | {
      readonly client: {
        readonly tip?: DesktopFeedbackBinding["tip"];
        readonly message?: DesktopFeedbackBinding["message"];
      };
    };

export interface AppFeedbackController extends DesktopFeedbackBinding {
  /**
   * 自动提取 MistyBerryBackendError / Error 的本地化错误信息并通过宿主 `client.tip.error` 弹出提示，
   * 严禁在应用页面内手写错误提示条或调用 window.alert。
   */
  notifyError(error: unknown, fallbackMessage?: string): Promise<void>;
}

const defaultMessages = createTranslator({
  operationFailed: {
    "zh-CN": "操作失败，请稍后重试",
    "en-US": "Operation failed. Please try again.",
  },
});

function extractErrorMessage(error: unknown, fallbackMessage?: string): string {
  if (isMistyBerryBackendError(error) && error.message.trim()) {
    return error.message.trim();
  }
  if (error instanceof Error && error.message.trim()) {
    return error.message.trim();
  }
  if (typeof error === "string" && error.trim()) {
    return error.trim();
  }
  if (error && typeof error === "object") {
    const candidate = (error as { message?: unknown }).message;
    if (typeof candidate === "string" && candidate.trim()) {
      return candidate.trim();
    }
  }
  return fallbackMessage?.trim() || defaultMessages("operationFailed");
}

function unwrapClient(input?: AppFeedbackClientLike): DesktopFeedbackBinding | undefined {
  if (!input) return desktopFrameworkFeedback();
  if ("feedback" in input && input.feedback) return input.feedback;
  if ("client" in input && input.client) {
    if (input.client.tip && input.client.message) {
      return { tip: input.client.tip, message: input.client.message };
    }
    return desktopFrameworkFeedback();
  }
  return input as DesktopFeedbackBinding;
}

function requireFeedback(input?: AppFeedbackClientLike): DesktopFeedbackBinding {
  const resolved = unwrapClient(input);
  if (!resolved) {
    throw new Error(
      "MistyBerry desktop client is not initialized; pass client to useAppFeedback(client) or initialize createAppClient() / useMistyBerryDesktop() first.",
    );
  }
  return resolved;
}

type MessageContent = string | Omit<DesktopMessageOptions, "type">;
type TipContent = string | Omit<DesktopTipOptions, "type">;

/**
 * 统一宿主级操作反馈与确认交互组合函数。
 * 封装 `client.tip.*`、`client.message.*` 以及 `notifyError(err, fallbackMessage)`，
 * 所有反馈均由桌面外壳层统一弹出渲染。
 */
export function useAppFeedback(client?: AppFeedbackClientLike): AppFeedbackController {
  const tip: DesktopFeedbackBinding["tip"] = {
    show: (value: DesktopTipOptions) => requireFeedback(client).tip.show(value),
    info: (value: TipContent) => requireFeedback(client).tip.info(value),
    success: (value: TipContent) => requireFeedback(client).tip.success(value),
    warning: (value: TipContent) => requireFeedback(client).tip.warning(value),
    error: (value: TipContent) => requireFeedback(client).tip.error(value),
    failed: (value: TipContent) => requireFeedback(client).tip.failed(value),
  };

  const message: DesktopFeedbackBinding["message"] = {
    show: (value: DesktopMessageOptions): Promise<DesktopMessageResult> =>
      requireFeedback(client).message.show(value),
    info: (value: MessageContent) => requireFeedback(client).message.info(value),
    success: (value: MessageContent) => requireFeedback(client).message.success(value),
    warning: (value: MessageContent) => requireFeedback(client).message.warning(value),
    error: (value: MessageContent) => requireFeedback(client).message.error(value),
    failed: (value: MessageContent) => requireFeedback(client).message.failed(value),
    question: (value: MessageContent) => requireFeedback(client).message.question(value),
    confirm: (value: DesktopMessageConfirmOptions) =>
      requireFeedback(client).message.confirm(value),
  };

  async function notifyError(error: unknown, fallbackMessage?: string): Promise<void> {
    const content = extractErrorMessage(error, fallbackMessage);
    await tip.error(content);
  }

  return {
    tip,
    message,
    notifyError,
  };
}
