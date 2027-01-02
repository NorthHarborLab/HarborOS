import { createTranslator, type LadderNode } from "@mistyberry/desktop-sdk";

export const nodeText = createTranslator({
  alias: { "zh-CN": "节点别名", "en-US": "Node alias" },
  original: { "zh-CN": "原始名称", "en-US": "Original name" },
  restore: { "zh-CN": "清空后恢复原名", "en-US": "Leave empty to restore the original name" },
  saved: { "zh-CN": "节点别名已保存", "en-US": "Node alias saved" },
  restored: { "zh-CN": "已恢复节点原名", "en-US": "Original node name restored" },
  overview: { "zh-CN": "选择节点", "en-US": "Select nodes" },
  unavailable: { "zh-CN": "订阅已失效", "en-US": "Removed from subscription" },
});

// 别名只影响展示，节点标识和订阅原名由后端保留。
type NamedNode = Pick<LadderNode, "name" | "id"> & {
  alias?: string;
  originalName?: string;
};

export function aliasDraft(node: NamedNode | undefined, version: number) {
  return {
    id: node?.id ?? "",
    version,
    previousAlias: node?.alias ?? "",
    alias: node?.alias ?? "",
  };
}

export function originalName(node: NamedNode | undefined) {
  return node?.originalName ?? node?.name ?? "";
}
