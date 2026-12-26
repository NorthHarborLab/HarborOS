<script setup lang="ts">
import {
  ArrowDownToLine,
  ArrowUpFromLine,
  Bug,
  ChevronDown,
  ChevronRight,
  Circle,
  Pause,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Send,
  Square,
  StepForward,
  Trash2,
} from "lucide-vue-next";
import { computed, onUnmounted, ref, watch } from "vue";
import {
  DapSessionClient,
  type DapAdapterItem,
  type DapApi,
  type DapBreakpoint,
  type DapConsoleEntry,
  type DapScope,
  type DapSessionState,
  type DapStackFrame,
  type DapStoppedEvent,
  type DapVariable,
  type DapWatchItem,
} from "../helpers/dapClient";
import type { LspServerItem } from "../helpers/lspClient";

interface ScopeWithVariables {
  scope: DapScope;
  variables: DapVariable[];
  expanded: boolean;
}

const props = defineProps<{
  rootPath: string;
  canWrite: boolean;
  api: DapApi;
  activeFilePath: string | null;
  breakpoints: readonly DapBreakpoint[];
  lspServers?: readonly LspServerItem[];
}>();

const emit = defineEmits<{
  "toggle-breakpoint": [relativePath: string, line: number];
  "remove-breakpoint": [relativePath: string, line: number];
  "reveal-frame": [location: { relativePath: string; line: number; column: number }];
  "stopped-location": [location: { relativePath: string; line: number } | null];
}>();

const loadingAdapters = ref(false);
const adapters = ref<DapAdapterItem[]>([]);
const selectedAdapterId = ref("");
const programPath = ref("");
const programTouched = ref(false);
const argsText = ref("");
const stopOnEntry = ref(false);

const sessionState = ref<DapSessionState>("idle");
const statusText = ref("");
const errorText = ref("");

const stackFrames = ref<DapStackFrame[]>([]);
const activeFrameId = ref<number | null>(null);
const scopesList = ref<ScopeWithVariables[]>([]);
const expandedVarRefs = ref<Record<number, boolean>>({});
const childVariables = ref<Record<number, DapVariable[]>>({});
const loadingVarRefs = ref<Record<number, boolean>>({});

const watchInput = ref("");
const watchItems = ref<DapWatchItem[]>([]);

const consoleEntries = ref<DapConsoleEntry[]>([]);
const replInput = ref("");
let localConsoleId = -1;

const openSections = ref({
  variables: true,
  watch: true,
  callStack: true,
  breakpoints: true,
  console: true,
});

let client: DapSessionClient | null = null;

const selectedAdapter = computed<DapAdapterItem | null>(
  () => adapters.value.find((item) => item.adapterId === selectedAdapterId.value) ?? null,
);

const isSessionActive = computed(
  () =>
    sessionState.value === "connecting" ||
    sessionState.value === "running" ||
    sessionState.value === "stopped",
);

const isPaused = computed(() => sessionState.value === "stopped");
const isRunning = computed(() => sessionState.value === "running");

const canStart = computed(
  () =>
    Boolean(props.rootPath) &&
    Boolean(selectedAdapter.value?.available) &&
    programPath.value.trim().length > 0 &&
    sessionState.value !== "connecting",
);

const availableLspCount = computed(
  () => (props.lspServers ?? []).filter((server) => server.available).length,
);

function formatError(err: unknown): string {
  return err instanceof Error ? err.message : String(err);
}

function parseArgs(raw: string): string[] {
  const result: string[] = [];
  const pattern = /"([^"]*)"|'([^']*)'|(\S+)/g;
  let match: RegExpExecArray | null = pattern.exec(raw);
  while (match !== null) {
    const token = match[1] ?? match[2] ?? match[3];
    if (token !== undefined) {
      result.push(token);
    }
    match = pattern.exec(raw);
  }
  return result;
}

function appendConsole(category: string, text: string): void {
  consoleEntries.value = [
    ...consoleEntries.value.slice(-399),
    {
      id: localConsoleId--,
      category,
      text,
    },
  ];
}

function isSuitableProgramFile(path: string, adapterId: string): boolean {
  const lower = path.toLowerCase();
  if (adapterId === "debugpy") {
    return lower.endsWith(".py");
  }
  if (adapterId === "netcoredbg") {
    return lower.endsWith(".dll") || lower.endsWith(".cs") || lower.endsWith(".csproj");
  }
  if (adapterId === "gdb" || adapterId === "lldb") {
    return !lower.endsWith(".md") && !lower.endsWith(".json") && !lower.endsWith(".txt");
  }
  return true;
}

function maybePrefillProgram(): void {
  if (programTouched.value || !props.activeFilePath) {
    return;
  }
  if (isSuitableProgramFile(props.activeFilePath, selectedAdapterId.value)) {
    programPath.value = props.activeFilePath;
  }
}

async function loadAdapters(): Promise<void> {
  if (!props.rootPath) {
    adapters.value = [];
    selectedAdapterId.value = "";
    return;
  }
  loadingAdapters.value = true;
  errorText.value = "";
  try {
    const result = await props.api.listDapAdapters(props.rootPath);
    adapters.value = result.items;
    if (!adapters.value.some((item) => item.adapterId === selectedAdapterId.value)) {
      const preferred = adapters.value.find((item) => item.available) ?? adapters.value[0] ?? null;
      selectedAdapterId.value = preferred?.adapterId ?? "";
    }
    maybePrefillProgram();
  } catch (err) {
    errorText.value = `加载调试适配器失败：${formatError(err)}`;
  } finally {
    loadingAdapters.value = false;
  }
}

function clearRuntimeState(): void {
  stackFrames.value = [];
  activeFrameId.value = null;
  scopesList.value = [];
  expandedVarRefs.value = {};
  childVariables.value = {};
  loadingVarRefs.value = {};
  emit("stopped-location", null);
}

async function loadFrameInspection(frameId: number): Promise<void> {
  if (!client) {
    return;
  }
  activeFrameId.value = frameId;
  expandedVarRefs.value = {};
  childVariables.value = {};
  try {
    const scopes = await client.getScopes(frameId);
    const loaded: ScopeWithVariables[] = [];
    for (let i = 0; i < scopes.length; i += 1) {
      const scope = scopes[i];
      if (!scope) {
        continue;
      }
      const vars = i === 0 ? await client.getVariables(scope.variablesReference) : [];
      loaded.push({
        scope,
        variables: vars,
        expanded: i === 0,
      });
    }
    scopesList.value = loaded;
  } catch (err) {
    appendConsole("stderr", `读取变量作用域失败：${formatError(err)}\n`);
  }
  await evaluateAllWatches(frameId);
}

async function handleStopped(event: DapStoppedEvent): Promise<void> {
  if (!client) {
    return;
  }
  statusText.value = event.description || `已在线程 #${event.threadId} 暂停（${event.reason}）`;
  try {
    const frames = await client.getStackTrace(event.threadId);
    stackFrames.value = frames;
    const top = frames[0] ?? null;
    if (top) {
      if (top.relativePath) {
        emit("stopped-location", { relativePath: top.relativePath, line: top.line });
        emit("reveal-frame", {
          relativePath: top.relativePath,
          line: top.line,
          column: top.column,
        });
      } else {
        emit("stopped-location", null);
      }
      await loadFrameInspection(top.id);
    } else {
      clearRuntimeState();
    }
  } catch (err) {
    appendConsole("stderr", `获取调用栈失败：${formatError(err)}\n`);
  }
}

async function startSession(): Promise<void> {
  if (!canStart.value || !selectedAdapter.value) {
    return;
  }
  if (client) {
    await stopSession();
  }

  errorText.value = "";
  statusText.value = `正在连接 ${selectedAdapter.value.displayName}…`;
  clearRuntimeState();
  consoleEntries.value = [];

  try {
    const ticket = await props.api.createDapTicket({
      rootPath: props.rootPath,
      adapterId: selectedAdapter.value.adapterId,
    });

    const session = new DapSessionClient({
      rootPath: props.rootPath,
      adapterId: selectedAdapter.value.adapterId,
      ticket,
      onStateChange: (next, detail) => {
        sessionState.value = next;
        if (next === "running") {
          statusText.value = "调试运行中";
          emit("stopped-location", null);
        } else if (next === "error" && detail) {
          errorText.value = detail;
        }
      },
      onStopped: (event) => {
        void handleStopped(event);
      },
      onOutput: (entry) => {
        consoleEntries.value = [...consoleEntries.value.slice(-399), entry];
      },
      onTerminated: (detail) => {
        sessionState.value = "terminated";
        statusText.value = detail || "调试会话已结束";
        clearRuntimeState();
        client = null;
      },
    });

    client = session;
    await session.connect();
    await session.launch(
      {
        program: programPath.value.trim(),
        args: parseArgs(argsText.value),
        cwd: props.rootPath,
        stopOnEntry: stopOnEntry.value,
      },
      props.breakpoints,
    );
    appendConsole("console", `已启动调试：${programPath.value.trim()}\n`);
  } catch (err) {
    errorText.value = `启动调试失败：${formatError(err)}`;
    sessionState.value = "error";
    if (client) {
      client.dispose();
      client = null;
    }
  }
}

async function restartSession(): Promise<void> {
  await stopSession();
  await startSession();
}

async function stopSession(): Promise<void> {
  const active = client;
  client = null;
  if (active) {
    await active.disconnect(true);
  }
  sessionState.value = "idle";
  statusText.value = "已停止";
  clearRuntimeState();
}

async function stepAction(
  action: "continue" | "pause" | "next" | "stepIn" | "stepOut",
): Promise<void> {
  if (!client) {
    return;
  }
  errorText.value = "";
  try {
    switch (action) {
      case "continue":
        await client.continue();
        break;
      case "pause":
        await client.pause();
        break;
      case "next":
        await client.next();
        break;
      case "stepIn":
        await client.stepIn();
        break;
      case "stepOut":
        await client.stepOut();
        break;
    }
  } catch (err) {
    errorText.value = `调试控制失败：${formatError(err)}`;
  }
}

async function selectFrame(frame: DapStackFrame): Promise<void> {
  if (frame.relativePath) {
    emit("reveal-frame", {
      relativePath: frame.relativePath,
      line: frame.line,
      column: frame.column,
    });
  }
  await loadFrameInspection(frame.id);
}

async function toggleScope(index: number): Promise<void> {
  const entry = scopesList.value[index];
  if (!entry) {
    return;
  }
  const nextExpanded = !entry.expanded;
  entry.expanded = nextExpanded;
  if (
    nextExpanded &&
    entry.variables.length === 0 &&
    client &&
    entry.scope.variablesReference > 0
  ) {
    try {
      entry.variables = await client.getVariables(entry.scope.variablesReference);
    } catch (err) {
      appendConsole("stderr", `展开作用域失败：${formatError(err)}\n`);
    }
  }
}

async function toggleChildVariables(variable: DapVariable): Promise<void> {
  const refId = variable.variablesReference;
  if (refId <= 0) {
    return;
  }
  const next = !expandedVarRefs.value[refId];
  expandedVarRefs.value = { ...expandedVarRefs.value, [refId]: next };
  if (next && !childVariables.value[refId] && client) {
    loadingVarRefs.value = { ...loadingVarRefs.value, [refId]: true };
    try {
      const vars = await client.getVariables(refId);
      childVariables.value = { ...childVariables.value, [refId]: vars };
    } catch (err) {
      appendConsole("stderr", `读取子变量失败：${formatError(err)}\n`);
    } finally {
      loadingVarRefs.value = { ...loadingVarRefs.value, [refId]: false };
    }
  }
}

async function evaluateAllWatches(frameId?: number): Promise<void> {
  if (!client || watchItems.value.length === 0) {
    return;
  }
  const targetFrame = frameId ?? activeFrameId.value ?? undefined;
  const updated: DapWatchItem[] = [];
  for (const item of watchItems.value) {
    try {
      const res = await client.evaluate(item.expression, targetFrame, "watch");
      updated.push({
        expression: item.expression,
        value: res.result,
      });
    } catch (err) {
      updated.push({
        expression: item.expression,
        value: "",
        error: formatError(err),
      });
    }
  }
  watchItems.value = updated;
}

async function addWatch(): Promise<void> {
  const expr = watchInput.value.trim();
  if (!expr) {
    return;
  }
  watchInput.value = "";
  if (watchItems.value.some((item) => item.expression === expr)) {
    return;
  }
  const nextItem: DapWatchItem = { expression: expr, value: "—" };
  watchItems.value = [...watchItems.value, nextItem];
  if (client && isPaused.value) {
    await evaluateAllWatches();
  }
}

function removeWatch(expression: string): void {
  watchItems.value = watchItems.value.filter((item) => item.expression !== expression);
}

async function submitRepl(): Promise<void> {
  const expr = replInput.value.trim();
  if (!expr || !client || !isPaused.value) {
    return;
  }
  replInput.value = "";
  appendConsole("input", `> ${expr}\n`);
  try {
    const res = await client.evaluate(expr, activeFrameId.value ?? undefined, "repl");
    appendConsole("result", `${res.result}\n`);
  } catch (err) {
    appendConsole("stderr", `${formatError(err)}\n`);
  }
}

function toggleSection(key: keyof typeof openSections.value): void {
  openSections.value[key] = !openSections.value[key];
}

watch(
  () => props.rootPath,
  () => {
    void stopSession();
    programTouched.value = false;
    programPath.value = "";
    void loadAdapters();
  },
  { immediate: true },
);

watch(
  () => [props.activeFilePath, selectedAdapterId.value],
  () => {
    maybePrefillProgram();
  },
);

watch(
  () => props.breakpoints,
  (nextBreakpoints) => {
    if (client && isSessionActive.value) {
      void client.syncAllBreakpoints(nextBreakpoints).catch(() => {
        // Ignore transient sync errors while adapter transitions state.
      });
    }
  },
  { deep: true },
);

onUnmounted(() => {
  if (client) {
    client.dispose();
    client = null;
  }
  emit("stopped-location", null);
});
</script>

<template>
  <section class="dbg-pane" aria-label="运行和调试面板">
    <header class="dbg-header">
      <div class="dbg-title-group">
        <Bug :size="14" class="dbg-title-icon" />
        <span class="dbg-title">运行和调试</span>
        <span
          v-if="props.lspServers && props.lspServers.length > 0"
          class="dbg-lsp-pill"
          :title="`已就绪语言服务：${availableLspCount}/${props.lspServers.length}`"
        >
          LSP {{ availableLspCount }}/{{ props.lspServers.length }}
        </span>
      </div>
      <button
        type="button"
        class="hw-icon"
        :disabled="!props.rootPath || loadingAdapters"
        title="刷新调试适配器列表"
        aria-label="刷新调试适配器列表"
        @click="loadAdapters()"
      >
        <RefreshCw :size="14" :class="{ 'cs-spin': loadingAdapters }" />
      </button>
    </header>

    <!-- Transport Toolbar -->
    <div class="dbg-transport" role="toolbar" aria-label="调试控制栏">
      <button
        v-if="!isSessionActive"
        type="button"
        class="dbg-primary-btn"
        :disabled="!canStart"
        title="启动调试"
        @click="startSession()"
      >
        <Play :size="13" />
        <span>启动</span>
      </button>
      <button
        v-else
        type="button"
        class="hw-icon"
        title="重启调试"
        aria-label="重启调试"
        @click="restartSession()"
      >
        <RotateCcw :size="14" />
      </button>

      <button
        type="button"
        class="hw-icon"
        :disabled="!isPaused"
        title="继续 (F5)"
        aria-label="继续"
        @click="stepAction('continue')"
      >
        <Play :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon"
        :disabled="!isRunning"
        title="暂停"
        aria-label="暂停"
        @click="stepAction('pause')"
      >
        <Pause :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon"
        :disabled="!isPaused"
        title="单步跳过 (F10)"
        aria-label="单步跳过"
        @click="stepAction('next')"
      >
        <StepForward :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon"
        :disabled="!isPaused"
        title="单步进入 (F11)"
        aria-label="单步进入"
        @click="stepAction('stepIn')"
      >
        <ArrowDownToLine :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon"
        :disabled="!isPaused"
        title="单步跳出 (Shift+F11)"
        aria-label="单步跳出"
        @click="stepAction('stepOut')"
      >
        <ArrowUpFromLine :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon dbg-stop-btn"
        :disabled="!isSessionActive"
        title="停止调试"
        aria-label="停止调试"
        @click="stopSession()"
      >
        <Square :size="13" />
      </button>
    </div>

    <p v-if="errorText" class="dbg-banner is-error" role="alert">{{ errorText }}</p>
    <p v-else-if="statusText" class="dbg-banner" role="status">{{ statusText }}</p>

    <div class="dbg-scroll">
      <!-- Adapter & Launch Config -->
      <div class="dbg-config">
        <div class="dbg-field">
          <div class="dbg-field-head">
            <label for="dbg-adapter-select" class="dbg-label">调试适配器</label>
            <span
              v-if="selectedAdapter"
              class="dbg-badge"
              :class="selectedAdapter.available ? 'is-ok' : 'is-warn'"
            >
              {{ selectedAdapter.available ? "可用" : "未安装" }}
            </span>
          </div>
          <select
            id="dbg-adapter-select"
            v-model="selectedAdapterId"
            class="dbg-select"
            :disabled="isSessionActive || adapters.length === 0"
          >
            <option v-if="adapters.length === 0" value="">暂无可用适配器</option>
            <option v-for="adapter in adapters" :key="adapter.adapterId" :value="adapter.adapterId">
              {{ adapter.displayName }} ({{ adapter.adapterId }})
              {{ adapter.available ? "" : " - 未安装" }}
            </option>
          </select>
          <p
            v-if="selectedAdapter && !selectedAdapter.available && selectedAdapter.installHint"
            class="dbg-hint"
          >
            {{ selectedAdapter.installHint }}
          </p>
        </div>

        <label class="dbg-field">
          <span class="dbg-label">目标程序路径</span>
          <input
            v-model="programPath"
            type="text"
            class="dbg-input dbg-mono"
            :disabled="isSessionActive"
            placeholder="例如：bin/Debug/net11.0/App.dll 或 main.py"
            @input="programTouched = true"
          />
        </label>

        <label class="dbg-field">
          <span class="dbg-label">启动参数</span>
          <input
            v-model="argsText"
            type="text"
            class="dbg-input dbg-mono"
            :disabled="isSessionActive"
            placeholder="可选，支持引号包裹含空格参数"
          />
        </label>

        <label class="dbg-checkbox-row">
          <input
            v-model="stopOnEntry"
            type="checkbox"
            class="dbg-checkbox"
            :disabled="isSessionActive"
          />
          <span>入口处暂停 (Stop on entry)</span>
        </label>
      </div>

      <!-- Section 1: Variables -->
      <div class="dbg-section">
        <button
          type="button"
          class="dbg-section-head"
          :aria-expanded="openSections.variables"
          @click="toggleSection('variables')"
        >
          <ChevronDown v-if="openSections.variables" :size="13" />
          <ChevronRight v-else :size="13" />
          <span>变量</span>
        </button>
        <div v-if="openSections.variables" class="dbg-section-body">
          <p v-if="!isPaused" class="dbg-empty">程序暂停后将显示当前栈帧变量。</p>
          <p v-else-if="scopesList.length === 0" class="dbg-empty">当前栈帧无可用变量。</p>
          <div v-else class="dbg-var-tree">
            <div v-for="(entry, idx) in scopesList" :key="entry.scope.name" class="dbg-scope">
              <button type="button" class="dbg-scope-row" @click="toggleScope(idx)">
                <ChevronDown v-if="entry.expanded" :size="12" />
                <ChevronRight v-else :size="12" />
                <span>{{ entry.scope.name }}</span>
              </button>
              <div v-if="entry.expanded" class="dbg-var-list">
                <div v-if="entry.variables.length === 0" class="dbg-var-empty">（空）</div>
                <template v-for="v in entry.variables" :key="`${entry.scope.name}:${v.name}`">
                  <div
                    class="dbg-var-row"
                    :class="{ 'is-expandable': v.variablesReference > 0 }"
                    @click="toggleChildVariables(v)"
                  >
                    <span class="dbg-var-chevron">
                      <template v-if="v.variablesReference > 0">
                        <ChevronDown v-if="expandedVarRefs[v.variablesReference]" :size="11" />
                        <ChevronRight v-else :size="11" />
                      </template>
                    </span>
                    <span class="dbg-var-name" :title="v.type || v.name">{{ v.name }}</span>
                    <span class="dbg-var-eq">=</span>
                    <span class="dbg-var-val" :title="v.value">{{ v.value }}</span>
                  </div>
                  <div
                    v-if="v.variablesReference > 0 && expandedVarRefs[v.variablesReference]"
                    class="dbg-var-children"
                  >
                    <div v-if="loadingVarRefs[v.variablesReference]" class="dbg-var-empty">
                      加载中…
                    </div>
                    <div
                      v-for="child in childVariables[v.variablesReference] ?? []"
                      :key="`${v.variablesReference}:${child.name}`"
                      class="dbg-var-row is-child"
                    >
                      <span class="dbg-var-name" :title="child.type || child.name">
                        {{ child.name }}
                      </span>
                      <span class="dbg-var-eq">=</span>
                      <span class="dbg-var-val" :title="child.value">{{ child.value }}</span>
                    </div>
                  </div>
                </template>
              </div>
            </div>
          </div>
        </div>
      </div>

      <!-- Section 2: Watch -->
      <div class="dbg-section">
        <button
          type="button"
          class="dbg-section-head"
          :aria-expanded="openSections.watch"
          @click="toggleSection('watch')"
        >
          <ChevronDown v-if="openSections.watch" :size="13" />
          <ChevronRight v-else :size="13" />
          <span>监视 ({{ watchItems.length }})</span>
        </button>
        <div v-if="openSections.watch" class="dbg-section-body">
          <form class="dbg-inline-form" @submit.prevent="addWatch">
            <input
              v-model="watchInput"
              type="text"
              class="dbg-input dbg-mono"
              placeholder="输入要监视的表达式…"
              aria-label="添加监视表达式"
            />
            <button type="submit" class="hw-icon" title="添加监视" aria-label="添加监视">
              <Plus :size="13" />
            </button>
          </form>
          <p v-if="watchItems.length === 0" class="dbg-empty">暂无监视表达式。</p>
          <ul v-else class="dbg-list">
            <li v-for="item in watchItems" :key="item.expression" class="dbg-watch-row">
              <span class="dbg-var-name">{{ item.expression }}</span>
              <span class="dbg-var-eq">=</span>
              <span
                class="dbg-var-val"
                :class="{ 'is-danger': Boolean(item.error) }"
                :title="item.error || item.value"
              >
                {{ item.error || item.value }}
              </span>
              <button
                type="button"
                class="dbg-mini-btn"
                title="移除监视"
                aria-label="移除监视"
                @click="removeWatch(item.expression)"
              >
                <Trash2 :size="12" />
              </button>
            </li>
          </ul>
        </div>
      </div>

      <!-- Section 3: Call Stack -->
      <div class="dbg-section">
        <button
          type="button"
          class="dbg-section-head"
          :aria-expanded="openSections.callStack"
          @click="toggleSection('callStack')"
        >
          <ChevronDown v-if="openSections.callStack" :size="13" />
          <ChevronRight v-else :size="13" />
          <span>调用栈 ({{ stackFrames.length }})</span>
        </button>
        <div v-if="openSections.callStack" class="dbg-section-body">
          <p v-if="stackFrames.length === 0" class="dbg-empty">无活动调用栈。</p>
          <ul v-else class="dbg-list">
            <li
              v-for="frame in stackFrames"
              :key="frame.id"
              class="dbg-frame-row"
              :class="{ 'is-active': activeFrameId === frame.id }"
              tabindex="0"
              @click="selectFrame(frame)"
              @keydown.enter.prevent="selectFrame(frame)"
            >
              <span class="dbg-frame-name" :title="frame.name">{{ frame.name }}</span>
              <span class="dbg-frame-loc" :title="frame.relativePath ?? '外部代码'">
                {{ frame.relativePath ? `${frame.relativePath}:${frame.line}` : `:${frame.line}` }}
              </span>
            </li>
          </ul>
        </div>
      </div>

      <!-- Section 4: Breakpoints -->
      <div class="dbg-section">
        <button
          type="button"
          class="dbg-section-head"
          :aria-expanded="openSections.breakpoints"
          @click="toggleSection('breakpoints')"
        >
          <ChevronDown v-if="openSections.breakpoints" :size="13" />
          <ChevronRight v-else :size="13" />
          <span>断点 ({{ props.breakpoints.length }})</span>
        </button>
        <div v-if="openSections.breakpoints" class="dbg-section-body">
          <p v-if="props.breakpoints.length === 0" class="dbg-empty">
            暂无断点。点击编辑器行号左侧边距添加断点。
          </p>
          <ul v-else class="dbg-list">
            <li
              v-for="bp in props.breakpoints"
              :key="`${bp.relativePath}:${bp.line}`"
              class="dbg-bp-row"
            >
              <input
                type="checkbox"
                class="dbg-checkbox"
                :checked="bp.enabled"
                :aria-label="`切换断点 ${bp.relativePath}:${bp.line}`"
                @change="emit('toggle-breakpoint', bp.relativePath, bp.line)"
              />
              <Circle
                :size="9"
                class="dbg-bp-dot"
                :class="{ 'is-disabled': !bp.enabled }"
                fill="currentColor"
              />
              <button
                type="button"
                class="dbg-bp-link"
                :title="`${bp.relativePath}:${bp.line}`"
                @click="
                  emit('reveal-frame', { relativePath: bp.relativePath, line: bp.line, column: 1 })
                "
              >
                <span class="dbg-bp-path">{{ bp.relativePath }}</span>
                <span class="dbg-bp-line">:{{ bp.line }}</span>
              </button>
              <button
                type="button"
                class="dbg-mini-btn"
                title="删除断点"
                aria-label="删除断点"
                @click="emit('remove-breakpoint', bp.relativePath, bp.line)"
              >
                <Trash2 :size="12" />
              </button>
            </li>
          </ul>
        </div>
      </div>

      <!-- Section 5: Debug Console & REPL -->
      <div class="dbg-section">
        <button
          type="button"
          class="dbg-section-head"
          :aria-expanded="openSections.console"
          @click="toggleSection('console')"
        >
          <ChevronDown v-if="openSections.console" :size="13" />
          <ChevronRight v-else :size="13" />
          <span>调试控制台</span>
        </button>
        <div v-if="openSections.console" class="dbg-section-body">
          <div class="dbg-console-log" role="log" aria-live="polite">
            <p v-if="consoleEntries.length === 0" class="dbg-empty">暂无调试输出。</p>
            <div
              v-for="entry in consoleEntries"
              :key="entry.id"
              class="dbg-console-line"
              :class="`is-${entry.category}`"
            >
              {{ entry.text }}
            </div>
          </div>
          <form class="dbg-inline-form dbg-repl-form" @submit.prevent="submitRepl">
            <input
              v-model="replInput"
              type="text"
              class="dbg-input dbg-mono"
              :disabled="!isPaused"
              :placeholder="isPaused ? '在当前栈帧求值表达式…' : '暂停后可使用调试 REPL'"
              aria-label="调试控制台表达式"
            />
            <button
              type="submit"
              class="hw-icon"
              :disabled="!isPaused || !replInput.trim()"
              title="执行表达式"
              aria-label="执行表达式"
            >
              <Send :size="13" />
            </button>
          </form>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.dbg-pane {
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  min-height: 0;
  background: var(--surface);
  color: var(--text);
  font: 13px/1.4 var(--font-sans);
}

.dbg-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  height: 36px;
  min-height: 36px;
  padding: 0 10px;
  background: var(--surface-subtle);
  border-bottom: 1px solid var(--border);
}

.dbg-title-group {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.dbg-title-icon {
  color: var(--accent-text);
  flex: none;
}

.dbg-title {
  font-size: 12px;
  font-weight: 600;
  white-space: nowrap;
}

.dbg-lsp-pill {
  display: inline-flex;
  align-items: center;
  height: 18px;
  padding: 0 6px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent-text);
  font: 500 10px/1 var(--font-mono);
  font-variant-numeric: tabular-nums;
}

.dbg-transport {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 6px 8px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-subtle);
  flex-wrap: wrap;
}

.dbg-primary-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  height: 26px;
  padding: 0 10px;
  border: 0;
  border-radius: 4px;
  background: var(--accent);
  color: var(--on-accent);
  font: 500 12px/1 var(--font-sans);
  cursor: pointer;
}

.dbg-primary-btn > svg {
  display: block;
  flex: none;
}

.dbg-primary-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.dbg-stop-btn:not(:disabled) {
  color: var(--danger);
}

.dbg-banner {
  margin: 0;
  padding: 6px 10px;
  font-size: 12px;
  background: var(--surface-subtle);
  border-bottom: 1px solid var(--border);
  color: var(--text-muted);
}

.dbg-banner.is-error {
  color: var(--danger);
}

.dbg-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  overflow-x: hidden;
}

.dbg-config {
  display: grid;
  gap: 8px;
  padding: 10px;
  border-bottom: 1px solid var(--border);
}

.dbg-field {
  display: grid;
  gap: 4px;
}

.dbg-field-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.dbg-label {
  font-size: 11px;
  font-weight: 500;
  color: var(--text-muted);
}

.dbg-badge {
  display: inline-flex;
  align-items: center;
  height: 16px;
  padding: 0 6px;
  border-radius: 999px;
  font-size: 10px;
  font-weight: 600;
}

.dbg-badge.is-ok {
  color: var(--success);
  background: var(--surface-subtle);
  border: 1px solid var(--border);
}

.dbg-badge.is-warn {
  color: var(--warning);
  background: var(--surface-subtle);
  border: 1px solid var(--border);
}

.dbg-select,
.dbg-input {
  width: 100%;
  height: 28px;
  padding: 0 8px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: 12px/1.4 var(--font-sans);
  min-width: 0;
}

.dbg-select:focus,
.dbg-input:focus {
  outline: none;
  border-color: var(--accent);
}

.dbg-mono {
  font-family: var(--font-mono);
}

.dbg-hint {
  margin: 0;
  font-size: 11px;
  color: var(--warning);
  word-break: break-word;
}

.dbg-checkbox-row {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 12px;
  color: var(--text);
  white-space: nowrap;
  cursor: pointer;
}

.dbg-checkbox {
  width: 18px;
  height: 18px;
  margin: 0;
  flex: none;
  accent-color: var(--accent);
}

.dbg-section {
  border-bottom: 1px solid var(--border);
}

.dbg-section-head {
  display: flex;
  align-items: center;
  gap: 5px;
  width: 100%;
  height: 28px;
  padding: 0 8px;
  border: 0;
  background: var(--surface-subtle);
  color: var(--text);
  font: 600 11px/1 var(--font-sans);
  text-align: left;
  cursor: pointer;
}

.dbg-section-head:hover {
  background: var(--control-hover);
}

.dbg-section-body {
  padding: 6px 8px;
}

.dbg-empty {
  margin: 0;
  padding: 4px 2px;
  font-size: 12px;
  color: var(--text-muted);
}

.dbg-scope-row {
  display: flex;
  align-items: center;
  gap: 4px;
  width: 100%;
  height: 24px;
  padding: 0 2px;
  border: 0;
  background: transparent;
  color: var(--text-muted);
  font: 600 11px/1 var(--font-sans);
  cursor: pointer;
}

.dbg-var-list {
  padding-left: 8px;
}

.dbg-var-row {
  display: flex;
  align-items: center;
  gap: 4px;
  min-height: 22px;
  padding: 1px 4px;
  border-radius: 3px;
  font: 12px/1.3 var(--font-mono);
}

.dbg-var-row.is-expandable {
  cursor: pointer;
}

.dbg-var-row.is-expandable:hover {
  background: var(--control-hover);
}

.dbg-var-row.is-child {
  padding-left: 18px;
}

.dbg-var-chevron {
  display: inline-flex;
  width: 12px;
  color: var(--text-muted);
  flex: none;
}

.dbg-var-name {
  color: var(--accent-text);
  flex: none;
  max-width: 45%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dbg-var-eq {
  color: var(--text-muted);
  flex: none;
}

.dbg-var-val {
  color: var(--text);
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dbg-var-val.is-danger {
  color: var(--danger);
}

.dbg-var-empty {
  padding: 2px 16px;
  font-size: 11px;
  color: var(--text-muted);
}

.dbg-inline-form {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-bottom: 6px;
}

.dbg-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  gap: 2px;
}

.dbg-watch-row,
.dbg-bp-row {
  display: flex;
  align-items: center;
  gap: 5px;
  min-height: 24px;
  padding: 2px 4px;
  border-radius: 4px;
  font: 12px/1.3 var(--font-mono);
}

.dbg-watch-row:hover,
.dbg-bp-row:hover {
  background: var(--control-hover);
}

.dbg-frame-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  min-height: 24px;
  padding: 2px 6px;
  border-radius: 4px;
  cursor: pointer;
  font-size: 12px;
}

.dbg-frame-row:hover {
  background: var(--control-hover);
}

.dbg-frame-row.is-active {
  background: var(--accent-soft);
  color: var(--accent-text);
}

.dbg-frame-name {
  font-family: var(--font-mono);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dbg-frame-loc {
  font: 11px/1.2 var(--font-mono);
  color: var(--text-muted);
  flex: none;
  max-width: 50%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dbg-bp-dot {
  color: var(--danger);
  flex: none;
}

.dbg-bp-dot.is-disabled {
  color: var(--text-muted);
}

.dbg-bp-link {
  display: inline-flex;
  align-items: center;
  flex: 1;
  min-width: 0;
  padding: 0;
  border: 0;
  background: transparent;
  color: var(--text);
  font: inherit;
  text-align: left;
  cursor: pointer;
}

.dbg-bp-path {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dbg-bp-line {
  color: var(--text-muted);
  flex: none;
  font-variant-numeric: tabular-nums;
}

.dbg-mini-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  flex: none;
}

.dbg-mini-btn:hover {
  color: var(--danger);
  background: var(--control);
}

.dbg-console-log {
  max-height: 160px;
  overflow-y: auto;
  padding: 6px;
  margin-bottom: 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface-subtle);
  font: 11px/1.45 var(--font-mono);
  white-space: pre-wrap;
  word-break: break-word;
}

.dbg-console-line.is-stderr {
  color: var(--danger);
}

.dbg-console-line.is-input {
  color: var(--accent-text);
}

.dbg-console-line.is-result {
  color: var(--success);
}

.dbg-repl-form {
  margin-bottom: 0;
}
</style>
