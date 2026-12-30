import { computed, onBeforeUnmount, ref, shallowRef, watch, type Ref } from "vue";
import {
  getMindCompanionOverview,
  sendMindCompanionTurn,
  setMindCompanionVoiceEnabled,
  transcribeMindCompanionAudio,
} from "./api";
import type {
  CompanionVoiceVisualState,
  MindCompanionOverviewDto,
  MindCompanionReferenceDto,
  MindCompanionScreenCardDto,
  MindCompanionTurnDto,
} from "./types";
import { blobToBase64Payload, createShellVoiceSymbiosis } from "./voiceSymbiosis";

export function useMindCompanion(options: {
  enabled: Ref<boolean>;
  locale: () => string | undefined;
  onVoiceFallbackWarning?: () => void;
  onError?: (err: unknown) => void;
}) {
  const voice = createShellVoiceSymbiosis();
  const overview = shallowRef<MindCompanionOverviewDto | null>(null);
  const turns = ref<MindCompanionTurnDto[]>([]);
  const draftText = ref("");
  const attachedRefs = ref<MindCompanionReferenceDto[]>([]);
  const voiceState = ref<CompanionVoiceVisualState>("idle");
  const isListening = ref(false);
  const isBusy = ref(false);
  const audioLevel = ref(0);
  const hudCollapsed = ref(false);
  const latestBriefDismissedTurnId = ref("");
  let loadedOnce = false;

  const vitalFluxPercent = computed(() => {
    const found = overview.value?.modulators.find((m) => m.key === "VitalFlux");
    return found?.percent ?? 86;
  });

  const brainCoreMode = computed(() => overview.value?.persona.brainCoreMode ?? "hybrid");
  const voiceEnabled = computed(() => overview.value?.persona.voiceEnabled ?? true);

  const latestAssistantTurn = computed<MindCompanionTurnDto | null>(() => {
    for (let i = turns.value.length - 1; i >= 0; i -= 1) {
      const item = turns.value[i];
      if (item?.role === "assistant") return item;
    }
    return null;
  });

  const visibleHudBriefTurn = computed<MindCompanionTurnDto | null>(() => {
    const last = latestAssistantTurn.value;
    if (!last || last.turnId === latestBriefDismissedTurnId.value) return null;
    return last;
  });

  async function syncOverview(): Promise<void> {
    if (!options.enabled.value) return;
    try {
      const snap = await getMindCompanionOverview(new Date().getHours());
      overview.value = snap;
      if (Array.isArray(snap.turns)) {
        turns.value = snap.turns.slice(-16);
      }
      loadedOnce = true;
    } catch {
      // Gracefully keep idle fallback if daemon is still warming up.
    }
  }

  watch(
    options.enabled,
    (active) => {
      if (active && !loadedOnce) {
        void syncOverview();
      } else if (!active) {
        loadedOnce = false;
        voice.interruptPlayback();
        voice.stopVoiceCapture();
        voiceState.value = "idle";
        isListening.value = false;
      }
    },
    { immediate: true },
  );

  async function submitTurn(
    overrideText?: string,
    modality: "text" | "voice" = "text",
  ): Promise<void> {
    if (!options.enabled.value || isBusy.value) return;
    const text = (overrideText ?? draftText.value).trim();
    if (!text) return;

    voice.interruptPlayback();
    if (overrideText === undefined) {
      draftText.value = "";
    }
    const refs = [...attachedRefs.value];
    attachedRefs.value = [];

    isBusy.value = true;
    voiceState.value = "thinking";
    try {
      const res = await sendMindCompanionTurn({
        text,
        conversationId: overview.value?.activeConversation.conversationId || undefined,
        inputModality: modality,
        speakReply: voiceEnabled.value && modality === "voice",
        clientLocalHour: new Date().getHours(),
        references: refs,
      });
      if (overview.value) {
        overview.value = {
          ...overview.value,
          activeConversation: res.conversation,
          modulators: res.modulators,
          physicalGate: res.physicalGate,
        };
      }
      turns.value = [...turns.value, res.userTurn, res.assistantTurn].slice(-20);
      latestBriefDismissedTurnId.value = "";

      const brief = res.assistantTurn.spokenBrief || res.assistantTurn.content.slice(0, 110);
      const shouldSpeak =
        voiceEnabled.value &&
        !res.curfewSuppressedAudio &&
        (modality === "voice" || res.preludeRequired || Boolean(res.audioBase64));

      if (shouldSpeak && brief) {
        void voice.playSpokenReply({
          spokenBrief: brief,
          audioBase64: res.audioBase64,
          mimeType: res.audioMimeType,
          locale: options.locale(),
          withPrelude: true,
          onStateChange: (st) => {
            voiceState.value = st;
          },
        });
      } else {
        voiceState.value = "idle";
      }
    } catch (err) {
      voiceState.value = "idle";
      options.onError?.(err);
    } finally {
      isBusy.value = false;
    }
  }

  async function toggleVoiceTalk(): Promise<void> {
    if (!options.enabled.value) return;
    if (isListening.value) {
      voice.stopVoiceCapture();
      isListening.value = false;
      audioLevel.value = 0;
      voiceState.value = "idle";
      if (draftText.value.trim()) {
        await submitTurn(undefined, "voice");
      }
      return;
    }

    isListening.value = true;
    voiceState.value = "listening";
    const ok = await voice.startVoiceCapture({
      locale: options.locale(),
      onInterimText: (txt) => {
        draftText.value = txt;
      },
      onFinalText: (txt) => {
        isListening.value = false;
        audioLevel.value = 0;
        draftText.value = "";
        voiceState.value = "idle";
        void submitTurn(txt, "voice");
      },
      onAudioBlob: async (blob, mimeType) => {
        isListening.value = false;
        audioLevel.value = 0;
        voiceState.value = "thinking";
        try {
          const audioBase64 = await blobToBase64Payload(blob);
          const out = await transcribeMindCompanionAudio({
            audioBase64,
            mimeType,
            language: options.locale()?.startsWith("en") ? "en" : "zh",
          });
          if (out.text?.trim()) {
            await submitTurn(out.text.trim(), "voice");
          } else {
            voiceState.value = "idle";
          }
        } catch (err) {
          voiceState.value = "idle";
          options.onError?.(err);
        }
      },
      onLevel: (lvl) => {
        audioLevel.value = lvl;
      },
      onError: () => {
        isListening.value = false;
        audioLevel.value = 0;
        voiceState.value = "idle";
        options.onVoiceFallbackWarning?.();
      },
    });
    if (!ok) {
      isListening.value = false;
      audioLevel.value = 0;
      voiceState.value = "idle";
    }
  }

  function interruptVoice(): void {
    voice.interruptPlayback();
    if (isListening.value) {
      voice.stopVoiceCapture();
      isListening.value = false;
    }
    audioLevel.value = 0;
    voiceState.value = "idle";
  }

  function replayBrief(turn: MindCompanionTurnDto): void {
    const brief = turn.spokenBrief || turn.content.slice(0, 110);
    if (!brief) return;
    void voice.playSpokenReply({
      spokenBrief: brief,
      locale: options.locale(),
      withPrelude: true,
      onStateChange: (st) => {
        voiceState.value = st;
      },
    });
  }

  async function toggleVoiceReplyEnabled(): Promise<void> {
    if (!options.enabled.value) return;
    const next = !voiceEnabled.value;
    if (!next) {
      voice.interruptPlayback();
      voiceState.value = "idle";
    }
    try {
      const updated = await setMindCompanionVoiceEnabled(next);
      if (overview.value) {
        overview.value = {
          ...overview.value,
          persona: {
            ...overview.value.persona,
            voiceEnabled: updated.voiceEnabled,
          },
        };
      }
    } catch (err) {
      options.onError?.(err);
    }
  }

  function setAttachedReferences(refs: MindCompanionReferenceDto[]): void {
    attachedRefs.value = refs;
  }

  function dismissHudBrief(): void {
    if (latestAssistantTurn.value) {
      latestBriefDismissedTurnId.value = latestAssistantTurn.value.turnId;
    }
  }

  function primaryCardOf(turn: MindCompanionTurnDto | null): MindCompanionScreenCardDto | null {
    if (!turn || !Array.isArray(turn.screenCards) || turn.screenCards.length === 0) return null;
    return turn.screenCards.find((c) => Boolean(c.choreographyJson)) ?? turn.screenCards[0] ?? null;
  }

  onBeforeUnmount(() => {
    voice.dispose();
  });

  return {
    overview,
    turns,
    draftText,
    attachedRefs,
    voiceState,
    isListening,
    isBusy,
    audioLevel,
    hudCollapsed,
    vitalFluxPercent,
    brainCoreMode,
    voiceEnabled,
    visibleHudBriefTurn,
    primaryCardOf,
    syncOverview,
    submitTurn,
    toggleVoiceTalk,
    interruptVoice,
    replayBrief,
    toggleVoiceReplyEnabled,
    setAttachedReferences,
    dismissHudBrief,
  };
}
