import {
  VxeButton,
  VxeIcon,
  VxeLoading,
  VxeModal,
  VxeNumberInput,
  VxePager,
  VxeRadioGroup,
  VxeTooltip,
} from "vxe-pc-ui";
import { VxeColumn, VxeGrid, VxeTable, VxeToolbar, VxeUI } from "vxe-table";

let initialized = false;

export function initializeDesktopVxeGrid(): void {
  if (initialized) return;
  for (const component of [
    VxeTable,
    VxeColumn,
    VxeGrid,
    VxeToolbar,
    VxeButton,
    VxeIcon,
    VxeLoading,
    VxeModal,
    VxeNumberInput,
    VxePager,
    VxeRadioGroup,
    VxeTooltip,
  ])
    VxeUI.component(component);
  VxeUI.setConfig({
    grid: {
      border: true,
      stripe: true,
      showHeaderOverflow: "ellipsis",
      showOverflow: "ellipsis",
    },
    table: {
      border: true,
      columnConfig: { resizable: true },
      showHeaderOverflow: "ellipsis",
      showOverflow: "ellipsis",
      stripe: true,
    },
  });
  initialized = true;
}

export function bindDesktopVxeTheme(): () => void {
  const synchronize = () =>
    VxeUI.setTheme(document.documentElement.dataset.theme === "dark" ? "dark" : "light");
  synchronize();
  const observer = new MutationObserver(synchronize);
  observer.observe(document.documentElement, { attributeFilter: ["data-theme"], attributes: true });
  return () => observer.disconnect();
}
