import { describe, expect, it } from "vitest";
import { summarizeStorage } from "./host-docker/overview";

describe("总览存储占用", () => {
  const empty = {
    imagesSizeBytes: 0,
    volumesSizeBytes: 0,
    containersSizeBytes: 0,
    buildCacheSizeBytes: 0,
  };
  it("按图例顺序列出四类用量，合计使用原始字节数", () => {
    const result = summarizeStorage({
      imagesSizeBytes: 42,
      volumesSizeBytes: 31,
      containersSizeBytes: 8,
      buildCacheSizeBytes: 4,
    });
    expect(result.items.map((item) => [item.label, item.value])).toEqual([
      ["映像", 42],
      ["数据卷", 31],
      ["容器", 8],
      ["构建缓存", 4],
    ]);
    expect(result.bytes).toBe(85);
    expect(result.partial).toBe(false);
  });
  it("区分未提供、部分提供和确实为零的统计", () => {
    expect(summarizeStorage(undefined)).toMatchObject({ bytes: null, partial: false });
    expect(summarizeStorage(empty)).toMatchObject({ bytes: 0, partial: false });
    expect(
      summarizeStorage({
        ...empty,
        imagesSizeBytes: 83,
        volumesSizeBytes: null,
        containersSizeBytes: -1,
      }),
    ).toMatchObject({ bytes: 83, partial: true });
  });
});
