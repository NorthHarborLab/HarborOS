import { expect, it } from "vitest";
import {
  parseStorageBucket,
  parseStorageBucketPermissions,
  parseStorageCacheStatus,
  parseStorageProvider,
  parseStorageProviderTest,
  parseStorageTransferJob,
} from "./json";

const id = "257324193587204101";
const timestamp = "2026-10-15T00:00:00+08:00";

it("parses logical bucket metadata with default access, backup flag, and permission count", () => {
  const result = parseStorageBucket({
    id,
    key: "team-archive",
    name: "团队归档",
    description: "日常文档与热备份",
    profileName: "r2-main",
    provider: "S3",
    maxFileBytes: "268435456",
    defaultGrantSeconds: 300,
    maximumGrantSeconds: 3600,
    defaultAccess: "all-users-read",
    allowBackupTarget: true,
    permissionCount: 3,
    enabled: true,
    createdAt: timestamp,
    updatedAt: timestamp,
    version: "2",
  });

  expect(result.key).toBe("team-archive");
  expect(result.defaultAccess).toBe("all-users-read");
  expect(result.allowBackupTarget).toBe(true);
  expect(result.permissionCount).toBe(3);
});

it("parses bucket per-user ACL configuration", () => {
  const result = parseStorageBucketPermissions({
    bucketId: id,
    bucketKey: "team-archive",
    bucketName: "团队归档",
    defaultAccess: "private",
    version: "3",
    rules: [
      {
        accountId: id,
        username: "alice",
        displayName: "Alice",
        accessLevel: "read-write",
        allowDelete: true,
        updatedAt: timestamp,
      },
    ],
  });

  expect(result.rules[0]?.accessLevel).toBe("read-write");
  expect(result.rules[0]?.allowDelete).toBe(true);
});

it("parses provider metadata without exposing encrypted credentials", () => {
  const result = parseStorageProvider({
    id,
    key: "cosPrivateExample",
    name: "腾讯云 COS 私有桶",
    kind: "tencent-cos",
    endpoint: "https://cos.ap-beijing.myqcloud.com",
    region: "ap-beijing",
    bucket: "example-private-1250000000",
    rootPath: null,
    forcePathStyle: false,
    accessMode: "private",
    secretReference: "storage/cos-main",
    credentialsConfigured: true,
    enabled: true,
    createdAt: timestamp,
    updatedAt: timestamp,
    version: "1",
  });

  expect(result.name).toBe("腾讯云 COS 私有桶");
  expect(result.credentialsConfigured).toBe(true);
  expect(result.secretReference).toBe("storage/cos-main");
});

it("parses provider connection test, cache status, and cross-volume transfer jobs", () => {
  expect(
    parseStorageProviderTest({
      succeeded: true,
      testedAt: timestamp,
    }),
  ).toEqual({ succeeded: true, testedAt: timestamp });

  const cache = parseStorageCacheStatus({
    enabled: true,
    blobCount: 12,
    blobBytes: "4096",
    maxTotalBytes: "2147483648",
    maxSingleFileBytes: "67108864",
    hitCount: 5,
    missCount: 2,
  });
  expect(cache.blobCount).toBe(12);

  const job = parseStorageTransferJob({
    jobId: "job-1",
    direction: "local-to-bucket",
    bucketKey: "team-archive",
    status: "running",
    totalFiles: 3,
    completedFiles: 1,
    totalBytes: 1024,
    transferredBytes: 256,
    currentItem: "report.pdf",
    errorMessage: null,
    createdAtUtc: timestamp,
    completedAtUtc: null,
  });
  expect(job.status).toBe("running");
});
