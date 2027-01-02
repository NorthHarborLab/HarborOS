import { beforeEach, describe, expect, it, vi } from "vitest";
import { createDesktopClient } from "./desktopSdkShim";

const request = vi.hoisted(() => vi.fn());
vi.mock("@mistyberry/desktop-sdk", () => ({
  createDesktopClient: () => ({
    appBackend: { request },
    storageAdmin: {},
    permissions: {},
  }),
}));

describe("object-storage desktop adapter", () => {
  beforeEach(() => {
    request.mockReset().mockResolvedValue({ status: 200, bodyText: "[]" });
  });

  it("uses the app backend for provider and bucket administration", async () => {
    const client = createDesktopClient();
    const api = client.storageAdmin;
    expect(await client.permissions.can("storage.bucket", "read")).toBe(true);
    const query = { page: 2, pageSize: 10, search: "test" };
    const provider = {
      key: "local",
      name: "Local",
      kind: "local" as const,
      endpoint: null,
      region: null,
      bucket: null,
      rootPath: null,
      forcePathStyle: true,
      accessMode: "private" as const,
      secretReference: null,
      enabled: true,
    };
    const bucket = {
      key: "docs",
      name: "Docs",
      profileName: "Local",
      maxFileBytes: "4096",
      defaultGrantSeconds: 60,
      maximumGrantSeconds: 300,
      defaultAccess: "private" as const,
      allowBackupTarget: false,
      enabled: true,
    };
    const acl = { defaultAccess: "private" as const, version: "4", rules: [] };
    const policy = {
      sessionCleanupEnabled: false,
      scheduleKind: "interval" as const,
      intervalSeconds: 1800,
      cronExpression: null,
      timeZoneId: "UTC",
    };
    await api.providers(query);
    await api.providerSecretRecords();
    await api.createProvider(provider);
    await api.updateProvider("a/b", { ...provider, version: "1" });
    await api.testProvider("a/b");
    await api.deleteProvider("a/b", "2");
    await api.profiles();
    await api.buckets(query);
    await api.createBucket(bucket);
    await api.updateBucket("b", { ...bucket, version: "3" });
    await api.bucketAccountOptions();
    await api.bucketPermissions("b");
    await api.updateBucketPermissions("b", acl);
    await api.deleteBucket("b", "5");
    await api.maintenancePolicy();
    await api.updateMaintenancePolicy(policy);
    await api.cacheStatus();
    await api.clearCache();
    expect(request.mock.calls.map(([input]) => input)).toEqual([
      { method: "GET", path: "/providers", query },
      { method: "GET", path: "/secrets" },
      { method: "POST", path: "/providers", body: provider },
      { method: "PUT", path: "/providers/a%2Fb", body: { ...provider, version: "1" } },
      { method: "POST", path: "/providers/a%2Fb/test" },
      { method: "DELETE", path: "/providers/a%2Fb", query: { version: "2" } },
      { method: "GET", path: "/profiles" },
      { method: "GET", path: "/buckets", query },
      { method: "POST", path: "/buckets", body: bucket },
      { method: "PUT", path: "/buckets/b", body: { ...bucket, version: "3" } },
      { method: "GET", path: "/accounts" },
      { method: "GET", path: "/buckets/b/permissions" },
      { method: "PUT", path: "/buckets/b/permissions", body: acl },
      { method: "DELETE", path: "/buckets/b", query: { version: "5" } },
      { method: "GET", path: "/maintenance-policy" },
      { method: "PUT", path: "/maintenance-policy", body: policy },
      { method: "GET", path: "/cache-status" },
      { method: "POST", path: "/cache/clear" },
    ]);
  });

  it("preserves errors and accepts empty responses", async () => {
    const api = createDesktopClient().storageAdmin;
    request.mockResolvedValueOnce({
      status: 409,
      bodyText: '{"code":"version_conflict","message":"refresh"}',
    });
    await expect(api.deleteBucket("b", "3")).rejects.toMatchObject({
      status: 409,
      code: "version_conflict",
      message: "refresh",
    });
    request.mockResolvedValueOnce({ status: 204, bodyText: "" });
    await expect(api.deleteBucket("b", "4")).resolves.toBeUndefined();
  });
});
