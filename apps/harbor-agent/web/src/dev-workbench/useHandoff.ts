import { computed, ref, shallowRef, watch } from "vue";
import type { DesktopDevEngineCatalog, DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import type {
  ComposerParameters,
  DesktopDevEngineKind,
  DesktopDevSession,
} from "./definitions/types";
import { formatErrorMessage } from "./helpers/validationAndState";
import type { DraftQuote } from "./helpers/messageQuotes";

export type HandoffSource = {
  session: DesktopDevSession;
  sequence: number;
  api: Pick<DesktopDevWorkbench, "discoverEngine">;
  submitSegment?: (input: SegmentHandoff) => Promise<void>;
  custom: boolean;
};

export type Handoff = DraftQuote & { target: ComposerParameters };

export type SegmentHandoff = Handoff & {
  sourceEngine: DesktopDevEngineKind;
  expectedSequence: number;
  prompt: string;
};
export function segmentRequest(
  item: SegmentHandoff,
  session: DesktopDevSession | null,
  custom: boolean,
  latest: number,
) {
  if (
    !canStageHandoff(item, session, custom) ||
    session?.engine !== item.sourceEngine ||
    (item.sourceEngine === "custom" && !custom) ||
    item.expectedSequence !== latest ||
    item.reference.endSequence > latest ||
    !item.prompt.trim() ||
    item.prompt.length > 64000
  )
    throw new Error("请重新核对会话位置、接收方和指令");
  return {
    sourceEngine: item.sourceEngine,
    engine: item.destination,
    model: item.target.model,
    ...(item.destination === "custom"
      ? { apiMode: "assistant" as const }
      : { effort: item.target.effort }),
    prompt: item.prompt.trim(),
    reference: item.reference,
    expectedSequence: latest,
  };
}
export function useHandoff(source: () => HandoffSource | undefined) {
  const engine = ref<DesktopDevEngineKind | "">("");
  const model = ref("");
  const catalog = shallowRef<DesktopDevEngineCatalog>();
  const loading = ref(false);
  const issue = ref("");
  const options = computed(() => {
    const origin = source();
    const engines: DesktopDevEngineKind[] = origin?.custom
      ? ["agy", "codex", "opencode", "cursor", "custom"]
      : ["agy", "codex", "opencode", "cursor"];
    return engines.filter((item) => item !== origin?.session.engine);
  });
  const refreshKey = ref(0);
  let forceNext = false;
  function reset() {
    engine.value = "";
    model.value = "";
  }
  watch(
    [engine, () => source()?.session.id, () => source()?.custom, refreshKey],
    async ([selected], _, cleanup) => {
      let active = true;
      cleanup(() => {
        active = false;
      });
      const current = source();
      model.value = "";
      catalog.value = undefined;
      issue.value = "";
      loading.value = false;
      if (!current || !selected) {
        forceNext = false;
        return;
      }
      if (!options.value.includes(selected)) {
        forceNext = false;
        reset();
        return;
      }
      const isManual = forceNext;
      forceNext = false;
      loading.value = true;
      try {
        const result = isManual
          ? await current.api.discoverEngine(current.session.workspaceId, selected, {
              refresh: true,
            })
          : await current.api.discoverEngine(current.session.workspaceId, selected);
        if (!active) return;
        if (result.engine !== selected || !result.models.length || !result.modes.includes("plan"))
          throw new Error("目标引擎缺少可用的规划模型");
        if (selected === "custom" && result.quotas.some((item) => item.remainingPercent === 0))
          throw new Error("额度不足或费用待结算");
        catalog.value = result;
      } catch (error) {
        if (active) issue.value = formatErrorMessage(error, "无法读取接收模型");
      } finally {
        if (active) loading.value = false;
      }
    },
    { flush: "sync" },
  );
  const target = computed<ComposerParameters | undefined>(() => {
    const chosen = catalog.value?.models.find((item) => item.id === model.value);
    if (
      !chosen ||
      !engine.value ||
      !options.value.includes(engine.value) ||
      engine.value !== catalog.value?.engine
    )
      return;
    return {
      engine: engine.value,
      ...(engine.value === "custom" ? { apiMode: "assistant" as const } : {}),
      model: chosen.id,
      mode: "plan",
      effort: chosen.defaultEffort ?? chosen.efforts[0] ?? "medium",
    };
  });
  return {
    engine,
    model,
    options,
    target,
    catalog,
    loading,
    issue,
    reset,
    refresh: () => {
      forceNext = true;
      refreshKey.value++;
    },
  };
}

export function canStageHandoff(item: Handoff, session: DesktopDevSession | null, custom: boolean) {
  return (
    !!session &&
    !session.archived &&
    session.id === item.reference.sessionId &&
    item.destination !== session.engine &&
    item.destination === item.target.engine &&
    (item.destination !== "custom" || custom) &&
    !!item.target.model &&
    item.target.mode === "plan" &&
    !item.target.projectKey &&
    !item.target.workspaceTools &&
    !item.target.serviceTier
  );
}
