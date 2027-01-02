import { createTranslator, desktopLocale, type LadderNode } from "@mistyberry/desktop-sdk";
import { computed, shallowRef, watch } from "vue";

export const locationText = createTranslator({
  column: { "zh-CN": "服务器 IP 归属地", "en-US": "Server IP location" },
  pending: { "zh-CN": "查询中…", "en-US": "Looking up…" },
  unknown: { "zh-CN": "未知地区", "en-US": "Unknown region" },
  unresolved: { "zh-CN": "IP 未解析", "en-US": "IP unresolved" },
});

type Item = { id: string; ip: string; country: string };
export type NodeLocations = { tag: string; items: Item[] };
export type NodeLocation = { flag: string; country: string; code: string; ip: string; tag: string };

const regions = {
  "zh-CN": new Intl.DisplayNames("zh-CN", { type: "region", fallback: "none" }),
  "en-US": new Intl.DisplayNames("en-US", { type: "region", fallback: "none" }),
};

export function describeLocation(item: Item, tag: string): NodeLocation {
  const code = item.country.toUpperCase();
  const valid = item.ip && /^[A-Z]{2}$/.test(code) && !/^(ZZ|XA|XB|EU|UN|QO)$/.test(code);
  const country = valid ? regions[desktopLocale.value].of(code) : undefined;
  return {
    code: country ? code : "",
    country: country ?? locationText("unknown"),
    flag: country
      ? String.fromCodePoint(...Array.from(code, (letter) => 0x1f1e6 + letter.charCodeAt(0) - 65))
      : "",
    ip: item.ip || locationText("unresolved"),
    tag,
  };
}

export function useNodeLocations(
  visibleNodes: () => Pick<LadderNode, "id">[] | undefined,
  load: () => Promise<NodeLocations>,
) {
  const response = shallowRef<NodeLocations | null>();
  // 快照只替换 runtime。切换到节点页或重新读取节点列表时才请求一次。
  watch(
    visibleNodes,
    async (nodes, _, cleanup) => {
      response.value = undefined;
      if (!nodes?.length) return;
      let stale = false;
      cleanup(() => {
        stale = true;
      });
      const result = await load().catch(() => null);
      if (!stale) response.value = result;
    },
    { immediate: true },
  );
  const locations = computed(() => {
    const byId = new Map<string, NodeLocation>();
    const data = response.value;
    if (data && Array.isArray(data.items)) {
      for (const item of data.items) byId.set(item.id, describeLocation(item, data.tag));
    }
    return byId;
  });
  const fallback = computed<NodeLocation>(() => ({
    flag: "",
    country: locationText(response.value === undefined ? "pending" : "unknown"),
    code: "",
    ip: "—",
    tag: "",
  }));
  return (id: string) => locations.value.get(id) ?? fallback.value;
}
