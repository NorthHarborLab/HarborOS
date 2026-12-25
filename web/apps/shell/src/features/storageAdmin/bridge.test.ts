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
function localReply(path: string, result: unknown, method = "GET", body?: object) {
  vi.mocked(request).mockImplementationOnce(async (url, init) => {
    expect(url).toBe("/api/storage/local-files/" + path);
    expect(init?.signal).toBe(options.signal);
    expect(init?.method).toBe(method);
    expect(typeof init?.body === "string" ? JSON.parse(init.body) : init?.body).toEqual(body);
    return result;
  });
}
it("passes through Linux places, mounts, indexed listings and POSIX metadata", async () => {
  const places = {
    homePath: "/home/dev",
    currentUser: "dev",
    currentUid: 1001,
    allowSudo: true,
    sudoElevated: false,
    hostAgentConnected: true,
    places: ["主目录", "桌面", "文档", "下载", "图片"].map((name) => ({ name })),
    mounts: [{ mountPath: "/data" }],
  };
  localReply("places", places);
  expect(await local.localPlaces()).toEqual(places);
  const listing = {
    currentPath: "/docs",
    indexed: true,
    writable: false,
    blockedReason: "readonly",
    items: [
      {
        modeOctal: "0640",
        ownerName: "dev",
        groupName: "users",
        symlinkTarget: "a.txt",
        sizeIndexed: true,
      },
    ],
  };
  localReply("entries?path=%2Fdocs&page=1&pageSize=10", listing);
  expect(await local.localEntries({ path: "/docs", page: 1, pageSize: 10 })).toEqual(listing);
});
it("forwards content hashes and sudo without rewriting absolute paths", async () => {
  const path = "/docs/a.txt";
  localReply("content?path=%2Fdocs%2Fa.txt&sudo=true", { content: "hi" });
  expect((await local.localReadContent(path, true)).content).toBe("hi");
  const input = { path, content: "hi", expectedSha256: "hash", sudo: true };
  localReply("content", { sizeBytes: 2 }, "PUT", input);
  expect((await local.localWriteContent(input)).sizeBytes).toBe(2);
});
it("creates and renames files and waits for kernel deletion and restore jobs", async () => {
  localReply("directories", { entryKind: "directory" }, "POST", { parentPath: "/", name: "docs" });
  expect((await local.localCreateDirectory("/", "docs")).entryKind).toBe("directory");
  localReply("rename", {}, "POST", { path: "/docs/b", newName: "a" });
  await local.localRename("/docs/b", "a");
  localReply("delete", { id: "job" }, "POST", { paths: ["/docs"], permanent: false, sudo: false });
  const job = await local.localStartDelete(["/docs"], false, false);
  localReply("delete-jobs/job", { deletedCount: 1 });
  expect((await local.localDeleteStatus(job.id)).deletedCount).toBe(1);
  localReply("trash/restore", { id: "restore" }, "POST", { ids: ["a"] });
  expect((await local.localStartRestore({ ids: ["a"] })).id).toBe("restore");
});
it("preserves archive conflict policies and reports kernel job state", async () => {
  const input = {
    format: "zip" as const,
    sourcePaths: ["/docs"],
    targetPath: "/a.zip",
    overwrite: false,
  };
  localReply("archives/compress", { id: "job" }, "POST", input);
  const job = await local.localCompress(input);
  localReply("archives/jobs/job", { status: "running" });
  expect((await local.localArchiveJob(job.id)).status).toBe("running");
  const extract = {
    archivePath: "/a.zip",
    targetDirectory: "/docs",
    conflictPolicy: "skip" as const,
  };
  localReply("archives/extract", { targetPath: "/docs" }, "POST", extract);
  expect((await local.localExtract(extract)).targetPath).toBe("/docs");
});
it("streams only the requested byte view to the server upload session", async () => {
  const input = {
    directoryPath: "/docs",
    relativePath: "sub/x",
    totalBytes: 4194305,
    chunkSizeBytes: 2,
  };
  localReply("uploads", { sessionId: "upload" }, "POST", input);
  const { sessionId } = await local.localCreateUploadSession(input);
  localReply("uploads/upload/parts/2", { uploadedParts: [2] }, "PUT", new Uint8Array([3, 4]));
  await local.localUploadPart(sessionId, 2, new Uint8Array([99, 3, 4, 99]).subarray(1, 3));
  localReply("uploads/other", { aborted: true }, "DELETE");
  expect(await local.localAbortUploadSession("other")).toEqual({ aborted: true });
  localReply("uploads/upload/complete", { sizeBytes: 4194305 }, "POST");
  expect((await local.localCompleteUploadSession(sessionId)).sizeBytes).toBe(4194305);
});
it("requests one archive ticket for a selection and resolves it on the desktop origin", async () => {
  const paths = ["/a", "/b"];
  const bridge = createStorageAdminBridge({
    ...options,
    kind: "local-files",
    origin: () => "https://desktop.test",
  });
  localReply(
    "download-tickets",
    {
      ticket: "t",
      downloadUrl: "/api/storage/local-files/download/t",
      fileName: "a.zip",
      isArchiveStream: true,
      expiresAt: "later",
    },
    "POST",
    { paths },
  );
  expect((await bridge.localCreateDownloadTicket(paths)).downloadUrl).toBe(
    "https://desktop.test/api/storage/local-files/download/t",
  );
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
  vi.mocked(requestBlob).mockResolvedValueOnce(new Blob(["hi"]));
  localReply("uploads", { sessionId: "u", chunkSizeBytes: 2, totalParts: 1 }, "POST", {
    directoryPath: "/out",
    relativePath: "a.txt",
    totalBytes: 2,
    overwrite: false,
  });
  localReply("uploads/u/parts/1", {}, "PUT", new TextEncoder().encode("hi"));
  localReply("uploads/u/complete", { sizeBytes: 2 }, "POST");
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
it("recognizes the seeded local provider and bucket", async () => {
  const seeded = {
    ...record,
    provider: "local",
    bucketName: "local-oss",
    name: "本地对象存储",
    accessKeyId: "",
  };
  const q = { page: 1, pageSize: 10 };
  reply("files/buckets", { items: [seeded] });
  expect((await admin.providers(q)).items[0]).toMatchObject({ kind: "local", key: "local-oss" });
  reply("files/buckets", { items: [seeded] });
  expect((await admin.buckets(q)).items[0]).toMatchObject({ provider: "local", key: "local-oss" });
  reply("files/buckets", { items: [seeded] });
  const buckets = createBucketsBridge({ ...options, mode: "full", appId: "local-files" });
  expect((await buckets.list())[0]).toMatchObject({ providerKind: "local", key: "local-oss" });
  reply("files/buckets/" + id + "/list?path=", {
    items: [{ ...item, relativePath: "buckets/local-oss/a.txt" }],
  });
  const entries = await buckets.listEntries({ bucketKey: "local-oss" });
  reply("files/buckets/" + id + "/text?path=a.txt", { ...item, content: "hello" });
  expect((await buckets.readText("local-oss", entries.items[0]!.id)).content).toBe("hello");
});
