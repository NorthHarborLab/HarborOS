import type { DesktopAiAdmin, DesktopAiStreamEvent } from "@desktop/contracts";
import { describe, expect, it, vi } from "vitest";
import { dispatchAiAdmin } from "./aiAdmin";
import { createAiAdminClient } from "./aiAdminClient";

const guid = "257324193587204001";
function service(): DesktopAiAdmin {
  return {
    providerSecretRecords: vi.fn(),
    settings: vi.fn(),
    settingsEditAccess: vi.fn(),
    updateSettings: vi.fn(),
    models: vi.fn(),
    complete: vi.fn(),
    stream: vi.fn(),
    cancelStream: vi.fn(),
    embedding: vi.fn(),
    createMediaTest: vi.fn(),
    mediaTest: vi.fn(),
    mediaTestContent: vi.fn(),
    createJob: vi.fn(),
    jobs: vi.fn(),
    job: vi.fn(),
    cancelJob: vi.fn(),
    invocations: vi.fn(),
    usage: vi.fn(),
    usageOverview: vi.fn(),
    cliQuotas: vi.fn(),
    cliEngines: vi.fn(),
    discoverCliEngine: vi.fn(),
    cliExtensions: vi.fn(),
    changeCliExtension: vi.fn(),
    cliExtensionLifecycle: vi.fn(),
  };
}
describe("AI admin dispatch", () => {
  it("keeps speech voices and explicit quote clearing across the settings boundary", async () => {
    const handler = service();
    const model = {
      id: "speech",
      provider: "voice",
      upstreamModel: "seed-tts-2.0",
      capabilities: "SpeechSynthesis",
      enabled: true,
      maxConcurrent: 1,
      requestsPerMinute: 20,
      speech: { voices: [{ id: "voice", name: "音色" }], clearPricing: true },
    };
    const input = { version: "1", models: [model] };
    await dispatchAiAdmin("aiAdmin.settings.update", { input }, handler);
    expect(handler.updateSettings).toHaveBeenCalledWith(input);
    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        { input: { ...input, models: [{ ...model, speech: { voices: [] } }] } },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
    expect(handler.updateSettings).toHaveBeenCalledOnce();
  });
  it("dispatches bounded media content indexes", async () => {
    const handler = service();
    const bytes = new ArrayBuffer(3);
    vi.mocked(handler.mediaTestContent).mockResolvedValue({
      bytes,
      contentType: "video/mp4",
      fileName: `media-test-${guid}-0.mp4`,
    });
    await expect(
      dispatchAiAdmin("aiAdmin.playground.mediaTests.content", { id: guid, index: 0 }, handler),
    ).resolves.toMatchObject({ bytes, contentType: "video/mp4" });
    expect(handler.mediaTestContent).toHaveBeenCalledWith(guid, 0);
    for (const index of [-1, 1.5, 16])
      await expect(
        dispatchAiAdmin("aiAdmin.playground.mediaTests.content", { id: guid, index }, handler),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("validates invocation UTC half-open ranges", async () => {
    const handler = service();
    await dispatchAiAdmin(
      "aiAdmin.invocations.list",
      {
        page: 1,
        pageSize: 20,
        from: "2026-01-01T00:00:00Z",
        to: "2026-12-31T00:00:00+00:00",
      },
      handler,
    );
    expect(handler.invocations).toHaveBeenCalledWith({
      page: 1,
      pageSize: 20,
      from: "2026-01-01T00:00:00Z",
      to: "2026-12-31T00:00:00+00:00",
    });
    await dispatchAiAdmin(
      "aiAdmin.usage.get",
      { from: "2026-10-01T00:00:00Z", to: "2026-11-01T00:00:00+00:00" },
      handler,
    );
    expect(handler.usage).toHaveBeenCalledWith({
      from: "2026-10-01T00:00:00Z",
      model: undefined,
      scene: undefined,
      to: "2026-11-01T00:00:00+00:00",
    });
    for (const range of [
      { from: "2026-01-01", to: "2026-01-02T00:00:00Z" },
      { from: "2026-01-01T00:00:00+08:00", to: "2026-01-02T00:00:00Z" },
      { from: "2026-01-02T00:00:00Z", to: "2026-01-01T00:00:00Z" },
      { from: "2025-01-01T00:00:00Z", to: "2026-01-03T00:00:00Z" },
    ])
      await expect(
        dispatchAiAdmin("aiAdmin.invocations.list", { page: 1, pageSize: 20, ...range }, handler),
      ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchAiAdmin("aiAdmin.usage.get", { from: "2026-01-01T00:00:00+08:00" }, handler),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("rejects arbitrary fields, unsafe identifiers and invalid pages", async () => {
    const handler = service();
    await expect(
      dispatchAiAdmin("aiAdmin.settings.get", { url: "/internal" }, handler),
    ).rejects.toMatchObject({ status: 400 });
    for (const url of [
      "http://example.com/image.png",
      "https://127.0.0.1/image.png",
      "https://192.168.1.2/image.png",
      "data:image/gif;base64,R0lGODlhAQABAIAAAAUEBA==",
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.playground.complete",
          {
            input: {
              mode: "complete",
              model: "auto",
              scene: "chat",
              requiredCapabilities: "text,vision",
              messages: [{ role: "User", parts: [{ type: "image", url }] }],
            },
          },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
    await dispatchAiAdmin(
      "aiAdmin.playground.complete",
      {
        input: {
          mode: "complete",
          model: "auto",
          scene: "chat",
          requiredCapabilities: "text,vision",
          messages: [
            { role: "User", parts: [{ type: "image", url: "data:image/png;base64,iVBORw0KGgo=" }] },
          ],
        },
      },
      handler,
    );
    await expect(
      dispatchAiAdmin("aiAdmin.jobs.get", { id: "../settings" }, handler),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchAiAdmin("aiAdmin.jobs.list", { page: 0, pageSize: 101 }, handler),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("validates nested completion and decimal cost payloads", async () => {
    const handler = service();
    await expect(
      dispatchAiAdmin(
        "aiAdmin.playground.complete",
        {
          input: {
            mode: "complete",
            model: "auto",
            scene: "chat",
            requiredCapabilities: "text",
            messages: [{ role: "User", parts: [{ type: "image", url: "javascript:alert(1)" }] }],
          },
        },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
    for (const maxOutputTokens of [0, 1.5, 1_000_001])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.playground.complete",
          {
            input: {
              maxOutputTokens,
              mode: "complete",
              model: "auto",
              scene: "chat",
              requiredCapabilities: "text",
              messages: [{ role: "User", parts: [{ type: "text", text: "hello" }] }],
            },
          },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
    await dispatchAiAdmin(
      "aiAdmin.playground.complete",
      {
        input: {
          maxOutputTokens: 512,
          mode: "complete",
          model: "auto",
          scene: "chat",
          requiredCapabilities: "text",
          thinkingEnabled: true,
          messages: [{ role: "User", parts: [{ type: "text", text: "hello" }] }],
        },
      },
      handler,
    );
    expect(handler.complete).toHaveBeenCalledWith(
      expect.objectContaining({ maxOutputTokens: 512, thinkingEnabled: true }),
    );
    await expect(
      dispatchAiAdmin(
        "aiAdmin.playground.complete",
        {
          input: {
            mode: "complete",
            model: "auto",
            scene: "chat",
            requiredCapabilities: "text",
            thinkingEnabled: "yes",
            messages: [{ role: "User", parts: [{ type: "text", text: "hello" }] }],
          },
        },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("validates dedicated translation requests", async () => {
    const handler = service();
    const request = {
      maxOutputTokens: 1024,
      mode: "complete" as const,
      model: "auto",
      scene: "ai.test.translation",
      requiredCapabilities: "Text, Translation",
      messages: [{ role: "User", parts: [{ type: "text", text: "你好，港口" }] }],
      translation: { sourceLanguage: null, targetLanguage: "en" },
    };
    await expect(
      dispatchAiAdmin("aiAdmin.playground.complete", { input: request }, handler),
    ).resolves.toBeUndefined();
    expect(handler.complete).toHaveBeenCalledWith(request);
    for (const invalidRequest of [
      { ...request, mode: "stream" },
      { ...request, thinkingEnabled: true },
      { ...request, maxOutputTokens: 3001 },
      { ...request, requiredCapabilities: "Text, Translation, Streaming" },
      { ...request, translation: { targetLanguage: "xx" } },
      { ...request, messages: [{ role: "System", parts: [{ type: "text", text: "translate" }] }] },
      {
        ...request,
        messages: [{ role: "User", parts: [{ type: "text", text: "x".repeat(4001) }] }],
      },
    ])
      await expect(
        dispatchAiAdmin("aiAdmin.playground.complete", { input: invalidRequest }, handler),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("client maps every operation to a fixed method", async () => {
    const call = vi.fn().mockResolvedValue({});
    const client = createAiAdminClient(call, () => () => undefined);
    await client.job(guid);
    await client.cancelStream();
    await client.providerSecretRecords();
    await client.mediaTest(guid);
    expect(call).toHaveBeenNthCalledWith(1, "aiAdmin.jobs.get", { id: guid });
    expect(call).toHaveBeenNthCalledWith(2, "aiAdmin.playground.cancelStream", {});
    expect(call).toHaveBeenNthCalledWith(3, "aiAdmin.settings.providerSecretRecords", {});
    expect(call).toHaveBeenNthCalledWith(4, "aiAdmin.playground.mediaTests.get", { id: guid });
  });
  it("validates media test requests before dispatch", async () => {
    const handler = service();
    await dispatchAiAdmin(
      "aiAdmin.playground.mediaTests.create",
      {
        input: {
          requestId: guid,
          kind: "image",
          scene: "ai.test.image",
          model: "auto",
          prompt: "港口夜景",
          size: "2048x1024",
          seed: -1,
          watermark: false,
        },
      },
      handler,
    );
    expect(handler.createMediaTest).toHaveBeenCalledWith(
      expect.objectContaining({ kind: "image", size: "2048x1024", seed: -1 }),
    );
    for (const input of [
      { kind: "image", size: "511x512" },
      { kind: "image", resolution: "720p" },
      { kind: "video", size: "1K" },
      { kind: "video", duration: 3 },
      { kind: "video", ratio: "2:1" },
      { kind: "video", prompt: "\u0000bad" },
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.playground.mediaTests.create",
          {
            input: {
              requestId: guid,
              scene: "ai.test.video",
              model: "auto",
              prompt: "测试",
              ...input,
            },
          },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("validates 3D media and embedding requests before dispatch", async () => {
    const handler = service();
    await dispatchAiAdmin(
      "aiAdmin.playground.mediaTests.create",
      {
        input: {
          requestId: guid,
          kind: "3d",
          scene: "ai.test.3d-generation",
          model: "auto",
          inputImageUrl: "https://media.example/input.png",
        },
      },
      handler,
    );
    expect(handler.createMediaTest).toHaveBeenCalledWith(
      expect.objectContaining({ kind: "3d", inputImageUrl: "https://media.example/input.png" }),
    );
    const dataUrl = `data:image/png;base64,${btoa("image")}`;
    await dispatchAiAdmin(
      "aiAdmin.playground.embeddings.create",
      {
        input: {
          requestId: guid,
          scene: "ai.test.embedding",
          model: "auto",
          dimensions: 1024,
          parts: [{ type: "image", dataUrl }],
        },
      },
      handler,
    );
    expect(handler.embedding).toHaveBeenCalledWith(
      expect.objectContaining({ dimensions: 1024, parts: [{ type: "image", dataUrl }] }),
    );
    await expect(
      dispatchAiAdmin(
        "aiAdmin.playground.embeddings.create",
        {
          input: {
            requestId: guid,
            scene: "ai.test.embedding",
            model: "auto",
            sparse: true,
            parts: [{ type: "image", dataUrl }],
          },
        },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("validates provider secret record references before dispatch", async () => {
    const handler = service();
    const provider = {
      allowInsecureHttp: false,
      baseUrl: "https://api.example",
      capabilities: "text",
      code: "example",
      enabled: true,
      maxDataImageBytes: 1024,
      protocol: "openai-compatible",
      timeoutSeconds: 30,
    } as const;
    for (const validReference of ["secrets/ai/example", "ai/openai", "openai", "服务/openai"]) {
      await dispatchAiAdmin(
        "aiAdmin.settings.update",
        {
          input: {
            version: "1",
            providers: [{ ...provider, secretReference: validReference }],
          },
        },
        handler,
      );
    }
    expect(handler.updateSettings).toHaveBeenCalledTimes(4);
    for (const secretReference of [
      "/other/ai",
      ".hidden",
      "secrets/../ai",
      "secrets//ai",
      "secrets/ai/",
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.settings.update",
          { input: { version: "1", providers: [{ ...provider, secretReference }] } },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("preserves precise token pricing decimals and rejects malformed pricing", async () => {
    const handler = service();
    const model = {
      id: "gpt",
      provider: "openai",
      upstreamModel: "gpt-5",
      capabilities: "text",
      enabled: true,
      maxConcurrent: 2,
      requestsPerMinute: 60,
    } as const;
    const tokenPricing = {
      currency: "USD",
      inputCacheHitPerMillion: "0.125000000000000001",
      inputCacheMissPerMillion: "1.250000000000000001",
      outputPerMillion: "10.000000000000000001",
      timeOfUse: {
        timeZone: "Asia/Shanghai",
        excludedDates: ["2026-10-01"],
        periods: [
          {
            id: "night",
            name: "夜间优惠",
            daysOfWeek: [1, 2, 3, 4, 5],
            startTime: "22:00",
            endTime: "06:00",
            prices: {
              inputCacheHitPerMillion: "0.062500000000000001",
              inputCacheMissPerMillion: "0.625000000000000001",
              outputPerMillion: "5.000000000000000001",
            },
          },
        ],
      },
    };
    await dispatchAiAdmin(
      "aiAdmin.settings.update",
      {
        input: {
          version: "1",
          models: [{ ...model, maxOutputTokenParameter: "max_tokens", tokenPricing }],
        },
      },
      handler,
    );
    expect(handler.updateSettings).toHaveBeenCalledWith({
      version: "1",
      models: [{ ...model, maxOutputTokenParameter: "max_tokens", tokenPricing }],
    });
    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        { input: { version: "1", models: [{ ...model, maxOutputTokenParameter: "max-output" }] } },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
    for (const invalidPricing of [
      { ...tokenPricing, outputPerMillion: -1 },
      { ...tokenPricing, inputCacheHitPerMillion: "1e-3" },
      { ...tokenPricing, extra: "not-allowed" },
      {
        ...tokenPricing,
        timeOfUse: {
          ...tokenPricing.timeOfUse,
          periods: [
            {
              ...tokenPricing.timeOfUse.periods[0]!,
              prices: { ...tokenPricing.timeOfUse.periods[0]!.prices, outputPerMillion: 5 },
            },
          ],
        },
      },
      {
        ...tokenPricing,
        timeOfUse: { ...tokenPricing.timeOfUse, timeZone: "Invalid/Zone" },
      },
      {
        ...tokenPricing,
        timeOfUse: {
          ...tokenPricing.timeOfUse,
          periods: [
            tokenPricing.timeOfUse.periods[0],
            { ...tokenPricing.timeOfUse.periods[0], id: "overlap", startTime: "23:00" },
          ],
        },
      },
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.settings.update",
          { input: { version: "1", models: [{ ...model, tokenPricing: invalidPricing }] } },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
    const adjacent = [
      {
        ...tokenPricing.timeOfUse.periods[0]!,
        id: "sunday-night",
        daysOfWeek: [7],
        startTime: "23:00",
        endTime: "00:00",
      },
      {
        ...tokenPricing.timeOfUse.periods[0]!,
        id: "monday-morning",
        daysOfWeek: [1],
        startTime: "00:00",
        endTime: "01:00",
      },
    ];
    for (const periods of [adjacent, [...adjacent].reverse()])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.settings.update",
          {
            input: {
              version: "1",
              models: [
                {
                  ...model,
                  tokenPricing: {
                    ...tokenPricing,
                    timeOfUse: { ...tokenPricing.timeOfUse, periods },
                  },
                },
              ],
            },
          },
          handler,
        ),
      ).resolves.toBeUndefined();
  });
  it("validates ordered input token pricing tiers", async () => {
    const handler = service();
    const prices = {
      inputCacheHitPerMillion: "0.1",
      inputCacheMissPerMillion: "1",
      outputPerMillion: "2",
    };
    const pricing = {
      currency: "CNY",
      ...prices,
      inputTiers: [
        { maxInputTokens: "32000", prices },
        { maxInputTokens: "128000", prices: { ...prices, outputPerMillion: "4" } },
      ],
    };
    const model = {
      id: "doubao",
      provider: "ark",
      upstreamModel: "doubao",
      capabilities: "text",
      enabled: true,
      maxConcurrent: 2,
      requestsPerMinute: 60,
      tokenPricing: pricing,
    };

    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        { input: { version: "1", models: [model] } },
        handler,
      ),
    ).resolves.toBeUndefined();
    for (const inputTiers of [
      [{ maxInputTokens: "0", prices }],
      [
        { maxInputTokens: "32000", prices },
        { maxInputTokens: "32000", prices },
      ],
      [{ maxInputTokens: "9223372036854775808", prices }],
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.settings.update",
          {
            input: {
              version: "1",
              models: [{ ...model, tokenPricing: { ...pricing, inputTiers } }],
            },
          },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        {
          input: {
            version: "1",
            models: [
              {
                ...model,
                tokenPricing: {
                  ...pricing,
                  timeOfUse: { timeZone: "UTC", excludedDates: [], periods: [] },
                },
              },
            ],
          },
        },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });
  });
  it("validates explicit embedding protocols and decimal pricing", async () => {
    const handler = service();
    const model = {
      id: "embedding",
      provider: "ark",
      upstreamModel: "doubao-embedding-text-240715",
      capabilities: "embedding",
      enabled: true,
      maxConcurrent: 2,
      requestsPerMinute: 60,
      embeddingProtocol: "ark-text",
      embeddingPricing: { currency: "CNY", textPerMillion: "0.5", imagePerMillion: "1.8" },
    } as const;
    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        { input: { version: "1", models: [model] } },
        handler,
      ),
    ).resolves.toBeUndefined();
    for (const candidate of [
      { ...model, embeddingProtocol: "guessed" },
      { ...model, embeddingPricing: { ...model.embeddingPricing, textPerMillion: 0.5 } },
      { ...model, embeddingPricing: { ...model.embeddingPricing, currency: "cny" } },
    ])
      await expect(
        dispatchAiAdmin(
          "aiAdmin.settings.update",
          { input: { version: "1", models: [candidate] } },
          handler,
        ),
      ).rejects.toMatchObject({ status: 400 });
  });
  it("subscribes before streaming and ignores events from stale request ids", async () => {
    let listener: ((event: DesktopAiStreamEvent) => void) | undefined;
    const unsubscribe = vi.fn();
    const call = vi.fn(async (_method: string, params: Record<string, unknown>) => {
      const requestId = String(params.requestId);
      listener?.({
        requestId: "257324193587204099",
        event: "textdelta",
        data: "stale",
        done: false,
      });
      listener?.({ requestId, event: "textdelta", data: "live", done: false });
    });
    const client = createAiAdminClient(call as never, (_name, receive) => {
      listener = receive as typeof listener;
      return unsubscribe;
    });
    const received: string[] = [];
    await client.stream(
      {
        mode: "stream",
        model: "gpt",
        scene: "chat",
        requiredCapabilities: "text",
        messages: [{ role: "User", parts: [{ type: "text", text: "hi" }] }],
      },
      (event) => received.push(event.data),
    );
    expect(received).toEqual(["live"]);
    expect(unsubscribe).toHaveBeenCalledOnce();
  });
  it("validates CLI settings, CLI discovery/extension methods and usage overview/quotas", async () => {
    const handler = service();
    const cliEngines = [
      { code: "agy" as const, displayName: "Antigravity CLI", enabled: true, executablePath: null },
      {
        code: "codex" as const,
        displayName: "Codex CLI",
        enabled: false,
        executablePath: "/usr/local/bin/codex",
      },
    ];
    await dispatchAiAdmin(
      "aiAdmin.settings.update",
      { input: { version: "3", cliEngines } },
      handler,
    );
    expect(handler.updateSettings).toHaveBeenCalledWith({ version: "3", cliEngines });
    await expect(
      dispatchAiAdmin(
        "aiAdmin.settings.update",
        {
          input: {
            version: "3",
            cliEngines: [{ code: "agy", enabled: true, executablePath: "relative/bin" }],
          },
        },
        handler,
      ),
    ).rejects.toMatchObject({ status: 400 });

    await dispatchAiAdmin("aiAdmin.usage.overview", {}, handler);
    expect(handler.usageOverview).toHaveBeenCalledOnce();

    await dispatchAiAdmin("aiAdmin.usage.cliQuotasGet", { engine: "agy", refresh: true }, handler);
    expect(handler.cliQuotas).toHaveBeenCalledWith({ engine: "agy", refresh: true });

    await dispatchAiAdmin("aiAdmin.cli.engines", { refresh: false }, handler);
    expect(handler.cliEngines).toHaveBeenCalledWith({ refresh: false });

    await dispatchAiAdmin("aiAdmin.cli.catalog", { engine: "codex", refresh: true }, handler);
    expect(handler.discoverCliEngine).toHaveBeenCalledWith("codex", { refresh: true });

    await dispatchAiAdmin("aiAdmin.cli.extensionsList", { engine: "agy", kind: "mcp" }, handler);
    expect(handler.cliExtensions).toHaveBeenCalledWith("agy", "mcp");

    const reviewId = "a".repeat(32);
    await dispatchAiAdmin(
      "aiAdmin.cli.changeExtension",
      {
        engine: "codex",
        kind: "plugin",
        input: { name: "github@openai", enabled: true, reviewId },
      },
      handler,
    );
    expect(handler.changeCliExtension).toHaveBeenCalledWith("codex", "plugin", {
      name: "github@openai",
      enabled: true,
      reviewId,
    });

    await dispatchAiAdmin(
      "aiAdmin.cli.extensionLifecycle",
      {
        engine: "agy",
        kind: "mcp",
        input: { name: "codegraph", operation: "install", reviewId: null },
      },
      handler,
    );
    expect(handler.cliExtensionLifecycle).toHaveBeenCalledWith("agy", "mcp", {
      name: "codegraph",
      operation: "install",
      reviewId: null,
    });
  });
});
