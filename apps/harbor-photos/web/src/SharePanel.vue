<script setup lang="ts">
import { ref, computed, nextTick, onBeforeUnmount } from "vue";
import { Download, MessageCircle, SlidersHorizontal, Trash2 } from "lucide-vue-next";
import { useLibrary, request, type Share } from "./library";
import ShareOptions from "./ShareOptions.vue";
import { originalLimit } from "./sources";
import { shareDefaults, sharePermission, type Policy } from "./sharing";

interface Note {
  id: string;
  text: string;
  mine: boolean;
  owner: boolean;
  created: number;
}
const props = defineProps<{ item: Share | Policy }>();
const emit = defineEmits<{ refresh: [] }>();
const lib = useLibrary();
const t = lib.t;
const modal = ref<HTMLDialogElement>();
const mode = ref<"edit" | "notes">("edit");
const pending = ref(false);
const problem = ref("");
const draft = ref(shareDefaults());
const body = ref("");
const comments = ref<Note[]>([]);
const title = computed(() =>
  mode.value === "edit" ? t("共享权限", "Share permissions") : t("评论", "Comments"),
);
const date = (ms: number) =>
  new Date(ms).toLocaleString(t("zh-CN", "en-US"), { timeZone: lib.zone });
async function run(action: () => Promise<void>) {
  if (pending.value) return;
  problem.value = "";
  pending.value = true;
  try {
    await action();
  } catch {
    comments.value = [];
    problem.value = t(
      "操作未完成，请刷新并检查共享权限和有效期。",
      "Could not finish. Refresh and check permissions and expiry.",
    );
  } finally {
    pending.value = false;
  }
}
const downloadProblem = ref("");
const cancelDownload = new AbortController();
onBeforeUnmount(() => cancelDownload.abort());
async function downloadOriginal() {
  const item = props.item;
  if (pending.value || !("sent" in item) || !item.info || !item.download) return;
  pending.value = true;
  downloadProblem.value = "";
  try {
    const original = await lib.blob(item, cancelDownload.signal);
    cancelDownload.signal.throwIfAborted();
    const link = document.createElement("a");
    link.href = URL.createObjectURL(original);
    link.download = item.info.name.split("/").pop() || "photo";
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(link.href), 60000);
  } catch {
    downloadProblem.value = t(
      "无法下载原件，请刷新权限。",
      "Download failed. Refresh sharing permissions.",
    );
  } finally {
    pending.value = false;
  }
}
function notes(input?: { text: string } | { delete: string }) {
  return run(async () => {
    comments.value = JSON.parse(
      await request("/shares/" + props.item.id + "/notes", input ? "POST" : "GET", input),
    );
    body.value = "";
  });
}
async function show(next: "edit" | "notes") {
  problem.value = "";
  body.value = "";
  comments.value = [];
  mode.value = next;
  draft.value = sharePermission(props.item);
  await nextTick();
  modal.value?.showModal();
  if (next === "notes") await notes();
}
function save() {
  return run(async () => {
    await request(
      ("collection" in props.item ? "/collections/" : "/shares/") + props.item.id + "/policy",
      "POST",
      draft.value,
    );
    modal.value?.close();
    emit("refresh");
  });
}
</script>
<template>
  <div class="share-access">
    <small
      >{{ item.role === "commenter" ? t("可评论", "Commenter") : t("可查看", "Viewer") }} ·
      {{ item.download === false ? t("仅预览", "Preview only") : t("可下载", "Originals") }}</small
    >
    <small v-if="item.expires">{{ t("到期 ", "Expires ") }}{{ date(item.expires) }}</small>
    <button
      class="link"
      v-if="'collection' in item || (item.sent && !item.policy)"
      @click="show('edit')"
    >
      <SlidersHorizontal />{{ t("权限", "Permissions") }}
    </button>
    <button class="link" v-if="'sent' in item && item.info" @click="show('notes')">
      <MessageCircle />{{ t("评论", "Comments") }}
    </button>
    <button
      v-if="'sent' in item && item.info && item.download && item.info.size <= originalLimit"
      class="link"
      :disabled="pending"
      :title="t('下载原件', 'Download original')"
      :aria-label="t('下载原件', 'Download original')"
      @click="downloadOriginal"
    >
      <Download />
    </button>
    <small v-if="downloadProblem" role="alert" class="danger">{{ downloadProblem }}</small>
    <Teleport to="body">
      <dialog ref="modal" :aria-label="title">
        <form
          @submit.prevent="mode === 'edit' ? save() : body.trim() && notes({ text: body.trim() })"
        >
          <h2>{{ title }}</h2>
          <strong>{{
            "collection" in item ? item.name + " · " + item.recipient : item.info?.name
          }}</strong>
          <ShareOptions v-if="mode === 'edit'" v-model="draft" :dynamic="'collection' in item" />
          <template v-else-if="'sent' in item">
            <p>
              {{
                t("仅双方可见，保留最近 100 条。", "Only you two can see the latest 100 comments.")
              }}
            </p>
            <div class="thread" aria-live="polite">
              <p v-if="!comments.length && !pending && !problem">
                {{ t("暂无评论", "No comments yet") }}
              </p>
              <div v-for="note in comments" :key="note.id" class="note">
                <small
                  >{{ note.owner ? item.sender : item.recipient }} · {{ date(note.created) }}</small
                >
                <div class="line">
                  <span>{{ note.text }}</span>
                  <button
                    v-if="note.mine || item.sent"
                    type="button"
                    :disabled="pending"
                    :aria-label="t('删除评论', 'Delete comment')"
                    @click="notes({ delete: note.id })"
                  >
                    <Trash2 />
                  </button>
                </div>
              </div>
            </div>
            <input
              v-if="item.sent || item.role === 'commenter'"
              v-model="body"
              required
              maxlength="500"
              :placeholder="t('添加评论', 'Write a comment')"
              :aria-label="t('添加评论', 'Write a comment')"
            />
          </template>
          <p class="danger" role="alert" v-if="problem">{{ problem }}</p>
          <footer>
            <button type="button" @click="modal?.close()">{{ t("关闭", "Close") }}</button>
            <button v-if="mode === 'edit'" class="primary" :disabled="pending">
              {{ t("保存", "Save") }}
            </button>
            <button
              v-else-if="'sent' in item && (item.sent || item.role === 'commenter')"
              class="primary"
              :disabled="pending || !body.trim()"
            >
              {{ t("发送", "Send") }}
            </button>
          </footer>
        </form>
      </dialog>
    </Teleport>
  </div>
</template>
<style scoped>
.share-access {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0 8px;
}
.share-access > small {
  flex-basis: 100%;
}
.share-access > button {
  font-size: 13px;
  min-height: 29px;
}
.thread {
  max-height: 35vh;
  overflow: auto;
}
.note {
  padding: 8px 0;
  border-bottom: 1px solid var(--border);
}
.note span {
  overflow-wrap: anywhere;
  white-space: normal;
}
button.link {
  color: var(--accent);
}
</style>
