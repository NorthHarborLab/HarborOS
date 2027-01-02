import type { DesktopAiProvider } from "@mistyberry/desktop-sdk";
import { reactive } from "vue";
import { expect, it } from "vitest";
import {
  cliEnginesUpdatePayload,
  normalizeCliEngineSettings,
  settingsAtomicUpdatePayload,
  settingsUpdatePayload,
  validateCliEngineSetting,
} from "./settingsPayload";

const provider = (code: string) =>
  reactive<DesktopAiProvider>({
    allowInsecureHttp: false,
    baseUrl: `https://${code}.example`,
    capabilities: "text",
    code,
    enabled: true,
    maxDataImageBytes: 1_500_000,
    protocol: "openai-compatible",
    timeoutSeconds: 90,
  });

it("plainifies every settings row after multi-row edit and deletion", () => {
  const first = provider("first");
  const second = provider("second");
  second.displayName = "已编辑";

  const edited = settingsUpdatePayload("9007199254740993", "providers", [first, second]);
  const deleted = settingsUpdatePayload("9007199254740993", "providers", [second]);

  expect(() => structuredClone(edited)).not.toThrow();
  expect(() => structuredClone(deleted)).not.toThrow();
  expect(edited.providers?.map((item) => item.code)).toEqual(["first", "second"]);
  expect(deleted.providers).toEqual([
    expect.objectContaining({ code: "second", displayName: "已编辑" }),
  ]);
  expect(deleted.version).toBe("9007199254740993");
});

it("accepts the legitimate initial version zero", () => {
  expect(settingsUpdatePayload("0", "providers", []).version).toBe("0");
});

it("submits only the managed reference and never a plaintext provider API key", () => {
  const value = provider("managed");
  Object.assign(value, { apiKey: "must-not-leave-the-browser" });
  value.secretReference = "secrets/ai/provider-main";

  const payload = settingsUpdatePayload("1", "providers", [value]);

  expect(payload.providers?.[0]?.secretReference).toBe("secrets/ai/provider-main");
  expect(payload.providers?.[0]).not.toHaveProperty("apiKey");
});

it("builds atomic provider and model cascade payloads without route fields", () => {
  const remaining = provider("remaining");
  const payload = settingsAtomicUpdatePayload("5", {
    providers: [remaining],
    models: [],
  });

  expect(payload).toEqual({
    version: "5",
    providers: [expect.objectContaining({ code: "remaining" })],
    models: [],
  });
  expect(payload).not.toHaveProperty("routes");
});

it("normalizes and validates CLI engine settings payloads", () => {
  const normalized = normalizeCliEngineSettings([
    {
      code: "codex",
      displayName: " Codex 企业版 ",
      enabled: false,
      executablePath: " /opt/bin/codex ",
    },
  ]);
  expect(normalized).toEqual([
    { code: "agy", displayName: "Antigravity CLI", enabled: true, executablePath: null },
    {
      code: "codex",
      displayName: "Codex 企业版",
      enabled: false,
      executablePath: "/opt/bin/codex",
    },
    { code: "opencode", displayName: "OpenCode", enabled: true, executablePath: null },
    {
      code: "deepseek-harness",
      displayName: "DeepSeek Harness",
      enabled: true,
      executablePath: null,
    },
    { code: "cursor", displayName: "Cursor", enabled: true, executablePath: null },
  ]);
  expect(
    validateCliEngineSetting({
      code: "agy",
      displayName: "Antigravity",
      enabled: true,
      executablePath: "usr/bin/agy",
    }),
  ).toContain("可执行文件路径覆盖值必须是以 / 开头的绝对路径");

  const payload = cliEnginesUpdatePayload("9", normalized);
  expect(payload).toEqual({
    version: "9",
    cliEngines: normalized,
  });
});
