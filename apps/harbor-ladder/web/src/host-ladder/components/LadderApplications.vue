<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import { useMotion } from "@mistyberry/desktop-sdk/ui/useMotion";
import { computed, onMounted, ref, watch } from "vue";
import { FileText, Layers, Globe, X } from "lucide-vue-next";
import { appColumns, appText } from "../definitions/columns";
import type { Application } from "../definitions/types";
import { bytes } from "../telemetry";
import { bindingPolicy, type RoutedPolicy } from "../fallback";
import AppIcon from "./AppIcon.vue";
import Trend from "./TrafficTrend.vue";
const props = defineProps<{
  items: Application[];
  policy: RoutedPolicy;
  label: (id: string) => string;
  delay: (app: Application) => string;
  manage: boolean;
  filter: string;
}>();
const emit = defineEmits<{
  select: [app: Application];
  edit: [app: Application];
  inspect: [app: Application];
}>();
const t = createTranslator({
  path: { "zh-CN": "可执行文件路径", "en-US": "Executable path" },
  name: { "zh-CN": "进程名称", "en-US": "Process name" },
  unknown: { "zh-CN": "路径不可用", "en-US": "Path unavailable" },
  running: { "zh-CN": "运行中", "en-US": "Running" },
  stopped: { "zh-CN": "已停止", "en-US": "Stopped" },
  default: { "zh-CN": "默认策略", "en-US": "Default" },
  close: { "zh-CN": "关闭详情", "en-US": "Close details" },
  processes: { "zh-CN": "进程数", "en-US": "Processes" },
  empty: { "zh-CN": "暂无活动连接", "en-US": "No active connections" },
  edit: { "zh-CN": "更改出口", "en-US": "Change exit" },
  inspect: { "zh-CN": "查看连接", "en-US": "View connections" },
});

const drawer = ref<HTMLDialogElement>();
const path = ref<string>();
const selected = computed(() => props.items.find((app) => app.path === path.value));
const motion = useMotion();
function show(row: Application) {
  path.value = row.path;
  emit("select", row);
}
function close() {
  const el = drawer.value;
  if (el?.open) motion.leave(el, () => el.close(), "drawer");
}
function act(action: "edit" | "inspect", row: Application) {
  drawer.value?.close();
  if (action === "edit") emit("edit", row);
  else emit("inspect", row);
}
watch(
  selected,
  (app) => {
    const el = drawer.value;
    if (!app) el?.close();
    else if (el && !el.open) {
      el.showModal();
      motion.enter(el, undefined, "drawer");
    }
  },
  { flush: "post" },
);

const [Grid, api] = useVbenVxeGrid<Application>({
  persistenceKey: "ladder-applications",
  tableFeatures: { export: false, refresh: false, filter: false, settings: false, views: false },
  gridOptions: {
    columns: appColumns(),
    height: "100%",
    border: false,
    stripe: false,
    cellConfig: { height: 60 },
    showOverflow: "ellipsis",
    rowConfig: { keyField: "rowKey", isHover: true },
    rowClassName: ({ row }) => (row.path === path.value ? "active-row" : ""),
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: props.items, page: { total: props.items.length } }) },
    },
  },
  gridEvents: { cellClick: ({ row }) => show(row) },
});
onMounted(() => void api.query());
watch(
  () => props.items,
  () => {
    if (api.isMounted) void api.query({}, { silent: true });
  },
  { flush: "post" },
);
watch(
  () => props.filter,
  () => {
    if (api.isMounted) void api.reload();
  },
  { flush: "post" },
);
</script>
<template>
  <div class="split">
    <div class="grid-wrap">
      <Grid>
        <template #name="{ row }">
          <button
            class="app-entry"
            :title="row.path"
            aria-haspopup="dialog"
            @click.stop="show(row)"
          >
            <AppIcon :name="row.icon || row.name" />
            <span
              >{{ row.name }}<small>{{ row.path || t("unknown") }}</small></span
            >
          </button>
        </template>
        <template #status="{ row }">
          <span class="dot" :class="{ online: row.processes || row.count }" />
          {{ t(row.processes || row.count ? "running" : "stopped") }}
        </template>
        <template #binding="{ row }">
          <button
            class="text-action policy-link"
            :title="row.binding ? label(row.binding) : t('default')"
            :disabled="!manage || !row.path"
            @click.stop="emit('edit', row)"
          >
            {{ row.binding ? label(row.binding) : t("default") }}
          </button>
        </template>
        <template #actual="{ row }">
          <span :title="row.actual.map(label).join(' · ')">{{
            row.actual.map(label).join("、") || "—"
          }}</span>
        </template>
        <template #delay="{ row }">{{ delay(row) }}</template>
        <template #traffic="{ row }">
          <div
            class="app-traffic"
            :title="`${appText('down')} ${bytes(row.download)} · ${appText('up')} ${bytes(row.upload)}`"
          >
            <span>{{ bytes(row.total) }}</span>
            <small>↓ {{ bytes(row.download) }} · ↑ {{ bytes(row.upload) }}</small>
          </div>
        </template>
        <template #rate="{ row }">
          <div class="row">
            <span>{{ bytes(row.rate) }}/s</span><Trend :down="row.trend" />
          </div>
        </template>
      </Grid>
    </div>
    <dialog
      ref="drawer"
      class="app-drawer"
      :aria-label="selected?.name"
      @cancel.prevent="close"
      @close="path = undefined"
      @click.self="close"
    >
      <div v-if="selected" class="inspector">
        <div class="row">
          <AppIcon :size="44" :name="selected.icon || selected.name" />
          <div>
            <h2>{{ selected.name }}</h2>
            <small>{{ t("processes") }} · {{ selected.processes }}</small>
          </div>
          <button class="plain push" :aria-label="t('close')" @click="close">
            <X :size="18" />
          </button>
        </div>
        <div class="route-detail">
          <div>
            <FileText />
            <div>
              {{ t(selected.path.startsWith("/") ? "path" : "name") }}
              <small>{{ selected.path || t("unknown") }}</small>
            </div>
          </div>
          <div>
            <Layers />
            <div>
              {{ appText("binding") }}
              <small>{{ selected.binding ? label(selected.binding) : t("default") }}</small>
              <small v-if="selected.binding">{{ bindingPolicy(policy, selected.path) }}</small>
            </div>
          </div>
          <div>
            <Globe />
            <div>
              {{ appText("actual") }}
              <small v-for="id in selected.actual" :key="id">
                {{ label(id) }} {{ delay({ ...selected, actual: [id] }) }}
              </small>
              <small v-if="!selected.actual.length">{{ t("empty") }}</small>
            </div>
          </div>
        </div>
        <button
          v-if="manage"
          class="button primary"
          :disabled="!selected.path"
          @click="act('edit', selected)"
        >
          {{ t("edit") }}
        </button>
        <button v-if="selected.count" class="text-action" @click="act('inspect', selected)">
          {{ t("inspect") }} ({{ selected.count }})
        </button>
        <div class="traffic-summary">
          <div class="row">
            <strong>{{ appText("traffic") }}</strong>
            <span class="push">{{ bytes(selected.total) }}</span>
          </div>
          <small class="traffic-breakdown"
            >↓ {{ appText("down") }} {{ bytes(selected.download) }} · ↑ {{ appText("up") }}
            {{ bytes(selected.upload) }}</small
          >
        </div>
        <div class="row">
          <strong>{{ appText("rate") }}</strong
          ><span class="push">{{ bytes(selected.rate) }}/s</span>
        </div>
        <Trend :down="selected.trend" />
      </div>
    </dialog>
  </div>
</template>
<style scoped>
.policy-link {
  display: block;
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
}
.app-traffic {
  display: grid;
  justify-items: end;
  line-height: 18px;
  font-variant-numeric: tabular-nums;
}
.app-traffic > * {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.app-traffic small {
  font-size: 12px;
  line-height: 16px;
}
.traffic-summary {
  display: grid;
  gap: 4px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-subtle);
  font-variant-numeric: tabular-nums;
}
.traffic-breakdown {
  display: flex;
  justify-content: space-between;
}
.app-drawer {
  position: fixed;
  inset: 0 0 0 auto;
  padding: 0;
  border: 1px solid var(--border);
  border-radius: 8px 0 0 8px;
  margin: 0;
  max-width: 100vw;
  width: 360px;
  max-height: none;
  height: 100dvh;
  background: var(--surface-glass);
  color: var(--text);
  backdrop-filter: blur(24px) saturate(180%);
  box-shadow: var(--shadow-elevated);
}
.app-drawer::backdrop {
  background: color-mix(in srgb, var(--text) 12%, transparent);
}
.inspector {
  height: 100%;
}
.inspector .row > div,
.route-detail > div > div {
  min-width: 0;
}
.inspector button {
  flex-shrink: 0;
}
.route-detail svg {
  flex: none;
}
</style>
