<script setup lang="ts">
import { computed, ref } from "vue";
import { Info, SlidersHorizontal, X, FolderOpen, ImagePlus, Star, Search } from "lucide-vue-next";
import { client, request, useLibrary, reference, type Asset, type Album } from "./library";
import { mediaAccess } from "./sources";
const props = defineProps<{ items: Asset[]; album?: Album; compact?: boolean }>();
const emit = defineEmits<{ changed: []; similar: [item: Asset] }>();
const lib = useLibrary(),
  t = lib.t;
const pane = ref<HTMLDialogElement>();
const item = computed(() => (props.items.length === 1 ? props.items[0] : undefined));
const detail = computed(() => item.value?.detail);
const canWrite = computed(() => {
  const photo = item.value;
  return (
    !!photo &&
    /\.jpe?g$/i.test(photo.path) &&
    mediaAccess(
      lib.sources.find((s) => s.id === photo.source),
      photo.path,
      photo.size,
    ) === "original"
  );
});
const unsaved = computed(
  () =>
    adjust.value ||
    rating.value !== (detail.value?.rating ?? 0) ||
    caption.value !== (detail.value?.caption ?? ""),
);
const confirmVersion = ref("");
const completed = ref("");
const replaced = ref(false);
const editAlbum = computed(() => props.album && !props.items.length);
const title = computed(() =>
  editAlbum.value
    ? t("相册显示与条件", "Album preferences")
    : item.value
      ? t("照片信息", "Media information")
      : t("批量评分", "Rate selection"),
);
const rating = ref(0),
  caption = ref(""),
  date = ref(""),
  offset = ref(0),
  adjust = ref(false);
const order = ref<Album["order"]>("newest"),
  rule = ref(""),
  error = ref(""),
  busy = ref(false);
function open() {
  const d = detail.value;
  rating.value = d?.rating ?? 0;
  caption.value = d?.caption ?? "";
  adjust.value = false;
  const when = item.value?.taken ?? item.value?.modified ?? Date.now();
  offset.value = d?.offset ?? -new Date(when).getTimezoneOffset();
  date.value = new Date(when + offset.value * 60000).toISOString().slice(0, 19);
  order.value = props.album?.order ?? "newest";
  rule.value = props.album?.rule ?? "";
  error.value = "";
  completed.value = "";
  confirmVersion.value = "";
  replaced.value = false;
  pane.value?.showModal();
}
function closed() {
  if (replaced.value) emit("changed");
}
async function writeback() {
  const photo = item.value;
  if (
    !photo ||
    !canWrite.value ||
    photo.key !== confirmVersion.value ||
    unsaved.value ||
    busy.value
  )
    return;
  busy.value = true;
  error.value = "";
  try {
    const picked = await client.dialogs.saveFile({
      suggestedName: photo.path.split("/").pop(),
      accept: [".jpg", ".jpeg"],
    });
    if (!picked?.grantToken || item.value?.key !== photo.key || item.value.source !== photo.source)
      return;
    const response = JSON.parse(
      await request("/imports", "POST", {
        action: "writeback",
        ...reference(photo),
        confirmed: true,
        grantToken: picked.grantToken,
      }),
    ) as { unchanged?: boolean; backup?: string };
    replaced.value = !!response.backup;
    completed.value = response.unchanged
      ? t("没有需要写入的变更。原件未修改。", "No metadata changes. The original was left intact.")
      : t(
          "已写入 JPEG。原件备份位于同一文件夹。",
          "JPEG updated. The original backup is in the same folder.",
        ) +
        " " +
        response.backup;
  } catch {
    error.value = t(
      "无法确认写回结果。请先核对原件和同目录的 .bak 备份，确认文件版本与写权限。复杂的 XMP 请改存旁车。",
      "Could not confirm the update. Check the original, any .bak copy, the version and write access. Export a sidecar for complex XMP.",
    );
    confirmVersion.value = "";
  } finally {
    busy.value = false;
  }
}
async function save(action = "edit") {
  if (busy.value || confirmVersion.value || completed.value) return;
  busy.value = true;
  try {
    if (action === "pick" && item.value) {
      await request("/details", "POST", { items: [reference(item.value)], pick: true });
    } else if (action === "xmp" && item.value) {
      const picked = await client.dialogs.saveFile({
        suggestedName: item.value.path.split("/").pop() + ".xmp",
        accept: [".xmp"],
      });
      if (!picked?.grantToken) return;
      await request("/imports", "POST", {
        action: "sidecar",
        ...reference(item.value),
        grantToken: picked.grantToken,
      });
    } else if (action === "reveal" && item.value) {
      const root = lib.sources.find((s) => s.id === item.value!.source)?.root;
      if (!root) throw Error();
      await client.intents.send({
        appId: "local-files",
        intent: "reveal-path",
        payload: { path: root.replace(/\/$/, "") + "/" + item.value.path },
      });
    } else if (editAlbum.value || action === "cover") {
      await request("/appearance", "POST", {
        id: props.album?.id,
        ...(action === "cover"
          ? reference(item.value!)
          : {
              order: order.value,
              rule: props.album?.rule ? rule.value : undefined,
              reset: action === "reset",
            }),
      });
    } else {
      const corrected = adjust.value
        ? date.value
          ? Date.parse(date.value + "Z") - offset.value * 60000
          : null
        : undefined;
      if (typeof corrected === "number" && !Number.isFinite(corrected)) throw Error();
      await request("/details", "POST", {
        items: props.items.map(reference),
        rating: rating.value,
        caption: item.value ? caption.value : undefined,
        corrected,
        offset: corrected != null ? offset.value : undefined,
      });
    }
    pane.value?.close();
    if (action !== "reveal") emit("changed");
  } catch {
    error.value = t(
      "保存失败，请检查授权、时间及所选内容。",
      "Check access, capture time and your selection.",
    );
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <button :title="title" :aria-label="title" @click="open">
    <SlidersHorizontal v-if="editAlbum" /><Info v-else-if="compact" /><Star v-else /><template
      v-if="!compact && !editAlbum"
      >{{ title }}</template
    >
  </button>
  <Teleport to="body">
    <dialog
      ref="pane"
      :aria-label="title"
      class="metadata"
      @keydown.stop
      @cancel="busy && $event.preventDefault()"
      @close="closed"
    >
      <div v-if="completed" class="writeback">
        <p class="path" role="status">{{ completed }}</p>
        <button type="button" class="primary" @click="pane?.close()">
          {{ t("完成", "Done") }}
        </button>
      </div>
      <div v-else-if="confirmVersion" class="writeback">
        <h2>{{ t("写入 JPEG 原件？", "Update the original JPEG?") }}</h2>
        <p class="path">{{ item?.path }}</p>
        <p>
          {{
            t(
              "写入已保存的评分、说明和更正时间，合并标签。空字段保留原值，像素和 EXIF 保持不变。",
              "Write saved ratings, caption and corrected time, and merge tags. Empty fields, pixels and EXIF stay intact.",
            )
          }}
        </p>
        <p>
          {{
            t(
              "旧版本分享将失效。原件将保留为同目录的 .bak 明文备份，有访问权限的人可在文件管理中看到它。请在系统对话框中选中这张原件并确认替换。",
              "Shares of the old version will expire. Anyone with access can see the unencrypted .bak copy in the same folder in Files. Select this exact file and confirm replacement in the system dialog.",
            )
          }}
        </p>
        <footer>
          <button type="button" :disabled="busy" @click="confirmVersion = ''">
            {{ t("取消", "Cancel") }}
          </button>
          <button
            type="button"
            class="primary"
            :disabled="busy || item?.key !== confirmVersion || !canWrite"
            @click="writeback"
          >
            {{ t("选择原件并授权", "Select and authorize original") }}
          </button>
        </footer>
      </div>
      <form v-else @submit.prevent="save()">
        <div class="line">
          <h2>{{ title }}</h2>
          <button
            type="button"
            :disabled="busy"
            :aria-label="t('关闭', 'Close')"
            @click="pane?.close()"
          >
            <X />
          </button>
        </div>
        <template v-if="editAlbum">
          <label
            >{{ t("排序", "Sort")
            }}<select v-model="order">
              <option value="newest">{{ t("最新优先", "Newest first") }}</option>
              <option value="oldest">{{ t("最早优先", "Oldest first") }}</option>
              <option value="name">{{ t("文件名", "Filename") }}</option>
              <option value="rating">{{ t("评分优先", "Highest rated") }}</option>
            </select></label
          >
          <label v-if="album?.rule"
            >{{ t("条件", "Rule") }}<input v-model="rule" required maxlength="128"
          /></label>
          <small v-if="album?.rule">{{
            t("示例 ★ rating:4 海边 -夜景", "Example ★ rating:4 beach -night")
          }}</small>
          <button v-else type="button" @click="save('reset')">
            {{ t("恢复自动封面", "Reset cover") }}
          </button>
        </template>
        <template v-else>
          <template v-if="item">
            <div>
              <strong class="path">{{ item.path }}</strong
              ><small
                >{{ (item.size / 1048576).toFixed(2) }} MiB ·
                {{
                  detail?.corrected != null
                    ? t("手动修正", "Adjusted")
                    : item.taken != null
                      ? "EXIF"
                      : t("文件时间", "File time")
                }}
                ·
                {{
                  new Date(item.taken ?? item.modified).toLocaleString(lib.en ? "en-US" : "zh-CN", {
                    timeZone: lib.zone,
                  })
                }}
                ({{ lib.zone }})</small
              >
              <small v-if="detail?.camera || detail?.lens">{{
                [detail.camera, detail.lens, detail.zone].filter(Boolean).join(" · ")
              }}</small>
              <p v-if="detail?.failure" class="danger">
                {{ t("索引异常", "Indexing failed") }} · {{ detail.failure }}
              </p>
            </div>
            <label>{{ t("说明", "Caption") }}<input v-model="caption" maxlength="512" /></label>
            <label
              ><input type="checkbox" v-model="adjust" />{{
                t("更正拍摄时间", "Correct capture time")
              }}</label
            >
            <template v-if="adjust"
              ><input
                v-model="date"
                type="datetime-local"
                step="1"
                :aria-label="t('拍摄时间', 'Capture time')"
              />
              <label
                >{{ t("UTC 偏移分钟", "UTC offset in minutes")
                }}<input
                  type="number"
                  required
                  v-model.number="offset"
                  min="-720"
                  max="840"
                  step="1"
              /></label>
              <small>{{
                t(
                  "清空日期可恢复原始时间。只修改相册记录。",
                  "Clear the date to restore the original. Only the library record changes.",
                )
              }}</small></template
            >
            <details v-if="detail?.ocr">
              <summary>{{ t("识别文字", "Recognized text") }}</summary>
              <p class="path">{{ detail.ocr }}</p>
            </details>
          </template>
          <div class="rating">
            <span>{{ t("评分", "Rating") }}</span
            ><button
              type="button"
              v-for="n in 5"
              :key="n"
              :aria-pressed="rating >= n"
              :aria-label="n + t(' 星', ' stars')"
              @click="rating = rating === n ? 0 : n"
            >
              <Star :fill="rating >= n ? 'currentColor' : 'none'" /></button
            ><button type="button" class="link" @click="rating = 0">
              {{ t("清除", "Clear") }}
            </button>
          </div>
          <div class="extra" v-if="item">
            <button v-if="detail?.visual" type="button" :disabled="busy" @click="save('pick')">
              {{ t("选作相似组代表", "Use as stack cover") }}
            </button>
            <button type="button" :disabled="busy" @click="save('xmp')">
              {{ t("将已保存的信息另存为 XMP", "Export saved metadata as XMP") }}
            </button>
            <button
              v-if="canWrite"
              type="button"
              :disabled="busy || unsaved"
              @click="confirmVersion = item.key"
            >
              {{ t("写回 JPEG 原件…", "Write to JPEG…") }}
            </button>
            <small v-if="canWrite && unsaved">{{
              t("请先保存更改，再写回原件。", "Save your changes before updating the original.")
            }}</small>
            <button v-if="album && !album.rule" type="button" @click="save('cover')">
              <ImagePlus />{{ t("设为封面", "Set as cover") }}
            </button>
            <button type="button" @click="save('reveal')">
              <FolderOpen />{{ t("在文件管理中显示", "Show in Files") }}
            </button>
            <button
              v-if="detail?.visual"
              type="button"
              @click="
                pane?.close();
                emit('similar', item);
              "
            >
              <Search />{{ t("找相似照片", "Find similar") }}
            </button>
          </div>
          <small v-if="items.length > 500" class="danger">{{
            t("每批最多 500 项", "Select up to 500 items")
          }}</small>
        </template>
        <p v-if="error" role="alert" class="danger">{{ error }}</p>
        <footer>
          <button type="button" :disabled="busy" @click="pane?.close()">
            {{ t("取消", "Cancel") }}</button
          ><button class="primary" :disabled="busy || items.length > 500">
            {{ t("保存", "Save") }}
          </button>
        </footer>
      </form>
    </dialog>
  </Teleport>
</template>
<style scoped>
.metadata {
  width: min(480px, 94vw);
}
.writeback {
  display: grid;
  gap: 12px;
  padding: 16px;
}
.metadata label input:not([type="checkbox"]),
.metadata select {
  min-width: 0;
  flex: 1;
}
.path {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
.rating,
.extra {
  display: flex;
  gap: 5px;
  align-items: center;
  flex-wrap: wrap;
}
.rating button[aria-pressed="true"] {
  color: var(--accent);
}
details summary {
  cursor: pointer;
}
</style>
