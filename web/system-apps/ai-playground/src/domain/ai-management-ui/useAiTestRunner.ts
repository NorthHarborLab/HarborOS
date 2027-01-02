import type {
  DesktopAiCompletion,
  DesktopAiMediaTestResult,
  DesktopAiOption,
} from "@mistyberry/desktop-sdk";
import { createClientId } from "./clientId";
import { computed, onBeforeUnmount, reactive, ref } from "vue";
import { connectAi, errorMessage } from "./api";
import { contextTurns, currentMessageParts } from "./definitions/conversation";
import {
  createStoredConversation,
  restoreConversationTurns,
  type ConversationHistorySummary,
} from "./definitions/conversationHistory";
import { buildEmbeddingRequest } from "./definitions/embeddingRequest";
import {
  buildMediaTestRequest,
  mediaTestKind,
  mediaTestTerminal,
} from "./definitions/mediaRequest";
import type { MediaContent } from "./definitions/mediaContent";
import {
  embeddingCatalog,
  embeddingProtocol,
  modelCatalog,
  selectedCatalogModel,
  supportsThinking,
} from "./definitions/modelCatalog";
import { applyStreamEvent, runningResult, type AiTestRunResult } from "./definitions/streamResult";
import { buildTestRequest, configurationIssues } from "./definitions/testRequest";
import {
  AI_TEST_DEFINITIONS,
  cloneConfiguration,
  defaultConfiguration,
  isEmbeddingKind,
  isMediaKind,
  testDefinition,
  type AiTestConfiguration,
  type AiTestKind,
  type AiTestTurn,
} from "./definitions/testTypes";
import type { UploadedImage } from "./definitions/testTypes";
import { useConversationHistory } from "./useConversationHistory";

export function useAiTestRunner() {
  const client = connectAi();
  const history = useConversationHistory(client.storage);
  const ready = ref(false);
  const loadingCatalog = ref(false);
  const running = ref(false);
  const canInvokeChat = ref(false);
  const canCreateMedia = ref(false);
  const canInvokeEmbedding = ref(false);
  const canReadMedia = ref(false);
  const error = ref("");
  const models = ref<DesktopAiOption[]>([]);
  const selectedKind = ref<AiTestKind>("text");
  const composer = ref("");
  const turns = ref<AiTestTurn[]>([]);
  const conversationId = ref<string>(createClientId());
  const conversationCreatedAt = ref(new Date().toISOString());
  const currentHistory = ref<ConversationHistorySummary>();
  const configurations = reactive<Record<AiTestKind, AiTestConfiguration>>({
    "3d-generation": defaultConfiguration(),
    embedding: defaultConfiguration(),
    "image-generation": defaultConfiguration(),
    text: defaultConfiguration(),
    translation: defaultConfiguration("translation"),
    "video-generation": defaultConfiguration(),
    vision: defaultConfiguration(),
  });
  let runGeneration = 0;
  let turnSequence = 0;
  let cancellationRequested = false;
  let historyWrites = Promise.resolve();
  let historySaveTimer: ReturnType<typeof setTimeout> | undefined;
  const historyLocations = new Map<string, ConversationHistorySummary>();

  const definition = computed(() => testDefinition(selectedKind.value));
  const configuration = computed(() => configurations[selectedKind.value]);
  const mediaMode = computed(() => isMediaKind(selectedKind.value));
  const embeddingMode = computed(() => isEmbeddingKind(selectedKind.value));
  const canInvoke = computed(() => {
    if (mediaMode.value) return canCreateMedia.value && canReadMedia.value;
    if (embeddingMode.value) return canInvokeEmbedding.value;
    return canInvokeChat.value;
  });
  const baseCatalog = computed(() => {
    const result = modelCatalog(definition.value, configuration.value.transport, models.value);
    return embeddingMode.value
      ? embeddingCatalog(result, configuration.value.embeddingInputType)
      : result;
  });
  const catalog = computed(() => {
    const result = modelCatalog(
      definition.value,
      configuration.value.transport,
      models.value,
      configuration.value.thinkingEnabled,
    );
    return embeddingMode.value
      ? embeddingCatalog(result, configuration.value.embeddingInputType)
      : result;
  });
  const candidateCounts = computed(() => {
    const counts = {} as Record<AiTestKind, number>;
    for (const item of AI_TEST_DEFINITIONS) {
      counts[item.id] = modelCatalog(item, "complete", models.value).candidates.length;
    }
    return counts;
  });
  const selectedEmbeddingProtocol = computed(() =>
    embeddingProtocol(selectedCatalogModel(catalog.value, configuration.value.model)),
  );
  const thinkingAvailable = computed(() => {
    if (configuration.value.model === "auto")
      return baseCatalog.value.candidates.some(supportsThinking);
    return supportsThinking(
      baseCatalog.value.candidates.find((model) => model.id === configuration.value.model),
    );
  });
  const issues = computed(() => {
    if (running.value) return [];
    return configurationIssues(
      configuration.value,
      definition.value,
      catalog.value,
      composer.value,
      turns.value,
    );
  });
  const canRun = computed(
    () =>
      ready.value &&
      canInvoke.value &&
      !loadingCatalog.value &&
      !running.value &&
      !issues.value.length,
  );
  const canStop = computed(
    () => running.value && !mediaMode.value && configuration.value.transport === "stream",
  );
  const canRestoreMedia = computed(() => ready.value && canReadMedia.value && !running.value);
  const navigationLocked = computed(() => running.value && !mediaMode.value);
  const contextTurnCount = computed(() => contextTurns(turns.value).length);

  async function initialize(): Promise<void> {
    try {
      await client.initialize();
      [canInvokeChat.value, canCreateMedia.value, canReadMedia.value, canInvokeEmbedding.value] =
        await Promise.all([
          client.permissions.can("ai.invocation", "invoke"),
          client.permissions.can("ai.media-test", "create"),
          client.permissions.can("ai.media-test", "read"),
          client.permissions.can("ai.embedding", "invoke"),
        ]);
      const catalogLoad = refreshCatalog();
      await history.refresh().catch(() => undefined);
      await catalogLoad;
    } catch (reason) {
      error.value = errorMessage(reason);
    } finally {
      ready.value = true;
    }
  }

  async function refreshCatalog(): Promise<void> {
    if (running.value) return;
    loadingCatalog.value = true;
    error.value = "";
    try {
      const modelResult = await client.aiAdmin.models();
      models.value = modelResult.items;
    } catch (reason) {
      models.value = [];
      error.value = errorMessage(reason);
      throw reason;
    } finally {
      loadingCatalog.value = false;
    }
  }

  function selectKind(kind: AiTestKind): void {
    if (selectedKind.value === kind || !testDefinition(kind).enabled) return;
    if (running.value && !mediaMode.value) return;
    if (running.value) detachActiveMediaRun();
    queueHistorySave();
    selectedKind.value = kind;
    startConversation();
  }

  function updateConfiguration(value: AiTestConfiguration): void {
    if (running.value) return;
    configurations[selectedKind.value] = cloneConfiguration(value);
    error.value = "";
    scheduleHistorySave();
  }

  function resetConfiguration(): void {
    if (running.value) return;
    configurations[selectedKind.value] = defaultConfiguration(selectedKind.value);
    error.value = "";
    scheduleHistorySave();
  }

  function newChat(): void {
    if (running.value) return;
    queueHistorySave();
    startConversation();
  }

  function startConversation(): void {
    clearTimeout(historySaveTimer);
    historySaveTimer = undefined;
    turns.value = [];
    composer.value = "";
    error.value = "";
    conversationId.value = createClientId();
    conversationCreatedAt.value = new Date().toISOString();
    currentHistory.value = undefined;
  }

  function attachComposerImage(image: UploadedImage | undefined): void {
    if (running.value) return;
    if (image && selectedKind.value !== "vision") {
      const previous = configuration.value;
      configurations.vision = {
        ...configurations.vision,
        contextEnabled: previous.contextEnabled,
        maxOutputTokens: previous.maxOutputTokens,
        system: previous.system,
        transport: previous.transport,
      };
      selectedKind.value = "vision";
    }
    configurations.vision = {
      ...configurations.vision,
      imageSource: "upload",
      uploadedImage: image,
    };
    error.value = "";
    scheduleHistorySave();
  }

  function updateComposer(value: string): void {
    if (running.value) return;
    composer.value = value;
    scheduleHistorySave();
  }

  async function run(): Promise<void> {
    if (!canRun.value) {
      error.value = !canInvoke.value
        ? mediaMode.value
          ? "当前账号需要媒体测试的创建与查看权限"
          : embeddingMode.value
            ? "当前账号没有执行向量测试的权限"
            : "当前账号没有执行 AI 测试的权限"
        : (issues.value[0] ?? "测试配置不可用");
      return;
    }
    clearTimeout(historySaveTimer);
    historySaveTimer = undefined;
    const generation = ++runGeneration;
    const configurationSnapshot = cloneConfiguration(configuration.value);
    const definitionSnapshot = definition.value;
    const history = [...turns.value];
    const prompt = composer.value.trim();
    const result = reactive(runningResult(configurationSnapshot.thinkingEnabled));
    const turn = reactive<AiTestTurn>({
      id: `turn-${Date.now()}-${++turnSequence}`,
      imageLabel:
        definitionSnapshot.id === "3d-generation"
          ? configurationSnapshot.mediaInputImageUrl.trim()
          : definitionSnapshot.id === "embedding" &&
              configurationSnapshot.embeddingInputType === "image"
            ? configurationSnapshot.uploadedImage?.name
            : imageLabel(configurationSnapshot, definitionSnapshot.id),
      imagePreview:
        definitionSnapshot.id === "3d-generation"
          ? configurationSnapshot.mediaInputImageUrl.trim()
          : definitionSnapshot.id === "embedding" &&
              configurationSnapshot.embeddingInputType === "image"
            ? configurationSnapshot.uploadedImage?.dataUrl
            : definitionSnapshot.id === "vision" && configurationSnapshot.imageSource === "upload"
              ? configurationSnapshot.uploadedImage?.dataUrl
              : undefined,
      kind: definitionSnapshot.id,
      prompt,
      requestParts:
        isMediaKind(definitionSnapshot.id) || isEmbeddingKind(definitionSnapshot.id)
          ? []
          : currentMessageParts(configurationSnapshot, definitionSnapshot, prompt),
      result,
    });
    turns.value.push(turn);
    composer.value = "";
    cancellationRequested = false;
    running.value = true;
    error.value = "";
    const startedAt = performance.now();
    const elapsed = () => Math.max(0, Math.round(performance.now() - startedAt));
    try {
      if (isMediaKind(definitionSnapshot.id)) {
        await runMediaTest(
          turn,
          configurationSnapshot,
          definitionSnapshot,
          prompt,
          generation,
          elapsed,
        );
        return;
      }
      if (isEmbeddingKind(definitionSnapshot.id)) {
        const request = buildEmbeddingRequest(
          createClientId(),
          configurationSnapshot,
          definitionSnapshot,
          prompt,
          selectedEmbeddingProtocol.value,
        );
        const embedding = await client.aiAdmin.embedding(request);
        if (generation !== runGeneration) return;
        turn.embedding = embedding;
        result.durationMs = elapsed();
        result.model = embedding.model;
        result.provider = embedding.provider;
        result.phase = "completed";
        result.status = "succeeded";
        return;
      }
      const request = buildTestRequest(configurationSnapshot, definitionSnapshot, history, prompt);
      if (configurationSnapshot.transport === "complete") {
        const completion = await client.aiAdmin.complete(request);
        if (generation !== runGeneration) return;
        Object.assign(result, completeResult(completion, elapsed()));
        return;
      }
      await client.aiAdmin.stream(request, (event) => {
        if (generation !== runGeneration) return;
        try {
          applyStreamEvent(result, event, elapsed());
        } catch (reason) {
          result.error = errorMessage(reason);
          result.status = "failed";
          result.phase = "interrupted";
          result.durationMs = elapsed();
          void client.aiAdmin.cancelStream();
        }
      });
      if (generation === runGeneration && result.status === "running") {
        result.status = result.output.trim() ? "succeeded" : "empty";
        result.phase = "completed";
        result.durationMs = elapsed();
      }
    } catch (reason) {
      if (generation !== runGeneration) return;
      if (result.status === "failed") {
        result.durationMs ??= elapsed();
      } else if (
        cancellationRequested ||
        (reason instanceof DOMException && reason.name === "AbortError")
      ) {
        result.status = "cancelled";
        result.phase = "interrupted";
        result.durationMs = elapsed();
      } else {
        result.error = errorMessage(reason);
        result.status = "failed";
        result.phase = "interrupted";
        result.durationMs = elapsed();
      }
    } finally {
      if (generation === runGeneration) {
        running.value = false;
        if (definitionSnapshot.id === "vision" && result.status === "succeeded")
          clearSubmittedVisionImage(configurationSnapshot);
        queueHistorySave();
      }
    }
  }

  async function stop(): Promise<void> {
    if (!canStop.value) return;
    cancellationRequested = true;
    const active = turns.value.at(-1)?.result;
    if (active?.status === "running") {
      active.status = "cancelled";
      active.phase = "interrupted";
    }
    await client.aiAdmin.cancelStream().catch(() => undefined);
  }

  async function loadMediaContent(taskId: string, outputIndex: number): Promise<MediaContent> {
    return client.aiAdmin.mediaTestContent(taskId, outputIndex);
  }

  async function restoreMediaTest(taskId: string): Promise<void> {
    if (!canReadMedia.value) throw new Error("当前账号没有查看媒体测试任务的权限");
    if (running.value) throw new Error("请等待当前测试结束后再恢复任务");
    const envelope = await client.aiAdmin.mediaTest(taskId);
    const kind = mediaTestKind(envelope.item);
    const generation = ++runGeneration;
    const result = reactive(runningResult(false));
    const turn = reactive<AiTestTurn>({
      id: `restored-${envelope.item.id}-${++turnSequence}`,
      kind,
      prompt: "恢复已有媒体任务",
      requestParts: [],
      result,
    });
    selectedKind.value = kind;
    composer.value = "";
    turns.value.push(turn);
    applyMediaEnvelope(turn, envelope, 0);
    queueHistorySave();
    if (mediaTestTerminal(envelope.item)) return;
    running.value = true;
    void continueRestoredMediaTest(turn, envelope.item.id, generation);
  }

  async function loadConversation(summary: ConversationHistorySummary): Promise<void> {
    if (running.value) throw new Error("请等待当前测试结束后再切换会话");
    clearTimeout(historySaveTimer);
    historySaveTimer = undefined;
    await historyWrites;
    const stored = await history.load(summary);
    runGeneration += 1;
    selectedKind.value = stored.kind;
    configurations[stored.kind] = cloneConfiguration(stored.configuration);
    turns.value = restoreConversationTurns(stored).map((turn) => reactive(turn));
    composer.value = stored.composer;
    conversationId.value = stored.conversationId;
    conversationCreatedAt.value = stored.createdAt;
    currentHistory.value = summary;
    historyLocations.set(stored.conversationId, summary);
    error.value = "";
    await Promise.all(
      stored.turns.map(async (saved, index) => {
        if (!saved.mediaTaskId) return;
        const turn = turns.value[index];
        if (!turn) return;
        try {
          const envelope = await client.aiAdmin.mediaTest(saved.mediaTaskId);
          applyMediaEnvelope(turn, envelope, 0);
          if (!mediaTestTerminal(envelope.item)) {
            turn.result.status = "detached";
            turn.result.phase = "interrupted";
            turn.result.error = "媒体任务仍在处理中，可使用“恢复已有任务”继续跟踪";
          }
        } catch (reason) {
          turn.result.status = "failed";
          turn.result.phase = "interrupted";
          turn.result.error = errorMessage(reason);
        }
      }),
    );
  }

  async function removeConversation(summary: ConversationHistorySummary): Promise<void> {
    if (running.value) return;
    if (!(await client.message.question(`删除本机会话“${summary.title}”？此操作无法撤销。`)))
      return;
    await history.remove(summary);
    historyLocations.delete(summary.conversationId);
    if (currentHistory.value?.storageId === summary.storageId) currentHistory.value = undefined;
  }

  onBeforeUnmount(() => {
    clearTimeout(historySaveTimer);
    runGeneration += 1;
    if (running.value && !mediaMode.value) void client.aiAdmin.cancelStream();
    client.destroy();
  });

  async function runMediaTest(
    turn: AiTestTurn,
    configurationSnapshot: AiTestConfiguration,
    definitionSnapshot: ReturnType<typeof testDefinition>,
    prompt: string,
    generation: number,
    elapsed: () => number,
  ): Promise<void> {
    const request = buildMediaTestRequest(
      createClientId(),
      configurationSnapshot,
      definitionSnapshot,
      prompt,
    );
    let envelope = await client.aiAdmin.createMediaTest(request);
    while (generation === runGeneration) {
      applyMediaEnvelope(turn, envelope, elapsed());
      if (mediaTestTerminal(envelope.item)) return;
      await pollDelay();
      if (generation !== runGeneration) return;
      envelope = await client.aiAdmin.mediaTest(envelope.item.id);
    }
  }

  async function continueRestoredMediaTest(
    turn: AiTestTurn,
    taskId: string,
    generation: number,
  ): Promise<void> {
    const startedAt = performance.now();
    try {
      while (generation === runGeneration) {
        await pollDelay();
        if (generation !== runGeneration) return;
        const envelope = await client.aiAdmin.mediaTest(taskId);
        applyMediaEnvelope(turn, envelope, Math.max(0, Math.round(performance.now() - startedAt)));
        if (mediaTestTerminal(envelope.item)) return;
      }
    } catch (reason) {
      if (generation !== runGeneration) return;
      turn.result.status = "failed";
      turn.result.phase = "interrupted";
      turn.result.error = errorMessage(reason);
    } finally {
      if (generation === runGeneration) {
        running.value = false;
        queueHistorySave();
      }
    }
  }

  function applyMediaEnvelope(
    turn: AiTestTurn,
    envelope: DesktopAiMediaTestResult,
    durationMs: number,
  ): void {
    turn.media = envelope.item;
    turn.mediaReadableFields = [...envelope.readableFields];
    turn.result.durationMs = durationMs;
    if (envelope.item.model) turn.result.model = envelope.item.model;
    if (envelope.item.provider) turn.result.provider = envelope.item.provider;
    const status = envelope.item.status;
    if (status === "pending" || status === "processing") {
      turn.result.status = "running";
      turn.result.phase = "responding";
      return;
    }
    if (status === "succeeded") {
      turn.result.status = "succeeded";
      turn.result.phase = "completed";
      return;
    }
    turn.result.status = status === "unknown" ? "unknown" : "failed";
    turn.result.phase = "interrupted";
    turn.result.error =
      status === "unknown"
        ? "媒体任务状态未知，已停止跟踪且不会自动重放"
        : envelope.item.errorCode || "媒体生成失败";
  }

  function clearSubmittedVisionImage(snapshot: AiTestConfiguration): void {
    const current = configurations.vision;
    if (
      snapshot.imageSource === "upload" &&
      current.uploadedImage?.dataUrl === snapshot.uploadedImage?.dataUrl
    )
      configurations.vision = { ...current, uploadedImage: undefined };
    if (snapshot.imageSource === "url" && current.imageUrl === snapshot.imageUrl)
      configurations.vision = { ...current, imageUrl: "" };
  }

  function queueHistorySave(): void {
    if (!turns.value.length && !composer.value.trim()) return;
    const now = new Date().toISOString();
    const snapshot = createStoredConversation({
      composer: composer.value,
      configuration: configuration.value,
      conversationId: conversationId.value,
      createdAt: conversationCreatedAt.value,
      kind: selectedKind.value,
      turns: turns.value,
      updatedAt: now,
    });
    historyWrites = historyWrites
      .then(async () => {
        const summary = await history.save(snapshot, historyLocations.get(snapshot.conversationId));
        historyLocations.set(snapshot.conversationId, summary);
        if (conversationId.value === snapshot.conversationId) currentHistory.value = summary;
      })
      .catch(() => undefined);
  }

  function scheduleHistorySave(): void {
    clearTimeout(historySaveTimer);
    historySaveTimer = setTimeout(() => {
      historySaveTimer = undefined;
      queueHistorySave();
    }, 500);
  }

  function detachActiveMediaRun(): void {
    runGeneration += 1;
    const active = turns.value.at(-1)?.result;
    if (active?.status === "running") {
      active.status = "detached";
      active.phase = "interrupted";
      active.error = "已停止在当前页面跟踪，远端任务仍继续执行且不会自动重放";
    }
    running.value = false;
  }

  return {
    baseCatalog,
    candidateCounts,
    attachComposerImage,
    canInvoke,
    canRestoreMedia,
    canRun,
    canStop,
    catalog,
    composer,
    configuration,
    contextTurnCount,
    currentHistory,
    definition,
    error,
    initialize,
    history,
    issues,
    loadingCatalog,
    loadMediaContent,
    loadConversation,
    navigationLocked,
    models,
    newChat,
    ready,
    refreshCatalog,
    resetConfiguration,
    removeConversation,
    restoreMediaTest,
    run,
    running,
    selectKind,
    selectedKind,
    selectedEmbeddingProtocol,
    stop,
    thinkingAvailable,
    turns,
    updateConfiguration,
    updateComposer,
  };
}

function completeResult(completion: DesktopAiCompletion, durationMs: number): AiTestRunResult {
  const output =
    completion.message?.parts
      .filter((part) => part.type === "text")
      .map((part) => part.text ?? "")
      .join("") ?? "";
  return {
    durationMs,
    error: "",
    eventCount: 0,
    finishReason: completion.finishReason,
    model: completion.model,
    output,
    phase: "completed",
    provider: completion.provider,
    providerRequestId: completion.providerRequestId,
    reasoning: completion.reasoningContent ?? "",
    status: output.trim() ? "succeeded" : "empty",
    usage: completion.usage,
  };
}

function imageLabel(configuration: AiTestConfiguration, kind: AiTestKind): string | undefined {
  if (kind !== "vision") return;
  return configuration.imageSource === "upload"
    ? configuration.uploadedImage?.name
    : configuration.imageUrl.trim();
}

function pollDelay(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 1600));
}
