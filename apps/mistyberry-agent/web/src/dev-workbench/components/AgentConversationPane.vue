<script setup lang="ts">
import { isDesktopCliEngine, type DesktopAiCliEngineCode } from "@mistyberry/desktop-sdk";
import { tFeedback } from "../agentFeedback";
import { isCompositionKey } from "../helpers/keyboard";

import WorkspaceEditModal from "./WorkspaceEditModal.vue";
import WorkspaceTaskModal from "./WorkspaceTaskModal.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevMcpTool, DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import MemberApprovalModal from "./MemberApprovalModal.vue";
import { isMemberRequest, memberIdentity } from "../helpers/nativeTeam";
import NativeTeam from "./NativeTeam.vue";
import GoalModal from "./GoalModal.vue";
import type { WorkflowApi } from "../useWorkflow";
import type { SessionGoal } from "../useSessionGoal";
import DocumentApprovalModal from "./DocumentApprovalModal.vue";
import KnowledgeApprovalModal from "./KnowledgeApprovalModal.vue";
import KnowledgeModal from "./KnowledgeModal.vue";
import { knowledgeSize, type KnowledgeDecision, type DraftKnowledge } from "../helpers/knowledge";
import AttachmentButton from "./AttachmentButton.vue";
import AttachmentPicker from "./AttachmentPicker.vue";
import {
  attachmentSize,
  eventAttachments,
  type DocumentDecision,
  type AttachmentApi,
  type DraftAttachment,
} from "../helpers/attachments";
import { replyEngines } from "../helpers/sessionEvents";
import type { HandoffSource, Handoff } from "../useHandoff";
import MessageQuoteModal from "./MessageQuoteModal.vue";
import { eventQuotes, quoteSize, type DraftQuote, type QuoteApi } from "../helpers/messageQuotes";
import PermissionPicker from "./PermissionPicker.vue";
import ConversationOptions from "./ConversationOptions.vue";
import ModelPicker from "./ModelPicker.vue";
import ContextIndicator from "./ContextIndicator.vue";
import { compactionNotices, contextWindow } from "../helpers/contextWindow";
import ComposerSuggestions from "./ComposerSuggestions.vue";
import {
  sourceLabel,
  eventSources,
  type SourceApi,
  type DraftSource,
} from "../helpers/composerSources";
import AgentTurnQueue from "./AgentTurnQueue.vue";
import type { QueueEdit } from "../useTurnQueue";
import type { DesktopDevTurnQueue, DesktopDevEngineCatalog } from "@mistyberry/desktop-sdk";
import {
  Globe,
  Workflow,
  Target,
  Plug,
  Blocks,
  BookOpen,
  FileSearch,
  History,
  SquareTerminal,
  FilePenLine,
  AlertTriangle,
  ArrowDown,
  Bot,
  BrainCircuit,
  Check,
  ChevronDown,
  ChevronRight,
  ArrowUp,
  AtSign,
  MessagesSquare,
  Pencil,
  ArrowLeftRight,
  ShieldAlert,
  Sparkles,
  Square,
  Terminal,
  User,
  X,
} from "lucide-vue-next";
import { computed, defineAsyncComponent, nextTick, ref, watch } from "vue";
import {
  directNotice,
  routeName,
  routeOf,
  selectRoute,
  type AiSection,
  type EngineRoute,
} from "../helpers/engineRoutes";
import { tAgent } from "../agentLocale";
import {
  EFFORT_OPTIONS,
  chatEngineName,
  formatModeLabel,
  formatSessionStatusMeta,
  MODE_OPTIONS,
} from "../definitions/constants";
import type {
  CoalescedSessionBlock,
  ComposerParameters,
  DesktopDevPendingApproval,
  DesktopDevProject,
  DesktopDevSession,
  DesktopDevWorkspace,
} from "../definitions/types";
import AgentQuestionsModal from "./AgentQuestionsModal.vue";
import { currentInteractions } from "../helpers/turnInteractions";
import AgentActivityCard from "./AgentActivityCard.vue";
import { conversationFlow } from "../helpers/conversationFlow";
import ToolGroup from "./ToolGroup.vue";
import TurnUsage from "./TurnUsage.vue";
import "./conversation.css";
import AgentMarkdown from "./AgentMarkdown.vue";
import { useConversationWindow } from "../useConversationWindow";
import { formatShortTime } from "../helpers/validationAndState";

const picker = ref<InstanceType<typeof AttachmentPicker>>();
const props = defineProps<{
  project: DesktopDevProject | null;
  workspace: DesktopDevWorkspace | null;
  session: DesktopDevSession | null;
  blocks: CoalescedSessionBlock[];
  messageTarget?: { id: string; sequence: number };
  loading: boolean;
  running: boolean;
  waitingApproval: boolean;
  canExecuteSession: boolean;
  canCustom?: boolean;
  mcpApi?: Pick<DesktopDevWorkbench, "mcpTools">;
  mcpTool?: DesktopDevMcpTool;
  browserEnabled?: boolean;
  canUseBrowser?: boolean;
  canWorkspaceTools?: boolean;
  extensionApi?: Pick<DesktopDevWorkbench, "extensions" | "changeExtension" | "extensionLifecycle">;
  canListHooks?: boolean;
  canListAgyHooks?: boolean;
  canManageExtensions?: boolean;
  canInstallExtensions?: boolean;
  knowledgeApi?: Pick<DesktopDevWorkbench, "projectKnowledge">;
  knowledge?: DraftKnowledge;
  taskApi?: Pick<DesktopDevWorkbench, "previewTask">;
  editApi?: Pick<DesktopDevWorkbench, "previewEdit">;
  canApproveCurrent: boolean;
  sendingTurn: boolean;
  workflowApi?: WorkflowApi;
  goal?: SessionGoal;
  queue?: DesktopDevTurnQueue;
  queueBusy?: boolean;
  queueAutomatic?: boolean;
  queueIssue?: string;
  answering?: boolean;
  interrupting: boolean;
  approving: boolean;
  quoteApi?: QuoteApi;
  submitSegment?: HandoffSource["submitSegment"];
  handoffApi?: HandoffSource["api"];
  sessions?: DesktopDevSession[];
  canMedia?: boolean;
  documentAccessEpoch?: number;
  documentApi?: AttachmentApi;
  attachmentApi?: AttachmentApi;
  attachments?: DraftAttachment[];
  quotes?: DraftQuote[];
  sourceApi?: SourceApi;
  sources?: DraftSource[];
  promptDraft: string;
  composerParams: ComposerParameters;
  catalog?: DesktopDevEngineCatalog;
  catalogIssue: string;
  catalogLoading: boolean;
}>();

const emit = defineEmits<{
  "update:attachments": [items: DraftAttachment[]];
  "workflow-sent": [session: DesktopDevSession];
  handoff: [item: Handoff];
  "locate-native": [sequence: number];
  "update:knowledge": [items: DraftKnowledge | undefined];
  "update:quotes": [items: DraftQuote[]];
  "update:sources": [items: DraftSource[]];
  "update:promptDraft": [value: string];
  "update:mcpTool": [tool: DesktopDevMcpTool | undefined];
  "update:browserEnabled": [enabled: boolean];
  "review-page": [content: string];
  "update:composerParams": [value: ComposerParameters];
  "refresh-catalog": [];
  send: [];
  enqueue: [];
  compact: [];
  "queue-edit": [action: QueueEdit, id?: string];
  "queue-refresh": [];
  answer: [inputId: string, answers: string[][]];
  steer: [turnId: string];
  interrupt: [];
  approve: [
    approved: boolean,
    reason?: string,
    editRevision?: string,
    task?: { revision: string; shareOutput: boolean },
    expectedApprovalId?: string,
    decision?: KnowledgeDecision | DocumentDecision,
  ];
  "switch-engine-new-session": [route: EngineRoute];
  "manage-ai": [section: AiSection];
  "open-cli-settings": [engine: DesktopAiCliEngineCode];
  "copy-code": [code: string];
}>();

const QUICK_TEMPLATES = computed<ReadonlyArray<{ title: string; prompt: string }>>(() => [
  {
    title: tAgent("梳理仓库架构与关键入口", "Summarize repo architecture"),
    prompt: tAgent(
      "请分析当前工作区代码结构、核心模块职责边界与构建测试命令，并输出清晰的架构摘要。",
      "Analyze this workspace structure, core module boundaries, and build/test commands, then summarize the architecture.",
    ),
  },
  {
    title: tAgent("审阅当前分支修改并补齐测试", "Review diff and add tests"),
    prompt: tAgent(
      "请检查当前分支尚未提交的代码改动，评估潜在边界问题并补充对应的单元测试。",
      "Review uncommitted changes on the current branch, identify edge cases, and add unit tests.",
    ),
  },
  {
    title: tAgent("规划特性实现方案 (Plan)", "Plan feature implementation"),
    prompt: tAgent(
      "请先在不修改文件的前提下，针对当前模块给出分步实施方案、涉及文件清单与验证计划。",
      "Without modifying files yet, draft a step-by-step plan, affected files, and verification steps for this module.",
    ),
  },
]);

const direct = computed(() => routeOf(props.composerParams) === "direct");
const custom = computed(() => props.composerParams.engine === "custom");
const model = computed(() =>
  props.catalog?.models.find((entry) =>
    props.composerParams.model
      ? entry.id === props.composerParams.model
      : !custom.value && entry.isDefault,
  ),
);
const locked = computed(
  () =>
    !props.canExecuteSession ||
    props.session?.archived ||
    props.loading ||
    props.sendingTurn ||
    props.queueBusy ||
    props.interrupting,
);
const imported = computed(() =>
  props.blocks.some((block) => block.payload?.type === "dev.history.connected"),
);
const canCompact = computed(
  () =>
    !props.mcpTool &&
    !props.browserEnabled &&
    !props.knowledge &&
    !props.sources?.length &&
    !props.attachments?.length &&
    !props.quotes?.length &&
    props.session?.externalSessionId &&
    props.catalog &&
    !props.composerParams.projectKey &&
    (props.catalog.engine === "codex" ||
      props.catalog.commands.some((cmd) => cmd.name === "compact")),
);
const accountLocked = computed(
  () =>
    !!(
      locked.value ||
      props.knowledge ||
      props.sources?.length ||
      props.quotes?.length ||
      props.attachments?.length
    ),
);
const queueNext = computed(() => props.running || !!props.queue?.items.length);
const canQueue = computed(
  () =>
    props.session &&
    props.queue &&
    !locked.value &&
    !props.mcpTool &&
    !props.browserEnabled &&
    !props.queueIssue &&
    !picker.value?.issue &&
    !props.catalogIssue &&
    !!props.promptDraft.trim(),
);
const efforts = computed(() =>
  props.composerParams.projectKey
    ? EFFORT_OPTIONS.map((item) => item.value)
    : (model.value?.efforts ?? []),
);
const modes = computed(() =>
  props.composerParams.projectKey
    ? MODE_OPTIONS.map((item) => item.value)
    : (props.catalog?.modes ?? []),
);
const promptInput = ref<HTMLTextAreaElement>();
watch(
  [promptInput, () => props.promptDraft],
  ([input]) => {
    if (!input || CSS.supports("field-sizing", "content")) return;
    input.style.height = "auto";
    input.style.height = input.scrollHeight + 2 + "px";
  },
  { flush: "post" },
);
const suggestions = ref<InstanceType<typeof ComposerSuggestions>>();
const quoting = ref(false);
const replyOrigins = computed(() => replyEngines(props.blocks));
const handoffSequence = ref<number>();
const handoffSource = computed<HandoffSource | undefined>(() =>
  props.session && handoffSequence.value && props.handoffApi && !props.running && !locked.value
    ? {
        session: props.session,
        sequence: handoffSequence.value,
        submitSegment: props.submitSegment,
        api: props.handoffApi,
        custom: !!props.canCustom,
      }
    : undefined,
);
watch(
  [
    () => props.quoteApi,
    () => props.session?.id,
    () => props.workspace?.id,
    () => props.composerParams.engine,
    locked,
  ],
  () => {
    quoting.value = false;
    handoffSequence.value = undefined;
  },
  { flush: "sync" },
);
function appendQuote(item: DraftQuote) {
  if (!locked.value && props.quoteApi && item.destination === props.composerParams.engine)
    emit("update:quotes", [...(props.quotes ?? []), item]);
  quoting.value = false;
}
const WorkflowModal = defineAsyncComponent(() => import("./WorkflowModal.vue"));
const workflowOpen = ref(false);
const workflowLocked = computed(
  () =>
    !!locked.value ||
    props.running ||
    props.waitingApproval ||
    !!props.queue?.items.length ||
    !!props.queueIssue ||
    !!props.queueAutomatic ||
    !!props.goal?.automatic.value,
);
watch([() => props.session?.id, () => props.workflowApi], () => {
  workflowOpen.value = false;
});
function workflowSent(session: DesktopDevSession) {
  workflowOpen.value = false;
  emit("workflow-sent", session);
}
const goalOpen = ref(false);
watch([() => props.session?.id, () => !!props.goal], () => {
  goalOpen.value = false;
});
const McpPicker = defineAsyncComponent(() => import("./McpPicker.vue"));
const mcpOpen = ref(false);
const canSelectMcp = computed(
  () =>
    props.mcpApi &&
    props.workspace &&
    props.composerParams.engine === "codex" &&
    !props.composerParams.projectKey &&
    props.composerParams.mode !== "auto" &&
    !props.browserEnabled &&
    !queueNext.value,
);
watch(
  [
    canSelectMcp,
    () => props.workspace?.id,
    () => props.session?.id,
    () => props.composerParams.engine,
    () => props.composerParams.model,
    () => props.composerParams.mode,
  ],
  () => {
    mcpOpen.value = false;
  },
  { flush: "sync" },
);
function selectMcp(tool?: DesktopDevMcpTool): void {
  if (!locked.value && (!tool || canSelectMcp.value)) emit("update:mcpTool", tool);
  mcpOpen.value = false;
}
const hooksVisible = computed(() =>
  props.composerParams.engine === "agy"
    ? !!props.canListAgyHooks
    : props.composerParams.engine === "codex" && !!props.canListHooks,
);
function openCliSettings(): void {
  if (isDesktopCliEngine(props.composerParams.engine)) {
    emit("open-cli-settings", props.composerParams.engine);
  }
}
const knowledgeOpen = ref(false);
const knowledgeCount = computed(() => knowledgeSize(props.knowledge?.items));
watch(
  () => [
    props.workspace?.id,
    props.session?.id,
    props.knowledgeApi,
    props.composerParams.engine,
    props.composerParams.projectKey,
    model.value?.id,
  ],
  () => {
    knowledgeOpen.value = false;
  },
);
const sourceCount = computed(() => props.sources?.reduce((sum, item) => sum + item.size, 0) ?? 0);
function trackInput(event: Event) {
  emit("update:promptDraft", (event.target as HTMLTextAreaElement).value);
  if (!(event as InputEvent).isComposing) suggestions.value?.track();
}
function insertMention() {
  const input = promptInput.value;
  if (!input || locked.value) return;
  const prefix = input.value.slice(0, input.selectionStart);
  const after = input.value.slice(input.selectionStart);
  const left = prefix + (prefix && !/\s$/u.test(prefix) ? " @" : "@");
  emit("update:promptDraft", left + (after && !/^\s/u.test(after) ? " " : "") + after);
  void nextTick(() => {
    input.focus();
    input.setSelectionRange(left.length, left.length);
    suggestions.value?.track();
  });
}
function removeSource(index: number) {
  emit(
    "update:sources",
    (props.sources ?? []).filter((_, i) => i !== index),
  );
}
const interactions = computed(() => currentInteractions(props.blocks));
const groups = computed(() =>
  props.running && !props.loading
    ? interactions.value.groups.filter((group) =>
        group.custom ? props.session?.engine === "custom" : props.session?.engine === "codex",
      )
    : [],
);
const questionId = ref("");
const mayAnswer = computed(
  () => props.canExecuteSession && (props.session?.engine !== "custom" || props.canWorkspaceTools),
);
watch(
  mayAnswer,
  (allowed) => {
    if (!allowed) questionId.value = "";
  },
  { flush: "sync" },
);
const opened = computed(() =>
  mayAnswer.value ? groups.value.find((item) => item.id === questionId.value) : undefined,
);
const steerTarget = computed(() =>
  props.running &&
  !props.knowledge &&
  !props.sources?.length &&
  !props.attachments?.length &&
  !props.quotes?.length &&
  props.session?.engine === "codex" &&
  props.canExecuteSession &&
  !props.waitingApproval &&
  !props.loading &&
  !interactions.value.protectedOutput &&
  !groups.value.some((g) => g.blocking)
    ? interactions.value.turnId
    : undefined,
);
const composerPlaceholder = computed(() => {
  if (!props.workspace)
    return tAgent(
      "请先在左侧选择或创建研发项目与工作区…",
      "Select or create a project and workspace on the left…",
    );
  if (!props.canExecuteSession)
    return tAgent(
      "当前账号仅可只读浏览会话记录（缺少 dev.session/execute 权限）",
      "Read-only mode (missing dev.session/execute permission)",
    );
  if (direct.value) return tAgent("输入要原样发送给模型的文本…", "Enter the exact text to send…");
  if (queueNext.value)
    return steerTarget.value
      ? tAgent(
          "追加指令影响本轮，Ctrl+Enter 排到下一轮…",
          "Steer current turn, or Ctrl+Enter to queue next…",
        )
      : tAgent(
          "输入下一轮指令，Ctrl+Enter 加入待发…",
          "Enter next turn prompt, Ctrl+Enter to queue…",
        );
  const hint = props.session
    ? tAgent("继续对话", "Continue conversation")
    : tAgent("描述你想完成的任务", "Describe what you want to build");
  if (props.composerParams.projectKey) return hint + "…";
  if (props.catalog?.engine === "codex")
    return (
      hint +
      tAgent("，输入 @ 引用文件、技能或插件…", ", type @ to mention files, skills or plugins…")
    );
  return (
    hint + (props.sourceApi ? tAgent("，输入 @ 引用文件…", ", type @ to mention files…") : "…")
  );
});
function steer() {
  if (steerTarget.value && !props.sendingTurn && props.promptDraft.trim())
    emit("steer", steerTarget.value);
}
function answer(inputId: string, answers: string[][]) {
  if (!props.answering && opened.value?.id === inputId) {
    if (!opened.value.custom) questionId.value = "";
    emit("answer", inputId, answers);
  }
}
function chooseModel(value: string) {
  const next = props.catalog?.models.find((item) => item.id === value);
  const params = props.composerParams;
  const effort = next?.efforts.includes(params.effort)
    ? params.effort
    : (next?.defaultEffort ?? next?.efforts[0] ?? params.effort);
  emit("update:composerParams", {
    ...params,
    model: value,
    mode: custom.value ? "plan" : params.mode,
    effort,
    workspaceTools: false,
    serviceTier: undefined,
  });
}
function insertCommand(command: string) {
  emit("update:promptDraft", command + " " + props.promptDraft);
  void nextTick(() => promptInput.value?.focus());
}
function selectAccount(projectKey: boolean) {
  emit("update:composerParams", {
    ...props.composerParams,
    projectKey,
    model: "",
    workspaceTools: false,
    serviceTier: undefined,
    effort: "medium",
    mode: "plan",
  });
}
const streamContainer = ref<HTMLElement>();
const approvalReason = ref("");

// Map block.id -> explicit user toggle state
const thinkingToggles = ref<Record<string, boolean>>({});
const toolToggles = ref<Record<string, boolean>>({});

const pendingApproval = computed<DesktopDevPendingApproval | null>(() =>
  props.waitingApproval && props.session?.pendingApproval ? props.session.pendingApproval : null,
);

const memberApproval = computed(() => isMemberRequest(pendingApproval.value));
const memberAlias = computed(() => memberIdentity(pendingApproval.value));
const knowledgeApproval = computed(() => pendingApproval.value?.kind === "workspace-knowledge");
const documentApproval = computed(() => pendingApproval.value?.kind === "workspace-document");
const canReviewRequest = computed(
  () =>
    !!(
      props.canWorkspaceTools &&
      props.session?.engine === "custom" &&
      props.session.model &&
      props.workspace &&
      props.workspace.id === props.session.workspaceId &&
      pendingApproval.value?.command
    ),
);
const canReviewKnowledge = computed(() => canReviewRequest.value && !!props.knowledgeApi);
const canReviewDocument = computed(() => canReviewRequest.value && !!props.documentApi);
const mcpApproval = computed(() => pendingApproval.value?.kind === "project-mcp");

const planApproval = computed(() => pendingApproval.value?.kind === "workspace-plan");
const workspaceApproval = computed(() => pendingApproval.value?.kind === "workspace-read");
const editApproval = computed(() => pendingApproval.value?.kind === "workspace-edit");
const resultApproval = computed(() => pendingApproval.value?.kind === "workspace-output");
const taskApproval = computed(
  () => resultApproval.value || pendingApproval.value?.kind === "workspace-run",
);
const reviewing = ref(false);
watch(
  () => props.approving,
  (busy, wasBusy) => {
    if (wasBusy && !busy) reviewing.value = false;
  },
);
watch(
  [
    () => pendingApproval.value?.approvalId,
    () => props.editApi,
    () => props.taskApi,
    () => props.documentAccessEpoch,
    () => props.documentApi,
    () => canReviewDocument.value,
    () => props.knowledgeApi,
    () => canReviewKnowledge.value,
    () => props.mcpApi,
    () => props.canUseBrowser,
    () => props.canApproveCurrent,
  ],
  () => {
    reviewing.value = false;
    approvalReason.value = "";
  },
  { flush: "sync" },
);
const editEnabled = computed(
  () =>
    custom.value &&
    props.composerParams.workspaceTools &&
    props.composerParams.mode === "accept-edits",
);
const taskEnabled = computed(
  () =>
    custom.value && props.composerParams.workspaceTools && props.composerParams.mode === "sandbox",
);
const canOfferBrowser = computed(
  () =>
    !direct.value &&
    props.canUseBrowser &&
    !queueNext.value &&
    !props.composerParams.projectKey &&
    !props.composerParams.workspaceTools &&
    props.composerParams.mode === "plan",
);
defineExpose({
  attachEvidence(file: File) {
    if (!direct.value) picker.value?.add([file]);
  },
});
const customNotice = computed(() => {
  if (taskEnabled.value)
    return tAgent(
      "可读取文件并发送给模型，允许申请一次离线测试。执行和结果回传分别确认。",
      "Reads can send files to the model. Approve one offline test and review its results separately. ",
    );
  if (editEnabled.value)
    return tAgent(
      "可读取文件并发送给模型，每次写入前需审阅差异。",
      "Reads can send files to the model. Review each patch before writing. ",
    );
  return props.composerParams.workspaceTools
    ? tAgent(
        "本轮可列目录、读取文件并将内容发给模型。",
        "This turn can list directories and send file contents to the model. ",
      )
    : tAgent("仅对话。", "Chat only. ");
});
const canOfferTask = computed(
  () =>
    props.taskApi &&
    props.canWorkspaceTools &&
    model.value?.workspaceTools &&
    custom.value &&
    props.catalog?.modes.includes("sandbox"),
);
const canOfferEdit = computed(
  () =>
    props.editApi &&
    props.canWorkspaceTools &&
    model.value?.workspaceTools &&
    custom.value &&
    props.catalog?.modes.includes("accept-edits"),
);
const approvalDisabled = computed(
  () =>
    !props.canApproveCurrent ||
    props.approving ||
    ((workspaceApproval.value || planApproval.value) && !props.canWorkspaceTools) ||
    (memberApproval.value && !memberAlias.value) ||
    (documentApproval.value && !canReviewDocument.value) ||
    (knowledgeApproval.value && !canReviewKnowledge.value) ||
    (mcpApproval.value && (!props.mcpApi || !pendingApproval.value?.command)) ||
    (taskApproval.value && !props.taskApi) ||
    (editApproval.value && !props.editApi),
);
const approvalAction = computed(() =>
  props.approving
    ? "提交裁决…"
    : documentApproval.value
      ? "选择文档范围"
      : knowledgeApproval.value
        ? "选择知识条目"
        : mcpApproval.value
          ? "核对工具参数"
          : memberApproval.value
            ? "核对成员申请"
            : taskApproval.value
              ? resultApproval.value
                ? "核对输出"
                : "核对任务"
              : planApproval.value
                ? "确认计划"
                : editApproval.value
                  ? "查看差异"
                  : workspaceApproval.value
                    ? "读取并发送"
                    : "批准执行",
);
const acpApproval = computed(() => {
  const kind = pendingApproval.value?.kind;
  return isDesktopCliEngine(kind) && kind !== "codex" ? routeName(kind) : undefined;
});
const approvalHeading = computed(() =>
  documentApproval.value
    ? "模型申请文档资料"
    : knowledgeApproval.value
      ? "项目知识检索申请"
      : mcpApproval.value
        ? "项目 MCP 工具申请"
        : memberApproval.value
          ? "Codex 成员审批"
          : taskApproval.value
            ? resultApproval.value
              ? "选择发给模型的内容"
              : "请审阅隔离任务"
            : planApproval.value
              ? "请审阅执行计划"
              : editApproval.value
                ? "请审阅文件修改"
                : workspaceApproval.value
                  ? "确认读取并发送给模型"
                  : "等待高危操作审批 (WaitingApproval)",
);
function toggleTools(mode: "sandbox" | "plan" | "accept-edits") {
  emit("update:browserEnabled", false);
  const enabled = !props.composerParams.workspaceTools || props.composerParams.mode !== mode;
  emit("update:composerParams", {
    ...props.composerParams,
    workspaceTools: enabled,
    mode: enabled ? mode : "plan",
  });
}
const approvalLabel = computed(() =>
  documentApproval.value
    ? "选区确认"
    : knowledgeApproval.value
      ? "逐条确认"
      : taskApproval.value
        ? "隔离执行"
        : planApproval.value
          ? "计划提议"
          : editApproval.value
            ? "文件编辑"
            : workspaceApproval.value
              ? "工作区只读"
              : pendingApproval.value?.kind === "fileChange" ||
                  pendingApproval.value?.kind === "member-fileChange"
                ? "文件补丁写入"
                : "宿主机命令执行",
);

function isThinkingExpanded(block: CoalescedSessionBlock, index: number): boolean {
  const explicit = thinkingToggles.value[block.id];
  if (explicit !== undefined) return explicit;
  return props.running && index === flow.value.rows.length - 1;
}

function toggleThinking(block: CoalescedSessionBlock, index: number): void {
  const current = isThinkingExpanded(block, index);
  thinkingToggles.value = {
    ...thinkingToggles.value,
    [block.id]: !current,
  };
}

const usageWindow = computed(() => contextWindow(props.blocks));
const compactions = computed(() =>
  compactionNotices(props.blocks, props.running || props.waitingApproval),
);
const modelFixed = computed(
  () =>
    !props.catalog ||
    !!props.knowledge ||
    !!props.quotes?.some((item) => item.target) ||
    (custom.value &&
      (!!props.session ||
        (!!model.value && (!!props.attachments?.length || !!props.quotes?.length)))),
);
const flow = computed(() => conversationFlow(props.blocks, props.running || props.waitingApproval));
function expanded(block: CoalescedSessionBlock, group = false) {
  return toolToggles.value[(group ? "group:" : "") + block.id] ?? block.id === focusedBlock.value;
}
function toggleTool(id: string, open: boolean) {
  // 读工具输出时保持当前视口，避免展开内容后自动跳回最后一条消息。
  if (open) stickToBottom.value = false;
  setExpanded(id, open);
  requestAnimationFrame(() =>
    requestAnimationFrame(() => {
      const el = streamContainer.value;
      if (el && el.scrollHeight === el.clientHeight) stickToBottom.value = true;
      else if (!open) handleStreamScroll();
    }),
  );
}
function setExpanded(id: string, open: boolean) {
  toolToggles.value[id] = open;
}
const visibleTarget = computed(() => {
  const hit = props.messageTarget;
  if (!hit) return;
  for (const records of flow.value.usage.values()) {
    if (
      records.some(
        (record) => record.startSequence <= hit.sequence && hit.sequence <= record.endSequence,
      )
    )
      return { ...hit, sequence: records.at(-1)!.startSequence };
  }
  return hit;
});

const {
  measure,
  visible,
  height,
  focused: focusedBlock,
  sticky: stickToBottom,
  onScroll: handleStreamScroll,
  onWheel,
  bottom: scrollToBottom,
} = useConversationWindow(
  streamContainer,
  computed(() => flow.value.rows),
  computed(() => props.session?.id),
  visibleTarget,
);
watch(
  () => props.session?.id,
  () => {
    approvalReason.value = "";
    toolToggles.value = {};
    thinkingToggles.value = {};
  },
);
watch(
  () => props.messageTarget,
  () => {
    const id = focusedBlock.value;
    if (!id) return;
    const items = flow.value.groups.get(id);
    if (!items) {
      setExpanded(id, true);
      return;
    }
    setExpanded("group:" + id, true);
    const hit = props.messageTarget?.sequence;
    const target = items.find((i) => hit != null && i.startSequence <= hit && hit <= i.endSequence);
    if (target) setExpanded(target.id, true);
  },
);
function updateParam<K extends keyof ComposerParameters>(
  key: K,
  value: ComposerParameters[K],
): void {
  emit("update:composerParams", {
    ...props.composerParams,
    [key]: value,
  });
}

function onEngineChange(route: EngineRoute): void {
  if (route === routeOf(props.composerParams)) return;
  if (props.session) {
    emit("switch-engine-new-session", route);
    return;
  }
  emit("update:mcpTool", undefined);
  emit("update:browserEnabled", false);
  emit("update:composerParams", selectRoute(route));
}

const recalled = ref<{ position: number; original: string; items: string[] }>();
function canRecall(block: CoalescedSessionBlock) {
  return (
    block.kind === "user" &&
    block.payload?.operation !== "compact" &&
    block.content.trim() !== "/compact" &&
    !!block.content.trim()
  );
}
function editPrompt(block: CoalescedSessionBlock) {
  if (locked.value || !canRecall(block)) return;
  recalled.value = undefined;
  const prefix = props.promptDraft ? props.promptDraft + "\n" : "";
  emit("update:promptDraft", prefix + block.content);
  void nextTick(() => {
    promptInput.value?.focus();
    promptInput.value?.setSelectionRange(prefix.length, prefix.length + block.content.length);
  });
}
function recallPrompt(previous: boolean) {
  if (locked.value) return;
  if (!recalled.value) {
    if (!previous) return;
    const items = props.blocks.filter(canRecall).map((block) => block.content);
    if (!items.length) return;
    recalled.value = { items, position: items.length, original: props.promptDraft };
  }
  const state = recalled.value;
  state.position = Math.max(0, state.position + (previous ? -1 : 1));
  const text = state.items[state.position];
  if (text === undefined) recalled.value = undefined;
  emit("update:promptDraft", text ?? state.original);
}
watch(
  [
    () => props.session?.id,
    () => props.workspace?.id,
    () => props.canExecuteSession,
    () => props.sendingTurn,
    () => props.session?.archived,
  ],
  () => {
    recalled.value = undefined;
  },
);
watch(
  () => props.promptDraft,
  (text) => {
    const state = recalled.value;
    if (state && state.items[state.position] !== text) recalled.value = undefined;
  },
);
function onComposerKeydown(event: KeyboardEvent): void {
  if (isCompositionKey(event)) return;
  if (suggestions.value?.keydown(event)) {
    event.preventDefault();
    return;
  }
  if (
    event.altKey &&
    !event.metaKey &&
    !event.ctrlKey &&
    (event.key === "ArrowUp" || event.key === "ArrowDown")
  ) {
    event.preventDefault();
    recallPrompt(event.key === "ArrowUp");
    return;
  }
  if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
    event.preventDefault();
    if (queueNext.value) {
      if (canQueue.value) emit("enqueue");
    } else if (
      !locked.value &&
      !picker.value?.issue &&
      !props.catalogIssue &&
      props.promptDraft.trim()
    ) {
      emit("send");
    }
  }
}

function applyTemplate(prompt: string): void {
  emit("update:promptDraft", prompt);
}

function handleApprove(
  approved: boolean,
  revision?: string,
  task?: { revision: string; shareOutput: boolean },
): void {
  if (
    approved &&
    (documentApproval.value ||
      knowledgeApproval.value ||
      mcpApproval.value ||
      memberApproval.value ||
      (taskApproval.value && !task))
  ) {
    reviewing.value = true;
    return;
  }
  if (approved && editApproval.value && !revision) {
    reviewing.value = true;
    return;
  }
  emit(
    "approve",
    approved,
    approvalReason.value,
    revision,
    task,
    pendingApproval.value?.approvalId,
  );
  approvalReason.value = "";
}
</script>

<template>
  <section
    class="dw-center-pane"
    @paste="picker?.receive($event)"
    @dragover.prevent
    @drop.prevent="picker?.receive($event)"
    aria-label="流式 Agent 对话与内联审批画布"
  >
    <NativeTeam
      v-if="session && !loading && (session.engine === 'agy' || session.engine === 'codex')"
      :key="session.id"
      :engine="session.engine"
      :blocks="blocks"
      @locate="emit('locate-native', $event)"
    />
    <!-- 流式事件消息画布 -->
    <div class="dw-scroll-frame">
      <div
        ref="streamContainer"
        class="dw-stream-canvas"
        data-testid="agent-stream-canvas"
        @scroll="handleStreamScroll"
        @wheel.passive="onWheel"
      >
        <div v-if="!workspace" class="dw-canvas-welcome">
          <div class="dw-welcome-card">
            <Sparkles :size="36" :stroke-width="1.5" />
            <h2>{{ tAgent("选择工作区，开始对话", "Select a workspace to start") }}</h2>
            <p>
              {{
                tAgent(
                  "在「项目与工作区」打开已有项目，或绑定一个 Git 仓库。",
                  "Open an existing project or bind a Git repository in Projects & Workspaces.",
                )
              }}
            </p>
          </div>
        </div>

        <div v-else-if="loading && blocks.length === 0" class="dw-canvas-welcome" role="status">
          <span>{{ tAgent("正在恢复持久会话事件流…", "Restoring session event stream…") }}</span>
        </div>

        <div v-else-if="direct && blocks.length === 0" class="dw-canvas-welcome">
          <div class="dw-welcome-card">
            <Bot :size="36" :stroke-width="1.5" />
            <h2>{{ routeName("direct") }}</h2>
            <p>{{ model?.name ?? tAgent("请在下方选择 API 模型", "Choose an API model below") }}</p>
            <p>
              {{
                tAgent(
                  "每条消息独立发送。需要上下文时，请把相关内容写在同一条消息里。",
                  "Messages are independent. Include any context you need in the same message.",
                )
              }}
            </p>
          </div>
        </div>
        <div v-else-if="blocks.length === 0" class="dw-canvas-welcome">
          <div class="dw-welcome-card">
            <Bot :size="36" :stroke-width="1.5" />
            <h2>
              {{
                tAgent(
                  `想在 ${project?.name || workspace.name} 中做什么？`,
                  `What would you like to do in ${project?.name || workspace.name}?`,
                )
              }}
            </h2>
            <p>
              <template v-if="workspace.branchName">{{ workspace.branchName }} · </template>
              {{ routeName(routeOf(composerParams)) }} ·
              {{ formatModeLabel(composerParams.mode) }}
            </p>
            <div v-if="canExecuteSession" class="dw-template-grid">
              <button
                v-for="tpl in QUICK_TEMPLATES"
                :key="tpl.title"
                type="button"
                class="dw-template-btn"
                @click="applyTemplate(tpl.prompt)"
              >
                <strong>{{ tpl.title }}</strong>
                <span>{{ tpl.prompt }}</span>
              </button>
            </div>
          </div>
        </div>

        <div v-else class="dw-event-list">
          <div class="dw-virtual-track" :style="{ height: height + 'px' }">
            <div
              v-for="{ block, index, start, key } in visible"
              :key="key"
              :ref="measure"
              class="dw-virtual-row"
              :class="{ 'dw-row-target': block.id === focusedBlock }"
              :data-index="index"
              :style="{ transform: 'translateY(' + start + 'px)' }"
            >
              <template v-if="compactions.has(block.id)">
                <div v-if="compactions.get(block.id)" class="dw-compressed" role="status">
                  {{ compactions.get(block.id) }}
                </div>
              </template>
              <!-- 用户消息 -->
              <article
                v-else-if="block.kind === 'user'"
                class="dw-msg-card dw-msg-user"
                :class="{ 'dw-search-target': block.id === focusedBlock }"
                data-testid="event-block-user"
              >
                <header class="dw-msg-head">
                  <span class="dw-role-label">
                    <User :size="14" />
                    <strong>你</strong>
                  </span>
                  <span class="dw-seq-meta dw-mono dw-num">
                    {{ formatShortTime(block.createdAt) }}
                  </span>
                  <button
                    v-if="canExecuteSession && !session?.archived && canRecall(block)"
                    type="button"
                    class="hw-icon"
                    aria-label="编辑重发"
                    :disabled="locked"
                    @click="editPrompt(block)"
                  >
                    <Pencil :size="14" />
                  </button>
                </header>
                <pre class="dw-user-text">{{ block.content }}</pre>
                <div
                  v-for="(label, index) in [
                    ...eventSources(block.payload?.references),
                    ...eventAttachments(block.payload?.attachments),
                    ...eventQuotes(block.payload?.quotes),
                  ]"
                  :key="label + index"
                  class="dw-source-path dw-mono"
                >
                  {{ label }}
                </div>
              </article>

              <!-- 可折叠的 thinking 推理思考块 -->
              <article
                v-else-if="block.kind === 'thinking'"
                class="dw-thinking-card"
                data-testid="event-block-thinking"
              >
                <button
                  type="button"
                  class="dw-thinking-toggle"
                  :aria-expanded="isThinkingExpanded(block, index)"
                  @click="toggleThinking(block, index)"
                >
                  <ChevronDown v-if="isThinkingExpanded(block, index)" :size="14" />
                  <ChevronRight v-else :size="14" />
                  <BrainCircuit :size="14" />
                  <span>{{ tAgent("推理思考过程", "Thinking") }}</span>
                  <span class="dw-seq-meta dw-mono dw-num">
                    #{{ block.startSequence
                    }}<template v-if="block.endSequence > block.startSequence"
                      >–{{ block.endSequence }}</template
                    >
                  </span>
                </button>
                <pre v-if="isThinkingExpanded(block, index)" class="dw-thinking-body">{{
                  block.content
                }}</pre>
              </article>

              <!-- 清晰的 Markdown & 代码 assistant 回复 -->
              <article
                v-else-if="block.kind === 'assistant'"
                class="dw-msg-card dw-msg-assistant"
                :class="{ 'dw-search-target': block.id === focusedBlock }"
                data-testid="event-block-assistant"
              >
                <header class="dw-msg-head">
                  <span class="dw-role-label">
                    <Bot :size="14" />
                    <strong>{{
                      session
                        ? session.engine === "custom"
                          ? routeName(routeOf(session))
                          : chatEngineName(replyOrigins.get(block.startSequence) ?? session.engine)
                        : "Agent 回复"
                    }}</strong>
                  </span>
                  <button
                    v-if="
                      !direct &&
                      canUseBrowser &&
                      !running &&
                      !locked &&
                      block.content.includes('```mistyberry-browser')
                    "
                    type="button"
                    class="button"
                    data-testid="review-page"
                    @click="emit('review-page', block.content)"
                  >
                    <Globe :size="14" />{{ tAgent("审阅验证计划", "Review page check") }}
                  </button>
                  <button
                    v-if="
                      !direct &&
                      handoffApi &&
                      session &&
                      quoteApi &&
                      !running &&
                      !locked &&
                      block.content.trim()
                    "
                    type="button"
                    class="hw-icon"
                    aria-label="交接回复"
                    data-testid="handoff-open"
                    @click="handoffSequence = block.startSequence"
                  >
                    <ArrowLeftRight :size="14" />
                  </button>
                </header>

                <AgentMarkdown :content="block.content" @copy-code="emit('copy-code', $event)" />
              </article>

              <TurnUsage
                v-else-if="flow.usage.has(block.id)"
                :reports="flow.usage.get(block.id)!"
                :expanded="expanded(block)"
                @toggle="setExpanded(block.id, !expanded(block))"
              />
              <ToolGroup
                v-else-if="flow.groups.has(block.id)"
                :items="flow.groups.get(block.id)!"
                :toggles="toolToggles"
                :expanded="expanded(block, true)"
                :target="focusedBlock === block.id ? messageTarget?.sequence : undefined"
                @toggle="toggleTool"
              />
              <AgentActivityCard
                v-else-if="block.kind === 'tool'"
                :block="block"
                :expanded="expanded(block)"
                @toggle="toggleTool(block.id, !expanded(block))"
              />
              <div
                v-else-if="block.kind === 'segment'"
                class="dw-status-strip"
                data-testid="event-block-segment"
              >
                <strong>{{ block.content }}</strong>
                <span class="dw-seq-meta dw-mono dw-num">#{{ block.startSequence }}</span>
              </div>
              <!-- 历史审批轨迹条 -->
              <div
                v-else-if="block.kind === 'approval'"
                class="dw-status-strip warning"
                data-testid="event-block-approval"
              >
                <ShieldAlert :size="14" />
                <span>{{ block.content }}</span>
                <span class="dw-seq-meta dw-mono dw-num">#{{ block.startSequence }}</span>
              </div>

              <!-- 错误状态记录块 -->
              <div
                v-else-if="block.kind === 'error'"
                class="dw-status-strip danger"
                data-testid="event-block-error"
              >
                <AlertTriangle :size="14" />
                <span>{{ block.content }}</span>
                <span class="dw-seq-meta dw-mono dw-num">#{{ block.startSequence }}</span>
              </div>

              <div
                v-else-if="
                  block.payload?.turnStatus === 'Unknown' || block.payload?.turnStatus === 'NotSent'
                "
                class="dw-status-strip warning dw-turn-recovery"
                data-testid="turn-recovery"
              >
                <AlertTriangle :size="14" />
                <div>
                  <strong>{{
                    block.payload.turnStatus === "Unknown" ? "结果未知" : "未发送"
                  }}</strong>
                  <div>{{ block.content }}</div>
                </div>
              </div>
              <div
                v-else-if="block.payload?.type === 'dev.steer.requested'"
                class="dw-msg-card dw-msg-user"
                :class="{ 'dw-search-target': block.id === focusedBlock }"
              >
                <strong>{{ tAgent("运行中追加", "Added during this turn") }}</strong>
                <pre class="dw-user-text">{{ block.content }}</pre>
                <button
                  v-if="canExecuteSession && !session?.archived && canRecall(block)"
                  type="button"
                  class="dw-reuse-prompt"
                  :disabled="locked"
                  aria-description="仅复用指令文本，引用需重新预览，保留已有草稿"
                  @click="editPrompt(block)"
                >
                  编辑重发
                </button>
              </div>
              <!-- 常规状态条 -->
              <div v-else class="dw-status-strip neutral" data-testid="event-block-status">
                <Terminal :size="14" />
                <span>{{ block.content }}</span>
                <span class="dw-seq-meta dw-mono dw-num">#{{ block.startSequence }}</span>
              </div>
            </div>
          </div>

          <div
            v-if="running && !waitingApproval && !groups.length"
            class="dw-running-indicator"
            role="status"
          >
            <span class="dw-pulse-dot" />
            <span>{{
              tAgent(
                "Agent 正在当前 Worktree 流式推理与执行中…",
                "Agent is streaming and executing in the active worktree…",
              )
            }}</span>
          </div>
        </div>
      </div>

      <!-- 滚动回底悬浮按钮 -->
      <button
        v-if="!stickToBottom && blocks.length > 0"
        type="button"
        class="button dw-scroll-bottom-btn"
        @click="scrollToBottom()"
      >
        <ArrowDown :size="14" />
        <span>回到底部</span>
      </button>
    </div>

    <div v-if="groups.length" class="dw-input-requests" aria-label="待回答的问题">
      <div v-for="group in groups" :key="group.id" class="dw-input-request">
        <div>
          <strong
            >{{ group.blocking ? "等待回答" : "可选回答" }} ·
            {{ group.questions.length }} 题</strong
          >
          <span>{{ group.questions[0]?.question }}</span>
        </div>
        <button
          class="button primary"
          type="button"
          :disabled="!mayAnswer || answering"
          data-testid="open-questions"
          @click="questionId = group.id"
        >
          回答
        </button>
      </div>
    </div>
    <AgentQuestionsModal
      v-if="opened"
      :key="opened.id"
      :group="opened"
      :busy="!!answering"
      @answer="answer"
      @cancel="questionId = ''"
    />
    <!-- 高危操作内联审批卡 (WaitingApproval) -->
    <section
      v-if="pendingApproval"
      :key="pendingApproval.approvalId"
      class="dw-approval-card"
      role="region"
      :aria-label="
        documentApproval
          ? '文档选区审批'
          : knowledgeApproval
            ? '项目知识检索审批'
            : planApproval
              ? '执行计划审批'
              : workspaceApproval
                ? '工作区读取审批'
                : '高危操作待审批卡片'
      "
      data-testid="inline-approval-card"
    >
      <div class="dw-approval-head">
        <span class="dw-approval-badge">
          <ShieldAlert :size="16" />
          <strong>{{
            acpApproval ? acpApproval + tAgent(" 工具审批", " tool approval") : approvalHeading
          }}</strong>
        </span>
        <span class="dw-tag" data-tone="warning">
          {{ acpApproval ? tAgent("仅限本次请求", "This request only") : approvalLabel }}
        </span>
        <span class="dw-spacer" />
        <span v-if="pendingApproval.requestedAt" class="dw-seq-meta dw-num">
          {{ formatShortTime(pendingApproval.requestedAt) }}
        </span>
      </div>

      <p class="dw-approval-title" :class="{ 'dw-plan-steps': planApproval }">
        {{
          "method" in pendingApproval &&
          pendingApproval.method === "item/permissions/requestApproval"
            ? tAgent(
                "允许 Codex 在本轮剩余时间访问网络？",
                "Allow network access for the rest of this turn?",
              )
            : pendingApproval.kind === "codex"
              ? tAgent(
                  "请核对本次 Codex 操作。批准仅对这次请求生效。",
                  "Review this Codex action. Approval applies once.",
                )
              : pendingApproval.title ||
                tAgent("请核对操作后再继续", "Review the action to continue")
        }}
      </p>

      <div v-if="pendingApproval.command" class="dw-approval-cmd dw-mono">
        {{ pendingApproval.command }}
      </div>

      <div v-if="pendingApproval.cwd || pendingApproval.description" class="dw-approval-meta-grid">
        <span v-if="pendingApproval.cwd" class="dw-mono dw-truncate">
          工作目录: {{ pendingApproval.cwd }}
        </span>
        <span v-if="pendingApproval.description">
          申请原因: {{ pendingApproval.description }}
        </span>
      </div>

      <p v-if="memberApproval && !memberAlias" class="dw-muted-hint">
        {{ tFeedback("memberAliasInvalid") }}
      </p>
      <div class="dw-approval-actions">
        <input
          v-if="
            canApproveCurrent &&
            !isDesktopCliEngine(pendingApproval.kind) &&
            !mcpApproval &&
            !knowledgeApproval &&
            !documentApproval
          "
          v-model="approvalReason"
          type="text"
          class="dw-approval-note"
          :disabled="approving"
          placeholder="可选审批或拒绝备注说明…"
          aria-label="审批备注"
        />
        <span v-else-if="!canApproveCurrent" class="dw-muted-hint">
          当前账号未授予 <code class="dw-inline-code">dev.session/approve</code> 审批权限
        </span>
        <span v-if="documentApproval && !canReviewDocument" role="status"
          >无法核对当前工作区或文档权限，请刷新。</span
        >
        <span v-if="knowledgeApproval && !canReviewKnowledge" role="status"
          >请核对知识权限和会话模型，当前只能拒绝。</span
        >
        <span v-if="mcpApproval && (!mcpApi || !pendingApproval.command)" role="status"
          >缺少项目工具权限或完整参数，只能拒绝。</span
        >
        <div class="dw-approval-btns">
          <button
            type="button"
            class="button dw-btn-danger-soft"
            :disabled="!canApproveCurrent || approving"
            data-testid="reject-action-btn"
            @click="handleApprove(false)"
          >
            <X :size="14" />
            <span>拒绝</span>
          </button>
          <button
            type="button"
            class="button primary"
            :disabled="approvalDisabled"
            data-testid="approve-action-btn"
            @click="handleApprove(true)"
          >
            <Check :size="14" />
            <span>{{ approvalAction }}</span>
          </button>
        </div>
      </div>
    </section>

    <FormModal
      v-if="
        reviewing &&
        mcpApproval &&
        pendingApproval &&
        pendingApproval.command &&
        mcpApi &&
        canApproveCurrent
      "
      :key="pendingApproval.approvalId"
      open
      title="核对项目 MCP 工具参数"
      confirm-text="执行并回传文本"
      :busy="approving"
      :show-reset="false"
      @cancel="reviewing = false"
      @confirm="emit('approve', true, '', undefined, undefined, pendingApproval.approvalId)"
    >
      <strong>{{ pendingApproval.title }}</strong>
      <pre class="dw-mcp-arguments dw-mono">{{ pendingApproval.command }}</pre>
      <p>
        工具以本机账号执行一次，可能读取或修改文件。请确认参数中没有秘密，且允许将结果文本发送给
        {{ session?.engine }} 的 {{ session?.model }}。超过 8192 个字符的结果不会回传。
      </p>
    </FormModal>
    <DocumentApprovalModal
      v-if="
        reviewing &&
        documentApproval &&
        canReviewDocument &&
        canApproveCurrent &&
        documentApi &&
        session?.model &&
        workspace &&
        pendingApproval?.command
      "
      :key="pendingApproval.approvalId"
      :api="documentApi"
      :workspace-id="workspace.id"
      :model="session.model"
      :query="pendingApproval.command"
      :description="pendingApproval.description"
      :busy="approving"
      @cancel="reviewing = false"
      @confirm="
        emit('approve', true, undefined, undefined, undefined, pendingApproval.approvalId, $event)
      "
    />
    <KnowledgeApprovalModal
      v-if="
        reviewing &&
        knowledgeApproval &&
        canReviewKnowledge &&
        canApproveCurrent &&
        knowledgeApi &&
        session?.model &&
        workspace &&
        pendingApproval?.command
      "
      :key="pendingApproval.approvalId"
      :api="knowledgeApi"
      :project-id="workspace.projectId"
      :workspace-id="workspace.id"
      :model="session.model"
      :query="pendingApproval.command"
      :approval-id="pendingApproval.approvalId"
      :description="pendingApproval.description"
      :busy="approving"
      @cancel="reviewing = false"
      @confirm="
        emit('approve', true, undefined, undefined, undefined, pendingApproval.approvalId, $event)
      "
    />
    <MemberApprovalModal
      v-if="reviewing && memberApproval && memberAlias && pendingApproval && canApproveCurrent"
      :key="pendingApproval.approvalId"
      :request="pendingApproval"
      :busy="approving"
      @cancel="reviewing = false"
      @confirm="emit('approve', true, approvalReason, undefined, undefined, $event)"
    />
    <WorkspaceTaskModal
      v-if="reviewing && taskApproval && pendingApproval && taskApi && session && canApproveCurrent"
      :api="taskApi"
      :session-id="session.id"
      :approval-id="pendingApproval.approvalId"
      :result="resultApproval"
      :busy="approving"
      :description="pendingApproval.description"
      @cancel="reviewing = false"
      @confirm="handleApprove(true, undefined, $event)"
    />
    <WorkspaceEditModal
      v-if="reviewing && editApproval && pendingApproval && editApi && session && canApproveCurrent"
      :api="editApi"
      :session-id="session.id"
      :approval-id="pendingApproval.approvalId"
      :busy="approving"
      @cancel="reviewing = false"
      @confirm="handleApprove(true, $event)"
    />
    <!-- 底部输入控制舱 -->
    <p v-if="session?.archived" class="dw-archive-note" role="status">
      会话已归档。请在左侧「归档」中恢复后继续对话。
    </p>
    <footer v-else class="dw-composer-dock" aria-label="Agent 提示词与推理参数控制舱">
      <AgentTurnQueue
        v-if="session && canExecuteSession"
        :key="session.id"
        :custom-model="
          custom ? model?.name || tAgent('API 模型不可用', 'API model unavailable') : undefined
        "
        :state="queue"
        :automatic="queueAutomatic"
        :busy="queueBusy"
        :issue="queueIssue"
        @edit="(action, id) => emit('queue-edit', action, id)"
        @refresh="emit('queue-refresh')"
      />
      <div v-if="workspace && canExecuteSession" class="dw-chat-context">
        <span v-if="catalogIssue" role="status">{{ catalogIssue }}</span>
        <span v-if="composerParams.projectKey" role="status"
          >兼容模式 · 使用项目密钥，可能计费</span
        >
        <span v-if="mcpTool">项目 MCP · {{ mcpTool.name }}</span>
        <span v-if="goal?.automatic.value">目标续发中</span>
        <span v-if="custom" role="status" class="dw-catalog-note">
          <strong>{{ routeName(routeOf(composerParams)) }}</strong> ·
          <template v-if="direct">{{ directNotice() }}</template>
          <template v-else
            >{{ customNotice
            }}{{
              composerParams.skipHistory
                ? tAgent(
                    "仅带编程指令和本轮内容，可能计费。",
                    "Includes coding instructions and this turn only. Charges may apply.",
                  )
                : tAgent(
                    "发送编程指令、本轮内容和最近最多 12 轮完整问答。每轮最多 6 次推理，可能计费。",
                    "Sends coding instructions, this message and up to 12 recent exchanges. Up to 6 model calls per turn. Charges may apply.",
                  )
            }}</template
          >
        </span>
        <span v-if="browserEnabled" class="dw-catalog-note">{{
          tAgent("本轮仅请求验证计划，审阅后才运行", "Request a plan only. Review before running.")
        }}</span>
      </div>
      <MessageQuoteModal
        v-if="handoffSource && quoteApi && workspace"
        :api="quoteApi"
        :sessions="[handoffSource.session]"
        :preferred="handoffSource.session.id"
        :handoff="handoffSource"
        :destination="handoffSource.session.engine"
        :existing="[]"
        :workspace-id="workspace.id"
        @handoff="
          emit('handoff', $event);
          handoffSequence = undefined;
        "
        @cancel="handoffSequence = undefined"
      />
      <MessageQuoteModal
        v-if="quoting && quoteApi && workspace && sessions"
        :api="quoteApi"
        :sessions="sessions"
        :destination="composerParams.engine"
        :existing="quotes ?? []"
        :source-size="knowledgeCount + sourceCount + attachmentSize(attachments)"
        :workspace-id="workspace.id"
        @confirm="appendQuote"
        @cancel="quoting = false"
      />
      <WorkflowModal
        v-if="workflowOpen && workflowApi && session"
        :key="session.id"
        :api="workflowApi"
        :session-id="session.id"
        :locked="workflowLocked"
        @cancel="workflowOpen = false"
        @sent="workflowSent"
      />
      <GoalModal
        v-if="goalOpen && goal && session"
        :key="session.id"
        :goal="goal"
        :engine="session.engine"
        :model="session.model"
        :locked="!!locked || running || !!queue?.items.length || !!queueIssue"
        @cancel="goalOpen = false"
      />
      <McpPicker
        v-if="mcpOpen && canSelectMcp && workspace && mcpApi"
        :api="mcpApi"
        :extensions="extensionApi"
        :can-manage="canManageExtensions"
        :workspace-id="workspace.id"
        :locked="!!locked"
        @cancel="mcpOpen = false"
        @select="selectMcp"
      />
      <KnowledgeModal
        v-if="knowledgeOpen && knowledgeApi && workspace && !composerParams.projectKey"
        :api="knowledgeApi"
        :workspace-id="workspace.id"
        :project-id="workspace.projectId"
        :engine="composerParams.engine"
        :model="model?.id"
        :model-name="model?.name"
        :existing="knowledge"
        :other="sourceCount + quoteSize(quotes) + attachmentSize(attachments)"
        :locked="!!locked"
        @cancel="knowledgeOpen = false"
        @invalidate="emit('update:knowledge', undefined)"
        @confirm="
          emit('update:knowledge', $event);
          knowledgeOpen = false;
        "
      />
      <div v-if="knowledge || sources?.length || quotes?.length" class="dw-source-chips">
        <button
          v-if="knowledge"
          type="button"
          class="button"
          :disabled="locked"
          aria-label="移除项目知识"
          @click="emit('update:knowledge', undefined)"
        >
          知识 {{ knowledge.items.length }} 条 <X :size="14" />
        </button>
        <span
          >文件 {{ sources?.length ?? 0 }} / 8 · 摘录 {{ quotes?.length ?? 0 }} / 4 ·
          {{ knowledgeCount + sourceCount + quoteSize(quotes) + attachmentSize(attachments) }} /
          32000 字符</span
        >
        <button
          v-for="(quote, index) in quotes"
          :key="quote.reference.revision"
          type="button"
          class="button"
          :disabled="locked"
          :aria-label="'移除 ' + quote.label"
          @click="
            emit(
              'update:quotes',
              (quotes ?? []).filter((_, i) => index !== i),
            )
          "
        >
          <span class="dw-truncate">{{ quote.label }}</span
          ><X :size="14" />
        </button>
        <button
          v-for="(source, index) in sources"
          :key="source.reference.revision"
          type="button"
          class="button"
          :disabled="locked"
          :aria-label="'移除 ' + sourceLabel(source.reference)"
          @click="removeSource(index)"
        >
          <span class="dw-truncate dw-mono">{{ sourceLabel(source.reference) }}</span
          ><X :size="14" />
        </button>
      </div>
      <ComposerSuggestions
        v-if="!direct && workspace && !composerParams.projectKey && canExecuteSession"
        :key="workspace.id + '/' + session?.id"
        ref="suggestions"
        :workspace-id="workspace.id"
        :existing="sources ?? []"
        :quote-size="knowledgeCount + quoteSize(quotes) + attachmentSize(attachments)"
        :api="sourceApi"
        :plugin-api="composerParams.engine === 'codex' ? extensionApi : undefined"
        :catalog="catalog"
        :input="promptInput"
        :locked="!!locked"
        :compact="!!canCompact && !queueNext"
        :draft="promptDraft"
        @edit="emit('update:promptDraft', $event)"
        @add="emit('update:sources', [...(sources ?? []), $event])"
        @extensions="openCliSettings"
        @compact="emit('compact')"
      />
      <div class="dw-chat-box">
        <AttachmentPicker
          v-if="
            !direct && attachmentApi && workspace && canExecuteSession && !composerParams.projectKey
          "
          ref="picker"
          :key="workspace.id + '/' + (session?.id ?? 'new')"
          :can-media="canMedia"
          :draft-text="promptDraft"
          @draft="emit('update:promptDraft', $event)"
          :api="attachmentApi"
          :workspace-id="workspace.id"
          :existing="attachments ?? []"
          :locked="!!locked"
          :destination="composerParams.engine"
          :model="model?.id"
          :inputs="model?.inputs"
          :characters="knowledgeCount + sourceCount + quoteSize(quotes)"
          @change="emit('update:attachments', $event)"
          @focus="promptInput?.focus()"
        />
        <textarea
          ref="promptInput"
          class="dw-prompt-textarea"
          rows="1"
          :disabled="!workspace || !canExecuteSession || sendingTurn"
          :value="promptDraft"
          :placeholder="composerPlaceholder"
          aria-label="研发指令输入框"
          aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown Control+Enter Meta+Enter"
          data-testid="prompt-textarea"
          @input="trackInput"
          @click="suggestions?.track()"
          @blur="suggestions?.blur()"
          @keyup.left="suggestions?.track()"
          @keyup.right="suggestions?.track()"
          @keydown="onComposerKeydown"
        />

        <div class="dw-composer-controls">
          <div class="dw-chat-actions" v-if="workspace && canExecuteSession">
            <template v-if="!direct && !composerParams.projectKey">
              <AttachmentButton
                v-if="
                  !direct &&
                  attachmentApi &&
                  workspace &&
                  canExecuteSession &&
                  !composerParams.projectKey
                "
                :locked="!!locked"
                :expanded="picker?.library"
                @choose="picker?.choose()"
                @manage="picker?.toggleLibrary()"
              />
            </template>
            <PermissionPicker
              v-if="!custom"
              :mode="composerParams.mode"
              :modes="modes"
              :disabled="!!locked || !modes.length"
              :codex="composerParams.engine === 'codex'"
              @choose="updateParam('mode', $event)"
            />
            <template v-if="!direct && !composerParams.projectKey">
              <button
                v-if="quoteApi && sessions?.length"
                type="button"
                class="hw-icon"
                :disabled="locked || (quotes?.length ?? 0) >= 4"
                aria-label="引用对话"
                @click="quoting = true"
              >
                <MessagesSquare :size="16" />
              </button>
              <button
                v-if="sourceApi || catalog?.engine === 'codex'"
                type="button"
                class="hw-icon"
                :disabled="locked"
                aria-label="引用文件、技能或插件"
                @click="insertMention"
              >
                <AtSign :size="16" />
              </button>
            </template>
            <ConversationOptions
              :key="[workspace.id, session?.id, composerParams.engine].join('/')"
              :catalog="catalog"
              :engine="composerParams.engine"
              :has-session="!!session"
              :api-mode="composerParams.apiMode"
              @manage="emit('manage-ai', $event)"
              :can-custom="canCustom"
              :engine-locked="accountLocked || queueNext"
              :account-available="!!(!custom && project?.apiKeySecretReference && !imported)"
              :account-locked="accountLocked"
              @engine="onEngineChange"
              @account="selectAccount"
              :project-key="!!composerParams.projectKey"
              :loading="catalogLoading"
              :locked="!!locked"
              :sending="sendingTurn"
              @refresh="emit('refresh-catalog')"
              @insert="insertCommand"
            >
              <template #default="{ close }">
                <button
                  v-if="!direct && custom && session"
                  type="button"
                  data-testid="skip-history"
                  :aria-pressed="!!composerParams.skipHistory"
                  :disabled="locked"
                  @click="
                    emit('update:composerParams', {
                      ...composerParams,
                      skipHistory: !composerParams.skipHistory,
                    })
                  "
                >
                  <History :size="16" />
                  {{
                    composerParams.skipHistory
                      ? tAgent("本轮已排除历史", "History excluded this turn")
                      : tAgent("本轮不带历史", "Exclude history this turn")
                  }}
                </button>
                <button
                  v-if="!direct && custom && canWorkspaceTools && model?.workspaceTools"
                  data-testid="workspace-tools-toggle"
                  type="button"
                  aria-label="本轮工作区工具"
                  :aria-pressed="!!composerParams.workspaceTools && !editEnabled && !taskEnabled"
                  :disabled="locked"
                  @click="toggleTools('plan')"
                >
                  <FileSearch :size="16" />
                  {{
                    composerParams.workspaceTools && !editEnabled && !taskEnabled
                      ? "只读工具已开启"
                      : "开启只读工具"
                  }}
                </button>
                <button
                  v-if="!direct && canOfferEdit"
                  data-testid="workspace-edit-toggle"
                  type="button"
                  :aria-pressed="!!editEnabled"
                  :disabled="locked"
                  aria-description="本轮允许模型提议补丁，逐次审阅后写入"
                  @click="toggleTools('accept-edits')"
                >
                  <FilePenLine :size="16" />
                  {{
                    editEnabled
                      ? tAgent("补丁审阅已开启", "Patch review enabled")
                      : tAgent("允许提议补丁", "Allow patches")
                  }}
                </button>
                <button
                  v-if="!direct && canOfferTask"
                  data-testid="workspace-task-toggle"
                  type="button"
                  :aria-pressed="!!taskEnabled"
                  :disabled="locked"
                  aria-description="仅本轮允许在临时副本离线运行，执行前后分别确认"
                  @click="toggleTools('sandbox')"
                >
                  <SquareTerminal :size="16" />
                  {{ taskEnabled ? "隔离任务已开启" : "允许隔离任务" }}
                </button>
                <button
                  v-if="canOfferBrowser && !mcpTool"
                  type="button"
                  :aria-pressed="!!browserEnabled"
                  :disabled="locked"
                  data-testid="browser-toggle"
                  aria-description="仅本轮允许请求一次预览。执行前选择本机端口并确认操作。"
                  @click="emit('update:browserEnabled', !browserEnabled)"
                >
                  <Globe :size="14" />{{
                    browserEnabled
                      ? tAgent("已请求页面验证计划", "Page plan requested")
                      : tAgent("请求页面验证计划", "Suggest a page check")
                  }}
                </button>
                <button
                  v-if="workflowApi && session"
                  type="button"
                  data-testid="workflow-open"
                  @click="
                    close();
                    workflowOpen = true;
                  "
                >
                  <Workflow :size="16" />
                  项目工作流
                  <ChevronRight :size="14" />
                </button>
                <button
                  v-if="!direct && goal && session"
                  type="button"
                  data-testid="goal-open"
                  :aria-pressed="!!goal.automatic.value"
                  @click="
                    close();
                    goalOpen = true;
                    goal.refresh();
                  "
                >
                  <Target :size="16" />
                  {{ goal.automatic.value ? "目标续发中" : "会话目标" }}
                  <span v-if="goal.current.value?.objective"
                    >{{ goal.current.value.usedTurns }}/{{ goal.current.value.maxTurns }}</span
                  >
                  <ChevronRight :size="14" />
                </button>
                <button
                  v-if="!direct && knowledgeApi && workspace && !composerParams.projectKey"
                  type="button"
                  data-testid="project-knowledge"
                  :disabled="locked"
                  @click="
                    close();
                    knowledgeOpen = true;
                  "
                >
                  <BookOpen :size="16" /> 项目知识{{
                    knowledge ? " · " + knowledge.items.length : ""
                  }}
                  <ChevronRight :size="14" />
                </button>
                <button
                  v-if="canSelectMcp || mcpTool"
                  type="button"
                  :aria-pressed="!!mcpTool"
                  :disabled="locked"
                  @click="
                    close();
                    mcpTool ? selectMcp() : (mcpOpen = true);
                  "
                >
                  <Plug :size="16" />
                  {{ mcpTool ? "取消 MCP · " + mcpTool.name : "项目 MCP" }}
                  <ChevronRight :size="14" />
                </button>
                <button
                  v-if="extensionApi && !custom"
                  type="button"
                  data-testid="engine-extensions"
                  :aria-description="
                    hooksVisible
                      ? '前往 AI 配置管理本机 MCP 服务、插件与钩子'
                      : '前往 AI 配置管理本机 MCP 服务与插件'
                  "
                  @click="
                    close();
                    openCliSettings();
                  "
                >
                  <Blocks :size="16" />
                  {{ hooksVisible ? "MCP、插件与钩子" : "MCP 与插件" }}
                  <ChevronRight :size="14" />
                </button>
              </template>
            </ConversationOptions>
          </div>
          <div class="dw-model-actions">
            <ContextIndicator
              v-if="session && !custom"
              :usage="usageWindow"
              :compact="!!canCompact"
              :disabled="locked || queueNext"
              @compact="emit('compact')"
            />
            <ModelPicker
              :key="composerParams.engine"
              :models="catalog?.models ?? []"
              :model="model"
              :manual="!!composerParams.projectKey"
              :manual-value="composerParams.model"
              :fallback="
                composerParams.model ||
                (custom
                  ? tAgent('选择 API 模型', 'Choose API model')
                  : composerParams.projectKey
                    ? '项目默认'
                    : '选择模型')
              "
              :efforts="efforts"
              :effort="composerParams.effort"
              :tier="composerParams.serviceTier"
              :locked="!!locked"
              :fixed="modelFixed"
              @model="
                composerParams.projectKey ? updateParam('model', $event) : chooseModel($event)
              "
              @effort="updateParam('effort', $event)"
              @tier="updateParam('serviceTier', $event)"
            />
          </div>
          <div class="dw-composer-cta">
            <span
              v-if="session && (running || waitingApproval)"
              class="dw-tag"
              :data-tone="formatSessionStatusMeta(session.status).tone"
            >
              {{ formatSessionStatusMeta(session.status).label }}
            </span>
            <button
              v-if="steerTarget"
              class="button primary"
              type="button"
              :disabled="sendingTurn || interrupting || !promptDraft.trim()"
              data-testid="steer-turn-btn"
              @click="steer"
            >
              {{ sendingTurn ? tAgent("追加中…", "Sending…") : tAgent("追加指令", "Steer") }}
            </button>
            <button
              v-if="queueNext"
              type="button"
              class="button"
              :disabled="!canQueue"
              aria-description="完成当前轮次后按顺序发送 (Ctrl+Enter)"
              data-testid="enqueue-turn-btn"
              @click="emit('enqueue')"
            >
              {{ tAgent("加入待发", "Queue") }}
            </button>
            <button
              v-if="running"
              type="button"
              class="button dw-btn-danger-soft"
              :disabled="!canExecuteSession || interrupting"
              data-testid="interrupt-turn-btn"
              @click="emit('interrupt')"
            >
              <Square :size="14" />
              <span>{{
                interrupting ? tAgent("中断中…", "Stopping…") : tAgent("中断轮次", "Stop")
              }}</span>
            </button>
            <button
              v-else-if="!queueNext"
              type="button"
              class="button primary dw-chat-send"
              :aria-label="sendingTurn ? '发送中' : '发送'"
              :disabled="
                !workspace || locked || !!picker?.issue || !!catalogIssue || !promptDraft.trim()
              "
              data-testid="send-turn-btn"
              @click="emit('send')"
            >
              <ArrowUp :size="18" />
            </button>
          </div>
        </div>
      </div>
    </footer>
  </section>
</template>

<style scoped>
.dw-mcp-arguments {
  max-height: 38vh;
  overflow: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
</style>
