<script setup lang="ts">
import type { DesktopHostRegistry } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, watch } from "vue";
import { createRegistryColumns } from "../definitions/columns";

const props = defineProps<{ registries: DesktopHostRegistry[] }>();
const columns = computed(() => createRegistryColumns());

const [Grid, grid] = useVbenVxeGrid<DesktopHostRegistry>({
  persistenceKey: "host-logs-registries",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    columns: columns.value,
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    rowConfig: { isHover: true },
    showOverflow: "ellipsis",
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => ({ result: props.registries, page: { total: props.registries.length } }),
      },
    },
  },
});

watch(columns, (next) => {
  grid.setGridOptions({ columns: next });
});

async function reload() {
  await nextTick();
  if (grid.isMounted) await grid.reload();
}
onMounted(reload);
watch(() => props.registries, reload, { flush: "post" });
</script>

<template>
  <div class="registries">
    <Grid>
      <template #source="{ row }"
        ><code>{{ row.source }}</code></template
      >
      <template #path="{ row }"
        ><code>{{ row.configPath || "—" }}</code></template
      >
    </Grid>
  </div>
</template>
