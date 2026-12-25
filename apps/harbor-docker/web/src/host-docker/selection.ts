import { t } from "./i18n";
import { client } from "./desktop";
import { ref } from "vue";

export function useSelection(notify: (message: string, kind?: "success" | "error") => void) {
  const selected = ref(new Set<string>());
  function checked(ids: string[]) {
    return ids.length > 0 && ids.every((id) => selected.value.has(id));
  }
  function partial(ids: string[]) {
    return !checked(ids) && ids.some((id) => selected.value.has(id));
  }
  function toggle(ids: string[]) {
    const remove = checked(ids);
    for (const id of ids) {
      if (remove) selected.value.delete(id);
      else selected.value.add(id);
    }
  }
  async function copyIds() {
    try {
      await client.clipboard.writeText([...selected.value].join("\n"));
      notify(t("已复制所选 ID"));
    } catch {
      notify(t("复制失败，请检查剪贴板权限"), "error");
    }
  }
  return { selected, checked, partial, toggle, copyIds };
}
