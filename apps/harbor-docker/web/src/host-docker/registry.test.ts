import type { DesktopHostDockerImageItem } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import { localImage, registryReferences } from "./registry";

const image: DesktopHostDockerImageItem = {
  id: "sha256:abc",
  shortId: "abc",
  repoTags: [],
  repoDigests: [],
  sizeBytes: 12,
  createdAt: "2026-12-22T08:00:00Z",
  containersCount: 0,
  dangling: false,
};

describe("镜像仓库来源", () => {
  it.each([
    ["nginx:alpine", "docker.io", "nginx", "alpine"],
    ["team/api:v1", "docker.io", "team/api", "v1"],
    ["localhost/team/api:v2", "localhost", "team/api", "v2"],
    ["registry.lan:5000/team/api:v3", "registry.lan:5000", "team/api", "v3"],
    ["registry.lan:5000/api", "registry.lan:5000", "api", "latest"],
  ])("保留拉取引用并分离地址与版本 %s", (reference, registry, repository, version) => {
    expect(registryReferences([{ ...image, repoTags: [reference] }])).toEqual([
      { reference, registry, repository, version, sizeBytes: 12 },
    ]);
  });

  it("保留仅有摘要的仓库并忽略同一仓库的重复摘要与空标签", () => {
    const digest = "ghcr.io/org/api@sha256:1234";
    const entries = registryReferences([
      {
        ...image,
        repoTags: ["<none>:<none>", "team/api:v1", "team/api:v1"],
        repoDigests: ["team/api@sha256:5678", digest],
      },
      { ...image, dangling: true, repoTags: ["<none>:<none>"], repoDigests: ["<none>@<none>"] },
    ]);
    expect(entries.map((item) => item.reference)).toEqual(["team/api:v1", digest]);
    expect(entries[1]).toMatchObject({
      registry: "ghcr.io",
      repository: "org/api",
      version: "sha256:1234",
    });
  });
});

it("搜索命中其他标签时按命中的完整地址拉取，悬空映像不构造拉取地址", () => {
  const reference = "registry.local:5000/org/api:v2";
  expect(localImage({ ...image, repoTags: ["api:latest", reference] }, "v2")).toMatchObject({
    name: "registry.local:5000/org/api",
    tag: "v2",
    reference,
  });
  expect(localImage({ ...image, repoDigests: ["app@sha256:abc"] })).toMatchObject({
    name: "app",
    tag: "sha256:abc",
  });
  expect(localImage({ ...image, repoTags: ["<none>:<none>"] }).reference).toBeUndefined();
});
