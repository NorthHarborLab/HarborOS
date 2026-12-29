<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref } from "vue";
import {
  Bell,
  ChevronLeft,
  ChevronRight,
  CircleCheck,
  CirclePause,
  Clock3,
  EyeOff,
  Image,
  LockKeyhole,
  ScanEye,
  Settings2,
  ShieldCheck,
  Video,
  X,
} from "lucide-vue-next";
import PrivacyDetection, { type DetectionOptions } from "./PrivacyDetection.vue";
import PrivacyPreview from "./PrivacyPreview.vue";
import VaultPanel from "./VaultPanel.vue";
import { feedback, request, useLibrary, video, type Asset } from "./library";
import type { Original } from "./vault";

defineProps<{ collapsed?: boolean }>();
const emit = defineEmits<{ changed: []; settings: [] }>();
const lib = useLibrary(),
  t = lib.t;
const format = computed(() => new Intl.NumberFormat(lib.en ? "en-US" : "zh-CN"));
const pageSize = 40;
type Category = "review" | "waiting" | "ignore" | "ordinary";
type Row = Original & { path: string; risk: number; video?: boolean };
interface Stats {
  review: number;
  waiting: number;
  ignore: number;
  blocked: number;
  ordinary: number;
}
interface Response extends Stats {
  options: DetectionOptions;
  items: Row[];
}
const stats = ref<Stats>({ review: 0, waiting: 0, ignore: 0, blocked: 0, ordinary: 0 });
const tab = ref<"review" | "settings" | "vault">("review"),
  category = ref<Category>("review");
const dialog = ref<HTMLDialogElement>(),
  active = ref(false),
  rows = ref<Row[]>([]),
  picked = ref<Row[]>([]);
const options = ref<DetectionOptions>({ flags: 0, threshold: 55, words: [] });
const busy = ref(false),
  loadFailed = ref(false),
  offset = ref(0),
  preview = ref<InstanceType<typeof PrivacyPreview>>(),
  focused = ref("");
const manual = ref(false);
const title = computed(() => t("隐私保护中心", "Privacy center"));
const tabs = computed(() => ({
  review: { label: t("隐私提醒", "Alerts"), icon: Bell },
  vault: { label: t("私密相册", "Private album"), icon: LockKeyhole },
  settings: { label: t("检测设置", "Detection"), icon: Settings2 },
}));
const icons = { review: ScanEye, waiting: Clock3, ignore: EyeOff, ordinary: CircleCheck };
const categories = computed(() => ({
  review: t("待复核", "Review"),
  waiting: t("待检查", "Pending"),
  ignore: t("已隔离", "Isolated"),
  ordinary: t("已放行", "Allowed"),
}));
const id = (r: Original) => r.source + r.key;
const keys = computed(() => picked.value.map(({ source, key }) => ({ source, key })));
const visible = computed(() => (manual.value ? picked.value : rows.value));
const current = computed(
  () => visible.value.find((item) => id(item) === focused.value) ?? visible.value[0],
);
function label(item: Row, index = visible.value.indexOf(item)) {
  const number = offset.value + index + 1;
  return (
    (item.video ? t("视频", "Video") : t("照片", "Photo")) + " " + String(number).padStart(2, "0")
  );
}
function step(event: KeyboardEvent, index: number) {
  const next = visible.value[index];
  if (!next || !(event.target instanceof HTMLElement)) return;
  const focus = event.target.matches("input") ? "input" : "button";
  focused.value = id(next);
  const entries = event.currentTarget as HTMLElement;
  entries.children[index]?.querySelector<HTMLElement>(focus)?.focus();
}
function reasons(risk: number) {
  if (manual.value) return t("手动选择", "Selected manually");
  if (category.value === "waiting") return t("等待检测", "Awaiting scan");
  if (!risk && category.value !== "review") return categories.value[category.value];
  const labels = [
    t("疑似裸露", "Possible nudity"),
    t("证件", "Identity document"),
    t("银行卡", "Payment card"),
    t("敏感文字", "Sensitive text"),
    t("自定义关键词", "Keyword"),
  ];
  return labels.filter((_, i) => risk & (1 << i)).join(" · ") || t("人工复核", "Manual review");
}
let generation = 0;
function close() {
  generation++;
  preview.value?.hide();
  active.value = false;
  rows.value = picked.value = [];
  focused.value = "";
  loadFailed.value = false;
  options.value.words = [];
  busy.value = false;
  dialog.value?.close();
}
function changeTab(next: typeof tab.value) {
  if (next === tab.value && !manual.value) return;
  tab.value = next;
  loadFailed.value = false;
  if (next === "review") page("review");
}
async function load(body: Record<string, unknown> = {}) {
  preview.value?.hide();
  const revision = ++generation;
  loadFailed.value = false;
  busy.value = true;
  const pos = body.items || body.options ? 0 : offset.value;
  try {
    const value: Response = JSON.parse(
      await request("/privacy", "POST", { tab: category.value, offset: pos, ...body }),
    );
    if (revision !== generation) return;
    stats.value = {
      review: value.review,
      waiting: value.waiting,
      ignore: value.ignore,
      blocked: value.blocked,
      ordinary: value.ordinary,
    };
    rows.value = value.items;
    options.value = value.options;
    if (body.items || body.options) {
      focused.value = "";
      offset.value = pos;
      picked.value = [];
      manual.value = false;
      tab.value = "review";
      emit("changed");
    }
  } catch {
    if (revision === generation) {
      loadFailed.value = true;
      void feedback.tip.error(
        t(
          "无法复核，请刷新并检查目录授权。",
          "Review unavailable. Refresh and check folder access.",
        ),
      );
    }
  } finally {
    if (revision === generation) busy.value = false;
  }
}
function open(items: Asset[] = []) {
  category.value = "review";
  tab.value = "review";
  manual.value = !!items.length;
  offset.value = 0;
  picked.value = items.map((item) => ({
    source: item.source,
    key: item.key,
    path: item.path,
    video: video(item),
    risk: 0,
  }));
  active.value = true;
  void nextTick(() => {
    if (active.value) dialog.value?.showModal();
  });
  void load();
}
async function check() {
  const settings = lib.settings;
  const { paused, ...counts }: Stats & { paused: boolean } = JSON.parse(
    await request("/privacy", "POST", {}),
  );
  // 复用已有的提醒轮询，晚到的状态不能覆盖刚刚保存的设置。
  if (settings === lib.settings) settings.paused = paused;
  const changed = (Object.keys(stats.value) as (keyof Stats)[]).some(
    (key) => counts[key] !== stats.value[key],
  );
  stats.value = counts;
  if (
    changed &&
    active.value &&
    tab.value === "review" &&
    !picked.value.length &&
    !busy.value &&
    !preview.value?.active
  )
    void load();
  return changed;
}
function page(group: Category, pos = 0) {
  rows.value = [];
  focused.value = "";
  picked.value = [];
  manual.value = false;
  offset.value = pos;
  category.value = group;
  void load();
}
function decide(decision: string) {
  const items = keys.value;
  void load({ decision, items });
}
function sealed(item: Original) {
  picked.value = picked.value.filter((i) => id(i) !== id(item));
  rows.value = rows.value.filter((i) => id(i) !== id(item));
}
function hidden() {
  if (document.hidden && active.value) close();
}
document.addEventListener("visibilitychange", hidden);
onBeforeUnmount(() => {
  document.removeEventListener("visibilitychange", hidden);
  close();
});
defineExpose({ open, check });
</script>
<template>
  <button
    type="button"
    class="gate sidebar-tool-btn"
    :aria-label="title"
    :title="title"
    @click="open()"
  >
    <ShieldCheck /><span v-if="!collapsed" class="sidebar-tool-label">{{ title }}</span
    ><span v-if="stats.review" class="gate-badge" aria-hidden="true">{{
      stats.review > 99 ? "99+" : stats.review
    }}</span>
  </button>
  <Teleport to="body">
    <dialog
      ref="dialog"
      class="privacy"
      :aria-label="title"
      @cancel.prevent="preview?.active ? preview.hide() : close()"
      @close="close"
    >
      <template v-if="active">
        <header>
          <h2><ShieldCheck /> {{ title }}</h2>
          <nav :aria-label="title">
            <button
              v-for="(entry, key) in tabs"
              :key="key"
              :aria-pressed="tab === key"
              :disabled="busy"
              @click="changeTab(key)"
            >
              <component :is="entry.icon" />{{ entry.label }}
            </button>
          </nav>
          <button :aria-label="t('关闭', 'Close')" @click="close"><X /></button>
        </header>
        <div :key="tab" class="content">
          <div v-if="tab !== 'vault' && lib.settings.paused" class="context-row">
            <CirclePause />
            <span
              ><strong>{{ t("后台分析已暂停", "Background analysis paused") }}</strong>
              <small>{{
                t("隐私检查将在恢复后继续。", "Privacy checks will continue when resumed.")
              }}</small>
            </span>
            <button
              @click="
                close();
                emit('settings');
              "
            >
              {{ t("后台设置", "Background settings") }}
            </button>
          </div>
          <VaultPanel
            v-if="tab === 'vault'"
            :items="keys"
            @sealed="sealed"
            @changed="emit('changed')"
          />
          <PrivacyDetection
            v-else-if="tab === 'settings'"
            :options="options"
            :busy="busy"
            @save="load({ options: $event })"
          />
          <template v-else>
            <div
              v-if="!manual"
              class="counts"
              role="group"
              :aria-label="t('按状态查看', 'View by status')"
            >
              <button
                v-for="(name, c) in categories"
                :key="c"
                :aria-pressed="category === c"
                :disabled="busy"
                @click="page(c)"
              >
                <component :is="icons[c]" />{{ name }}<strong>{{ format.format(stats[c]) }}</strong>
              </button>
            </div>
            <small v-if="stats.blocked && !manual">
              {{ format.format(stats.blocked) }}
              {{
                t(
                  "项受阻，请检查后台媒体读取权限和文件格式，再保存检测设置重试。",
                  "blocked. Check media permissions and formats, then save detection settings to retry.",
                )
              }}
            </small>
            <div v-if="!manual && !busy && !loadFailed && !(options.flags & 3)" class="context-row">
              <span>{{
                t(
                  "自动检测已关闭。也可以在照片中选择项目手动加密。",
                  "Detection is off. You can still select photos to encrypt manually.",
                )
              }}</span>
              <button @click="changeTab('settings')">
                {{ t("设置检测", "Set up detection") }}
              </button>
            </div>
            <div v-if="current" class="workspace">
              <div class="queue">
                <div class="queue-header">
                  <strong v-if="manual"
                    >{{ t("手动选择", "Selected manually") }} ·
                    {{ format.format(picked.length) }}</strong
                  >
                  <button
                    v-else
                    :disabled="busy"
                    @click="picked = picked.length === rows.length ? [] : [...rows]"
                  >
                    {{
                      picked.length === rows.length
                        ? t("取消全选", "Clear page")
                        : t("全选本页", "Select page")
                    }}
                  </button>
                  <div v-if="!manual && (offset || stats[category] > pageSize)" class="pages">
                    <button
                      :aria-label="t('上一页', 'Previous')"
                      :disabled="busy || !offset"
                      @click="page(category, offset - pageSize)"
                    >
                      <ChevronLeft />
                    </button>
                    <small
                      >{{ offset / pageSize + 1 }} /
                      {{ Math.ceil(stats[category] / pageSize) }}</small
                    >
                    <button
                      :aria-label="t('下一页', 'Next')"
                      :disabled="busy || stats[category] <= offset + pageSize"
                      @click="page(category, offset + pageSize)"
                    >
                      <ChevronRight />
                    </button>
                  </div>
                  <small v-else-if="!manual">{{
                    picked.length
                      ? t("已选", "Selected") + " " + picked.length
                      : t("共 " + rows.length + " 项", "Total " + rows.length)
                  }}</small>
                </div>
                <div
                  class="entries"
                  role="group"
                  :aria-label="
                    t('使用上下方向键切换项目', 'Use up and down arrows to switch items')
                  "
                  @keydown.up.prevent="step($event, visible.indexOf(current) - 1)"
                  @keydown.down.prevent="step($event, visible.indexOf(current) + 1)"
                >
                  <div
                    v-for="(item, i) in visible"
                    :key="id(item)"
                    class="entry"
                    :class="{ current: current === item }"
                  >
                    <input
                      v-if="!manual"
                      v-model="picked"
                      type="checkbox"
                      :disabled="busy"
                      :tabindex="current === item ? 0 : -1"
                      :value="item"
                      :aria-label="t('选择', 'Select') + ' ' + label(item, i)"
                      @change="focused = id(item)"
                    />
                    <button
                      :aria-pressed="current === item"
                      :tabindex="current === item ? 0 : -1"
                      :disabled="busy"
                      @click="focused = id(item)"
                    >
                      <Video v-if="item.video" /><Image v-else />
                      <span
                        >{{ label(item, i) }}<small>{{ reasons(item.risk) }}</small></span
                      >
                    </button>
                  </div>
                </div>
              </div>
              <PrivacyPreview
                ref="preview"
                :key="id(current)"
                :item="current"
                :label="label(current)"
                :disabled="busy"
              />
            </div>
            <div v-else class="no-items">
              <component :is="icons[category]" />
              <strong>{{
                busy ? t("正在读取…", "Loading…") : t("此页暂无项目", "No items on this page")
              }}</strong>
              <button v-if="loadFailed && !busy" @click="load()">
                {{ t("重试", "Retry") }}
              </button>
              <button v-else-if="offset && !busy" @click="page(category)">
                {{ t("返回首页", "First page") }}
              </button>
            </div>
            <div v-if="picked.length" class="decisions">
              <small>{{
                manual
                  ? t("隔离仅隐藏项目并暂停共享。", "Isolation hides items and suspends sharing.")
                  : t(
                      "隔离仅隐藏项目并暂停共享。放行会恢复普通可见性和仍有效的分享。",
                      "Isolation hides items and suspends sharing. Allow restores access and active shares.",
                    )
              }}</small>
              <div>
                <button v-if="!manual" :disabled="busy" @click="decide('reset')">
                  {{ t("重新检测", "Rescan") }}
                </button>
                <button v-if="!manual" :disabled="busy" @click="decide('ordinary')">
                  {{ category === "review" ? t("误判，放行", "Allow") : t("放行", "Allow") }}
                </button>
                <button :disabled="busy || picked.length > 100" @click="decide('ignore')">
                  {{ t("隔离并忽略", "Isolate and dismiss") }}
                </button>
                <button class="primary" :disabled="busy" @click="changeTab('vault')">
                  <LockKeyhole />{{ t("加密保存", "Encrypt") }} · {{ picked.length }}
                </button>
              </div>
            </div>
          </template>
        </div>
      </template>
    </dialog>
  </Teleport>
</template>
<style scoped>
.gate {
  position: relative;
}
.gate-badge {
  background: var(--accent);
  color: var(--on-accent);
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
  line-height: 1.2;
}
.sidebar-tools.is-collapsed .gate-badge {
  position: absolute;
  right: 2px;
  top: 2px;
  padding: 1px 4px;
}
.privacy {
  --inset: 20px;
  --space: 14px;
  width: min(816px, calc(100vw - 24px));
  height: min(628px, calc(100dvh - 24px));
  max-width: none;
  max-height: none;
  font-variant-numeric: tabular-nums;
}
.privacy[open],
.content,
.queue {
  display: flex;
  flex-direction: column;
}
header,
h2,
nav,
.context-row,
.queue-header,
.pages,
.entry,
.decisions > div {
  display: flex;
  align-items: center;
}
header {
  flex: none;
  gap: var(--space);
  padding: 0 12px 0 var(--inset);
  border-bottom: 1px solid var(--border);
}
h2 {
  gap: 9px;
  margin-right: auto;
}
h2 svg {
  width: 21px;
  height: 21px;
  color: var(--accent);
}
button {
  font-size: 13px;
}
nav button,
.queue-header button,
.entry button {
  border: none;
  background: transparent;
}
nav button {
  position: relative;
  height: 56px;
  color: var(--text-muted);
  font-size: 14px;
  border-radius: 0;
}
nav button[aria-pressed="true"] {
  color: var(--accent);
  font-weight: 600;
}
nav button[aria-pressed="true"]::after {
  position: absolute;
  content: "";
  inset: auto 10px 0;
  height: 3px;
  border-radius: 2px;
  background: var(--accent);
}
nav button:focus-visible,
.queue button:focus-visible {
  outline-offset: -3px;
}
.content {
  padding: var(--space) var(--inset) var(--inset);
  gap: var(--space);
  flex: 1;
  min-height: 0;
  overflow: auto;
}
.content > * {
  flex-shrink: 0;
}
.counts {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 8px;
}
.counts button {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 1px 6px;
  padding: 9px 13px;
  text-align: left;
  color: var(--text-muted);
  background: var(--surface-muted);
  border-color: var(--border);
  border-radius: 7px;
}
.counts svg {
  width: 16px;
  height: 16px;
}
.counts strong {
  grid-column: 1/-1;
  font-size: 21px;
  line-height: 1.35;
}
.counts button[aria-pressed="true"] {
  background: var(--accent-subtle);
  color: var(--accent);
  border-color: var(--accent-border);
}
.counts button[aria-pressed="true"] strong {
  color: inherit;
}
.context-row {
  padding: 8px 12px;
  gap: 10px;
  border-radius: 6px;
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  font-size: 13px;
}
.context-row > span {
  flex: 1;
}
.context-row small {
  color: var(--text-muted);
}
.context-row button {
  color: var(--text);
}
.context-row svg {
  width: 18px;
  height: 18px;
  flex-shrink: 0;
  color: var(--text-muted);
}
.workspace {
  flex: 1 0 216px;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 40%) minmax(0, 1fr);
  grid-template-rows: minmax(0, 1fr);
  border: 1px solid var(--border);
  border-radius: 8px;
  overflow: hidden;
}
.queue {
  min-height: 0;
  border-right: 1px solid var(--border);
}
.queue-header {
  flex: none;
  justify-content: space-between;
  flex-wrap: wrap;
  min-height: 42px;
  padding: 4px 12px 4px 6px;
  border-bottom: 1px solid var(--border);
}
.queue-header button {
  color: var(--accent);
}
.pages {
  white-space: nowrap;
}
.pages button {
  color: var(--text);
}
.entries {
  padding: 5px;
  overflow: auto;
}
.entry {
  padding-inline: 10px 2px;
  gap: 4px;
  border-radius: 5px;
}
.entry:hover {
  background: var(--control-hover);
}
.entry.current {
  background: var(--accent-soft);
  box-shadow: inset 3px 0 var(--accent);
}
.entry input {
  flex: none;
  cursor: pointer;
  width: 17px;
  height: 17px;
  margin: 0 2px;
  accent-color: var(--accent);
}
.entry button {
  flex: 1;
  min-width: 0;
  gap: 10px;
  padding: 8px;
  font-weight: 600;
  text-align: left;
  white-space: normal;
  justify-content: flex-start;
}
.entry button:hover:not(:disabled) {
  background: transparent;
}
.entry svg {
  color: var(--text-muted);
}
.current svg {
  color: var(--accent);
}
.entry small {
  font-weight: 400;
}
.no-items {
  flex: 1;
  display: grid;
  place-content: center;
  justify-items: center;
  gap: 12px;
  min-height: 140px;
}
.no-items svg {
  width: 32px;
  height: 32px;
  color: var(--text-muted);
}
.decisions > div {
  justify-content: flex-end;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 8px;
}
@media (max-height: 520px), (max-width: 680px) {
  .privacy {
    --inset: 12px;
    --space: 8px;
  }
  h2 {
    font-size: 16px;
    gap: 5px;
  }
  nav button {
    height: 44px;
    padding-inline: 8px;
    font-size: 13px;
  }
  nav button svg {
    display: none;
  }
  .counts button {
    display: flex;
    justify-content: space-between;
    padding: 5px 6px;
  }
  .counts strong {
    font-size: 16px;
  }
  .counts button svg {
    display: none;
  }
  .workspace {
    flex-basis: 150px;
    grid-template-columns: minmax(0, 44%) minmax(0, 1fr);
  }
  .queue-header {
    min-height: 36px;
    padding: 0 4px;
  }
  .queue-header button,
  .decisions button {
    padding-inline: 6px;
  }
  .entry {
    padding-left: 5px;
  }
  .entry button {
    padding-block: 5px;
  }
  .context-row {
    padding: 4px 8px;
  }
  .context-row small {
    display: none;
  }
  .decisions > div {
    margin-top: 4px;
    gap: 5px;
  }
}
@media (max-width: 520px) {
  header {
    flex-wrap: wrap;
    padding-top: 6px;
    gap: 0;
  }
  nav {
    order: 1;
    width: 100%;
    justify-content: center;
  }
  .counts {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .workspace {
    flex-basis: 250px;
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: minmax(0, 1fr) minmax(0, 1fr);
  }
  .decisions > div {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .decisions button {
    white-space: normal;
    line-height: 1.2;
  }
  .queue {
    border-right: 0;
    border-bottom: 1px solid var(--border);
  }
}
</style>
