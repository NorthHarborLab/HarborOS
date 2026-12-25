import type { DesktopBuckets } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchBuckets } from "./buckets";
import { createBucketsClient } from "./bucketsClient";

const id = "257324193587204101";

function service(): DesktopBuckets {
  const method = () => vi.fn();
  return {
    list: method(),
    listEntries: method(),
    tree: method(),
    stat: method(),
    createFolder: method(),
    upload: method(),
    readText: method(),
    writeText: method(),
    readBlob: method(),
    createMediaTicket: method(),
    createDownloadTicket: method(),
    download: method(),
    rename: method(),
    move: method(),
    copy: method(),
    remove: method(),
    createShareLink: method(),
  };
}

it("forwards typed bucket operations and rejects malformed keys or ids", async () => {
  const capability = service();
  const client = createBucketsClient(
    async (method, params) => (await dispatchBuckets(method, params, capability)) as never,
  );

  await client.list();
  expect(capability.list).toHaveBeenCalledOnce();

  await client.listEntries({ bucketKey: "user-backups", page: 1, pageSize: 50 });
  expect(capability.listEntries).toHaveBeenCalledWith({
    bucketKey: "user-backups",
    page: 1,
    pageSize: 50,
  });

  await client.createFolder("user-backups", null, "docs");
  expect(capability.createFolder).toHaveBeenCalledWith("user-backups", null, "docs");

  await client.writeText("user-backups", id, "hello", "1");
  expect(capability.writeText).toHaveBeenCalledWith("user-backups", id, "hello", "1");

  await client.createShareLink("user-backups", id, 600);
  expect(capability.createShareLink).toHaveBeenCalledWith("user-backups", id, 600);

  for (const [method, params] of [
    ["buckets.listEntries", { query: { bucketKey: "../bad" } }],
    ["buckets.stat", { bucketKey: "user-backups", entryId: "not-an-id" }],
    ["buckets.remove", { bucketKey: "user-backups", entryIds: [] }],
    ["buckets.createShareLink", { bucketKey: "user-backups", entryId: id, expiresInSeconds: 0 }],
  ] as const) {
    await expect(dispatchBuckets(method as never, params, capability)).rejects.toMatchObject({
      status: 400,
    });
  }
});

it("fails closed when bucket storage was not bound", async () => {
  await expect(dispatchBuckets("buckets.list", {}, undefined)).rejects.toMatchObject({
    status: 403,
  });
});
