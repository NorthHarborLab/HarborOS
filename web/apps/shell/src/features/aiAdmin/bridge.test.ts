import { expect, it } from "vitest";
import type { DesktopAiAdminKind, DesktopAiRequest } from "@desktop/contracts";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseAiManagement, createAiManagementBridge } from "./bridge";
const root = "/api/system/ai";
const providerInput = {
  name: "Test",
  protocol: "mock",
  baseUrl: "mock://test",
  secretKeyRef: null,
  enabled: true,
};
const provider = { ...providerInput, id: "9007199254740993", updatedAtMs: 7 };
const modelInput = {
  providerId: provider.id,
  logicalName: "demo",
  upstreamModel: "actual",
  inputPricePer1M: "1.250000001",
  outputPricePer1M: "2",
  isDefault: true,
  enabled: true,
};
const model = { ...modelInput, id: "12", providerName: "Test" };
const config = { providers: [provider], models: [model] };
const chat: DesktopAiRequest = {
  model: "demo",
  mode: "complete",
  requiredCapabilities: "text",
  scene: "test",
  messages: [
    { role: "System", parts: [{ type: "text", text: "instruction" }] },
    {
      role: "User",
      parts: [
        { type: "text", text: "he" },
        { type: "text", text: "llo" },
      ],
    },
  ],
};
const completion = {
  modelLogicalName: "demo",
  reply: "Hi",
  promptTokens: 4,
  completionTokens: 1,
  costDecimal: "0.00000012",
  durationMs: 42,
};
const bridge = (kind: DesktopAiAdminKind = "settings") =>
  createAiManagementBridge({ ...options(), kind });
it("requires matching AI app kinds but no independent write grants", () => {
  const app = manifest({ aiManagement: "settings" });
  expect(canUseAiManagement(app, app, ["read"], "settings", "ai.settings/edit")).toBe(true);
  expect(canUseAiManagement(app, app, ["read"], "playground", "ai.model/read")).toBe(false);
  expect(canUseAiManagement(app, app, [], "settings", "ai.settings/edit")).toBe(false);
});
it("maps config and enabled logical model options and keeps precise string prices", async () => {
  reply(config, config);
  const api = bridge();
  expect(await api.settings()).toMatchObject({
    providers: [{ code: provider.id }],
    models: [
      {
        id: "demo",
        provider: provider.id,
        tokenPricing: { inputCacheMissPerMillion: "1.250000001" },
      },
    ],
  });
  expect(await api.models()).toMatchObject({
    items: [{ id: "demo", enabled: true, upstreamModel: "actual", protocol: "mock" }],
  });
  check(0, "GET", root + "/config");
  check(1, "GET", root + "/config");
});
it("uses native create, update and delete for providers and models with exact DTOs", async () => {
  const api = bridge();
  reply(provider, provider, model, model, undefined, undefined);
  await api.createProvider(provider);
  await api.updateProvider(provider.id, provider);
  await api.createModel(model);
  await api.updateModel(model.id, model);
  await api.deleteModel(model.id);
  await api.deleteProvider(provider.id);
  check(0, "POST", root + "/providers", providerInput);
  check(1, "PUT", root + "/providers/" + provider.id, providerInput);
  check(2, "POST", root + "/models", modelInput);
  check(3, "PUT", root + "/models/12", modelInput);
  check(4, "DELETE", root + "/models/12");
  check(5, "DELETE", root + "/providers/" + provider.id);
});
it("diffs desktop settings, preserving mock protocol, prices and default flag", async () => {
  const api = bridge();
  reply(config, config, model, config);
  const settings = await api.settings();
  await api.updateSettings({
    version: settings.version!,
    providers: settings.providers,
    models: [{ ...settings.models![0]!, enabled: false }],
  });
  check(2, "PUT", root + "/models/12", { ...modelInput, enabled: false });
  check(3, "GET", root + "/config");
});
it("deletes removed models before providers and reloads the configuration", async () => {
  const api = bridge();
  reply(config, config, undefined, undefined, { providers: [], models: [] });
  const settings = await api.settings();
  await api.updateSettings({ version: settings.version!, providers: [], models: [] });
  check(2, "DELETE", root + "/models/12");
  check(3, "DELETE", root + "/providers/" + provider.id);
});
it("refuses stale bulk replacements and writes from the playground", async () => {
  const api = bridge();
  reply(config, { ...config, models: [] });
  const settings = await api.settings();
  await expect(
    api.updateSettings({ version: settings.version!, providers: [] }),
  ).rejects.toMatchObject({ status: 409 });
  await expect(bridge("playground").deleteProvider("1")).rejects.toMatchObject({ status: 403 });
  expect(http).toHaveBeenCalledTimes(2);
});
it("posts text messages and maps completion usage", async () => {
  reply(completion);
  expect(await bridge("playground").complete({ ...chat, temperature: 0 })).toMatchObject({
    model: "demo",
    message: { role: "Assistant", parts: [{ type: "text", text: "Hi" }] },
    usage: { inputTokens: "4", outputTokens: "1", totalTokens: "5" },
  });
  check(0, "POST", root + "/chat", {
    modelLogicalName: "demo",
    temperature: 0,
    messages: [
      { role: "system", content: "instruction" },
      { role: "user", content: "hello" },
    ],
  });
});
it("adapts a nonstreaming kernel reply to desktop events", async () => {
  const opts = options();
  reply(completion);
  await createAiManagementBridge({ ...opts, kind: "playground" }).stream(
    { ...chat, mode: "stream" },
    "request",
  );
  expect(opts.emitStream.mock.calls.map((call) => call[0].event)).toEqual([
    "textdelta",
    "usage",
    "done",
  ]);
  expect(http).toHaveBeenCalledOnce();
});
it("pages recent invocations locally without losing decimal costs or IDs", async () => {
  const item = {
    id: "9007199254740993",
    callerSource: "ai-playground",
    modelLogicalName: "demo",
    upstreamModel: "actual",
    promptTokens: 2,
    completionTokens: 1,
    costDecimal: "0.00000000000000001",
    durationMs: 5,
    status: "success",
    errorMessage: null,
    createdAtMs: 1000,
  };
  const ledger = { items: [item], totalCostDecimal: item.costDecimal };
  reply(ledger, ledger);
  const api = bridge("invocations");
  expect(await api.invocations({ page: 1, pageSize: 5 })).toMatchObject({
    total: 1,
    totalCostDecimal: item.costDecimal,
    items: [
      {
        id: item.id,
        costAmount: item.costDecimal,
        model: "demo",
        totalTokens: "3",
        createdAt: "1970-01-01T00:00:01.000Z",
      },
    ],
  });
  expect(await api.usage({})).toMatchObject({
    requestCount: "1",
    succeededCount: "1",
    totalTokens: "3",
  });
  check(0, "GET", root + "/invocations");
  check(1, "GET", root + "/invocations");
});
it("normalizes kernel success status when filtering invocations by succeeded", async () => {
  const succeededRow = {
    id: "101",
    callerSource: "mistyberry-agent",
    modelLogicalName: "demo",
    upstreamModel: "actual",
    promptTokens: 10,
    completionTokens: 2,
    costDecimal: "0",
    durationMs: 12,
    status: "success",
    errorMessage: null,
    createdAtMs: 2000,
  };
  const failedRow = { ...succeededRow, id: "102", status: "failed", createdAtMs: 1000 };
  reply({ items: [succeededRow, failedRow], totalCostDecimal: "0" });
  const api = bridge("invocations");
  const result = await api.invocations({ page: 1, pageSize: 20, status: "succeeded" });
  expect(result.total).toBe(1);
  expect(result.items.map((row) => [row.id, row.status])).toEqual([["101", "succeeded"]]);
});
it("replaces a new desktop provider code with the kernel ID before creating its model", async () => {
  const api = bridge();
  const empty = { providers: [], models: [] };
  reply(empty, empty, provider, model, config);
  const { version } = await api.settings();
  await api.updateSettings({
    version: version!,
    providers: [
      {
        code: "local",
        displayName: "Test",
        allowInsecureHttp: false,
        protocol: "openai-compatible",
        baseUrl: "mock://test",
        capabilities: "text",
        maxDataImageBytes: 0,
        timeoutSeconds: 60,
        enabled: true,
      },
    ],
    models: [
      {
        id: "demo",
        provider: "local",
        enabled: true,
        upstreamModel: "actual",
        capabilities: "text",
        requestsPerMinute: 10,
        maxConcurrent: 1,
      },
    ],
  });
  check(2, "POST", root + "/providers", { ...providerInput, protocol: "openai-compatible" });
  check(3, "POST", root + "/models", {
    ...modelInput,
    inputPricePer1M: "0",
    outputPricePer1M: "0",
    isDefault: false,
  });
});

it("builds exact currency totals, daily series, all rankings, and job pages", async () => {
  const item = {
    ...completion,
    callerSource: "editor",
    providerName: "Test",
    currency: "USD",
    createdAtMs: Date.now(),
    status: "success",
  };
  const items = [
    item,
    { ...item, status: "failed", costDecimal: "1.2" },
    { ...item, currency: "EUR", callerSource: "file", createdAtMs: 0 },
  ];
  reply({ items }, { items }, { items: [{ id: "job" }], total: 1 });
  const api = bridge("invocations");
  const usage = await api.usage({});
  expect(usage.readableFields).toEqual(
    expect.arrayContaining([
      "costs",
      "costBreakdowns",
      "dailyCosts",
      "dailyUsage",
      "modelSummaries",
      "providerSummaries",
      "sceneSummaries",
      "sources",
    ]),
  );
  expect(usage.costs).toEqual([
    { amount: "1.20000012", currency: "USD" },
    { amount: "0.00000012", currency: "EUR" },
  ]);
  expect(usage.dailyUsage).toHaveLength(2);
  expect(usage.dailyCosts?.[1]?.costs?.[0]?.aiAmount).toBe("1.20000012");
  expect(usage.modelSummaries?.[0]).toMatchObject({ model: "demo", totalTokens: "15" });
  expect(usage.providerSummaries?.[0]).toMatchObject({ provider: "Test", failedCount: "1" });
  expect(usage.sceneSummaries).toHaveLength(2);
  expect(usage.sources?.[0]?.costs).toEqual(usage.costs);
  expect(await api.usageOverview()).toMatchObject({
    today: { requestCount: "2" },
    allTime: { requestCount: "3", costs: usage.costs },
  });
  expect(await bridge("jobs").jobs({ page: 1, pageSize: 5 })).toMatchObject({
    total: 1,
    items: [{ id: "job" }],
  });
  check(2, "GET", root + "/jobs?page=1&pageSize=5");
});

it("retries the Task Center jobs route only when the system route is missing", async () => {
  reply(
    new Response(null, { status: 404 }),
    { items: [], total: 0 },
    new Response(null, { status: 403 }),
  );
  const api = bridge("jobs");
  expect(await api.jobs({ page: 1 })).toMatchObject({ items: [], total: 0 });
  check(0, "GET", root + "/jobs?page=1");
  check(1, "GET", "/api/ai/jobs?page=1");
  await expect(api.jobs({})).rejects.toMatchObject({ status: 403 });
  expect(http).toHaveBeenCalledTimes(3);
});

it("wires cliEngines settings, probing, discovery, quotas and extensions", async () => {
  const cliConfig = [
    { code: "agy" as const, displayName: "Antigravity CLI", enabled: true, executablePath: null },
    {
      code: "codex" as const,
      displayName: "Codex App Server",
      enabled: true,
      executablePath: null,
    },
  ];
  const fullConfig = { ...config, cliEngines: cliConfig };
  const probe = { engines: [], capturedAt: "2026-12-26T00:00:00Z", fromCache: false };
  const catalog = {
    engine: "agy" as const,
    protocol: "acp",
    accountType: "antigravity",
    loginRequired: false,
    models: [],
    modes: ["plan"],
    commands: [],
    quotas: [],
    capturedAt: "2026-12-26T00:00:00Z",
    fromCache: false,
    warnings: [],
  };
  const quotas = { engines: [], capturedAt: "2026-12-26T00:00:00Z" };
  const exts = { engine: "codex" as const, kind: "mcp" as const, items: [] };
  const changed = {
    engine: "codex" as const,
    kind: "mcp" as const,
    name: "demo",
    enabled: false,
    reviewId: "a".repeat(32),
  };

  reply(fullConfig, fullConfig, cliConfig, fullConfig, probe, catalog, quotas, exts, changed);
  const api = bridge("settings");
  const snapshot = await api.settings();
  expect(snapshot.readableFields).toContain("cliEngines");
  expect(snapshot.cliEngines).toHaveLength(2);
  await api.updateSettings({ version: snapshot.version!, cliEngines: cliConfig });
  check(2, "PUT", root + "/cli/engines", { cliEngines: cliConfig });
  expect(await api.cliEngines({ refresh: true })).toEqual(probe);
  check(4, "GET", root + "/cli/engines?refresh=true");
  expect(await api.discoverCliEngine("agy", { refresh: true })).toEqual(catalog);
  check(5, "POST", root + "/cli/engines/agy/discover?refresh=true");
  expect(await bridge("invocations").cliQuotas({ engine: "agy", refresh: true })).toEqual(quotas);
  check(6, "GET", root + "/cli/quotas?engine=agy&refresh=true");
  expect(await api.cliExtensions("codex", "mcp")).toEqual(exts);
  check(7, "POST", root + "/cli/engines/codex/extensions/mcp");
  expect(
    await api.changeCliExtension("codex", "mcp", { name: "demo", enabled: false, reviewId: null }),
  ).toEqual(changed);
  check(8, "POST", root + "/cli/engines/codex/extensions/mcp/change", {
    name: "demo",
    enabled: false,
    reviewId: null,
  });
});

it("excludes zero-cost subscription CLI invocations from API billing currency breakdowns", async () => {
  const now = Date.now();
  const items = [
    {
      id: "1",
      callerSource: "mistyberry-agent",
      modelLogicalName: "agy:gemini-4-neon",
      upstreamModel: "gemini-4-neon",
      promptTokens: 100,
      completionTokens: 20,
      costDecimal: "0",
      durationMs: 200,
      status: "success",
      errorMessage: null,
      createdAtMs: now,
    },
    {
      id: "2",
      callerSource: "mistyberry-agent",
      modelLogicalName: "codex:gpt-5.4-mini",
      upstreamModel: "gpt-5.4-mini",
      promptTokens: 80,
      completionTokens: 15,
      costDecimal: "0.00",
      durationMs: 180,
      status: "failed",
      errorMessage: "disconnected",
      createdAtMs: now,
    },
  ];
  reply({ items }, { items });
  const api = bridge("invocations");
  const page = await api.invocations({ page: 1, pageSize: 10 });
  expect(page.items).toMatchObject([
    { provider: "agy", costCurrency: "", costAmount: "0" },
    { provider: "codex", costCurrency: "", costAmount: "0.00" },
  ]);
  const overview = await api.usageOverview();
  expect(overview.today).toMatchObject({
    requestCount: "2",
    succeededCount: "1",
    failedCount: "1",
    costUnknownCount: "0",
    costs: [],
  });
});

it("projects metadata code and USD token pricing and preserves updated metadataJson", async () => {
  const providerMeta = JSON.stringify({
    code: "openai",
    capabilities: "Text, Vision",
    timeoutSeconds: 120,
    allowInsecureHttp: false,
    maxDataImageBytes: 1500000,
  });
  const modelMeta = JSON.stringify({
    capabilities: "Text, Vision",
    maxConcurrent: 4,
    requestsPerMinute: 60,
    tokenPricing: {
      currency: "USD",
      inputCacheHitPerMillion: "0.4",
      inputCacheMissPerMillion: "8",
      outputPerMillion: "40",
    },
    embeddingPricing: null,
    pricing: null,
    maxOutputTokenParameter: "max_completion_tokens",
    speech: null,
  });
  const richProvider = {
    ...provider,
    name: "ChatGPT",
    protocol: "openai-compatible",
    baseUrl: "https://api.openai.com/v1",
    secretKeyRef: "ai/openai",
    metadataJson: providerMeta,
  };
  const richModel = {
    ...model,
    providerName: "ChatGPT",
    logicalName: "gpt-6.3-astra",
    upstreamModel: "gpt-6.3-astra",
    inputPricePer1M: "8",
    outputPricePer1M: "40",
    metadataJson: modelMeta,
  };
  const richConfig = { providers: [richProvider], models: [richModel] };
  const api = bridge();
  reply(richConfig, richConfig, richProvider, richModel, richConfig);
  const settings = await api.settings();
  expect(settings.providers).toMatchObject([
    {
      code: "openai",
      displayName: "ChatGPT",
      timeoutSeconds: 120,
      maxDataImageBytes: 1500000,
    },
  ]);
  expect(settings.models).toMatchObject([
    {
      id: "gpt-6.3-astra",
      provider: "openai",
      tokenPricing: {
        currency: "USD",
        inputCacheHitPerMillion: "0.4",
        inputCacheMissPerMillion: "8",
        outputPerMillion: "40",
      },
    },
  ]);
  await api.updateSettings({
    version: settings.version!,
    providers: [{ ...settings.providers![0]!, timeoutSeconds: 90 }],
    models: [
      {
        ...settings.models![0]!,
        tokenPricing: {
          currency: "USD",
          inputCacheHitPerMillion: "0.5",
          inputCacheMissPerMillion: "9",
          outputPerMillion: "45",
        },
      },
    ],
  });
  check(2, "PUT", root + "/providers/" + richProvider.id, {
    name: "ChatGPT",
    protocol: "openai-compatible",
    baseUrl: "https://api.openai.com/v1",
    secretKeyRef: "ai/openai",
    enabled: true,
    metadataJson: JSON.stringify({
      code: "openai",
      capabilities: "Text, Vision",
      timeoutSeconds: 90,
      allowInsecureHttp: false,
      maxDataImageBytes: 1500000,
    }),
  });
  check(3, "PUT", root + "/models/12", {
    providerId: richProvider.id,
    logicalName: "gpt-6.3-astra",
    upstreamModel: "gpt-6.3-astra",
    inputPricePer1M: "9",
    outputPricePer1M: "45",
    isDefault: true,
    enabled: true,
    metadataJson: JSON.stringify({
      capabilities: "Text, Vision",
      maxConcurrent: 4,
      requestsPerMinute: 60,
      tokenPricing: {
        currency: "USD",
        inputCacheHitPerMillion: "0.5",
        inputCacheMissPerMillion: "9",
        outputPerMillion: "45",
      },
      embeddingPricing: null,
      pricing: null,
      maxOutputTokenParameter: "max_completion_tokens",
      speech: null,
    }),
  });
});
