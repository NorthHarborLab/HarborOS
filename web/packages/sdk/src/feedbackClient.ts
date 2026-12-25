import type {
  DesktopMessageButton,
  DesktopMessageOptions,
  DesktopMessageResult,
  DesktopMessageType,
  DesktopTipOptions,
  DesktopTipType,
} from "@desktop/contracts";

type Call = <T>(method: "feedback.message" | "feedback.tip", params?: unknown) => Promise<T>;

export interface DesktopMessageAction extends DesktopMessageButton {
  callback?: () => void | Promise<void>;
}

export interface DesktopMessageConfirmOptions extends Omit<DesktopMessageOptions, "buttons"> {
  buttons: DesktopMessageAction[];
}

type MessageContent = string | Omit<DesktopMessageOptions, "type">;
type TipContent = string | Omit<DesktopTipOptions, "type">;

export function createFeedbackClient(call: Call) {
  const showMessage = (type: DesktopMessageType, value: MessageContent) =>
    call<DesktopMessageResult>("feedback.message", options(type, value));
  const showTip = (type: DesktopTipType, value: TipContent) =>
    call<void>("feedback.tip", options(type, value));
  return {
    message: {
      show: (value: DesktopMessageOptions) => call<DesktopMessageResult>("feedback.message", value),
      info: (value: MessageContent) => showMessage("info", value),
      success: (value: MessageContent) => showMessage("success", value),
      warning: (value: MessageContent) => showMessage("warning", value),
      error: (value: MessageContent) => showMessage("error", value),
      failed: (value: MessageContent) => showMessage("failed", value),
      async question(value: MessageContent): Promise<boolean> {
        const result = await showMessage("question", value);
        return result.buttonId === "confirm";
      },
      async confirm(value: DesktopMessageConfirmOptions): Promise<DesktopMessageResult> {
        const result = await call<DesktopMessageResult>("feedback.message", {
          ...value,
          buttons: value.buttons.map(({ id, label, variant, autofocus }) => ({
            id,
            label,
            ...(variant ? { variant } : {}),
            ...(autofocus !== undefined ? { autofocus } : {}),
          })),
        });
        const action = value.buttons.find((button) => button.id === result.buttonId);
        await action?.callback?.();
        return result;
      },
    },
    tip: {
      show: (value: DesktopTipOptions) => call<void>("feedback.tip", value),
      info: (value: TipContent) => showTip("info", value),
      success: (value: TipContent) => showTip("success", value),
      warning: (value: TipContent) => showTip("warning", value),
      error: (value: TipContent) => showTip("error", value),
      failed: (value: TipContent) => showTip("failed", value),
    },
  };
}

function options<TType extends string, TOptions extends { content: string }>(
  type: TType,
  value: string | Omit<TOptions, "type">,
): TOptions & { type: TType } {
  return (typeof value === "string" ? { type, content: value } : { type, ...value }) as TOptions & {
    type: TType;
  };
}
