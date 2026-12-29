import type { createFeedbackClient } from "./feedbackClient";

export type DesktopFeedbackBinding = ReturnType<typeof createFeedbackClient>;

const bindings: DesktopFeedbackBinding[] = [];

/** Registers the current module feedback facade for useAppFeedback() calls without an explicit client. */
export function bindDesktopFrameworkFeedback(feedback: DesktopFeedbackBinding): () => void {
  bindings.push(feedback);
  let active = true;
  return () => {
    if (!active) return;
    active = false;
    const index = bindings.lastIndexOf(feedback);
    if (index >= 0) bindings.splice(index, 1);
  };
}

/** Returns the feedback facade owned by the most recently created live desktop client. */
export function desktopFrameworkFeedback(): DesktopFeedbackBinding | undefined {
  return bindings.at(-1);
}
