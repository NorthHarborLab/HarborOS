import { apiMode, routeOf, userMessage } from "./helpers/engineRoutes";
import type {
  DesktopDevSession,
  DesktopDevWorkbench,
  DesktopDevSessionEvent,
  DesktopDevEngineKind,
} from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, watch, onScopeDispose, type Ref } from "vue";
import type { ComposerParameters } from "./definitions/types";
import { useEngineCatalog } from "./useEngineCatalog";
import { usePromptDrafts, useScopedDrafts } from "./usePromptDrafts";
import { coalesceSessionBlocks, mergeSessionEvents } from "./helpers/sessionEvents";
import { createTurnSubmissions } from "./helpers/turnSubmission";
import { currentInteractions } from "./helpers/turnInteractions";
import {
  formatErrorMessage,
  isSessionActive,
  isConflictError,
  isForbiddenError,
} from "./helpers/validationAndState";
import type { DraftSource } from "./helpers/composerSources";
import {
  attachmentReferences,
  checkAttachments,
  type DraftAttachment,
} from "./helpers/attachments";
import { quoteSize, type DraftQuote } from "./helpers/messageQuotes";

type SideApi = Pick<
  DesktopDevWorkbench,
  | "discoverEngine"
  | "sessionEvents"
  | "sessionDetail"
  | "createSession"
  | "sendTurn"
  | "interruptSession"
>;
export function useSideChat(
  api: SideApi,
  workspace: Ref<string | null>,
  main: Ref<string | null>,
  allowed: Ref<boolean>,
  visible: Ref<boolean>,
  publish: (session: DesktopDevSession) => void,
  customAllowed?: Ref<boolean>,
) {
  const id = ref<string | null>(null);
  const session = shallowRef<DesktopDevSession>();
  const prompt = usePromptDrafts(workspace, id, allowed);
  const attachments = useScopedDrafts<DraftAttachment[]>(workspace, id, allowed, []);
  const sources = useScopedDrafts<DraftSource[]>(workspace, id, allowed, []);
  const sourceSize = computed(() => sources.value.reduce((sum, item) => sum + item.size, 0));
  const quotes = useScopedDrafts<DraftQuote[]>(workspace, id, allowed, []);
  const params = ref<ComposerParameters>({
    engine: "codex",
    model: "",
    mode: "plan",
    effort: "medium",
  });
  const enabled = computed(() => allowed.value && visible.value && !!workspace.value);
  const discovery = useEngineCatalog(
    () => workspace.value ?? undefined,
    computed(() => enabled.value && (params.value.engine !== "custom" || !!customAllowed?.value)),
    params,
    (ws, engine, refresh) =>
      refresh ? api.discoverEngine(ws, engine, { refresh: true }) : api.discoverEngine(ws, engine),
  );
  watch(
    discovery.selected,
    (model) => {
      if (model) params.value.effort = model.defaultEffort ?? model.efforts[0] ?? "medium";
    },
    { flush: "sync" },
  );
  const events = shallowRef<DesktopDevSessionEvent[]>([]);
  const blocks = computed(() => coalesceSessionBlocks(events.value));
  const lastCharge = computed(
    () =>
      blocks.value
        .slice()
        .reverse()
        .find((block) => block.kind === "tool" && block.payload?.receipt)?.content,
  );
  const messages = computed(() =>
    blocks.value.filter((item) => item.kind === "assistant" || item.kind === "user"),
  );
  const running = computed(() => isSessionActive(session.value?.status));
  const needsInput = computed(
    () =>
      running.value &&
      (!!session.value?.pendingApproval || currentInteractions(blocks.value).groups.length > 0),
  );
  const busy = ref(false);
  const loading = ref(false);
  const issue = ref("");
  let receipts = createTurnSubmissions();
  let generation = 0;
  let connection = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let sequence = 0;
  function disconnect() {
    connection++;
    clearTimeout(timer);
    loading.value = false;
    events.value = [];
    sequence = 0;
  }
  function integrate(row: DesktopDevSession) {
    session.value = row;
    publish(row);
  }
  async function refresh() {
    disconnect();
    const sid = id.value;
    if (!enabled.value || !sid || sid === main.value) return;
    const current = connection;
    loading.value = true;
    issue.value = "";
    try {
      const detail = await api.sessionDetail(sid);
      if (connection !== current) return;
      if (detail.session.id !== sid || detail.session.workspaceId !== workspace.value)
        throw new Error("侧聊已不在当前工作区");
      const merged = mergeSessionEvents([], detail.events);
      events.value = merged.events;
      sequence = merged.latestSequence;
      params.value = {
        engine: detail.session.engine,
        apiMode: apiMode(detail.session),
        model: detail.session.model ?? "",
        mode: "plan",
        effort:
          detail.session.effort ??
          discovery.selected.value?.defaultEffort ??
          discovery.selected.value?.efforts[0] ??
          "medium",
      };
      const model = discovery.selected.value;
      if (model?.efforts.length && !model.efforts.includes(params.value.effort))
        params.value.effort = model.defaultEffort ?? model.efforts[0]!;
      integrate(detail.session);
      if (running.value) timer = setTimeout(() => void poll(current, sid), 1200);
    } catch (error) {
      if (connection !== current) return;
      session.value = undefined;
      issue.value = formatErrorMessage(error, "无法读取侧聊");
    } finally {
      if (connection === current) loading.value = false;
    }
  }
  async function poll(current: number, sid: string) {
    if (connection !== current) return;
    try {
      const result = await api.sessionEvents(sid, sequence);
      if (connection !== current || !session.value) return;
      if (result.sessionId !== sid) throw new Error("侧聊事件来源异常");
      const merged = mergeSessionEvents(events.value, result.events);
      events.value = merged.events;
      sequence = merged.latestSequence;
      integrate({
        ...session.value,
        status: result.status ?? session.value.status,
        latestSequence: sequence,
        lastSequence: sequence,
        pendingApproval:
          result.pendingApproval === undefined
            ? session.value.pendingApproval
            : result.pendingApproval,
      });
      if (running.value) timer = setTimeout(() => void poll(current, sid), 1500);
      else {
        if (session.value.engine === "custom") discovery.refresh();
        await refresh();
      }
    } catch (error) {
      if (current !== connection) return;
      disconnect();
      session.value = undefined;
      issue.value = formatErrorMessage(error, "侧聊更新中断，请刷新");
    }
  }
  function select(next: string | null, engine: DesktopDevEngineKind = "codex") {
    if (next && next === main.value) return;
    generation++;
    busy.value = false;
    disconnect();
    id.value = next;
    session.value = undefined;
    issue.value = "";
    params.value = {
      engine: attachments.value[0]?.destination ?? quotes.value[0]?.destination ?? engine,
      apiMode: engine === "custom" ? params.value.apiMode : undefined,
      model: "",
      mode: "plan",
      effort:
        discovery.selected.value?.defaultEffort ?? discovery.selected.value?.efforts[0] ?? "medium",
    };
    void refresh();
  }
  watch(
    [workspace, allowed],
    () => {
      receipts = createTurnSubmissions();
      select(null);
    },
    { flush: "sync" },
  );
  watch(
    main,
    (value) => {
      if (value && value === id.value) select(null);
    },
    { flush: "sync" },
  );
  watch(
    enabled,
    (on) => {
      if (on) void refresh();
      else disconnect();
    },
    { flush: "sync" },
  );
  onScopeDispose(() => {
    generation++;
    disconnect();
  });
  const attachmentIssue = computed(() =>
    checkAttachments(
      attachments.value,
      params.value.engine,
      discovery.selected.value?.id,
      discovery.selected.value?.inputs,
      quoteSize(quotes.value) + sourceSize.value,
    ),
  );
  const canSend = computed(
    () =>
      enabled.value &&
      !loading.value &&
      !busy.value &&
      !running.value &&
      (!id.value || (session.value?.id === id.value && !session.value.archived)) &&
      !discovery.issue.value &&
      !!prompt.value.trim() &&
      userMessage(prompt.value, params.value).length <= 64000 &&
      (routeOf(params.value) === "direct"
        ? !quotes.value.length && !attachments.value.length && !sources.value.length
        : prompt.value.trim() !== "/compact") &&
      !attachmentIssue.value &&
      quotes.value.every((item) => item.destination === params.value.engine),
  );
  async function send() {
    const ws = workspace.value;
    const model = discovery.selected.value;
    if (!ws || !model || !canSend.value) return;
    const draft = prompt.value;
    const text = userMessage(draft, params.value);
    const selected = quotes.value;
    const files = attachments.value;
    const referenced = sources.value;
    const sid = id.value;
    const current = generation;
    const options = {
      native: true,
      mode: "plan" as const,
      model: model.id,
      ...(params.value.engine === "custom"
        ? { apiMode: params.value.apiMode }
        : model.efforts.includes(params.value.effort)
          ? { effort: params.value.effort }
          : {}),
      ...(referenced.length ? { references: referenced.map((item) => item.reference) } : {}),
      ...(files.length ? { attachments: attachmentReferences(files) } : {}),
      ...(selected.length ? { quotes: selected.map((item) => item.reference) } : {}),
    };
    const first = { ...options, engine: params.value.engine, initialPrompt: text };
    const next = { ...options, prompt: text };
    const scope = ws + "/" + (sid ?? "new");
    const receipt = receipts.prepare(scope, sid ? next : first, sid ? sequence : undefined);
    busy.value = true;
    issue.value = "";
    try {
      const row = sid
        ? await api.sendTurn(sid, {
            ...next,
            clientRequestId: receipt.clientRequestId,
            expectedSequence: receipt.expectedSequence,
          })
        : await api.createSession(ws, { ...first, clientRequestId: receipt.clientRequestId });
      if (current !== generation || row.workspaceId !== ws) return;
      receipts.clear(scope, receipt.clientRequestId);
      if (prompt.value === draft) prompt.value = "";
      if (sources.value === referenced) sources.value = [];
      if (attachments.value === files) attachments.value = [];
      if (quotes.value === selected) quotes.value = [];
      id.value = row.id;
      integrate(row);
      await refresh();
    } catch (error) {
      if (current !== generation) return;
      if (isForbiddenError(error)) {
        disconnect();
        session.value = undefined;
      }
      if (isConflictError(error)) {
        receipts.clear(scope, receipt.clientRequestId);
        await refresh();
      }
      if (current === generation)
        issue.value = formatErrorMessage(error, "侧聊发送未确认，请核对后重试");
    } finally {
      if (current === generation) busy.value = false;
    }
  }
  async function interrupt() {
    const sid = id.value;
    if (!enabled.value || !sid || busy.value || !running.value) return;
    const current = generation;
    busy.value = true;
    try {
      await api.interruptSession(sid);
      if (current === generation) await refresh();
    } catch (error) {
      if (current === generation) issue.value = formatErrorMessage(error, "中断侧聊失败");
    } finally {
      if (current === generation) busy.value = false;
    }
  }
  return {
    id,
    session,
    prompt,
    attachments,
    sources,
    sourceSize,
    attachmentIssue,
    quotes,
    params,
    discovery,
    messages,
    lastCharge,
    needsInput,
    running,
    busy,
    loading,
    issue,
    select,
    refresh,
    canSend,
    send,
    interrupt,
  };
}
export type SideChatState = ReturnType<typeof useSideChat>;
