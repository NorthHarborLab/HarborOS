import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./style.css";

async function mount(): Promise<void> {
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "object-storage",
      appName: "对象存储",
      permissions: [
        "storage.bucket/read",
        "storage.bucket/create",
        "storage.bucket/edit",
        "storage.bucket/delete",
        "storage.provider/read",
        "storage.provider/create",
        "storage.provider/edit",
        "storage.provider/delete",
        "storage.provider/test",
        "secret.vault/read",
        "storage.file/read",
        "storage.file/edit",
      ],
      handlers: {
        "appBackend.request": (params) => {
          const { path } = params as { path: string };
          const fixtures: Record<string, unknown> = {
            "/profiles": [
              { name: "local", provider: "Local" },
              { name: "r2-main", provider: "S3" },
            ],
            "/buckets": {
              items: [
                {
                  id: "1001",
                  key: "team-archive",
                  name: "团队归档",
                  description: "用于团队文档归档与系统备份",
                  profileName: "local",
                  provider: "Local",
                  maxFileBytes: String(512 * 1024 * 1024),
                  defaultGrantSeconds: 300,
                  maximumGrantSeconds: 3600,
                  defaultAccess: "private",
                  allowBackupTarget: true,
                  permissionCount: 2,
                  enabled: true,
                  createdAt: new Date().toISOString(),
                  updatedAt: new Date().toISOString(),
                  version: "1",
                },
              ],
              total: 1,
              page: 1,
              pageSize: 20,
            },
            "/providers": {
              items: [
                {
                  id: "2001",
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
                  createdAt: new Date().toISOString(),
                  updatedAt: new Date().toISOString(),
                  version: "1",
                },
              ],
              total: 1,
              page: 1,
              pageSize: 20,
            },
            "/cache-status": {
              enabled: true,
              blobCount: 12,
              blobBytes: String(24 * 1024 * 1024),
              maxTotalBytes: String(2 * 1024 * 1024 * 1024),
              maxSingleFileBytes: String(64 * 1024 * 1024),
              hitCount: 38,
              missCount: 6,
            },
          };
          return {
            status: path in fixtures ? 200 : 404,
            bodyText: JSON.stringify(fixtures[path] ?? { code: "preview_unavailable" }),
          };
        },
      },
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}

void mount();
