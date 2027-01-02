import { formatDesktopDate } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { Braces, FileBadge, KeyRound, LockKeyhole, Terminal, Ticket } from "lucide-vue-next";
import type { SecretRow } from "./types";

export const kinds = {
  custom: "自定义",
  apiKey: "API Key",
  ssh: "SSH 连接密钥",
  sshPassword: "SSH 登录密码",
  tls: "TLS / SSL 证书",
  token: "访问令牌",
  signing: "签名密钥",
};
export function kindLabel(kind?: string) {
  return Object.entries(kinds).find(([key]) => key === kind)?.[1] ?? kinds.custom;
}
export function materialIcon(kind?: string) {
  switch (kind) {
    case "ssh":
      return Terminal;
    case "sshPassword":
      return LockKeyhole;
    case "tls":
      return FileBadge;
    case "token":
      return Ticket;
    case "custom":
      return Braces;
    default:
      return KeyRound;
  }
}
export function status(row: SecretRow, now = Date.now()) {
  if (row.deleted) return "已删除";
  if (!row.expiresAt) return "有效";
  const remaining = Date.parse(row.expiresAt) - now;
  if (remaining <= 0) return "已过期";
  return remaining <= 7 * 86400000 ? "即将到期" : "有效";
}
export function secretColumns(): NonNullable<VxeTableGridOptions<SecretRow>["columns"]> {
  return [
    { field: "name", title: "名称", minWidth: 172, slots: { default: "name" } },
    { field: "kind", title: "类型", minWidth: 120, slots: { default: "kind" } },
    {
      field: "version",
      title: "版本",
      width: 68,
      formatter: ({ row }) => (row.version ? "v" + row.version : "—"),
    },
    {
      field: "expiresAt",
      title: "到期时间",
      minWidth: 115,
      formatter: ({ row }) => (row.expiresAt ? formatDesktopDate(row.expiresAt) : "—"),
    },
    { field: "deleted", title: "状态", width: 100, slots: { default: "status" } },
    { title: "操作", width: 168, fixed: "right", slots: { default: "operations" } },
  ];
}
