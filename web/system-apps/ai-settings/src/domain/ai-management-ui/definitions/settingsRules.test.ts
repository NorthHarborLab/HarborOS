import type { DesktopAiModel, DesktopAiProvider } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  capabilityTokens,
  createTokenPricingPeriod,
  displayedMaxOutputTokenParameter,
  mediaPricingKinds,
  modelsForSubmission,
  normalizePositiveInteger,
  normalizeTokenPrice,
  normalizeSecretRecords,
  parseExcludedDates,
  replaceSettingsRow,
  selectedProviderAfterFilter,
  tokenPricingForMode,
  tokenPricingWithInputTiers,
  validateModel,
  validateMediaPricing,
  validateEmbeddingPricing,
  validateProvider,
  validateTokenPricing,
  validateTokenInputTiers,
} from "./settingsRules";

it("normalizes the newly supported media, vector and translation capabilities", () => {
  expect(capabilityTokens("embedding, imagegeneration, threedgeneration, translation")).toEqual([
    "Embedding",
    "ImageGeneration",
    "ThreeDGeneration",
    "Translation",
  ]);
});

const model = (id: string, video = false): DesktopAiModel => ({
  capabilities: video ? "Video" : "Text",
  enabled: true,
  id,
  maxConcurrent: 2,
  pricing: video
    ? [
        {
          currency: "CNY",
          matchParameters: {},
          model: "upstream",
          unit: "video_seconds",
          unitPrice: "0.1",
          unitQuantity: "1",
        },
      ]
    : [],
  provider: "provider.one",
  requestsPerMinute: 60,
  upstreamModel: "upstream",
});

const provider = (secretReference: string | null): DesktopAiProvider => ({
  allowInsecureHttp: false,
  baseUrl: "https://api.example.com/v1",
  capabilities: "Text, Streaming",
  code: "provider.one",
  enabled: true,
  maxDataImageBytes: 1_500_000,
  protocol: "openai-compatible",
  secretReference,
  timeoutSeconds: 90,
});

it("validates dedicated speech resources and preserves voices without exposing quote edits", () => {
  const voiceProvider: DesktopAiProvider = {
    ...provider("secrets/ai/speech"),
    protocol: "volcengine-speech",
    baseUrl: "https://openspeech.bytedance.com/",
    capabilities: "SpeechSynthesis",
  };
  const speechModel: DesktopAiModel = {
    ...model("speech"),
    capabilities: "SpeechSynthesis",
    upstreamModel: "seed-tts-2.0",
    speech: {
      voices: [{ id: "voice", name: "音色" }],
      pricing: { currency: "CNY", perThousandCharacters: "0.000000000001" },
    },
  };
  expect(validateProvider(voiceProvider, true)).toEqual([]);
  expect(validateModel(speechModel, [voiceProvider])).toEqual([]);
  expect(
    validateProvider({ ...voiceProvider, baseUrl: "https://ark.cn-beijing.volces.com/" }),
  ).not.toEqual([]);
  expect(
    validateModel({ ...speechModel, capabilities: "Text, SpeechSynthesis" }, [voiceProvider]),
  ).not.toEqual([]);
  expect(validateModel({ ...speechModel, speech: { voices: [] } }, [voiceProvider])).not.toEqual(
    [],
  );
  const restricted = modelsForSubmission([speechModel], false)[0]!;
  expect(restricted.speech).toEqual({ voices: speechModel.speech!.voices });
  expect(speechModel.speech!.pricing?.perThousandCharacters).toBe("0.000000000001");
  const clear = {
    ...speechModel,
    speech: { voices: speechModel.speech!.voices, clearPricing: true },
  };
  expect(modelsForSubmission([clear], true)[0]!.speech?.clearPricing).toBe(true);
  expect(modelsForSubmission([clear], false)[0]!.speech).not.toHaveProperty("clearPricing");
});

it("preserves sibling rows when replacing a single model", () => {
  const first = model("primary.model");
  const second = model("fallback.model");
  const changed = { ...first, maxConcurrent: 8 };

  expect(replaceSettingsRow([first, second], changed, first.id)).toEqual([changed, second]);
});

it("reapplies a retained conflict draft onto the refreshed model array", () => {
  const original = model("primary.model");
  const concurrent = model("secondary.model");
  const retainedDraft = {
    ...original,
    requestsPerMinute: 120,
  };

  expect(replaceSettingsRow([original, concurrent], retainedDraft, original.id)).toEqual([
    retainedDraft,
    concurrent,
  ]);
});

it("rejects a retained conflict draft when the refreshed row was deleted", () => {
  const retainedDraft = model("primary.model");

  expect(() => replaceSettingsRow([], retainedDraft, retainedDraft.id)).toThrowError(
    "配置已被删除，请刷新后重试",
  );
});

it("omits pricing without field permission and for non-media models", () => {
  const text = model("text.model");
  text.pricing = model("unused", true).pricing;
  text.tokenPricing = {
    currency: "USD",
    inputCacheHitPerMillion: "0",
    inputCacheMissPerMillion: "1.25",
    outputPerMillion: "10.50",
  };
  const video = model("video.model", true);
  video.tokenPricing = { ...text.tokenPricing };
  const image = model("image.model");
  image.capabilities = "ImageGeneration";
  image.pricing = [
    {
      currency: "CNY",
      matchParameters: { size: "2K" },
      model: "image-upstream",
      unit: "requests",
      unitPrice: "0.25",
      unitQuantity: "1",
    },
  ];

  expect(
    modelsForSubmission([text, video], false).every(
      (item) => item.pricing === undefined && item.tokenPricing === undefined,
    ),
  ).toBe(true);
  expect(modelsForSubmission([text, video], true)[0]?.pricing).toBeUndefined();
  expect(modelsForSubmission([text, video], true)[0]?.tokenPricing).toEqual(text.tokenPricing);
  expect(modelsForSubmission([text, video], true)[1]?.pricing).toHaveLength(1);
  expect(modelsForSubmission([image], true)[0]?.pricing).toEqual(image.pricing);
});

it("maps image generation capability and validates media-specific pricing parameters", () => {
  expect(mediaPricingKinds("Text, ImageGeneration, Video")).toEqual(["image", "video"]);
  expect(
    validateMediaPricing(
      [
        {
          currency: "CNY",
          matchParameters: { size: "2K" },
          model: "doubao-seedream-5-0-260128",
          unit: "requests",
          unitPrice: "0.25",
          unitQuantity: "1",
        },
        {
          currency: "CNY",
          matchParameters: { duration: "5", ratio: "16:9", resolution: "720p" },
          model: "doubao-seedance-2-5-pro",
          unit: "output_tokens",
          unitPrice: "70",
          unitQuantity: "1000000",
        },
      ],
      ["image", "video"],
    ),
  ).toEqual([]);
  expect(
    validateMediaPricing(
      [
        {
          currency: "CNY",
          matchParameters: { resolution: "2K" },
          model: "image",
          unit: "output_tokens",
          unitPrice: "1",
          unitQuantity: "1",
        },
      ],
      ["image"],
    ),
  ).toEqual(
    expect.arrayContaining([
      "第 1 条费率的计量单位与模型能力不匹配",
      "第 1 条费率的 resolution 无效",
    ]),
  );
});

it("preserves the output token parameter while omitting unauthorized pricing", () => {
  const configured = model("deepseek.model");
  configured.maxOutputTokenParameter = "max_tokens";
  configured.tokenPricing = {
    currency: "CNY",
    inputCacheHitPerMillion: "0",
    inputCacheMissPerMillion: "1",
    outputPerMillion: "2",
  };

  const submitted = modelsForSubmission([configured], false)[0];

  expect(submitted?.maxOutputTokenParameter).toBe("max_tokens");
  expect(submitted?.tokenPricing).toBeUndefined();
  expect(displayedMaxOutputTokenParameter(null)).toBe("max_completion_tokens");
});

it("preserves embedding protocol for vector models and removes it from other models", () => {
  const vector = model("embedding.model");
  vector.capabilities = "Embedding";
  vector.embeddingPricing = {
    currency: "CNY",
    imagePerMillion: "2.5",
    textPerMillion: "0",
  };
  vector.embeddingProtocol = "ark-text";
  const text = model("text.model");
  text.embeddingPricing = { ...vector.embeddingPricing };
  text.embeddingProtocol = "ark-multimodal";

  expect(modelsForSubmission([vector], true)[0]?.embeddingProtocol).toBe("ark-text");
  expect(modelsForSubmission([vector], true)[0]?.embeddingPricing).toEqual(vector.embeddingPricing);
  expect(modelsForSubmission([text], true)[0]?.embeddingProtocol).toBeUndefined();
  expect(modelsForSubmission([text], true)[0]?.embeddingPricing).toBeUndefined();
  expect(modelsForSubmission([vector], false)[0]?.embeddingPricing).toBeUndefined();
});

it("validates embedding prices as exact decimal strings and accepts zero", () => {
  expect(
    validateEmbeddingPricing({
      currency: "CNY",
      imagePerMillion: "1.25",
      textPerMillion: "0",
    }),
  ).toEqual([]);
  expect(
    validateEmbeddingPricing({
      currency: "cny",
      imagePerMillion: "1000000000000.1",
      textPerMillion: "01",
    }),
  ).toEqual([
    "向量价格币种须为三位大写代码",
    "向量价格须为 0 至 1000000000000，且最多保留 12 位小数",
  ]);
});

it("accepts zero token prices and rejects partial or non-canonical decimals", () => {
  expect(
    validateTokenPricing({
      currency: "USD",
      inputCacheHitPerMillion: "0",
      inputCacheMissPerMillion: "1.25",
      outputPerMillion: "10.50",
    }),
  ).toEqual([]);
  expect(
    validateTokenPricing({
      currency: "usd",
      inputCacheHitPerMillion: "01.20",
      inputCacheMissPerMillion: "",
      outputPerMillion: "1e-3",
    }),
  ).toEqual([
    "Token 价格币种须为三位大写代码",
    "Token 默认价格须为 0 至 1000000000000，且最多保留 12 位小数",
  ]);
});

it("enforces the backend token price range and decimal scale without floating point math", () => {
  expect(
    validateTokenPricing({
      currency: "JPY",
      inputCacheHitPerMillion: "1000000000000.000000000000",
      inputCacheMissPerMillion: "0.000000000001",
      outputPerMillion: "999999999999.999999999999",
    }),
  ).toEqual([]);
  expect(
    validateTokenPricing({
      currency: "JPY",
      inputCacheHitPerMillion: "1000000000000.1",
      inputCacheMissPerMillion: "0.0000000000001",
      outputPerMillion: "10000000000000",
    }),
  ).toContain("Token 默认价格须为 0 至 1000000000000，且最多保留 12 位小数");
});

it("validates manual schedules, dates, time zones and period prices", () => {
  expect(
    validateTokenPricing({
      currency: "USD",
      inputCacheHitPerMillion: "0",
      inputCacheMissPerMillion: "2",
      outputPerMillion: "3",
      timeOfUse: {
        excludedDates: ["2026-10-01"],
        periods: [
          {
            daysOfWeek: [1, 2, 3, 4, 5],
            endTime: "18:00",
            id: "weekday-peak",
            name: "工作日高峰",
            prices: {
              inputCacheHitPerMillion: "0",
              inputCacheMissPerMillion: "1",
              outputPerMillion: "1.5",
            },
            startTime: "09:00",
          },
        ],
        timeZone: "Asia/Shanghai",
      },
    }),
  ).toEqual([]);
  const invalid = validateTokenPricing({
    currency: "USD",
    inputCacheHitPerMillion: "0",
    inputCacheMissPerMillion: "2",
    outputPerMillion: "3",
    timeOfUse: {
      excludedDates: ["2026-02-30", "2026-02-30"],
      periods: [
        {
          daysOfWeek: [],
          endTime: "09:00",
          id: "Invalid ID",
          name: "",
          prices: {
            inputCacheHitPerMillion: "",
            inputCacheMissPerMillion: "1",
            outputPerMillion: "1.0000000000001",
          },
          startTime: "09:00",
        },
      ],
      timeZone: "China Standard Time",
    },
  });
  expect(invalid).toEqual(
    expect.arrayContaining([
      "计价时区须为 UTC 或有效的 IANA 时区",
      "排除日期须为有效的 YYYY-MM-DD 日期",
      "排除日期不能重复",
      "第 1 个时段的内部 ID 无效或重复",
      "第 1 个时段名称须为 1 到 80 个字符",
      "第 1 个时段须选择有效且不重复的星期",
      "第 1 个时段的开始和结束时间不能相同",
      "第 1 个时段价格须为 0 至 1000000000000，且最多保留 12 位小数",
    ]),
  );
});

it("rejects weekly overlaps including Sunday crossings while allowing adjacent boundaries", () => {
  const pricing = {
    currency: "USD",
    inputCacheHitPerMillion: "1",
    inputCacheMissPerMillion: "2",
    outputPerMillion: "3",
    timeOfUse: {
      excludedDates: [],
      periods: [
        {
          daysOfWeek: [7],
          endTime: "01:00",
          id: "sunday-night",
          name: "周日跨夜",
          prices: {
            inputCacheHitPerMillion: "1",
            inputCacheMissPerMillion: "2",
            outputPerMillion: "3",
          },
          startTime: "23:00",
        },
        {
          daysOfWeek: [1],
          endTime: "02:00",
          id: "monday-early",
          name: "周一凌晨",
          prices: {
            inputCacheHitPerMillion: "1",
            inputCacheMissPerMillion: "2",
            outputPerMillion: "3",
          },
          startTime: "00:30",
        },
      ],
      timeZone: "UTC",
    },
  };
  expect(validateTokenPricing(pricing)).toContain("时段规则在一周内不能重叠，相邻时段可以首尾衔接");

  pricing.timeOfUse.periods[0]!.endTime = "00:00";
  pricing.timeOfUse.periods[1]!.startTime = "00:00";
  expect(validateTokenPricing(pricing)).toEqual([]);
});

it("normalizes token price spelling without turning an empty price into zero", () => {
  expect(normalizeTokenPrice("")).toBe("");
  expect(normalizeTokenPrice("   ")).toBe("");
  expect(normalizeTokenPrice(".")).toBe(".");
  expect(normalizeTokenPrice(".5")).toBe("0.5");
  expect(normalizeTokenPrice("000.50")).toBe("0.50");
});

it("switches pricing modes without inventing schedule prices and keeps stable generated IDs", () => {
  const fixed = {
    currency: "USD",
    inputCacheHitPerMillion: "0.5",
    inputCacheMissPerMillion: "2",
    outputPerMillion: "3",
  };
  const scheduled = tokenPricingForMode(fixed, "scheduled");

  expect(scheduled).toEqual({
    ...fixed,
    inputTiers: null,
    timeOfUse: {
      excludedDates: [],
      periods: [createTokenPricingPeriod([])],
      timeZone: "UTC",
    },
  });
  expect(createTokenPricingPeriod(["period-1", "period-3"]).id).toBe("period-2");
  expect(tokenPricingForMode(scheduled, "fixed")).toEqual({
    ...scheduled,
    inputTiers: null,
    timeOfUse: null,
  });
});

it("validates strictly increasing input token tiers without numeric precision loss", () => {
  const tiers = [
    {
      maxInputTokens: "32000",
      prices: {
        inputCacheHitPerMillion: "0",
        inputCacheMissPerMillion: "1.25",
        outputPerMillion: "2.5",
      },
    },
    {
      maxInputTokens: "9223372036854775807",
      prices: {
        inputCacheHitPerMillion: "0.5",
        inputCacheMissPerMillion: "2",
        outputPerMillion: "3",
      },
    },
  ];
  expect(validateTokenInputTiers(tiers)).toEqual([]);
  expect(
    validateTokenInputTiers([{ ...tiers[0]! }, { ...tiers[1]!, maxInputTokens: "32000" }]),
  ).toContain("输入长度阶梯上界须严格递增");
  expect(
    validateTokenInputTiers([{ ...tiers[1]!, maxInputTokens: "9223372036854775808" }]),
  ).toContain("第 1 个输入长度阶梯上界须为 1 至 9223372036854775807 的规范正整数");
  expect(validateTokenInputTiers([{ ...tiers[0]!, maxInputTokens: "032000" }])).toContain(
    "第 1 个输入长度阶梯上界须为 1 至 9223372036854775807 的规范正整数",
  );
  expect(normalizePositiveInteger("00032000")).toBe("32000");
  expect(normalizePositiveInteger("")).toBe("");
});

it("switches to tier pricing with a compatible first-tier snapshot and keeps modes exclusive", () => {
  const fixed = {
    currency: "CNY",
    inputCacheHitPerMillion: "0.1",
    inputCacheMissPerMillion: "1",
    outputPerMillion: "2",
  };
  const tiered = tokenPricingForMode(fixed, "tiered");
  expect(tiered.inputTiers).toEqual([
    {
      maxInputTokens: "",
      prices: {
        inputCacheHitPerMillion: "0.1",
        inputCacheMissPerMillion: "1",
        outputPerMillion: "2",
      },
    },
  ]);
  const updated = tokenPricingWithInputTiers(tiered, [
    {
      maxInputTokens: "32000",
      prices: {
        inputCacheHitPerMillion: "0.2",
        inputCacheMissPerMillion: "1.5",
        outputPerMillion: "2.5",
      },
    },
  ]);
  expect(updated).toMatchObject({
    inputCacheHitPerMillion: "0.2",
    inputCacheMissPerMillion: "1.5",
    outputPerMillion: "2.5",
    timeOfUse: null,
  });
  expect(
    validateTokenPricing({
      ...updated,
      timeOfUse: { excludedDates: [], periods: [], timeZone: "UTC" },
    }),
  ).toContain("Token 价格不能同时配置时段与输入长度阶梯");
});

it("parses excluded dates from lines and commas without duplicating entries", () => {
  expect(parseExcludedDates("2026-10-01\n2026-10-02, 2026-10-01，2026-10-03")).toEqual([
    "2026-10-01",
    "2026-10-02",
    "2026-10-03",
  ]);
});

it("keeps provider capabilities out of provider and model validation", () => {
  const providerWithoutCapabilities = provider("secrets/ai/main");
  providerWithoutCapabilities.capabilities = "";
  const video = model("video.model", true);

  expect(validateProvider(providerWithoutCapabilities, true)).toEqual([]);
  expect(validateModel(video, [providerWithoutCapabilities])).toEqual([]);
});

it("rejects fractional and non-finite per-identity limits", () => {
  const provider = {
    allowInsecureHttp: false,
    baseUrl: "https://api.openai.com/v1",
    capabilities: "Text",
    code: "provider.one",
    enabled: true,
    maxDataImageBytes: 1_500_000,
    protocol: "openai-compatible" as const,
    timeoutSeconds: 90,
  };
  const draft = model("text.model");
  draft.maxConcurrent = 1.5;
  draft.requestsPerMinute = Number.NaN;

  expect(validateModel(draft, [provider])).toEqual(
    expect.arrayContaining(["最大并发须在 1 到 1000 之间", "每分钟请求须在 1 到 100000 之间"]),
  );
});

it("moves provider selection into filtered results and clears it when no provider matches", () => {
  expect(selectedProviderAfterFilter([{ code: "ark" }, { code: "openai" }], "dashscope")).toBe(
    "ark",
  );
  expect(selectedProviderAfterFilter([], "openai")).toBe("");
});

it("requires a managed secret record only when creating a provider", () => {
  expect(validateProvider(provider(null), true)).toContain("请选择包含供应商 API Key 的密钥记录");
  expect(validateProvider(provider(null), false)).not.toContain(
    "请选择包含供应商 API Key 的密钥记录",
  );
  expect(validateProvider(provider("secrets/ai/main"), true)).not.toContain(
    "请选择包含供应商 API Key 的密钥记录",
  );
});

it("normalizes the managed secret directory without inventing invalid paths", () => {
  expect(
    normalizeSecretRecords([
      "secrets/ai/secondary",
      "openai",
      "ai/main",
      "ai/main",
      "服务/openai",
      "/leading/slash",
      "trailing/slash/",
      "secrets/../escape",
      "ai key",
      "",
    ]),
  ).toEqual(["ai/main", "openai", "secrets/ai/secondary", "服务/openai"]);
});
