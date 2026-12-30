<script setup lang="ts">
import {
  AppSidebarLayout,
  EmptyState,
  FormModal,
  SearchBox,
  SquareSwitch,
  copyTextToClipboard,
  createDesktopClient,
  createFallbackUuid,
  isDesktopChoreographyPlan,
  useAppFeedback,
  useAppLoading,
  useHarborDesktop,
  type AppNavItem,
} from "@harbor/desktop-sdk";
import {
  Activity,
  Copy,
  FileAudio,
  LayoutPanelLeft,
  Mic,
  MicOff,
  Plus,
  RefreshCw,
  Send,
  SlidersHorizontal,
  Sparkles,
  Square,
  Trash2,
  Volume2,
  VolumeX,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  blobToBase64,
  canUseLiveVoiceRecognition,
  createAcousticController,
  isSecureVoiceContext,
} from "./acousticEngine";
import CoronaOrbCanvas from "./components/CoronaOrbCanvas.vue";
import { t } from "./i18n";
import {
  parseOverviewResponse,
  parseStreamFrame,
  type BrainCoreMode,
  type InputModality,
  type MindConversationDto,
  type MindMemoryItemDto,
  type MindModulatorDto,
  type MindOverviewResponse,
  type MindPersonaProfileDto,
  type MindPhysicalGateDto,
  type MindReferenceChipDto,
  type MindSanctuaryNoteDto,
  type MindScreenCardDto,
  type MindSomaEvaluationResponse,
  type MindSpeechCatalogDto,
  type MindSystemPulseDto,
  type MindTurnDto,
  type MindTurnResultResponse,
  type VoiceVisualState,
} from "./types";

type ActiveTab = "console" | "soma" | "memory" | "persona";

const fullClient = createDesktopClient();
const desktop = useHarborDesktop({ client: fullClient });
const feedback = useAppFeedback(fullClient);
const loading = useAppLoading({ delayMs: 100 });
const acoustic = createAcousticController();

const activeTab = ref<ActiveTab>("console");
const sidebarCollapsed = ref(false);
const orbCompact = ref(false);
const voiceState = ref<VoiceVisualState>("idle");
const micLevel = ref(0);
const isListening = ref(false);
const isStreamingTurn = ref(false);
const isDragOver = ref(false);

const draftText = ref("");
const attachedRefs = ref<MindReferenceChipDto[]>([]);
const chatScrollRef = ref<HTMLElement | null>(null);
const audioFileInputRef = ref<HTMLInputElement | null>(null);

const persona = ref<MindPersonaProfileDto | null>(null);
const modulators = ref<MindModulatorDto[]>([]);
const physicalGate = ref<MindPhysicalGateDto | null>(null);
const systemPulse = ref<MindSystemPulseDto | null>(null);
const speechCatalog = ref<MindSpeechCatalogDto>({ synthesisModels: [], transcriptionModels: [] });
const activeConversation = ref<MindConversationDto | null>(null);
const conversations = ref<MindConversationDto[]>([]);
const turns = ref<MindTurnDto[]>([]);
const memories = ref<MindMemoryItemDto[]>([]);
const sanctuaryNotes = ref<MindSanctuaryNoteDto[]>([]);

const memoryQuery = ref("");
const memoryModalOpen = ref(false);
const newMemKind = ref<"preference" | "fact" | "episodic" | "ephemeral">("preference");
const newMemTitle = ref("");
const newMemContent = ref("");
const newMemSensitivity = ref<"normal" | "local_only">("normal");
const newMemLocked = ref(true);

const editCandor = ref(0.72);
const editHumor = ref(0.58);
const editEntropy = ref(0.76);
const editEmpathy = ref(0.68);
const editProactivity = ref(0.55);
const editCurfew = ref(true);

let activeTurnAbort: AbortController | null = null;
let unsubInvalidate: (() => void) | null = null;
let unsubWidgetVis: (() => void) | null = null;
let unsubIntents: (() => void) | null = null;
let widgetHidden = false;
let drillCounter = 1;

const secureVoiceReady = computed(() => isSecureVoiceContext() || canUseLiveVoiceRecognition());

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "console",
    label: t("navConsole"),
    icon: "lucide:sparkles",
    group: t("navGroup"),
  },
  {
    id: "soma",
    label: t("navSoma"),
    icon: "lucide:activity",
    badge: modulators.value.filter((m) => m.value >= m.breakdownThreshold).length || undefined,
    group: t("navGroup"),
  },
  {
    id: "memory",
    label: t("navMemory"),
    icon: "lucide:gem",
    badge: memories.value.length || undefined,
    group: t("navGroup"),
  },
  {
    id: "persona",
    label: t("navPersona"),
    icon: "lucide:sliders-horizontal",
    group: t("navGroup"),
  },
]);

const vitalFluxPercent = computed(
  () => modulators.value.find((m) => m.key === "VitalFlux")?.percent ?? 86,
);

const syncResonancePercent = computed(
  () => modulators.value.find((m) => m.key === "SyncResonance")?.percent ?? 90,
);

const orbStatusLabel = computed(() => {
  if (voiceState.value === "listening") return t("orbStatusListening");
  if (voiceState.value === "thinking") return t("orbStatusThinking");
  if (voiceState.value === "prelude") return t("orbStatusPrelude");
  if (voiceState.value === "speaking") return t("orbStatusSpeaking");
  return t("orbStatusIdle");
});

const filteredMemories = computed(() => {
  const q = memoryQuery.value.trim().toLowerCase();
  if (!q) return memories.value;
  return memories.value.filter(
    (m) => m.title.toLowerCase().includes(q) || m.content.toLowerCase().includes(q),
  );
});

function applyOverview(data: MindOverviewResponse): void {
  persona.value = data.persona;
  modulators.value = data.modulators;
  physicalGate.value = data.physicalGate;
  systemPulse.value = data.systemPulse;
  speechCatalog.value = data.speechCatalog;
  activeConversation.value = data.activeConversation;
  conversations.value = data.conversations;
  turns.value = data.turns;
  memories.value = data.memories;
  sanctuaryNotes.value = data.sanctuaryNotes;

  editCandor.value = data.persona.candor;
  editHumor.value = data.persona.dryHumor;
  editEntropy.value = data.persona.antiEntropy;
  editEmpathy.value = data.persona.empathy;
  editProactivity.value = data.persona.proactivity;
  editCurfew.value = data.persona.curfewEnabled;
}

async function loadOverview(silent = false, forceRefresh = false): Promise<void> {
  const hour = new Date().getHours();
  const refreshParam = forceRefresh ? "&refresh=true" : "";
  const task = async () => {
    const raw = await fullClient.appBackend.getJson<unknown>(
      `/overview?localHour=${hour}${refreshParam}`,
    );
    applyOverview(parseOverviewResponse(raw));
    await scrollChatToBottom();
  };
  try {
    if (silent) {
      await task();
    } else {
      await loading.withLoading(task, t("loadingMind"));
    }
  } catch (err) {
    if (!silent) {
      feedback.notifyError(err, t("errTurnFailed"));
    }
  }
}

async function scrollChatToBottom(): Promise<void> {
  await nextTick();
  const el = chatScrollRef.value;
  if (el) {
    el.scrollTop = el.scrollHeight;
  }
}

function applyMindIntent(intentId?: string | null): void {
  if (intentId === "open-soma") {
    activeTab.value = "soma";
  } else if (intentId === "open-memory") {
    activeTab.value = "memory";
  } else if (intentId) {
    activeTab.value = "console";
  }
}

async function switchBrainCore(event: Event): Promise<void> {
  const select = event.target as HTMLSelectElement;
  const nextMode = select.value as BrainCoreMode;
  try {
    const updated = await fullClient.appBackend.putJson<MindPersonaProfileDto>("/persona", {
      brainCoreMode: nextMode,
    });
    persona.value = updated;
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function switchApiModel(event: Event): Promise<void> {
  const select = event.target as HTMLSelectElement;
  const nextModel = select.value;
  try {
    const updated = await fullClient.appBackend.putJson<MindPersonaProfileDto>("/persona", {
      apiModelName: nextModel,
    });
    persona.value = updated;
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function switchCliEngine(event: Event): Promise<void> {
  const select = event.target as HTMLSelectElement;
  const nextEngine = select.value;
  try {
    const updated = await fullClient.appBackend.putJson<MindPersonaProfileDto>("/persona", {
      cliEngine: nextEngine,
    });
    persona.value = updated;
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function toggleVoiceReply(): Promise<void> {
  if (!persona.value) return;
  const nextEnabled = !persona.value.voiceEnabled;
  if (!nextEnabled) {
    acoustic.interruptPlayback();
    voiceState.value = "idle";
  }
  try {
    const updated = await fullClient.appBackend.putJson<MindPersonaProfileDto>("/persona", {
      voiceEnabled: nextEnabled,
    });
    persona.value = updated;
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function createNewThread(): Promise<void> {
  try {
    const created = await fullClient.appBackend.postJson<MindConversationDto>("/conversations", {});
    conversations.value = [created, ...conversations.value];
    activeConversation.value = created;
    turns.value = [];
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function switchConversation(event: Event): Promise<void> {
  const cid = (event.target as HTMLSelectElement).value;
  if (!cid) return;
  try {
    const list = await fullClient.appBackend.getJson<MindTurnDto[]>(
      `/conversations/${encodeURIComponent(cid)}/turns`,
    );
    const match = conversations.value.find((c) => c.conversationId === cid) ?? null;
    if (match) activeConversation.value = match;
    turns.value = list;
    await scrollChatToBottom();
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function sendTurn(textOverride?: string, modality: InputModality = "text"): Promise<void> {
  const content = (textOverride ?? draftText.value).trim();
  if (!content || isStreamingTurn.value) return;

  acoustic.interruptPlayback();
  if (!textOverride) {
    draftText.value = "";
  }
  const currentRefs = [...attachedRefs.value];
  attachedRefs.value = [];

  const tempUserId = `temp_u_${createFallbackUuid()}`;
  const tempAssistantId = `temp_a_${createFallbackUuid()}`;
  const convId = activeConversation.value?.conversationId ?? "";
  const now = Date.now();

  turns.value = [
    ...turns.value,
    {
      turnId: tempUserId,
      conversationId: convId,
      role: "user",
      inputModality: modality,
      content,
      screenCards: [],
      references: currentRefs,
      brainCoreUsed: persona.value?.brainCoreMode ?? "hybrid",
      tokenCount: 0,
      costDecimal: "0",
      durationMs: 0,
      createdAtMs: now,
    },
    {
      turnId: tempAssistantId,
      conversationId: convId,
      role: "assistant",
      inputModality: modality,
      content: "",
      spokenBrief: null,
      screenCards: [],
      references: [],
      brainCoreUsed: persona.value?.brainCoreMode ?? "hybrid",
      tokenCount: 0,
      costDecimal: "0",
      durationMs: 0,
      createdAtMs: now + 1,
    },
  ];
  await scrollChatToBottom();

  isStreamingTurn.value = true;
  voiceState.value = "thinking";
  activeTurnAbort = new AbortController();

  const wantVoice = Boolean(persona.value?.voiceEnabled && modality === "voice");
  const payload = {
    text: content,
    conversationId: convId || undefined,
    inputModality: modality,
    speakReply: wantVoice,
    clientLocalHour: new Date().getHours(),
    references: currentRefs,
  };

  let playedPrelude = false;
  let completedViaStream = false;

  try {
    for await (const rawEvent of fullClient.appBackend.streamSse("/turns/stream", {
      method: "POST",
      body: payload,
      signal: activeTurnAbort.signal,
    })) {
      const parsed = parseStreamFrame(
        typeof rawEvent.data === "string" ? JSON.parse(rawEvent.data) : rawEvent.data,
      );
      if (!parsed) continue;

      if (parsed.type === "prelude") {
        playedPrelude = true;
        voiceState.value = "prelude";
        void acoustic.playBreathPrelude(460);
      } else if (parsed.type === "delta" && parsed.deltaText) {
        turns.value = turns.value.map((item) =>
          item.turnId === tempAssistantId
            ? { ...item, content: item.content + parsed.deltaText }
            : item,
        );
        await scrollChatToBottom();
      } else if (parsed.type === "cards" && parsed.cards) {
        turns.value = turns.value.map((item) =>
          item.turnId === tempAssistantId ? { ...item, screenCards: parsed.cards ?? [] } : item,
        );
        await scrollChatToBottom();
      } else if (parsed.type === "done" && parsed.result) {
        completedViaStream = true;
        finalizeTurnResult(tempUserId, tempAssistantId, parsed.result, playedPrelude);
      } else if (parsed.type === "error") {
        throw new Error(parsed.errorMessage || t("errTurnFailed"));
      }
    }

    if (!completedViaStream) {
      const fallbackRes = await fullClient.appBackend.postJson<MindTurnResultResponse>(
        "/turns",
        payload,
      );
      finalizeTurnResult(tempUserId, tempAssistantId, fallbackRes, playedPrelude);
    }
  } catch (err) {
    if (!activeTurnAbort?.signal.aborted) {
      try {
        const fallbackRes = await fullClient.appBackend.postJson<MindTurnResultResponse>(
          "/turns",
          payload,
        );
        finalizeTurnResult(tempUserId, tempAssistantId, fallbackRes, playedPrelude);
      } catch (innerErr) {
        turns.value = turns.value.filter(
          (item) => item.turnId !== tempUserId && item.turnId !== tempAssistantId,
        );
        voiceState.value = "idle";
        feedback.notifyError(innerErr ?? err, t("errTurnFailed"));
      }
    }
  } finally {
    isStreamingTurn.value = false;
    activeTurnAbort = null;
    if (voiceState.value === "thinking") {
      voiceState.value = "idle";
    }
  }
}

function finalizeTurnResult(
  tempUserId: string,
  tempAssistantId: string,
  res: MindTurnResultResponse,
  alreadyPlayedPrelude: boolean,
): void {
  activeConversation.value = res.conversation;
  if (!conversations.value.some((c) => c.conversationId === res.conversation.conversationId)) {
    conversations.value = [res.conversation, ...conversations.value];
  } else {
    conversations.value = conversations.value.map((c) =>
      c.conversationId === res.conversation.conversationId ? res.conversation : c,
    );
  }
  modulators.value = res.modulators;
  physicalGate.value = res.physicalGate;
  turns.value = turns.value.map((item) => {
    if (item.turnId === tempUserId) return res.userTurn;
    if (item.turnId === tempAssistantId) return res.assistantTurn;
    return item;
  });
  void scrollChatToBottom();

  const brief = res.assistantTurn.spokenBrief;
  const shouldSpeak =
    Boolean(persona.value?.voiceEnabled) &&
    !res.curfewSuppressedAudio &&
    (res.preludeRequired || Boolean(res.audioBase64));

  if (shouldSpeak && brief) {
    void acoustic.playReplyVoice({
      spokenBrief: brief,
      audioBase64: res.audioBase64,
      mimeType: res.audioMimeType,
      locale: desktop.locale.value,
      withPrelude: !alreadyPlayedPrelude,
      onStateChange: (st) => {
        voiceState.value = st;
      },
    });
  } else {
    voiceState.value = "idle";
  }
}

function onComposerKeydown(event: KeyboardEvent): void {
  if (event.isComposing) return;
  if (event.key === "Enter" && !event.shiftKey) {
    event.preventDefault();
    void sendTurn(undefined, "text");
  }
}

async function toggleVoiceListening(): Promise<void> {
  if (isListening.value) {
    acoustic.stopVoiceCapture();
    isListening.value = false;
    voiceState.value = "idle";
    if (draftText.value.trim()) {
      void sendTurn(undefined, "voice");
    }
    return;
  }

  isListening.value = true;
  voiceState.value = "listening";
  const started = await acoustic.startVoiceCapture({
    locale: desktop.locale.value,
    onInterimText: (txt) => {
      draftText.value = txt;
    },
    onFinalText: (txt) => {
      isListening.value = false;
      voiceState.value = "idle";
      draftText.value = "";
      void sendTurn(txt, "voice");
    },
    onAudioBlob: async (blob, mimeType) => {
      isListening.value = false;
      voiceState.value = "thinking";
      try {
        const audioBase64 = await blobToBase64(blob);
        const out = await fullClient.appBackend.postJson<{ text: string }>("/speech/transcribe", {
          audioBase64,
          mimeType,
          language: desktop.locale.value === "en-US" ? "en" : "zh",
        });
        if (out.text?.trim()) {
          void sendTurn(out.text.trim(), "voice");
        } else {
          voiceState.value = "idle";
        }
      } catch (err) {
        voiceState.value = "idle";
        feedback.notifyError(err, t("errVoiceUnsupported"));
      }
    },
    onLevel: (rms) => {
      micLevel.value = rms;
    },
    onError: () => {
      isListening.value = false;
      voiceState.value = "idle";
      feedback.tip.warning(t("errVoiceUnsupported"));
    },
  });

  if (!started) {
    isListening.value = false;
    voiceState.value = "idle";
  }
}

async function onAudioFileChosen(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  voiceState.value = "thinking";
  try {
    const audioBase64 = await blobToBase64(file);
    const out = await fullClient.appBackend.postJson<{ text: string }>("/speech/transcribe", {
      audioBase64,
      mimeType: file.type || "audio/wav",
      language: desktop.locale.value === "en-US" ? "en" : "zh",
    });
    if (out.text?.trim()) {
      await sendTurn(out.text.trim(), "voice");
    }
  } catch (err) {
    voiceState.value = "idle";
    feedback.notifyError(err, t("errVoiceUnsupported"));
  }
}

function interruptAll(): void {
  activeTurnAbort?.abort();
  acoustic.interruptPlayback();
  if (isListening.value) {
    acoustic.stopVoiceCapture();
    isListening.value = false;
  }
  voiceState.value = "idle";
}

function replayTurnBrief(turn: MindTurnDto): void {
  const brief = turn.spokenBrief || turn.content.slice(0, 110);
  void acoustic.playReplyVoice({
    spokenBrief: brief,
    locale: desktop.locale.value,
    withPrelude: true,
    onStateChange: (st) => {
      voiceState.value = st;
    },
  });
}

async function copyTurnContent(text: string): Promise<void> {
  const ok = await copyTextToClipboard(text);
  if (ok) {
    feedback.tip.success(t("copiedSuccess"));
  } else {
    feedback.tip.warning(t("copyFailed"));
  }
}

async function executeCardChoreography(card: MindScreenCardDto): Promise<void> {
  if (card.choreographyJson) {
    try {
      const parsed: unknown = JSON.parse(card.choreographyJson);
      if (isDesktopChoreographyPlan(parsed)) {
        await fullClient.desktop.choreograph(parsed);
        feedback.tip.success(t("arrangedSuccess"));
        return;
      }
    } catch (err) {
      feedback.notifyError(err, t("errTurnFailed"));
      return;
    }
  }
  if (card.targetAppId && card.targetIntent) {
    try {
      await fullClient.intents.send({
        appId: card.targetAppId,
        intent: card.targetIntent,
        payload: card.targetReference ? { reference: card.targetReference } : {},
      });
    } catch (err) {
      feedback.notifyError(err, t("errTurnFailed"));
    }
  }
}

async function groundModulator(modKey: string, dedupeKey?: string | null): Promise<void> {
  try {
    const res = await fullClient.appBackend.postJson<MindSomaEvaluationResponse>("/soma/ground", {
      modulatorKey: modKey,
      dedupeKey: dedupeKey ?? undefined,
    });
    modulators.value = res.modulators;
    physicalGate.value = res.physicalGate;
    feedback.tip.success(t("groundedSuccess"));
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function injectSimulatedPulse(topic: string, step: number): Promise<void> {
  drillCounter += 1;
  try {
    const res = await fullClient.appBackend.postJson<MindSomaEvaluationResponse>("/soma/events", {
      eventId: Date.now() + drillCounter,
      topic,
      dedupeKey: `drill:${topic}`,
      severityStep: step,
      metricValue: 1.4,
      summary: topic,
    });
    modulators.value = res.modulators;
    physicalGate.value = res.physicalGate;
    feedback.tip.info(t("simOutcomeToast", { outcome: res.outcome }));
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function submitNewMemory(): Promise<void> {
  if (!newMemTitle.value.trim() || !newMemContent.value.trim()) return;
  try {
    const created = await fullClient.appBackend.postJson<MindMemoryItemDto>("/memories", {
      kind: newMemKind.value,
      title: newMemTitle.value.trim(),
      content: newMemContent.value.trim(),
      sensitivity: newMemSensitivity.value,
      locked: newMemLocked.value,
    });
    memories.value = [created, ...memories.value.filter((m) => m.memoryId !== created.memoryId)];
    memoryModalOpen.value = false;
    newMemTitle.value = "";
    newMemContent.value = "";
    feedback.tip.success(t("memoryCreatedSuccess"));
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function forgetMemoryItem(memoryId: string): Promise<void> {
  const confirmed = await feedback.message.question(t("forgetConfirm"));
  if (!confirmed) return;
  try {
    await fullClient.appBackend.deleteJson(`/memories/${encodeURIComponent(memoryId)}`);
    memories.value = memories.value.filter((m) => m.memoryId !== memoryId);
    feedback.tip.success(t("forgottenSuccess"));
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

async function savePersonaSettings(): Promise<void> {
  try {
    const updated = await fullClient.appBackend.putJson<MindPersonaProfileDto>("/persona", {
      candor: editCandor.value,
      dryHumor: editHumor.value,
      antiEntropy: editEntropy.value,
      empathy: editEmpathy.value,
      proactivity: editProactivity.value,
      curfewEnabled: editCurfew.value,
    });
    persona.value = updated;
    feedback.tip.success(t("personaSaved"));
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

function onDockDragOver(event: DragEvent): void {
  event.preventDefault();
  isDragOver.value = true;
}

function onDockDragLeave(): void {
  isDragOver.value = false;
}

function onDockDrop(event: DragEvent): void {
  event.preventDefault();
  isDragOver.value = false;
  const dt = event.dataTransfer;
  if (!dt) return;
  const next = [...attachedRefs.value];
  const harborRaw = dt.getData("application/x-harbor-ref");
  if (harborRaw) {
    try {
      const parsed = JSON.parse(harborRaw) as Record<string, unknown>;
      const label = typeof parsed.label === "string" ? parsed.label.trim() : "";
      if (label) {
        const kind =
          parsed.kind === "file" || parsed.kind === "window" || parsed.kind === "board"
            ? parsed.kind
            : "text";
        const id = typeof parsed.id === "string" ? parsed.id : `${kind}:${label}`;
        if (!next.some((r) => r.id === id)) {
          next.push({
            id,
            kind,
            label,
            path: typeof parsed.path === "string" ? parsed.path : null,
          });
        }
      }
    } catch {
      // Ignore malformed custom drop payload.
    }
  } else if (dt.files && dt.files.length > 0) {
    for (const f of Array.from(dt.files).slice(0, 4)) {
      const id = `file:${f.name}`;
      if (!next.some((r) => r.id === id)) {
        next.push({ id, kind: "file", label: f.name });
      }
    }
  } else {
    const plain = dt.getData("text/plain").trim();
    if (plain) {
      const id = `text:${plain.slice(0, 24)}`;
      if (!next.some((r) => r.id === id)) {
        next.push({ id, kind: "text", label: plain.slice(0, 48) });
      }
    }
  }
  attachedRefs.value = next.slice(0, 8);
}

function removeChip(id: string): void {
  attachedRefs.value = attachedRefs.value.filter((r) => r.id !== id);
}

function onDocVisibility(): void {
  if (typeof document !== "undefined" && !document.hidden && !widgetHidden && desktop.isReady.value) {
    void loadOverview(true);
  }
}

watch(
  () => desktop.isReady.value,
  (ready) => {
    if (ready) {
      const launchParams = desktop.params.value as { intent?: string } | undefined;
      applyMindIntent(launchParams?.intent);
      void loadOverview(false);
    }
  },
  { immediate: true },
);

onMounted(() => {
  unsubIntents = fullClient.intents.onReceive((envelope) => {
    applyMindIntent(envelope.intent);
  });
  unsubInvalidate = fullClient.on("data-invalidated", (payload: unknown) => {
    const rec = payload as { resource?: string } | null;
    const res = rec?.resource ?? "";
    if (
      (res.startsWith("app.harbor-mind") || res === "ai.usage") &&
      !isStreamingTurn.value &&
      !widgetHidden &&
      (typeof document === "undefined" || !document.hidden)
    ) {
      void loadOverview(true);
    }
  });
  unsubWidgetVis = fullClient.widgets.onVisibilityChange((visible) => {
    widgetHidden = !visible;
    if (visible && desktop.isReady.value) {
      void loadOverview(true);
    }
  });
  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", onDocVisibility);
  }
});

onBeforeUnmount(() => {
  interruptAll();
  acoustic.dispose();
  unsubIntents?.();
  unsubInvalidate?.();
  unsubWidgetVis?.();
  if (typeof document !== "undefined") {
    document.removeEventListener("visibilitychange", onDocVisibility);
  }
});
</script>

<template>
  <!-- Desktop Widget Mode (Zero periodic timer polling, purely SSE invalidation driven) -->
  <div v-if="desktop.isWidget.value" class="mind-widget">
    <div class="mind-rich-card-head">
      <strong>{{ persona?.moodPhrase ?? t("widgetFlowActive") }}</strong>
      <span class="mind-badge">{{
        physicalGate?.throttled ? t("widgetThrottled") : `${vitalFluxPercent}%`
      }}</span>
    </div>
    <div class="soma-meter-list">
      <div class="soma-meter-item">
        <div class="soma-meter-head tabular-nums">
          <span>{{ t("modVitalFlux") }}</span>
          <span>{{ vitalFluxPercent }}%</span>
        </div>
        <div class="soma-meter-track">
          <div
            class="soma-meter-fill"
            :style="{ transform: `scaleX(${Math.min(1, vitalFluxPercent / 100)})` }"
          />
        </div>
      </div>
      <div class="soma-meter-item">
        <div class="soma-meter-head tabular-nums">
          <span>{{ t("modSyncResonance") }}</span>
          <span>{{ syncResonancePercent }}%</span>
        </div>
        <div class="soma-meter-track">
          <div
            class="soma-meter-fill"
            :style="{ transform: `scaleX(${Math.min(1, syncResonancePercent / 100)})` }"
          />
        </div>
      </div>
    </div>
    <button
      type="button"
      class="button primary"
      @click="fullClient.widgets.openApp({ intent: 'open-voice-console' })"
    >
      <Sparkles :size="14" />
      <span>{{ t("widgetOpenConsole") }}</span>
    </button>
  </div>

  <!-- Full Window Mode: Scheme A Silicon Corona Resonance Orb Studio -->
  <div v-else class="mind-root">
    <AppSidebarLayout
      v-model="activeTab"
      v-model:collapsed="sidebarCollapsed"
      :items="navItems"
      :aria-label="t('navGroup')"
      :sidebar-width="204"
      :collapsed-width="52"
      :collapsible="true"
      persistence-key="harbor-mind-sidebar"
      :loading="loading.visible.value"
      :loading-text="loading.text.value || t('loadingMind')"
    >
      <template #toolbar>
        <div class="mind-toolbar">
          <div class="mind-toolbar-group">
            <span class="mind-mood-pill">
              <Sparkles :size="14" />
              <span>{{ persona?.moodPhrase ?? t("orbStatusIdle") }}</span>
            </span>

            <select
              class="mind-select"
              :aria-label="t('coreLabel')"
              :value="persona?.brainCoreMode ?? 'hybrid'"
              @change="switchBrainCore"
            >
              <option value="hybrid">{{ t("coreHybrid") }}</option>
              <option value="api">{{ t("coreApi") }}</option>
              <option value="cli">{{ t("coreCli") }}</option>
              <option value="offline">{{ t("coreOffline") }}</option>
            </select>

            <select
              v-if="
                (persona?.brainCoreMode ?? 'hybrid') !== 'cli' &&
                (persona?.brainCoreMode ?? 'hybrid') !== 'offline' &&
                (systemPulse?.availableApiModels?.length ?? 0) > 0
              "
              class="mind-select"
              data-testid="mind-api-model-select"
              :aria-label="t('apiModelLabel')"
              :title="t('apiModelLabel')"
              :value="persona?.apiModelName ?? ''"
              @change="switchApiModel"
            >
              <option value="">
                {{ t("apiModelAuto", { model: systemPulse?.availableApiModels[0] ?? "default" }) }}
              </option>
              <option
                v-for="modelName in systemPulse?.availableApiModels ?? []"
                :key="modelName"
                :value="modelName"
              >
                {{ modelName }}
              </option>
            </select>

            <select
              v-if="
                (persona?.brainCoreMode ?? 'hybrid') !== 'api' &&
                (persona?.brainCoreMode ?? 'hybrid') !== 'offline'
              "
              class="mind-select"
              data-testid="mind-cli-engine-select"
              :aria-label="t('cliEngineLabel')"
              :title="t('cliEngineLabel')"
              :value="persona?.cliEngine ?? 'agy'"
              @change="switchCliEngine"
            >
              <option value="agy">{{ t("cliEngineAgy") }}</option>
              <option value="codex">{{ t("cliEngineCodex") }}</option>
            </select>

            <select
              v-if="activeTab === 'console' && conversations.length > 0"
              class="mind-select"
              :aria-label="t('selectConversation')"
              :value="activeConversation?.conversationId ?? ''"
              @change="switchConversation"
            >
              <option
                v-for="conv in conversations"
                :key="conv.conversationId"
                :value="conv.conversationId"
              >
                {{ conv.title }}
              </option>
            </select>

            <button
              v-if="activeTab === 'console'"
              type="button"
              class="button secondary"
              @click="createNewThread"
            >
              <Plus :size="14" />
              <span>{{ t("newConversation") }}</span>
            </button>
          </div>

          <div class="mind-toolbar-group">
            <button
              v-if="activeTab === 'console'"
              type="button"
              class="button secondary"
              :aria-pressed="Boolean(persona?.voiceEnabled)"
              @click="toggleVoiceReply"
            >
              <Volume2 v-if="persona?.voiceEnabled" :size="14" />
              <VolumeX v-else :size="14" />
              <span>{{ persona?.voiceEnabled ? t("voiceReplyOn") : t("voiceReplyMuted") }}</span>
            </button>

            <button
              v-if="activeTab === 'console'"
              type="button"
              class="button secondary"
              @click="orbCompact = !orbCompact"
            >
              <Activity :size="14" />
              <span>{{ orbCompact ? t("toggleOrbExpand") : t("toggleOrbCompact") }}</span>
            </button>

            <button
              type="button"
              class="button secondary"
              :aria-label="t('refresh')"
              :title="t('refresh')"
              @click="loadOverview(false, true)"
            >
              <RefreshCw :size="14" />
            </button>
          </div>
        </div>
      </template>

      <!-- TAB 1: Silicon Corona Multimodal Text + Voice Studio -->
      <div v-if="activeTab === 'console'" class="mind-console-grid">
        <section class="mind-stage-col">
          <CoronaOrbCanvas
            :state="voiceState"
            :audio-level="micLevel"
            :vital-flux-percent="vitalFluxPercent"
            :compact="orbCompact"
            :status-text="orbStatusLabel"
          />

          <div
            v-if="physicalGate?.acousticCurfewActive || !secureVoiceReady"
            class="mind-status-strip"
          >
            <span v-if="physicalGate?.acousticCurfewActive">{{ t("curfewNotice") }}</span>
            <span v-else>{{ t("httpVoiceNotice") }}</span>
          </div>

          <!-- Multimodal Text & Rich Card Conversation History -->
          <div ref="chatScrollRef" class="mind-chat-scroll" data-testid="mind-chat-scroll">
            <article
              v-for="turn in turns"
              :key="turn.turnId"
              class="mind-turn-item"
              :class="turn.role === 'user' ? 'is-user' : 'is-assistant'"
            >
              <div class="mind-turn-meta">
                <strong>{{ turn.role === "user" ? t("roleUser") : t("roleMind") }}</strong>
                <span class="mind-badge">{{
                  turn.inputModality === "voice" ? t("modVoice") : t("modText")
                }}</span>
                <span v-if="turn.role === 'assistant'" class="mind-badge">{{
                  turn.brainCoreUsed
                }}</span>
              </div>

              <div v-if="turn.references.length > 0" class="mind-chip-strip">
                <span v-for="chip in turn.references" :key="chip.id" class="mind-ref-chip">
                  {{ chip.kind }}:{{ chip.label }}
                </span>
              </div>

              <div class="mind-turn-bubble">{{ turn.content }}</div>

              <div v-if="turn.role === 'assistant' && turn.content" class="mind-turn-actions">
                <button
                  type="button"
                  class="button secondary"
                  @click="replayTurnBrief(turn)"
                >
                  <Volume2 :size="14" />
                  <span>{{ t("replayVoice") }}</span>
                </button>
                <button
                  type="button"
                  class="button secondary"
                  @click="copyTurnContent(turn.content)"
                >
                  <Copy :size="14" />
                  <span>{{ t("copyReply") }}</span>
                </button>
              </div>

              <!-- Structured Screen Cards (Separated from concise spoken brief) -->
              <div v-if="turn.screenCards.length > 0" class="mind-cards-grid">
                <div
                  v-for="card in turn.screenCards"
                  :key="card.cardId"
                  class="mind-rich-card"
                >
                  <div class="mind-rich-card-head">
                    <strong>{{ card.title }}</strong>
                    <span v-if="card.badge" class="mind-badge">{{ card.badge }}</span>
                  </div>
                  <p>{{ card.summary }}</p>
                  <div v-if="card.metrics && card.metrics.length > 0" class="mind-metrics-row">
                    <span v-for="m in card.metrics" :key="m" class="mind-badge">{{ m }}</span>
                  </div>
                  <div class="mind-card-btns">
                    <button
                      v-if="card.choreographyJson || card.targetAppId"
                      type="button"
                      class="button primary"
                      @click="executeCardChoreography(card)"
                    >
                      <LayoutPanelLeft :size="14" />
                      <span>{{
                        card.choreographyJson ? t("arrangeWorkspace") : t("openTargetApp")
                      }}</span>
                    </button>
                    <button
                      type="button"
                      class="button secondary"
                      @click="groundModulator('EntropyCharge', card.dedupeKey ?? card.cardType)"
                    >
                      <span>{{ t("groundTare") }}</span>
                    </button>
                  </div>
                </div>
              </div>
            </article>
          </div>

          <!-- First-Class Multimodal Text Input + Voice Composer Dock -->
          <footer
            class="mind-composer-dock"
            :class="{ 'is-dragover': isDragOver }"
            @dragover="onDockDragOver"
            @dragleave="onDockDragLeave"
            @drop="onDockDrop"
          >
            <div class="mind-quick-bar">
              <div class="mind-quick-pills">
                <button
                  type="button"
                  class="mind-quick-pill"
                  @click="sendTurn(t('quickPromptPulse'), 'text')"
                >
                  {{ t("quickPromptPulse") }}
                </button>
                <button
                  type="button"
                  class="mind-quick-pill"
                  @click="sendTurn(t('quickPromptSplit'), 'text')"
                >
                  {{ t("quickPromptSplit") }}
                </button>
                <button
                  type="button"
                  class="mind-quick-pill"
                  @click="sendTurn(t('quickPromptDiag'), 'text')"
                >
                  {{ t("quickPromptDiag") }}
                </button>
                <button
                  type="button"
                  class="mind-quick-pill"
                  @click="sendTurn(t('quickPromptBoard'), 'text')"
                >
                  {{ t("quickPromptBoard") }}
                </button>
              </div>
              <span class="soma-meter-sub">{{ t("dropHint") }}</span>
            </div>

            <div v-if="attachedRefs.length > 0" class="mind-chip-strip">
              <span v-for="chip in attachedRefs" :key="chip.id" class="mind-ref-chip">
                <span>{{ chip.kind }}:{{ chip.label }}</span>
                <button
                  type="button"
                  class="icon-button"
                  :aria-label="t('removeChip')"
                  @click="removeChip(chip.id)"
                >
                  <X :size="14" />
                </button>
              </span>
            </div>

            <div class="mind-input-row">
              <textarea
                v-model="draftText"
                class="mind-textarea"
                rows="2"
                data-testid="mind-text-input"
                :placeholder="t('composerPlaceholder')"
                :aria-label="t('composerPlaceholder')"
                @keydown="onComposerKeydown"
              />

              <div class="mind-composer-actions">
                <input
                  ref="audioFileInputRef"
                  type="file"
                  accept="audio/*"
                  hidden
                  @change="onAudioFileChosen"
                />

                <button
                  v-if="voiceState === 'speaking' || voiceState === 'prelude' || isStreamingTurn"
                  type="button"
                  class="button secondary"
                  @click="interruptAll"
                >
                  <Square :size="14" />
                  <span>{{ t("interruptSpeech") }}</span>
                </button>

                <button
                  type="button"
                  class="button secondary"
                  :aria-pressed="isListening"
                  data-testid="mind-voice-btn"
                  @click="toggleVoiceListening"
                >
                  <MicOff v-if="isListening" :size="16" />
                  <Mic v-else :size="16" />
                  <span>{{ isListening ? t("stopListening") : t("holdOrClickTalk") }}</span>
                </button>

                <button
                  type="button"
                  class="button secondary"
                  :aria-label="t('uploadAudio')"
                  :title="t('uploadAudio')"
                  @click="audioFileInputRef?.click()"
                >
                  <FileAudio :size="16" />
                </button>

                <button
                  type="button"
                  class="button primary"
                  data-testid="mind-send-btn"
                  :disabled="!draftText.trim() || isStreamingTurn"
                  @click="sendTurn(undefined, 'text')"
                >
                  <Send :size="16" />
                  <span>{{ t("sendText") }}</span>
                </button>
              </div>
            </div>
          </footer>
        </section>

        <!-- Right Soma Bus Live Telemetry Rail -->
        <aside class="mind-soma-rail">
          <div class="soma-meter-list">
            <div class="mind-rich-card-head">
              <strong>{{ t("somaTitle") }}</strong>
              <span class="mind-badge">{{ t("somaGateLabel") }}</span>
            </div>

            <div v-for="mod in modulators" :key="mod.key" class="soma-meter-item">
              <div class="soma-meter-head tabular-nums">
                <span>{{ mod.label }}</span>
                <span class="mind-badge">{{ mod.percent }}%</span>
              </div>
              <div class="soma-meter-track">
                <div
                  class="soma-meter-fill"
                  :data-status="mod.statusCode"
                  :style="{ transform: `scaleX(${Math.min(1, mod.value)})` }"
                />
                <span class="soma-threshold-mark" />
              </div>
              <div class="mind-rich-card-head">
                <span class="soma-meter-sub">{{ mod.summary }}</span>
                <button
                  v-if="mod.tareable && mod.percent > 15"
                  type="button"
                  class="mind-quick-pill"
                  @click="groundModulator(mod.key)"
                >
                  {{ t("tareShort") }}
                </button>
              </div>
            </div>
          </div>

          <div class="pulse-box tabular-nums">
            <strong>{{ t("pulseTitle") }}</strong>
            <span>{{
              t("pulseCpuRam", {
                cpu: systemPulse?.cpuPercent ?? 0,
                ram: systemPulse?.memoryAvailableMb ?? 0,
              })
            }}</span>
            <span>{{
              t("pulseBudget", {
                spent: systemPulse?.globalSpentTodayUsd ?? "0",
                rem: systemPulse?.remainingBudgetUsd ?? "0",
              })
            }}</span>
            <span>{{
              t("pulseGateTokens", {
                tokens: physicalGate?.effectiveMaxOutputTokens ?? 2048,
                cursor: physicalGate?.lastEventCursor ?? 0,
              })
            }}</span>
          </div>
        </aside>
      </div>

      <!-- TAB 2: Soma 4-Layer Neuroanatomy & Offline Pulse Drill -->
      <div v-else-if="activeTab === 'soma'" class="mind-page-scroll">
        <section class="mind-section-card">
          <h2 class="mind-section-title">{{ t("somaLayerTitle") }}</h2>
          <div class="soma-meter-list">
            <div class="pulse-box">{{ t("layer3Desc") }}</div>
            <div class="pulse-box">{{ t("layer2Desc") }}</div>
            <div class="pulse-box">{{ t("layer1Desc") }}</div>
            <div class="pulse-box">{{ t("layer0Desc") }}</div>
          </div>
        </section>

        <section class="mind-section-card">
          <h2 class="mind-section-title">{{ t("simulatePulseTitle") }}</h2>
          <div class="mind-card-btns">
            <button
              type="button"
              class="button primary"
              @click="injectSimulatedPulse('os.health.storage', 3)"
            >
              <span>{{ t("simStoragePain") }}</span>
            </button>
            <button
              type="button"
              class="button secondary"
              @click="injectSimulatedPulse('mind.files.entropy', 2)"
            >
              <span>{{ t("simEntropyClutter") }}</span>
            </button>
            <button
              type="button"
              class="button secondary"
              @click="injectSimulatedPulse('mind.build.failed', 2)"
            >
              <span>{{ t("simScarRegression") }}</span>
            </button>
          </div>

          <div class="soma-cards-grid">
            <div v-for="mod in modulators" :key="mod.key" class="mind-rich-card">
              <div class="mind-rich-card-head tabular-nums">
                <strong>{{ mod.label }}</strong>
                <span class="mind-badge">{{ mod.percent }}%</span>
              </div>
              <div class="soma-meter-track">
                <div
                  class="soma-meter-fill"
                  :data-status="mod.statusCode"
                  :style="{ transform: `scaleX(${Math.min(1, mod.value)})` }"
                />
                <span class="soma-threshold-mark" />
              </div>
              <p>{{ mod.summary }}</p>
              <div v-if="mod.tareable" class="mind-card-btns">
                <button
                  type="button"
                  class="button secondary"
                  @click="groundModulator(mod.key)"
                >
                  <span>{{ t("groundTare") }}</span>
                </button>
              </div>
            </div>
          </div>
        </section>
      </div>

      <!-- TAB 3: Transparent Memory Crystal Wall -->
      <div v-else-if="activeTab === 'memory'" class="mind-page-scroll">
        <section class="mind-section-card">
          <div class="mind-toolbar">
            <SearchBox
              v-model="memoryQuery"
              :placeholder="t('memorySearchPlaceholder')"
              :aria-label="t('memorySearchPlaceholder')"
            />
            <button type="button" class="button primary" @click="memoryModalOpen = true">
              <Plus :size="14" />
              <span>{{ t("addMemory") }}</span>
            </button>
          </div>

          <EmptyState v-if="filteredMemories.length === 0" :description="t('memoryEmpty')" />

          <div v-else class="memory-list-grid">
            <article v-for="mem in filteredMemories" :key="mem.memoryId" class="mind-rich-card">
              <div class="mind-rich-card-head">
                <strong>{{ mem.title }}</strong>
                <span class="mind-badge">v{{ mem.version }} · {{ mem.kind }}</span>
              </div>
              <p>{{ mem.content }}</p>
              <div class="mind-rich-card-head">
                <span class="mind-badge">{{ mem.sensitivity }}</span>
                <button
                  type="button"
                  class="button secondary"
                  @click="forgetMemoryItem(mem.memoryId)"
                >
                  <Trash2 :size="14" />
                  <span>{{ t("forgetMemory") }}</span>
                </button>
              </div>
            </article>
          </div>
        </section>
      </div>

      <!-- TAB 4: 5D Persona Anchor, Acoustic Policy & mind-sanctuary -->
      <div v-else class="mind-page-scroll">
        <section class="mind-section-card">
          <h2 class="mind-section-title">{{ t("personaCardTitle") }}</h2>
          <div class="slider-grid tabular-nums">
            <label class="slider-field">
              <span>{{ t("sliderCandor") }} ({{ Math.round(editCandor * 100) }}%)</span>
              <input v-model.number="editCandor" type="range" min="0" max="1" step="0.02" />
            </label>
            <label class="slider-field">
              <span>{{ t("sliderHumor") }} ({{ Math.round(editHumor * 100) }}%)</span>
              <input v-model.number="editHumor" type="range" min="0" max="1" step="0.02" />
            </label>
            <label class="slider-field">
              <span>{{ t("sliderEntropy") }} ({{ Math.round(editEntropy * 100) }}%)</span>
              <input v-model.number="editEntropy" type="range" min="0" max="1" step="0.02" />
            </label>
            <label class="slider-field">
              <span>{{ t("sliderEmpathy") }} ({{ Math.round(editEmpathy * 100) }}%)</span>
              <input v-model.number="editEmpathy" type="range" min="0" max="1" step="0.02" />
            </label>
            <label class="slider-field">
              <span>{{ t("sliderProactivity") }} ({{ Math.round(editProactivity * 100) }}%)</span>
              <input v-model.number="editProactivity" type="range" min="0" max="1" step="0.02" />
            </label>
          </div>

          <h2 class="mind-section-title">{{ t("acousticCardTitle") }}</h2>
          <div class="mind-toolbar">
            <SquareSwitch
              v-model="editCurfew"
              :label="t('fieldCurfewSwitch')"
            />
            <span class="mind-badge tabular-nums">
              {{ t("fieldTrustStake") }}: {{ persona?.trustStake ?? 92 }} / 100
            </span>
          </div>

          <div class="mind-card-btns">
            <button type="button" class="button primary" @click="savePersonaSettings">
              <SlidersHorizontal :size="14" />
              <span>{{ t("savePersona") }}</span>
            </button>
          </div>
        </section>

        <section class="mind-section-card">
          <h2 class="mind-section-title">{{ t("sanctuaryTitle") }}</h2>
          <p class="soma-meter-sub">{{ t("sanctuaryHint") }}</p>
          <div class="memory-list-grid">
            <article v-for="note in sanctuaryNotes" :key="note.noteId" class="mind-rich-card">
              <div class="mind-rich-card-head">
                <strong>{{ note.title }}</strong>
                <span class="mind-badge">{{ note.category }}</span>
              </div>
              <p>{{ note.body }}</p>
            </article>
          </div>
        </section>
      </div>
    </AppSidebarLayout>

    <!-- Compact Non-Maximizable FormModal for Adding Memory Crystal -->
    <FormModal
      :open="memoryModalOpen"
      :title="t('memoryModalTitle')"
      :maximizable="false"
      :show-reset="false"
      :confirm-disabled="!newMemTitle.trim() || !newMemContent.trim()"
      @confirm="submitNewMemory"
      @cancel="memoryModalOpen = false"
    >
      <div class="soma-meter-list">
        <label class="field">
          <span>{{ t("fieldMemoryKind") }}</span>
          <select v-model="newMemKind" class="mind-select">
            <option value="preference">{{ t("kindPreference") }}</option>
            <option value="fact">{{ t("kindFact") }}</option>
            <option value="episodic">{{ t("kindEpisodic") }}</option>
            <option value="ephemeral">{{ t("kindEphemeral") }}</option>
          </select>
        </label>
        <label class="field">
          <span>{{ t("fieldMemoryTitle") }}</span>
          <input v-model="newMemTitle" type="text" maxlength="120" />
        </label>
        <label class="field">
          <span>{{ t("fieldMemoryContent") }}</span>
          <textarea v-model="newMemContent" class="mind-textarea" rows="3" maxlength="2000" />
        </label>
        <label class="field">
          <span>{{ t("fieldMemorySensitivity") }}</span>
          <select v-model="newMemSensitivity" class="mind-select">
            <option value="normal">{{ t("sensNormal") }}</option>
            <option value="local_only">{{ t("sensLocalOnly") }}</option>
          </select>
        </label>
        <SquareSwitch v-model="newMemLocked" :label="t('fieldMemoryLocked')" />
      </div>
    </FormModal>
  </div>
</template>
