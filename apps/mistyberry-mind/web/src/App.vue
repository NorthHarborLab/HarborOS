<script setup lang="ts">
import { vFormLabels } from "./formLabels";
import {
  AppSidebarLayout,
  FormModal,
  desktopLocale,
  SquareSwitch,
  copyTextToClipboard,
  createDesktopClient,
  createFallbackUuid,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";
import {
  Activity,
  ListChecks,
  NotebookTabs,
  FlaskConical,
  Sprout,
  Images,
  PanelsTopLeft,
  ArrowLeft,
  ArrowRight,
  ArrowUpRight,
  Check,
  ChevronDown,
  ChevronRight,
  MessageCircleMore,
  Layers,
  SquarePen,
  Settings,
  Star,
  Circle,
  ToggleLeft,
  ToggleRight,
  AudioLines,
  CircleAlert,
  LoaderCircle,
  Copy,
  FileAudio,
  LayoutPanelLeft,
  Mic,
  MicOff,
  Plus,
  RefreshCw,
  ArrowUp,
  SlidersHorizontal,
  Sparkles,
  Square,
  FolderOpen,
  Volume2,
  VolumeX,
  X,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  blobToBase64,
  canUseLiveVoiceRecognition,
  createAcousticController,
  isSecureVoiceContext,
} from "./acousticEngine";
import ChatViewport from "./components/ChatViewport.vue";
import VoiceRibbon from "./components/VoiceRibbon.vue";
import { deliverCard, tools, resetChannels, turnFrames, updateChannel } from "./activity";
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
  type MindScreenCardDto,
  type MindSomaEvaluationResponse,
  type MindSpeechCatalogDto,
  type MindSystemPulseDto,
  type MindTurnDto,
  type MindTurnResultResponse,
  type VoiceVisualState,
} from "./types";

import MindMemory from "./components/MindMemory.vue";
import { validProject } from "./memory";
import MindOperations from "./components/MindOperations.vue";

import MindCompanion from "./components/MindCompanion.vue";
import MindGrowth from "./components/MindGrowth.vue";
import BrowserTargets from "./components/BrowserTargets.vue";
import MindWorkshop from "./components/MindWorkshop.vue";

type ActiveTab =
  | "companion"
  | "growth"
  | "workshop"
  | "operations"
  | "console"
  | "soma"
  | "memory"
  | "persona"
  | "settings";

const fullClient = createDesktopClient();
const desktop = useMistyBerryDesktop({ client: fullClient });
const feedback = useAppFeedback(fullClient);
const loading = useAppLoading({ delayMs: 100 });
const acoustic = createAcousticController();

const activeTab = ref<ActiveTab>("console");
const navIcons = {
  console: MessageCircleMore,
  operations: ListChecks,
  companion: NotebookTabs,
  growth: Sprout,
  workshop: FlaskConical,
  soma: Activity,
  memory: Layers,
  persona: SquarePen,
  settings: Settings,
};
const connectionsOpen = ref(true);
const playingTurn = ref("");
const sidebarCollapsed = ref(false);
const compactWave = ref(false);
const voiceState = ref<VoiceVisualState>("idle");
const micLevel = ref(0);
const voiceLevel = ref(0);
const isListening = ref(false);
const isStreamingTurn = ref(false);
const isDragOver = ref(false);

const draftText = ref("");
const attachedRefs = ref<MindReferenceChipDto[]>([]);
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
const latestOverview = ref<MindOverviewResponse | null>(null);
const currentOverview = computed(
  () =>
    latestOverview.value && {
      ...latestOverview.value,
      memories: memories.value,
      persona: persona.value ?? latestOverview.value.persona,
    },
);

const projectId = ref("");
const projectDraft = ref("");
const choosingProject = ref(false);
const projects = computed(() => [
  ...new Set(memories.value.map((m) => m.projectId).filter(Boolean)),
]);
const projectLabel = computed(() => projectId.value || t("personalMemory"));
const memoryBusy = ref(false);
let memoryRevision = 0;

function chooseProject() {
  projectDraft.value = projectId.value;
  choosingProject.value = true;
}

function applyProject() {
  if (!validProject(projectDraft.value) || isStreamingTurn.value || isListening.value) return;
  projectId.value = projectDraft.value.trim();
  choosingProject.value = false;
}

async function refreshMemories() {
  const revision = ++memoryRevision;
  memoryBusy.value = true;
  try {
    const list = await fullClient.appBackend.getJson<MindMemoryItemDto[]>("/memories");
    if (revision === memoryRevision) memories.value = list;
  } catch (err) {
    if (revision === memoryRevision) {
      memories.value = [];
      feedback.notifyError(err, t("memoryError"));
    }
  } finally {
    if (revision === memoryRevision) memoryBusy.value = false;
  }
}

watch([activeTab, isStreamingTurn], ([tab, running]) => {
  if (["memory", "workshop", "companion", "growth"].includes(tab) && !running) void refreshMemories();
});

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
const channels = ref(resetChannels());
const transmitting = ref(false);
const lastDelta = ref("");
let outputTimer: number | undefined;
function stopTransmission() {
  window.clearTimeout(outputTimer);
  transmitting.value = false;
  lastDelta.value = "";
}
const reading = computed(() => tools.some((key) => channels.value[key] === "running"));
const received = computed(
  () => !reading.value && tools.some((key) => ["success", "empty"].includes(channels.value[key])),
);
const outputState = computed(() =>
  voiceState.value === "speaking" ? "speaking" : transmitting.value ? "writing" : voiceState.value,
);
const canInterrupt = computed(
  () => isStreamingTurn.value || voiceState.value === "prelude" || voiceState.value === "speaking",
);
const currentReply = computed(
  () => playingTurn.value || turns.value[turns.value.length - 1]?.turnId,
);

const secureVoiceReady = computed(() => isSecureVoiceContext() || canUseLiveVoiceRecognition());

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "console", label: t("navConsole") },
  { id: "operations", label: t("operations") },
  { id: "soma", label: t("navSoma") },
  { id: "memory", label: t("navMemory") },
  { id: "growth", label: t("navGrowth") },
  { id: "companion", label: t("navCompanion") },
  { id: "persona", label: t("navPersona") },
  { id: "workshop", label: t("navWorkshop") },
  { id: "settings", label: t("settings") },
]);

const vitalFluxPercent = computed(
  () => modulators.value.find((m) => m.key === "VitalFlux")?.percent ?? 86,
);

const syncResonancePercent = computed(
  () => modulators.value.find((m) => m.key === "SyncResonance")?.percent ?? 90,
);

const outputLabel = computed(() => {
  if (voiceState.value === "speaking") return t("voiceStatusSpeaking");
  if (transmitting.value) return t("transmitting");
  if (voiceState.value === "listening") return t("voiceStatusListening");
  if (voiceState.value === "thinking") return t("voiceStatusThinking");
  if (voiceState.value === "prelude") return t("voiceStatusPrelude");
  return t("voiceStatusIdle");
});

function applyOverview(data: MindOverviewResponse, revision: number): void {
  persona.value = data.persona;
  modulators.value = data.modulators;
  physicalGate.value = data.physicalGate;
  systemPulse.value = data.systemPulse;
  speechCatalog.value = data.speechCatalog;
  activeConversation.value = data.activeConversation;
  conversations.value = data.conversations;
  turns.value = data.turns;
  if (revision === memoryRevision && !memoryBusy.value) memories.value = data.memories;
  if (
    !desktop.isWidget.value &&
    data.drillState &&
    data.drillState !== latestOverview.value?.drillState &&
    !["none", "waiting", "passed"].includes(data.drillState)
  ) {
    feedback.tip.warning(t("drillAttention"));
  }
  latestOverview.value = data;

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
    const revision = memoryRevision;
    const raw = await fullClient.appBackend.getJson<unknown>(
      `/overview?localHour=${hour}${refreshParam}`,
    );
    if (isStreamingTurn.value) return;
    const next = parseOverviewResponse(raw);
    if (next.activeConversation.conversationId !== activeConversation.value?.conversationId) {
      channels.value = resetChannels();
    }
    applyOverview(next, revision);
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
    playingTurn.value = "";
    acoustic.interruptPlayback();
    if (!isListening.value && !isStreamingTurn.value) voiceState.value = "idle";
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

function quickTurn(text: string) {
  if (isStreamingTurn.value || isListening.value) return;
  activeTab.value = "console";
  void sendTurn(text);
}

async function createNewThread(): Promise<void> {
  activeTab.value = "console";
  try {
    const created = await fullClient.appBackend.postJson<MindConversationDto>("/conversations", {});
    conversations.value = [created, ...conversations.value];
    interruptAll();
    channels.value = resetChannels();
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
    interruptAll();
    channels.value = resetChannels();
    turns.value = list;
  } catch (err) {
    feedback.notifyError(err, t("errTurnFailed"));
  }
}

function resumeQuestion(question: MindTurnDto, channel: string) {
  if (
    (question.projectId ?? "") !== projectId.value ||
    isStreamingTurn.value ||
    question.conversationId !== activeConversation.value?.conversationId
  )
    return;
  activeTab.value = "console";
  void sendTurn(question.content, "text", {
    resumeTurnId: question.turnId,
    brainCoreOverride: channel,
  });
}

async function sendTurn(
  textOverride?: string,
  modality: InputModality = "text",
  resume?: { resumeTurnId: string; brainCoreOverride: string },
): Promise<void> {
  const content = (textOverride ?? draftText.value).trim();
  if (!content || isStreamingTurn.value) return;

  playingTurn.value = "";
  acoustic.interruptPlayback();
  if (!textOverride) {
    draftText.value = "";
  }
  const currentRefs = resume ? [] : [...attachedRefs.value];
  if (!resume) attachedRefs.value = [];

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

  channels.value = resetChannels();
  stopTransmission();
  isStreamingTurn.value = true;
  voiceState.value = "thinking";
  activeTurnAbort = new AbortController();

  const wantVoice = Boolean(persona.value?.voiceEnabled && modality === "voice");
  const payload = {
    ...resume,
    projectId: projectId.value,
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
    const frames =
      import.meta.env.DEV && window.parent === window
        ? (await import("./previewMock")).previewFrames(
            content,
            () => fullClient.appBackend.postJson<MindTurnResultResponse>("/turns", payload),
            activeTurnAbort.signal,
          )
        : turnFrames(fullClient.appBackend, payload, activeTurnAbort);
    for await (const rawEvent of frames) {
      activeTurnAbort.signal.throwIfAborted();
      const parsed = parseStreamFrame(rawEvent);
      if (!parsed) continue;

      if (parsed.type === "tool") {
        updateChannel(channels.value, parsed);
      } else if (parsed.type === "prelude") {
        playedPrelude = true;
        voiceState.value = "prelude";
        void acoustic.playBreathPrelude(460);
      } else if (parsed.type === "delta" && parsed.deltaText) {
        transmitting.value = true;
        lastDelta.value = parsed.deltaText;
        turns.value = turns.value.map((item) =>
          item.turnId === tempAssistantId
            ? { ...item, content: item.content + parsed.deltaText }
            : item,
        );
      } else if (parsed.type === "cards" && parsed.cards) {
        turns.value = turns.value.map((item) =>
          item.turnId === tempAssistantId ? { ...item, screenCards: parsed.cards ?? [] } : item,
        );
      } else if (parsed.type === "done" && parsed.result) {
        completedViaStream = true;
        finalizeTurnResult(tempUserId, tempAssistantId, parsed.result, playedPrelude);
      } else if (parsed.type === "error") {
        throw new Error(parsed.errorMessage || t("errTurnFailed"));
      }
    }

    if (!completedViaStream) throw new Error(t("errTurnFailed"));
  } catch (err) {
    if (!completedViaStream) {
      turns.value = turns.value.filter(
        (item) => item.turnId !== tempUserId && item.turnId !== tempAssistantId,
      );
      if (!resume && !draftText.value) draftText.value = content;
      if (!attachedRefs.value.length) attachedRefs.value = currentRefs;
      if (
        !activeTurnAbort?.signal.aborted ||
        (activeTurnAbort.signal.reason === err &&
          !(err instanceof DOMException && err.name === "AbortError"))
      )
        feedback.notifyError(err, t("errTurnFailed"));
      voiceState.value = "idle";
    }
  } finally {
    // Keep the output pulse visible when a local answer arrives in a single frame.
    if (completedViaStream && transmitting.value) {
      outputTimer = window.setTimeout(stopTransmission, 400);
    } else {
      stopTransmission();
    }
    for (const key of tools) {
      if (channels.value[key] === "running")
        channels.value[key] = activeTurnAbort?.signal.aborted ? "cancelled" : "failed";
    }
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

  if (!res.assistantTurn.content.endsWith(lastDelta.value)) lastDelta.value = "";
  const brief = res.assistantTurn.spokenBrief;
  const shouldSpeak =
    Boolean(persona.value?.voiceEnabled) &&
    !res.curfewSuppressedAudio &&
    (res.preludeRequired || Boolean(res.audioBase64));

  if (shouldSpeak && brief) {
    voiceLevel.value = 0;
    playingTurn.value = res.assistantTurn.turnId;
    void acoustic.playReplyVoice({
      spokenBrief: brief,
      audioBase64: res.audioBase64,
      mimeType: res.audioMimeType,
      locale: desktop.locale.value,
      withPrelude: !alreadyPlayedPrelude,
      onLevel: (level) => {
        voiceLevel.value = level;
      },
      onStateChange: (st) => {
        if (st === "idle") playingTurn.value = "";
        voiceState.value = st;
      },
    });
  } else {
    voiceState.value = "idle";
  }
}

function onComposerKeydown(event: KeyboardEvent): void {
  if (event.isComposing || isListening.value) return;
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

  interruptAll();
  isListening.value = true;
  voiceState.value = "listening";
  const started = await acoustic.startVoiceCapture({
    locale: desktop.locale.value,
    onEnd: () => {
      if (isListening.value) {
        isListening.value = false;
        voiceState.value = "idle";
      }
    },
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

  if (!started && isListening.value) {
    isListening.value = false;
    voiceState.value = "idle";
  }
}

async function onAudioFileChosen(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  activeTab.value = "console";
  interruptAll();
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
    } else {
      voiceState.value = "idle";
    }
  } catch (err) {
    voiceState.value = "idle";
    feedback.notifyError(err, t("errVoiceUnsupported"));
  }
}

function interruptAll(): void {
  stopTransmission();
  activeTurnAbort?.abort();
  micLevel.value = 0;
  playingTurn.value = "";
  acoustic.interruptPlayback();
  if (isListening.value) {
    acoustic.stopVoiceCapture(true);
    isListening.value = false;
  }
  voiceState.value = "idle";
}

function replayTurnBrief(turn: MindTurnDto): void {
  stopTransmission();
  voiceLevel.value = 0;
  playingTurn.value = turn.turnId;
  const brief = turn.spokenBrief || turn.content.slice(0, 110);
  void acoustic.playReplyVoice({
    spokenBrief: brief,
    locale: desktop.locale.value,
    withPrelude: true,
    onStateChange: (st) => {
      if (st === "idle") playingTurn.value = "";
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
  try {
    await deliverCard(card, fullClient);
    feedback.tip.success(t("arrangedSuccess"));
  } catch {
    feedback.tip.error(t("layoutError"));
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
  try {
    const res = await fullClient.appBackend.postJson<MindSomaEvaluationResponse>("/soma/events", {
      eventId: 0,
      topic,
      dedupeKey: `drill:${topic}`,
      severityStep: step,
      metricValue: 1.4,
      summary: topic,
    });
    feedback.tip.info(res.outcome === "threshold" ? t("previewThreshold") : t("previewBelow"));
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
  const mistyberryRaw = dt.getData("application/x-mistyberry-ref");
  if (mistyberryRaw) {
    try {
      const parsed = JSON.parse(mistyberryRaw) as Record<string, unknown>;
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
  if (
    typeof document !== "undefined" &&
    !document.hidden &&
    !widgetHidden &&
    desktop.isReady.value
  ) {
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
      (res.startsWith("app.mistyberry-mind") || res === "ai.usage") &&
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

  <!-- Desktop workspace -->
  <div v-else class="mind-root">
    <AppSidebarLayout
      v-model="activeTab"
      v-model:collapsed="sidebarCollapsed"
      :items="navItems"
      :aria-label="t('navGroup')"
      :sidebar-width="288"
      :auto-collapse-width="800"
      :content-padding="false"
      :collapsed-width="60"
      :collapsible="true"
      persistence-key="mistyberry-mind-sidebar"
      :loading="loading.visible.value"
      :loading-text="loading.text.value || t('loadingMind')"
    >
      <template #sidebar-header="{ collapsed }">
        <div class="mind-brand">
          <img src="/icon.svg" alt="" /><strong v-if="!collapsed">{{ t("brand") }}</strong>
        </div>
        <button
          type="button"
          class="mind-new"
          :title="t('newConversation')"
          :aria-label="t('newConversation')"
          :disabled="isStreamingTurn || isListening"
          @click="createNewThread"
        >
          <Plus :size="20" /><span v-if="!collapsed">{{ t("newConversation") }}</span>
        </button>
        <button
          type="button"
          class="mind-project"
          :disabled="isStreamingTurn || isListening"
          :title="t('memoryScope') + ' · ' + projectLabel"
          :aria-label="t('memoryScope') + ' · ' + projectLabel"
          @click="chooseProject"
        >
          <FolderOpen :size="18" />
          <span v-if="!collapsed">{{ projectLabel }}</span>
          <ChevronDown v-if="!collapsed" :size="15" />
        </button>
      </template>
      <template #item="{ item, collapsed }">
        <component :is="navIcons[item.id as ActiveTab]" :size="20" />
        <span v-if="!collapsed">{{ item.label }}</span>
      </template>
      <template #sidebar-footer="{ collapsed }">
        <div class="mind-connections">
          <button
            v-if="!collapsed"
            type="button"
            class="mind-connection-toggle"
            :aria-expanded="connectionsOpen"
            @click="connectionsOpen = !connectionsOpen"
          >
            {{ t("mcp") }} <span>{{ t("toolProtocol") }}</span>
            <component :is="connectionsOpen ? ChevronDown : ChevronRight" :size="17" />
          </button>
          <div v-show="connectionsOpen || collapsed" aria-live="polite">
            <button
              v-for="key in tools"
              :key="key"
              type="button"
              class="mind-service"
              :disabled="isStreamingTurn || isListening"
              :data-phase="channels[key]"
              :title="key + ' · ' + t(channels[key])"
              :aria-label="
                t(key === 'media.search' ? 'photos' : 'board') + ' · ' + t(channels[key])
              "
              @click="quickTurn(key === 'media.search' ? t('quickPhoto') : t('quickPromptBoard'))"
            >
              <component
                :is="key === 'media.search' ? Images : PanelsTopLeft"
                class="mind-service-icon"
                :size="26"
              />
              <span v-if="!collapsed">{{ key === "media.search" ? t("photos") : t("board") }}</span>
              <small>
                <LoaderCircle v-if="channels[key] === 'running'" :size="15" class="link-spinner" />
                <Check v-else-if="channels[key] === 'success'" :size="16" />
                <CircleAlert v-else-if="channels[key] === 'failed'" :size="15" />
                <template v-if="!collapsed">{{ t(channels[key]) }}</template>
              </small>
            </button>
            <div
              v-if="!collapsed"
              class="mind-flow"
              :class="{ active: reading, received }"
              aria-hidden="true"
            >
              <Star :size="17" fill="currentColor" />
              <Circle
                v-for="i in 13"
                :key="i"
                :size="5"
                fill="currentColor"
                :style="{ animationDelay: (13 - i) * 80 + 'ms' }"
              />
            </div>
          </div>
        </div>
      </template>
      <template #toolbar="{ collapsed, toggleCollapsed }">
        <div class="mind-top">
          <button
            type="button"
            class="mind-plain"
            :aria-label="t(collapsed ? 'expand' : 'collapse')"
            @click="toggleCollapsed"
          >
            <component :is="collapsed ? ArrowRight : ArrowLeft" :size="21" />
          </button>
          <template v-if="activeTab === 'console'">
            <label class="mind-thread">
              <strong>{{ activeConversation?.title || t("newConversation") }}</strong>
              <select
                v-if="conversations.length > 0"
                class="mind-select"
                :aria-label="t('selectConversation')"
                :value="activeConversation?.conversationId ?? ''"
                :disabled="isStreamingTurn || isListening"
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
            </label>
            <button
              type="button"
              class="mind-voice-switch"
              :aria-pressed="Boolean(persona?.voiceEnabled)"
              :aria-label="persona?.voiceEnabled ? t('voiceReplyOn') : t('voiceReplyMuted')"
              @click="toggleVoiceReply"
            >
              <component :is="persona?.voiceEnabled ? Volume2 : VolumeX" :size="17" />
              <span>{{ persona?.voiceEnabled ? t("voiceReplyOn") : t("voiceReplyMuted") }}</span>
              <component :is="persona?.voiceEnabled ? ToggleRight : ToggleLeft" :size="26" />
            </button>
          </template>
          <strong v-else>{{ navItems.find((item) => item.id === activeTab)?.label }}</strong>
        </div>
      </template>

      <section v-if="activeTab === 'console'" class="mind-stage-col">
        <ChatViewport :key="activeConversation?.conversationId" :streaming="isStreamingTurn">
          <template #background>
            <VoiceRibbon
              :state="outputState"
              :audio-level="isListening ? micLevel : voiceLevel"
              :compact="compactWave"
            />
          </template>
          <div v-if="!turns.length" class="mind-empty">
            <strong>{{ outputLabel }}</strong>
          </div>
          <article
            v-for="turn in turns"
            :key="turn.turnId"
            class="mind-turn-item"
            :class="turn.role === 'user' ? 'is-user' : 'is-assistant'"
          >
            <template v-if="turn.role === 'assistant'">
              <div class="mind-turn-meta">
                <img src="/icon.svg" alt="" /><strong>{{ t("roleMind") }}</strong>
                <span
                  v-if="turn.turnId === currentReply && outputState !== 'idle'"
                  role="status"
                  :data-phase="outputState"
                >
                  <AudioLines
                    v-if="outputState === 'speaking' || outputState === 'listening'"
                    :size="20"
                  />
                  <LoaderCircle v-else class="link-spinner" :size="16" />{{ outputLabel }}
                </span>
              </div>
            </template>
            <div v-if="turn.references.length > 0" class="mind-chip-strip">
              <span v-for="chip in turn.references" :key="chip.id" class="mind-ref-chip">
                {{ chip.kind }}:{{ chip.label }}
              </span>
            </div>

            <div
              class="mind-turn-bubble"
              :class="{ writing: transmitting && turn.turnId === currentReply }"
            >
              <template v-if="transmitting && turn.turnId === currentReply && lastDelta"
                >{{ turn.content.slice(0, -lastDelta.length)
                }}<span :key="turn.content.length" class="mind-delta">{{
                  lastDelta
                }}</span></template
              >
              <template v-else>{{ turn.content }}</template>
            </div>

            <div
              v-if="
                turn.role === 'assistant' &&
                turn.content &&
                !(isStreamingTurn && turn.turnId === currentReply)
              "
              class="mind-turn-actions"
            >
              <button
                type="button"
                class="button secondary"
                :disabled="isStreamingTurn || isListening"
                :title="t('replayVoice')"
                @click="replayTurnBrief(turn)"
              >
                <Volume2 :size="14" />
                <span class="assist-label">{{ t("replayVoice") }}</span>
              </button>
              <button
                type="button"
                class="button secondary"
                :title="t('copyReply')"
                @click="copyTurnContent(turn.content)"
              >
                <Copy :size="14" />
                <span class="assist-label">{{ t("copyReply") }}</span>
              </button>
            </div>

            <!-- Structured Screen Cards (Separated from concise spoken brief) -->
            <div v-if="turn.screenCards.length > 0" class="mind-cards-grid">
              <div v-for="card in turn.screenCards" :key="card.cardId" class="mind-rich-card">
                <button
                  v-if="card.cardType === 'photos' || card.cardType === 'board'"
                  type="button"
                  class="mind-result-link"
                  @click="executeCardChoreography(card)"
                >
                  {{ t(card.cardType === "photos" ? "openPhotos" : "openBoard")
                  }}<ArrowUpRight :size="17" />
                </button>
                <template v-else>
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
                </template>
              </div>
            </div>
          </article>
        </ChatViewport>

        <!-- First-Class Multimodal Text Input + Voice Composer Dock -->
        <footer
          class="mind-composer-dock"
          :class="{ 'is-dragover': isDragOver }"
          @dragover="onDockDragOver"
          @dragleave="onDockDragLeave"
          @drop="onDockDrop"
        >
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
              rows="1"
              data-testid="mind-text-input"
              :placeholder="t('composerPlaceholder')"
              :aria-label="t('composerPlaceholder')"
              @keydown="onComposerKeydown"
            />

            <div class="mind-composer-actions">
              <BrowserTargets :key="activeConversation?.conversationId" :backend="fullClient.appBackend" :feedback="feedback" />
              <button
                type="button"
                class="mind-mic"
                :aria-pressed="isListening"
                data-testid="mind-voice-btn"
                :aria-label="isListening ? t('stopListening') : t('holdOrClickTalk')"
                :title="
                  !secureVoiceReady
                    ? t('httpVoiceNotice')
                    : isListening
                      ? t('stopListening')
                      : t('holdOrClickTalk')
                "
                :disabled="!secureVoiceReady || isStreamingTurn"
                @click="toggleVoiceListening"
              >
                <component :is="isListening ? MicOff : Mic" :size="20" />
              </button>
              <button
                v-if="canInterrupt"
                type="button"
                class="mind-send"
                :aria-label="t('interruptSpeech')"
                @click="interruptAll"
              >
                <Square :size="15" fill="currentColor" />
              </button>
              <button
                v-else
                type="button"
                class="mind-send"
                data-testid="mind-send-btn"
                :aria-label="t('sendText')"
                :disabled="!draftText.trim() || isListening"
                @click="sendTurn()"
              >
                <ArrowUp :size="22" />
              </button>
            </div>
          </div>
        </footer>
      </section>

      <MindOperations
        :client="fullClient"
        v-else-if="activeTab === 'operations'"
        :backend="fullClient.appBackend"
        :question="
          turns
            .filter((item) => item.role === 'user' && (item.projectId ?? '') === projectId)
            .at(-1)
        "
        :feedback="feedback"
        :streaming="isStreamingTurn"
        @resume="resumeQuestion"
      />
      <div v-else-if="activeTab === 'settings'" class="mind-page-scroll">
        <section class="mind-section-card mind-preferences">
          <h2 class="mind-section-title">{{ t("coreLabel") }}</h2>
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

          <button type="button" class="button secondary" @click="compactWave = !compactWave">
            <Activity :size="16" />{{
              compactWave ? t("toggleWaveExpand") : t("toggleWaveCompact")
            }}
          </button>
          <p v-if="physicalGate?.acousticCurfewActive">{{ t("curfewNotice") }}</p>
          <p v-if="!secureVoiceReady">{{ t("httpVoiceNotice") }}</p>
        </section>
        <section class="mind-section-card">
          <h2 class="mind-section-title">{{ t("shortcuts") }}</h2>
          <div class="mind-card-btns">
            <button
              v-for="prompt in [
                t('quickPromptPulse'),
                t('quickPromptSplit'),
                t('quickPromptDiag'),
                t('quickPromptBoard'),
              ]"
              :key="prompt"
              type="button"
              class="button secondary"
              :disabled="isStreamingTurn || isListening"
              @click="quickTurn(prompt)"
            >
              {{ prompt }}
            </button>
            <button
              type="button"
              class="button secondary"
              :disabled="isStreamingTurn || isListening"
              @click="audioFileInputRef?.click()"
            >
              <FileAudio :size="16" />{{ t("uploadAudio") }}
            </button>
          </div>
        </section>
      </div>

      <!-- TAB 2: Soma 4-Layer Neuroanatomy & Offline Pulse Drill -->
      <div v-else-if="activeTab === 'soma'" class="mind-page-scroll">
        <section class="mind-section-card">
          <div class="mind-toolbar">
            <h2 class="mind-section-title">{{ t("diagnostics") }}</h2>
            <button type="button" class="button secondary" @click="loadOverview(false, true)">
              <RefreshCw :size="16" />{{ t("refresh") }}
            </button>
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
                <button type="button" class="button secondary" @click="groundModulator(mod.key)">
                  <span>{{ t("groundTare") }}</span>
                </button>
              </div>
            </div>
          </div>
        </section>
      </div>

      <MindMemory
        v-else-if="activeTab === 'memory'"
        :key="projectId"
        :items="memories"
        :project-id="projectId"
        :busy="memoryBusy || isStreamingTurn || isListening"
        :backend="fullClient.appBackend"
        :feedback="feedback"
        :refresh="refreshMemories"
        @choose-project="chooseProject"
      />

      <MindGrowth
        v-else-if="activeTab === 'growth' && currentOverview"
        :key="projectId"
        :backend="fullClient.appBackend"
        :feedback="feedback"
        :overview="currentOverview"
        :project-id="projectId"
        @project="chooseProject"
        @memory="activeTab = 'memory'"
        @refresh="loadOverview(true)"
      />
      <MindCompanion
        v-else-if="activeTab === 'companion' && currentOverview"
        :key="projectId"
        :backend="fullClient.appBackend"
        :feedback="feedback"
        @memory="activeTab = 'memory'"
        :overview="currentOverview"
        :project-id="projectId"
        @refresh="loadOverview(true)"
      />
      <MindWorkshop
        v-else-if="activeTab === 'workshop' && currentOverview"
        :key="projectId"
        :backend="fullClient.appBackend"
        :feedback="feedback"
        @memory="activeTab = 'memory'"
        :overview="currentOverview"
        :project-id="projectId"
        @refresh="loadOverview(true)"
      />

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
            <SquareSwitch v-model="editCurfew" :label="t('fieldCurfewSwitch')" />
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
            <article
              v-for="note in currentOverview?.sanctuaryNotes"
              :key="note.noteId"
              class="mind-rich-card"
            >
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
    <input
      ref="audioFileInputRef"
      type="file"
      accept="audio/*"
      hidden
      @change="onAudioFileChosen"
    />

    <FormModal
      v-form-labels="desktopLocale"
      :busy-text="t('formSaving')"
      :open="choosingProject"
      :title="t('memoryScope')"
      :maximizable="false"
      :show-reset="false"
      :confirm-disabled="!validProject(projectDraft) || isStreamingTurn || isListening"
      :confirm-text="t('applyScope')"
      @confirm="applyProject"
      @cancel="choosingProject = false"
    >
      <label class="field">
        <span>{{ t("projectName") }}</span>
        <input
          v-model="projectDraft"
          type="text"
          data-testid="project-name"
          maxlength="64"
          list="mind-projects"
          :placeholder="t('personalMemory')"
          :aria-invalid="!validProject(projectDraft)"
          aria-describedby="project-hint"
        />
        <datalist id="mind-projects">
          <option v-for="project in projects" :key="project" :value="project" />
        </datalist>
      </label>
      <p id="project-hint">{{ t("scopeHint") }}</p>
      <button v-if="projectDraft" type="button" class="button secondary" @click="projectDraft = ''">
        {{ t("usePersonal") }}
      </button>
    </FormModal>
  </div>
</template>
