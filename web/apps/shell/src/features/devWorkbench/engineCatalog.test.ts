import { describe, expect, it } from "vitest";
import { parseAiJson } from "../aiAdmin/json";
import { parseDevEngineCatalog } from "./json";

const model = {
  id: "example",
  name: "Example",
  isDefault: true,
  efforts: ["medium", "ultra"],
  defaultEffort: "medium",
  inputs: ["text", "image"],
  serviceTiers: ["priority"],
};
const snapshot = {
  engine: "codex",
  protocol: "app-server",
  accountType: "chatgpt",
  models: [model],
  modes: ["plan", "accept-edits"],
  commands: [{ name: "review", description: "", scope: "repo" }],
  quotas: [{ name: "daily", remainingPercent: 67.25, resetsAt: null }],
  warnings: [],
  capturedAt: "2026-12-20T10:00:00Z",
};

describe("研发引擎目录解析", () => {
  it("保留当前协议实际提供的模型参数和小数额度", () => {
    expect(parseDevEngineCatalog(snapshot)).toEqual(snapshot);
  });
  it("区分需要认证与模型清单为空", () => {
    const cursor = {
      ...snapshot,
      engine: "cursor",
      protocol: "acp",
      models: [],
      loginRequired: true,
    };
    expect(parseDevEngineCatalog(cursor)).toEqual(cursor);
    expect(() => parseDevEngineCatalog({ ...cursor, loginRequired: false })).toThrow();
  });
  it.each(["opencode", "deepseek-harness", "cursor"])("保留 %s 的 ACP 参数", (engine) => {
    const acp = {
      ...snapshot,
      engine,
      protocol: "acp",
      modes: ["default"],
      models: [{ ...model, efforts: ["off", "high"], defaultEffort: "off" }],
    };
    expect(parseDevEngineCatalog(acp)).toEqual(acp);
    expect(() => parseDevEngineCatalog({ ...acp, protocol: "app-server" })).toThrow();
  });
  it("通过 Shell 的无损 JSON 解析读取 ACP 的长小数额度", () => {
    const raw = JSON.stringify({ ...snapshot, engine: "agy", protocol: "acp" }).replace(
      "67.25",
      "67.123456789123456789",
    );
    const result = parseDevEngineCatalog(parseAiJson(raw));
    expect(result.quotas[0]?.remainingPercent).toBeCloseTo(67.123456789);
  });
  it.each([
    { quotas: [{ name: "day", remainingPercent: "67.25%" }] },
    { quotas: [{ name: "day", remainingPercent: "100.1" }] },
    { protocol: "acp" },
    { modes: ["unrecognized"] },
    { models: [{ ...model, efforts: ["unsupported"] }] },
    { models: [] },
    { quotas: [{ name: "day", remainingPercent: 101 }] },
  ])("拒绝无效的协议快照 %o", (override) => {
    expect(() => parseDevEngineCatalog({ ...snapshot, ...override })).toThrow();
  });
});
