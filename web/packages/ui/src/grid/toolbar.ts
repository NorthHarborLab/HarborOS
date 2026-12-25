import { Comment, Fragment, isVNode, type VNode } from "vue";

export interface GridToolbarNodes {
  actions: VNode[];
  tools: VNode[];
  exports: VNode[];
  refresh: VNode[];
  hasFilter: boolean;
}

function flatten(nodes: readonly VNode[]): VNode[] {
  return nodes.flatMap((node) => {
    if (node.type === Comment) return [];
    if (node.type === Fragment && Array.isArray(node.children))
      return flatten(node.children.filter(isVNode));
    return [node];
  });
}

export function gridToolbarNodes(
  actions: readonly VNode[] = [],
  tools: readonly VNode[] = [],
): GridToolbarNodes {
  const result: GridToolbarNodes = {
    actions: [],
    tools: [],
    exports: [],
    refresh: [],
    hasFilter: false,
  };
  for (const [nodes, area] of [
    [flatten(actions), "actions"],
    [flatten(tools), "tools"],
  ] as const) {
    for (const node of nodes) {
      const action = node.props?.["data-grid-action"];
      if (action === "refresh") result.refresh.push(node);
      else if (action === "export") result.exports.push(node);
      else if (action === "business") result.tools.push(node);
      else if (action === "filter") {
        result.actions.push(node);
        result.hasFilter = true;
      } else result[area].push(node);
    }
  }
  return result;
}
