import type { DesktopHostDockerStackSummary } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { createHostDockerModuleApi, type DesktopClientInstance } from "./api";
import { previewCompose, readComposeFile } from "./composeImport";
import { matchesStack } from "./stackProjects";

const target: DesktopHostDockerStackSummary = {
  name: "app",
  managed: false,
  directory: "/opt/stacks/app",
  composeFile: "compose.yaml",
  updatedAt: null,
  status: "stopped",
  runningServices: 0,
  totalServices: 1,
};
const yaml = "name: app\nservices:\n  web:\n    image: nginx\n";
const input = { content: yaml };

function setup(stacks: DesktopHostDockerStackSummary[]) {
  const saveStack = vi.fn().mockResolvedValue({ name: "app", managed: true });
  const startStackJob = vi.fn();
  const list = vi.fn().mockResolvedValue(stacks);
  const elevation = vi.fn().mockResolvedValue({ elevated: true });
  const client = {
    appBackend: {
      async request({ path, method, body }: { path: string; method?: string; body?: unknown }) {
        const data =
          path === "/stacks"
            ? await list()
            : method === "PUT"
              ? await saveStack(path.split("/").pop(), body)
              : await startStackJob();
        return { status: 200, json: () => data };
      },
    },
    sudo: { requestElevation: elevation },
  } as unknown as DesktopClientInstance;
  const api = createHostDockerModuleApi({
    client,
    isCurrentlyElevated: () => false,
    onSudoStatus: vi.fn(),
  });
  return { api, saveStack, startStackJob, elevation, list };
}

describe("外部 Compose 项目", () => {
  it("只按真实的项目名搜索外部项目，不匹配推算路径", () => {
    expect(matchesStack(target, "app")).toBe(true);
    expect(matchesStack(target, "opt")).toBe(false);
    expect(matchesStack(target, "compose.yaml")).toBe(false);
    expect(matchesStack({ ...target, managed: true }, "compose.yaml")).toBe(true);
  });
  it("保留原文、别名和未展开的变量，单独处理可选环境文件", () => {
    const content =
      "name: app\nx-base: &base\n  image: app:${TAG}\nservices:\n  a: *base\n  b: *base\n";
    expect(previewCompose(content, "")).toEqual({ input: { content }, count: 2, declared: "app" });
    expect(previewCompose(yaml, "TAG=1\n").input.envContent).toBe("TAG=1\n");
  });
  it.each([
    "",
    "bad: [",
    "services: []",
    "services: {}",
    "services: {a: {}, a: {}}",
    "services: {app: {}}\0",
  ])("拒绝无效编排 %s", (content) => expect(() => previewCompose(content, "")).toThrow());
  it("拒绝超过 SDK 限制的内容、二进制和无效编码", async () => {
    expect(() => previewCompose(yaml, "x".repeat(131073))).toThrow();
    expect(() => previewCompose(yaml + "x".repeat(524288), "")).toThrow();
    await expect(
      readComposeFile(new File([new Uint8Array([255])], "compose.yaml"), "compose"),
    ).rejects.toThrow("UTF-8");
    await expect(readComposeFile(new File([yaml], "stack.yml"), "compose")).resolves.toBe(yaml);
  });
  it("提权后再次确认项目归属，只保存指定项目，不启动部署", async () => {
    const { api, saveStack, startStackJob, elevation, list } = setup([target]);
    await api.importStack(target, input);
    expect(elevation).toHaveBeenCalledBefore(list);
    expect(list).toHaveBeenCalledBefore(saveStack);
    expect(saveStack).toHaveBeenCalledExactlyOnceWith("app", input);
    expect(startStackJob).not.toHaveBeenCalled();
  });
  it("已纳管、项目消失或目录变更均不能覆盖", async () => {
    for (const stacks of [
      [],
      [{ ...target, managed: true }],
      [{ ...target, directory: "/other/app" }],
    ]) {
      const { api, saveStack } = setup(stacks);
      await expect(api.importStack(target, input)).rejects.toThrow("请刷新");
      expect(saveStack).not.toHaveBeenCalled();
    }
  });
  it("用户取消提权时不保存文件", async () => {
    const { api, saveStack, elevation } = setup([target]);
    elevation.mockRejectedValueOnce(new Error("cancelled"));
    await expect(api.importStack(target, input)).rejects.toThrow("cancelled");
    expect(saveStack).not.toHaveBeenCalled();
  });
});
