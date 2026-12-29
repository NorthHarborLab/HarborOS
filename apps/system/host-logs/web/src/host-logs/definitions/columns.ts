import type { DesktopHostRegistry } from "@harbor/desktop-sdk";
import type { VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";
import { t } from "../i18n";

export function createRegistryColumns(): VxeTableGridOptions<DesktopHostRegistry>["columns"] {
  return [
    { field: "ecosystem", title: t("colEcosystem"), width: 100 },
    { field: "source", title: t("colRegistrySource"), minWidth: 230, slots: { default: "source" } },
    { field: "configPath", title: t("colConfigPath"), minWidth: 210, slots: { default: "path" } },
  ];
}
