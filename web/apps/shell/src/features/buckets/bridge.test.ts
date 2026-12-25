import { reply } from "../hostServices/nativeTest";
import type { AppManifest } from "@desktop/core";
import type { DesktopTasks } from "@desktop/contracts";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import type * as AuthApi from "../auth/api";
import { canUseBuckets, createBucketsBridge } from "./bridge";

vi.mock("../auth/api", async (importOriginal) => ({
  ...(await importOriginal<typeof AuthApi>()),
  request: vi.fn(),
}));

const id = "257324193587204101";

const app: AppManifest = {
  id: "demo-notes",
  name: "笔记",
  description: "",
  icon: "FileText",
  version: "1.0.0",
  entryUrl: "https://notes.example/",
  protocolVersion: 1,
  bucketStorage: "app-dir",
  permissions: ["storage.file/read"],
  defaultSize: { width: 1000, height: 700 },
  minSize: { width: 700, height: 480 },
};

beforeEach(() => vi.resetAllMocks());
afterEach(() => vi.unstubAllGlobals());

it("enforces matching bucketStorage mode and storage.file/read permission", () => {
  expect(canUseBuckets(app, app, ["storage.file/read"])).toBe(true);
  expect(canUseBuckets(app, app, [])).toBe(false);
  expect(canUseBuckets(app, { ...app, bucketStorage: "full" }, ["storage.file/read"])).toBe(false);
});

const options = {
  appId: "notes",
  mode: "app-dir" as const,
  signal: new AbortController().signal,
  active: () => true,
  can: () => true,
};
const bucket = { id, bucketName: "docs", name: "Documents", provider: "minio", enabled: true };
const root = "buckets/" + id + "/apps/notes";
const file = {
  name: "a",
  relativePath: root + "/a",
  sizeBytes: 2,
  modifiedAtMs: 1000,
  isDirectory: false,
};
it("projects enabled buckets and confines file operations to the app directory", async () => {
  const bridge = createBucketsBridge(options);
  reply("files/buckets", { items: [bucket, { ...bucket, enabled: false }] });
  expect(await bridge.list()).toMatchObject([{ key: "docs", providerKind: "minio" }]);
  reply("files/list?path=" + encodeURIComponent(root), { items: [file] });
  const result = await bridge.listEntries({ bucketKey: "docs" });
  const item = result.items[0]!;
  expect(item.id).toMatch(/^\d+$/);
  reply("files/text?path=" + encodeURIComponent(file.relativePath), { ...file, content: "hi" });
  expect((await bridge.readText("docs", item.id)).content).toBe("hi");
  await expect(bridge.readText("docs", "../x")).rejects.toThrow();
  await expect(bridge.createFolder("docs", null, "../x")).rejects.toThrow();
});
it("uses a separate bucket root for full access", async () => {
  const bridge = createBucketsBridge({ ...options, mode: "full" });
  reply("files/buckets", { items: [bucket] });
  reply(
    "files/mkdir",
    { ...file, relativePath: "buckets/" + id + "/a", isDirectory: true },
    "POST",
    { relativePath: "buckets/" + id + "/a" },
  );
  expect((await bridge.createFolder("docs", null, "a")).kind).toBe("folder");
});
it("uploads binary data and completes the desktop task", async () => {
  const tasks = {
    create: vi.fn(async () => ({ id: "1" })),
    update: vi.fn(async () => undefined),
    complete: vi.fn(async () => undefined),
    fail: vi.fn(),
  } as unknown as DesktopTasks;
  const bridge = createBucketsBridge({ ...options, tasks });
  reply("files/buckets", { items: [bucket] });
  reply("files/list?path=" + encodeURIComponent(root), { items: [] });
  reply("files/upload", file, "POST", {
    directoryPath: root,
    fileName: "a",
    contentBase64: "aGk=",
  });
  expect((await bridge.upload({ bucketKey: "docs", name: "a", file: new Blob(["hi"]) })).size).toBe(
    "2",
  );
  expect(tasks.complete).toHaveBeenCalledWith("1");
});
