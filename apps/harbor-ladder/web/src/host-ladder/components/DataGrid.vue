<script setup lang="ts">
import { onMounted, watch } from "vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
export interface Entry {
  id: string;
  name: string;
  detail: string;
  status: string;
  index: number;
  actions: string[];
}
const props = defineProps<{ items: Entry[]; title: string; filter: string }>();
const emit = defineEmits<{ action: [name: string, item: Entry] }>();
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
      { field: "name", title: props.title, minWidth: 160 },
      { field: "detail", title: "详情", minWidth: 215 },
      { field: "status", title: "状态", minWidth: 130 },
      {
        field: "actions",
        title: "操作",
        visible: props.title !== "匹配过程",
        width: props.title === "分流策略" ? 330 : 240,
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
    if (api.isMounted) void api.reload();
  },
  { flush: "post" },
);
</script>
<template>
  <div class="grid-wrap">
    <Grid
      ><template #actions="{ row }"
        ><span class="table-row-actions"
          ><button
            v-for="action in row.actions"
            :key="action"
            type="button"
            class="table-row-action text-action"
            @click="emit('action', action, row)"
          >
            {{ action }}
          </button></span
        ></template
      ></Grid
    >
  </div>
</template>
