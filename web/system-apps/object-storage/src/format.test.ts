import { describe, expect, it } from "vitest";
import {
  accessLevelLabel,
  bytesToMiB,
  defaultAccessLabel,
  mibToByteString,
  providerLocationSummary,
} from "./format";

describe("object-storage formatting helpers", () => {
  it("converts MiB and byte strings safely within bucket bounds", () => {
    expect(bytesToMiB("268435456")).toBe(256);
    expect(mibToByteString(512)).toBe(String(512 * 1024 * 1024));
    expect(mibToByteString(99999)).toBe(String(5120 * 1024 * 1024));
  });

  it("formats ACL labels and provider location summaries", () => {
    expect(defaultAccessLabel("private")).toBe("仅授权用户");
    expect(defaultAccessLabel("all-users-read")).toBe("全员只读");
    expect(accessLevelLabel("write")).toBe("仅上传（投递箱）");
    expect(
      providerLocationSummary({
        id: "1",
        key: "local",
        name: "本地",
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
      }),
    ).toBe("/data/storage");
  });
});
