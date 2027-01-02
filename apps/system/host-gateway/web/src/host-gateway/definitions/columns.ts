import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import type { Certificate, Site } from "./types";

type Column<T extends object> = NonNullable<VxeTableGridOptions<T>["columns"]>[number] & {
  field: keyof T | "actions";
};

export function getSiteColumns(): Column<Site>[] {
  return [
    { field: "name", title: t("colSiteName"), minWidth: 136 },
    { field: "domain", title: t("colDomainPort"), minWidth: 200, slots: { default: "address" } },
    {
      field: "upstreamUrl",
      title: t("colUpstreamRoutes"),
      minWidth: 210,
      slots: { default: "upstream" },
    },
    {
      field: "enableTls",
      title: t("colProtocols"),
      minWidth: 260,
      slots: { default: "protocols" },
    },
    { field: "enabled", title: t("colStatus"), width: 88, slots: { default: "status" } },
    {
      field: "actions",
      title: t("colActions"),
      width: 234,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function getCertificateColumns(): Column<Certificate>[] {
  return [
    { field: "name", title: t("colCertName"), minWidth: 150 },
    {
      field: "domains",
      title: t("colSanDomains"),
      minWidth: 200,
      slots: { default: "domains" },
    },
    { field: "sourceKind", title: t("colSource"), width: 98, slots: { default: "source" } },
    { field: "autoRenew", title: t("colAutoRenew"), minWidth: 165, slots: { default: "renewal" } },
    {
      field: "thumbprintSha256",
      title: t("colFingerprint"),
      width: 176,
      slots: { default: "fingerprint" },
    },
    {
      field: "daysRemaining",
      title: t("colValidity"),
      width: 112,
      align: "right",
      slots: { default: "validity" },
    },
    {
      field: "actions",
      title: t("colActions"),
      width: 210,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
