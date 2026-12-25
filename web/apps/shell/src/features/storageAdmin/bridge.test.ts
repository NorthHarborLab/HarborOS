import { reply } from "../hostServices/nativeTest";
import { createBucketsBridge } from "../buckets/bridge";
import type { AppManifest } from "@desktop/core";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { request, requestBlob } from "../auth/api";
import { canUseStorageAdmin, createStorageAdminBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
  requestBlob: vi.fn(),
}));
const bucketRead = "storage.bucket/read";
const bucketEdit = "storage.bucket/edit";
const providerRead = "storage.provider/read";
const id = "257324193587204101";
const app: AppManifest = {
  id: "object-storage",
  name: "对象存储",
  description: "",
  icon: "lucide:database",
  version: "1.0.0",
  entryUrl: "https://storage.example/",
  protocolVersion: 1,
  storageManagement: "object-storage",
  permissionMode: "any",
  permissions: [bucketRead, providerRead],
  optionalPermissions: [bucketEdit, "storage.bucket/delete", "storage.provider/delete"],
  defaultSize: { width: 1080, height: 700 },
  minSize: { width: 760, height: 500 },
};
beforeEach(() => vi.resetAllMocks());
afterEach(() => vi.unstubAllGlobals());

it("requires matching kinds and independent read and action permissions", () => {
  expect(canUseStorageAdmin(app, app, [bucketRead, bucketEdit], "object-storage", bucketEdit)).toBe(
    true,
  );
  expect(canUseStorageAdmin(app, app, [bucketEdit], "object-storage", bucketEdit)).toBe(false);
  expect(
    canUseStorageAdmin(
      app,
      { ...app, storageManagement: "local-files" },
      [bucketRead, bucketEdit],
      "object-storage",
      bucketEdit,
    ),
  ).toBe(false);
});

it("keeps object-storage bucket management isolated from local-files before HTTP", async () => {
  const bridge = createStorageAdminBridge({
    accountId: id,
    kind: "local-files",
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
    onChanged: async () => undefined,
  });
  await expect(bridge.buckets({ page: 1, pageSize: 20 })).rejects.toMatchObject({ status: 403 });
  expect(request).not.toHaveBeenCalled();
});

const options = {
  accountId: id,
  signal: new AbortController().signal,
  active: () => true,
  can: () => true,
  onChanged: vi.fn(async () => undefined),
};
const local = createStorageAdminBridge({ ...options, kind: "local-files" });
const admin = createStorageAdminBridge({ ...options, kind: "object-storage" });
const item = {
  relativePath: "docs/a.txt",
  name: "a.txt",
  sizeBytes: 2,
  modifiedAtMs: 1000,
  extension: ".txt",
  isDirectory: false,
};
const config = {
  name: "store",
  provider: "s3",
  endpoint: "https://s3.test",
  bucketName: "test",
  region: "auto",
  accessKeyId: "key",
  secretKeyRef: "ref",
  prefix: "docs",
  enabled: true,
};
const record = { ...config, id, updatedAtMs: 1000 };
it("maps provider setup and bucket CRUD to the same native records", async () => {
  reply("files/buckets", record, "POST", config);
  expect(
    await admin.createProvider({
      name: "store",
      kind: "s3-compatible",
      endpoint: config.endpoint,
      bucket: "test",
      region: "auto",
      key: "key",
      rootPath: "docs",
      forcePathStyle: false,
      secretReference: "ref",
      enabled: true,
      accessMode: "private",
    }),
  ).toMatchObject({ id, key: "key" });
  reply("files/buckets", { items: [record] });
  expect((await admin.buckets({ page: 1, pageSize: 10 })).items[0]).toMatchObject({
    id,
    key: "test",
    profileName: "store",
  });
  const input = {
    name: "more",
    enabled: true,
    profileName: "store",
    maxFileBytes: "100",
    defaultGrantSeconds: 60,
    maximumGrantSeconds: 60,
    allowBackupTarget: false,
    defaultAccess: "private" as const,
  };
  reply("files/buckets", { items: [record] });
  reply("files/buckets", record, "POST", { ...config, name: "more", bucketName: "more" });
  await admin.createBucket({ ...input, key: "more" });
  reply("files/buckets", { items: [record] });
  reply("files/buckets/" + id, record, "PUT", { ...config, name: "more" });
  await admin.updateBucket(id, { ...input, version: "1000" });
  reply("files/buckets/" + id, undefined, "DELETE");
  await admin.deleteBucket(id, "1000");
});
it("lists metadata only with both grants and rechecks them after a read", async () => {
  let allowed = true;
  const bridge = createStorageAdminBridge({
    ...options,
    kind: "object-storage",
    can: (p) => p === providerRead || (allowed && p === "secret.vault/read"),
  });
  reply("secrets", { items: [{ secretKey: "demo/key" }] });
  expect(await bridge.providerSecretRecords()).toEqual(["demo/key"]);
  reply("secrets", { items: [{ secretKey: "../bad" }] });
  await expect(bridge.providerSecretRecords()).rejects.toThrow();
  vi.mocked(request).mockImplementationOnce(async () => {
    allowed = false;
    return { items: [] };
  });
  await expect(bridge.providerSecretRecords()).rejects.toMatchObject({ status: 403 });
  await expect(bridge.providerSecretRecords()).rejects.toMatchObject({ status: 403 });
  expect(request).toHaveBeenCalledTimes(3);
});
it("lists relative paths and converts file metadata", async () => {
  reply("files/list?path=docs", { currentPath: "docs", rootPath: "/var/workspace", items: [item] });
  expect(await local.localEntries({ path: "/docs", page: 1, pageSize: 10 })).toMatchObject({
    currentPath: "/docs",
    parentPath: "/",
    items: [{ path: "/docs/a.txt", entryKind: "file" }],
  });
});
it("uses GET and PUT text and never sends shell-only fields", async () => {
  reply("files/text?path=docs%2Fa.txt", { ...item, content: "hi" });
  expect((await local.localReadContent("/docs/a.txt", true)).content).toBe("hi");
  reply("files/text", item, "PUT", { relativePath: "docs/a.txt", content: "hi" });
  expect(
    (await local.localWriteContent({ path: "/docs/a.txt", content: "hi", sudo: true })).sizeBytes,
  ).toBe(2);
});
it("creates, renames and permanently deletes workspace paths", async () => {
  reply("files/mkdir", { ...item, name: "docs", relativePath: "docs", isDirectory: true }, "POST", {
    relativePath: "docs",
  });
  expect((await local.localCreateDirectory("/", "docs")).entryKind).toBe("directory");
  reply("files/rename", item, "POST", { sourcePath: "docs/b.txt", targetName: "a.txt" });
  await local.localRename("/docs/b.txt", "a.txt");
  reply("files?path=docs%2Fa.txt", undefined, "DELETE");
  const job = await local.localStartDelete(["/docs/a.txt"], true, false);
  expect((await local.localDeleteStatus(job.id)).deletedCount).toBe(1);
  await expect(local.localStartDelete(["/docs"], false, false)).rejects.toMatchObject({
    code: "UNSUPPORTED",
  });
});
it("translates ZIP and unzip results into completed jobs", async () => {
  reply("files/zip", { ...item, relativePath: "a.zip" }, "POST", {
    sourcePath: "docs",
    targetPath: "a.zip",
  });
  const job = await local.localCompress({
    format: "zip",
    sourcePaths: ["/docs"],
    targetPath: "/a.zip",
    overwrite: true,
  });
  expect((await local.localArchiveJob(job.id)).status).toBe("completed");
  reply("files/unzip", { items: [item], currentPath: "docs" }, "POST", {
    sourcePath: "a.zip",
    targetPath: "docs",
  });
  expect(
    (
      await local.localExtract({
        archivePath: "/a.zip",
        targetDirectory: "/docs",
        conflictPolicy: "overwrite",
      })
    ).targetPath,
  ).toBe("/docs");
});
it("assembles out-of-order byte views and submits one bounded Base64 upload", async () => {
  const input = {
    directoryPath: "/docs",
    relativePath: "sub/x",
    totalBytes: 4,
    chunkSizeBytes: 2,
    overwrite: true,
  };
  const { sessionId } = await local.localCreateUploadSession(input);
  await local.localUploadPart(sessionId, 2, new Uint8Array([99, 3, 4, 99]).subarray(1, 3));
  await expect(local.localCompleteUploadSession(sessionId)).rejects.toThrow("missing_parts");
  await local.localUploadPart(sessionId, 1, new Uint8Array([1, 2]));
  reply("files/upload", { ...item, relativePath: "docs/sub/x", sizeBytes: 4 }, "POST", {
    directoryPath: "docs/sub",
    fileName: "x",
    contentBase64: "AQIDBA==",
  });
  expect((await local.localCompleteUploadSession(sessionId)).sizeBytes).toBe(4);
  await expect(local.localCreateUploadSession({ ...input, totalBytes: 4194305 })).rejects.toThrow();
});
it("authenticates binary downloads and revokes blob URLs on abort", async () => {
  const controller = new AbortController();
  const revoke = vi.spyOn(URL, "revokeObjectURL");
  const bridge = createStorageAdminBridge({
    ...options,
    kind: "local-files",
    signal: controller.signal,
  });
  vi.mocked(requestBlob).mockResolvedValueOnce(new Blob(["hi"]));
  const ticket = await bridge.localCreateDownloadTicket(["/docs/a.txt"]);
  expect(requestBlob).toHaveBeenCalledWith(
    "/api/system/files/download?path=docs%2Fa.txt",
    expect.objectContaining({ method: "GET" }),
    "application/octet-stream",
  );
  controller.abort();
  expect(revoke).toHaveBeenCalledWith(ticket.downloadUrl);
  revoke.mockRestore();
});
it("limits file pickers to non-elevated directory listings and rechecks access", async () => {
  let granted = true;
  const bridge = createStorageAdminBridge({
    accountId: id,
    kind: "local-files",
    signal: new AbortController().signal,
    active: () => true,
    can: () => false,
    canListLocalEntries: () => granted,
    onChanged: async () => undefined,
  });
  const input = { page: 1, pageSize: 50 };
  await expect(bridge.localEntries({ ...input, sudo: true })).rejects.toMatchObject({
    status: 403,
  });
  await expect(bridge.localReadContent("/demo.db")).rejects.toMatchObject({ status: 403 });
  expect(request).not.toHaveBeenCalled();
  vi.mocked(request).mockResolvedValueOnce({ items: [] });
  await expect(bridge.localEntries(input)).resolves.toMatchObject({ items: [] });
  vi.mocked(request).mockImplementationOnce(async () => {
    granted = false;
    return { items: [] };
  });
  await expect(bridge.localEntries(input)).rejects.toMatchObject({ status: 403 });
  await expect(bridge.localEntries(input)).rejects.toMatchObject({ status: 403 });
  expect(request).toHaveBeenCalledTimes(2);
});

it("transfers bucket entries only within the window that listed them", async () => {
  const optionsForBucket = { ...options, mode: "full" as const, appId: "local-files" };
  const bridge = createBucketsBridge(optionsForBucket);
  const root = "buckets/" + id;
  reply("files/buckets", { items: [record] });
  reply("files/list?path=" + encodeURIComponent(root), {
    items: [{ ...item, relativePath: root + "/a.txt" }],
  });
  const { items } = await bridge.listEntries({ bucketKey: "test" });
  const input = { sourceBucketKey: "test", entryIds: [items[0]!.id], targetLocalDirectory: "/out" };
  reply("files/buckets", { items: [record] });
  reply("files/list?path=out", { items: [] });
  vi.mocked(requestBlob).mockResolvedValueOnce(new Blob(["hi"]));
  reply("files/upload", item, "POST", {
    directoryPath: "out",
    fileName: "a.txt",
    contentBase64: "aGk=",
  });
  const job = await local.transferBucketToLocal(input);
  expect((await local.transferJobStatus(job.jobId)).transferredBytes).toBe(2);
  const other = createStorageAdminBridge({
    ...options,
    kind: "local-files",
    signal: new AbortController().signal,
  });
  reply("files/buckets", { items: [record] });
  await expect(other.transferBucketToLocal(input)).rejects.toThrow("path_forbidden");
});
it("prevents implicit ZIP replacement and extraction over existing files", async () => {
  reply("files/list?path=", { items: [{ ...item, name: "a.zip", relativePath: "a.zip" }] });
  await expect(
    local.localCompress({ format: "zip", sourcePaths: ["/docs"], targetPath: "/a" }),
  ).rejects.toThrow("duplicate_key");
  reply("files/list?path=docs", { items: [item] });
  await expect(
    local.localExtract({ archivePath: "/a.zip", targetDirectory: "/docs", conflictPolicy: "skip" }),
  ).rejects.toMatchObject({ code: "UNSUPPORTED" });
  expect(request).toHaveBeenCalledTimes(2);
});
