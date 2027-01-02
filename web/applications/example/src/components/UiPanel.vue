<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import DateRangePicker from "@mistyberry/desktop-sdk/ui/DateRangePicker.vue";
import { resourceFilterItems } from "@mistyberry/desktop-sdk/ui/query";
import type { DesktopResourceFilter } from "@mistyberry/desktop-sdk";
import { formatBytes, formatUtcToDesktopDateTime } from "@mistyberry/desktop-sdk";
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import CopyButton from "@mistyberry/desktop-sdk/ui/CopyButton.vue";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import MotionTransition from "@mistyberry/desktop-sdk/ui/MotionTransition.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import {
  DynamicFilterDialog,
  resourceQuery,
  remoteSortConfig,
  remoteSortableColumns,
  type ResourceFilterDraft,
} from "@mistyberry/desktop-sdk/ui/query";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { useMotion } from "@mistyberry/desktop-sdk/ui/useMotion";
import { vInteractive } from "@mistyberry/desktop-sdk/ui/interaction";
import { loadMenuIconNames } from "@mistyberry/desktop-sdk/ui/menuIcons";
import { appIconStyle } from "@mistyberry/desktop-sdk/ui/appAppearance";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { onMounted, ref } from "vue";
import { columns, sampleRows, sampleSchema, type SampleRow } from "../definitions/uiSample";
import type { RecordResult } from "../definitions/types";
const props = defineProps<{ record: RecordResult }>();
const filters = ref<ResourceFilterDraft>({});
const filterOpen = ref(false);
const visible = ref(true);
const iconCount = ref<number>();
const selectedIcon = ref("FlaskConical");
const formOpen = ref(false);
const formBusy = ref(false);
const formDraft = ref<Record<string, string>>({});
const formInitial = {
  title: "实验室样例",
  group: "测试分组",
  owner: "测试人员",
  tag: "桌面",
  location: "开发环境",
  priority: "普通",
  note: "这是只保存在当前页面的 UI 示例。",
};
const fields = [
  { key: "title", label: "名称" },
  { key: "group", label: "分组" },
  { key: "owner", label: "负责人" },
  { key: "tag", label: "标签" },
  { key: "location", label: "位置" },
  { key: "priority", label: "优先级" },
  { key: "note", label: "说明" },
];
const toast = useToastFeedback();
const success = toast.feedback("success");
const motion = useMotion();
const animationBox = ref<HTMLElement>();
const demoCron = ref("0 0 2 * * ?");
const demoDate = ref("");
const demoRange = ref<[string, string]>(["", ""]);
const demoTimeZone = ref("Asia/Shanghai");
const [SampleGrid, grid] = useVbenVxeGrid<SampleRow>({
  viewAdapter: {
    capture: () => structuredClone(filters.value),
    apply: (value: unknown) => {
      if (!value || typeof value !== "object" || Array.isArray(value)) {
        filters.value = {};
        return;
      }
      const source = value as Record<string, unknown>;
      const allowed = new Set(sampleSchema.view.filters.map((item) => item.field));
      filters.value = Object.fromEntries(
        Object.entries(source).filter(
          ([key, item]) =>
            allowed.has(key) &&
            (typeof item === "string" ||
              typeof item === "boolean" ||
              item === null ||
              (Array.isArray(item) && item.every((part) => typeof part === "string"))),
        ),
      ) as ResourceFilterDraft;
    },
  },
  activeFilters: () => resourceFilterItems(sampleSchema, filters.value),

  tableTitle: "本地演示数据（24 条）",
  persistenceKey: "laboratory-public-ui",
  tableFeatures: {
    filter: {
      onClick: () => {
        filterOpen.value = true;
      },
    },
  },
  gridOptions: {
    columns: remoteSortableColumns(columns, sampleSchema),
    height: "100%",
    rowConfig: { keyField: "id" },
    pagerConfig: { enabled: true, pageSize: 10, pageSizes: [10, 20] },
    sortConfig: remoteSortConfig(sampleSchema.view.defaultSort),
    proxyConfig: {
      sort: true,
      ajax: {
        query: async (input) => {
          const query = resourceQuery(sampleSchema, filters.value, input);
          let rows = sampleRows.filter((row) =>
            query.filters.every((filter) =>
              filter.field === "name"
                ? row.name.includes(String(filter.value))
                : row.category === filter.value,
            ),
          );
          const sort = query.sort[0];
          if (sort)
            rows = [...rows].sort(
              (a, b) =>
                (sort.field === "id" ? a.id - b.id : a.name.localeCompare(b.name)) *
                (sort.direction === "desc" ? -1 : 1),
            );
          const offset = (input.page.currentPage - 1) * input.page.pageSize;
          props.record("ui.grid.query", "event", { page: input.page, query, total: rows.length });
          return {
            page: { total: rows.length },
            exportRows: async () => rows,
            result: rows.slice(offset, offset + input.page.pageSize),
          };
        },
      },
    },
  },
});
onMounted(() => {
  void grid.query().catch((error) => props.record("ui.grid.query", "failed", error));
});
function applyFilters(_values: DesktopResourceFilter[], draft: ResourceFilterDraft) {
  filters.value = draft;
  filterOpen.value = false;
  void grid.reload();
}
function openForm() {
  formDraft.value = { ...formInitial };
  formOpen.value = true;
}
async function saveForm() {
  if (!formDraft.value.title?.trim()) return;
  formBusy.value = true;
  await new Promise((resolve) => setTimeout(resolve, 700));
  props.record("ui.FormModal", "passed", formDraft.value);
  formBusy.value = false;
  formOpen.value = false;
  success.value = "示例表单已提交（当前页面内，不写入业务数据）";
}
async function icons() {
  try {
    const names = await loadMenuIconNames();
    iconCount.value = names.length;
    selectedIcon.value = names.find((name) => name.includes("flask-conical")) ?? "FlaskConical";
    props.record("ui.menuIcons", "passed", { count: names.length, selected: selectedIcon.value });
  } catch (error) {
    props.record("ui.menuIcons", "failed", error);
  }
}
function animate() {
  if (animationBox.value) {
    motion.stop(animationBox.value);
    motion.enter(
      animationBox.value,
      () => props.record("ui.useMotion", "passed", { reducedMotion: motion.reduced.value }),
      "panel",
    );
  }
}
</script>
<template>
  <section class="panel">
    <h2>公共 UI 组件</h2>
    <p class="muted">
      直接使用 SDK 发布的组件。表格数据为明确的本地样例，列偏好通过桌面存储持久化。
    </p>
    <div class="sample-box actions">
      <button class="primary" type="button" data-testid="ui.form" @click="openForm">
        打开七字段表单
      </button>
      <button class="primary" type="button" @click="success = '模块内轻提示测试'">
        模块内轻提示
      </button>
      <button class="primary" type="button" @click="icons">加载完整图标集</button>
      <button class="primary" type="button" @click="visible = !visible">切换过渡动画</button>
      <button class="primary" type="button" @click="animate">执行动画</button>
    </div>
    <div class="sample-box">
      <MotionTransition
        ><div v-if="visible" ref="animationBox" class="icon-sample">
          <span v-interactive :style="appIconStyle(selectedIcon)"
            ><AppIcon :name="selectedIcon" :size="36"
          /></span>
          <p>
            图标 {{ iconCount ?? "未加载" }} · 减少动态效果
            {{ motion.reduced.value ? "开启" : "关闭" }}
          </p>
        </div></MotionTransition
      >
      <p>
        当前时区格式化：{{ formatDesktopDateTime("2026-10-12T00:00:00Z") }} · UTC 无后缀：{{
          formatUtcToDesktopDateTime("2026-10-12T00:00:00")
        }}
        · 大小：{{ formatBytes(1572864) }}
      </p>
      <div class="sample-controls">
        <div class="sample-field">
          <span>日期</span>
          <DatePicker v-model="demoDate" aria-label="日期" />
        </div>
        <div class="sample-field">
          <span>日期范围</span>
          <DateRangePicker v-model="demoRange" aria-label="日期范围" />
        </div>
        <div class="sample-field">
          <label for="lab-cron-input">Cron 表达式</label>
          <CronExpressionInput
            v-model="demoCron"
            input-id="lab-cron-input"
            :time-zone="demoTimeZone"
          />
        </div>
        <div class="sample-field">
          <label for="lab-timezone-input">时区选择</label>
          <TimeZoneSelect
            v-model="demoTimeZone"
            input-id="lab-timezone-input"
            :show-preview="true"
          />
        </div>
        <div class="sample-field">
          <span class="sample-copy-label">一键复制</span>
          <CopyButton :value="`${demoCron} @ ${demoTimeZone}`" label="复制表达式" size="default" />
        </div>
      </div>
      <code
        >AppIcon · menuIcons · appIconStyle · MotionTransition · useMotion · vInteractive ·
        formatDesktopDateTime · formatUtcToDesktopDateTime · CronExpressionInput · TimeZoneSelect ·
        DatePicker · DateRangePicker · CopyButton · formatBytes</code
      >
    </div>
    <div class="demo-grid" data-testid="ui-grid">
      <SampleGrid
        ><template #actions="{ row }"
          ><div class="table-row-actions">
            <div role="group" aria-label="行操作" class="table-row-actions">
              <button
                type="button"
                class="table-row-action"
                @click="record('ui.rowActions', 'passed', row)"
              >
                记录此行
              </button>
            </div>
          </div></template
        ></SampleGrid
      >
    </div>
    <DynamicFilterDialog
      :open="filterOpen"
      :schema="sampleSchema"
      :value="filters"
      @cancel="filterOpen = false"
      @apply="applyFilters"
    />
    <FormModal
      :open="formOpen"
      title="公共表单测试"
      :busy="formBusy"
      :confirm-disabled="!formDraft.title?.trim()"
      @cancel="formOpen = false"
      @reset="formDraft = { ...formInitial }"
      @confirm="saveForm"
    >
      <div class="desktop-form-grid lab-demo-fields">
        <label v-for="field in fields" :key="field.key" class="field"
          ><span>{{ field.label }}</span
          ><input v-model="formDraft[field.key]" :required="field.key === 'title'"
        /></label>
      </div>
    </FormModal>
    <FeedbackToast :notice="toast.notice.value" @dismiss="toast.dismiss" />
  </section>
</template>

<style scoped>
.sample-controls {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
  gap: 12px;
  margin: 12px 0;
}
.sample-field {
  display: grid;
  gap: 6px;
  font-size: 13px;
}
.sample-copy-label {
  color: var(--text-muted);
  font-size: 12px;
}
</style>
