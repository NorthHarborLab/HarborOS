<script setup lang="ts">
import { computed, onMounted, watch } from "vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { batchText, type BatchOptions } from "../batch";
import { locationText, type NodeLocation } from "../locations";
export interface Entry {
  id: string;
  name: string;
  detail: string;
  status: string;
  location?: NodeLocation;
  index: number;
  actions: string[];
}
const props = defineProps<{
  items: Entry[];
  title: string;
  filter: string;
  batch?: BatchOptions;
}>();
const emit = defineEmits<{
  action: [name: string, item: Entry];
}>();
const selection = defineModel<Set<string>>("selection", { default: () => new Set<string>() });
const nodes = props.title === "代理节点";
const eligible = computed(() => new Set(props.batch?.ids));
const visible = computed(() =>
  props.items.map((row) => row.id).filter((id) => eligible.value.has(id)),
);
const picked = computed(() => visible.value.filter((id) => selection.value.has(id)).length);
const all = computed(() => !!visible.value.length && picked.value === visible.value.length);
const [Grid, api] = useVbenVxeGrid<Entry>({
  persistenceKey: "host-ladder-" + props.title,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    cellConfig: { height: 44 },
    showOverflow: "ellipsis",
    rowConfig: { keyField: "id" },
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    columns: [
      ...(props.batch
        ? [
            {
              field: "picked",
              title: batchText("select"),
              width: 52,
              align: "center" as const,
              headerAlign: "center" as const,
              slots: { default: "pick", header: "pickHeader" },
            },
          ]
        : []),
      { field: "name", title: props.title, minWidth: 160 },
      { field: "detail", title: "详情", minWidth: nodes ? 195 : 215 },
      ...(nodes
        ? [
            {
              field: "location",
              title: locationText("column"),
              minWidth: 175,
              slots: { default: "location", header: "locationHeader" },
            },
          ]
        : []),
      { field: "status", title: "状态", minWidth: nodes ? 105 : 130 },
      {
        field: "actions",
        title: "操作",
        visible: props.title !== "匹配过程",
        width: props.title === "分流策略" ? 330 : nodes ? 160 : 240,
        slots: { default: "actions" },
      },
    ],
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: props.items, page: { total: props.items.length } }) },
    },
  },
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
    selection.value.clear();
    if (api.isMounted) void api.reload();
  },
  { flush: "post" },
);
</script>
<template>
  <div class="grid-wrap">
    <Grid>
      <template #locationHeader>{{ locationText("column") }}</template>
      <template #location="{ row }">
        <div
          v-if="row.location"
          class="node-location"
          :title="
            [row.location.country, row.location.ip, row.location.tag].filter(Boolean).join(' · ')
          "
        >
          <span>
            <span v-if="row.location.flag" aria-hidden="true" class="flag">{{
              row.location.flag
            }}</span>
            {{ row.location.country }}
          </span>
          <small>{{ row.location.ip }}</small>
        </div>
      </template>
      <template #pickHeader>
        <span class="pick-cell">
          <input
            type="checkbox"
            :checked="all"
            :indeterminate="picked > 0 && !all"
            :disabled="batch?.busy || !visible.length"
            :aria-label="batchText('visible')"
            :title="batchText(all ? 'clear' : 'visible')"
            @click.stop
            @change="selection = new Set(all ? [] : visible)"
          />
        </span>
      </template>
      <template #pick="{ row }">
        <span class="pick-cell"
          ><input
            v-model="selection"
            type="checkbox"
            :value="row.id"
            :disabled="batch?.busy || !eligible.has(row.id)"
            :aria-label="batchText('select') + ' ' + row.name"
            @click.stop
        /></span>
      </template>
      <template #actions="{ row }"
        ><span class="table-row-actions"
          ><button
            v-for="action in row.actions"
            :key="action"
            type="button"
            class="table-row-action text-action"
            :disabled="batch?.busy"
            @click="emit('action', action, row)"
          >
            {{ action }}
          </button></span
        ></template
      ></Grid
    >
  </div>
</template>

<style scoped>
.pick-cell {
  display: grid;
  place-items: center;
  inline-size: 100%;
  block-size: 100%;
}
.node-location {
  display: grid;
  line-height: 18px;
}
.node-location > * {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.flag {
  font-family: "Apple Color Emoji", "Segoe UI Emoji", "Noto Color Emoji", sans-serif;
}
.node-location small {
  color: var(--text-muted);
  font: 12px/16px var(--font-mono);
}
</style>
