import type {
  DesktopNotificationChannel as Channel,
  DesktopNotificationLevelPolicy as Policy,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
type Columns<T extends object> = NonNullable<VxeTableGridOptions<T>["columns"]>;
const actions = {
  title: "操作",
  fixed: "right",
  width: 136,
  slots: { default: "actions" },
} as const;
const enabled = {
  field: "isEnabled",
  title: "启用状态",
  width: 108,
  slots: { default: "enabled" },
} as const;
const updated = {
  field: "updatedAt",
  title: "更新时间",
  minWidth: 170,
  slots: { default: "updated" },
} as const;
export function channelColumns(fields: Set<keyof Channel>, canAct: boolean): Columns<Channel> {
  const columns: Columns<Channel> = [
    {
      field: fields.has("name") ? "name" : "id",
      title: "渠道名称",
      minWidth: 160,
      slots: { default: "name" },
    },
  ];
  if (fields.has("adapterCode"))
    columns.push({ field: "adapterCode", title: "适配器", minWidth: 120 });
  if (fields.has("isEnabled")) columns.push(enabled);
  if (fields.has("hasSecret"))
    columns.push({
      field: "hasSecret",
      title: "密钥绑定",
      width: 108,
      slots: { default: "secret" },
    });
  if (fields.has("updatedAt")) columns.push(updated);
  if (canAct) columns.push(actions);
  return columns;
}
export function policyColumns(canEdit: boolean): Columns<Policy> {
  const columns: Columns<Policy> = [
    { field: "name", title: "通知级别", minWidth: 128 },
    { field: "level", title: "级别标识", width: 108, slots: { default: "level" } },
    enabled,
    { field: "targetAccountIds", title: "目标用户", minWidth: 176, slots: { default: "targets" } },
    updated,
  ];
  if (canEdit) columns.push(actions);
  return columns;
}
