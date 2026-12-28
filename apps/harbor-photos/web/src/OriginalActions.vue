<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { FolderInput, Trash2 } from "lucide-vue-next";
import { client, reference, useLibrary, type Asset } from "./library";

const props = defineProps<{ items: Asset[] }>();
const emit = defineEmits<{ changed: [] }>();
const lib = useLibrary();
const t = lib.t;
const dialog = ref<HTMLDialogElement>();
const busy = ref(false);
const error = ref(false);
const pending = ref<Asset[]>([]);
const affected = computed(() => new Set(pending.value.flatMap((item) => item.albums)).size);

function review() {
  pending.value = [...props.items];
  error.value = false;
  dialog.value?.showModal();
}

function returned() {
  window.removeEventListener("focus", returned);
  emit("changed");
}
onBeforeUnmount(() => window.removeEventListener("focus", returned));

async function send(action: "move" | "trash" | "restore") {
  if (busy.value) return;
  busy.value = true;
  error.value = false;
  try {
    const intent = "review-files";
    if (!(await client.intents.list(intent)).some((handler) => handler.appId === "local-files"))
      throw new Error("files_unavailable");
    await client.intents.send({
      appId: "local-files",
      intent,
      payload: {
        action,
        library: "photos",
        provider: "harbor-photos",
        files: pending.value.map(reference),
      },
    });
    dialog.value?.close();
    window.addEventListener("focus", returned);
  } catch {
    error.value = true;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <button v-if="items.length" @click="review">
    <FolderInput />{{ t("管理原件", "Manage originals") }}
  </button>
  <button v-else :disabled="busy" @click="review"><Trash2 />{{ t("回收站", "Trash") }}</button>
  <dialog ref="dialog" class="original-actions" :aria-label="t('管理原件', 'Manage originals')">
    <form @submit.prevent>
      <h2>{{ pending.length ? t("管理原件", "Manage originals") : t("回收站", "Trash") }}</h2>
      <template v-if="pending.length">
        <p>
          {{ t("已选", "Selected") }} {{ pending.length }} {{ t("项，涉及", "items in") }}
          {{ affected }} {{ t("本手动相册。", "manual albums.") }}
        </p>
        <p>
          {{
            t(
              "移动或回收会改变真实文件的位置，可能使共享失效。移出授权目录后，整理信息可能丢失。请在文件管理中核对并确认。",
              "Moving or recycling changes the original files and may break shares. Moving outside approved folders may remove album information. Review and confirm in Files.",
            )
          }}
        </p>
        <ul>
          <li v-for="item in pending" :key="item.source + item.key">{{ item.path }}</li>
        </ul>
        <p v-if="pending.length > 100" role="alert">
          {{ t("每次最多选择 100 个文件。", "Select up to 100 files at a time.") }}
        </p>
      </template>
      <p v-else>
        {{
          t(
            "在文件管理的回收站中选择要还原的文件，恢复到原位置后等待目录重新扫描。",
            "In Files, select items to restore to their original location. Photos will discover them on the next scan.",
          )
        }}
      </p>
      <p v-if="error" role="alert" class="danger">
        {{
          t(
            "无法打开文件管理，请检查文件管理版本及权限。",
            "Files is unavailable. Check its version and permissions.",
          )
        }}
      </p>
      <footer>
        <button type="button" @click="dialog?.close()">{{ t("取消", "Cancel") }}</button>
        <template v-if="pending.length">
          <button type="button" :disabled="busy || pending.length > 100" @click="send('trash')">
            <Trash2 />{{ t("移入回收站", "Recycle") }}
          </button>
          <button
            class="primary"
            type="button"
            :disabled="busy || pending.length > 100"
            @click="send('move')"
          >
            <FolderInput />{{ t("移动到…", "Move to…") }}
          </button>
        </template>
        <button v-else class="primary" type="button" :disabled="busy" @click="send('restore')">
          {{ t("打开回收站", "Open trash") }}
        </button>
      </footer>
    </form>
  </dialog>
</template>
<style scoped>
.original-actions ul {
  max-height: 28vh;
  overflow: auto;
  padding-inline-start: 20px;
  margin: 0;
  overflow-wrap: anywhere;
}
.original-actions footer {
  flex-wrap: wrap;
}
</style>
