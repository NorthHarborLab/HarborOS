import { describe, expect, it, vi } from "vitest";
import { dispatchCommands, parseCommands } from "./commands";

describe("desktop command boundary", () => {
  it("rejects spoofed app ownership and duplicate or oversized commands", () => {
    expect(() => parseCommands([{ id: "new", title: "新建", appId: "another-app" }])).toThrow();
    expect(() =>
      parseCommands([
        { id: "new", title: "新建" },
        { id: "new", title: "重复" },
      ]),
    ).toThrow();
    expect(() => parseCommands([{ id: "new", title: "x".repeat(101) }])).toThrow();
    expect(() =>
      parseCommands(Array.from({ length: 51 }, (_, id) => ({ id: String(id), title: "命令" }))),
    ).toThrow();
  });
  it("only dispatches validated definitions to the owning host", async () => {
    const api = {
      register: vi.fn(async () => {}),
      unregister: vi.fn(async () => {}),
      open: vi.fn(async () => {}),
    };
    await dispatchCommands(
      "commands.register",
      { commands: [{ id: "create", title: " 新建 ", keywords: ["new"] }] },
      api,
    );
    expect(api.register).toHaveBeenCalledWith([{ id: "create", title: "新建", keywords: ["new"] }]);
    expect(() => dispatchCommands("commands.open", { query: "", appId: "other" }, api)).toThrow();
    expect(() => dispatchCommands("commands.unregister", { ids: [12] }, api)).toThrow();
    await dispatchCommands("commands.open", { query: "备忘录" }, api);
    expect(api.open).toHaveBeenCalledWith("备忘录");
  });
});
