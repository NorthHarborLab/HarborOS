<script setup lang="ts">
import { ArchiveRestore, Download, FileUp, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, shallowRef } from "vue";
import { client, feedback, request, useLibrary, type Asset } from "./library";
import { load } from "./sources";
import { linkArchive, type Archive } from "./portable";

defineOptions({ name: "PhotoBackup" });

interface Report {
  items: number;
  albums: number;
  people: number;
  missing: number;
  unavailable: number;
  conflicts: number;
  digest: string;
  restored: boolean;
}

const emit = defineEmits<{ changed: [] }>();
const t = useLibrary().t;
const dialog = ref<HTMLDialogElement>();
const fileInput = ref<HTMLInputElement>();
const archive = shallowRef<Archive>();
const report = ref<Report>();
const busy = ref(false);
const portable = ref(false);
const targets = ref<string[]>([]);
const checking = ref(false);
const progress = ref("");
let control: AbortController | undefined;
onBeforeUnmount(() => control?.abort());
const canRebind = computed(
  () =>
    !!report.value &&
    !!archive.value?.items.some((x) => x.digest) &&
    (report.value.missing > 0 || report.value.unavailable > 0),
);
const title = t("整理备份", "Library backup");
const canRestore = computed(
  () =>
    report.value &&
    !report.value.missing &&
    !report.value.unavailable &&
    !report.value.conflicts &&
    !report.value.restored,
);

function reset() {
  control = undefined;
  archive.value = undefined;
  report.value = undefined;
  targets.value = [];
  if (fileInput.value) fileInput.value.value = "";
}
async function verify(data: Archive, restore: boolean) {
  control = new AbortController();
  const signal = control.signal;
  checking.value = true;
  try {
    const sources = await load(client.appBackend);
    const media: Pick<Asset, "source" | "key" | "path" | "size">[] = [];
    const cursors = new Set<string>();
    let cursor = "";
    do {
      signal.throwIfAborted();
      if (cursors.has(cursor)) throw Error("repeated-page");
      cursors.add(cursor);
      const page = JSON.parse(
        await request("/gallery", "GET", undefined, cursor ? { cursor } : undefined),
      );
      if (page.skipped) throw Error("unavailable");
      for (const { source, key, path, size } of page.items) media.push({ source, key, path, size });
      cursor = page.next;
    } while (cursor);
    const roots = await linkArchive(
      data,
      sources,
      media,
      async (item) => {
        signal.throwIfAborted();
        return JSON.parse(await request("/backup-hash/" + item.source + "/" + item.key, "POST"));
      },
      restore,
      (done, total) => {
        signal.throwIfAborted();
        progress.value = done + " / " + total;
      },
    );
    const result: Report = JSON.parse(await request("/backup/preview", "POST", data));
    signal.throwIfAborted();
    if (result.unavailable || result.missing) throw Error("expired");
    return { roots, result };
  } finally {
    checking.value = false;
    progress.value = "";
  }
}
async function rebind() {
  if (!archive.value || busy.value || !canRebind.value) return;
  busy.value = true;
  try {
    const data = structuredClone(archive.value);
    const { roots, result } = await verify(data, true);
    archive.value = data;
    report.value = result;
    targets.value = roots;
  } catch {
    if (control?.signal.aborted) {
      void feedback.tip.info(t("已停止。", "Stopped."));
    } else {
      void feedback.tip.error(
        t(
          "核验失败。请检查原件权限、目录结构和内容。每个文件只能有一个匹配项。未写入任何整理数据。",
          "Check original access, folder structure and content. Each file must have one match. No changes were made.",
        ),
      );
    }
  } finally {
    busy.value = false;
  }
}
async function download() {
  if (busy.value) return;
  busy.value = true;
  reset();
  try {
    let raw = await request("/backup/export", "POST");
    if (portable.value) {
      const data = JSON.parse(raw);
      await verify(data, false);
      raw = JSON.stringify(data);
      if (new Blob([raw]).size > 16 * 1024 * 1024) throw Error("oversize");
    }
    const url = URL.createObjectURL(new Blob([raw], { type: "application/json" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = "mistyberry-photos-" + new Date().toISOString().slice(0, 10) + ".json";
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 60000);
    void feedback.tip.success(
      t("备份已生成，请确认文件已保存。", "Backup created. Check that your download was saved."),
    );
  } catch {
    if (control?.signal.aborted) {
      void feedback.tip.info(t("已停止。", "Stopped."));
    } else {
      void feedback.tip.error(
        t(
          "导出失败。请等待目录同步完成，检查原件读取权限和备份大小（上限 16 MiB）。",
          "Wait for folder sync, then check original access and backup size (16 MiB maximum).",
        ),
      );
    }
  } finally {
    busy.value = false;
  }
}

async function check() {
  const file = fileInput.value?.files?.[0];
  if (!file || busy.value) return;
  busy.value = true;
  reset();
  try {
    if (file.size > 16 * 1024 * 1024) throw Error();
    archive.value = JSON.parse(await file.text());
    report.value = JSON.parse(await request("/backup/preview", "POST", archive.value));
  } catch {
    reset();
    void feedback.tip.error(
      t(
        "预检失败。请确认是当前账号的有效备份，大小不超过 16 MiB，并检查来源状态。",
        "Check that the backup belongs to this account, is at most 16 MiB, and all sources are available.",
      ),
    );
  } finally {
    busy.value = false;
  }
}

async function restore() {
  if (busy.value || !report.value || !canRestore.value) return;
  busy.value = true;
  try {
    const result: Report = JSON.parse(
      await request("/backup/restore", "POST", archive.value, { confirm: report.value.digest }),
    );
    report.value = result;
    if (result.restored) {
      archive.value = undefined;
      emit("changed");
      void feedback.tip.success(
        t(
          "整理数据已恢复，缩略图和索引由后台重建。",
          "Library restored. Thumbnails and indexes rebuild in the background.",
        ),
      );
    }
  } catch {
    reset();
    void feedback.tip.error(
      t(
        "恢复请求未完成，请检查来源和现有整理后重新预检。",
        "Restore could not be confirmed. Check sources and existing data, then run the preview again.",
      ),
    );
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <button type="button" @click="dialog?.showModal()"><ArchiveRestore />{{ title }}</button>
  <Teleport to="body">
    <dialog
      ref="dialog"
      :aria-label="title"
      @close="reset"
      @keydown.stop
      @cancel="busy && $event.preventDefault()"
    >
      <form @submit.prevent>
        <div class="line">
          <h2>{{ title }}</h2>
          <button
            type="button"
            :disabled="busy"
            :aria-label="t('关闭', 'Close')"
            @click="dialog?.close()"
          >
            <X />
          </button>
        </div>
        <p>
          {{
            t(
              "导出相册、收藏、标签、评分、说明、手动校时、地点名称和人物标注。备份是明文文件，含个人信息，请妥善保管。",
              "Export albums, favorites, tags, ratings, captions, date corrections, place names and face labels. Keep this unencrypted file private.",
            )
          }}
        </p>
        <strong>{{
          t(
            "原件需单独备份。共享权限、缩略图和向量不会导出。",
            "Back up originals separately. Sharing permissions, thumbnails and vectors are excluded.",
          )
        }}</strong>
        <label>
          <input type="checkbox" v-model="portable" :disabled="busy" />
          {{
            t(
              "支持换盘恢复（逐个读取已整理的原件并计算摘要）",
              "Allow recovery on another drive by reading and hashing each organized original",
            )
          }}
        </label>
        <button type="button" :disabled="busy" @click="download">
          <Download />{{ t("下载整理备份", "Download backup") }}
        </button>
        <small>{{
          t(
            "请先授权目录并等待索引完成。换盘时请保留目录内的相对路径。内容变化、同名相册和标注冲突会中止恢复。",
            "Authorize folders and wait for indexing. Keep relative paths when replacing drives. Changed content, duplicate albums or conflicting labels block recovery.",
          )
        }}</small>
        <input ref="fileInput" type="file" hidden accept=".json,application/json" @change="check" />
        <button type="button" :disabled="busy" @click="fileInput?.click()">
          <FileUp />{{ t("选择备份并预检", "Choose backup and preview") }}
        </button>
        <template v-if="report">
          <p>
            {{ report.items }} {{ t("个原件", "files") }} · {{ report.albums }}
            {{ t("本相册", "albums") }} · {{ report.people }} {{ t("个人物", "people") }}
          </p>
          <small v-if="!canRestore && !report.restored">
            {{ t("未索引", "Unindexed") }} {{ report.missing }} · {{ t("无法核验", "Unavailable") }}
            {{ report.unavailable }} · {{ t("整理冲突", "Conflicts") }} {{ report.conflicts }}
          </small>
          <button v-if="canRebind" type="button" :disabled="busy" @click="rebind">
            {{
              t(
                "读取当前目录的候选原件并校验内容",
                "Read and verify candidate originals in current folders",
              )
            }}
          </button>
          <div v-if="targets.length && !report.restored">
            {{ t("请确认恢复目标", "Review target folders") }}
            <div v-for="root in targets" :key="root" class="backup-root">{{ root }}</div>
          </div>
          <button v-if="canRestore" type="button" class="primary" :disabled="busy" @click="restore">
            {{ t("确认恢复整理数据", "Confirm restore") }}
          </button>
        </template>
        <small v-if="busy">{{ t("正在核验，请稍候…", "Checking…") }} {{ progress }}</small>
        <button v-if="checking" type="button" @click="control?.abort()">
          {{ t("停止核验", "Stop verification") }}
        </button>
      </form>
    </dialog>
  </Teleport>
</template>
<style scoped>
.backup-root {
  overflow-wrap: anywhere;
}
</style>
