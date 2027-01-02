import { createTranslator, type LadderState } from "@mistyberry/desktop-sdk";
import { onBeforeUnmount, ref, shallowRef, watch, type ShallowRef } from "vue";
import { callJson } from "./api";
import type { Client } from "./definitions/types";

export const batchText = createTranslator({
  checks: { "zh-CN": "批量测速", "en-US": "Test latency" },
  updates: { "zh-CN": "批量更新", "en-US": "Refresh subscriptions" },
  allNodes: { "zh-CN": "全部测速", "en-US": "Test all" },
  allFeeds: { "zh-CN": "全部更新", "en-US": "Refresh all" },
  selectedNodes: { "zh-CN": "测速所选", "en-US": "Test selected" },
  selectedFeeds: { "zh-CN": "更新所选", "en-US": "Refresh selected" },
  select: { "zh-CN": "选择", "en-US": "Select" },
  visible: { "zh-CN": "全选当前列表", "en-US": "Select visible rows" },
  clear: { "zh-CN": "取消选择", "en-US": "Clear selection" },
  stopped: { "zh-CN": "请先启动代理", "en-US": "Start the proxy first" },
  cancel: { "zh-CN": "停止后续任务", "en-US": "Stop after current" },
  queued: { "zh-CN": "排队中", "en-US": "Queued" },
  testing: { "zh-CN": "测速中…", "en-US": "Testing…" },
  refreshing: { "zh-CN": "更新中…", "en-US": "Refreshing…" },
  refreshed: { "zh-CN": "已更新", "en-US": "Updated" },
  success: { "zh-CN": "成功", "en-US": "Succeeded" },
  failed: { "zh-CN": "失败", "en-US": "Failed" },
  pending: { "zh-CN": "未执行", "en-US": "Not run" },
  saved: { "zh-CN": "已更新草稿，发布后生效", "en-US": "Draft updated. Publish to apply." },
  imported: { "zh-CN": "个节点", "en-US": "nodes" },
  missing: { "zh-CN": "目标已失效", "en-US": "No longer available" },
  unpublished: { "zh-CN": "节点尚未发布", "en-US": "Node not published" },
  unreachable: { "zh-CN": "链路不可达或超时", "en-US": "Unreachable or timed out" },
  invalid: {
    "zh-CN": "地址或内容无效，已保留原数据",
    "en-US": "Invalid subscription. Previous data kept.",
  },
  download: { "zh-CN": "下载失败，已保留原数据", "en-US": "Download failed. Previous data kept." },
  latency: { "zh-CN": "经代理实测 HTTPS 延迟", "en-US": "HTTPS latency through each proxy" },
});
export type BatchKind = "nodes" | "subscriptions";
type Item = {
  id: string;
  value: number;
  error: "" | "missing" | "unpublished" | "unreachable" | "invalid" | "download";
};
type Reply = { version: number; items: Item[] };
export type BatchOptions = {
  kind: BatchKind;
  ids: string[];
  busy: boolean;
  stopped: boolean;
  cancel?: () => void;
};

export function itemStatus(kind: BatchKind, item: Item) {
  if (item.error) return batchText(item.error);
  return kind === "nodes"
    ? item.value + " ms"
    : batchText("refreshed") + " · " + item.value + " " + batchText("imported");
}

export async function runBatches(
  kind: BatchKind,
  ids: string[],
  version: number,
  request: (ids: string[], version: number) => Promise<Reply>,
  progress: (items: Item[]) => void,
  stopped: () => boolean,
) {
  // 每个代理逐一完成真实链路测速，避免并发占用同一出口扭曲延迟。
  const size = kind === "nodes" ? 1 : 3;
  for (let i = 0; i < ids.length && !stopped(); i += size) {
    const batch = await request(ids.slice(i, i + size), version);
    progress(batch.items);
    version = batch.version;
  }
}

export function useLadderBatch(
  client: Client,
  state: ShallowRef<LadderState | undefined>,
  execute: (action: () => Promise<void>) => Promise<boolean>,
  reload: () => Promise<void>,
  notify: (text: string) => void,
) {
  const currentKind = ref<BatchKind>();
  const statusById = shallowRef(new Map<string, string>());
  const running = ref(false);
  const cancelled = ref(false);
  const remaining = ref(0);
  let disposed = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  onBeforeUnmount(() => {
    disposed = true;
    clearTimeout(timer);
  });
  watch(
    () =>
      [state.value?.version, state.value?.runtime.activeVersion, state.value?.runtime.running].join(
        ":",
      ),
    () => {
      if (!running.value) statusById.value = new Map();
    },
    { flush: "sync" },
  );

  function options(title: string, busy: boolean, manage: boolean): BatchOptions | undefined {
    const current = state.value;
    if (!current || !manage || (title !== "代理节点" && title !== "订阅")) return;
    const kind = title === "代理节点" ? "nodes" : "subscriptions";
    const targets =
      kind === "nodes" ? current.nodes.filter((n) => n.available) : current.subscriptions;
    return {
      kind,
      ids: targets.map((item) => item.id),
      busy,
      stopped: kind === "nodes" && !current.runtime.running,
      cancel:
        running.value && !cancelled.value && currentKind.value === kind && remaining.value > 0
          ? () => {
              cancelled.value = true;
            }
          : undefined,
    };
  }

  function status(kind: BatchKind, id: string, fallback: string) {
    return currentKind.value === kind ? (statusById.value.get(id) ?? fallback) : fallback;
  }

  function run(kind: BatchKind, ids: string[]) {
    const current = state.value;
    if (!current || !ids.length || running.value) return;
    const path = kind === "nodes" ? "/nodes/test-many" : "/subscriptions/refresh";
    void execute(async () => {
      clearTimeout(timer);
      running.value = true;
      cancelled.value = false;
      currentKind.value = kind;
      remaining.value = ids.length;
      const completed = new Map<string, string>();
      let failed = 0;
      statusById.value = new Map(ids.map((id) => [id, batchText("queued")]));
      try {
        await runBatches(
          kind,
          ids,
          current.version,
          (pending, version) => {
            remaining.value -= pending.length;
            const next = new Map(statusById.value);
            for (const id of pending)
              next.set(id, batchText(kind === "nodes" ? "testing" : "refreshing"));
            statusById.value = next;
            return callJson<Reply>(client, "POST", path, { ids: pending, version });
          },
          (items) => {
            const next = new Map(statusById.value);
            for (const item of items) {
              if (item.error) failed++;
              const label = itemStatus(kind, item);
              completed.set(item.id, label);
              next.set(item.id, label);
            }
            statusById.value = next;
          },
          () => cancelled.value || disposed,
        );
        const messages = [
          batchText(kind === "nodes" ? "checks" : "updates"),
          batchText("success") + " " + (completed.size - failed),
          batchText("failed") + " " + failed,
        ];
        if (completed.size < ids.length)
          messages.push(batchText("pending") + " " + (ids.length - completed.size));
        if (kind === "subscriptions" && completed.size > failed) messages.push(batchText("saved"));
        if (!disposed) notify(messages.join(" · "));
      } finally {
        statusById.value = completed;
        try {
          if (!disposed) await reload();
        } finally {
          running.value = false;
          // 手动结果短暂保留，再交还给运行中内核的周期测速状态。
          if (!disposed) timer = setTimeout(() => (statusById.value = new Map()), 15000);
        }
      }
    });
  }
  return { run, options, status };
}
