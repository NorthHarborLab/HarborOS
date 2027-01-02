import type { DesktopStorageAdmin } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchStorageAdmin } from "./storageAdmin";
import { createStorageAdminClient } from "./storageAdminClient";

const id = "257324193587204101";
function service(): DesktopStorageAdmin {
  const method = () => vi.fn();
  return {
    maintenancePolicy: method(),
    updateMaintenancePolicy: method(),
    cacheStatus: method(),
    clearCache: method(),
    localTrashPolicy: method(),
    updateLocalTrashPolicy: method(),
    providers: method(),
    providerSecretRecords: method(),
    createProvider: method(),
    updateProvider: method(),
    deleteProvider: method(),
    testProvider: method(),
    profiles: method(),
    buckets: method(),
    createBucket: method(),
    updateBucket: method(),
    deleteBucket: method(),
    bucketAccountOptions: method(),
    bucketPermissions: method(),
    updateBucketPermissions: method(),
    transferLocalToBucket: method(),
    transferBucketToLocal: method(),
    transferJobStatus: method(),
    cancelTransferJob: method(),
    localPlaces: method(),
    localEntries: method(),
    localTree: method(),
    localProperties: method(),
    localSearch: method(),
    localCalculateSize: method(),
    localCreateDirectory: method(),
    localCopy: method(),
    localMove: method(),
    localRename: method(),
    localStartDelete: method(),
    localDeleteStatus: method(),
    localTrashList: method(),
    localStartPurge: method(),
    localStartRestore: method(),
    localSetPermissions: method(),
    localReadContent: method(),
    localWriteContent: method(),
    localCreateMediaTicket: method(),
    localIndexStatus: method(),
    localUpdateIndexIgnoreRules: method(),
    localScanIndex: method(),
    localRemoveIndexRoot: method(),
    localArchiveEntries: method(),
    localCompress: method(),
    localExtract: method(),
    localArchiveJob: method(),
    localCancelArchiveJob: method(),
    localCreateUploadSession: method(),
    localGetUploadSession: method(),
    localUploadPart: method(),
    localCompleteUploadSession: method(),
    localAbortUploadSession: method(),
    localDownload: method(),
    localCreateDownloadTicket: method(),
  };
}
it("rejects arbitrary paths, invalid ids, pagination and numeric versions", async () => {
  const capability = service();
  for (const [method, params] of [
    ["storageAdmin.request", { path: "/api/storage/buckets" }],
    ["storageAdmin.buckets", { query: { page: 0, pageSize: 20 } }],
    ["storageAdmin.bucketPermissions", { bucketId: "../grant" }],
    ["storageAdmin.deleteBucket", { id, version: 1 }],
  ] as const)
    await expect(dispatchStorageAdmin(method as never, params, capability)).rejects.toMatchObject({
      status: 400,
    });
  for (const method of Object.values(capability)) expect(method).not.toHaveBeenCalled();
});
it("keeps fixed bucket, ACL, cache, transfer and provider operations through the typed client", async () => {
  const capability = service();
  const client = createStorageAdminClient(
    async (method, params) => (await dispatchStorageAdmin(method, params, capability)) as never,
  );
  await client.buckets({ page: 1, pageSize: 100 });
  expect(capability.buckets).toHaveBeenCalledExactlyOnceWith({
    page: 1,
    pageSize: 100,
  });
  await client.bucketPermissions(id);
  expect(capability.bucketPermissions).toHaveBeenCalledExactlyOnceWith(id);
  await client.updateBucketPermissions(id, {
    defaultAccess: "all-users-read",
    version: "1",
    rules: [{ accountId: id, accessLevel: "read-write", allowDelete: true }],
  });
  expect(capability.updateBucketPermissions).toHaveBeenCalledOnce();
  await client.cacheStatus();
  expect(capability.cacheStatus).toHaveBeenCalledOnce();
  await client.clearCache();
  expect(capability.clearCache).toHaveBeenCalledOnce();
  await client.transferLocalToBucket({
    localPaths: ["/home/hope/data.bin"],
    targetBucketKey: "backups",
  });
  expect(capability.transferLocalToBucket).toHaveBeenCalledOnce();
  await client.testProvider(id);
  expect(capability.testProvider).toHaveBeenCalledExactlyOnceWith(id);
});
it("fails closed when storage administration was not bound", async () => {
  await expect(
    dispatchStorageAdmin("storageAdmin.cacheStatus", {}, undefined),
  ).rejects.toMatchObject({ status: 403 });
});

it("passes a whole record reference without requiring or manufacturing plaintext credentials", async () => {
  const capability = service();
  const client = createStorageAdminClient(
    async (method, params) => (await dispatchStorageAdmin(method, params, capability)) as never,
  );
  await client.providerSecretRecords();
  expect(capability.providerSecretRecords).toHaveBeenCalledExactlyOnceWith();
  const input = {
    key: "r2",
    name: "R2",
    kind: "cloudflare-r2" as const,
    endpoint: "https://r2.example",
    region: "auto",
    bucket: "files",
    rootPath: null,
    forcePathStyle: true,
    accessMode: "private" as const,
    enabled: true,
    secretReference: "secrets/storage/r2",
  };
  await client.createProvider(input);
  expect(capability.createProvider).toHaveBeenCalledExactlyOnceWith(input);
  const { key: omittedKey, ...rest } = input;
  expect(omittedKey).toBe("r2");
  const update = { ...rest, secretReference: "storage/r2", version: "1" };
  await client.updateProvider(id, update);
  expect(capability.updateProvider).toHaveBeenCalledExactlyOnceWith(id, update);
});

it("rejects out-of-scope, noncanonical and malformed storage secret record references", async () => {
  const capability = service();
  const input = {
    key: "r2",
    name: "R2",
    kind: "cloudflare-r2",
    endpoint: "https://r2.example",
    region: "auto",
    bucket: "files",
    rootPath: null,
    forcePathStyle: true,
    accessMode: "private",
    enabled: true,
  };
  for (const secretReference of [
    "/other/r2",
    ".hidden/r2",
    "secrets/../r2",
    "secrets//r2",
    " secrets/r2",
    "secrets/r2/",
    "secrets/",
    123,
    { path: "secrets/r2" },
    "secrets/" + "x".repeat(512),
  ]) {
    await expect(
      dispatchStorageAdmin(
        "storageAdmin.createProvider",
        { input: { ...input, secretReference } },
        capability,
      ),
    ).rejects.toMatchObject({ status: 400 });
  }
  expect(capability.createProvider).not.toHaveBeenCalled();
});

it("forwards sudo flags and preserves exact file content for localReadContent and localWriteContent", async () => {
  const capability = service();
  const client = createStorageAdminClient(
    async (method, params) => (await dispatchStorageAdmin(method, params, capability)) as never,
  );

  await client.localEntries({ page: 1, pageSize: 50, path: "/etc", sudo: true });
  expect(capability.localEntries).toHaveBeenCalledWith({
    page: 1,
    pageSize: 50,
    path: "/etc",
    sudo: true,
  });

  await client.localTree("/etc", true, true);
  expect(capability.localTree).toHaveBeenCalledWith("/etc", true, true);

  await client.localProperties("/etc/hosts", true);
  expect(capability.localProperties).toHaveBeenCalledWith("/etc/hosts", true);

  await client.localCalculateSize("/var/log", true);
  expect(capability.localCalculateSize).toHaveBeenCalledWith("/var/log", true);

  await client.localCreateDirectory("/etc", "mistyberry", true);
  expect(capability.localCreateDirectory).toHaveBeenCalledWith("/etc", "mistyberry", true);

  await client.localCopy({
    sourcePaths: ["/tmp/a.conf"],
    destinationDirectory: "/etc/mistyberry",
    conflictPolicy: "overwrite",
    sudo: true,
  });
  expect(capability.localCopy).toHaveBeenCalledWith({
    sourcePaths: ["/tmp/a.conf"],
    destinationDirectory: "/etc/mistyberry",
    conflictPolicy: "overwrite",
    sudo: true,
  });

  await client.localRename("/etc/mistyberry/a.conf", "b.conf", true);
  expect(capability.localRename).toHaveBeenCalledWith("/etc/mistyberry/a.conf", "b.conf", true);

  await client.localStartDelete(["/home/file"], false, false);
  expect(capability.localStartDelete).toHaveBeenCalledWith(["/home/file"], false, false);
  await client.localDeleteStatus("job1");
  expect(capability.localDeleteStatus).toHaveBeenCalledWith("job1");
  await client.localTrashList(1, 50);
  expect(capability.localTrashList).toHaveBeenCalledWith(1, 50);
  await client.localStartPurge({ ids: ["id1", "id2"] });
  expect(capability.localStartPurge).toHaveBeenCalledWith({ ids: ["id1", "id2"] });
  await client.localStartPurge({ snapshot: "snapshot" });
  expect(capability.localStartPurge).toHaveBeenCalledWith({ snapshot: "snapshot" });
  await client.localStartRestore({ ids: ["id1", "id2"] });
  expect(capability.localStartRestore).toHaveBeenCalledWith({ ids: ["id1", "id2"] });
  await client.localStartRestore({ snapshot: "snapshot" });
  expect(capability.localStartRestore).toHaveBeenCalledWith({ snapshot: "snapshot" });

  await client.localSetPermissions({ path: "/etc/mistyberry", unixMode: 0o755, sudo: true });
  expect(capability.localSetPermissions).toHaveBeenCalledWith({
    path: "/etc/mistyberry",
    unixMode: 0o755,
    sudo: true,
  });

  await client.localReadContent("/etc/hosts", true);
  expect(capability.localReadContent).toHaveBeenCalledWith("/etc/hosts", true);

  const rawContent = "127.0.0.1 localhost\n";
  await client.localWriteContent({
    path: "/etc/hosts",
    content: rawContent,
    expectedSha256: "abc123",
    sudo: true,
  });
  expect(capability.localWriteContent).toHaveBeenCalledWith({
    path: "/etc/hosts",
    content: rawContent,
    expectedSha256: "abc123",
    sudo: true,
  });

  await client.localWriteContent({ path: "/tmp/empty.txt", content: "" });
  expect(capability.localWriteContent).toHaveBeenLastCalledWith({
    path: "/tmp/empty.txt",
    content: "",
  });

  await client.localPlaces();
  expect(capability.localPlaces).toHaveBeenCalledWith();
  await client.localPlaces(true);
  expect(capability.localPlaces).toHaveBeenLastCalledWith(true);

  await client.localSearch({ page: 1, pageSize: 20, query: "hosts", rootPath: "/etc", sudo: true });
  expect(capability.localSearch).toHaveBeenCalledWith({
    page: 1,
    pageSize: 20,
    query: "hosts",
    rootPath: "/etc",
    sudo: true,
  });

  await client.localIndexStatus();
  expect(capability.localIndexStatus).toHaveBeenCalledWith();
  await client.localIndexStatus(true);
  expect(capability.localIndexStatus).toHaveBeenLastCalledWith(true);

  await client.localUpdateIndexIgnoreRules({
    ignoreRules: "node_modules/\n*.tmp",
    respectGitignore: true,
    sudo: false,
  });
  expect(capability.localUpdateIndexIgnoreRules).toHaveBeenCalledWith({
    ignoreRules: "node_modules/\n*.tmp",
    respectGitignore: true,
    sudo: false,
  });

  await client.localSearch({
    page: 1,
    pageSize: 20,
    query: "doc",
    sortBy: "size",
    sortOrder: "desc",
  });
  expect(capability.localSearch).toHaveBeenLastCalledWith({
    page: 1,
    pageSize: 20,
    query: "doc",
    sortBy: "size",
    sortOrder: "desc",
  });

  await client.localScanIndex("/etc", false, true);
  expect(capability.localScanIndex).toHaveBeenCalledWith("/etc", false, true);
  await client.localScanIndex("/home/hope");
  expect(capability.localScanIndex).toHaveBeenLastCalledWith("/home/hope");

  await client.localRemoveIndexRoot("/etc", true);
  expect(capability.localRemoveIndexRoot).toHaveBeenCalledWith("/etc", true);
  await client.localRemoveIndexRoot("/home/hope");
  expect(capability.localRemoveIndexRoot).toHaveBeenLastCalledWith("/home/hope");

  await client.localCreateMediaTicket("/home/hope/video.mp4");
  expect(capability.localCreateMediaTicket).toHaveBeenCalledWith("/home/hope/video.mp4");
  await client.localCreateMediaTicket("/opt/media/song.flac", true);
  expect(capability.localCreateMediaTicket).toHaveBeenLastCalledWith("/opt/media/song.flac", true);

  await expect(
    dispatchStorageAdmin(
      "storageAdmin.localCreateMediaTicket",
      { path: "", sudo: true },
      capability,
    ),
  ).rejects.toMatchObject({ status: 400 });
  await expect(
    dispatchStorageAdmin(
      "storageAdmin.localCreateMediaTicket",
      { path: "/tmp/a.mp4", extra: true },
      capability,
    ),
  ).rejects.toMatchObject({ status: 400 });
});

it("forwards local archive, chunked upload session (Uint8Array) and download ticket calls while rejecting path escapes", async () => {
  const capability = service();
  const client = createStorageAdminClient(
    async (method, params) => (await dispatchStorageAdmin(method, params, capability)) as never,
  );

  await client.localArchiveEntries("/home/hope/bundle.tar.gz");
  expect(capability.localArchiveEntries).toHaveBeenCalledWith("/home/hope/bundle.tar.gz");

  await client.localCompress({
    sourcePaths: ["/home/hope/src", "/home/hope/README.md"],
    targetPath: "/home/hope/bundle.tar.gz",
    format: "tar.gz",
    overwrite: true,
  });
  expect(capability.localCompress).toHaveBeenCalledWith({
    sourcePaths: ["/home/hope/src", "/home/hope/README.md"],
    targetPath: "/home/hope/bundle.tar.gz",
    format: "tar.gz",
    overwrite: true,
  });

  await client.localExtract({
    archivePath: "/home/hope/bundle.tar.gz",
    targetDirectory: "/home/hope/out",
    conflictPolicy: "rename",
  });
  expect(capability.localExtract).toHaveBeenCalledOnce();

  await client.localArchiveJob("a1b2c3d4e5f60718293a4b5c6d7e8f90");
  await client.localCancelArchiveJob("a1b2c3d4e5f60718293a4b5c6d7e8f90");

  await client.localCreateUploadSession({
    directoryPath: "/home/hope/uploads",
    relativePath: "nested/folder/data.bin",
    totalBytes: 8388608,
    chunkSizeBytes: 4194304,
    overwrite: true,
  });
  expect(capability.localCreateUploadSession).toHaveBeenCalledWith({
    directoryPath: "/home/hope/uploads",
    relativePath: "nested/folder/data.bin",
    totalBytes: 8388608,
    chunkSizeBytes: 4194304,
    overwrite: true,
  });

  await client.localGetUploadSession("f0e1d2c3b4a5968778695a4b3c2d1e0f");
  const chunk = new Uint8Array([1, 2, 3, 4]);
  await client.localUploadPart("f0e1d2c3b4a5968778695a4b3c2d1e0f", 1, chunk);
  expect(capability.localUploadPart).toHaveBeenCalledWith(
    "f0e1d2c3b4a5968778695a4b3c2d1e0f",
    1,
    chunk,
  );
  await client.localCompleteUploadSession("f0e1d2c3b4a5968778695a4b3c2d1e0f");
  await client.localAbortUploadSession("f0e1d2c3b4a5968778695a4b3c2d1e0f");
  await client.localDownload(["/home/hope/uploads/nested"]);
  expect(capability.localDownload).toHaveBeenCalledWith(["/home/hope/uploads/nested"]);
  await client.localCreateDownloadTicket(["/home/hope/uploads/nested"]);
  expect(capability.localCreateDownloadTicket).toHaveBeenCalledWith(["/home/hope/uploads/nested"]);

  for (const [method, params] of [
    [
      "storageAdmin.localCompress",
      { input: { sourcePaths: ["/tmp/a"], targetPath: "/tmp/a.7z", format: "7z" } },
    ],
    [
      "storageAdmin.localCreateUploadSession",
      {
        input: {
          directoryPath: "/home/hope",
          relativePath: "../escape.bin",
          totalBytes: 10,
        },
      },
    ],
    [
      "storageAdmin.localUploadPart",
      {
        sessionId: "f0e1d2c3b4a5968778695a4b3c2d1e0f",
        partNumber: 1,
        chunk: new Uint8Array(0),
      },
    ],
  ] as const) {
    await expect(dispatchStorageAdmin(method as never, params, capability)).rejects.toMatchObject({
      status: 400,
    });
  }
});
