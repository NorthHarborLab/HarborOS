<script setup lang="ts">
import { agentFeedback } from "../agentFeedback";
import { tAgent } from "../agentLocale";
import { computed, nextTick, ref, watch } from "vue";
import {
  ArrowLeft,
  Check,
  Cpu,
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
import { chatEngineName } from "../definitions/constants";
import {
  formatUtcToDesktopDateTime,
  type DesktopDevEngineCatalog,
  type DesktopDevEngineKind,
} from "@harbor/desktop-sdk";
import { quotaWindowName } from "../helpers/quotaWindow";
import ComposerPopover from "./ComposerPopover.vue";

const props = defineProps<{
  catalog?: DesktopDevEngineCatalog;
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
  engine: [engine: DesktopDevEngineKind];
  account: [projectKey: boolean];
}>();
const custom = computed(() => props.engine === "custom");
const engineIcons = { codex: SquareTerminal, agy: Orbit, custom: Cpu };
const engines = computed<DesktopDevEngineKind[]>(() =>
  props.canCustom || custom.value ? ["codex", "agy", "custom"] : ["codex", "agy"],
);
const accounts = [
  { key: false, label: "本机 CLI", icon: Terminal },
  { key: true, label: "项目密钥", icon: KeyRound },
];
type Picker = "engine" | "account";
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
function chooseEngine(engine: DesktopDevEngineKind, close: () => void) {
  if (props.engineLocked || (engine === "custom" && !props.canCustom)) return;
  if (engine === props.engine) return back();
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
const isCommand = computed(() => props.catalog?.engine === "agy");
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
    view.value === "engine"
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
  <ComposerPopover label="更多对话选项" test-id="conversation-options" @open="reset">
    <template #button><SlidersHorizontal :size="16" /></template>
    <template #default="{ close }">
      <div
        v-if="view === 'engine' || view === 'account'"
        class="dw-options dw-option-picker"
        @keydown.esc.stop.prevent="back"
      >
        <div class="dw-option-head">
          <button type="button" aria-label="返回对话选项" @click="back">
            <ArrowLeft :size="16" />
          </button>
          <strong>{{ view === "engine" ? "选择引擎" : "凭据来源" }}</strong>
        </div>
        <div ref="choices" class="dw-option-list" @keydown="navigateChoices">
          <template v-if="view === 'engine'">
            <button
              v-for="item in engines"
              :key="item"
              type="button"
              :aria-pressed="item === engine"
              :disabled="engineLocked || (item === 'custom' && !canCustom)"
              @click="chooseEngine(item, close)"
            >
              <component :is="engineIcons[item]" :size="18" />
              {{ chatEngineName(item) }}
              <Check v-if="item === engine" :size="16" />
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
        <p v-if="view === 'account' || hasSession" class="dw-picker-note">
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
            :aria-label="'选择研发引擎，当前为' + chatEngineName(engine)"
            :disabled="engineLocked"
            @click="openPicker('engine')"
          >
            <span class="dw-option-emblem"><component :is="engineIcons[engine]" :size="20" /></span>
            <span class="dw-engine-meta">
              <span class="dw-engine-choice"
                >{{ chatEngineName(engine) }}<ChevronRight v-if="!engineLocked" :size="14"
              /></span>
              <small v-if="projectKey">项目密钥 · 兼容模式</small>
              <small v-else-if="loading" role="status">正在刷新引擎目录…</small>
              <small v-else-if="catalog">
                {{
                  catalog.accountType === "chatgpt" ? "ChatGPT" : catalog.accountType || "本机配置"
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
