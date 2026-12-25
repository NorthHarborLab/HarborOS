<script setup lang="ts">
import { t } from "../locale";
import { Braces, KeyRound, Plug, PlugZap, Radio, Send } from "lucide-vue-next";
import { computed, nextTick, ref } from "vue";
import { DEFAULT_SSE_URL, DEFAULT_WS_URL } from "../definitions/constants";
import type {
  DesktopApiStreamMode,
  PlaceholderTokenOption,
  StreamWorkspaceTab,
} from "../definitions/types";
import {
  deriveShortEndpointTitle,
  formatAndValidateJson,
  formatClockTime,
  insertPlaceholderAtCursor,
} from "../helpers";
import KeyValueTableEditor from "./KeyValueTableEditor.vue";

const props = defineProps<{
  tab: StreamWorkspaceTab;
  placeholderOptions: PlaceholderTokenOption[];
}>();

const emit = defineEmits<{
  "update-tab": [patch: Partial<StreamWorkspaceTab>];
  connect: [];
  disconnect: [];
  "send-ws-message": [];
  "clear-frames": [];
  "copy-text": [text: string, label: string];
  notify: [message: string, kind?: "success" | "error"];
}>();

const streamUrlInputRef = ref<HTMLInputElement>();
const showConfigPanel = ref(false);

const isBusyOrConnected = computed(
  () => props.tab.connectionState === "connecting" || props.tab.connectionState === "connected",
);

const connectionBadge = computed(() => {
  switch (props.tab.connectionState) {
    case "connected":
      return { label: t("实时连接中"), tone: "success" as const };
    case "connecting":
      return { label: t("正在握手中继…"), tone: "info" as const };
    case "error":
      return { label: t("连接异常"), tone: "danger" as const };
    default:
      return { label: t("未连接"), tone: "neutral" as const };
  }
});

function switchStreamMode(nextMode: DesktopApiStreamMode): void {
  if (isBusyOrConnected.value || props.tab.streamMode === nextMode) return;
  let nextUrl = props.tab.url;
  if (nextMode === "websocket" && nextUrl === DEFAULT_SSE_URL) {
    nextUrl = DEFAULT_WS_URL;
  } else if (nextMode === "sse" && nextUrl === DEFAULT_WS_URL) {
    nextUrl = DEFAULT_SSE_URL;
  }
  emit("update-tab", {
    streamMode: nextMode,
    url: nextUrl,
    title: `${nextMode === "websocket" ? "WS" : "SSE"} · ${deriveShortEndpointTitle(nextUrl, nextMode)}`,
  });
}

function handleStreamUrlInput(event: Event): void {
  const nextUrl = (event.target as HTMLInputElement).value;
  emit("update-tab", {
    url: nextUrl,
    title: `${props.tab.streamMode === "websocket" ? "WS" : "SSE"} · ${deriveShortEndpointTitle(nextUrl, props.tab.streamMode)}`,
  });
}

async function insertTokenIntoStreamUrl(token: string): Promise<void> {
  if (!token || isBusyOrConnected.value) return;
  const el = streamUrlInputRef.value;
  const { nextValue, nextCursor } = insertPlaceholderAtCursor(
    props.tab.url,
    token,
    el?.selectionStart,
    el?.selectionEnd,
  );
  emit("update-tab", {
    url: nextValue,
    title: `${props.tab.streamMode === "websocket" ? "WS" : "SSE"} · ${deriveShortEndpointTitle(nextValue, props.tab.streamMode)}`,
  });
  await nextTick();
  if (streamUrlInputRef.value) {
    streamUrlInputRef.value.focus();
    streamUrlInputRef.value.setSelectionRange(nextCursor, nextCursor);
  }
}

function handleFormatComposerJson(): void {
  const checked = formatAndValidateJson(props.tab.messageDraft);
  if (!checked.ok) {
    emit("notify", checked.error, "error");
    return;
  }
  emit("update-tab", { messageDraft: checked.formatted });
}

function handleComposerKeydown(event: KeyboardEvent): void {
  if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
    event.preventDefault();
    if (props.tab.connectionState === "connected") {
      emit("send-ws-message");
    }
  }
}
</script>

<template>
  <section
    class="ac-stream-pane"
    :aria-label="t('SSE 与 WebSocket 流式调试工作区')"
    data-testid="stream-workspace-pane"
  >
    <!-- Stream Address & Connection Bar -->
    <form
      class="ac-address-row"
      @submit.prevent="isBusyOrConnected ? emit('disconnect') : emit('connect')"
    >
      <div class="ac-seg-group">
        <button
          type="button"
          class="ac-seg-btn"
          :class="{ active: tab.streamMode === 'sse' }"
          :disabled="isBusyOrConnected"
          @click="switchStreamMode('sse')"
        >
          {{ t("SSE 事件流") }}
        </button>
        <button
          type="button"
          class="ac-seg-btn"
          :class="{ active: tab.streamMode === 'websocket' }"
          :disabled="isBusyOrConnected"
          @click="switchStreamMode('websocket')"
        >
          WebSocket
        </button>
      </div>

      <div class="ac-url-input-box">
        <input
          ref="streamUrlInputRef"
          type="text"
          class="ac-url-input ac-mono"
          :value="tab.url"
          :disabled="isBusyOrConnected"
          :placeholder="
            tab.streamMode === 'websocket'
              ? t('输入 ws:// 或 wss:// 地址，支持 {{baseUrl}} 与 {{secret:...}}')
              : t('输入 http:// 或 https:// SSE 地址，支持 {{baseUrl}} 与 {{secret:...}}')
          "
          :aria-label="t('流式调试目标地址')"
          data-testid="stream-url-input"
          @input="handleStreamUrlInput"
        />
      </div>

      <button
        type="button"
        class="button"
        :class="{ active: showConfigPanel }"
        @click="showConfigPanel = !showConfigPanel"
      >
        <span>{{ t("连接头与选项") }}</span>
        <span v-if="tab.headers.length > 0" class="ac-count-pill ac-num">{{
          tab.headers.length
        }}</span>
      </button>

      <button
        v-if="!isBusyOrConnected"
        type="submit"
        class="button primary"
        :disabled="!tab.url.trim()"
        :aria-description="t('签发一次性流式票据并连接宿主中继')"
        data-testid="stream-connect-btn"
      >
        <PlugZap :size="14" />
        <span>{{ t("连接") }}</span>
      </button>

      <button v-else type="submit" class="button" data-testid="stream-disconnect-btn">
        <Plug :size="14" />
        <span>{{ t("断开连接") }}</span>
      </button>
    </form>

    <!-- Token quick insert strip -->
    <div v-if="placeholderOptions.length > 0 && !isBusyOrConnected" class="ac-token-strip">
      <span class="ac-muted-caption">{{ t("快捷插入流地址：") }}</span>
      <button
        v-for="opt in placeholderOptions.slice(0, 8)"
        :key="opt.token"
        type="button"
        class="ac-token-chip ac-mono"
        :data-kind="opt.kind"
        :aria-description="opt.detail"
        @click="insertTokenIntoStreamUrl(opt.token)"
      >
        <KeyRound v-if="opt.kind === 'secret'" :size="14" />
        <span>{{ opt.label }}</span>
      </button>
    </div>

    <!-- Collapsible Headers & TLS/Subprotocols Config -->
    <div v-if="showConfigPanel" class="ac-stream-config-drawer">
      <div class="ac-two-col-fields ac-stream-extra-fields">
        <label v-if="tab.streamMode === 'websocket'" class="field">
          <span class="ac-field-label">{{ t("WebSocket 子协议（逗号分隔，可选）") }}</span>
          <input
            type="text"
            class="ac-mono"
            :value="tab.subprotocolsText"
            :disabled="isBusyOrConnected"
            :placeholder="t('例如 graphql-transport-ws, json')"
            @input="
              emit('update-tab', { subprotocolsText: ($event.target as HTMLInputElement).value })
            "
          />
        </label>

        <div class="field">
          <span class="ac-field-label">{{ t("校验上游 TLS 证书") }}</span>
          <label class="square-switch-row">
            <input
              type="checkbox"
              class="square-switch-input"
              :checked="tab.verifyTls"
              :disabled="isBusyOrConnected"
              @change="
                emit('update-tab', { verifyTls: ($event.target as HTMLInputElement).checked })
              "
            />
            <strong>{{ tab.verifyTls ? t("已开启") : t("已关闭") }}</strong>
          </label>
        </div>
      </div>

      <KeyValueTableEditor
        :rows="tab.headers"
        :key-placeholder="t('握手 Header 名 (如 Authorization)')"
        :value-placeholder="t('Header 值，支持 {{secret:secrets/...}}')"
        :placeholder-options="placeholderOptions"
        :disabled="isBusyOrConnected"
        @update:rows="emit('update-tab', { headers: $event })"
      />
    </div>

    <!-- Real-time Stream Timeline -->
    <div class="ac-stream-timeline-wrap">
      <header class="ac-stream-status-bar">
        <div class="ac-response-metrics">
          <span class="ac-status-pill" :data-tone="connectionBadge.tone">
            {{ connectionBadge.label }}
          </span>
          <span class="ac-meta-tag ac-mono">{{ tab.streamMode.toUpperCase() }}</span>
          <span class="ac-timing-chip ac-num"
            >{{ t("事件帧") }}<strong class="ac-mono">{{ tab.frames.length }}</strong>
          </span>
          <code v-if="tab.resolvedUrl" class="ac-stream-resolved ac-mono">
            {{ tab.resolvedUrl }}
          </code>
        </div>

        <button
          v-if="tab.frames.length > 0"
          type="button"
          class="table-row-action"
          @click="emit('clear-frames')"
        >
          {{ t("清空时间线") }}
        </button>
      </header>

      <div v-if="tab.lastError" class="ac-alert-banner ac-stream-alert" data-tone="danger">
        <span>{{ tab.lastError }}</span>
      </div>

      <div v-if="tab.frames.length === 0" class="ac-response-placeholder">
        <div class="ac-empty-card">
          <Radio :size="36" />
          <h2>
            {{
              tab.streamMode === "websocket"
                ? t("WebSocket 双向流式调试")
                : t("SSE 服务端事件流监听")
            }}
          </h2>
          <p>
            {{
              t(
                "点击“连接”后将向后端申请 60 秒一次性票据并通过宿主中继实时推送 `connected`、`sse-event`、`ws-message`、`error` 与 `closed` 帧。",
              )
            }}
          </p>
        </div>
      </div>

      <ul v-else class="ac-frame-list" data-testid="stream-frame-list">
        <li v-for="frame in tab.frames" :key="frame.id" class="ac-frame-item">
          <div class="ac-frame-head">
            <span class="ac-frame-time ac-mono ac-num">{{ formatClockTime(frame.timestamp) }}</span>
            <span class="ac-status-pill ac-mono" :data-tone="frame.tone">
              {{ frame.badgeLabel }}
            </span>
            <span v-if="frame.eventName" class="ac-meta-tag ac-mono">
              event: {{ frame.eventName }}
            </span>
            <span v-if="frame.eventId" class="ac-meta-tag ac-mono">id: {{ frame.eventId }}</span>
            <button
              v-if="frame.data"
              type="button"
              class="table-row-action ac-frame-copy"
              @click="emit('copy-text', frame.data, t('已复制流式事件帧内容'))"
            >
              {{ t("复制") }}
            </button>
          </div>
          <pre v-if="frame.data !== undefined && frame.data !== ''" class="ac-frame-data ac-mono">{{
            frame.data
          }}</pre>
        </li>
      </ul>
    </div>

    <!-- WebSocket Message Composer -->
    <footer v-if="tab.streamMode === 'websocket'" class="ac-ws-composer">
      <div class="ac-ws-composer-bar">
        <div class="ac-seg-group">
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: tab.messageFormat === 'json' }"
            @click="emit('update-tab', { messageFormat: 'json' })"
          >
            {{ t("JSON 消息") }}
          </button>
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: tab.messageFormat === 'text' }"
            @click="emit('update-tab', { messageFormat: 'text' })"
          >
            {{ t("纯文本 (Text)") }}
          </button>
        </div>

        <button
          v-if="tab.messageFormat === 'json'"
          type="button"
          class="button"
          @click="handleFormatComposerJson"
        >
          <Braces :size="14" />
          <span>{{ t("美化 JSON") }}</span>
        </button>

        <span class="ac-muted-caption ac-ws-shortcut-hint">{{ t("Ctrl+Enter 发送") }}</span>

        <button
          type="button"
          class="button primary ac-ws-send-btn"
          :disabled="tab.connectionState !== 'connected' || !tab.messageDraft.length"
          data-testid="ws-send-btn"
          @click="emit('send-ws-message')"
        >
          <Send :size="14" />
          <span>{{ t("发送帧") }}</span>
        </button>
      </div>

      <textarea
        class="ac-code-textarea ac-ws-textarea ac-mono"
        rows="3"
        :value="tab.messageDraft"
        :placeholder="
          tab.messageFormat === 'json'
            ? '{ &quot;action&quot;: &quot;ping&quot; }'
            : t('输入要发送给上游 WebSocket 的文本帧…')
        "
        @input="emit('update-tab', { messageDraft: ($event.target as HTMLTextAreaElement).value })"
        @keydown="handleComposerKeydown"
      />
    </footer>
  </section>
</template>
