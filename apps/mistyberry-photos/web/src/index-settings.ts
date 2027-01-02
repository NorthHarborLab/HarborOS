import { computed, reactive, ref, type Ref } from "vue";

export const concurrencyOptions = [1, 2, 3, 4];
export const initialSettings = {
  flags: 0,
  paused: false,
  quota: 2048,
  concurrency: 2,
  scanConcurrency: 2,
  bytes: 0,
  pending: 0,
  failed: 0,
  total: 0,
  privacyTotal: 0,
  privacyPending: 0,
  privacyReview: 0,
  thumbTotal: 0,
  ocrTotal: 0,
  thumbs: 0,
  classified: 0,
  details: 0,
  semantic: 0,
  semanticTotal: 0,
  cached: 0,
  waiting: 0,
  ocr: 0,
};

type IndexSettings = typeof initialSettings;
const isQuota = (value: number) => Number.isInteger(value) && value >= 16 && value <= 65536;
const hasValidLimits = ({
  concurrency,
  scanConcurrency,
}: Pick<IndexSettings, "concurrency" | "scanConcurrency">) =>
  concurrencyOptions.includes(concurrency) && concurrencyOptions.includes(scanConcurrency);

function isRecord(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function isSettings(value: unknown): value is IndexSettings {
  if (!isRecord(value)) return false;
  return Object.entries(initialSettings).every(([key, fallback]) => {
    const entry = value[key];
    return typeof fallback === "boolean"
      ? typeof entry === "boolean"
      : typeof entry === "number" && Number.isSafeInteger(entry) && entry >= 0;
  });
}

export function parseIndexSettings(body: string): IndexSettings {
  const value: unknown = JSON.parse(body);
  if (!isSettings(value) || !isQuota(value.quota) || !hasValidLimits(value))
    throw new Error("invalid_settings");
  return value;
}

// 按已保存的分析选项显示进度。分类、拍摄信息和文字识别只统计通过隐私检查的照片。
export function indexStages(s: IndexSettings) {
  return (
    [
      {
        key: "privacy",
        done: s.privacyTotal - s.privacyPending,
        total: s.privacyTotal,
        show: s.privacyTotal > 0,
      },
      { key: "thumbs", done: s.thumbs, total: s.thumbTotal, show: true },
      { key: "classified", done: s.classified, total: s.ocrTotal, show: !!(s.flags & 14) },
      { key: "details", done: s.details, total: s.ocrTotal, show: !!(s.flags & 48) },
      { key: "semantic", done: s.semantic, total: s.semanticTotal, show: s.semanticTotal > 0 },
      { key: "ocr", done: s.ocr, total: s.ocrTotal, show: !!(s.flags & 64) },
    ] as const
  ).filter((stage) => stage.show);
}

// 进度轮询和暂停共用服务端状态，待保存的配置单独保留。
export function useIndexDraft(state: Ref<IndexSettings>) {
  const lastRead = ref(0);
  const draft = reactive({
    flags: 0,
    quota: initialSettings.quota,
    concurrency: initialSettings.concurrency,
    scanConcurrency: initialSettings.scanConcurrency,
    reset: false,
    retry: false,
  });
  const edits = computed(() => {
    const { flags, quota, concurrency, scanConcurrency, reset, retry } = draft;
    const current = state.value;
    // 单独调节并发时只写入有改动的上限，避免触发缓存和分类维护。
    return {
      ...(reset || retry || flags !== current.flags || quota !== current.quota
        ? { flags, quota, reset, retry }
        : {}),
      ...(concurrency !== current.concurrency ? { concurrency } : {}),
      ...(scanConcurrency !== current.scanConcurrency ? { scanConcurrency } : {}),
    };
  });
  const dirty = computed(() => Object.keys(edits.value).length > 0);
  const validQuota = computed(() => isQuota(draft.quota));
  const valid = computed(() => validQuota.value && hasValidLimits(draft));

  function receive(data: IndexSettings, initialize = false) {
    // 其他窗口可编辑未改动的字段。分类按位合并，避免保存时误关其他分类。
    const editedFlags = initialize ? 0 : draft.flags ^ state.value.flags;
    draft.flags = (draft.flags & editedFlags) | (data.flags & ~editedFlags);
    for (const key of ["quota", "concurrency", "scanConcurrency"] as const) {
      if (initialize || draft[key] === state.value[key]) draft[key] = data[key];
    }
    if (initialize) draft.reset = draft.retry = false;
    state.value = data;
    lastRead.value = Date.now();
  }

  function changes(pauseOnly: boolean) {
    return pauseOnly ? { paused: !state.value.paused } : edits.value;
  }
  return { draft, dirty, valid, validQuota, receive, changes, lastRead };
}

// 诊断信息来自本次服务进程。白名单确保未知字段不会进入界面或保存请求。
export function pipelineStats(settings: unknown) {
  if (!isRecord(settings) || !isRecord(settings.pipeline)) return;
  const source = settings.pipeline;
  const count = (entry: unknown, key: string) => {
    const value = isRecord(entry) ? entry[key] : undefined;
    return typeof value === "number" && Number.isFinite(value) && value >= 0 ? value : 0;
  };
  const permit = source.permitPause;
  const stats = (key: string) => {
    const row = source[key];
    const attempts = count(row, "attempts");
    return {
      attempts,
      averageMs: attempts ? Math.round(count(row, "workMs") / attempts) : 0,
      committed: count(row, "committed"),
      cancelled: count(row, "cancelled"),
      starts: count(row, "modelStarts"),
      reused: count(row, "modelReuses"),
    };
  };
  return {
    blocked: isRecord(permit) && permit.active === true,
    pauses: count(permit, "count"),
    seconds: Math.round(count(permit, "ms") / 1000),
    stage: {
      privacy: stats("privacy"),
      thumbs: stats("thumbnail"),
      classified: stats("classification"),
      details: stats("details"),
      semantic: stats("semantic"),
      ocr: stats("ocr"),
    },
  };
}
