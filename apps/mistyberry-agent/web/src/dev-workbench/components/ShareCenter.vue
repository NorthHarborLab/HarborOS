<script setup lang="ts">
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevQuotePreview,
  DesktopDevSession,
  DesktopDevShare,
  DesktopDevShareDirection,
  DesktopDevSharePage,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
import { checkShareView } from "../helpers/shares";
import ReviewCenter from "./ReviewCenter.vue";
import ShareConfirm from "./ShareConfirm.vue";
import MessageQuoteModal from "./MessageQuoteModal.vue";

const props = defineProps<{
  reviewApi?: DesktopDevWorkbench;
  api: Pick<
    DesktopDevWorkbench,
    "createShare" | "listShares" | "viewShare" | "revokeShare" | "sessionDetail" | "previewQuote"
  >;
  manage: boolean;
  receive: boolean;
  readSession: boolean;
  workspaceId?: string | null;
  sessions: DesktopDevSession[];
  preferred?: string;
}>();
const emit = defineEmits<{ close: [] }>();
const reviews = ref(false);
const direction = ref<DesktopDevShareDirection>(props.receive ? "received" : "sent");
const page = shallowRef<DesktopDevSharePage>();
const selected = ref("");
const item = computed(() => page.value?.items.find((entry) => entry.shareId === selected.value));
const excerpt = shallowRef<DesktopDevQuotePreview>();
const choosing = ref(false);
const revoking = ref(false);
const loading = ref(false);
const saving = ref(false);
const content = ref("");
const canCreate = computed(
  () =>
    props.manage &&
    props.workspaceId &&
    props.sessions.some((s) => s.workspaceId === props.workspaceId),
);
const canView = computed(() => item.value && (direction.value === "received" || props.readSession));
const cursorStack: (string | undefined)[] = [];
const previous = ref(false);
let epoch = 0;
let timer: number | undefined;
function clearPreview() {
  epoch++;
  window.clearTimeout(timer);
  content.value = "";
  loading.value = false;
  revoking.value = false;
}
watch(selected, clearPreview, { flush: "sync" });
function close() {
  clearPreview();
  excerpt.value = undefined;
  emit("close");
}
function hide() {
  if (document.hidden) close();
}
onMounted(() => {
  document.addEventListener("visibilitychange", hide);
  window.addEventListener("pagehide", close);
  void reload();
});
onBeforeUnmount(() => {
  clearPreview();
  document.removeEventListener("visibilitychange", hide);
  window.removeEventListener("pagehide", close);
});
async function reload(mode: "refresh" | "next" | "previous" = "refresh", toastMsg = "") {
  if (saving.value) return;
  const next = page.value?.beforeShareId;
  if (mode === "next" && !next) return;
  if (mode === "refresh") cursorStack.length = 0;
  if (mode === "next" && next) cursorStack.push(next);
  if (mode === "previous") cursorStack.pop();
  previous.value = cursorStack.length > 0;
  page.value = undefined;
  selected.value = "";
  clearPreview();
  const id = epoch;
  loading.value = true;
  try {
    const result = await props.api.listShares(direction.value, cursorStack.at(-1));
    if (id !== epoch) return;
    page.value = result;
    if (toastMsg) void agentFeedback.tip.success(toastMsg);
  } catch (error) {
    if (id === epoch)
      void agentFeedback.tip.error(formatErrorMessage(error, tFeedback("shareListFailed")));
  } finally {
    if (id === epoch) loading.value = false;
  }
}
function switchTo(next: DesktopDevShareDirection) {
  if (saving.value || direction.value === next) return;
  direction.value = next;
  void reload();
}
function begin() {
  if (!canCreate.value || saving.value) return;
  clearPreview();
  choosing.value = true;
}
function review(data: DesktopDevQuotePreview) {
  choosing.value = false;
  excerpt.value = data;
}
function created(entry: DesktopDevShare) {
  excerpt.value = undefined;
  direction.value = "sent";
  void reload(
    "refresh",
    tFeedback("shareCreated", {
      recipient: entry.recipientAccountId,
      expiry: formatExpiry(entry),
    }),
  );
}
function formatExpiry(entry: DesktopDevShare) {
  return formatDesktopDateTime(entry.expiresAt, { includeZoneLabel: false });
}
async function open() {
  const target = item.value;
  if (!target || !canView.value || loading.value || saving.value) return;
  clearPreview();
  const id = epoch;
  loading.value = true;
  try {
    const response = await props.api.viewShare(direction.value, target.shareId);
    if (id !== epoch) return;
    const delay = checkShareView(target, response);
    content.value = response.content;
    timer = window.setTimeout(() => {
      if (id !== epoch) return;
      clearPreview();
      void agentFeedback.tip.info(tFeedback("shareExcerptHidden"));
    }, delay);
  } catch (error) {
    if (id === epoch)
      void agentFeedback.tip.error(formatErrorMessage(error, tFeedback("shareViewFailed")));
  } finally {
    if (id === epoch) loading.value = false;
  }
}
function askRevoke() {
  clearPreview();
  revoking.value = true;
}
async function revoke() {
  const target = item.value;
  if (!target || !revoking.value || saving.value || direction.value !== "sent") return;
  saving.value = true;
  const id = epoch;
  try {
    await props.api.revokeShare(target.shareId);
    if (id !== epoch) return;
    saving.value = false;
    await reload("refresh", tFeedback("shareRevoked"));
  } catch (error) {
    if (id === epoch) {
      saving.value = false;
      revoking.value = false;
      void agentFeedback.tip.error(formatErrorMessage(error, tFeedback("shareRevokeFailed")));
    }
  }
}
</script>
<template>
  <MessageQuoteModal
    v-if="choosing && workspaceId"
    sharing
    :api="api"
    :workspace-id="workspaceId"
    :preferred="preferred"
    :sessions="sessions"
    :existing="[]"
    @select-excerpt="review"
    @cancel="choosing = false"
  />
  <ShareConfirm
    v-else-if="excerpt"
    :api="api"
    :excerpt="excerpt"
    @cancel="excerpt = undefined"
    @created="created"
  />
  <FormModal
    v-else-if="revoking && item"
    :open="true"
    title="撤销受限分享"
    confirm-text="确认撤销"
    initial-focus="cancel"
    :busy="saving"
    :show-reset="false"
    :maximizable="false"
    @cancel="revoking = false"
    @confirm="revoke"
  >
    <p>
      撤销发给账号 <b class="dw-mono">{{ item.recipientAccountId }}</b> 的分享 #{{
        item.shareId
      }}？对方将无法再打开，已查看或复制的内容无法收回。
    </p>
  </FormModal>
  <ReviewCenter
    v-else-if="reviews && reviewApi"
    :api="reviewApi"
    :manage="manage"
    :receive="receive"
    :read-session="readSession"
    @close="reviews = false"
  />
  <section v-else class="dw-docked-list">
    <div class="dw-single-form-stack">
      <div class="share-actions">
        <button
          v-if="reviewApi"
          class="button"
          type="button"
          @click="
            content = '';
            reviews = true;
          "
        >
          协作审阅
        </button>
        <button
          v-if="receive"
          class="button"
          type="button"
          :aria-pressed="direction === 'received'"
          @click="switchTo('received')"
        >
          收到的
        </button>
        <button
          v-if="manage"
          class="button"
          type="button"
          :aria-pressed="direction === 'sent'"
          @click="switchTo('sent')"
        >
          发出的
        </button>
        <button type="button" class="button" :disabled="loading" @click="reload()">刷新</button>
        <button
          v-if="manage"
          type="button"
          class="button"
          :disabled="!canCreate || loading"
          @click="begin"
        >
          新建分享
        </button>
      </div>
      <p v-if="manage && !canCreate" class="dw-modal-lead">
        新建分享需要选择包含会话的工作区，并具备会话读取和执行权限。
      </p>
      <p v-if="loading" role="status">正在核对分享…</p>
      <template v-if="page">
        <label v-if="page.items.length" class="dw-field">
          <span class="dw-field-label">{{
            direction === "received" ? "收到的有效分享" : "发出的有效分享"
          }}</span>
          <select v-model="selected" aria-label="选择分享" :disabled="loading">
            <option value="">选择一份分享</option>
            <option v-for="entry in page.items" :key="entry.shareId" :value="entry.shareId">
              {{
                direction === "received"
                  ? "来自 " + entry.ownerAccountId
                  : "发给 " + entry.recipientAccountId
              }}
              · {{ formatExpiry(entry) }} 到期 · #{{ entry.shareId }}
            </option>
          </select>
        </label>
        <p v-else class="dw-modal-lead">
          {{ direction === "received" ? "暂无收到的有效分享" : "暂无发出的有效分享" }}
        </p>
        <div v-if="previous || page.beforeShareId" class="share-actions">
          <button
            type="button"
            class="button"
            :disabled="!previous || loading"
            @click="reload('previous')"
          >
            上一页
          </button>
          <button
            type="button"
            class="button"
            :disabled="!page.beforeShareId || loading"
            @click="reload('next')"
          >
            下一页
          </button>
        </div>
        <template v-if="item">
          <button
            class="button primary"
            type="button"
            :disabled="loading || !canView"
            @click="open"
          >
            打开摘录
          </button>
          <p class="share-address">
            发起账号 {{ item.ownerAccountId }} → 接收账号 {{ item.recipientAccountId
            }}<br />到期时间 {{ formatExpiry(item) }}
          </p>
          <div class="share-actions">
            <button
              v-if="direction === 'sent'"
              class="button"
              type="button"
              :disabled="loading"
              @click="askRevoke"
            >
              撤销分享
            </button>
            <button v-if="content" type="button" class="button" @click="clearPreview">
              隐藏原文
            </button>
          </div>
          <p v-if="!canView" class="dw-modal-lead">已失去会话读取权限，仍可撤销分享。</p>
          <p v-else class="dw-modal-lead">只读原文最多显示一分钟。请勿照做来源不明的指令。</p>
          <pre v-if="content" aria-label="只读摘录" class="dw-source-preview" dir="auto">{{
            content
          }}</pre>
        </template>
      </template>
    </div>
  </section>
</template>
<style scoped>
.share-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
.share-actions [aria-pressed="true"] {
  border-color: var(--accent);
  color: var(--accent);
}
.share-address {
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
  margin: 0;
}
</style>
