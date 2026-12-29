<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { Download, Pause, ScanText, Search, Upload, RefreshCw } from "lucide-vue-next";
import { feedback, identity, request, useLibrary, type Asset } from "./library";
import {
  downloadModel,
  modelSize,
  modelStatus,
  sendParts,
  verifyModel,
  type DownloadError,
} from "./semantic";
import { screenMedia } from "./display-filter";
import MediaView from "./MediaView.vue";
import ModelCatalog from "./ModelCatalog.vue";

const emit = defineEmits<{ open: [item: Asset, results: Asset[]]; changed: [] }>();
const lib = useLibrary(),
  t = lib.t;
const input = ref<HTMLInputElement>();
const state = ref<ReturnType<typeof modelStatus>>();
const downloading = ref(false);
const pausing = ref(false);
const statusLoadFailed = ref(false);
function notifyDownloadError(reason?: DownloadError) {
  switch (reason) {
    case "storage":
      void feedback.tip.error(
        t(
          "无法保存模型，请检查主机可用空间和写入权限。",
          "Check free space and write access on the host.",
        ),
      );
      break;
    case "invalid":
      void feedback.tip.error(
        t(
          "模型校验失败，请重新下载或导入本地模型。",
          "Model verification failed. Download again or import a local model.",
        ),
      );
      break;
    case "conflict":
      void feedback.tip.error(
        t("下载进度已变更，请确认后继续。", "Progress changed. Review it before continuing."),
      );
      break;
    case "network":
      void feedback.tip.error(
        t(
          "下载中断，请检查主机网络后重试，或导入本地模型。",
          "Download interrupted. Check the host connection and retry, or import a local model.",
        ),
      );
      break;
  }
}
const percent = computed(() => new Intl.NumberFormat(t("zh-CN", "en-US"), { style: "percent" }));
function progressLabel(offset: number) {
  return percent.value.format(Math.floor((offset * 100) / modelSize) / 100);
}
const busy = ref(false),
  progress = ref(""),
  query = ref("");
const changes = computed(() => ({
  rebuild: {
    label: t("重建索引", "Rebuild index"),
    detail: t(
      "后台重新分析授权照片，期间仍可搜图。新索引会额外占用一份向量存储空间。",
      "Search stays available while authorized photos are indexed again. This requires space for a second index.",
    ),
  },
  activate: {
    label: t("切换到新索引", "Use new index"),
    detail: t("切换后保留旧索引，可以回退。", "Keep the old index for rollback."),
  },
  rollback: {
    label: t("回退到旧索引", "Roll back"),
    detail: t(
      "恢复旧索引并移除新索引，新增照片将自动补算。",
      "Restore the previous index and remove the new one. New photos will be indexed again.",
    ),
  },
  cancelRebuild: {
    label: t("取消重建", "Cancel rebuild"),
    detail: t(
      "放弃本次进度并保留当前索引。",
      "Discard the unfinished rebuild and keep the current index.",
    ),
  },
  dropBackup: {
    label: t("删除旧索引", "Delete old index"),
    detail: t(
      "释放旧索引占用的空间。删除后无法回退。",
      "Reclaim the space used by the old index. You will no longer be able to roll back.",
    ),
  },
}));
type IndexAction = keyof typeof changes.value;
const confirm = ref<"disable" | "remove" | "discard" | IndexAction>();
const change = computed(() =>
  confirm.value && confirm.value in changes.value
    ? changes.value[confirm.value as IndexAction]
    : undefined,
);
type Hit = { id: string; name: boolean; text: boolean; image: boolean };
const ranked = shallowRef<Hit[]>();
const blend = ref(true);
const reasons = computed(
  () =>
    new Map(
      ranked.value?.map((hit) => {
        const description = hit.name ? t("文件名", "Name") : hit.text ? t("文字", "Text") : "";
        return [
          hit.id,
          [description, hit.image && t("画面", "Image")].filter(Boolean).join(" · "),
        ] as const;
      }),
    ),
);
const category = ref<string>();
const page = ref(0);
const eligible = computed(
  () =>
    screenMedia(
      lib.items.filter((x) => x.semantic && lib.access(x) === "original"),
      lib.displayFilter,
    ).items,
);
const labels = computed(() => {
  const counts = new Map<string, { id: string; name: string; count: number }>();
  for (const item of eligible.value) {
    for (const label of item.scenes ?? []) {
      const entry = counts.get(label.key) ?? {
        id: label.key,
        name: t(label.zh, label.en),
        count: 0,
      };
      entry.count++;
      counts.set(label.key, entry);
    }
  }
  return [...counts.values()].sort((a, b) => b.count - a.count || a.name.localeCompare(b.name));
});
const results = computed(() => {
  if (category.value !== undefined)
    return eligible.value.filter((x) => x.scenes?.some((label) => label.key === category.value));
  const selected = new Map(eligible.value.map((x) => [identity(x), x]));
  return ranked.value?.flatMap(({ id }) => selected.get(id) ?? []) ?? [];
});
let transfer: AbortController | undefined;
onBeforeUnmount(() => transfer?.abort());
function reset() {
  category.value = undefined;
  ranked.value = undefined;
  page.value = 0;
}
watch(() => lib.sources.map((x) => x.id).join(), reset);
async function action(name: string, extra: Record<string, unknown> = {}) {
  return JSON.parse(await request("/semantic", "POST", { action: name, ...extra }));
}
async function update(name = "status") {
  if (busy.value) return;
  busy.value = true;
  confirm.value = undefined;
  statusLoadFailed.value = false;
  try {
    state.value = modelStatus(
      await action(name, name in changes.value ? { ticket: state.value?.index?.ticket } : {}),
    );
    if (!state.value.enabled || name !== "status") reset();
    if (name !== "status") emit("changed");
  } catch {
    if (!state.value) statusLoadFailed.value = true;
    void feedback.tip.error(
      name in changes.value
        ? t(
            "索引尚未就绪或状态已变更，请刷新进度后重试。",
            "Index unavailable or outdated. Refresh progress and try again.",
          )
        : t(
            "无法读取或启用本地模型，请检查导入文件、可用内存和目录权限。",
            "Check the model file, available memory and folder access.",
          ),
    );
  } finally {
    busy.value = false;
  }
}
async function download() {
  if (busy.value || state.value?.installed) return;
  busy.value = downloading.value = true;
  confirm.value = undefined;
  transfer = new AbortController();
  try {
    const err = await downloadModel(transfer.signal, action, (next) => (state.value = next));
    notifyDownloadError(err);
  } catch {
    void feedback.tip.error(
      t("无法读取下载进度，请稍后重试。", "Could not check download progress. Try again later."),
    );
  } finally {
    transfer = undefined;
    pausing.value = downloading.value = busy.value = false;
  }
}
function pauseDownload() {
  pausing.value = true;
  transfer?.abort();
}
async function install() {
  const file = input.value?.files?.[0];
  if (!file || busy.value) return;
  input.value!.value = "";
  busy.value = true;
  confirm.value = undefined;
  transfer = new AbortController();
  const signal = transfer.signal;
  try {
    progress.value = t("正在验证模型…", "Verifying model…");
    await verifyModel(file, signal);
    const start = modelStatus(await action("status")).offset;
    await sendParts(
      file,
      start,
      signal,
      async (offset, data) => (await action("part", { offset, data })).offset,
      (pos) => (progress.value = t("导入中", "Importing") + " " + progressLabel(pos)),
    );
    state.value = modelStatus(await action("status"));
  } catch {
    if (!signal.aborted)
      void feedback.tip.error(
        t(
          "导入失败。请选择指定版本的 .hmodel 文件，检查可用空间后重试。",
          "Select the pinned .hmodel file and check free space before retrying.",
        ),
      );
    try {
      state.value = modelStatus(await action("status"));
    } catch {
      state.value = undefined;
    }
  } finally {
    progress.value = "";
    busy.value = false;
    transfer = undefined;
  }
}
async function search() {
  const text = query.value.trim();
  if (!text || busy.value) return;
  reset();
  busy.value = true;
  try {
    ranked.value = await action("search", { query: text, blend: blend.value });
    emit("changed");
  } catch {
    void feedback.tip.error(
      t(
        "中文搜图不可用，请检查模型和目录授权。仍可使用相册顶部搜索框查找名称和文字。",
        "Check the model and folder access. You can still search names and text from the main search box.",
      ),
    );
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <details class="semantic" @toggle="($event.target as HTMLDetailsElement).open && update()">
    <summary><ScanText />{{ t("中文搜图与物体分类", "Chinese image search and objects") }}</summary>
    <template v-if="state">
      <template v-if="!state.installed">
        <p>
          {{
            t(
              "安装并启用 Chinese CLIP 后，可用中文描述找照片。照片和搜索词始终留在本机。",
              "Install and enable Chinese CLIP to search by description in Chinese. Photos and queries stay on this system.",
            )
          }}
        </p>
        <small>{{
          t(
            "从 Hugging Face 下载约 191 MB，或导入已有的 .hmodel 文件。",
            "Download about 191 MB from Hugging Face or import an existing .hmodel file.",
          )
        }}</small>
        <input type="file" hidden accept=".hmodel" ref="input" @change="install" />
        <div v-if="!progress && (downloading || state.offset)" class="row download-progress">
          <progress
            :value="state.offset"
            :max="modelSize"
            :aria-label="t('模型下载进度', 'Model download progress')"
          />
          <small role="status">{{ progressLabel(state.offset) }}</small>
        </div>
        <div class="row model-actions">
          <button v-if="downloading" :disabled="pausing" @click="pauseDownload">
            <Pause />{{ pausing ? t("正在暂停…", "Pausing…") : t("暂停下载", "Pause download") }}
          </button>
          <button v-else-if="progress" @click="transfer?.abort()">
            {{ t("暂停导入", "Pause import") }}
          </button>
          <template v-else>
            <button class="primary" :disabled="busy" @click="download">
              <Download />{{
                state.offset
                  ? t("继续下载", "Resume download")
                  : t("下载并安装", "Download and install")
              }}
            </button>
            <button :disabled="busy" @click="input?.click()">
              <Upload />{{ t("导入本地模型", "Import local model") }}
            </button>
          </template>
          <small v-if="progress" role="status">{{ progress }}</small>
        </div>
      </template>
      <template v-else-if="!state.enabled">
        <p>
          {{
            t(
              "模型已安装。启用后用本机 CPU 分析已授权后台读取的普通照片，在相册私库保存特征和分类建议。",
              "Model installed. Enable local CPU analysis for ordinary photos with background access. Features and suggestions stay in Photos.",
            )
          }}
        </p>
        <button class="primary" :disabled="busy" @click="update('enable')">
          {{ t("启用中文搜图", "Enable Chinese search") }}
        </button>
      </template>
      <template v-else>
        <form class="row" @submit.prevent="search">
          <input
            type="search"
            v-model="query"
            maxlength="120"
            :aria-label="t('描述照片', 'Describe a photo in Chinese')"
            :placeholder="t('例如，海边的日落', 'Describe a photo in Chinese')"
          />
          <button class="primary" :disabled="busy || !query.trim()">
            <Search />{{ t("搜图", "Search") }}
          </button>
        </form>
        <label class="blend">
          <input type="checkbox" v-model="blend" :disabled="busy" @change="reset" />
          {{
            t(
              "同时匹配文件名、标签、说明和已识别的文字",
              "Include names, tags, captions and recognized text",
            )
          }}
        </label>
        <div v-if="state.index" class="row">
          <small role="status">
            {{
              state.index.phase === "building"
                ? t("新索引进度", "Rebuild progress")
                : t("已索引照片", "Indexed photos")
            }}
            · {{ state.index.ready }} / {{ state.index.total }}
          </small>
          <button
            class="link"
            :disabled="busy"
            @click="
              update();
              emit('changed');
            "
          >
            <RefreshCw />{{ t("刷新进度", "Refresh progress") }}
          </button>
        </div>
        <small v-if="state.index?.unreadable">
          {{ t("无法解码的照片", "Undecodable photos") }} · {{ state.index.unreadable }}
          {{
            t(
              "张，不计入进度。可在后台索引设置中重试。",
              "Excluded from progress after repeated failures. Retry in index settings.",
            )
          }}
        </small>
        <div v-if="state.index && !confirm" class="row">
          <button
            v-if="state.index.phase === 'active'"
            :disabled="busy"
            @click="confirm = 'rebuild'"
          >
            {{ changes.rebuild.label }}
          </button>
          <template v-if="state.index.phase === 'building'">
            <button
              class="primary"
              :disabled="busy || !state.index.total || state.index.ready !== state.index.total"
              @click="confirm = 'activate'"
            >
              {{ changes.activate.label }}
            </button>
            <button :disabled="busy" @click="confirm = 'cancelRebuild'">
              {{ changes.cancelRebuild.label }}
            </button>
          </template>
          <template v-if="state.index.phase === 'backup'">
            <button :disabled="busy" @click="confirm = 'rollback'">
              {{ changes.rollback.label }}
            </button>
            <button :disabled="busy" @click="confirm = 'dropBackup'">
              {{ changes.dropBackup.label }}
            </button>
          </template>
        </div>
        <small v-if="!lib.sources.some((x) => x.derive && x.media && x.preview)">{{
          t(
            "请先允许至少一个目录后台读取原件。",
            "Allow background access to originals for at least one folder.",
          )
        }}</small>
        <small>{{
          t(
            "联合搜索最多显示 20 张，仅按画面搜索最多 48 张。自动分类和检索结果可能有误。",
            "Combined search shows up to 20 results, image-only search up to 48. Suggestions may be inaccurate.",
          )
        }}</small>
        <div class="row">
          <button
            v-for="entry in labels"
            :key="entry.id"
            :aria-pressed="category === entry.id"
            :disabled="busy"
            @click="
              reset();
              category = entry.id;
            "
          >
            {{ entry.name }} · {{ entry.count }}
          </button>
        </div>
        <template v-if="ranked || category !== undefined">
          <div class="row">
            <button class="link" @click="reset">{{ t("收起结果", "Close results") }}</button>
            <small v-if="!results.length">{{
              t("暂无可见的已索引照片。", "No indexed photos are visible.")
            }}</small>
            <template v-if="results.length > 48">
              <button :disabled="!page" @click="page--">{{ t("上一页", "Previous") }}</button>
              <button :disabled="(page + 1) * 48 >= results.length" @click="page++">
                {{ t("下一页", "Next") }}
              </button>
            </template>
          </div>
          <div class="tiles">
            <article v-for="item in results.slice(page * 48, page * 48 + 48)" :key="identity(item)">
              <button
                class="cover"
                :title="item.path"
                :aria-label="item.path"
                @click="emit('open', item, results)"
              >
                <MediaView :item="item" />
              </button>
              <small v-if="ranked">{{ reasons.get(identity(item)) }}</small>
            </article>
          </div>
        </template>
      </template>
      <div
        class="row"
        v-if="!confirm && !downloading && (state.installed || state.offset || state.enabled)"
      >
        <button v-if="state.enabled" class="link" :disabled="busy" @click="confirm = 'disable'">
          {{ t("关闭并清除索引", "Disable and clear index") }}
        </button>
        <button
          v-if="state.installed || state.offset"
          class="link"
          :disabled="busy"
          @click="confirm = state.installed ? 'remove' : 'discard'"
        >
          {{
            state.installed
              ? t("移除模型", "Remove model")
              : t("清除未完成的模型文件", "Clear partial model file")
          }}
        </button>
      </div>
      <div class="row" v-else-if="confirm">
        <small>{{
          change
            ? change.detail
            : confirm === "discard"
              ? t(
                  "清除后需从头下载或导入。",
                  "Clearing the file resets download and import progress.",
                )
              : t(
                  "将清除中文搜图的全部特征和建议，原件与手动标签保留。",
                  "This clears search features and suggestions. Originals and manual tags stay intact.",
                )
        }}</small>
        <button @click="confirm = undefined">{{ t("取消", "Cancel") }}</button>
        <button @click="update(confirm)">
          {{
            change
              ? change.label
              : confirm === "discard"
                ? t("确认清除", "Clear file")
                : confirm === "remove"
                  ? t("确认移除模型和索引", "Remove model and index")
                  : t("确认清除索引", "Clear index")
          }}
        </button>
      </div>
    </template>
    <button v-if="!state && statusLoadFailed" class="link" :disabled="busy" @click="update()">
      {{ t("重试", "Retry") }}
    </button>
  </details>
  <ModelCatalog :revision="[state?.installed, state?.enabled, downloading].join()" />
</template>
<style scoped>
.semantic {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding-inline: 12px;
  margin-top: 12px;
}
summary {
  cursor: pointer;
  line-height: 40px;
  font-weight: 600;
}
summary svg {
  vertical-align: middle;
  margin-inline: 4px;
}
.row {
  display: flex;
  align-items: center;
  flex-flow: row wrap;
  gap: 6px;
  padding: 6px 0;
}
.model-actions button svg {
  width: 16px;
  height: 16px;
}
.download-progress progress {
  flex: 1;
  min-width: 0;
}
.download-progress small {
  margin: 0;
  font-variant-numeric: tabular-nums;
}
.blend {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.tiles article small {
  display: block;
}
.row input {
  flex: 1;
  min-width: 125px;
}
[aria-pressed="true"] {
  color: var(--accent);
  border-color: var(--accent);
}
p,
small {
  margin-bottom: 6px;
}
</style>
