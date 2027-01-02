<script lang="ts">
export interface CodeRunTarget {
  id: string;
  name: string;
  kind: string;
  group: string;
  subGroup: string | null;
  relativePath: string;
  cwdRelativePath: string;
  adapterId: string | null;
  commandPreview: string;
  packageManager: string | null;
  scriptName: string | null;
  defaultArgs: string[];
  env: Record<string, string>;
  urls: string[];
  canDebug: boolean;
}

export interface CodeRunSession {
  sessionId: string;
  targetId: string;
  rootPath: string;
  name: string;
  status: string;
  pid: number | null;
  exitCode: number | null;
  startedAtMs: number;
}

export interface CodeRunApi {
  listTargets(rootPath: string): Promise<{ rootPath?: string; items: CodeRunTarget[] }>;
  openRunStream(input: {
    rootPath: string;
    targetId: string;
    extraArgs?: string;
  }): Promise<{ wsUrl: string } | WebSocket>;
  listSessions?(rootPath: string): Promise<{ items: CodeRunSession[] }>;
  stopSession?(sessionId: string): Promise<unknown>;
}

const configurations = new Map<string, CodeRunTarget[]>();
let configurationId = 0;
</script>

<script setup lang="ts">
import {
  ArrowDownToLine,
  ArrowUpFromLine,
  Braces,
  Bug,
  ChevronDown,
  ChevronRight,
  CircleDot,
  CircleOff,
  CodeXml,
  FileCode2,
  FlaskConical,
  Folder,
  Layers,
  ListTree,
  Package,
  Pause,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Send,
  Settings2,
  Square,
  SquareTerminal,
  StepForward,
  Trash2,
  X,
} from "lucide-vue-next";
import {
  computed,
  markRaw,
  nextTick,
  onBeforeUnmount,
  onMounted,
  provide,
  reactive,
  ref,
  shallowRef,
  watch,
} from "vue";
import { AppPageTransition, useAppFeedback } from "@mistyberry/desktop-sdk";
import { DapSessionClient } from "../helpers/dapClient";
import type {
  DapApi,
  DapBreakpoint,
  DapConsoleEntry,
  DapLaunchConfig,
  DapScope,
  DapSessionState,
  DapStackFrame,
  DapStoppedEvent,
  DapThread,
  DapVariable,
  DapWatchItem,
} from "../helpers/dapClient";
import type { LspServerItem } from "../helpers/lspClient";
import { resolveWebSocketUrl } from "../helpers/lspClient";
import VariableTreeItem from "./VariableTreeItem.vue";

type Location = { relativePath: string; line: number };
type Tab = "variables" | "console" | "output" | "watches";
type Mode = "run" | "debug";
type Assignment = {
  variablesReference: number;
  name: string;
  value: string;
  onDone: (ok: boolean, error?: string) => void;
};
const props = defineProps<{
  rootPath: string;
  canWrite: boolean;
  api: DapApi;
  runApi: CodeRunApi;
  activeFilePath: string | null;
  breakpoints: readonly DapBreakpoint[];
  lspServers?: readonly LspServerItem[];
}>();
const emit = defineEmits<{
  "toggle-breakpoint": [relativePath: string, line: number];
  "update-breakpoint": [payload: Location & { enabled?: boolean; condition?: string }];
  "remove-breakpoint": [relativePath: string, line: number];
  "reveal-frame": [location: Location & { column: number }];
  "open-file": [relativePath: string];
  "debug-context": [
    context: {
      isPaused: boolean;
      rootPath: string;
      activeFrameId: number | null;
      client: DapSessionClient | null;
      stoppedLocation: Location | null;
      localVariables: DapVariable[];
    },
  ];
  "stopped-location": [location: Location | null];
}>();

const english = ref(
  typeof document !== "undefined" && document.documentElement.lang.startsWith("en"),
);
function t(zh: string, en: string) {
  return english.value ? en : zh;
}
provide("debugTranslate", t);
const tab = ref<Tab>("console");
const tabs = computed(
  () =>
    [
      { key: "variables", label: t("线程和变量", "Threads & variables"), icon: ListTree },
      { key: "console", label: t("控制台", "Console"), icon: SquareTerminal },
      { key: "output", label: t("调试输出", "Debug output"), icon: Bug },
      { key: "watches", label: t("断点与监视", "Breakpoints & watches"), icon: CircleOff },
    ] as const,
);
const dockFeedback = useAppFeedback();
function message(reason: unknown) {
  return reason instanceof Error ? reason.message : String(reason);
}
const discovered = ref<CodeRunTarget[]>([]);
const custom = ref<CodeRunTarget[]>([]);
const targets = computed(() => [...discovered.value, ...custom.value]);
const selected = ref("");
const collapsed = reactive(new Set<string>());
const refreshing = ref(false);
const pending = ref(false);
const modes = reactive(new Map<string, Mode>());
const failures = reactive(new Set<string>());
const debugTarget = shallowRef<CodeRunTarget | null>(null);
const client = shallowRef<DapSessionClient | null>(null);
const state = ref<DapSessionState>("idle");
const paused = computed(() => state.value === "stopped");
const debugVisible = computed(() => debugTarget.value || tab.value !== "console");
const stopOnEntry = ref(false);
const muted = ref(false);
const settings = ref(false);
const groups = computed(() => {
  const net = t(".NET 项目", ".NET projects");
  const node = t("Node.js 脚本", "Node.js scripts");
  const own = t("自定义配置", "Custom configurations");
  const buckets = new Map<string, Map<string, CodeRunTarget[]>>();
  for (const item of targets.value) {
    const name = custom.value.includes(item)
      ? own
      : item.kind.startsWith("dotnet")
        ? net
        : ["npm-script", "node-file"].includes(item.kind)
          ? node
          : item.group || t("其他", "Other");
    const group = buckets.get(name) ?? new Map<string, CodeRunTarget[]>();
    const folder = item.subGroup || (name === node ? item.cwdRelativePath || "package.json" : "");
    const list = group.get(folder) ?? [];
    list.push(item);
    group.set(folder, list);
    buckets.set(name, group);
  }
  return [...new Set([net, node, ...buckets.keys(), own])]
    .filter((name) => buckets.has(name) || name === own)
    .map((name) => ({
      name,
      sections: [...(buckets.get(name) ?? [])].map(([folder, items]) => ({
        folder,
        items,
        key: name + "/" + folder,
      })),
    }));
});
function fold(key: string) {
  if (collapsed.has(key)) collapsed.delete(key);
  else collapsed.add(key);
}
let refreshId = 0;
async function refresh() {
  const id = ++refreshId;
  refreshing.value = true;
  try {
    const reply = props.rootPath ? await props.runApi.listTargets(props.rootPath) : { items: [] };
    if (id !== refreshId) return;
    discovered.value = reply.items;
    if (!targets.value.some((item) => item.id === selected.value)) {
      selected.value =
        targets.value.find((item) => item.relativePath === props.activeFilePath)?.id ??
        targets.value[0]?.id ??
        "";
    }
  } catch (reason) {
    if (id === refreshId) void dockFeedback.notifyError(reason);
  } finally {
    if (id === refreshId) refreshing.value = false;
  }
}

const adapters: Record<string, string> = {
  "dotnet-project": "netcoredbg",
  "dotnet-test": "netcoredbg",
  dotnet: "netcoredbg",
  "node-file": "node-inspector",
  "npm-script": "node-inspector",
  node: "node-inspector",
  "python-file": "debugpy",
  python: "debugpy",
  gdb: "gdb",
  "go-package": "dlv",
  "rust-crate": "lldb-dap",
};
function adapterFor(item: CodeRunTarget) {
  return adapters[item.kind] || item.adapterId;
}
const kinds = ["dotnet", "node", "npm-script", "python", "gdb"];
const draft = ref<{
  id: string;
  name: string;
  kind: string;
  path: string;
  cwd: string;
  manager: string;
  script: string;
  args: string;
  env: string;
}>();
function edit(item?: CodeRunTarget) {
  const path = item?.relativePath || props.activeFilePath || "";
  const kind =
    item?.kind === "npm-script" || /(?:^|\/)package\.json$/iu.test(path)
      ? "npm-script"
      : item?.kind.startsWith("dotnet") || /\.(?:[cf]sproj|dll)$/iu.test(path)
        ? "dotnet"
        : item?.kind === "python-file" || /\.py$/iu.test(path)
          ? "python"
          : item?.adapterId === "gdb"
            ? "gdb"
            : "node";
  draft.value = {
    id: custom.value.find((target) => target.id === item?.id)?.id ?? "",
    name: item?.name || path.split("/").pop() || "",
    kind,
    path,
    cwd: item?.cwdRelativePath ?? path.slice(0, Math.max(0, path.lastIndexOf("/"))),
    manager: item?.packageManager || "npm",
    script: item?.scriptName || "start",
    args: (item?.defaultArgs ?? []).map((arg) => JSON.stringify(arg)).join(" "),
    env: Object.entries(item?.env ?? {})
      .map(([key, value]) => key + "=" + value)
      .join("\n"),
  };
}
function saveConfig() {
  const form = draft.value;
  if (!form || !props.canWrite) return;
  const env = new Map<string, string>();
  for (const line of form.env.split("\n")) {
    if (!line.trim()) continue;
    const at = line.indexOf("=");
    const key = line.slice(0, at);
    if (at < 1 || !/^[A-Za-z_]\w*$/u.test(key) || env.has(key)) {
      void dockFeedback.tip.error(
        t("每行填写一个不重复的 NAME=value", "Use one unique NAME=value per line"),
      );
      return;
    }
    env.set(key, line.slice(at + 1));
  }
  const args: string[] = [];
  try {
    for (const [arg] of form.args.matchAll(/"(?:\\.|[^"\\])*"|'[^']*'|\S+/gu)) {
      if (arg.startsWith("'") && !arg.endsWith("'")) throw Error();
      args.push(
        arg.startsWith('"') ? JSON.parse(arg) : arg.startsWith("'") ? arg.slice(1, -1) : arg,
      );
    }
  } catch {
    void dockFeedback.tip.error(t("请检查参数引号与转义", "Check argument quotes and escaping"));
    return;
  }
  const npm = form.kind === "npm-script";
  const kind =
    form.kind === "dotnet" && /\.[cf]sproj$/iu.test(form.path)
      ? "dotnet-project"
      : ["python", "node"].includes(form.kind)
        ? form.kind + "-file"
        : form.kind;
  const item: CodeRunTarget = {
    id: form.id || "custom-" + ++configurationId,
    name: form.name,
    kind,
    relativePath: form.path,
    cwdRelativePath: form.cwd,
    adapterId: adapters[kind] ?? null,
    group: "",
    subGroup: null,
    scriptName: npm ? form.script : null,
    packageManager: npm ? form.manager : null,
    defaultArgs: args,
    env: Object.fromEntries(env),
    urls: [],
    canDebug: true,
    commandPreview: form.path,
  };
  custom.value = [...custom.value.filter((target) => target.id !== item.id), item];
  configurations.set(props.rootPath, custom.value);
  selected.value = item.id;
  draft.value = undefined;
}

interface Run {
  target: CodeRunTarget;
  socket?: WebSocket;
  session?: Pick<DapSessionClient, "disconnect" | "dispose">;
  sessionId?: string;
  pid?: number;
  exitCode?: number;
  active: boolean;
  lines: DapConsoleEntry[];
}
const runs = reactive(new Map<string, Run>());
const consoleId = ref("");
const run = computed(() => runs.get(consoleId.value));
const output = ref<DapConsoleEntry[]>([]);
const log = ref<HTMLElement>();
const logLines = computed(() => (tab.value === "output" ? output.value : (run.value?.lines ?? [])));
let lineId = 0;
function append(lines: DapConsoleEntry[], text: string, category = "console") {
  if (!text) return;
  lines.push({ id: ++lineId, text, category });
  if (lines.length > 3000) lines.splice(0, lines.length - 3000);
}
watch(
  () => [tab.value, logLines.value.at(-1)?.id],
  () => {
    if (log.value) log.value.scrollTop = log.value.scrollHeight;
  },
  { flush: "post" },
);

function active(id: string) {
  return debugTarget.value?.id === id || Boolean(runs.get(id)?.active);
}
function status(id: string) {
  if (debugTarget.value?.id === id && paused.value) return "paused";
  if (active(id)) return "running";
  return failures.has(id) ? "failed" : "idle";
}
const labels = computed(() => ({
  paused: t("断点暂停", "Paused"),
  running: t("运行中", "Running"),
  failed: t("失败", "Failed"),
  idle: t("空闲", "Idle"),
}));
function select(item: CodeRunTarget) {
  selected.value = item.id;
  if (debugTarget.value?.id === item.id) tab.value = paused.value ? "variables" : "output";
  else if (runs.has(item.id)) {
    consoleId.value = item.id;
    tab.value = "console";
  }
}
function finishRun(record: Run, reason?: string) {
  if (!record.active) return;
  record.active = false;
  if (reason) append(record.lines, reason + "\n", "stderr");
  if (reason || record.exitCode) failures.add(record.target.id);
  record.socket?.close();
  record.session?.dispose();
  record.session = undefined;
  record.socket = undefined;
}
function receiveRun(record: Run, raw: unknown) {
  if (!record.active || typeof raw !== "string") return;
  let frame: unknown;
  try {
    frame = JSON.parse(raw);
  } catch {
    append(record.lines, raw, "stdout");
    return;
  }
  if (!frame || typeof frame !== "object" || !("type" in frame)) return;
  if ("sessionId" in frame && typeof frame.sessionId === "string")
    record.sessionId = frame.sessionId;
  if ("pid" in frame && typeof frame.pid === "number") record.pid = frame.pid;
  if (frame.type === "exit") {
    if ("exitCode" in frame && typeof frame.exitCode === "number") record.exitCode = frame.exitCode;
    finishRun(record);
  } else if (frame.type === "error") {
    finishRun(
      record,
      "message" in frame && typeof frame.message === "string"
        ? frame.message
        : t("启动失败", "Launch failed"),
    );
  } else if ("data" in frame && typeof frame.data === "string") {
    const stderr =
      frame.type === "stderr" ||
      ("category" in frame && frame.category === "stderr") ||
      ("stream" in frame && frame.stream === "stderr");
    append(record.lines, frame.data, stderr ? "stderr" : "stdout");
  }
}

async function runTargetById(id: string) {
  const item = targets.value.find((target) => target.id === id);
  if (!item || !props.canWrite || active(id) || !props.rootPath) return;
  selected.value = consoleId.value = id;
  modes.set(id, "run");
  tab.value = "console";
  failures.delete(id);
  const record = reactive<Run>({ target: item, active: true, lines: [] });
  runs.set(id, record);
  try {
    if (custom.value.includes(item)) {
      await runCustom(record);
      return;
    }
    const stream = await props.runApi.openRunStream({
      rootPath: props.rootPath,
      targetId: id,
    });
    if (!record.active) {
      if ("close" in stream) stream.close();
      return;
    }
    const socket = "wsUrl" in stream ? new WebSocket(resolveWebSocketUrl(stream.wsUrl)) : stream;
    record.socket = markRaw(socket);
    socket.onmessage = (event) => receiveRun(record, event.data);
    socket.onerror = () => finishRun(record, t("运行流连接失败", "Run stream connection failed"));
    socket.onclose = () => finishRun(record, t("运行流已断开", "Run stream disconnected"));
  } catch (reason) {
    finishRun(record, message(reason));
  }
}
async function stopRun(record: Run) {
  if (!record.active) return true;
  try {
    if (record.session) await record.session.disconnect();
    if (record.sessionId && props.runApi.stopSession)
      await props.runApi.stopSession(record.sessionId);
    else if (record.socket?.readyState === WebSocket.OPEN)
      record.socket.send(JSON.stringify({ type: "stop" }));
    finishRun(record);
    return true;
  } catch (reason) {
    if (record.active) void dockFeedback.notifyError(reason);
    return !record.active;
  }
}

const threads = ref<DapThread[]>([]);
const threadId = ref<number>();
const frames = ref<DapStackFrame[]>([]);
const frame = ref<DapStackFrame | null>(null);
const scopes = ref<DapScope[]>([]);
const expandedMap = ref<Record<number, boolean>>({});
const childrenMap = ref<Record<number, DapVariable[]>>({});
const loadingMap = ref<Record<number, boolean>>({});
const watches = ref<DapWatchItem[]>([]);
const watchInput = ref("");
const input = ref("");
const history = ref<string[]>([]);
let historyIndex = 0;
const result = ref<DapVariable>();
const evaluating = ref(false);
let revision = 0;
let watchRevision = 0;
const canEdit = computed(() => {
  const caps = client.value?.capabilities;
  return (
    props.canWrite && paused.value && !!(caps?.supportsSetVariable || caps?.supportsSetExpression)
  );
});
const stoppedLocation = computed(() =>
  frame.value?.relativePath
    ? { relativePath: frame.value.relativePath, line: frame.value.line }
    : null,
);
const locals = computed(() =>
  scopes.value.flatMap((scope) => childrenMap.value[scope.variablesReference] ?? []),
);
watch(stoppedLocation, (location) => emit("stopped-location", location));
watch(
  [paused, client, frame, locals, () => props.rootPath],
  () => {
    emit("debug-context", {
      isPaused: paused.value,
      rootPath: props.rootPath,
      activeFrameId: frame.value?.id ?? null,
      client: client.value,
      stoppedLocation: stoppedLocation.value,
      localVariables: locals.value.map((item) => ({ ...item })),
    });
  },
  { immediate: true, deep: true },
);

function resetFrame() {
  revision++;
  watchRevision++;
  frame.value = null;
  scopes.value = [];
  expandedMap.value = {};
  childrenMap.value = {};
  loadingMap.value = {};
  evaluating.value = false;
  result.value = undefined;
  for (const watch of watches.value) {
    watch.value = "";
    watch.error = undefined;
  }
}
function resetPause() {
  resetFrame();
  frames.value = [];
  threads.value = [];
  threadId.value = undefined;
}
async function loadVariables(reference: number, parent?: string) {
  const session = client.value;
  if (!session || reference <= 0 || childrenMap.value[reference] || loadingMap.value[reference])
    return;
  const stamp = revision;
  loadingMap.value[reference] = true;
  try {
    const variables = await session.getVariables(reference);
    if (stamp !== revision) return;
    childrenMap.value[reference] = variables.map((item) => {
      if (!parent || item.evaluateName) return item;
      const suffix = item.name.startsWith("[")
        ? item.name
        : /^\d+$/u.test(item.name)
          ? "[" + item.name + "]"
          : /^[$_\p{ID_Start}][$\p{ID_Continue}]*$/u.test(item.name)
            ? "." + item.name
            : "[" + JSON.stringify(item.name) + "]";
      return { ...item, evaluateName: parent + suffix };
    });
  } catch (reason) {
    if (stamp === revision) {
      expandedMap.value[reference] = false;
      void dockFeedback.notifyError(reason);
    }
  } finally {
    if (stamp === revision) loadingMap.value[reference] = false;
  }
}
function toggle(variable: DapVariable | DapScope) {
  const key = variable.variablesReference;
  expandedMap.value[key] = !expandedMap.value[key];
  if (expandedMap.value[key])
    void loadVariables(
      key,
      "value" in variable ? variable.evaluateName || variable.name : undefined,
    );
}
async function selectFrame(item: DapStackFrame) {
  const session = client.value;
  if (!session || !paused.value) return;
  resetFrame();
  const stamp = revision;
  frame.value = item;
  if (item.relativePath)
    emit("reveal-frame", { relativePath: item.relativePath, line: item.line, column: item.column });
  void refreshWatches();
  try {
    const list = await session.getScopes(item.id);
    if (stamp !== revision) return;
    scopes.value = list;
    for (const [index, scope] of list.entries()) {
      if (index === 0 || /local|argument|closure|局部|参数|闭包/iu.test(scope.name)) toggle(scope);
    }
  } catch (reason) {
    if (stamp === revision) void dockFeedback.notifyError(reason);
  }
}
async function selectThread(id: number) {
  const session = client.value;
  if (!session || !paused.value) return;
  resetFrame();
  const stamp = revision;
  threadId.value = id;
  frames.value = [];
  try {
    const list = await session.getStackTrace(id);
    if (stamp !== revision) return;
    frames.value = list;
    if (list[0]) await selectFrame(list[0]);
  } catch (reason) {
    if (stamp === revision) void dockFeedback.notifyError(reason);
  }
}
async function stopped(session: DapSessionClient, event: DapStoppedEvent) {
  resetPause();
  tab.value = "variables";
  const stamp = revision;
  if (event.description) append(output.value, event.description + "\n");
  const list = await session.getThreads().catch((reason) => {
    if (stamp === revision) void dockFeedback.notifyError(reason);
    return [];
  });
  if (stamp !== revision) return;
  threads.value = list.length ? list : [{ id: event.threadId, name: "#" + event.threadId }];
  await selectThread(
    list.find((item) => item.id === event.threadId)?.id ?? list[0]?.id ?? event.threadId,
  );
}
async function setValue(payload: Assignment) {
  const session = client.value;
  const { variablesReference: key, name, value, onDone } = payload;
  const item =
    key === 0 ? result.value : childrenMap.value[key]?.find((child) => child.name === name);
  if (!session || !item || !canEdit.value)
    return onDone(false, t("无法修改值", "Cannot edit this value"));
  const stamp = revision;
  try {
    const updated =
      key > 0 && session.capabilities.supportsSetVariable
        ? await session.setVariable(key, name, value)
        : await session.setExpression(item.evaluateName || name, value, frame.value?.id);
    if (stamp !== revision) return onDone(false, t("调用帧已改变", "Frame changed"));
    const old = item.variablesReference;
    if (old > 0) {
      delete childrenMap.value[old];
      delete expandedMap.value[old];
    }
    Object.assign(item, updated, { type: updated.type ?? item.type });
    onDone(true);
    void refreshWatches();
  } catch (reason) {
    onDone(false, message(reason));
  }
}

async function refreshWatches() {
  const session = client.value;
  const id = frame.value?.id;
  if (!session || id === undefined || !paused.value || !props.canWrite) return;
  const stamp = ++watchRevision;
  await Promise.all(
    watches.value.map(async (item) => {
      try {
        const response = await session.evaluate(item.expression, id, "watch");
        if (stamp !== watchRevision) return;
        item.value = response.result;
        item.error = undefined;
      } catch (reason) {
        if (stamp === watchRevision) item.error = message(reason);
      }
    }),
  );
}
function addWatch(text: string) {
  const expression = text.trim();
  if (!expression) return;
  if (!watches.value.some((item) => item.expression === expression))
    watches.value.push({ expression, value: "" });
  watchInput.value = "";
  tab.value = "watches";
  void refreshWatches();
}
function recall(delta: number) {
  historyIndex = Math.max(0, Math.min(history.value.length, historyIndex + delta));
  input.value = history.value[historyIndex] ?? "";
}
async function evaluate() {
  const session = client.value;
  const id = frame.value?.id;
  const expression = input.value.trim();
  if (
    !session ||
    id === undefined ||
    !paused.value ||
    !expression ||
    evaluating.value ||
    !props.canWrite
  )
    return;
  const stamp = revision;
  evaluating.value = true;
  history.value = [...history.value.filter((entry) => entry !== expression), expression].slice(
    -100,
  );
  historyIndex = history.value.length;
  result.value = undefined;
  append(output.value, "> " + expression + "\n", "input");
  try {
    const reply = await session.evaluate(expression, id, "repl");
    if (stamp !== revision) return;
    result.value = {
      name: expression,
      value: reply.result,
      type: reply.type ?? "",
      variablesReference: reply.variablesReference,
    };
    append(output.value, reply.result + "\n");
  } catch (reason) {
    if (stamp !== revision) return;
    void dockFeedback.notifyError(reason);
    append(output.value, message(reason) + "\n", "stderr");
  } finally {
    if (stamp === revision) evaluating.value = false;
  }
}

async function launchConfig(
  item: CodeRunTarget,
  lines: DapConsoleEntry[],
): Promise<DapLaunchConfig> {
  const config: DapLaunchConfig = {
    program: item.relativePath,
    cwd: item.cwdRelativePath,
    args: item.defaultArgs,
    env: item.env,
    scriptName: item.scriptName ?? undefined,
    packageManager: item.packageManager ?? undefined,
    targetKind: item.kind,
    stopOnEntry: stopOnEntry.value,
  };
  if (item.kind === "dotnet-project" || item.kind === "dotnet-test") {
    if (!props.api.prepareDotNetDebug)
      throw Error(t("未提供 .NET 编译接口", "Missing .NET build API"));
    const build = await props.api.prepareDotNetDebug({
      rootPath: props.rootPath,
      projectRelativePath: item.relativePath,
      configuration: "Debug",
    });
    if (build.output) append(lines, build.output + "\n");
    for (const issue of build.diagnostics) {
      append(
        lines,
        issue.relativePath +
          ":" +
          issue.line +
          ":" +
          issue.column +
          " " +
          issue.code +
          " " +
          issue.message +
          "\n",
        issue.severity.toLowerCase() === "error" ? "stderr" : "console",
      );
    }
    if (!build.succeeded || !build.programPath)
      throw Error(t(".NET 编译失败", ".NET build failed"));
    config.program = build.programPath;
    config.cwd = build.cwd ?? config.cwd;
  }
  return config;
}

// The stream endpoint only accepts discovered ids. Launch a user-defined program
// in the adapter's noDebug mode, with its own console and lifetime.
async function runCustom(record: Run) {
  const adapterId = adapterFor(record.target);
  if (!adapterId) throw Error(t("没有可用适配器", "No adapter configured"));
  const config = await launchConfig(record.target, record.lines);
  if (!record.active) return;
  const ticket = await props.api.createDapTicket({ rootPath: props.rootPath, adapterId });
  if (!record.active) return;
  const session = markRaw(
    new DapSessionClient({
      rootPath: props.rootPath,
      ticket,
      adapterId,
      onOutput: (entry) => append(record.lines, entry.text, entry.category),
      onStopped: (event) => {
        // Adapters without noDebug support can still stop on a debugger statement.
        if (record.active)
          void session
            .continue(event.threadId)
            .catch((reason) => finishRun(record, message(reason)));
      },
      onTerminated: () => {
        record.exitCode = session.exitCode ?? undefined;
        finishRun(record);
      },
    }),
  );
  record.session = session;
  await session.connect();
  if (record.active) await session.launch({ ...config, stopOnEntry: false, noDebug: true });
}

let debugRevision = 0;
let syncing: Promise<void> = Promise.resolve();
function clearDebug() {
  debugRevision++;
  const old = client.value;
  client.value = null;
  debugTarget.value = null;
  pending.value = false;
  state.value = "idle";
  resetPause();
  syncing = Promise.resolve();
  return old;
}
function syncPoints() {
  const session = client.value;
  if (!session || !["running", "stopped"].includes(state.value)) return;
  syncing = syncing
    .then(async () => {
      if (client.value === session)
        await session.syncAllBreakpoints(muted.value ? [] : props.breakpoints);
    })
    .catch((reason) => {
      if (client.value === session) void dockFeedback.notifyError(reason);
    });
}
watch([() => props.breakpoints, muted], syncPoints, { deep: true });
async function debugTargetById(id: string) {
  const item = targets.value.find((target) => target.id === id);
  if (
    !item ||
    !item.canDebug ||
    !props.canWrite ||
    !props.rootPath ||
    debugTarget.value ||
    active(id)
  )
    return;
  const adapterId = adapterFor(item);
  if (!adapterId) {
    void dockFeedback.tip.error(t("未配置调试器", "No debugger configured"));
    return;
  }
  const stamp = ++debugRevision;
  const current = () => stamp === debugRevision;
  const rootPath = props.rootPath;
  selected.value = id;
  modes.set(id, "debug");
  failures.delete(id);
  debugTarget.value = item;
  tab.value = "output";
  output.value = [];
  state.value = "connecting";
  try {
    const config = await launchConfig(item, output.value);
    if (!current()) return;
    const ticket = await props.api.createDapTicket({ rootPath, adapterId });
    if (!current()) return;
    const session = new DapSessionClient({
      rootPath,
      ticket,
      adapterId,
      onStateChange(next) {
        if (!current()) return;
        state.value = next;
        if (next !== "stopped") resetPause();
      },
      onOutput(entry) {
        if (current()) append(output.value, entry.text, entry.category);
      },
      onStopped(event) {
        if (current()) void stopped(session, event);
      },
      onTerminated(detail) {
        if (!current()) return;
        if (session.exitCode || (detail && detail !== "terminated" && session.exitCode === null)) {
          failures.add(id);
          if (detail) append(output.value, detail + "\n", "stderr");
        }
        clearDebug()?.dispose();
      },
    });
    client.value = markRaw(session);
    await session.connect();
    if (!current()) return;
    const initial = muted.value ? [] : props.breakpoints.map((point) => ({ ...point }));
    await session.launch(config, initial);
    if (
      current() &&
      JSON.stringify(initial) !== JSON.stringify(muted.value ? [] : props.breakpoints)
    )
      syncPoints();
  } catch (reason) {
    if (!current()) return;
    failures.add(id);
    const errMsg = message(reason);
    void dockFeedback.tip.error(errMsg);
    append(output.value, errMsg + "\n", "stderr");
    clearDebug()?.dispose();
  }
}
async function control(command: "continue" | "pause" | "next" | "stepIn" | "stepOut") {
  const session = client.value;
  if (
    !session ||
    pending.value ||
    (command === "pause" ? state.value !== "running" : !paused.value)
  )
    return;
  pending.value = true;
  try {
    await session[command](threadId.value);
  } catch (reason) {
    if (session === client.value) void dockFeedback.notifyError(reason);
  } finally {
    if (session === client.value) pending.value = false;
  }
}
const continueDebug = () => control("continue");
const stepOver = () => control("next");
const stepInto = () => control("stepIn");
const stepOut = () => control("stepOut");
async function stop(id: string) {
  if (debugTarget.value?.id === id) {
    await clearDebug()?.disconnect();
    return true;
  }
  const record = runs.get(id);
  return record ? stopRun(record) : true;
}
async function stopActive() {
  await stop(
    tab.value === "console" && run.value?.active
      ? consoleId.value
      : (debugTarget.value?.id ?? selected.value),
  );
}
async function restart(id: string) {
  const mode = modes.get(id);
  if (mode === "debug" && debugTarget.value && debugTarget.value.id !== id) return;
  const root = props.rootPath;
  if ((await stop(id)) && root === props.rootPath && !disposed) {
    if (mode === "debug") await debugTargetById(id);
    else await runTargetById(id);
  }
}
defineExpose({
  continueDebug,
  stepOver,
  stepInto,
  stepOut,
  stopActive,
  runTargetById,
  debugTargetById,
});

const menu = ref<{ item: CodeRunTarget; x: number; y: number }>();
const menuElement = ref<HTMLElement>();
async function openMenu(event: MouseEvent, item: CodeRunTarget) {
  selected.value = item.id;
  menu.value = { item, x: event.clientX, y: event.clientY };
  await nextTick();
  if (!menuElement.value || !menu.value) return;
  const { width, height } = menuElement.value.getBoundingClientRect();
  const place = (at: number, size: number, total: number) =>
    Math.max(4, Math.min(total - size - 4, at + size > total ? at - size : at));
  menu.value.x = place(event.clientX, width, window.innerWidth);
  menu.value.y = place(event.clientY, height, window.innerHeight);
  menuElement.value.focus();
}
function onOutside(event: Event) {
  if (!menuElement.value?.contains(event.target as Node)) menu.value = undefined;
}
function onKey(event: KeyboardEvent) {
  if (event.key === "Escape") {
    menu.value = undefined;
    draft.value = undefined;
    settings.value = false;
    return;
  }
  if (
    event.defaultPrevented ||
    event.altKey ||
    event.metaKey ||
    event.ctrlKey ||
    draft.value ||
    !paused.value
  )
    return;
  if (!["F5", "F10", "F11"].includes(event.key)) return;
  event.preventDefault();
  if (event.repeat) return;
  if (event.key === "F5") void continueDebug();
  else if (event.key === "F10") void stepOver();
  else if (event.shiftKey) void stepOut();
  else void stepInto();
}
function scopeName(name: string) {
  const translated = name.match(/^(.+) \(([^()]+)\)$/u);
  if (translated && /[\p{Script=Han}]/u.test(name))
    return english.value ? translated[2] : translated[1];
  if (/^locals?$/iu.test(name)) return t("局部变量", "Locals");
  if (/^arguments?$/iu.test(name)) return t("参数", "Arguments");
  if (/^closure$/iu.test(name)) return t("闭包", "Closure");
  return name;
}
function changeCondition(point: DapBreakpoint, event: Event) {
  if (event.target instanceof HTMLInputElement)
    emit("update-breakpoint", {
      relativePath: point.relativePath,
      line: point.line,
      condition: event.target.value.trim(),
    });
}
const treeBindings = computed(() => ({
  expandedMap: expandedMap.value,
  childrenMap: childrenMap.value,
  loadingMap: loadingMap.value,
  editable: canEdit.value,
  depth: 0,
}));
let disposed = false;
let observer: MutationObserver | undefined;
onMounted(() => {
  document.addEventListener("pointerdown", onOutside, true);
  document.addEventListener("keydown", onKey);
  observer = new MutationObserver(() => {
    english.value = document.documentElement.lang.startsWith("en");
  });
  observer.observe(document.documentElement, { attributes: true, attributeFilter: ["lang"] });
});
function release() {
  refreshId++;
  clearDebug()?.dispose();
  for (const record of runs.values()) finishRun(record);
  runs.clear();
  modes.clear();
  failures.clear();
}
watch(
  () => props.rootPath,
  (root) => {
    release();
    discovered.value = [];
    custom.value = configurations.get(root) ?? [];
    input.value = watchInput.value = selected.value = consoleId.value = "";
    watches.value = [];
    history.value = [];
    historyIndex = 0;
    output.value = [];
    tab.value = "console";
    muted.value = settings.value = false;
    collapsed.clear();
    draft.value = menu.value = undefined;
    void refresh();
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  disposed = true;
  observer?.disconnect();
  document.removeEventListener("pointerdown", onOutside, true);
  document.removeEventListener("keydown", onKey);
  release();
  emit("stopped-location", null);
  emit("debug-context", {
    isPaused: false,
    rootPath: props.rootPath,
    activeFrameId: null,
    client: null,
    stoppedLocation: null,
    localVariables: [],
  });
});
</script>

<template>
  <section class="dock" :class="{ debugging: debugVisible }">
    <aside class="services">
      <header class="bar">
        <Layers :size="15" class="accent" /><strong>{{ t("服务", "Services") }}</strong>
        <button
          class="push"
          :disabled="!canWrite || !rootPath"
          :title="t('新建运行配置', 'New run configuration')"
          @click="edit()"
        >
          <Plus />
        </button>
        <button
          :disabled="refreshing || !rootPath"
          :title="t('刷新服务', 'Refresh services')"
          @click="refresh"
        >
          <RefreshCw />
        </button>
      </header>
      <div class="scroll">
        <div v-if="!targets.length" class="hint">
          {{
            refreshing
              ? t("正在发现服务…", "Discovering services…")
              : t("未发现目标，可用 + 添加配置", "No targets found. Use + to add one.")
          }}
        </div>
        <div v-for="group in groups" :key="group.name">
          <button
            class="row group"
            :aria-expanded="!collapsed.has(group.name)"
            @click="fold(group.name)"
          >
            <component :is="collapsed.has(group.name) ? ChevronRight : ChevronDown" />
            <component
              :is="
                group.name.startsWith('Node.js')
                  ? Package
                  : group.name.startsWith('.NET')
                    ? CodeXml
                    : Settings2
              "
              class="accent"
            />
            {{ group.name }}
          </button>
          <template v-if="!collapsed.has(group.name)">
            <div v-for="section in group.sections" :key="section.key">
              <button
                v-if="section.folder"
                class="row folder"
                :aria-expanded="!collapsed.has(section.key)"
                @click="fold(section.key)"
              >
                <component
                  :is="collapsed.has(section.key) ? ChevronRight : ChevronDown"
                /><Folder /> <span class="ellipsis">{{ section.folder }}</span
                ><small class="push">{{ section.items.length }}</small>
              </button>
              <template v-if="!collapsed.has(section.key)">
                <div
                  v-for="item in section.items"
                  :key="item.id"
                  class="service row"
                  :class="{ chosen: selected === item.id, nested: section.folder }"
                  :title="item.commandPreview || item.relativePath"
                  @contextmenu.prevent.stop="openMenu($event, item)"
                >
                  <button class="target" @click="select(item)" @dblclick="runTargetById(item.id)">
                    <span
                      class="dot"
                      :class="status(item.id)"
                      :title="labels[status(item.id)]"
                      :aria-label="labels[status(item.id)]"
                    />
                    <component
                      :is="
                        item.kind === 'dotnet-test'
                          ? FlaskConical
                          : item.kind === 'npm-script'
                            ? SquareTerminal
                            : FileCode2
                      "
                    />
                    <span class="ellipsis">{{ item.name }}</span>
                  </button>
                  <small v-if="item.packageManager" class="manager">{{
                    item.packageManager
                  }}</small>
                  <div class="quick">
                    <button
                      class="go"
                      :title="t('运行', 'Run')"
                      :disabled="!canWrite || active(item.id)"
                      @click="runTargetById(item.id)"
                    >
                      <Play />
                    </button>
                    <button
                      class="go"
                      :title="t('调试', 'Debug')"
                      :disabled="!canWrite || !item.canDebug || !!debugTarget || active(item.id)"
                      @click="debugTargetById(item.id)"
                    >
                      <Bug />
                    </button>
                    <button
                      class="danger"
                      :title="t('停止', 'Stop')"
                      :disabled="!active(item.id)"
                      @click="stop(item.id)"
                    >
                      <Square />
                    </button>
                  </div>
                </div>
              </template>
            </div>
          </template>
        </div>
      </div>
    </aside>

    <aside v-if="debugVisible" class="debug">
      <header class="bar tools">
        <button
          :disabled="!debugTarget || !canWrite"
          :title="t('重启', 'Restart')"
          @click="debugTarget && restart(debugTarget.id)"
        >
          <RotateCcw />
        </button>
        <button
          class="go"
          :disabled="!paused || pending"
          :title="t('继续 (F5)', 'Continue (F5)')"
          @click="continueDebug"
        >
          <Play />
        </button>
        <button
          :disabled="state !== 'running' || pending"
          :title="t('暂停', 'Pause')"
          @click="control('pause')"
        >
          <Pause />
        </button>
        <button
          :disabled="!paused || pending"
          :title="t('单步跳过 (F10)', 'Step over (F10)')"
          @click="stepOver"
        >
          <StepForward />
        </button>
        <button
          :disabled="!paused || pending"
          :title="t('单步进入 (F11)', 'Step into (F11)')"
          @click="stepInto"
        >
          <ArrowDownToLine />
        </button>
        <button
          :disabled="!paused || pending"
          :title="t('单步跳出 (Shift+F11)', 'Step out (Shift+F11)')"
          @click="stepOut"
        >
          <ArrowUpFromLine />
        </button>
        <button
          class="danger"
          :disabled="!debugTarget"
          :title="t('停止', 'Stop')"
          @click="debugTarget && stop(debugTarget.id)"
        >
          <Square />
        </button>
        <button
          :aria-pressed="muted"
          :title="t('屏蔽断点', 'Mute breakpoints')"
          @click="muted = !muted"
        >
          <CircleOff />
        </button>
        <button
          :aria-pressed="settings"
          :title="t('调试器设置', 'Debugger settings')"
          @click="settings = !settings"
        >
          <Settings2 />
        </button>
      </header>
      <div v-if="settings" class="settings">
        <label
          ><input v-model="stopOnEntry" type="checkbox" />{{
            t("下次启动时在入口暂停", "Stop on entry next launch")
          }}</label
        >
        <small v-if="debugTarget">{{ adapterFor(debugTarget) }}</small>
        <small v-if="lspServers"
          >LSP · {{ lspServers.filter((item) => item.available).length }} /
          {{ lspServers.length }}</small
        >
      </div>
      <div class="caption">
        <ListTree :size="14" />{{ t("线程", "Threads") }}
        <small class="ellipsis push">{{ debugTarget?.name }}</small>
      </div>
      <div class="thread-list scroll">
        <button
          v-for="thread in threads"
          :key="thread.id"
          class="row"
          :class="{ chosen: threadId === thread.id }"
          @click="selectThread(thread.id)"
        >
          <span class="dot paused" /><span class="ellipsis">{{ thread.name }}</span
          ><small class="push">#{{ thread.id }}</small>
        </button>
        <div v-if="!threads.length" class="hint">
          {{
            state === "connecting"
              ? t("正在启动…", "Starting…")
              : debugTarget
                ? t("等待暂停", "Waiting for pause")
                : t("尚未启动调试", "No debug session")
          }}
        </div>
      </div>
      <div class="caption"><Layers :size="14" />{{ t("调用栈", "Call stack") }}</div>
      <div class="scroll">
        <button
          v-for="item in frames"
          :key="item.id"
          class="row stack"
          :class="{ chosen: frame?.id === item.id }"
          :title="item.relativePath || item.name"
          @click="selectFrame(item)"
        >
          <Braces /><span class="ellipsis">{{ item.name }}</span>
          <small v-if="item.relativePath" class="push"
            >{{ item.relativePath.split("/").pop() }}:{{ item.line }}</small
          >
        </button>
      </div>
    </aside>

    <main class="details">
      <nav class="bar tabs">
        <button
          v-for="item in tabs"
          :key="item.key"
          :aria-pressed="tab === item.key"
          @click="tab = item.key"
        >
          <component :is="item.icon" />{{ item.label }}
        </button>
        <button
          v-if="tab === 'console' || tab === 'output'"
          class="push"
          :title="t('清空', 'Clear')"
          @click="logLines.splice(0)"
        >
          <Trash2 />
        </button>
      </nav>
      <AppPageTransition :page-key="tab" direction="fade">
        <div class="dock-tab-stage">
          <template v-if="tab === 'variables'">
            <div class="scroll">
              <div v-if="!frame" class="hint">
                {{
                  t(
                    "暂停后选择调用帧查看变量",
                    "Pause and select a stack frame to inspect variables",
                  )
                }}
              </div>
              <div v-for="scope in scopes" :key="scope.variablesReference">
                <button
                  class="row group"
                  :aria-expanded="!!expandedMap[scope.variablesReference]"
                  @click="toggle(scope)"
                >
                  <component
                    :is="expandedMap[scope.variablesReference] ? ChevronDown : ChevronRight"
                  />
                  {{ scopeName(scope.name) }}
                  <small>{{
                    loadingMap[scope.variablesReference]
                      ? "…"
                      : childrenMap[scope.variablesReference]?.length
                  }}</small>
                </button>
                <template v-if="expandedMap[scope.variablesReference]">
                  <VariableTreeItem
                    v-for="(variable, index) in childrenMap[scope.variablesReference]"
                    :key="variable.name + index"
                    v-bind="treeBindings"
                    :variable="variable"
                    :parent-reference="scope.variablesReference"
                    @toggle="toggle"
                    @set-value="setValue"
                    @add-watch="addWatch"
                  />
                </template>
              </div>
            </div>
            <div v-if="result" class="result">
              <VariableTreeItem
                v-bind="treeBindings"
                :editable="canEdit && !!client?.capabilities.supportsSetExpression"
                :children-editable="canEdit"
                :variable="result"
                :parent-reference="0"
                @toggle="toggle"
                @set-value="setValue"
                @add-watch="addWatch"
              />
            </div>
            <form class="bar evaluate" @submit.prevent="evaluate">
              <Braces :size="15" class="accent" />
              <input
                v-model="input"
                :disabled="!frame || !canWrite"
                :placeholder="
                  t(
                    '在考虑断点的情况下对表达式求值',
                    'Evaluate expression with breakpoints enabled',
                  )
                "
                @keydown.up.prevent="recall(-1)"
                @keydown.down.prevent="recall(1)"
                @keydown.ctrl.shift.enter.prevent.stop="addWatch(input)"
              />
              <button
                type="button"
                :disabled="!input.trim()"
                :title="t('加入监视 (Ctrl+Shift+Enter)', 'Watch (Ctrl+Shift+Enter)')"
                @click="addWatch(input)"
              >
                <Plus />
              </button>
              <button
                class="accent"
                :disabled="!frame || evaluating || !input.trim() || !canWrite"
                :title="t('求值 (Enter)', 'Evaluate (Enter)')"
              >
                <Send />
              </button>
            </form>
          </template>
          <template v-else-if="tab === 'console' || tab === 'output'">
            <div v-if="tab === 'console' && runs.size" class="bar session">
              <select
                v-model="consoleId"
                :aria-label="t('运行会话', 'Run session')"
                @change="selected = consoleId"
              >
                <option v-for="[id, entry] in runs" :key="id" :value="id">
                  {{ entry.target.name }}
                </option>
              </select>
              <small v-if="run?.pid != null">PID {{ run.pid }}</small>
              <small v-if="run?.exitCode != null" :class="run.exitCode ? 'danger' : 'go'"
                >{{ t("退出码", "Exit") }} {{ run.exitCode }}</small
              >
              <button
                class="push"
                :disabled="!canWrite"
                :title="t('重启', 'Restart')"
                @click="restart(consoleId)"
              >
                <RotateCcw />
              </button>
              <button
                class="danger"
                :disabled="!run?.active"
                :title="t('停止', 'Stop')"
                @click="stop(consoleId)"
              >
                <Square />
              </button>
            </div>
            <div v-if="!logLines.length" class="hint">
              {{
                tab === "output"
                  ? t("暂无调试输出", "No debug output")
                  : run?.active
                    ? t("等待输出…", "Waiting for output…")
                    : t("右键单击服务，选择运行或调试", "Right-click a service to run or debug")
              }}
            </div>
            <pre
              ref="log"
              class="scroll log"
            ><span v-for="line in logLines" :key="line.id" :class="{ danger: line.category === 'stderr', accent: line.category === 'input' }">{{ line.text }}</span></pre>
          </template>
          <div v-else class="scroll">
            <div class="caption">
              {{ t("断点", "Breakpoints") }} · {{ breakpoints.length }}
              <button
                v-if="stoppedLocation"
                :title="t('切换当前帧断点', 'Toggle breakpoint at current frame')"
                @click="
                  emit('toggle-breakpoint', stoppedLocation.relativePath, stoppedLocation.line)
                "
              >
                <CircleDot />
              </button>
              <button
                class="push"
                :aria-pressed="muted"
                :title="t('屏蔽断点', 'Mute breakpoints')"
                @click="muted = !muted"
              >
                <CircleOff />
              </button>
            </div>
            <div
              v-for="bp in breakpoints"
              :key="bp.relativePath + ':' + bp.line"
              class="row breakpoint"
            >
              <input
                type="checkbox"
                :checked="bp.enabled"
                :aria-label="t('启用断点', 'Enable breakpoint')"
                @change="
                  emit('update-breakpoint', {
                    relativePath: bp.relativePath,
                    line: bp.line,
                    enabled: !bp.enabled,
                  })
                "
              />
              <button
                class="source"
                :title="bp.relativePath"
                @click="
                  emit('reveal-frame', { relativePath: bp.relativePath, line: bp.line, column: 1 })
                "
              >
                <span class="ellipsis">{{ bp.relativePath }}</span
                >:{{ bp.line }}
              </button>
              <input
                :value="bp.condition"
                :placeholder="t('条件表达式', 'Condition')"
                @keydown.enter="($event.target as HTMLInputElement).blur()"
                @change="changeCondition(bp, $event)"
              />
              <button
                :title="t('删除断点', 'Remove breakpoint')"
                @click="emit('remove-breakpoint', bp.relativePath, bp.line)"
              >
                <Trash2 />
              </button>
            </div>
            <div class="caption">
              {{ t("监视", "Watches") }} · {{ watches.length }}
              <button
                class="push"
                :disabled="!frame"
                :title="t('刷新监视', 'Refresh watches')"
                @click="refreshWatches"
              >
                <RefreshCw />
              </button>
            </div>
            <form class="row" @submit.prevent="addWatch(watchInput)">
              <input
                v-model="watchInput"
                :placeholder="t('添加监视表达式', 'Add watch expression')"
              />
              <button :disabled="!watchInput.trim()" :title="t('添加监视', 'Add watch')">
                <Plus />
              </button>
            </form>
            <div v-for="(watch, index) in watches" :key="watch.expression" class="row watch">
              <span>{{ watch.expression }}</span> =
              <span :class="watch.error ? 'danger' : 'accent'">{{
                watch.error || watch.value || "—"
              }}</span>
              <button
                class="push"
                :title="t('删除监视', 'Remove watch')"
                @click="watches.splice(index, 1)"
              >
                <Trash2 />
              </button>
            </div>
          </div>
        </div>
      </AppPageTransition>
    </main>
  </section>

  <Teleport to="body">
    <div
      v-if="menu"
      ref="menuElement"
      class="service-menu"
      role="menu"
      tabindex="-1"
      :style="{ left: menu.x + 'px', top: menu.y + 'px' }"
      @click="menu = undefined"
      @contextmenu.prevent
    >
      <button
        role="menuitem"
        :disabled="!canWrite || active(menu.item.id)"
        @click="runTargetById(menu.item.id)"
      >
        <Play class="go" />{{ t("运行", "Run") }}
      </button>
      <button
        role="menuitem"
        :disabled="!canWrite || !menu.item.canDebug || !!debugTarget || active(menu.item.id)"
        @click="debugTargetById(menu.item.id)"
      >
        <Bug class="go" />{{ t("调试", "Debug") }}
      </button>
      <button role="menuitem" :disabled="!active(menu.item.id)" @click="stop(menu.item.id)">
        <Square class="danger" />{{ t("停止", "Stop") }}
      </button>
      <button
        role="menuitem"
        :disabled="!canWrite || !modes.has(menu.item.id)"
        @click="restart(menu.item.id)"
      >
        <RotateCcw />{{ t("重启", "Restart") }}
      </button>
      <hr />
      <button
        role="menuitem"
        :disabled="!canWrite || active(menu.item.id)"
        @click="edit(menu.item)"
      >
        <Settings2 />{{ t("编辑配置…", "Edit configuration…") }}
      </button>
      <button
        role="menuitem"
        :disabled="!menu.item.relativePath"
        @click="emit('open-file', menu.item.relativePath)"
      >
        <FileCode2 />{{ t("跳转到项目文件", "Open project file") }}
      </button>
    </div>
    <div v-if="draft" class="overlay" @click.self="draft = undefined">
      <form class="config" role="dialog" aria-modal="true" @submit.prevent="saveConfig">
        <header class="bar">
          <Settings2 :size="16" /><strong>{{
            t("运行与调试配置", "Run and debug configuration")
          }}</strong>
          <button type="button" class="push" :title="t('关闭', 'Close')" @click="draft = undefined">
            <X />
          </button>
        </header>
        <label>{{ t("名称", "Name") }}<input v-model.trim="draft.name" required /></label>
        <label
          >{{ t("类型", "Type")
          }}<select v-model="draft.kind">
            <option v-for="kind in kinds" :key="kind">{{ kind }}</option>
          </select></label
        >
        <label
          >{{
            draft.kind === "npm-script" ? "package.json" : t("程序或项目", "Program or project")
          }}
          <input
            v-model.trim="draft.path"
            required
            :placeholder="t('工作区相对路径', 'Workspace-relative path')"
          />
        </label>
        <label
          >{{ t("工作目录", "Working directory") }}<input v-model.trim="draft.cwd" placeholder="."
        /></label>
        <template v-if="draft.kind === 'npm-script'">
          <label
            >{{ t("包管理器", "Package manager")
            }}<select v-model="draft.manager">
              <option>npm</option>
              <option>pnpm</option>
              <option>yarn</option>
            </select></label
          >
          <label>{{ t("脚本", "Script") }}<input v-model.trim="draft.script" required /></label>
        </template>
        <label
          >{{ t("参数", "Arguments")
          }}<input
            v-model="draft.args"
            :placeholder="t('含空格的参数请使用引号', 'Quote arguments with spaces')"
        /></label>
        <label
          >{{ t("环境变量", "Environment")
          }}<textarea v-model="draft.env" rows="4" placeholder="NAME=value" />
        </label>
        <footer>
          <button type="button" class="push" @click="draft = undefined">
            {{ t("取消", "Cancel") }}
          </button>
          <button class="primary" :disabled="!canWrite || !draft.name || !draft.path">
            {{ t("保存", "Save") }}
          </button>
        </footer>
      </form>
    </div>
  </Teleport>
</template>

<style scoped>
.dock,
.config,
.service-menu {
  color: var(--text);
  background: var(--surface);
  font: 12px/1.5 var(--font-sans);
}
.dock {
  display: grid;
  height: 100%;
  min-height: 0;
  grid-template-columns: clamp(204px, 23%, 340px) minmax(295px, 1fr);
  grid-template-rows: minmax(0, 1fr);
  overflow: auto;
  border-top: 1px solid var(--border);
}
.dock.debugging {
  grid-template-columns: clamp(204px, 22%, 340px) clamp(230px, 24%, 420px) minmax(310px, 1fr);
}
aside,
main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
}
aside {
  border-right: 1px solid var(--border);
}
.services {
  background: var(--surface-subtle);
}
.scroll {
  flex: 1;
  overflow: auto;
  min-height: 0;
  scrollbar-width: thin;
}
.thread-list {
  flex: none;
  max-height: 35%;
}
.dock-tab-stage {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
}
.bar,
.row,
.caption,
footer {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: none;
  min-width: 0;
  padding: 0 8px;
}
.bar,
.caption,
.settings {
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.bar {
  height: 34px;
  white-space: nowrap;
}
.caption,
.group {
  font-weight: 600;
  color: var(--text-strong);
}
.caption {
  height: 27px;
}
strong {
  color: var(--text-strong);
}
small {
  font-size: 11px;
  color: var(--text-muted);
  font-weight: 400;
}
.push {
  margin-left: auto;
}
.ellipsis {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.hint {
  padding: 10px 12px;
  color: var(--text-muted);
}
button {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: center;
  gap: 6px;
  color: inherit;
  font: inherit;
  min-width: 22px;
  height: 23px;
  padding: 0 4px;
  border: none;
  border-radius: 4px;
  background: transparent;
  cursor: pointer;
}
button:disabled {
  opacity: 0.42;
  cursor: default;
}
button svg {
  width: 14px;
  height: 14px;
  flex: none;
}
button:hover:not(:disabled),
.service:hover {
  background: var(--surface-muted);
}
.bar button:hover:not(:disabled),
.service button:hover:not(.target):not(:disabled),
button[aria-pressed="true"],
.row.chosen,
.row.chosen:hover {
  color: var(--accent-text);
  background: var(--accent-soft);
}
button:focus-visible {
  outline: 1px solid var(--accent);
  outline-offset: -1px;
}
.row {
  min-height: 26px;
  width: 100%;
  border-radius: 0;
  justify-content: flex-start;
}
.row.group {
  padding-left: 8px;
  font-weight: 600;
}
.folder {
  padding-left: 22px;
}
.service {
  padding-left: 29px;
}
.service.nested {
  padding-left: 43px;
}
.target {
  flex: 1;
  min-width: 0;
  padding: 0;
  justify-content: flex-start;
}
.target svg,
.stack svg {
  color: var(--text-muted);
}
.target:hover:not(:disabled) {
  background: transparent;
}
.dot {
  width: 7px;
  height: 7px;
  flex: none;
  border: 1px solid var(--border-strong);
  border-radius: 50%;
}
.running {
  background: var(--success);
  border-color: var(--success);
}
.paused {
  background: var(--warning);
  border-color: var(--warning);
}
.failed {
  background: var(--danger);
  border-color: var(--danger);
}
.quick {
  display: none;
}
.service:is(:hover, :focus-within) .quick {
  display: flex;
}
.service:is(:hover, :focus-within) .manager {
  display: none;
}
.go {
  color: var(--success);
}
.accent {
  color: var(--accent-text);
}
.danger {
  color: var(--danger);
}
.tools,
.tabs,
.session {
  gap: 1px;
  overflow-x: auto;
  scrollbar-width: thin;
}
.tools {
  justify-content: space-between;
  padding-inline: 5px;
}
.settings {
  display: grid;
  gap: 4px;
  padding: 7px;
}
.settings label {
  display: flex;
  align-items: center;
  gap: 4px;
}
.stack small {
  max-width: 50%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.tabs {
  padding: 0 5px;
}
.tabs button {
  padding-inline: 8px;
  white-space: nowrap;
}
.tabs button[aria-pressed="true"] {
  background: var(--surface);
  height: 100%;
  border-radius: 0;
  box-shadow: inset 0 -2px var(--accent);
  font-weight: 600;
}
input:not([type="checkbox"]),
textarea,
select {
  min-width: 0;
  padding: 3px 6px;
  font: 12px/1.4 var(--font-mono);
  background: var(--surface);
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
input[type="checkbox"] {
  accent-color: var(--accent);
}
input:focus,
textarea:focus,
select:focus {
  outline: 1px solid var(--accent);
}
input::placeholder {
  color: var(--text-muted);
}
.details input:not([type="checkbox"]) {
  flex: 1;
}
.details form.row,
.breakpoint {
  min-height: 32px;
}
.details .evaluate {
  border-top: 1px solid var(--border);
  border-bottom: none;
  height: 36px;
}
.evaluate:focus-within {
  border-top-color: var(--accent);
}
.evaluate input:not([type="checkbox"]) {
  background: transparent;
  border: none;
  outline: none;
}
.result {
  max-height: 42%;
  overflow: auto;
  border-top: 1px solid var(--border);
  background: var(--surface-subtle);
}
.session {
  background: var(--surface-subtle);
  gap: 10px;
}
.session select {
  max-width: 50%;
}
.log,
.watch {
  font: 12px/1.55 var(--font-mono);
  overflow-wrap: anywhere;
}
.log {
  white-space: pre-wrap;
  margin: 0;
  padding: 6px 10px;
  user-select: text;
}
.source {
  max-width: 48%;
  gap: 0;
}
.service-menu,
.config {
  border: 1px solid var(--border-strong);
  border-radius: 7px;
  box-shadow: 0 6px 22px color-mix(in srgb, var(--text) 14%, transparent);
  overflow: auto;
}
.service-menu {
  position: fixed;
  z-index: 10010;
  outline: none;
  min-width: min(190px, calc(100vw - 8px));
  max-width: calc(100vw - 8px);
  max-height: calc(100vh - 8px);
  padding: 4px;
}
.service-menu button {
  width: 100%;
  height: 28px;
  gap: 10px;
  justify-content: flex-start;
  padding-inline: 9px;
}
.service-menu hr {
  border: 0;
  border-top: 1px solid var(--border);
  margin: 4px;
}
.overlay {
  position: fixed;
  inset: 0;
  z-index: 10000;
  display: grid;
  place-items: center;
  background: color-mix(in srgb, var(--text) 16%, transparent);
}
.config {
  display: grid;
  gap: 10px;
  width: min(480px, 94vw);
  max-height: 92vh;
  padding-bottom: 12px;
}
.config label {
  display: grid;
  align-items: center;
  grid-template-columns: 30% minmax(0, 1fr);
  gap: 8px;
  padding-inline: 14px;
}
.config textarea {
  resize: vertical;
}
.config footer button {
  padding: 0 14px;
  height: 28px;
}
.config .primary,
.config .primary:hover:not(:disabled) {
  background: var(--accent);
  color: var(--on-accent);
}
:global(.monaco-editor .hc-debug-inline-value) {
  color: var(--text-muted);
  opacity: 0.82;
  font-style: italic;
  font-family: var(--font-mono);
}
</style>
