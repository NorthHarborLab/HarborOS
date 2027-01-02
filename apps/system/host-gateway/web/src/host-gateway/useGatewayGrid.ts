import { desktopLocale } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid, type VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick, onMounted, watch } from "vue";
import { resource } from "./definitions/permissions";

// overview 是完整快照，两张表共用同一次读取，不在客户端重新分页。
export function useGatewayGrid<T extends object>(
  key: string,
  columns: () => VxeTableGridOptions<T>["columns"],
  rows: () => T[],
) {
  const [Grid, gridApi] = useVbenVxeGrid<T>({
    persistenceKey: `host-gateway-${key}-v1`,
    permissionResource: resource,
    tableFeatures: { export: false, filter: false, settings: false, views: false, refresh: false },
    gridOptions: {
      columns: columns(),
      height: "100%",
      rowConfig: { keyField: "id", isHover: true },
      showOverflow: "ellipsis",
      toolbarConfig: { enabled: false },
      pagerConfig: { enabled: false },
      proxyConfig: {
        autoLoad: false,
        response: { list: "result" },
        ajax: {
          query: async () => {
            const result = rows();
            return { result, page: { total: result.length } };
          },
        },
      },
    },
  });
  onMounted(async () => {
    await nextTick();
    if (gridApi.isMounted) await gridApi.reload();
  });
  watch(desktopLocale, () => {
    if (gridApi.isMounted) {
      gridApi.setGridOptions({ columns: columns() });
    }
  });
  watch(
    rows,
    async () => {
      if (gridApi.isMounted) await gridApi.query();
    },
    { flush: "post" },
  );
  return Grid;
}
