<script setup lang="ts">
import { computed, ref, toRef } from "vue";
import {
  Activity,
  Camera,
  CircleCheck,
  CircleAlert,
  CirclePause,
  Cpu,
  Database,
  FolderCog,
  HardDrive,
  Images,
  Layers,
  MapPin,
  Mountain,
  Pause,
  Play,
  RefreshCw,
  ScanFace,
  ScanSearch,
  ScanText,
  ShieldCheck,
  Trash2,
  X,
} from "lucide-vue-next";
import Backup from "./Backup.vue";
import { request, useLibrary } from "./library";
import {
  concurrencyOptions,
  indexStages,
  parseIndexSettings,
  pipelineStats,
  useIndexDraft,
} from "./index-settings";

const emit = defineEmits<{
  changed: [];
  navigate: [action: "folders" | "analysis" | "clear"];
  failed: [];
  review: [];
}>();
const lib = useLibrary();
const t = lib.t;
const state = toRef(lib, "settings");
const panel = ref<HTMLDialogElement>();
const body = ref<HTMLDivElement>();
const isOpen = ref(false);
const saving = ref(false);
const ready = ref(false);
const error = ref("");
const page = ref<"progress" | "analysis" | "concurrency" | "cache">("progress");
const { draft, dirty, validQuota, valid, receive, changes, lastRead } = useIndexDraft(state);
const changedFlags = computed(() => state.value.flags & ~draft.flags);
const permitted = computed(() => lib.sources.some((s) => s.derive));
const format = (n: number) => n.toLocaleString(lib.en ? "en-US" : "zh-CN");
const storage = computed(() =>
  (state.value.bytes / 1048576).toLocaleString(lib.en ? "en-US" : "zh-CN", {
    maximumFractionDigits: 1,
  }),
);
const pages = computed(() => ({
  progress: t("处理进度", "Progress"),
  analysis: t("分析项目", "Analysis"),
  concurrency: t("并发设置", "Concurrency"),
  cache: t("缓存与维护", "Storage & tools"),
}));
const limits = computed(
  () =>
    [
      {
        key: "concurrency",
        icon: Cpu,
        name: t("媒体分析与索引", "Media analysis and indexing"),
        hint: t(
          "隐私检查、缩略图、分类和文字识别共用此并发上限。",
          "Privacy checks, thumbnails, classification and OCR share this limit.",
        ),
      },
      {
        key: "scanConcurrency",
        icon: FolderCog,
        name: t("目录扫描", "Folder scanning"),
        hint: t(
          "下一轮起同时扫描的目录数。每个目录仍按页顺序读取。",
          "Applies next scan. Each folder is read one page at a time.",
        ),
      },
    ] as const,
);
const options = computed(() => [
  {
    bit: 16,
    icon: Camera,
    name: t("拍摄信息", "Camera details"),
    hint: t("相机、镜头和拍摄时间", "Camera, lens and capture time"),
  },
  {
    bit: 32,
    icon: Layers,
    name: t("相似照片", "Similar photos"),
    hint: t("查找相似照片和连拍分组", "Find similar shots and bursts"),
  },
  {
    bit: 64,
    icon: ScanText,
    name: t("文字识别", "Text recognition"),
    hint: t("在本机识别中文和英文", "Read Chinese and English offline"),
  },
  {
    bit: 2,
    icon: Mountain,
    name: t("场景", "Scenes"),
    hint: t(
      "分析色彩与光线，启用中文搜图后可识别多种场景",
      "Analyze colors and light. Enable Chinese CLIP for multiple scene labels.",
    ),
  },
  {
    bit: 4,
    icon: MapPin,
    name: t("地点", "Places"),
    hint: t("读取照片中的 GPS 坐标", "Read photo GPS coordinates"),
  },
  {
    bit: 8,
    icon: ScanFace,
    name: t("人物", "People"),
    hint: t("在本机保存人脸特征", "Store face descriptors locally"),
  },
]);
const readTime = computed(() =>
  new Intl.DateTimeFormat(lib.en ? "en-US" : "zh-CN", {
    timeZone: lib.zone,
    timeStyle: "medium",
  }).format(lastRead.value),
);
const stages = computed(() => {
  const enabled = (mask: number) =>
    options.value
      .filter((option) => option.bit & state.value.flags & mask)
      .map((option) => option.name)
      .join(" · ");
  const labels = {
    privacy: { icon: ShieldCheck, name: t("隐私检查", "Privacy checks") },
    thumbs: { icon: Images, name: t("缩略图", "Thumbnails") },
    classified: { icon: ScanFace, name: enabled(14) },
    details: { icon: Camera, name: enabled(48) },
    semantic: { icon: ScanSearch, name: t("中文搜图", "Chinese image search") },
    ocr: { icon: ScanText, name: t("文字识别", "Text recognition") },
  };
  return indexStages(state.value).map((stage) => ({ ...stage, ...labels[stage.key] }));
});
const metrics = computed(() => pipelineStats(state.value));
const status = computed(() => {
  const s = state.value;
  if (s.paused) return t("后台分析已暂停", "Background analysis paused");
  if (!permitted.value) return t("需要目录授权", "Folder access needed");
  if (s.pending && metrics.value?.blocked)
    return t("等待系统释放资源", "Waiting for system resources");
  if (s.pending) return t("后台分析已开启", "Background analysis enabled");
  if (s.failed) return t("部分项目处理失败", "Some items failed");
  return t("暂无待处理项目", "No items pending");
});
const hint = computed(() => {
  if (state.value.paused)
    return t(
      "进度已保留，目录扫描和手动浏览仍可用。",
      "Progress is saved. Folder scans and browsing continue.",
    );
  if (!permitted.value)
    return t(
      "请为至少一个目录允许后台处理。",
      "Allow background processing for at least one folder.",
    );
  return t(
    "仅处理已授权的目录，关闭相册后继续。",
    "Authorized folders keep processing after you close Photos.",
  );
});

// 暂停单独提交。轮询只更新服务器状态，不能覆盖本地编辑或迟到覆盖一次写入。
let generation = 0;
let reading = false;
const readFailed = ref(false);
async function sync() {
  if (!isOpen.value || saving.value || reading) return;
  const id = ++generation;
  reading = true;
  try {
    const data = parseIndexSettings(await request("/settings"));
    if (id !== generation) return;
    receive(data, !ready.value);
    ready.value = true;
    if (readFailed.value) error.value = "";
    readFailed.value = false;
  } catch {
    if (id === generation && isOpen.value) {
      readFailed.value = true;
      error.value = t("无法读取最新进度，正在重试。", "Unable to update progress. Retrying.");
    }
  } finally {
    if (id === generation) reading = false;
  }
}
function open() {
  if (isOpen.value) return;
  isOpen.value = true;
  page.value = "progress";
  ready.value = readFailed.value = false;
  error.value = "";
  panel.value?.showModal();
  void sync();
}
function close() {
  if (!saving.value) panel.value?.close();
}
async function update(pauseOnly: boolean) {
  if (saving.value || !ready.value || (!pauseOnly && (!valid.value || !dirty.value))) return;
  generation++;
  reading = readFailed.value = false;
  saving.value = true;
  error.value = "";
  try {
    receive(parseIndexSettings(await request("/settings", "POST", changes(pauseOnly))));
    if (!pauseOnly) {
      panel.value?.close();
      emit("changed");
    }
  } catch {
    error.value = t(
      "操作失败，请检查连接后重试。",
      "Action failed. Check your connection and retry.",
    );
  } finally {
    saving.value = false;
  }
}
defineExpose({ open, sync, isOpen });
</script>

<template>
  <dialog
    ref="panel"
    class="index-panel"
    aria-labelledby="index-heading"
    @cancel="saving && $event.preventDefault()"
    @close="isOpen = false"
  >
    <div class="index-head">
      <h2 id="index-heading">
        <Database :size="19" />{{ t("后台索引与缓存", "Background indexing and cache") }}
      </h2>
      <button :aria-label="t('关闭', 'Close')" :disabled="saving" @click="close"><X /></button>
    </div>
    <template v-if="ready">
      <div
        class="status"
        :class="{ paused: state.paused, attention: !permitted || (!state.pending && state.failed) }"
      >
        <component
          :is="
            state.paused
              ? CirclePause
              : !permitted || (!state.pending && state.failed)
                ? CircleAlert
                : state.pending
                  ? Activity
                  : CircleCheck
          "
          :size="25"
        />
        <div role="status">
          <strong>{{ status }}</strong
          ><small>{{ hint }}</small>
        </div>
        <button :class="{ primary: state.paused }" :disabled="saving" @click="update(true)">
          <Play v-if="state.paused" /><Pause v-else />{{
            state.paused ? t("恢复分析", "Resume analysis") : t("暂停分析", "Pause analysis")
          }}
        </button>
      </div>
      <div class="sections" role="group" :aria-label="t('后台设置', 'Background settings')">
        <button
          v-for="(name, key) in pages"
          :key="key"
          :aria-pressed="key === page"
          @click="
            page = key;
            body?.scrollTo(0, 0);
          "
        >
          {{ name }}
        </button>
      </div>
      <div ref="body" class="index-body" tabindex="0">
        <template v-if="page === 'progress'">
          <dl class="counters">
            <div>
              <dt>{{ t("已授权媒体", "Eligible items") }}</dt>
              <dd>{{ format(state.total) }}</dd>
            </div>
            <div>
              <dt>{{ t("未完成媒体", "Unfinished items") }}</dt>
              <dd>{{ format(state.pending) }}</dd>
            </div>
            <div>
              <dt>{{ t("等待重试", "Awaiting retry") }}</dt>
              <dd>{{ format(state.waiting) }}</dd>
            </div>
            <div>
              <dt>{{ t("失败", "Failed") }}</dt>
              <dd :class="{ danger: state.failed }">{{ format(state.failed) }}</dd>
            </div>
          </dl>
          <small>{{
            t(
              "未完成数包含处理中和等待重试的媒体。生成缩略图后，若还有其他分析任务，该项仍计入未完成数。",
              "Unfinished items include work in progress and retries. Items still needing analysis count even after their thumbnails are ready.",
            )
          }}</small>
          <div class="stages">
            <template v-for="stage in stages" :key="stage.key">
              <div class="row"><component :is="stage.icon" :size="16" />{{ stage.name }}</div>
              <progress :aria-label="stage.name" :max="stage.total || 1" :value="stage.done" />
              <span>{{ format(stage.done) }} / {{ format(stage.total) }}</span>
            </template>
          </div>
          <small v-if="state.privacyTotal">{{
            t(
              "通过隐私检查后，媒体才计入后续步骤的总数。视频只生成缩略图。",
              "Later totals grow as items pass privacy checks. Videos only need thumbnails after that.",
            )
          }}</small>
          <details v-if="metrics" class="diagnostics">
            <summary>{{ t("本次运行统计", "Current session statistics") }}</summary>
            <p>
              {{ t("系统暂停次数", "System pauses") }} {{ format(metrics.pauses) }} ·
              {{ format(metrics.seconds) }} {{ t("秒", "s") }}
            </p>
            <table>
              <thead>
                <tr>
                  <th scope="col">{{ t("阶段", "Stage") }}</th>
                  <th scope="col">{{ t("平均耗时", "Mean time") }}</th>
                  <th scope="col">{{ t("提交 / 取消", "Commits / cancels") }}</th>
                  <th scope="col">{{ t("模型启动 / 复用", "Starts / reuses") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="stage in stages" :key="stage.key">
                  <th scope="row">{{ stage.name }}</th>
                  <td>
                    {{
                      metrics.stage[stage.key].attempts
                        ? format(metrics.stage[stage.key].averageMs) + " ms"
                        : "—"
                    }}
                  </td>
                  <td>
                    {{ format(metrics.stage[stage.key].committed) }} /
                    {{ format(metrics.stage[stage.key].cancelled) }}
                  </td>
                  <td>
                    {{ format(metrics.stage[stage.key].starts) }} /
                    {{ format(metrics.stage[stage.key].reused) }}
                  </td>
                </tr>
              </tbody>
            </table>
            <small>{{
              t(
                "平均耗时包含中断的尝试。重启服务后统计清零，已保存进度不受影响。",
                "Averages include interrupted attempts. Restarting resets statistics and keeps saved progress.",
              )
            }}</small>
          </details>
          <div class="shortcuts">
            <button
              v-if="!permitted"
              class="link"
              :disabled="saving || dirty"
              @click="
                close();
                emit('navigate', 'folders');
              "
            >
              {{ t("管理目录", "Manage folders") }}
            </button>
            <button
              v-if="state.privacyReview"
              class="link"
              :disabled="saving || dirty"
              @click="
                close();
                emit('review');
              "
            >
              {{ t("待复核", "To review") }} · {{ format(state.privacyReview) }}
            </button>
            <button
              v-if="state.failed || state.waiting"
              class="link"
              :disabled="saving || dirty"
              @click="
                close();
                emit('failed');
              "
            >
              {{ t("查看失败项目", "Review errors") }}
            </button>
            <label v-if="state.failed || state.waiting || draft.retry"
              ><input v-model="draft.retry" type="checkbox" :disabled="saving" />{{
                t("保存后重试", "Retry on save")
              }}</label
            >
          </div>
        </template>
        <template v-else-if="page === 'analysis'">
          <div class="checks">
            <label v-for="option in options" :key="option.bit">
              <component :is="option.icon" :size="18" />
              <span
                ><strong>{{ option.name }}</strong
                ><small>{{ option.hint }}</small></span
              >
              <input
                type="checkbox"
                :disabled="saving"
                :checked="!!(draft.flags & option.bit)"
                @change="draft.flags ^= option.bit"
              />
            </label>
          </div>
          <div class="shortcuts">
            <button
              class="link"
              :disabled="saving || dirty"
              @click="
                close();
                emit('navigate', 'analysis');
              "
            >
              <ScanSearch />{{ t("仅在当前窗口分析一次", "Analyze once in this window") }}
            </button>
            <button
              class="link danger"
              :disabled="saving || dirty"
              @click="
                close();
                emit('navigate', 'clear');
              "
            >
              <Trash2 />{{ t("清除分类数据", "Clear analysis") }}
            </button>
          </div>
        </template>
        <template v-else-if="page === 'concurrency'">
          <label v-for="limit in limits" :key="limit.key" class="limit parallel">
            <component :is="limit.icon" :size="18" />
            <span>
              <strong :id="limit.key">{{ limit.name }}</strong>
              <small :id="limit.key + '-hint'">{{ limit.hint }}</small>
            </span>
            <select
              v-model.number="draft[limit.key]"
              :aria-labelledby="limit.key"
              :aria-describedby="limit.key + '-hint'"
              :disabled="saving"
            >
              <option v-for="n in concurrencyOptions" :key="n" :value="n">{{ format(n) }}</option>
            </select>
          </label>
          <small>{{
            t(
              "提高并发数会占用更多 CPU 和内存。系统按负载调度，所有账号合计最多同时处理 4 项媒体。",
              "Higher limits use more CPU and memory. Depending on system load, Photos processes up to 4 items at once across all accounts.",
            )
          }}</small>
        </template>
        <template v-else>
          <div class="stage">
            <div class="row">
              <HardDrive :size="17" />{{ t("已用缓存", "Cache used")
              }}<span>{{ storage }} / {{ format(state.quota) }} MiB</span>
            </div>
            <progress
              :aria-label="t('已用缓存', 'Cache used')"
              :max="state.quota * 1048576"
              :value="state.bytes"
            />
            <small>{{ t("已缓存缩略图", "Cached thumbnails") }} · {{ format(state.cached) }}</small>
          </div>
          <label class="limit">
            <span
              >{{ t("缓存上限", "Cache limit")
              }}<small>{{
                t("可设置 16 至 65,536 MiB", "Set between 16 and 65,536 MiB")
              }}</small></span
            >
            <input
              type="number"
              required
              min="16"
              max="65536"
              step="1"
              :aria-label="t('缓存上限 (MiB)', 'Cache limit (MiB)')"
              :aria-invalid="!validQuota"
              v-model.number="draft.quota"
              :disabled="saving"
            />
            MiB
          </label>
          <label class="reset"
            ><RefreshCw :size="17" /><span
              >{{ t("重建缓存", "Rebuild cache") }}
              <small>{{
                t(
                  "保存后清空缓存并重试失败项目，保留原件和相册。",
                  "On save, clear the cache and retry failures. Originals and albums are kept.",
                )
              }}</small> </span
            ><input v-model="draft.reset" type="checkbox" :disabled="saving"
          /></label>
          <div class="shortcuts">
            <button
              :disabled="saving || dirty"
              @click="
                close();
                emit('navigate', 'folders');
              "
            >
              <FolderCog />{{ t("相册目录", "Photo folders") }}
            </button>
            <Backup @changed="emit('changed')" />
          </div>
        </template>
      </div>
    </template>
    <div v-else class="index-body" role="status">
      {{ t("正在读取后台设置…", "Loading settings…") }}
    </div>
    <p v-if="error" class="feedback danger" role="alert">{{ error }}</p>
    <p v-else-if="ready && !valid" class="feedback danger" role="alert">
      {{
        !validQuota
          ? t(
              "请在缓存与维护中输入 16 至 65,536 的整数。",
              "Enter a whole number from 16 to 65,536 in Storage & tools.",
            )
          : t("请在并发设置中选择 1 至 4。", "Choose a limit from 1 to 4 in Concurrency.")
      }}
    </p>
    <div v-else-if="ready && (changedFlags || draft.reset)" class="feedback" role="status">
      <p v-if="changedFlags">
        {{
          t(
            "保存将删除已关闭分类的分组和特征。暂停分析可保留结果。",
            "Saving removes disabled groups and features. Pause analysis to keep results.",
          )
        }}
      </p>
      <p v-if="draft.reset">
        {{ t("保存后将清空并重建缓存。", "Saving will clear and rebuild the cache.") }}
      </p>
    </div>
    <footer>
      <small v-if="ready && dirty">{{ t("有未保存的更改", "Unsaved changes") }}</small>
      <small v-else-if="ready && page === 'progress'">
        {{ t("上次读取进度", "Last progress check") }} · {{ readTime }}
      </small>
      <button :disabled="saving" @click="close">
        {{ ready && dirty ? t("取消", "Cancel") : t("关闭", "Close") }}
      </button>
      <button
        v-if="ready && (page !== 'progress' || dirty)"
        class="primary"
        :disabled="!valid || !dirty || saving"
        @click="update(false)"
      >
        {{ t("保存设置", "Save settings") }}
      </button>
    </footer>
  </dialog>
</template>

<style scoped>
.index-panel[open] {
  --edge: 22px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  width: min(700px, calc(100vw - 24px));
  height: min(570px, calc(100dvh - 24px));
  max-width: none;
  max-height: none;
  font-variant-numeric: tabular-nums;
}
.index-head,
h2,
.status,
.sections,
.row,
label,
.shortcuts {
  display: flex;
  align-items: center;
  gap: 9px;
}
.index-head,
footer {
  padding: 12px var(--edge);
  margin: 0;
  flex: none;
}
.index-head {
  padding-right: 14px;
  justify-content: space-between;
}
.index-head svg,
.checks svg,
.parallel svg,
.row svg,
.reset svg {
  color: var(--accent);
  flex: none;
}
.index-head button svg {
  color: var(--text);
}
.status {
  background: var(--accent-subtle);
  margin: 0 var(--edge);
  border-radius: 7px;
  padding: 14px 16px;
  gap: 12px;
}
.status > svg {
  color: var(--accent);
  flex: none;
}
.status.paused,
.status.attention {
  background: var(--warning-soft);
}
.status.paused > svg,
.status.attention > svg {
  color: var(--warning);
}
.status strong {
  font-size: 16px;
  white-space: normal;
}
.status small {
  margin-top: 2px;
  color: var(--text);
}
.status button {
  margin-left: auto;
  flex: none;
  font-weight: 600;
  min-width: 112px;
  min-height: 38px;
}
.status button:not(.primary) {
  color: var(--accent-text);
  border-color: var(--accent-border);
  background: var(--surface-elevated);
}
.status button:not(.primary):hover {
  background: var(--control-hover);
}
.sections {
  padding-inline: var(--edge);
  border-bottom: 1px solid var(--border);
  gap: 20px;
  margin-top: 6px;
  overflow-x: auto;
  flex: none;
}
.sections button {
  position: relative;
  min-height: 43px;
  border: none;
  background: transparent;
  color: var(--text-muted);
  padding-inline: 4px;
}
.sections button[aria-pressed="true"] {
  color: var(--accent);
  font-weight: 600;
}
.sections button[aria-pressed="true"]::after {
  content: "";
  position: absolute;
  bottom: 0;
  inset-inline: 0;
  height: 3px;
  border-radius: 3px;
  background: var(--accent);
}
.sections button:focus-visible,
.index-body:focus-visible {
  outline-offset: -2px;
}
.index-body {
  flex: 1;
  overflow: auto;
  padding: 18px var(--edge) 12px;
  min-height: 0;
}
.counters {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  margin: 0 0 8px;
  gap: 8px;
}
.counters div {
  padding: 0 14px;
  border-left: 1px solid var(--border);
}
.counters div:first-child {
  padding-left: 0;
  border: 0;
}
dt {
  font-size: 13px;
  color: var(--text-muted);
}
dd {
  margin: 1px 0 0;
  font-weight: 600;
  font-size: 20px;
  line-height: 1.3;
  color: var(--text-strong);
}
.stages {
  display: grid;
  grid-template-columns: minmax(0, max-content) minmax(60px, 1fr) max-content;
  align-items: center;
  gap: 9px 16px;
  margin-block: 14px;
}
.stages span {
  text-align: right;
  font-size: 13px;
  color: var(--text-muted);
}
.stage {
  margin-bottom: 15px;
  display: grid;
  gap: 7px;
}
.row {
  font-weight: 500;
}
.row span {
  font-size: 13px;
  margin-left: auto;
  color: var(--text-muted);
  font-weight: 400;
}
progress {
  display: block;
  appearance: none;
  border: 0;
  height: 6px;
  background: var(--control-active);
  border-radius: 4px;
  overflow: hidden;
}
progress::-webkit-progress-bar {
  background: transparent;
}
progress::-webkit-progress-value {
  background: var(--accent);
  border-radius: 4px;
}
progress::-moz-progress-bar {
  background: var(--accent);
}
.shortcuts {
  flex-wrap: wrap;
  gap: 6px 16px;
  margin-top: 10px;
}
.shortcuts .link {
  background: transparent;
}
.shortcuts .link:hover:not(:disabled) {
  text-decoration: underline;
}
.checks {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
label {
  cursor: pointer;
}
.checks label,
.reset,
.limit {
  padding: 13px;
  border: 1px solid var(--border);
  border-radius: 6px;
  gap: 12px;
}
.checks label:hover,
.reset:hover {
  background: var(--control-hover);
}
label span {
  flex: 1;
}
input[type="checkbox"] {
  width: 18px;
  height: 18px;
  flex: none;
  margin: 0;
  accent-color: var(--accent);
  cursor: pointer;
}
.limit {
  cursor: default;
  margin-bottom: 10px;
}
.parallel strong {
  white-space: normal;
}
.parallel select {
  width: 72px;
  flex: none;
  font-variant-numeric: tabular-nums;
}
.parallel select:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.limit input {
  width: 98px;
}
.limit input[aria-invalid="true"] {
  border-color: var(--danger);
}
.feedback {
  padding: 8px var(--edge);
  background: var(--warning-soft);
  font-size: 13px;
  max-height: 20vh;
  overflow: auto;
}
.feedback p {
  color: var(--text);
}
.feedback.danger {
  background: var(--danger-soft);
}
footer {
  background: var(--surface-subtle);
  border-top: 1px solid var(--border);
}
footer small {
  margin-right: auto;
}
footer button {
  min-width: 90px;
}
@media (max-width: 600px) {
  .index-panel[open] {
    --edge: 14px;
  }
  .checks {
    grid-template-columns: 1fr;
  }
  .sections {
    gap: 10px;
  }
  .status {
    padding: 10px;
    gap: 8px;
  }
  .status strong {
    font-size: 14px;
  }
  .status small {
    display: none;
  }
  .status button {
    min-width: 0;
  }
  .counters div {
    padding: 0 8px;
  }
}
@media (max-height: 500px) {
  .index-head,
  footer {
    padding-block: 6px;
  }
  .status {
    padding-block: 8px;
  }
  .status small {
    display: none;
  }
  .sections {
    margin-top: 0;
  }
  .sections button {
    min-height: 36px;
  }
  .index-body {
    padding-block: 12px;
  }
  .parallel {
    padding-block: 8px;
    margin-bottom: 8px;
  }
}
@media (max-width: 430px) {
  .status {
    flex-wrap: wrap;
  }
  .status div {
    flex: 1;
  }
  .status button {
    white-space: normal;
    max-width: 44%;
  }
  .sections {
    gap: 4px;
    padding-inline: 10px;
  }
  .sections button {
    font-size: 13px;
  }
  .counters {
    gap: 3px;
  }
  .counters div {
    padding: 0 4px;
  }
  dd {
    font-size: 17px;
  }
  .row span {
    font-size: 12px;
  }
  footer button {
    min-width: 0;
  }
}
@media (max-height: 350px) {
  .index-panel[open] {
    overflow: auto;
  }
  .index-body {
    flex: none;
    overflow: visible;
  }
}
.diagnostics {
  margin-block: 12px;
  overflow-x: auto;
}
.diagnostics summary {
  cursor: pointer;
  font-weight: 600;
}
.diagnostics table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
.diagnostics th,
.diagnostics td {
  padding: 6px;
  text-align: end;
  border-bottom: 1px solid var(--border);
}
.diagnostics th:first-child {
  text-align: start;
}
.diagnostics p {
  color: var(--text-muted);
}
</style>
