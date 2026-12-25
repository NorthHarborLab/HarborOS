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
