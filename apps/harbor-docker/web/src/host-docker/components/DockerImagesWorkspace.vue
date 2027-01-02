<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerImageItem,
  DesktopHostDockerOverview,
  DesktopHostDockerPruneTarget,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Funnel, Plus, RotateCcw, Search } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, shallowRef, watch } from "vue";
import type { HostDockerModuleApi } from "../api";
import { imageColumns, imageFields, type ImageRow } from "../definitions/columns";
import { errorMessage, formatBytes, formatDateTime } from "../helpers";
import { summarizeStorage } from "../overview";
import { localImage } from "../registry";
import { useSelection } from "../selection";
import GridColumns from "./GridColumns.vue";
const props = defineProps<{
  api: HostDockerModuleApi;
  overview?: DesktopHostDockerOverview;
  canManage: boolean;
  busy: boolean;
  hasRecentJob: boolean;
}>();
const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "open-pull": [reference?: string];
  "remove-image": [image: DesktopHostDockerImageItem];
  "open-prune": [target: DesktopHostDockerPruneTarget];
  "open-job-drawer": [];
  "open-registry": [];
  "refresh-storage": [];
}>();
const { selected, checked, partial, toggle, copyIds } = useSelection((message, kind) =>
  emit("notify", message, kind),
);
const fields = ref(Object.keys(imageFields));
const filter = ref("");
const search = ref("");
const detail = ref<ImageRow>();
const inventory = shallowRef<DesktopHostDockerImageItem[]>([]);
function createdLabel(value: string) {
  const age = Date.now() - Date.parse(value);
  if (!Number.isFinite(age) || age < 0) return formatDateTime(value);
  const units = [
    [365 * 24 * 60, t("年")],
    [30 * 24 * 60, t("个月")],
    [24 * 60, t("天")],
    [60, t("小时")],
    [1, t("分钟")],
  ] as const;
  for (const [minutes, label] of units) {
    const elapsed = Math.floor(age / (minutes * 60000));
    if (elapsed > 0) return elapsed + " " + label + t("前");
  }
  return t("刚刚");
}
const storage = computed(() => summarizeStorage(props.overview));
const matches = computed(() => {
  const kw = search.value.trim().toLowerCase();
  return inventory.value
    .filter((item) => {
      if (filter.value === "dangling" && !item.dangling) return false;
      if (filter.value === "used" && item.containersCount <= 0) return false;
      if (filter.value === "unused" && item.containersCount !== 0) return false;
      return (
        !kw ||
        [item.id, item.shortId, ...item.repoTags, ...item.repoDigests].some((value) =>
          value.toLowerCase().includes(kw),
        )
      );
    })
    .map((image) => localImage(image, kw));
});
const ids = computed(() => matches.value.map((row) => row.id));
const [ImageGrid, gridApi] = useVbenVxeGrid<ImageRow>({
  persistenceKey: "host-docker-library",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: imageColumns(fields.value, props.canManage),
    height: "100%",
    cellConfig: { height: 31, padding: false },
    rowConfig: { keyField: "id", isHover: true, isCurrent: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: { trigger: "cell", defaultSort: { field: "name", order: "asc" } },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => ({ result: matches.value, page: { total: matches.value.length } }),
      },
    },
  },
});
let request = 0;
async function refresh() {
  const id = ++request;
  try {
    const images = await props.api.images();
    if (id === request) inventory.value = images;
  } catch (error) {
    if (id !== request) return;
    inventory.value = [];
    emit("notify", errorMessage(error, t("读取本地映像列表失败")), "error");
  }
}
watch([search, filter, inventory], async () => {
  selected.value.clear();
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
});
watch([fields, () => props.canManage], () =>
  gridApi.setGridOptions({ columns: imageColumns(fields.value, props.canManage) }),
);
onMounted(refresh);
defineExpose({ refresh });
</script>
<template>
  <section class="hd-workspace hd-list" :aria-label="t('Docker 本地映像工作区')">
    <div class="hd-inline">
      <h2>{{ t("映像") }}</h2>
      <span class="hd-spacer" />
      <button v-if="hasRecentJob" class="hd-link" @click="emit('open-job-drawer')">
        {{ t("拉取日志") }}
      </button>
      <button v-if="canManage" class="button primary" :disabled="busy" @click="emit('open-pull')">
        <Plus :size="16" />{{ t("拉取映像") }}
      </button>
    </div>
    <div class="hd-tabs">
      <button
        aria-pressed="true"
        @click="
          refresh();
          emit('refresh-storage');
        "
      >
        {{ t("本地映像") }}</button
      ><button @click="emit('open-registry')">{{ t("镜像仓库") }}</button>
    </div>
    <div class="hd-inline space">
      <div>
        <progress
          v-if="storage.bytes && overview?.imagesSizeBytes != null"
          :max="storage.bytes"
          :value="overview.imagesSizeBytes"
          :aria-label="t('映像占比')"
        />
        {{ t("已占用") }} {{ formatBytes(overview?.imagesSizeBytes) }} {{ t("共") }}
        {{ inventory.length }} {{ t("个映像") }}
      </div>
      <button
        class="hd-link"
        :aria-label="t('刷新映像列表')"
        @click="
          refresh();
          emit('refresh-storage');
        "
      >
        <RotateCcw :size="16" />
      </button>
    </div>
    <div class="hd-tools">
      <label class="hd-search-form"
        ><Search :size="16" /><input
          v-model="search"
          type="search"
          :placeholder="t('按名称、标签或 ID 搜索')"
          :aria-label="t('搜索本地映像')"
      /></label>
      <label class="filter"
        ><Funnel :size="16" />
        <select v-model="filter" :aria-label="t('筛选映像')" :class="{ active: filter }">
          <option value="">{{ t("筛选") }}</option>
          <option value="used">{{ t("使用中") }}</option>
          <option value="unused">{{ t("未使用") }}</option>
          <option value="dangling">{{ t("悬空映像") }}</option>
        </select></label
      >
      <GridColumns v-model="fields" :options="imageFields" />
      <span class="hd-spacer" />
      <button
        v-if="canManage"
        class="hd-link"
        :disabled="busy"
        @click="emit('open-prune', 'images')"
      >
        {{ t("清理悬空映像") }}
      </button>
    </div>
    <div v-if="selected.size" class="hd-tools">
      <button class="hd-link" @click="copyIds">{{ t("复制所选 ID (") }}{{ selected.size }})</button
      ><button class="hd-link" @click="selected.clear()">{{ t("取消选择") }}</button>
    </div>
    <div class="hd-grid-box">
      <ImageGrid>
        <template #selectAll
          ><input
            type="checkbox"
            :aria-label="t('全选筛选结果')"
            :checked="checked(ids)"
            :indeterminate="partial(ids)"
            @change="toggle(ids)"
        /></template>
        <template #selection="{ row }"
          ><input
            type="checkbox"
            :aria-label="t('选择 ') + row.name"
            :checked="selected.has(row.id)"
            @change="toggle([row.id])"
        /></template>
        <template #name="{ row }"
          ><div class="hd-inline">
            <i class="hd-dot" :data-tone="row.containersCount > 0 ? 'success' : 'neutral'" />
            <button class="hd-name" :aria-description="row.reference" @click="detail = row">
              {{ row.name }}
            </button>
            <span v-if="row.repoTags.length > 1" class="hd-muted"
              >+{{ row.repoTags.length - 1 }}</span
            >
          </div></template
        >
        <template #shortId="{ row }"
          ><span class="hd-mono">{{ row.shortId }}</span></template
        >
        <template #createdAt="{ row }"
          ><span>{{ createdLabel(row.createdAt) }}</span></template
        >
        <template #size="{ row }">{{ formatBytes(row.sizeBytes) }}</template>
        <template #actions="{ row }"
          ><div class="table-row-actions">
            <button class="table-row-action" @click="detail = row">{{ t("详情") }}</button>
            <template v-if="canManage">
              <button
                class="table-row-action"
                :disabled="busy || !row.reference"
                @click="emit('open-pull', row.reference)"
              >
                {{ t("拉取") }}
              </button>
              <button
                class="table-row-action"
                data-danger="true"
                :disabled="busy"
                @click="emit('remove-image', row)"
              >
                {{ t("删除") }}
              </button>
            </template>
          </div></template
        >
      </ImageGrid>
    </div>
    <div class="hd-count">{{ t("共") }} {{ matches.length }} {{ t("个映像") }}</div>
    <FormModal
      v-if="detail"
      open
      :title="t('映像详情')"
      :show-reset="false"
      :maximizable="false"
      :confirm-text="t('关闭')"
      @cancel="detail = undefined"
      @confirm="detail = undefined"
    >
      <dl class="hd-details">
        <dt>{{ t("映像 ID") }}</dt>
        <dd class="hd-mono">{{ detail.id }}</dd>
        <dt>{{ t("标签") }}</dt>
        <dd>{{ detail.repoTags.join("、") || "—" }}</dd>
        <dt>{{ t("摘要") }}</dt>
        <dd class="hd-mono">{{ detail.repoDigests.join("、") || "—" }}</dd>
        <dt>{{ t("创建时间") }}</dt>
        <dd>{{ formatDateTime(detail.createdAt) }}</dd>
        <dt>{{ t("大小") }}</dt>
        <dd>{{ formatBytes(detail.sizeBytes) }}</dd>
        <dt>{{ t("关联容器") }}</dt>
        <dd>{{ detail.containersCount }}</dd>
      </dl>
    </FormModal>
  </section>
</template>
<style scoped>
.space {
  justify-content: space-between;
  padding: 9px 4px 6px;
}
progress {
  display: block;
  width: 230px;
  height: 6px;
  accent-color: var(--accent);
}
.filter {
  display: flex;
  gap: 6px;
  align-items: center;
  color: var(--accent);
}
select {
  appearance: none;
  field-sizing: content;
  cursor: pointer;
  color: var(--text);
  background: transparent;
  border: 0;
  padding: 0 4px;
  height: 32px;
}
option {
  background: var(--surface);
}
select.active {
  color: var(--accent);
}
</style>
