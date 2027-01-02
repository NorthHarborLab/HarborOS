import type { DesktopRemoteHostItem } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function remoteHostOverviewColumns(compact = false): Columns<DesktopRemoteHostItem> {
  return [
    { field: "name", title: "主机名称", minWidth: compact ? 144 : 158, slots: { default: "host" } },
    {
      field: "host",
      title: compact ? "SSH 地址" : "地址",
      minWidth: compact ? 164 : 142,
      slots: { default: "endpoint" },
    },
    {
      field: "username",
      title: "用户",
      visible: !compact,
      minWidth: 82,
      slots: { default: "username" },
    },
    {
      field: "lastOsSummary",
      title: "系统",
      visible: !compact,
      minWidth: 120,
      slots: { default: "osSummary" },
    },
    {
      field: "pinnedFingerprint",
      title: "主机指纹",
      minWidth: 92,
      slots: { default: "fingerprint" },
    },
    {
      field: "__actions",
      title: "操作",
      width: compact ? 228 : 260,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
