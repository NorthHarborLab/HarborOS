import type { AppManifest } from "@desktop/core";
import type {
  DesktopStorageAdminKind,
  DesktopStorageBucket,
  DesktopStorageProvider,
} from "@desktop/contracts";
import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

export type StorageAction = "create" | "delete" | "edit" | "read" | "test";

export const storageBucketId = "1920000000000000001";
export const storageSecondBucketId = "1920000000000000002";
export const storageCreatedBucketId = "1920000000000000003";
export const storageProviderId = "1950000000000000001";

export function storageManagementApp(kind: DesktopStorageAdminKind): AppManifest {
  if (kind === "local-files") {
    return {
      id: "local-files",
      packageName: "@mistyberry/local-files",
      menuId: "storage.local-file",
      name: "MistyBerry File",
      description: "统一浏览与管理宿主机本地文件与逻辑桶",
      icon: "mistyberry:local-files",
      version: "1.1.0",
      entryUrl: "http://127.0.0.1:5725/",
      protocolVersion: 1,
      permissions: ["storage.local-file/read"],
      optionalPermissions: [
        "storage.local-file/create",
        "storage.local-file/edit",
        "storage.local-file/delete",
        "storage.local-file/move",
        "storage.local-file/copy",
        "storage.local-file/chmod",
        "storage.local-file/index",
        "storage.file/read",
        "storage.bucket/read",
        "storage.bucket/edit",
      ],
      storageManagement: "local-files",
      bucketStorage: "full",
      defaultSize: { width: 1200, height: 760 },
      minSize: { width: 840, height: 540 },
    };
  }
  return {
    id: "object-storage",
    packageName: "@mistyberry/object-storage",
    menuId: "storage.bucket",
    name: "对象存储",
    description: "统一配置对象存储供应商、逻辑桶、逐用户访问权限及缓存策略",
    icon: "lucide:database",
    version: "1.0.0",
    entryUrl: "http://127.0.0.1:5722/",
    protocolVersion: 1,
    permissionMode: "any",
    permissions: ["storage.bucket/read", "storage.provider/read"],
    optionalPermissions: [
      "storage.bucket/create",
      "storage.bucket/edit",
      "storage.bucket/delete",
      "storage.provider/create",
      "storage.provider/edit",
      "storage.provider/delete",
      "storage.provider/test",
      "secret.vault/read",
      "storage.file/read",
      "storage.file/edit",
    ],
    storageManagement: "object-storage",
    defaultSize: { width: 1120, height: 720 },
    minSize: { width: 780, height: 520 },
  };
}

export function sampleBucket(
  id = storageBucketId,
  index = 1,
  fields: Partial<DesktopStorageBucket> = {},
): DesktopStorageBucket {
  return {
    id,
    key: `bucket-${index}`,
    name: `逻辑桶 ${index}`,
    description: `用途说明 ${index}`,
    profileName: "local",
    provider: "Local",
    maxFileBytes: String(256 * 1024 * 1024),
    defaultGrantSeconds: 300,
    maximumGrantSeconds: 3600,
    defaultAccess: "private",
    allowBackupTarget: false,
    permissionCount: 1,
    enabled: true,
    createdAt: "2026-12-25T00:00:00Z",
    updatedAt: "2026-12-25T00:00:00Z",
    version: "1",
    ...fields,
  };
}

export async function storageManagementFixture(
  page: Page,
  kind: DesktopStorageAdminKind = "object-storage",
  actions: StorageAction[] = ["read", "create", "edit", "delete", "test"],
) {
  await installSession(page);
  const app = storageManagementApp(kind);
  const state = {
    buckets: [sampleBucket(storageBucketId, 1)],
    providers: [
      {
        id: storageProviderId,
        key: "local",
        name: "默认本地存储",
        kind: "local",
        endpoint: null,
        region: null,
        bucket: null,
        rootPath: "/data/storage",
        forcePathStyle: true,
        accessMode: "private",
        secretReference: null,
        credentialsConfigured: true,
        enabled: true,
        createdAt: "2026-12-25T00:00:00Z",
        updatedAt: "2026-12-25T00:00:00Z",
        version: "1",
      } as DesktopStorageProvider,
    ],
  };

  await page.route("**/desktop-config.json", async (route) => {
    const source = await route.fetch();
    const config = (await source.json()) as { allowedAppOrigins: string[] };
    const origin = new URL(app.entryUrl).origin;
    if (!config.allowedAppOrigins.includes(origin)) config.allowedAppOrigins.push(origin);
    return json(route, config);
  });

  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { ...fixtureCatalog, apps: [app] }),
  );

  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "storage.bucket", actions: actions.filter((a) => a !== "test") },
        { resource: "storage.provider", actions },
        { resource: "storage.file", actions: ["read", "edit"] },
        { resource: "secret.vault", actions: ["read"] },
      ],
    }),
  );

  await page.route("**/api/storage/profiles", (route) =>
    json(route, [{ name: "local", provider: "Local" }]),
  );

  await page.route("**/api/storage/buckets**", (route) => {
    const url = new URL(route.request().url());
    const pageNum = Number(url.searchParams.get("page") ?? "1");
    const pageSize = Number(url.searchParams.get("pageSize") ?? "20");
    const search = (url.searchParams.get("search") ?? "").trim().toLowerCase();
    const filtered = search
      ? state.buckets.filter(
          (b) => b.name.toLowerCase().includes(search) || b.key.toLowerCase().includes(search),
        )
      : state.buckets;
    const start = (pageNum - 1) * pageSize;
    return json(route, {
      items: filtered.slice(start, start + pageSize),
      total: filtered.length,
      page: pageNum,
      pageSize,
    });
  });

  await page.route("**/api/storage/providers**", (route) =>
    json(route, {
      items: state.providers,
      total: state.providers.length,
      page: 1,
      pageSize: 20,
    }),
  );

  await page.route("**/api/storage/cache/status", (route) =>
    json(route, {
      enabled: true,
      blobCount: 0,
      blobBytes: "0",
      maxTotalBytes: String(2 * 1024 * 1024 * 1024),
      maxSingleFileBytes: String(64 * 1024 * 1024),
      hitCount: 0,
      missCount: 0,
    }),
  );

  return state;
}

export async function openStorageManagement(
  page: Page,
  kind: DesktopStorageAdminKind = "object-storage",
) {
  const name = storageManagementApp(kind).name;
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page
    .locator(".start-app")
    .filter({ has: page.getByText(name, { exact: true }) })
    .click();
  const win = page.getByRole("region", { name, exact: true });
  await expect(win).toBeVisible();
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  return { frame, win };
}
