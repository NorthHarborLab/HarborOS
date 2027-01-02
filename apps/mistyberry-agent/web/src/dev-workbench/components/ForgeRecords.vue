<script setup lang="ts">
import type {
  DesktopDevForgeItem,
  DesktopDevForgeKind,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick, onMounted, ref } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { forgeColumns } from "../definitions/columns";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "forge">;
  workspaceId: string;
  target: string;
  kind: DesktopDevForgeKind;
  writable: boolean;
}>();
const emit = defineEmits<{ retry: [runId: string] }>();
const page = ref(1);
const more = ref(false);
const [Grid, grid] = useVbenVxeGrid<DesktopDevForgeItem>({
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    columns: forgeColumns(props.writable && props.kind === "run"),
    rowConfig: { keyField: "number", isHover: true },
    cellConfig: { height: 48 },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const current = page.value;
          more.value = false;
          try {
            const result = await props.api.forge(props.workspaceId, {
              kind: props.kind,
              target: props.target,
              page: current,
            });
            if (current !== page.value) return { result: [], page: { total: 0 } };
            more.value = result.mayHaveMore;
            // 网格只展示当前平台页, 远端不提供可靠的记录总数
            return { result: result.items, page: { total: result.items.length } };
          } catch (reason) {
            if (current === page.value)
              void agentFeedback.tip.error(
                formatErrorMessage(reason, tFeedback("forgeRecordsFailed")),
              );
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});
async function load(next: number) {
  if (next < 1 || next > 10000) return;
  page.value = next;
  await nextTick();
  if (!grid.isMounted) return;
  try {
    await grid.reload();
  } catch (reason) {
    void agentFeedback.tip.error(formatErrorMessage(reason, tFeedback("forgeRefreshFailed")));
  }
}
onMounted(() => load(1));
defineExpose({ refresh: () => load(page.value) });
</script>
<template>
  <div class="pages">
    <button type="button" class="button" :disabled="page === 1" @click="load(page - 1)">
      上一页
    </button>
    <span class="dw-num">平台第 {{ page }} 页</span>
    <button type="button" class="button" :disabled="!more || page >= 10000" @click="load(page + 1)">
      下一页
    </button>
    <span class="dw-muted">每页最多 20 条，Issue 已滤除合并请求</span>
  </div>
  <div class="dw-directory-grid-shell">
    <Grid>
      <template #number="{ row }"
        ><span class="dw-mono">#{{ row.number }}</span></template
      >
      <template #subject="{ row }">
        <div class="dw-grid-project-cell">
          <strong class="dw-truncate">{{ row.title }}</strong>
          <span v-if="row.branch" class="dw-muted dw-truncate">{{ row.branch }}</span>
        </div>
      </template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            type="button"
            v-if="writable && kind === 'run' && row.runId"
            class="table-row-action"
            @click="emit('retry', row.runId)"
          >
            重跑
          </button>
        </div>
      </template>
    </Grid>
  </div>
</template>
<style scoped>
.pages {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin: 8px 0;
  font-size: 12px;
}
</style>
