import { describe, expect, it } from "vitest";
import {
  bucketAccessBadge,
  bucketEntryToLocalRow,
  detectBucketMediaKind,
  formatBucketPath,
  isBucketPath,
  normalizeMountedBucketKeys,
  parseBucketPath,
} from "./bucketSource";

describe("bucketSource helpers", () => {
  it("parses and formats bucket virtual paths", () => {
    expect(isBucketPath("bucket://team-docs")).toBe(true);
    expect(isBucketPath("/home/hope")).toBe(false);
    expect(parseBucketPath("bucket://team-docs")).toEqual({
      bucketKey: "team-docs",
      entryId: null,
    });
    expect(parseBucketPath("bucket://team-docs/257324193587204101")).toEqual({
      bucketKey: "team-docs",
      entryId: "257324193587204101",
    });
    expect(formatBucketPath("team-docs")).toBe("bucket://team-docs");
    expect(formatBucketPath("team-docs", "123")).toBe("bucket://team-docs/123");
  });

  it("maps bucket entries into local-file table rows", () => {
    const row = bucketEntryToLocalRow(
      "backups",
      {
        id: "1001",
        bucketId: "2001",
        bucketKey: "backups",
        parentId: null,
        name: "notes.md",
        kind: "file",
        contentType: "text/markdown",
        size: "512",
        sha256: null,
        managedSource: null,
        createdByAccountId: "3001",
        status: "ready",
        createdAt: "2026-12-25T00:00:00Z",
        updatedAt: "2026-12-25T00:00:00Z",
        version: "1",
      },
      true,
    );
    expect(row.path).toBe("bucket://backups/1001");
    expect(row.parentPath).toBe("bucket://backups");
    expect(row.extension).toBe(".md");
    expect(row.sizeBytes).toBe(512);
    expect(row.writable).toBe(true);
  });

  it("renders access badges, detects media kinds, and normalizes mounted bucket keys", () => {
    expect(
      bucketAccessBadge({
        accessLevel: "write",
        canRead: false,
        canWrite: true,
        canDelete: false,
        writeOnlyDropBox: true,
      }),
    ).toBe("仅上传");
    expect(
      bucketAccessBadge({
        accessLevel: "read-write",
        canRead: true,
        canWrite: true,
        canDelete: true,
        writeOnlyDropBox: false,
      }),
    ).toBe("完全控制");
    expect(detectBucketMediaKind("video/mp4", "demo.mp4")).toBe("video");
    expect(detectBucketMediaKind(null, "track.flac")).toBe("audio");

    const available = [{ key: "a" }, { key: "b" }] as never;
    expect(normalizeMountedBucketKeys(undefined, available)).toEqual(["a", "b"]);
    expect(normalizeMountedBucketKeys(["b", "removed", "b"], available)).toEqual(["b"]);
  });
});
