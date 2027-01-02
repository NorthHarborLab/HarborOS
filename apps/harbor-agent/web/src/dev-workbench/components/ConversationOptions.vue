<script setup lang="ts">
import { agentFeedback } from "../agentFeedback";
import { tAgent } from "../agentLocale";
import { computed, nextTick, ref, watch } from "vue";
import {
  ArrowLeft,
  Check,
  Cpu,
  Cable,
  Workflow,
  Settings2,
  Server,
  RefreshCcw,
  ExternalLink,
  Info,
  KeyRound,
  Orbit,
  SquareTerminal,
  ChevronDown,
  ChevronRight,
  Gauge,
  RefreshCw,
  Search,
  SlidersHorizontal,
  Sparkles,
  Terminal,
} from "lucide-vue-next";
import {
  routeName,
  engineRoutes,
  type EngineRoute,
  type ApiMode,
  type AgentCatalog,
  type AiSection,
} from "../helpers/engineRoutes";
import { formatUtcToDesktopDateTime, type DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import { quotaWindowName } from "../helpers/quotaWindow";
import ComposerPopover from "./ComposerPopover.vue";

const props = defineProps<{
  catalog?: AgentCatalog;
  apiMode?: ApiMode;
  engine: DesktopDevEngineKind;
  hasSession: boolean;
  canCustom?: boolean;
  engineLocked: boolean;
  accountAvailable: boolean;
  accountLocked: boolean;
  projectKey: boolean;
  loading?: boolean;
  locked?: boolean;
  sending?: boolean;
}>();
const emit = defineEmits<{
  refresh: [];
  insert: [command: string];
  engine: [route: EngineRoute];
  manage: [section: AiSection];
  account: [projectKey: boolean];
}>();
const custom = computed(() => props.engine === "custom");
const current = computed(() => (props.engine === "custom" ? props.apiMode : props.engine));
const engineIcons = {
  codex: SquareTerminal,
  agy: Orbit,
  opencode: SquareTerminal,
  cursor: SquareTerminal,
  "deepseek-harness": Cpu,
  assistant: Cpu,
  direct: Cable,
};
const engines = engineRoutes;
const manageTrigger = ref<HTMLButtonElement>();
const management = computed(
  () =>
    [
      { id: "engines", icon: Cpu, text: tAgent("引擎管理", "Engines") },
      { id: "providers", icon: Server, text: tAgent("供应商与模型", "Providers and models") },
      { id: "skills", icon: Sparkles, text: tAgent("Skill 中心", "Skill center") },
      { id: "mcp", icon: Workflow, text: tAgent("MCP 中心", "MCP center") },
      { id: "sync", icon: RefreshCcw, text: tAgent("跨平台同步", "Cross-platform sync") },
      { id: "auth", icon: KeyRound, text: tAgent("认证管理", "Authentication") },
    ] as const,
);
function needsModel(route: EngineRoute) {
  return route === "direct" || route === "assistant";
}
const accounts = [
  { key: false, label: "本机 CLI", icon: Terminal },
  { key: true, label: "项目密钥", icon: KeyRound },
];
type Picker = "engine" | "account" | "management";
const view = ref<"main" | "commands" | Picker>("main");
const engineTrigger = ref<HTMLButtonElement>();
const accountTrigger = ref<HTMLButtonElement>();
const choices = ref<HTMLElement>();
async function openPicker(picker: Picker) {
  view.value = picker;
  await nextTick();
  const list = choices.value;
  if (!list) return;
  (
    list.querySelector<HTMLButtonElement>('button[aria-pressed="true"]:enabled') ??
    list.querySelector<HTMLButtonElement>("button:enabled")
  )?.focus();
}
function chooseEngine(engine: EngineRoute, close: () => void) {
  if (props.engineLocked || (needsModel(engine) && !props.canCustom)) return;
  if (engine === current.value) return back();
  close();
  emit("engine", engine);
}
function chooseAccount(key: boolean, close: () => void) {
  if (props.accountLocked || !props.accountAvailable) return;
  if (key === props.projectKey) return back();
  close();
  emit("account", key);
}
function navigateChoices(event: KeyboardEvent) {
  const buttons = Array.from(
    choices.value?.querySelectorAll<HTMLButtonElement>("button:enabled") ?? [],
  );
  const index = buttons.indexOf(event.target as HTMLButtonElement);
  if (index < 0) return;
  const positions: Record<string, number> = {
    ArrowUp: (index + buttons.length - 1) % buttons.length,
    ArrowDown: (index + 1) % buttons.length,
    Home: 0,
    End: buttons.length - 1,
  };
  const next = buttons[positions[event.key] ?? -1];
  if (next) {
    event.preventDefault();
    next.focus();
  }
}
const search = ref("");
const searchBox = ref<HTMLInputElement>();
const commandTrigger = ref<HTMLButtonElement>();
const quotaOpen = ref(false);
const windows = computed(
  () =>
    props.catalog?.quotas.map((quota) => ({
      ...quota,
      label: quotaWindowName(quota.name, props.catalog?.engine === "codex"),
    })) ?? [],
);
const formatLocalTime = (value: string) =>
  formatUtcToDesktopDateTime(value, { includeSeconds: false });
const isCommand = computed(() => props.catalog?.protocol === "acp");
const commandLabel = computed(() => (isCommand.value ? "命令" : "技能"));
const filtered = computed(() => {
  const query = search.value.trim().replace(/^[$/]/u, "").toLowerCase();
  return (props.catalog?.commands ?? []).filter(
    (cmd) =>
      !query ||
      [cmd.name, cmd.description, cmd.scope].some((text) => text.toLowerCase().includes(query)),
  );
});
function reset() {
  view.value = "main";
  quotaOpen.value = false;
  search.value = "";
}
function browse() {
  search.value = "";
  view.value = "commands";
  void nextTick(() => searchBox.value?.focus());
}
function back() {
  const trigger =
    view.value === "management"
      ? manageTrigger
      : view.value === "engine"
        ? engineTrigger
        : view.value === "account"
          ? accountTrigger
          : commandTrigger;
  view.value = "main";
  void nextTick(() => trigger.value?.focus());
}
function pick(name: string, close: () => void) {
  if (props.sending || !name) return;
  close();
  emit("insert", (isCommand.value ? "/" : "$") + name);
}
function onKey(e: KeyboardEvent, close: () => void) {
  if (e.isComposing) return;
  if (e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    back();
  } else if (e.key === "Enter" && e.target === searchBox.value) {
    e.preventDefault();
    if (filtered.value[0]) pick(filtered.value[0].name, close);
  } else if (e.key === "ArrowDown" || e.key === "ArrowUp") {
    const buttons = Array.from(
      (e.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>(
        ".dw-command-list button",
      ),
    );
    const index = buttons.indexOf(e.target as HTMLButtonElement);
    if (!buttons.length || (index < 0 && e.target !== searchBox.value)) return;
    e.preventDefault();
    const next = index + (e.key === "ArrowDown" ? 1 : -1);
    (buttons[next] ?? searchBox.value)?.focus();
  }
}
watch(
  () => props.catalog?.warnings.join("、"),
  (warnings) => {
    if (!warnings) return;
    const label = custom.value ? tAgent("预算", "Budget") : tAgent("暂不可用", "Unavailable");
    void agentFeedback.tip.warning(`${label} · ${warnings}`);
  },
  { immediate: true },
);
</script>
<template>
  <ComposerPopover
    :label="tAgent('更多对话选项', 'Conversation options')"
    test-id="conversation-options"
    @open="reset"
  >
    <template #button><SlidersHorizontal :size="16" /></template>
    <template #default="{ close }">
      <div
        v-if="view === 'engine' || view === 'account' || view === 'management'"
        class="dw-options dw-option-picker"
        @keydown.esc.stop.prevent="back"
      >
        <div class="dw-option-head">
          <button type="button" aria-label="返回对话选项" @click="back">
            <ArrowLeft :size="16" />
          </button>
          <strong>{{
            view === "management"
              ? tAgent("AI 配置", "AI settings")
              : view === "engine"
                ? tAgent("选择引擎", "Select engine")
                : "凭据来源"
          }}</strong>
        </div>
        <div ref="choices" class="dw-option-list" @keydown="navigateChoices">
          <template v-if="view === 'engine'">
            <button
              v-for="item in engines"
              :key="item"
              type="button"
              :aria-pressed="item === current"
              :disabled="engineLocked || (needsModel(item) && !canCustom)"
              @click="chooseEngine(item, close)"
            >
              <component :is="engineIcons[item]" :size="18" />
              {{ routeName(item) }}
              <Check v-if="item === current" :size="16" />
            </button>
          </template>
          <template v-else-if="view === 'management'">
            <button
              v-for="link in management"
              :key="link.id"
              type="button"
              :data-testid="'ai-settings-' + link.id"
              @click="
                close();
                emit('manage', link.id);
              "
            >
              <component :is="link.icon" :size="16" />
              {{ link.text }}
              <ExternalLink :size="14" />
            </button>
          </template>
          <template v-else>
            <button
              v-for="item in accounts"
              :key="item.label"
              type="button"
              :aria-pressed="item.key === projectKey"
              :disabled="accountLocked || !accountAvailable"
              @click="chooseAccount(item.key, close)"
            >
              <component :is="item.icon" :size="18" />
              {{ item.label }}
              <Check v-if="item.key === projectKey" :size="16" />
            </button>
          </template>
        </div>
        <p v-if="view === 'management'" class="dw-picker-note">
          <Info :size="14" />
          {{
            catalog?.runtime?.skills && catalog.runtime.mcp
              ? tAgent(
                  "在 AI 配置中预览并确认同步。返回后刷新目录。",
                  "Preview and confirm sync in AI settings. Refresh when you return.",
                )
              : tAgent(
                  "Skill 和 MCP 由本机引擎加载，API 会话不自动接入。",
                  "Native engines load Skills and MCP. API sessions do not import them.",
                )
          }}
        </p>
        <p v-else-if="view === 'account' || hasSession" class="dw-picker-note">
          <Info :size="14" />
          {{
            view === "account"
              ? "项目密钥使用兼容模式，可能产生费用。"
              : "切换引擎会新建会话，当前对话将保留。"
          }}
        </p>
      </div>
      <div
        v-else-if="view === 'commands' && catalog && !projectKey"
        class="dw-options dw-command-browser"
        @keydown="onKey($event, close)"
      >
        <div class="dw-option-head">
          <button type="button" aria-label="返回对话选项" @click="back">
            <ArrowLeft :size="16" />
          </button>
          <strong>插入{{ commandLabel }}</strong
          ><small>{{ filtered.length }}</small>
        </div>
        <label class="dw-command-filter"
          ><Search :size="14" /><input
            ref="searchBox"
            v-model="search"
            :aria-label="'搜索' + commandLabel"
            :placeholder="'搜索' + commandLabel + '名称或描述'"
            autocomplete="off"
        /></label>
        <div class="dw-command-list">
          <button
            v-for="cmd in filtered"
            :key="cmd.name + '-' + cmd.scope"
            type="button"
            :aria-description="cmd.description"
            :disabled="sending"
            @click="pick(cmd.name, close)"
          >
            <span>{{ isCommand ? "/" : "$" }}{{ cmd.name }}</span
            ><small>{{
              cmd.scope === "user"
                ? "个人"
                : cmd.scope === "repo"
                  ? "项目"
                  : cmd.scope === "plugin"
                    ? "插件"
                    : cmd.scope
            }}</small>
          </button>
          <p v-if="!filtered.length" role="status">未找到匹配的{{ commandLabel }}</p>
        </div>
      </div>
      <div v-else class="dw-options">
        <header class="dw-option-head">
          <button
            type="button"
            ref="engineTrigger"
            data-testid="composer-engine-select"
            class="dw-engine-trigger"
            :aria-label="
              tAgent('选择研发引擎，当前为', 'Select engine, current: ') + routeName(current)
            "
            :disabled="engineLocked"
            @click="openPicker('engine')"
          >
            <span class="dw-option-emblem"
              ><component :is="current ? engineIcons[current] : Cpu" :size="20"
            /></span>
            <span class="dw-engine-meta">
              <span class="dw-engine-choice"
                >{{ routeName(current) }}<ChevronRight v-if="!engineLocked" :size="14"
              /></span>
              <small v-if="projectKey">项目密钥 · 兼容模式</small>
              <small v-else-if="loading" role="status">正在刷新引擎目录…</small>
              <small v-else-if="catalog">
                {{
                  custom
                    ? "MistyBerry API"
                    : catalog.accountType === "chatgpt"
                      ? "ChatGPT"
                      : catalog.accountType || "本机配置"
                }}
                · {{ catalog.protocol }}
              </small>
            </span>
          </button>
          <button
            v-if="!projectKey"
            type="button"
            :aria-label="custom ? '刷新场景和额度' : '刷新本机引擎目录'"
            :disabled="loading || locked"
            @click="emit('refresh')"
          >
            <RefreshCw :size="15" />
          </button>
        </header>
        <div class="dw-option-list">
          <button
            type="button"
            ref="manageTrigger"
            data-testid="ai-settings-menu"
            @click="openPicker('management')"
          >
            <Settings2 :size="16" />{{ tAgent("AI 配置", "AI settings")
            }}<small>Skill · MCP · {{ tAgent("认证", "Auth") }}</small
            ><ChevronRight :size="14" />
          </button>
          <details v-if="apiMode === 'assistant' && catalog?.assistantPolicy" class="dw-policy">
            <summary>
              {{ tAgent("查看编程指令", "View coding instructions") }} ·
              {{ catalog.assistantPolicy.version }}
            </summary>
            <p>
              {{ tAgent("最多回看", "Up to") }} {{ catalog.assistantPolicy.historyTurns }}
              {{ tAgent("轮完整问答，含本轮输入最多", "prior exchanges, up to") }}
              {{ catalog.assistantPolicy.contextChars.toLocaleString() }}
              {{ tAgent("字符。", "characters including your message.") }}
            </p>
            <p>
              {{ tAgent("每轮推理上限", "Calls per turn") }}
              {{ catalog.assistantPolicy.maxCalls }} · {{ tAgent("工具上限", "Tools") }}
              {{ catalog.assistantPolicy.maxTools }} · {{ tAgent("输出预算", "Output budget") }}
              {{ catalog.assistantPolicy.maxOutputTokens.toLocaleString() }} tokens
              {{ tAgent("，单次最多", "with a per-call cap of") }}
              {{ catalog.assistantPolicy.maxTokensPerCall.toLocaleString() }} tokens
            </p>
            <p lang="en">{{ catalog.assistantPolicy.systemPrompt }}</p>
          </details>
        </div>
        <div v-if="accountAvailable" class="dw-option-list">
          <button
            type="button"
            ref="accountTrigger"
            :disabled="accountLocked"
            @click="openPicker('account')"
          >
            <KeyRound :size="16" />凭据来源<small>{{ projectKey ? "项目密钥" : "本机 CLI" }}</small
            ><ChevronRight :size="14" />
          </button>
        </div>
        <template v-if="!projectKey">
          <div class="dw-option-list"><slot :close="close" /></div>
          <div v-if="catalog && (catalog.commands.length || windows.length)" class="dw-option-list">
            <button
              v-if="catalog.commands.length"
              ref="commandTrigger"
              type="button"
              aria-label="插入命令或技能"
              :disabled="sending"
              @click="browse"
            >
              <component :is="isCommand ? Terminal : Sparkles" :size="16" />{{ commandLabel
              }}<small>{{ catalog.commands.length }}</small
              ><ChevronRight :size="14" />
            </button>
            <button
              v-if="windows.length"
              type="button"
              :aria-expanded="quotaOpen"
              @click="quotaOpen = !quotaOpen"
            >
              <Gauge :size="16" />用量额度
              <small>{{
                windows.length === 1
                  ? "剩余 " + windows[0]!.remainingPercent + "%"
                  : windows.length + " 个窗口"
              }}</small>
              <component :is="quotaOpen ? ChevronDown : ChevronRight" :size="14" />
            </button>
            <div v-if="quotaOpen" class="dw-option-quotas">
              <div v-for="(quota, index) in windows" :key="index">
                <div>
                  {{ quota.label }}<span>剩余 {{ quota.remainingPercent }}%</span>
                </div>
                <progress :aria-label="quota.label" :value="quota.remainingPercent" max="100" />
                <small v-if="quota.resetsAt">{{ formatLocalTime(quota.resetsAt) }} 重置</small>
              </div>
            </div>
          </div>
        </template>
      </div>
    </template>
  </ComposerPopover>
</template>
