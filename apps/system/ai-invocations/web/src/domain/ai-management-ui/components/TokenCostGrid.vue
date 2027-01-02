<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick, onMounted, ref, watch } from "vue";
import { getTokenCostColumns } from "../definitions/columns";
import type { InvocationTokenCostRow } from "../definitions/types";
import { desktopLocale } from "../i18n";

const props = defineProps<{ rows: InvocationTokenCostRow[] }>();
const gridReady = ref(false);

const [Grid, gridApi] = useVbenVxeGrid<InvocationTokenCostRow>({
  dataResources: ["ai.invocation"],
  gridOptions: {
    cellConfig: { padding: false, verticalAlign: "center" },
    columns: getTokenCostColumns(),
    height: 220,
    maxHeight: 252,
    pagerConfig: { enabled: false },
    proxyConfig: {
      ajax: {
        query: async () => ({
          page: { total: props.rows.length },
          result: props.rows,
        }),
      },
      response: { list: "result" },
    },
    rowClassName: ({ row }) => (row.total ? "token-cost-total-row" : ""),
    rowConfig: { keyField: "key" },
    virtualXConfig: { enabled: false },
    virtualYConfig: { enabled: false },
  },
  persistenceKey: "ai-invocations-token-cost-detail",
  tableFeatures: { export: false, refresh: false, settings: false, views: false },
});

onMounted(mountGrid);

watch(
  () => [props.rows, desktopLocale.value],
  () => {
    gridApi.setGridOptions({ columns: getTokenCostColumns() });
    if (gridReady.value) void gridApi.reload();
  },
  { deep: true, flush: "post" },
);

async function mountGrid(): Promise<void> {
  await nextTick();
  gridReady.value = true;
  await gridApi.reload();
}
</script>

<template>
  <div class="token-cost-grid" data-testid="invocation-token-cost-grid">
    <Grid />
  </div>
</template>
