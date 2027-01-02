<script setup lang="ts">
import { ref, onBeforeUnmount } from "vue";
import { Upload } from "lucide-vue-next";
import { sha256 } from "@noble/hashes/sha2.js";
import { bytesToHex } from "@noble/hashes/utils.js";
import { feedback, request, client, useLibrary } from "./library";
import { originalLimit } from "./sources";

const emit = defineEmits<{ changed: [] }>();
const lib = useLibrary(),
  t = lib.t;
const dialog = ref<HTMLDialogElement>();
const title = t("导入与单向备份", "Import and back up");
const pending = ref<File[]>([]);
const again = ref(false),
  busy = ref(false),
  paused = ref(false),
  error = ref(false);
const done = ref(0),
  skipped = ref(0),
  position = ref(0);
let alive = true;
const staged = ref(0),
  confirmDiscard = ref(false);
let current: { size: number; digest: string } | undefined;
async function inspect(purge = false) {
  try {
    const result = JSON.parse(
      await request("/imports", "POST", { action: purge ? "purge" : "status" }),
    );
    staged.value = result.bytes;
    confirmDiscard.value = false;
    if (purge) position.value = 0;
  } catch {
    error.value = true;
    void feedback.tip.error(
      t(
        "未完成。请核对格式和大小，选择尚不存在的目标，或检查可用空间及授权。",
        "Check file type, size, free space and permissions. Choose a new destination.",
      ),
    );
  }
}
async function skip() {
  if (busy.value) return;
  busy.value = true;
  try {
    if (current) await request("/imports", "POST", { action: "cancel", ...current });
    pending.value.shift();
    skipped.value++;
    error.value = false;
    current = undefined;
    await inspect();
  } finally {
    busy.value = false;
  }
}
onBeforeUnmount(() => {
  alive = false;
});
function select(files?: FileList | null) {
  if (busy.value || !files) return;
  pending.value = Array.from(files);
  done.value = skipped.value = position.value = 0;
  error.value = paused.value = false;
}
function encode(bytes: Uint8Array) {
  let text = "";
  for (let start = 0; start < bytes.length; start += 16384)
    text += String.fromCharCode(...bytes.subarray(start, start + 16384));
  return btoa(text);
}
async function run() {
  if (busy.value) return;
  busy.value = true;
  error.value = paused.value = false;
  try {
    while (pending.value.length && alive && !paused.value) {
      current = undefined;
      const file = pending.value[0]!;
      if (
        file.size < 12 ||
        file.size > originalLimit ||
        !/\.(jpe?g|png|webp|gif|tiff?|dng|arw|nef|cr2|heic|heif|avif|mov|m4v|mp4|webm|mkv|avi)$/i.test(
          file.name,
        )
      )
        throw Error();
      const hash = sha256.create();
      position.value = 0;
      for (let i = 0; i < file.size; i += 1048576) {
        if (!alive || paused.value) return;
        hash.update(new Uint8Array(await file.slice(i, i + 1048576).arrayBuffer()));
      }
      const meta = { digest: bytesToHex(hash.digest()), size: file.size };
      current = meta;
      const call = async (action: string, extra: Record<string, unknown> = {}) =>
        JSON.parse(await request("/imports", "POST", { action, ...meta, ...extra })) as {
          offset: number;
          duplicate?: boolean;
        };
      const state = await call("begin", { again: again.value });
      if (state.duplicate) {
        skipped.value++;
        pending.value.shift();
        continue;
      }
      position.value = state.offset;
      const picked = await client.dialogs.saveFile({
        suggestedName: file.name,
        accept: [file.name.slice(file.name.lastIndexOf("."))],
      });
      if (!picked?.grantToken) {
        paused.value = true;
        return;
      }
      while (position.value < file.size) {
        if (paused.value || !alive) return;
        const offset = position.value;
        const data = encode(
          new Uint8Array(await file.slice(offset, offset + 131072).arrayBuffer()),
        );
        const response = await call("part", { offset, data });
        if (!(response.offset > offset)) throw Error();
        position.value = response.offset;
      }
      if (paused.value || !alive) return;
      await call("finish", { grantToken: picked.grantToken });
      done.value++;
      pending.value.shift();
      const source = lib.sources.find((s) =>
        picked.path?.startsWith(s.root.replace(/\/$/, "") + "/"),
      );
      if (source) await request("/sources/" + source.id, "POST").catch(() => undefined);
    }
  } catch {
    error.value = true;
    void feedback.tip.error(
      t(
        "未完成。请核对格式和大小，选择尚不存在的目标，或检查可用空间及授权。",
        "Check file type, size, free space and permissions. Choose a new destination.",
      ),
    );
  } finally {
    busy.value = false;
    if (alive) void inspect();
    if (done.value) emit("changed");
  }
}
</script>
<template>
  <button
    type="button"
    :title="title"
    :aria-label="title"
    @click="
      dialog?.showModal();
      inspect();
    "
  >
    <Upload />
  </button>
  <Teleport to="body">
    <dialog
      ref="dialog"
      :aria-label="title"
      @cancel.prevent="
        paused = true;
        dialog?.close();
      "
    >
      <form @submit.prevent="run">
        <h2>{{ title }}</h2>
        <p>
          {{
            t(
              "将此设备的照片或视频复制到 MistyBerry。逐个选择相册目录中的新文件名，单项上限 128 MiB。保留设备原件。",
              "Copy photos and videos to MistyBerry. Pick a new file in a photo folder for each item, up to 128 MiB. Originals stay on this device.",
            )
          }}
        </p>
        <label class="drop" @drop.prevent="select($event.dataTransfer?.files)" @dragover.prevent>
          {{ t("选择或拖入照片和视频", "Choose or drop photos and videos") }}
          <input
            type="file"
            accept="image/*,video/*"
            multiple
            :disabled="busy"
            @change="
              select(($event.target as HTMLInputElement).files);
              ($event.target as HTMLInputElement).value = '';
            "
          />
        </label>
        <label
          ><input type="checkbox" v-model="again" :disabled="busy" />{{
            t("再次保存已备份的内容", "Save previously backed up files again")
          }}</label
        >
        <small>{{
          t(
            "中断后重新选择同一文件即可续传。下次导入时会清理超过一天的分片。",
            "Select the same file to resume. The next import clears partial uploads older than a day.",
          )
        }}</small>
        <button
          v-if="staged > 0 && !busy"
          type="button"
          @click="confirmDiscard ? inspect(true) : (confirmDiscard = true)"
        >
          {{
            confirmDiscard
              ? t(
                  "确定放弃断点？保留已保存的文件",
                  "Discard partial uploads? Saved files will be kept",
                )
              : t("清除未完成上传", "Discard partial uploads")
          }}
          · {{ (staged / 1048576).toFixed(1) }} MiB
        </button>
        <template v-if="pending[0]">
          <b>{{ pending[0].name }}</b>
          <progress :value="position" :max="pending[0].size"></progress>
        </template>
        <small
          >{{ t("已校验", "Verified") }} {{ done }} · {{ t("跳过", "Skipped") }} {{ skipped }} ·
          {{ t("待处理", "Remaining") }} {{ pending.length }}</small
        >
        <footer>
          <button
            type="button"
            @click="
              paused = true;
              dialog?.close();
            "
          >
            {{ t("关闭", "Close") }}
          </button>
          <button v-if="error && pending.length" type="button" @click="skip">
            {{ t("跳过此项", "Skip file") }}
          </button>
          <button v-if="busy" type="button" @click="paused = true">{{ t("暂停", "Pause") }}</button>
          <button v-else class="primary" :disabled="!pending.length">
            {{ paused || error ? t("继续", "Resume") : t("开始备份", "Start backup") }}
          </button>
        </footer>
      </form>
    </dialog>
  </Teleport>
</template>
<style scoped>
.drop {
  border: 1px dashed var(--accent);
  padding: 16px;
  border-radius: 6px;
  display: grid;
  gap: 10px;
}
input,
progress {
  max-width: 100%;
  width: 100%;
}
input[type="checkbox"] {
  width: auto;
}
b {
  overflow-wrap: anywhere;
}
</style>
