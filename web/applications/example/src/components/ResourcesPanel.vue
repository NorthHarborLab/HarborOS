<script setup lang="ts">
import { createResourceScope, type ResourceScope } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, ref } from "vue";
import type { DesktopClient, LabAction, RecordResult } from "../definitions/types";
import ActionPanel from "./ActionPanel.vue";
const props = defineProps<{
  client: DesktopClient;
  busy: boolean;
  record: RecordResult;
  run: (action: LabAction, values?: Record<string, string>) => Promise<boolean>;
}>();
let scope: ResourceScope | undefined;
let releaseScope: (() => void) | undefined;
let cancelInterval: (() => void) | undefined;
const ticks = ref(0);
const imageUrl = ref("");
const summary = ref("尚未创建资源作用域");
function inspect() {
  const result = {
    disposed: scope?.disposed,
    aborted: scope?.signal.aborted,
    resources: scope?.size ?? 0,
    ticks: ticks.value,
  };
  summary.value = JSON.stringify(result);
  return result;
}
function dispose() {
  releaseScope?.();
  releaseScope = undefined;
  scope?.dispose();
  imageUrl.value = "";
  return inspect();
}
function start() {
  dispose();
  ticks.value = 0;
  const current = createResourceScope((error) =>
    props.record("resources.cleanup", "failed", error),
  );
  scope = current;
  releaseScope = props.client.resources.onDispose(() => current.dispose());
  current.signal.addEventListener(
    "abort",
    () => props.record("resources.signal", "event", "AbortSignal 已终止"),
    { once: true },
  );
  current.onDispose(() => props.record("resources.onDispose", "event", "清理回调已执行"));
  current.own({ dispose: () => props.record("resources.own", "event", "托管资源已释放") });
  current.timeout(() => {
    props.record("resources.timeout", "event", "一次性定时器已触发");
    inspect();
  }, 500);
  cancelInterval = current.interval(() => {
    ticks.value++;
    inspect();
  }, 1000);
  current.listen(window, "lab-resource-event", () =>
    props.record("resources.listen", "event", "收到测试 DOM 事件"),
  );
  imageUrl.value = current.objectUrl(
    new Blob(
      [
        '<svg xmlns="http://www.w3.org/2000/svg" width="160" height="48"><rect width="160" height="48" rx="4" fill="#2674df"/><text x="12" y="30" fill="white" font-size="16">SDK Object URL</text></svg>',
      ],
      { type: "image/svg+xml" },
    ),
  );
  const workerUrl = current.objectUrl(
    new Blob(['self.onmessage = e => self.postMessage("Worker: " + e.data);'], {
      type: "application/javascript",
    }),
  );
  const worker = current.worker(new Worker(workerUrl));
  current.listen(worker, "message", (event) =>
    props.record("resources.worker", "event", (event as MessageEvent<string>).data),
  );
  current.listen(worker, "error", () =>
    props.record("resources.worker", "failed", "Worker 执行失败"),
  );
  worker.postMessage("已启动");
  return inspect();
}
const actions = computed<LabAction[]>(() => [
  {
    id: "resources.start",
    label: "创建托管资源",
    description: "创建定时器、周期任务、DOM 监听、Worker、对象 URL 和自定义可释放资源。",
    apis: [
      "createResourceScope",
      "resources.timeout",
      "interval",
      "listen",
      "worker",
      "objectUrl",
      "own",
      "onDispose",
    ],
    run: start,
  },
  {
    id: "resources.event",
    label: "触发测试 DOM 事件",
    description: "释放前记录事件，释放后不再响应，用于验证监听清理。",
    apis: ["resources.listen"],
    run: () => {
      window.dispatchEvent(new Event("lab-resource-event"));
      return inspect();
    },
  },
  {
    id: "resources.cancel",
    label: "单独停止周期任务",
    description: "调用 interval 返回的取消函数；重复取消无副作用。",
    apis: ["interval unsubscribe"],
    run: () => {
      cancelInterval?.();
      return inspect();
    },
  },
  {
    id: "resources.inspect",
    label: "检查资源状态",
    description: "查看资源数量、disposed 和 AbortSignal 状态。",
    apis: ["resources.size", "resources.disposed", "resources.signal"],
    run: inspect,
  },
  {
    id: "resources.dispose",
    label: "释放全部测试资源",
    description: "停止计时、移除监听、终止 Worker、撤销对象 URL，触发 AbortSignal；可重复执行。",
    apis: ["resources.dispose"],
    run: dispose,
  },
]);
onBeforeUnmount(dispose);
</script>
<template>
  <ActionPanel
    title="资源生命周期"
    description="测试资源归属于一个独立作用域，并挂接到客户端生命周期。关闭实验室时同样会清理。"
    :actions="actions"
    :busy="busy"
    :run="run"
  >
    <div class="sample-box">
      <p data-testid="resource-state">{{ summary }}</p>
      <img v-if="imageUrl" :src="imageUrl" alt="托管对象 URL 预览" />
    </div>
  </ActionPanel>
</template>
