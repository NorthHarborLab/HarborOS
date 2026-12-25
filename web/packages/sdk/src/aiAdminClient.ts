import type {
  DesktopAiAdminMethod,
  DesktopAiClient,
  DesktopAiStreamEvent,
} from "@desktop/contracts";

let sdkLastMs = 0n;
let sdkSeq = 0n;
const sdkWorkerBytes = new Uint8Array(2);
if (typeof globalThis.crypto?.getRandomValues === "function") {
  globalThis.crypto.getRandomValues(sdkWorkerBytes);
}
const sdkWorker = BigInt((sdkWorkerBytes[0]! << 8) | sdkWorkerBytes[1]!) & 0x3ffn;
function createRequestId(): string {
  let ms = BigInt(Date.now());
  if (ms < sdkLastMs) ms = sdkLastMs;
  if (ms === sdkLastMs) {
    sdkSeq = (sdkSeq + 1n) & 0xfffn;
    if (sdkSeq === 0n) ms += 1n;
  } else {
    sdkSeq = 0n;
  }
  sdkLastMs = ms;
  return (((ms - 1735689600000n) << 22n) | (sdkWorker << 12n) | sdkSeq).toString(10);
}

export function createAiAdminClient(
  call: <T>(method: DesktopAiAdminMethod, params: object, timeoutMs?: number) => Promise<T>,
  subscribe: <T>(eventName: "ai-stream", listener: (payload: T) => void) => () => void,
): DesktopAiClient {
  return {
    providerSecretRecords: () => call("aiAdmin.settings.providerSecretRecords", {}),
    settings: () => call("aiAdmin.settings.get", {}),
    settingsEditAccess: () => call("aiAdmin.settings.editAccess", {}),
    updateSettings: (input) => call("aiAdmin.settings.update", { input }),
    models: () => call("aiAdmin.models.list", {}),
    complete: (input) => call("aiAdmin.playground.complete", { input }, 600_000),
    async stream(input, onEvent) {
      const activeRequestId = createRequestId();
      const unsubscribe = subscribe<DesktopAiStreamEvent>("ai-stream", (event) => {
        if (event.requestId === activeRequestId) onEvent(event);
      });
      try {
        await call("aiAdmin.playground.stream", { input, requestId: activeRequestId }, 600_000);
      } finally {
        unsubscribe();
      }
    },
    cancelStream: () => call("aiAdmin.playground.cancelStream", {}),
    embedding: (input) => call("aiAdmin.playground.embeddings.create", { input }, 600_000),
    createMediaTest: (input) => call("aiAdmin.playground.mediaTests.create", { input }),
    mediaTest: (id) => call("aiAdmin.playground.mediaTests.get", { id }),
    mediaTestContent: (id, index) =>
      call("aiAdmin.playground.mediaTests.content", { id, index }, 120_000),
    createJob: (input) => call("aiAdmin.jobs.create", { input }),
    jobs: (query) => call("aiAdmin.jobs.list", { ...query }),
    job: (id) => call("aiAdmin.jobs.get", { id }),
    cancelJob: (id) => call("aiAdmin.jobs.cancel", { id }),
    invocations: (query) => call("aiAdmin.invocations.list", { ...query }),
    usage: (query) => call("aiAdmin.usage.get", { ...query }),
    usageOverview: () => call("aiAdmin.usage.overview", {}),
    cliQuotas: (options) =>
      call(
        "aiAdmin.usage.cliQuotasGet",
        {
          ...(options?.engine === undefined ? {} : { engine: options.engine }),
          ...(options?.refresh === undefined ? {} : { refresh: options.refresh }),
        },
        65_000,
      ),
    cliEngines: (options) =>
      call(
        "aiAdmin.cli.engines",
        options?.refresh === undefined ? {} : { refresh: options.refresh },
        65_000,
      ),
    discoverCliEngine: (engine, options) =>
      call(
        "aiAdmin.cli.catalog",
        options?.refresh === undefined ? { engine } : { engine, refresh: options.refresh },
        65_000,
      ),
    cliExtensions: (engine, kind) => call("aiAdmin.cli.extensionsList", { engine, kind }, 65_000),
    changeCliExtension: (engine, kind, input) =>
      call("aiAdmin.cli.changeExtension", { engine, kind, input }, 105_000),
    cliExtensionLifecycle: (engine, kind, input) =>
      call("aiAdmin.cli.extensionLifecycle", { engine, kind, input }, 150_000),
  };
}
