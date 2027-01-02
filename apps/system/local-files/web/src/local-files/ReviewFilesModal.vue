<script setup lang="ts">
import { type createDesktopClient, desktopLocale, useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, onMounted } from "vue";
import type { Review } from "./reviewFiles";
const props = defineProps<{
  review: Review;
  client: ReturnType<typeof createDesktopClient>;
  allowed: boolean;
}>();
const emit = defineEmits<{ cancel: []; changed: [] }>();
const feedback = useAppFeedback(props.client);
const t = (zh: string, en: string) => (desktopLocale.value.startsWith("en") ? en : zh);
const moving = props.review.action === "move";
const title = moving
  ? t("确认移动原件", "Move original files")
  : t("确认移入回收站", "Move originals to trash");
const working = ref(false);
const recovery = props.review.recovery;
const destination = ref(recovery?.destination ?? "");
const prepareFailed = ref(false);
const paths = ref<string[]>(recovery?.paths ?? []);
const operationId = ref(recovery?.operationId ?? "");
const state = ref(recovery ? "running" : "pending");
const undoable = computed(() =>
  ["completed", "running", "needs_undo", "undoing", "undo_failed"].includes(state.value),
);
const receipt = computed(() => state.value !== "pending");
const confirmText = computed(() =>
  receipt.value ? t("关闭", "Close") : moving ? t("移动", "Move") : t("移入回收站", "Recycle"),
);
const receiptText = computed(() => {
  if (state.value === "completed")
    return t(
      "本批操作已完成。如需撤销，请在关闭前操作。",
      "Complete. You can undo this batch before closing.",
    );
  if (state.value === "rolled_back")
    return t("已按原清单恢复文件。", "Original locations restored.");
  if (state.value === "expired" || state.value === "rejected")
    return t("本次确认已失效，请重新选择文件。", "This approval expired. Select the files again.");
  if (state.value === "manual_review")
    return t(
      "文件或目标位置已发生变化，已停止恢复。请手动核对。",
      "The files or destination changed. Recovery stopped. Please review manually.",
    );
  if (state.value === "unknown")
    return t(
      "暂时无法确认操作结果。请先查询状态，不要重复提交。",
      "Outcome unknown. Check the status before submitting again.",
    );
  return t(
    "上次操作中断。可按清单恢复已移动的文件。",
    "The operation was interrupted. Restore the files already moved.",
  );
});
async function choose() {
  const directory = await props.client.dialogs.selectDirectory({
    title: t("选择目标目录", "Choose destination"),
  });
  if (directory?.isDirectory) {
    if (operationId.value) await request("reject");
    destination.value = directory.path;
    operationId.value = "";
    await request("prepare");
  }
}
type Step = "approve" | "prepare" | "reject" | "status" | "undo";
async function request(step: Step) {
  if (working.value || ((step === "approve" || step === "undo") && !props.allowed)) return;
  working.value = true;
  prepareFailed.value = false;
  try {
    const { library, provider, files, action } = props.review;
    const reply = await props.client.appBackend.request({
      path: "/library-reviews/" + library,
      method: "POST",
      body: {
        provider,
        files,
        action,
        step,
        destination: destination.value,
        ...(step !== "prepare"
          ? { operationId: operationId.value, confirmedPaths: paths.value }
          : {}),
      },
    });
    if (reply.status !== 200) throw new Error("file_changed");
    const result = JSON.parse(reply.bodyText);
    if (step === "prepare") {
      if (!Array.isArray(result.paths) || result.paths.length !== files.length)
        throw new Error("missing_paths");
      operationId.value = result.operationId ?? "";
      paths.value = result.paths;
      state.value = "pending";
    } else {
      if (result.operationId !== operationId.value) throw new Error("changed");
      state.value = result.status;
    }
  } catch {
    if (step === "prepare") {
      paths.value = [];
      operationId.value = "";
      state.value = "pending";
      prepareFailed.value = true;
      const errText = t(
        "无法核对文件或目标目录，请检查权限、文件版本和同名冲突。",
        "Check versions, permissions and filename conflicts.",
      );
      await feedback.tip.error(errText);
    } else {
      state.value = "unknown";
      await feedback.tip.warning(receiptText.value);
    }
  } finally {
    working.value = false;
  }
}
async function dismiss() {
  if (working.value) return;
  if (!receipt.value && operationId.value) await request("reject");
  if (["completed", "rolled_back", "manual_review"].includes(state.value)) emit("changed");
  else emit("cancel");
}
onMounted(() => request(recovery ? "status" : "prepare"));
</script>
<template>
  <FormModal
    :open="true"
    :title="title"
    :busy="working"
    :maximizable="false"
    :show-reset="false"
    initial-focus="cancel"
    :confirm-disabled="
      !receipt && (!allowed || !operationId || !paths.length || (moving && !destination))
    "
    :confirm-text="confirmText"
    @cancel="dismiss"
    @confirm="receipt ? dismiss() : request('approve')"
  >
    <div class="lf-form-stack">
      <p v-if="receipt" role="status">{{ receiptText }}</p>
      <button
        v-if="state === 'unknown'"
        type="button"
        :disabled="working"
        @click="request('status')"
      >
        {{ t("查询操作状态", "Check status") }}
      </button>
      <button
        v-if="undoable"
        type="button"
        :disabled="working || !allowed"
        @click="request('undo')"
      >
        {{ t("撤销本批操作", "Undo this batch") }}
      </button>
      <template v-if="paths.length">
        <p v-if="!receipt">
          {{
            t(
              "以下文件将从原位置移走，相关共享可能失效。",
              "These files will move from their current location. Existing shares may stop working.",
            )
          }}
        </p>
        <ul class="review-paths">
          <li v-for="path in paths" :key="path">{{ path }}</li>
        </ul>
        <template v-if="moving">
          <button v-if="!receipt" type="button" :disabled="working" @click="choose">
            {{ t("选择目标目录", "Choose destination") }}
          </button>
          <strong class="review-path">{{ destination }}</strong>
          <p v-if="!receipt">
            {{
              t(
                "仅支持同一文件系统，遇到同名文件将停止，不会覆盖。",
                "Same filesystem only. Name conflicts stop the operation. Files will not be overwritten.",
              )
            }}
          </p>
        </template>
        <p v-else-if="!receipt">
          {{
            t(
              "可在文件管理的回收站还原，自动清理后无法还原。",
              "Restore items from Trash before the scheduled cleanup.",
            )
          }}
        </p>
      </template>
      <button v-if="prepareFailed && moving" type="button" :disabled="working" @click="choose">
        {{ t("重新选择目标目录", "Choose another destination") }}
      </button>
    </div>
  </FormModal>
</template>
<style scoped>
.review-paths {
  max-height: 30vh;
  overflow: auto;
  margin: 0;
  padding-left: 20px;
}
.review-paths li,
.review-path {
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
</style>
