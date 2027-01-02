import {
  useVbenVxeGrid,
  type VxeGridQueryResult,
  type VxeTableGridOptions,
} from "@mistyberry/desktop-sdk/ui/grid";
import { computed, onMounted, watch, type WatchSource } from "vue";
import { useWorkspace } from "./api";
import { message } from "./rules";
export function useDiskGrid<T extends object>(
  columns: () => VxeTableGridOptions<T>["columns"],
  source: WatchSource,
  load: (page: number, size: number) => T[] | Promise<T[] | VxeGridQueryResult<T>>,
  paged = false,
) {
  const w = useWorkspace();
  const headers = computed(columns);
  const pair = useVbenVxeGrid<T>({
    permissionResource: "host.disk",
    tableFeatures: { export: false, refresh: false, settings: false, filter: false, views: false },
    gridOptions: {
      columns: headers.value,
      height: "100%",
      cellConfig: { padding: false },
      headerCellConfig: { height: 40, padding: false },
      showOverflow: "ellipsis",
      toolbarConfig: { enabled: false },
      pagerConfig: { enabled: paged, pageSize: 20 },
      proxyConfig: {
        response: { list: "result" },
        ajax: {
          query: async ({ page }) => {
            try {
              const data = await load(page?.currentPage ?? 1, page?.pageSize ?? 20);
              return Array.isArray(data) ? { result: data, page: { total: data.length } } : data;
            } catch (e) {
              void w.feedback.notifyError(e, message(e));
              return { page: { total: 0 }, result: [] };
            }
          },
        },
      },
    },
  });
  const api = pair[1];
  watch(headers, (next) => api.setGridOptions({ columns: next }));
  onMounted(() => {
    if (api.isMounted) void api.query();
  });
  watch(
    source,
    () => {
      if (api.isMounted) void api.query();
    },
    { flush: "post" },
  );
  return pair;
}
