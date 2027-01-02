<script setup lang="ts">
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevWorkbench, DesktopDevShareDirection } from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, onMounted, onBeforeUnmount } from "vue";
import type { ReviewNote } from "../helpers/artifactReview";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
type Source = Parameters<DesktopDevWorkbench["createReview"]>[0]["source"];
type Page = Awaited<ReturnType<DesktopDevWorkbench["listReviews"]>>;
type Thread = Awaited<ReturnType<DesktopDevWorkbench["reviewThread"]>>;
type Action = Parameters<DesktopDevWorkbench["reviewThread"]>[2]["action"];
const props = defineProps<{
  api: DesktopDevWorkbench;
  manage: boolean;
  receive: boolean;
  readSession: boolean;
  source?: Source;
  lines?: string[];
  preferred?: string;
  adopt?: boolean;
}>();
const emit = defineEmits<{ close: []; adopt: [note: ReviewNote] }>();
const direction = ref<DesktopDevShareDirection>(props.receive ? "received" : "sent");
const sent = computed(() => direction.value === "sent");
const page = shallowRef<Page>();
const cursors = ref<string[]>([]);
const selected = ref("");
const entry = computed(() => page.value?.items.find((i) => i.reviewId === selected.value));
const thread = shallowRef<Thread>();
const busy = ref(false);
const revoking = ref(false);
const reply = ref("");
const issue = ref("");
const canReply = computed(
  () => thread.value && !thread.value.resolved && thread.value.comments.length < 100,
);
const canAdopt = computed(() => {
  const current = thread.value;
  return (
    props.adopt &&
    sent.value &&
    current &&
    current.excerpt === props.lines?.slice(current.first - 1, current.last).join("\n")
  );
});
const locked = computed(() => busy.value || !!reply.value.trim());
let epoch = 0;
let expiry: ReturnType<typeof setTimeout> | undefined;
function hide() {
  ++epoch;
  clearTimeout(expiry);
  thread.value = undefined;
  busy.value = false;
  revoking.value = false;
}
function visibility() {
  if (document.hidden) {
    hide();
    void agentFeedback.tip.info(tFeedback("reviewHidden"));
  }
}
onMounted(() => {
  document.addEventListener("visibilitychange", visibility);
  void list([]);
});
onBeforeUnmount(() => {
  document.removeEventListener("visibilitychange", visibility);
  hide();
});
function change() {
  hide();
  reply.value = "";
  issue.value = "";
}
function switchTo(value: DesktopDevShareDirection) {
  if (locked.value || direction.value === value) return;
  direction.value = value;
  void list([]);
}
async function list(next: string[]) {
  if (locked.value) return;
  const prefer = selected.value || props.preferred;
  change();
  const id = epoch;
  busy.value = true;
  page.value = undefined;
  selected.value = "";
  cursors.value = next;
  try {
    const data = await props.api.listReviews(direction.value, {
      source: props.source,
      beforeReviewId: next.at(-1),
    });
    if (id !== epoch) return;
    page.value = data;
    selected.value =
      data.items.find((i) => i.reviewId === prefer)?.reviewId ?? data.items[0]?.reviewId ?? "";
  } catch (e) {
    if (id === epoch) {
      issue.value = formatErrorMessage(e, tFeedback("reviewListFailed"));
      void agentFeedback.tip.error(issue.value);
    }
  } finally {
    if (id === epoch) busy.value = false;
  }
}
function nextPage() {
  if (page.value?.beforeReviewId) void list([...cursors.value, page.value.beforeReviewId]);
}
async function act(action: Action) {
  const row = entry.value;
  if (!row || busy.value) return;
  const comment = reply.value.trim();
  if (action === "reply" && (!comment || !canReply.value)) return;
  hide();
  const id = epoch;
  issue.value = "";
  busy.value = true;
  try {
    const result = await props.api.reviewThread(direction.value, row.reviewId, {
      action,
      revision: row.revision,
      ...(action === "reply" ? { comment } : {}),
    });
    if (epoch !== id) return;
    const { comments, excerpt, ...metadata } = result;
    if (
      metadata.reviewId !== row.reviewId ||
      metadata.ownerAccountId !== row.ownerAccountId ||
      metadata.recipientAccountId !== row.recipientAccountId
    )
      throw new Error("审阅信息变化，请刷新");
    if (page.value)
      page.value = {
        ...page.value,
        items: page.value.items.map((i) => (i.reviewId === row.reviewId ? metadata : i)),
      };
    if (action === "revoke") {
      void agentFeedback.tip.success(tFeedback("reviewRevoked"));
      return;
    }
    const remaining = sent.value ? 60000 : Date.parse(result.expiresAt ?? "") - Date.now();
    if (
      !Number.isFinite(remaining) ||
      remaining <= 0 ||
      (!sent.value && result.revoked) ||
      excerpt === null
    )
      throw new Error("审阅内容已不可用");
    thread.value = { ...metadata, comments, excerpt };
    if (action === "reply") reply.value = "";
    expiry = setTimeout(
      () => {
        hide();
        void agentFeedback.tip.info(tFeedback("reviewHidden"));
      },
      Math.min(remaining, 60000),
    );
  } catch (e) {
    if (id === epoch) {
      issue.value = formatErrorMessage(e, tFeedback("reviewActFailed"));
      void agentFeedback.tip.error(issue.value);
    }
  } finally {
    if (id === epoch) busy.value = false;
  }
}
function describe(item: Page["items"][number]) {
  return (
    item.kind +
    " · 第 " +
    item.first +
    "–" +
    item.last +
    " 行 · " +
    (item.resolved ? "已解决" : "待解决") +
    " · #" +
    item.reviewId
  );
}
function invitation(item: Page["items"][number]) {
  if (!item.recipientAccountId) return "仅自己";
  const target = sent.value
    ? "受邀账号 " + item.recipientAccountId
    : "来自账号 " + item.ownerAccountId;
  return (
    target +
    " · " +
    (item.revoked
      ? "已撤销"
      : formatDesktopDateTime(item.expiresAt ?? "", { includeZoneLabel: false }) + " 到期")
  );
}
function adoptComment(comment: string) {
  const current = thread.value;
  if (current && canAdopt.value)
    emit("adopt", { first: current.first, last: current.last, comment });
}
</script>
<template>
  <FormModal
    v-if="revoking && entry"
    :open="true"
    title="撤销审阅邀请"
    confirm-text="确认撤销"
    initial-focus="cancel"
    :busy="busy"
    :show-reset="false"
    @cancel="revoking = false"
    @confirm="act('revoke')"
  >
    <p>
      撤销对账号
      {{ entry.recipientAccountId }} 的邀请？对方将无法再查看或回复，已查看或复制的内容无法收回。
    </p>
  </FormModal>
  <FormModal
    v-else
    :open="true"
    :title="source ? '此版本的审阅' : '协作审阅'"
    :busy="busy"
    :show-reset="!!reply || !!canReply"
    :confirm-disabled="!canReply || !reply.trim()"
    confirm-text="提交回复"
    @cancel="emit('close')"
    @reset="reply = ''"
    @confirm="act('reply')"
  >
    <div class="dw-single-form-stack" data-testid="review-center">
      <div class="actions">
        <template v-if="manage && receive">
          <button
            type="button"
            class="button"
            :aria-pressed="sent"
            :disabled="locked"
            @click="switchTo('sent')"
          >
            我发起的
          </button>
          <button
            type="button"
            class="button"
            :aria-pressed="!sent"
            :disabled="locked"
            @click="switchTo('received')"
          >
            我收到的
          </button>
        </template>
        <button type="button" class="button" :disabled="locked" @click="list(cursors)">
          刷新列表
        </button>
        <button
          v-if="cursors.length"
          type="button"
          class="button"
          :disabled="locked"
          @click="list(cursors.slice(0, -1))"
        >
          上一页
        </button>
        <button
          v-if="page?.beforeReviewId"
          type="button"
          class="button"
          :disabled="locked"
          @click="nextPage"
        >
          下一页
        </button>
      </div>
      <p v-if="!page?.items.length && !busy && !issue">暂无审阅</p>
      <template v-if="entry && page">
        <label class="dw-field"
          >审阅记录<select v-model="selected" :disabled="locked" @change="change">
            <option v-for="item in page.items" :key="item.reviewId" :value="item.reviewId">
              {{ describe(item) }}
            </option>
          </select></label
        >
        <p class="dw-modal-lead">{{ invitation(entry) }} · 修订 {{ entry.revision }}</p>
        <div class="actions">
          <button
            type="button"
            class="button"
            :disabled="busy || (sent && !readSession)"
            @click="act('open')"
          >
            {{ thread ? "刷新讨论" : "打开讨论" }}
          </button>
          <button
            v-if="sent && thread"
            type="button"
            class="button"
            :disabled="locked"
            @click="act(entry.resolved ? 'reopen' : 'resolve')"
          >
            {{ entry.resolved ? "重新打开" : "标为解决" }}
          </button>
          <button
            v-if="sent && entry.recipientAccountId && !entry.revoked"
            type="button"
            class="button"
            :disabled="locked"
            @click="revoking = true"
          >
            撤销邀请
          </button>
        </div>
      </template>
      <template v-if="thread">
        <pre class="dw-mono">{{ thread.excerpt }}</pre>
        <div class="discussion" tabindex="0" aria-label="讨论记录">
          <article v-for="(message, index) of thread.comments" :key="index">
            <div class="actions">
              <span
                >{{ message.authorId === thread.ownerAccountId ? "发起人" : "受邀人" }} ·
                {{ formatDesktopDateTime(message.createdAt, { includeZoneLabel: false }) }}</span
              >
              <button
                v-if="canAdopt"
                type="button"
                class="button"
                :disabled="locked"
                @click="adoptComment(message.text)"
              >
                加入本地意见
              </button>
            </div>
            <p>{{ message.text }}</p>
          </article>
        </div>
        <p v-if="!canReply">{{ thread.resolved ? "讨论已解决" : "讨论已满 100 条" }}</p>
      </template>
      <label class="dw-field" v-if="canReply || reply"
        >回复意见<textarea v-model="reply" maxlength="2000" rows="3" :disabled="busy" />
      </label>
      <p v-if="reply && !canReply">回复尚未发送。可复制保留或重置清空。</p>
    </div>
  </FormModal>
</template>
<style scoped>
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}
.actions [aria-pressed="true"] {
  border-color: var(--accent);
  color: var(--accent);
}
pre,
.discussion {
  overflow: auto;
  max-height: 25vh;
  margin: 0;
}
article + article {
  margin-top: 12px;
}
article p,
pre {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
article p {
  margin: 4px 0;
}
</style>
