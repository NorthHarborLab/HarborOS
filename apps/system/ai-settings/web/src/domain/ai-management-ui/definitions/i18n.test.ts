import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, expect, it } from "vitest";
import { t } from "../i18n";
import { buildModelColumns } from "./columns";
import { validateCliEngineSetting } from "./settingsPayload";
import { capabilityLabel, protocolLabel, validateProvider } from "./settingsRules";
import { executionStatus } from "./status";

afterEach(() => {
  setDesktopLocale("zh-CN");
});

it("switches UI labels, table columns, statuses and validation errors between zh-CN and en-US", () => {
  setDesktopLocale("zh-CN");
  expect(t("navProviders")).toBe("AI 供应商与模型");
  expect(t("navCli")).toBe("本机 CLI 引擎");
  expect(capabilityLabel("Thinking")).toBe("思考推理");
  expect(protocolLabel("ark")).toBe("火山方舟");
  expect(executionStatus("pending")).toBe("排队中");
  expect(buildModelColumns()[0]?.title).toBe("模型");

  setDesktopLocale("en-US");
  expect(t("navProviders")).toBe("AI Providers & Models");
  expect(t("navCli")).toBe("Local CLI Engines");
  expect(capabilityLabel("Thinking")).toBe("Reasoning");
  expect(protocolLabel("ark")).toBe("Volcengine Ark");
  expect(executionStatus("pending")).toBe("Pending");
  expect(buildModelColumns()[0]?.title).toBe("Model");

  const providerErrors = validateProvider(
    {
      allowInsecureHttp: false,
      baseUrl: "invalid",
      capabilities: "Text",
      code: "BAD",
      enabled: true,
      maxDataImageBytes: 1_500_000,
      protocol: "openai-compatible",
      secretReference: null,
      timeoutSeconds: 90,
    },
    true,
  );
  expect(providerErrors).toContain("Invalid provider code format");
  expect(providerErrors).toContain("Enter a complete HTTP or HTTPS URL");

  const cliErrors = validateCliEngineSetting({
    code: "agy",
    displayName: "Antigravity CLI",
    enabled: true,
    executablePath: "relative/agy",
  });
  expect(cliErrors).toContain("Executable path override must be an absolute path starting with /");
});
