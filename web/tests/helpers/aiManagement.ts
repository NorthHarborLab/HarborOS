import type { AppManifest } from "@desktop/core";
import type {
  DesktopAiAdminKind,
  DesktopAiSettings,
  DesktopAiSettingsUpdate,
} from "@desktop/contracts";
import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

export type ActiveAiManagementKind = Exclude<DesktopAiAdminKind, "jobs">;

const metadata: Record<
  ActiveAiManagementKind,
  { id: string; name: string; port: number; resource: string; optional: string[] }
> = {
  settings: {
    id: "ai-settings",
    name: "AI 设置",
    port: 5715,
    resource: "ai.settings",
    optional: ["ai.settings/edit", "ai.model/read"],
  },
  playground: {
    id: "ai-playground",
    name: "AI 测试",
    port: 5716,
    resource: "ai.model",
    optional: [
      "ai.invocation/invoke",
      "ai.media-test/create",
      "ai.media-test/read",
      "ai.embedding/invoke",
    ],
  },
  invocations: {
    id: "ai-invocations",
    name: "调用与用量",
    port: 5717,
    resource: "ai.invocation",
    optional: ["ai.usage/read"],
  },
};
export interface AiFixtureState {
  invocationReadableFields: string[];
  writes: Array<{ path: string; body: Record<string, unknown> }>;
  queries: Array<{
    from: string | null;
    page: string | null;
    path: string;
    refresh: string | null;
    status: string | null;
    to: string | null;
  }>;
  listStatus: number;
  writeStatus: number;
  permissions: Record<string, string[]>;
  usageReadableFields: string[];
  usageDelayMs: number;
}
export function aiApp(kind: ActiveAiManagementKind): AppManifest {
  const x = metadata[kind];
  return {
    id: x.id,
    packageName: `@mistyberry/${x.id}`,
    menuId: x.resource,
    name: x.name,
    description: "AI 管理",
    icon: "Bot",
    version: "1.0.0",
    entryUrl: `http://127.0.0.1:${x.port}/`,
    protocolVersion: 1,
    permissions: [`${x.resource}/read`],
    optionalPermissions: x.optional,
    aiManagement: kind,
    ...(kind === "invocations"
      ? {
          widgets: [
            {
              id: "ai-usage-monitor",
              name: "AI 余量与账单",
              icon: "Gauge",
              minSize: { columns: 3, rows: 2 },
              defaultSize: { columns: 4, rows: 3 },
              maxSize: { columns: 6, rows: 4 },
              popover: { width: 440, height: 500 },
            },
          ],
        }
      : {}),
    defaultSize: { width: 1180, height: 720 },
    minSize: { width: 800, height: 520 },
  };
}
const id = "71000000-0000-4000-8000-000000000001";
export async function aiManagementFixture(
  page: Page,
  kind: ActiveAiManagementKind,
): Promise<AiFixtureState> {
  await installSession(page);
  const app = aiApp(kind);
  const state: AiFixtureState = {
    invocationReadableFields: [
      "createdAt",
      "scene",
      "model",
      "provider",
      "status",
      "cacheHitInputTokens",
      "cacheMissInputTokens",
      "cacheHitInputCost",
      "cacheMissInputCost",
      "inputCost",
      "outputCost",
      "costAmount",
      "costCurrency",
      "costStatus",
      "costReason",
      "pricingPeriod",
      "pricingPeriodName",
      "pricingEvaluatedAt",
      "pricingCalendarVersion",
      "pricingCurrency",
      "pricingInputCacheHitPerMillion",
      "pricingInputCacheMissPerMillion",
      "pricingOutputPerMillion",
      "totalTokens",
      "source",
    ],
    writes: [],
    queries: [],
    listStatus: 200,
    writeStatus: 200,
    permissions: {},
    usageReadableFields: [
      "requestCount",
      "succeededCount",
      "failedCount",
      "unknownCount",
      "usageUnknownCount",
      "costUnknownCount",
      "inputTokens",
      "outputTokens",
      "totalTokens",
      "cacheHitInputTokens",
      "cacheMissInputTokens",
      "videoSeconds",
      "costs",
      "costBreakdowns",
      "dailyCosts",
      "dailyUsage",
      "modelSummaries",
      "providerSummaries",
      "sceneSummaries",
      "sources",
      "todayDate",
      "today",
      "allTime",
      "cliQuotas",
    ],
    usageDelayMs: 0,
  };
  for (const permission of [app.permissions, ...[app.optionalPermissions]].flat()) {
    const [resource, action] = permission!.split("/");
    (state.permissions[resource!] ??= []).push(action!);
  }
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (r) =>
    json(r, { ...fixtureCatalog, apps: [...fixtureCatalog.apps, app] }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (r) =>
    json(r, {
      isHighestAdministrator: false,
      permissions: Object.entries(state.permissions).map(([resource, actions]) => ({
        resource,
        actions,
      })),
    }),
  );
  const settings: DesktopAiSettings = {
    id: "global",
    version: "9007199254740993",
    readableFields: ["version", "providers", "models", "pricing", "tokenPricing", "cliEngines"],
    editableFields: [],
    cliEngines: [
      { code: "agy", displayName: "Antigravity CLI", enabled: true, executablePath: null },
      { code: "codex", displayName: "Codex CLI", enabled: true, executablePath: null },
    ],
    providers: [
      {
        code: "openai",
        displayName: "OpenAI",
        protocol: "openai-compatible",
        baseUrl: "https://api.example",
        capabilities: "text,vision,streaming",
        enabled: true,
        secretReference: "secrets/ai/openai",
        allowInsecureHttp: false,
        maxDataImageBytes: 1500000,
        timeoutSeconds: 90,
      },
    ],
    models: [
      {
        id: "gpt",
        provider: "openai",
        upstreamModel: "gpt",
        capabilities: "text",
        enabled: true,
        maxConcurrent: 2,
        requestsPerMinute: 60,
        pricing: [],
        tokenPricing: {
          currency: "CNY",
          inputCacheHitPerMillion: "1.00",
          inputCacheMissPerMillion: "4.00",
          outputPerMillion: "12.00",
          timeOfUse: {
            timeZone: "Asia/Shanghai",
            excludedDates: ["2026-10-01"],
            periods: [
              {
                id: "night-discount",
                name: "夜间优惠",
                daysOfWeek: [1, 2, 3, 4, 5],
                startTime: "22:00",
                endTime: "06:00",
                prices: {
                  inputCacheHitPerMillion: "0.50",
                  inputCacheMissPerMillion: "2.00",
                  outputPerMillion: "6.00",
                },
              },
            ],
          },
        },
      },
      {
        id: "fallback",
        provider: "openai",
        upstreamModel: "fallback-model",
        capabilities: "text",
        enabled: true,
        maxConcurrent: 2,
        requestsPerMinute: 60,
        pricing: [],
        tokenPricing: null,
      },
    ],
  };
  let agyMcpEnabled = true;
  await page.route("**/api/ai/**", async (route) => {
    const u = new URL(route.request().url()),
      path = u.pathname,
      method = route.request().method();
    if (method === "GET")
      state.queries.push({
        path,
        page: u.searchParams.get("page"),
        from: u.searchParams.get("from"),
        refresh: u.searchParams.get("refresh"),
        status: u.searchParams.get("status"),
        to: u.searchParams.get("to"),
      });
    if (method !== "GET") {
      let body: Record<string, unknown> = {};
      try {
        body = (route.request().postDataJSON?.() ?? {}) as Record<string, unknown>;
      } catch {
        body = {};
      }
      state.writes.push({ path, body });
      if (state.writeStatus !== 200)
        return json(
          route,
          { code: "conflict", message: "记录已被修改，请刷新后重试" },
          state.writeStatus,
        );
      if (path.endsWith("/settings") && method === "PUT") {
        const update = body as unknown as DesktopAiSettingsUpdate;
        if (update.providers)
          settings.providers = update.providers.map((provider) => ({ ...provider }));
        if (update.models) settings.models = update.models;
        if (update.cliEngines)
          settings.cliEngines = update.cliEngines.map((engine) => ({ ...engine }));
        settings.version = String(BigInt(settings.version!) + 1n);
      }
    }
    if (state.listStatus !== 200 && method === "GET")
      return json(route, { code: "denied", message: "没有查看权限" }, state.listStatus);
    if (path.endsWith("/settings/provider-secret-records"))
      return json(route, ["secrets/ai/openai", "secrets/ai/backup"]);
    if (path.endsWith("/settings/edit-access"))
      return json(route, { editableFields: ["providers", "models", "pricing", "cliEngines"] });
    if (path.endsWith("/cli/engines") && method === "GET") {
      const cliList = settings.cliEngines ?? [];
      return json(route, {
        engines: cliList.map((entry) => ({
          engine: entry.code,
          displayName:
            entry.displayName || (entry.code === "agy" ? "Antigravity CLI" : "Codex CLI"),
          enabled: entry.enabled,
          available: entry.enabled,
          executablePath: entry.executablePath || `/usr/local/bin/${entry.code}`,
          configuredExecutablePath: entry.executablePath ?? null,
          version: entry.code === "agy" ? "1.9.2" : "0.10.4",
          supportedModes: ["plan", "accept-edits", "auto"],
          supportedEfforts: ["low", "medium", "high"],
        })),
        capturedAt: "2026-12-24T01:00:00Z",
        fromCache: u.searchParams.get("refresh") !== "true",
      });
    }
    if (path.includes("/cli/engines/") && path.endsWith("/discover") && method === "POST") {
      const engine = path.includes("/codex/") ? "codex" : "agy";
      return json(route, {
        engine,
        protocol: engine === "agy" ? "acp" : "app-server",
        accountType: engine === "agy" ? "Team" : "Plus",
        loginRequired: false,
        models: [
          {
            id: engine === "agy" ? "gemini-2.5-pro" : "gpt-5.4-codex",
            displayName: engine === "agy" ? "Gemini 2.5 Pro" : "GPT-5.4 Codex",
            description: null,
            isDefault: true,
            efforts: ["medium", "high"],
            defaultEffort: "high",
            inputModalities: ["text", "image"],
            serviceTiers: [],
          },
        ],
        modes: ["plan", "accept-edits", "auto"],
        commands: [{ name: "compact", description: "压缩上下文", scope: "cli" }],
        quotas: [
          {
            label: engine === "agy" ? "Gemini Pro 池" : "5 小时窗口",
            remainingPercent: u.searchParams.get("refresh") === "true" ? 91.5 : 86.0,
            resetsAt: "2026-12-25T00:00:00Z",
          },
        ],
        capturedAt: "2026-12-24T01:00:00Z",
        fromCache: u.searchParams.get("refresh") !== "true",
        warnings: [],
      });
    }
    if (path.includes("/cli/engines/") && path.endsWith("/change") && method === "POST") {
      const body = (route.request().postDataJSON?.() ?? {}) as Record<string, unknown>;
      const engine = path.includes("/codex/") ? "codex" : "agy";
      const kind = path.includes("/plugin/") ? "plugin" : path.includes("/hook/") ? "hook" : "mcp";
      const hasReview = typeof body.reviewId === "string" && body.reviewId.length === 32;
      if (hasReview && engine === "agy" && kind === "mcp") {
        agyMcpEnabled = Boolean(body.enabled);
      }
      return json(route, {
        engine,
        kind,
        name: String(body.name ?? "codegraph"),
        enabled: Boolean(body.enabled),
        reviewId: hasReview ? null : "a".repeat(32),
      });
    }
    if (path.includes("/cli/engines/") && path.includes("/extensions/") && method === "POST") {
      const engine = path.includes("/codex/") ? "codex" : "agy";
      const kind = path.endsWith("/plugin") ? "plugin" : path.endsWith("/hook") ? "hook" : "mcp";
      return json(route, {
        engine,
        kind,
        items:
          kind === "mcp"
            ? [
                {
                  name: "codegraph",
                  transport: "stdio",
                  enabled: engine === "agy" ? agyMcpEnabled : true,
                  manageable: true,
                },
              ]
            : [],
      });
    }
    if (path.endsWith("/usage/overview") && method === "GET") {
      const hasField = (field: string) => state.usageReadableFields.includes(field);
      return json(route, {
        id: "overview",
        scope: "actor",
        todayDate: "2026-12-24",
        today: {
          ...(hasField("requestCount") ? { requestCount: "5" } : {}),
          ...(hasField("succeededCount") ? { succeededCount: "5" } : {}),
          ...(hasField("costUnknownCount") ? { costUnknownCount: "0" } : {}),
          ...(hasField("costs")
            ? {
                costs: [
                  { currency: "CNY", amount: "12.50" },
                  { currency: "USD", amount: "0.85" },
                ],
              }
            : {}),
        },
        allTime: {
          ...(hasField("requestCount") ? { requestCount: "141" } : {}),
          ...(hasField("succeededCount") ? { succeededCount: "139" } : {}),
          ...(hasField("costUnknownCount") ? { costUnknownCount: "1" } : {}),
          ...(hasField("costs")
            ? {
                costs: [
                  { currency: "CNY", amount: "328.75" },
                  { currency: "USD", amount: "19.40" },
                ],
              }
            : {}),
        },
        readableFields: state.usageReadableFields,
      });
    }
    if (path.endsWith("/usage/cli-quotas") && method === "GET") {
      const refreshed = u.searchParams.get("refresh") === "true";
      return json(route, {
        engines: [
          {
            engine: "agy",
            displayName: "Antigravity CLI",
            enabled: true,
            available: true,
            version: "1.9.2",
            accountType: "Team",
            loginRequired: false,
            quotas: [
              {
                label: "Gemini · 5h 额度",
                remainingPercent: refreshed ? 92.4 : 86.0,
                resetsAt: new Date(Date.now() + 3 * 3_600_000 + 18 * 60_000).toISOString(),
              },
              {
                label: "Gemini · 周额度",
                remainingPercent: refreshed ? 68.5 : 62.4,
                resetsAt: new Date(Date.now() + 5 * 86_400_000 + 13 * 3_600_000).toISOString(),
              },
              {
                label: "Claude/GPT · 周额度",
                remainingPercent: 0,
                resetsAt: new Date(Date.now() + 18 * 3_600_000).toISOString(),
              },
            ],
            capturedAt: "2026-12-24T01:05:00Z",
            fromCache: !refreshed,
            warnings: [],
          },
          {
            engine: "codex",
            displayName: "Codex CLI",
            enabled: true,
            available: true,
            version: "0.10.4",
            accountType: "Plus",
            loginRequired: false,
            quotas: [
              {
                label: "5 小时窗口",
                remainingPercent: refreshed ? 78.0 : 74.5,
                resetsAt: new Date(Date.now() + 2 * 3_600_000 + 10 * 60_000).toISOString(),
              },
            ],
            capturedAt: "2026-12-24T01:05:00Z",
            fromCache: !refreshed,
            warnings: [],
          },
        ],
        capturedAt: "2026-12-24T01:05:00Z",
      });
    }
    if (path.endsWith("/settings")) return json(route, settings);
    if (path.endsWith("/models"))
      return json(route, {
        items:
          kind === "playground"
            ? [
                {
                  id: "gpt",
                  enabled: true,
                  capabilities: "text,streaming,thinking",
                  provider: "openai",
                  upstreamModel: "gpt-test",
                  source: "ai",
                },
                {
                  id: "vision",
                  enabled: true,
                  capabilities: "text,vision,streaming,thinking",
                  provider: "openai",
                  upstreamModel: "vision-test",
                  source: "ai",
                },
              ]
            : [
                {
                  id: "video-model",
                  enabled: true,
                  capabilities: "text,vision,video",
                  source: "video",
                },
              ],
      });
    if (path.endsWith("/completions") && method === "POST")
      return json(route, {
        model: "gpt",
        provider: "openai",
        providerRequestId: "fixture-completion",
        finishReason: "stop",
        reasoningContent: "先确认测试输入，再生成回答。",
        message: {
          role: "Assistant",
          parts: [{ type: "text", text: "普通请求测试成功" }],
        },
        usage: {
          inputTokens: "8",
          outputTokens: "6",
          totalTokens: "14",
          cacheHitInputTokens: "0",
          cacheMissInputTokens: "8",
        },
      });
    if (path.endsWith("/invocations"))
      return json(route, {
        items: [
          {
            id,
            createdAt: "2026-10-07T15:00:00Z",
            scene: "chat",
            model: "gpt",
            provider: "openai",
            status: "succeeded",
            cacheHitInputTokens: "4",
            cacheMissInputTokens: "6",
            cacheHitInputCost: "0.000001",
            cacheMissInputCost: "0.000015",
            inputCost: "0.000016",
            outputCost: "0.000020",
            costAmount: "0.000036",
            costCurrency: "CNY",
            costStatus: "calculated",
            costReason: null,
            pricingPeriod: "scheduled",
            pricingPeriodName: "夜间优惠",
            pricingEvaluatedAt: "2026-10-07T15:00:00Z",
            pricingCalendarVersion: null,
            pricingCurrency: "CNY",
            pricingInputCacheHitPerMillion: "0.25",
            pricingInputCacheMissPerMillion: "2.5",
            pricingOutputPerMillion: "5",
            totalTokens: "12",
            source: "ai",
          },
        ],
        total: "41",
        page: Number(u.searchParams.get("page") ?? 1),
        pageSize: 20,
        readableFields: state.invocationReadableFields,
      });
    if (path.endsWith("/usage")) {
      if (state.usageDelayMs)
        await new Promise((resolve) => setTimeout(resolve, state.usageDelayMs));
      const hasField = (field: string) => state.usageReadableFields.includes(field);
      const queriedTo = u.searchParams.get("to");
      const dailyDate =
        queriedTo && Number.isFinite(Date.parse(queriedTo))
          ? new Date(Date.parse(queriedTo) + 8 * 3_600_000 - 1_000).toISOString().slice(0, 10)
          : "2026-10-07";
      return json(route, {
        id: "summary",
        readableFields: state.usageReadableFields,
        requestCount: hasField("requestCount") ? "41" : undefined,
        succeededCount: hasField("succeededCount") ? "39" : undefined,
        failedCount: hasField("failedCount") ? "1" : undefined,
        unknownCount: hasField("unknownCount") ? "1" : undefined,
        inputTokens: hasField("inputTokens") ? "300" : undefined,
        outputTokens: hasField("outputTokens") ? "192" : undefined,
        totalTokens: hasField("totalTokens") ? "492" : undefined,
        cacheHitInputTokens: hasField("cacheHitInputTokens") ? "180" : undefined,
        cacheMissInputTokens: hasField("cacheMissInputTokens") ? "120" : undefined,
        usageUnknownCount: hasField("usageUnknownCount") ? "0" : undefined,
        costUnknownCount: hasField("costUnknownCount") ? "1" : undefined,
        costs: hasField("costs") ? [{ currency: "CNY", amount: "1.25" }] : undefined,
        costBreakdowns: hasField("costBreakdowns")
          ? [
              {
                currency: "CNY",
                aiAmount: "0.75",
                videoEstimatedAmount: "0.50",
                videoConfirmedAmount: "0",
                aiCalculatedCount: "40",
                videoEstimatedCount: "1",
                videoConfirmedCount: "0",
              },
            ]
          : undefined,
        sources: hasField("sources")
          ? [
              {
                source: "ai",
                requestCount: hasField("requestCount") ? "40" : undefined,
                succeededCount: hasField("succeededCount") ? "38" : undefined,
                failedCount: hasField("failedCount") ? "1" : undefined,
                unknownCount: hasField("unknownCount") ? "1" : undefined,
                inputTokens: hasField("inputTokens") ? "300" : undefined,
                outputTokens: hasField("outputTokens") ? "192" : undefined,
                totalTokens: hasField("totalTokens") ? "492" : undefined,
                cacheHitInputTokens: hasField("cacheHitInputTokens") ? "180" : undefined,
                cacheMissInputTokens: hasField("cacheMissInputTokens") ? "120" : undefined,
                costUnknownCount: hasField("costUnknownCount") ? "1" : undefined,
                costs: hasField("costs") ? [{ currency: "CNY", amount: "0.75" }] : undefined,
              },
              {
                source: "video",
                requestCount: hasField("requestCount") ? "1" : undefined,
                succeededCount: hasField("succeededCount") ? "1" : undefined,
                failedCount: hasField("failedCount") ? "0" : undefined,
                unknownCount: hasField("unknownCount") ? "0" : undefined,
                videoSeconds: hasField("videoSeconds") ? "5" : undefined,
                costUnknownCount: hasField("costUnknownCount") ? "0" : undefined,
                costs: hasField("costs") ? [{ currency: "CNY", amount: "0.50" }] : undefined,
              },
            ]
          : undefined,
        dailyCosts: hasField("dailyCosts")
          ? [
              {
                date: dailyDate,
                costUnknownCount: hasField("costUnknownCount") ? "1" : undefined,
                costs: hasField("costs")
                  ? [
                      {
                        currency: "CNY",
                        aiAmount: "0.75",
                        videoEstimatedAmount: "0.50",
                        videoConfirmedAmount: "0",
                        aiCalculatedCount: "40",
                        videoEstimatedCount: "1",
                        videoConfirmedCount: "0",
                      },
                    ]
                  : undefined,
              },
            ]
          : undefined,
        dailyUsage: hasField("dailyUsage")
          ? [
              {
                date: dailyDate,
                requestCount: hasField("requestCount") ? "41" : undefined,
                succeededCount: hasField("succeededCount") ? "39" : undefined,
                failedCount: hasField("failedCount") ? "1" : undefined,
                unknownCount: hasField("unknownCount") ? "1" : undefined,
                inputTokens: hasField("inputTokens") ? "300" : undefined,
                outputTokens: hasField("outputTokens") ? "192" : undefined,
                totalTokens: hasField("totalTokens") ? "492" : undefined,
                cacheHitInputTokens: hasField("cacheHitInputTokens") ? "180" : undefined,
                cacheMissInputTokens: hasField("cacheMissInputTokens") ? "120" : undefined,
                videoSeconds: hasField("videoSeconds") ? "5" : undefined,
                usageUnknownCount: hasField("usageUnknownCount") ? "0" : undefined,
                costUnknownCount: hasField("costUnknownCount") ? "1" : undefined,
              },
            ]
          : undefined,
        modelSummaries: hasField("modelSummaries")
          ? [
              {
                source: "ai",
                model: "gpt",
                requestCount: hasField("requestCount") ? "41" : undefined,
                succeededCount: hasField("succeededCount") ? "39" : undefined,
                failedCount: hasField("failedCount") ? "1" : undefined,
                unknownCount: hasField("unknownCount") ? "1" : undefined,
                usageUnknownCount: hasField("usageUnknownCount") ? "0" : undefined,
                costUnknownCount: hasField("costUnknownCount") ? "1" : undefined,
                inputTokens: hasField("inputTokens") ? "300" : undefined,
                outputTokens: hasField("outputTokens") ? "192" : undefined,
                totalTokens: hasField("totalTokens") ? "492" : undefined,
                cacheHitInputTokens: hasField("cacheHitInputTokens") ? "180" : undefined,
                cacheMissInputTokens: hasField("cacheMissInputTokens") ? "120" : undefined,
                videoSeconds: null,
                costs: hasField("costs")
                  ? [
                      {
                        currency: "CNY",
                        aiAmount: "0.75",
                        videoEstimatedAmount: "0",
                        videoConfirmedAmount: "0",
                        aiCalculatedCount: "40",
                        videoEstimatedCount: "0",
                        videoConfirmedCount: "0",
                      },
                    ]
                  : undefined,
              },
            ]
          : undefined,
        providerSummaries: hasField("providerSummaries")
          ? [
              {
                provider: "openai",
                requestCount: hasField("requestCount") ? "41" : undefined,
                succeededCount: hasField("succeededCount") ? "39" : undefined,
                failedCount: hasField("failedCount") ? "1" : undefined,
                unknownCount: hasField("unknownCount") ? "1" : undefined,
                totalTokens: hasField("totalTokens") ? "492" : undefined,
                costs:
                  hasField("costs") && hasField("costBreakdowns")
                    ? [
                        {
                          currency: "CNY",
                          aiAmount: "0.75",
                          videoEstimatedAmount: "0.50",
                          videoConfirmedAmount: "0",
                          aiCalculatedCount: "40",
                          videoEstimatedCount: "1",
                          videoConfirmedCount: "0",
                        },
                      ]
                    : undefined,
              },
            ]
          : undefined,
        sceneSummaries: hasField("sceneSummaries")
          ? [
              {
                scene: "chat",
                requestCount: hasField("requestCount") ? "41" : undefined,
                succeededCount: hasField("succeededCount") ? "39" : undefined,
                failedCount: hasField("failedCount") ? "1" : undefined,
                unknownCount: hasField("unknownCount") ? "1" : undefined,
                totalTokens: hasField("totalTokens") ? "492" : undefined,
                costs:
                  hasField("costs") && hasField("costBreakdowns")
                    ? [
                        {
                          currency: "CNY",
                          aiAmount: "0.75",
                          videoEstimatedAmount: "0.50",
                          videoConfirmedAmount: "0",
                          aiCalculatedCount: "40",
                          videoEstimatedCount: "1",
                          videoConfirmedCount: "0",
                        },
                      ]
                    : undefined,
              },
            ]
          : undefined,
      });
    }
    if (path.endsWith("/jobs") && method === "POST") return json(route, { id, status: "pending" });
    if (path.endsWith("/jobs"))
      return json(route, {
        items: [{ id, status: "failed", createdAt: "2026-10-07T00:00:00Z", attemptCount: 1 }],
        total: 41,
        page: 1,
        pageSize: 20,
        readableFields: ["status", "createdAt", "attemptCount"],
      });
    if (path.includes("/jobs/")) return json(route, { id, status: "failed", result: null });
    return json(route, { id, status: "pending" });
  });
  return state;
}
export async function openAiManagement(page: Page, kind: ActiveAiManagementKind) {
  const name = metadata[kind].name;
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.getByTestId(`ai-management-${kind}`)).toBeVisible({ timeout: 15_000 });
  return { frame, name };
}

export async function installAiStreamingFixture(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const original = window.fetch.bind(window);
    let sequence = 0;
    window.fetch = async (input, init) => {
      const url = typeof input === "string" ? input : input instanceof URL ? input.href : input.url;
      if (!url.includes("/api/ai/completions/stream") || (init?.method ?? "GET") !== "POST")
        return original(input, init);
      sequence += 1;
      const current = sequence;
      const encoder = new TextEncoder();
      const signal = init?.signal;
      return new Response(
        new ReadableStream<Uint8Array>({
          start(controller) {
            let closed = false;
            const closeWithAbort = () => {
              if (closed) return;
              closed = true;
              clearTimeout(late);
              controller.error(new DOMException("Aborted", "AbortError"));
            };
            const first = current === 1 ? "第一段" : "新流";
            controller.enqueue(
              encoder.encode(
                'event: started\ndata: {"kind":"Started","provider":"openai","model":"gpt","providerRequestId":"fixture-stream"}\n\n',
              ),
            );
            controller.enqueue(
              encoder.encode(
                'event: reasoningdelta\ndata: {"kind":"ReasoningDelta","reasoningDelta":"先分析输入，再生成答案。","provider":"openai","model":"gpt"}\n\n',
              ),
            );
            controller.enqueue(
              encoder.encode(
                `event: textdelta\ndata: {"kind":"TextDelta","textDelta":"${first}","provider":"openai","model":"gpt"}\n\n`,
              ),
            );
            const late = window.setTimeout(() => {
              if (closed) return;
              controller.enqueue(
                encoder.encode(
                  `event: textdelta\ndata: {"kind":"TextDelta","textDelta":"${current === 1 ? "不应出现" : "第二段"}","provider":"openai","model":"gpt"}\n\n`,
                ),
              );
              controller.enqueue(
                encoder.encode(
                  'event: usage\ndata: {"kind":"Usage","usage":{"inputTokens":"1","outputTokens":"1","totalTokens":"2"},"provider":"openai","model":"gpt"}\n\nevent: completed\ndata: {"kind":"Completed","finishReason":"stop","provider":"openai","model":"gpt"}\n\n',
                ),
              );
              closed = true;
              controller.close();
            }, 1_200);
            signal?.addEventListener("abort", closeWithAbort, { once: true });
          },
        }),
        { status: 200, headers: { "Content-Type": "text/event-stream" } },
      );
    };
  });
}
