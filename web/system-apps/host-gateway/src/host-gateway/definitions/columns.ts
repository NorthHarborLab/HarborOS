import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { Site, Certificate } from "./types";

type Column<T extends object> = NonNullable<VxeTableGridOptions<T>["columns"]>[number] & {
  field: keyof T | "actions";
};

export const siteColumns: Column<Site>[] = [
  { field: "name", title: "站点名称", minWidth: 136 },
  { field: "domain", title: "域名与端口", minWidth: 200, slots: { default: "address" } },
  { field: "upstreamUrl", title: "上游与路由", minWidth: 210, slots: { default: "upstream" } },
  { field: "enableTls", title: "协议与策略", minWidth: 260, slots: { default: "protocols" } },
  { field: "enabled", title: "状态", width: 88, slots: { default: "status" } },
  {
    field: "actions",
    title: "操作",
    width: 234,
    align: "right",
    fixed: "right",
    slots: { default: "actions" },
  },
];
export const certificateColumns: Column<Certificate>[] = [
  { field: "name", title: "证书名称", minWidth: 150 },
  { field: "domains", title: "SAN 域名与 IP 地址", minWidth: 200, slots: { default: "domains" } },
  { field: "sourceKind", title: "来源", width: 98, slots: { default: "source" } },
  { field: "autoRenew", title: "自动续期", minWidth: 165, slots: { default: "renewal" } },
  {
    field: "thumbprintSha256",
    title: "SHA-256 指纹",
    width: 176,
    slots: { default: "fingerprint" },
  },
  {
    field: "daysRemaining",
    title: "剩余有效期",
    width: 112,
    align: "right",
    slots: { default: "validity" },
  },
  {
    field: "actions",
    title: "操作",
    width: 210,
    align: "right",
    fixed: "right",
    slots: { default: "actions" },
  },
];
