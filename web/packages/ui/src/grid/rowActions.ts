import type { VxeGridInstance } from "vxe-table";

type ActionTable = Pick<
  VxeGridInstance,
  "getColumnById" | "getColumnWidth" | "setColumnWidth" | "recalculate"
>;

/** 按当前授权操作的实际文字宽度扩展列, 保留用户设置的更宽列并随表格释放观察器。 */
export function bindRowActionWidths(
  root: HTMLElement,
  table: ActionTable,
  onError: () => void,
): () => void {
  let frame = 0;
  let disposed = false;
  let measuring = false;
  let pending = false;
  const synchronize = async () => {
    frame = 0;
    if (disposed) return;
    if (measuring) {
      pending = true;
      return;
    }
    const widths = new Map<string, number>();
    for (const actions of root.querySelectorAll<HTMLElement>(".table-row-actions")) {
      const cell = actions.closest<HTMLTableCellElement>("td[colid]");
      const columnId = cell?.getAttribute("colid");
      if (!cell || !columnId || !actions.getBoundingClientRect().width) continue;
      let required = actions.scrollWidth + 2;
      for (
        let parent = actions.parentElement;
        parent && cell.contains(parent);
        parent = parent.parentElement
      ) {
        const style = getComputedStyle(parent);
        required +=
          (Number.parseFloat(style.paddingLeft) || 0) +
          (Number.parseFloat(style.paddingRight) || 0);
        if (parent === cell) break;
      }
      const width = Math.ceil(required);
      widths.set(columnId, Math.max(widths.get(columnId) ?? 0, width));
    }
    const changes = [...widths].flatMap(([id, width]) => {
      const column = table.getColumnById(id);
      return column && width > table.getColumnWidth(column) ? [{ column, width }] : [];
    });
    if (!changes.length) return;
    measuring = true;
    try {
      for (const { column, width } of changes) {
        if (disposed) return;
        await table.setColumnWidth(column, width);
      }
      if (!disposed) await table.recalculate(true);
    } finally {
      measuring = false;
      if (pending) {
        pending = false;
        schedule();
      }
    }
  };
  const schedule = () => {
    if (!disposed && !frame) {
      frame = requestAnimationFrame(() => void synchronize().catch(onError));
    }
  };
  const mutations = new MutationObserver((records) => {
    if (
      records.some(
        (record) =>
          record.type !== "attributes" ||
          (record.target instanceof Element && record.target.closest(".table-row-actions")),
      )
    )
      schedule();
  });
  mutations.observe(root, {
    subtree: true,
    childList: true,
    characterData: true,
    attributes: true,
    attributeFilter: ["class", "style", "hidden"],
  });
  const resize = new ResizeObserver(schedule);
  resize.observe(root);
  schedule();
  return () => {
    disposed = true;
    mutations.disconnect();
    resize.disconnect();
    cancelAnimationFrame(frame);
  };
}
