export type DesktopMessageType = "info" | "success" | "warning" | "error" | "failed" | "question";

export type DesktopTipType = Exclude<DesktopMessageType, "question">;
export type DesktopMessageButtonVariant = "primary" | "secondary" | "danger";

export interface DesktopMessageButton {
  id: string;
  label: string;
  variant?: DesktopMessageButtonVariant;
  autofocus?: boolean;
}

export interface DesktopMessageOptions {
  type?: DesktopMessageType;
  title?: string;
  content: string;
  buttons?: DesktopMessageButton[];
}

export interface DesktopMessageResult {
  buttonId: string | null;
}

export interface DesktopTipOptions {
  type?: DesktopTipType;
  content: string;
  durationMs?: number;
  icon?: boolean;
}

export interface DesktopFeedback {
  message(options: DesktopMessageOptions): Promise<DesktopMessageResult>;
  tip(options: DesktopTipOptions): Promise<void>;
}

export type DesktopFeedbackMethod = "feedback.message" | "feedback.tip";
