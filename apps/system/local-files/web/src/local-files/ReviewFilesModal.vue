<script setup lang="ts">
import { type createDesktopClient, desktopLocale } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { ref, onMounted } from "vue";
import type { Review } from "./reviewFiles";
const props = defineProps<{
  review: Review;
  client: ReturnType<typeof createDesktopClient>;
  allowed: boolean;
}>();
const emit = defineEmits<{ cancel: []; changed: [] }>();
const t = (zh: string, en: string) => (desktopLocale.value.startsWith("en") ? en : zh);
const moving = props.review.action === "move";
const title = moving
  ? t("确认移动原件", "Move original files")
  : t("确认移入回收站", "Move originals to trash");
const working = ref(false);
const destination = ref("");
const message = ref("");
const paths = ref<string[]>([]);
async function choose() {
  const directory = await props.client.dialogs.selectDirectory({
    title: t("选择目标目录", "Choose destination"),
  });
  if (directory?.isDirectory) destination.value = directory.path;
}
async function reviewFiles(confirm = false) {
  if (
    working.value ||
    (confirm && (!props.allowed || !paths.value.length || (moving && !destination.value)))
  )
    return;
  working.value = true;
  message.value = "";
  try {
    const { library, provider, files, action } = props.review;
    const reply = await props.client.appBackend.request({
      path: "/library-reviews/" + library,
      method: "POST",
      body: {
        provider,
        files,
        action,
        ...(confirm ? { confirmedPaths: paths.value, destination: destination.value } : {}),
      },
    });
    if (reply.status !== 200) throw new Error("file_changed");
    const result = JSON.parse(reply.bodyText);
    if (!confirm) {
      if (!Array.isArray(result.paths) || result.paths.length !== files.length)
        throw new Error("missing_paths");
      paths.value = result.paths;
      return;
    }
    if (result.status === "failed") throw new Error("partial");
    emit("changed");
  } catch {
    paths.value = [];
    message.value = confirm
      ? t(
          "操作未全部完成。请检查原件版本、目录权限及目标同名文件，刷新后重试。",
          "Some changes could not be made. Check versions, permissions and filename conflicts, then refresh.",
        )
      : t(
          "无法核验选中文件。请刷新来源后重新选择。",
          "Files could not verify this selection. Refresh the library and select again.",
        );
  } finally {
    working.value = false;
  }
}
onMounted(() => reviewFiles());
</script>
<template>
  <FormModal
    :open="true"
    :title="title"
    :busy="working"
    :maximizable="false"
    :show-reset="false"
    initial-focus="cancel"
    :confirm-disabled="!allowed || !paths.length || (moving && !destination)"
    :confirm-text="moving ? t('移动', 'Move') : t('移入回收站', 'Recycle')"
    @cancel="emit('cancel')"
    @confirm="reviewFiles(true)"
  >
    <div class="lf-form-stack">
      <p v-if="message" role="alert">{{ message }}</p>
      <template v-if="paths.length">
        <p>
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
          <button type="button" :disabled="working" @click="choose">
            {{ t("选择目标目录", "Choose destination") }}
          </button>
          <strong class="review-path">{{ destination }}</strong>
          <p>
            {{
              t(
                "遇到同名文件将停止，不会覆盖。",
                "Name conflicts stop the operation. Files will not be overwritten.",
              )
            }}
          </p>
        </template>
        <p v-else>
          {{
            t(
              "可在文件管理的回收站还原，自动清理后无法还原。",
              "Restore items from Trash before the scheduled cleanup.",
            )
          }}
        </p>
      </template>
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
