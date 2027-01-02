<script setup lang="ts">
import {
  directNotice,
  routeOf,
  routeName,
  selectRoute,
  type EngineRoute,
} from "../helpers/engineRoutes";
import { tAgent } from "../agentLocale";
import { agentFeedback } from "../agentFeedback";
import { handleEnter } from "../helpers/keyboard";
import AttachmentButton from "./AttachmentButton.vue";
import AttachmentPicker from "./AttachmentPicker.vue";
import { attachmentSize, eventAttachments, type AttachmentApi } from "../helpers/attachments";
import { computed, ref, watch, nextTick } from "vue";
import { RefreshCw, Send, Square, X } from "lucide-vue-next";
import type { DesktopDevSession, DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import type { SideChatState } from "../useSideChat";
import ComposerSuggestions from "./ComposerSuggestions.vue";
import { sourceLabel, eventSources, type SourceApi } from "../helpers/composerSources";
import { eventQuotes, quoteSize, type QuoteApi, type DraftQuote } from "../helpers/messageQuotes";
import { formatSessionStatusMeta } from "../definitions/constants";
import AgentMarkdown from "./AgentMarkdown.vue";
import MessageQuoteModal from "./MessageQuoteModal.vue";

const input = ref<HTMLTextAreaElement>();
const suggestions = ref<InstanceType<typeof ComposerSuggestions>>();
const picker = ref<InstanceType<typeof AttachmentPicker>>();
const props = defineProps<{
  state: SideChatState;
  workspaceId: string;
  api: QuoteApi & AttachmentApi & SourceApi;
  canReference?: boolean;
  sessions: DesktopDevSession[];
  mainId: string | null;
  mainEngine: DesktopDevEngineKind;
  canMedia?: boolean;
  canCustom?: boolean;
  mainQuotes: DraftQuote[];
  sourceSize: number;
  allowReturn: boolean;
}>();
const emit = defineEmits<{
  open: [id: string];
  copy: [text: string];
  transfer: [item: DraftQuote];
}>();
const {
  id,
  session,
  params,
  discovery,
  messages,
  prompt,
  attachments,
  sources,
  sourceSize: sideSourceSize,
  quotes,
  loading,
  busy,
  issue,
  running,
  canSend,
  needsInput,
} = props.state;
const picking = ref<"side" | "main">();
const other = computed(() =>
  props.sessions.filter(
    (item) => item.workspaceId === props.workspaceId && item.id !== props.mainId && !item.archived,
  ),
);
const list = ref<HTMLElement>();
const follow = ref(true);
const shown = ref(40);
function track() {
  const node = list.value;
  if (node) follow.value = node.scrollHeight - node.clientHeight - node.scrollTop < 48;
}
watch(
  [
    id,
    () => props.mainId,
    () => props.workspaceId,
    () => props.mainEngine,
    () => props.allowReturn,
  ],
  () => {
    picking.value = undefined;
  },
);
watch(
  () => issue.value || session.value?.lastError,
  (error) => {
    if (error) void agentFeedback.tip.error(error);
  },
  { immediate: true },
);
watch(id, () => {
  shown.value = 40;
  follow.value = true;
});
watch([list, messages], () => {
  if (follow.value)
    void nextTick(() => {
      if (list.value) list.value.scrollTop = list.value.scrollHeight;
    });
});
function add(item: DraftQuote) {
  if (picking.value === "main" && props.allowReturn && props.mainEngine === item.destination)
    emit("transfer", item);
  if (picking.value === "side" && params.value.engine === item.destination)
    quotes.value = [...quotes.value, item];
  picking.value = undefined;
}
function setRoute(event: Event) {
  params.value = selectRoute((event.target as HTMLSelectElement).value as EngineRoute);
}
function select(event: Event) {
  props.state.select((event.target as HTMLSelectElement).value || null, params.value.engine);
}
function submit(event: KeyboardEvent) {
  if (suggestions.value?.keydown(event)) return;
  if (event.ctrlKey || event.metaKey) handleEnter(event, () => void props.state.send());
}
</script>
<template>
  <section
    class="dw-side-chat"
    @paste="picker?.receive($event)"
    @dragover.prevent
    @drop.prevent="picker?.receive($event)"
    aria-label="独立侧聊"
  >
    <div class="dw-side-controls">
      <select
        class="dw-compact-select"
        aria-label="侧聊会话"
        :disabled="busy"
        :value="id ?? ''"
        @change="select"
      >
        <option value="">新建侧聊</option>
        <option v-for="item in other" :key="item.id" :value="item.id">
          {{ routeName(routeOf(item)) }} · {{ item.title }}
        </option>
      </select>
      <button
        type="button"
        class="button"
        aria-label="刷新侧聊"
        :disabled="busy || loading"
        @click="
          discovery.refresh();
          state.refresh();
        "
      >
        <RefreshCw :size="14" />
      </button>
      <button
        v-if="id"
        type="button"
        class="button"
        :disabled="busy || loading"
        @click="emit('open', id)"
      >
        主区打开
      </button>
    </div>
    <div class="dw-side-controls">
      <select
        class="dw-compact-select"
        :value="routeOf(params)"
        aria-label="侧聊引擎"
        :disabled="!!id || busy || !!quotes.length || !!attachments.length"
        @change="setRoute"
      >
        <option value="codex">Codex</option>
        <option value="agy">Antigravity</option>
        <option value="opencode">OpenCode</option>
        <option value="cursor">Cursor</option>
        <option value="assistant" :disabled="!canCustom">{{ routeName("assistant") }}</option>
        <option value="direct" :disabled="!canCustom">{{ routeName("direct") }}</option>
      </select>
      <select
        v-model="params.model"
        class="dw-compact-select"
        aria-label="侧聊模型"
        :disabled="
          busy ||
          running ||
          loading ||
          (params.engine === 'custom' &&
            (!!id || (!!discovery.selected.value && (!!attachments.length || !!quotes.length))))
        "
      >
        <option value="" :disabled="params.engine === 'custom'">
          {{
            params.engine === "custom" ? tAgent("选择 API 模型", "Choose API model") : "默认模型"
          }}
        </option>
        <option v-for="item in discovery.catalog.value?.models" :key="item.id" :value="item.id">
          {{ item.name }}
        </option>
      </select>
    </div>
    <p class="dw-artifact-hint">
      <span v-if="discovery.issue.value" role="status">{{ discovery.issue.value }}</span>
      <template v-if="params.engine === 'custom'">
        {{ discovery.selected.value?.name || "API" }} ·
        <template v-if="params.apiMode === 'direct'">{{ directNotice() }}</template>
        <template v-else>{{
          tAgent(
            "编程指令与近期完整问答将发送给模型，可能计费。",
            "Coding instructions and recent exchanges will be included. Charges may apply.",
          )
        }}</template>
        {{ discovery.catalog.value?.quotas[0]?.name }}
        {{ discovery.catalog.value?.warnings.join("、") }}
        <span v-if="state.lastCharge.value">上次调用 · {{ state.lastCharge.value }}</span>
        <button type="button" class="button" @click="discovery.refresh">刷新额度</button>
      </template>
      <template v-else>本机账号 · Plan</template>
      {{ session ? " · " + formatSessionStatusMeta(session.status).label : "" }}
    </p>
    <div ref="list" class="dw-side-list" @scroll="track">
      <p v-if="loading" role="status">正在加载侧聊…</p>
      <p v-else-if="!id" class="dw-artifact-hint">
        这里可以单独讨论问题。主会话的消息不会自动带入。发送后会在当前工作区新增会话。
      </p>
      <button v-if="messages.length > shown" type="button" class="button" @click="shown += 40">
        更早的消息
      </button>
      <article v-for="item in messages.slice(-shown)" :key="item.id">
        <strong
          >{{ item.kind === "user" ? "你" : routeName(routeOf(params)) }} · #{{
            item.startSequence
          }}</strong
        >
        <AgentMarkdown
          v-if="item.kind === 'assistant'"
          :content="item.content"
          @copy-code="emit('copy', $event)"
        />
        <div v-else class="dw-side-user">
          {{ item.content }}
          <div
            v-for="label in [
              ...eventAttachments(item.payload?.attachments),
              ...eventQuotes(item.payload?.quotes),
              ...eventSources(item.payload?.references),
            ]"
            :key="label"
          >
            {{ label }}
          </div>
        </div>
      </article>
      <p v-if="needsInput">侧聊等待确认，请在主区打开并处理审批或提问。</p>
    </div>
    <div class="dw-side-controls">
      <AttachmentButton
        v-if="params.apiMode !== 'direct'"
        :locked="busy || loading"
        :expanded="picker?.library"
        @choose="picker?.choose()"
        @manage="picker?.toggleLibrary()"
      />
      <button
        v-if="params.apiMode !== 'direct' && sessions.length"
        type="button"
        class="button"
        :disabled="busy || loading || quotes.length >= 4"
        @click="picking = 'side'"
      >
        引用到侧聊
      </button>
      <button
        v-if="id && messages.length"
        type="button"
        class="button"
        :disabled="!allowReturn || mainQuotes.length >= 4"
        @click="picking = 'main'"
      >
        摘录到主区
      </button>
      <button
        v-if="running"
        type="button"
        class="button side-action"
        :disabled="busy"
        :aria-label="tAgent('中断侧聊', 'Stop side chat')"
        :title="tAgent('中断侧聊', 'Stop side chat')"
        @click="state.interrupt"
      >
        <Square :size="14" />
      </button>
      <button
        v-else
        type="button"
        class="button primary side-action"
        :disabled="!canSend"
        :aria-label="tAgent('发送侧聊', 'Send side chat')"
        :title="tAgent('发送侧聊', 'Send side chat')"
        @click="state.send"
      >
        <Send :size="14" />
      </button>
    </div>
    <div v-if="quotes.length" class="dw-source-chips">
      <button
        v-for="(item, index) in quotes"
        :key="item.reference.revision"
        type="button"
        class="button"
        :disabled="busy"
        :aria-description="'移除 ' + item.label"
        @click="quotes = quotes.filter((_, i) => i !== index)"
      >
        <span class="dw-truncate">{{ item.label }}</span
        ><X :size="14" />
      </button>
    </div>
    <div v-if="sources.length" class="dw-source-chips">
      <button
        v-for="(source, index) in sources"
        :key="source.reference.revision"
        class="button"
        type="button"
        :disabled="busy"
        :aria-label="'移除 ' + sourceLabel(source.reference)"
        @click="sources = sources.filter((_, i) => i !== index)"
      >
        <span class="dw-truncate dw-mono">{{ sourceLabel(source.reference) }}</span
        ><X :size="14" />
      </button>
    </div>
    <ComposerSuggestions
      v-if="canReference && params.apiMode !== 'direct'"
      ref="suggestions"
      :key="workspaceId + '/' + id"
      :workspace-id="workspaceId"
      :existing="sources"
      :quote-size="quoteSize(quotes) + attachmentSize(attachments)"
      :api="api"
      :input="input"
      :locked="busy || loading"
      :compact="false"
      :draft="prompt"
      @edit="prompt = $event"
      @add="sources = [...sources, $event]"
    />
    <AttachmentPicker
      v-if="params.apiMode !== 'direct'"
      ref="picker"
      :can-media="canMedia"
      :draft-text="prompt"
      @draft="prompt = $event"
      :key="workspaceId + '/' + (id ?? 'new')"
      :api="api"
      :workspace-id="workspaceId"
      :existing="attachments"
      :locked="busy || loading"
      :destination="params.engine"
      :model="discovery.selected.value?.id"
      :inputs="discovery.selected.value?.inputs"
      :characters="quoteSize(quotes) + sideSourceSize"
      @change="attachments = $event"
      @focus="input?.focus()"
    />
    <textarea
      ref="input"
      v-model="prompt"
      @input="suggestions?.track()"
      @click="suggestions?.track()"
      @blur="suggestions?.blur()"
      @keyup.left="suggestions?.track()"
      @keyup.right="suggestions?.track()"
      class="dw-prompt-textarea"
      rows="3"
      maxlength="64000"
      aria-label="侧聊指令"
      :disabled="busy || loading"
      :placeholder="
        canReference && params.apiMode !== 'direct'
          ? '输入 @ 引用文件，Ctrl+Enter 发送'
          : '独立提问，Ctrl+Enter 发送'
      "
      @keydown="submit"
    />
    <MessageQuoteModal
      v-if="picking"
      :api="api"
      :workspace-id="workspaceId"
      :sessions="picking === 'main' ? sessions.filter((item) => item.id === id) : sessions"
      :preferred="(picking === 'main' ? id : mainId) ?? undefined"
      :destination="picking === 'main' ? mainEngine : params.engine"
      :existing="picking === 'main' ? mainQuotes : quotes"
      :source-size="picking === 'main' ? sourceSize : attachmentSize(attachments) + sideSourceSize"
      @confirm="add"
      @cancel="picking = undefined"
    />
  </section>
</template>

<style scoped>
.dw-side-chat .button.side-action {
  flex: none;
  width: 32px;
  min-width: 32px;
  height: 32px;
  padding: 0;
  margin-left: auto;
  border-radius: 50%;
}
</style>
