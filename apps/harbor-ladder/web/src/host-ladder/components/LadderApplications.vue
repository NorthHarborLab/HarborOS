<script setup lang="ts">
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { onMounted, watch } from "vue";
import { FileText, Layers, Globe } from "lucide-vue-next";
import { appColumns } from "../definitions/columns";
import type { Application } from "../definitions/types";
import { bytes } from "../telemetry";
import AppIcon from "./AppIcon.vue";
import Trend from "./TrafficTrend.vue";
const props = defineProps<{
  items: Application[];
  summary: boolean;
  selected?: Application;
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
const [Grid, api] = useVbenVxeGrid<Application>({
  persistenceKey: props.summary ? "ladder-overview" : "ladder-applications",
  tableFeatures: { export: false, refresh: false, filter: false, settings: false, views: false },
  gridOptions: {
    columns: appColumns(props.summary),
    height: "100%",
    border: false,
    stripe: false,
    cellConfig: { height: props.summary ? 54 : 64 },
    showOverflow: "ellipsis",
    rowConfig: { keyField: "path", isHover: true },
    rowClassName: ({ row }) =>
      !props.summary && row.path === props.selected?.path ? "active-row" : "",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: props.items, page: { total: props.items.length } }) },
    },
  },
  gridEvents: { cellClick: ({ row }) => emit("select", row) },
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
  <div class="split" :class="{ summary }">
    <div class="grid-wrap">
      <Grid>
        <template #name="{ row }"
          ><button class="app-entry" @click.stop="emit('select', row)">
            <AppIcon :name="row.icon || row.name" /><span
              >{{ row.name }}<small v-if="!summary">{{ row.path || "路径不可用" }}</small></span
            >
          </button></template
        >
        <template #status="{ row }"
          ><span class="dot" :class="{ online: row.processes || row.count }" />{{
            row.processes || row.count ? "运行中" : "已停止"
          }}</template
        >
        <template #binding="{ row }"
          ><button
            class="text-action"
            :disabled="!manage || !row.path"
            @click.stop="emit('edit', row)"
          >
            {{ row.binding ? label(row.binding) : "默认策略" }}
          </button></template
        >
        <template #actual="{ row }">{{ row.actual.map(label).join("、") || "—" }}</template>
        <template #delay="{ row }">{{ delay(row) }}</template>
        <template #rate="{ row }"
          ><div class="row">
            <span>{{ bytes(row.rate) }}/s</span><Trend mini :down="row.trend" /></div
        ></template>
      </Grid>
    </div>
    <aside v-if="!summary && selected" class="inspector">
      <div class="row">
        <AppIcon :size="44" :name="selected.icon || selected.name" />
        <div>
          <h2>{{ selected.name }}</h2>
          <small>已识别 {{ selected.processes }} 个进程</small>
        </div>
      </div>
      <div class="route-detail">
        <div>
          <FileText />
          <div>
            匹配方式<small>{{
              selected.path.startsWith("/")
                ? "可执行文件路径"
                : selected.path
                  ? "进程名称"
                  : "未识别"
            }}</small>
          </div>
        </div>
        <div>
          <Layers />
          <div>
            出站策略<small>{{ selected.binding ? label(selected.binding) : "默认策略" }}</small>
          </div>
        </div>
        <div>
          <Globe />
          <div>
            实际出口<small
              >{{ selected.actual.map(label).join("、") || "暂无活动连接" }}
              {{ delay(selected) }}</small
            >
          </div>
        </div>
      </div>
      <button
        v-if="manage"
        class="button primary"
        :disabled="!selected.path"
        @click="emit('edit', selected)"
      >
        更改出口
      </button>
      <button v-if="selected.count" class="text-action" @click="emit('inspect', selected)">
        查看 {{ selected.count }} 条连接
      </button>
      <div class="row">
        <strong>实时下载</strong><span class="push">{{ bytes(selected.rate) }}/s</span>
      </div>
      <Trend mini :down="selected.trend" />
    </aside>
  </div>
</template>
