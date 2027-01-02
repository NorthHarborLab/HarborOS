import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { FirewallRuleRow } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function hostFirewallColumns(compact = false): Columns<FirewallRuleRow> {
  return [
    {
      field: "index",
      title: "顺序",
      width: compact ? 51 : 58,
      align: "center",
      slots: { default: "index" },
    },
    {
      field: "target",
      title: "动作",
      width: compact ? 73 : 80,
      align: "center",
      slots: { default: "target" },
    },
    {
      field: "humanSummary",
      title: "规则名称",
      minWidth: compact ? 112 : 166,
      slots: { default: "summary" },
    },
    {
      field: "protocol",
      title: compact ? "协议 / 地址" : "协议 / 端口",
      width: compact ? 146 : 118,
      slots: { default: "protocolPort" },
    },
    {
      field: "source",
      title: "来源 / 目标",
      visible: !compact,
      width: 144,
      slots: { default: "scope" },
    },
    {
      field: "packets",
      title: "命中速率",
      width: compact ? 142 : 182,
      slots: { default: "traffic" },
    },
    {
      field: "__actions",
      title: "管理",
      width: compact ? 162 : 174,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
