import { formatDesktopDate } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { Braces, FileBadge, KeyRound, LockKeyhole, Terminal, Ticket } from "lucide-vue-next";
import { t } from "../i18n";
import type { SecretRow } from "./types";

export const SECRET_KIND_KEYS = [
  "custom",
  "apiKey",
  "ssh",
  "sshPassword",
  "tls",
  "token",
  "signing",
] as const;

export type SecretKindKey = (typeof SECRET_KIND_KEYS)[number];

export type SecretStatusCode = "deleted" | "expired" | "expiring" | "valid";

export function secretKindOptions(): Array<{ key: SecretKindKey; label: string }> {
  return [
    { key: "custom", label: t("kind.custom") },
    { key: "apiKey", label: t("kind.apiKey") },
    { key: "ssh", label: t("kind.ssh") },
    { key: "sshPassword", label: t("kind.sshPassword") },
    { key: "tls", label: t("kind.tls") },
    { key: "token", label: t("kind.token") },
    { key: "signing", label: t("kind.signing") },
  ];
}

export function kindLabel(kind?: string): string {
  switch (kind) {
    case "apiKey":
      return t("kind.apiKey");
    case "ssh":
      return t("kind.ssh");
    case "sshPassword":
      return t("kind.sshPassword");
    case "tls":
      return t("kind.tls");
    case "token":
      return t("kind.token");
    case "signing":
      return t("kind.signing");
    default:
      return t("kind.custom");
  }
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

export function secretStatusCode(row: SecretRow, now = Date.now()): SecretStatusCode {
  if (row.deleted) return "deleted";
  if (!row.expiresAt) return "valid";
  const remaining = Date.parse(row.expiresAt) - now;
  if (remaining <= 0) return "expired";
  return remaining <= 7 * 86400000 ? "expiring" : "valid";
}

export function status(row: SecretRow, now = Date.now()): string {
  const code = secretStatusCode(row, now);
  switch (code) {
    case "deleted":
      return t("status.deleted");
    case "expired":
      return t("status.expired");
    case "expiring":
      return t("status.expiring");
    default:
      return t("status.valid");
  }
}

export function secretColumns(): NonNullable<VxeTableGridOptions<SecretRow>["columns"]> {
  return [
    { field: "name", title: t("col.name"), minWidth: 172, slots: { default: "name" } },
    { field: "kind", title: t("col.kind"), minWidth: 120, slots: { default: "kind" } },
    {
      field: "version",
      title: t("col.version"),
      width: 68,
      formatter: ({ row }) => (row.version ? "v" + row.version : "—"),
    },
    {
      field: "expiresAt",
      title: t("col.expiresAt"),
      minWidth: 115,
      formatter: ({ row }) => (row.expiresAt ? formatDesktopDate(row.expiresAt) : "—"),
    },
    { field: "deleted", title: t("col.status"), width: 108, slots: { default: "status" } },
    { title: t("col.operations"), width: 176, fixed: "right", slots: { default: "operations" } },
  ];
}
