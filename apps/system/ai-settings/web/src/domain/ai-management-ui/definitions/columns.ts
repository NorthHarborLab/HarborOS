import type { DesktopAiModel } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function buildModelColumns(): Columns<DesktopAiModel> {
  return [
    { field: "upstreamModel", title: t("colModel"), minWidth: 220, slots: { default: "model" } },
    {
      field: "capabilities",
      title: t("colCapabilities"),
      minWidth: 200,
      slots: { default: "capabilities" },
    },
    { field: "tokenPricing", title: t("colPricing"), width: 136, slots: { default: "pricing" } },
    { field: "maxConcurrent", title: t("colMaxConcurrent"), width: 112 },
    { field: "requestsPerMinute", title: t("colRpm"), width: 116 },
    { field: "enabled", title: t("colStatus"), width: 90, slots: { default: "enabled" } },
    {
      align: "right",
      title: t("colActions"),
      width: 96,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
