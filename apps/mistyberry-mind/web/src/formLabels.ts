import type { Directive } from "vue";
import { t } from "./i18n";

// SDK 1.2.3 localizes neither of these controls and exposes no label props for them.
// Keep native dialog controls, focus and cancel handling intact.
export const vFormLabels: Directive<HTMLDialogElement, string> = (dialog) => {
  const cancel = dialog.querySelector(".modal-footer button.secondary");
  const close = dialog.querySelector(".window-chrome-close");
  if (cancel && cancel.textContent !== t("formCancel")) cancel.textContent = t("formCancel");
  if (close) close.setAttribute("aria-label", t("formClose"));
};
