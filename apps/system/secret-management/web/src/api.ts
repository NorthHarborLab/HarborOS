import { createDesktopClient, type DesktopSecretScope } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";

export const desktop = createDesktopClient({ timeoutMs: 120000 });
export const secrets = desktop.secretManagement;

export async function readDirectory(
  view: "keys" | "folders",
  scope: DesktopSecretScope = "personal",
) {
  const rows: import("./definitions/types").SecretRow[] = [];
  for (;;) {
    const { items, total } = await secrets.list({ view, scope, offset: rows.length, limit: 100 });
    rows.push(...items);
    if (rows.length >= total) return rows;
    if (!items.length) throw new Error(t("api.directoryChanged"));
  }
}
