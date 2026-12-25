import { describe, expect, it, vi } from "vitest";
import {
  parseDeveloperCommand,
  groupedCommands,
  createCommandRegistry,
  searchCommands,
} from "./commandRegistry";

describe("command registry", () => {
  it("replaces per-instance commands and disposes only their owner", () => {
    const registry = createCommandRegistry();
    const execute = vi.fn();
    registry.register("one", "app", [{ id: "new", title: "新建" }], execute);
    registry.register("two", "app2", [{ id: "new", title: "另一条" }], () => {});
    registry.commands.value[0]!.execute();
    expect(execute).toHaveBeenCalledWith("new");
    registry.register("one", "app", [{ id: "edit", title: "编辑" }], execute);
    expect(registry.commands.value.map((item) => item.id)).toEqual(["new", "edit"]);
    registry.remove("one", ["new"]);
    expect(registry.commands.value).toHaveLength(2);
    registry.remove("one");
    expect(registry.commands.value[0]?.appId).toBe("app2");
    registry.clear();
    expect(registry.commands.value).toEqual([]);
  });
  it("matches multiple terms and aliases with exact title first", () => {
    const run = () => {};
    const entries = [
      { id: "1", title: "参数", detail: "配置管理", keywords: ["settings"], run },
      { id: "2", title: "配置", detail: "应用", run },
    ];
    expect(searchCommands(entries, "配置").map((entry) => entry.id)).toEqual(["2", "1"]);
    expect(searchCommands(entries, "settings 配置").map((entry) => entry.id)).toEqual(["1"]);
    expect(searchCommands(entries, "missing")).toEqual([]);
  });
});

describe("Spotlight commands", () => {
  it.each([
    [">port 3000", "host-ports", { intent: "preview-port", port: 3000 }],
    [" >edit /src/my repo ", "code-studio", { intent: "open-workspace", rootPath: "/src/my repo" }],
    [">term /srv", "host-terminal", { intent: "open-local-cwd", cwd: "/srv" }],
    [">db /src/a.db", "db-studio", { intent: "open-sqlite-file", filePath: "/src/a.db" }],
    [
      ">http http://localhost:5000/api",
      "api-client",
      { intent: "debug-http-endpoint", baseUrl: "http://localhost:5000/api" },
    ],
    [">logs nginx", "host-logs", { intent: "open-service-logs", unitName: "nginx" }],
  ] as const)("encodes %s", (query, appId, params) => {
    expect(parseDeveloperCommand(query)).toEqual({ appId, params });
  });
  it.each([
    ">port 0",
    ">port 65536",
    ">port 1e3",
    ">port 1.5",
    ">edit ",
    ">edit /a\nb",
    ">http file:///a",
    ">other foo",
  ])("rejects %s", (query) => expect(parseDeveloperCommand(query)).toBeUndefined());
  it("keeps ranked matches grouped without truncating authorized apps", () => {
    const items = Array.from({ length: 80 }, (_, i) => ({
      id: String(i),
      group: i % 2 ? "应用" : "窗口",
      title: "测试",
      detail: "",
      run: vi.fn(),
    }));
    const entries = groupedCommands(items, "测试");
    expect(entries).toHaveLength(80);
    expect(entries[39]?.group).toBe("窗口");
    expect(entries[40]?.group).toBe("应用");
  });
});
