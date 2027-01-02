import type {
  DesktopNotificationChannel as Channel,
  DesktopNotificationLevelPolicy as Policy,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";

type Columns<T extends object> = NonNullable<VxeTableGridOptions<T>["columns"]>;

export function channelColumns(fields: Set<keyof Channel>, canAct: boolean): Columns<Channel> {
  const columns: Columns<Channel> = [
    {
      field: fields.has("name") ? "name" : "id",
      title: t("colChannelName"),
      minWidth: 160,
      slots: { default: "name" },
    },
  ];
  if (fields.has("adapterCode")) {
    columns.push({ field: "adapterCode", title: t("colAdapter"), minWidth: 120 });
  }
  if (fields.has("isEnabled")) {
    columns.push({
      field: "isEnabled",
      title: t("colStatus"),
      width: 108,
      slots: { default: "enabled" },
    });
  }
  if (fields.has("hasSecret")) {
    columns.push({
      field: "hasSecret",
      title: t("colSecretBinding"),
      width: 108,
      slots: { default: "secret" },
    });
  }
  if (fields.has("updatedAt")) {
    columns.push({
      field: "updatedAt",
      title: t("colUpdatedAt"),
      minWidth: 170,
      slots: { default: "updated" },
    });
  }
  if (canAct) {
    columns.push({
      title: t("colActions"),
      fixed: "right",
      width: 136,
      slots: { default: "actions" },
    });
  }
  return columns;
}

export function policyColumns(canEdit: boolean): Columns<Policy> {
  const columns: Columns<Policy> = [
    { field: "name", title: t("colSeverityLevel"), minWidth: 128 },
    { field: "level", title: t("colLevelKey"), width: 108, slots: { default: "level" } },
    {
      field: "isEnabled",
      title: t("colStatus"),
      width: 108,
      slots: { default: "enabled" },
    },
    {
      field: "targetAccountIds",
      title: t("colTargetUsers"),
      minWidth: 176,
      slots: { default: "targets" },
    },
    {
      field: "updatedAt",
      title: t("colUpdatedAt"),
      minWidth: 170,
      slots: { default: "updated" },
    },
  ];
  if (canEdit) {
    columns.push({
      title: t("colActions"),
      fixed: "right",
      width: 136,
      slots: { default: "actions" },
    });
  }
  return columns;
}
