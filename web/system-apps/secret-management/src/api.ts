import { createDesktopClient, type DesktopSecretScope } from "@mistyberry/desktop-sdk";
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
    if (!items.length) throw new Error("目录已变化，请刷新后重试");
  }
}
