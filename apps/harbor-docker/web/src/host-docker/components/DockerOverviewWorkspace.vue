<script setup lang="ts">
import { t } from "../i18n";
import { EmptyState, type DesktopHostDockerOverview } from "@mistyberry/desktop-sdk";
import { Box, ChevronRight, Cloud, Layers, Network } from "lucide-vue-next";
import { computed } from "vue";
import type { DockerWorkspaceTab } from "../definitions/types";
import { formatBytes } from "../helpers";
import { summarizeStorage } from "../overview";
import ContainerStatusRing from "./ContainerStatusRing.vue";

const props = defineProps<{
  overview?: DesktopHostDockerOverview;
  stacksCount?: number;
  error: string;
}>();
const emit = defineEmits<{ navigate: [section: DockerWorkspaceTab] }>();

const resources = computed(
  () =>
    [
      { id: "stacks", label: t("项目"), value: props.stacksCount, icon: Layers },
      { id: "containers", label: t("容器"), value: props.overview?.containersTotal, icon: Box },
      { id: "images", label: t("映像"), value: props.overview?.imagesCount, icon: Cloud },
      {
        id: "networks-volumes",
        label: t("网络"),
        value: props.overview?.networksCount,
        icon: Network,
      },
    ] as const,
);

const states = computed(() => [
  { label: t("运行中"), count: props.overview?.containersRunning ?? 0, color: "--hd-running" },
  { label: t("已停止"), count: props.overview?.containersStopped ?? 0, color: "--hd-neutral" },
  { label: t("已暂停"), count: props.overview?.containersPaused ?? 0, color: "--hd-paused" },
]);
const storage = computed(() => summarizeStorage(props.overview));
const engine = computed(() => {
  const host = props.overview;
  return [
    [t("操作系统"), host?.operatingSystem],
    [t("架构"), host?.architecture],
    [t("存储驱动"), host?.storageDriver],
    [t("API 版本"), host?.apiVersion],
    ["CPU", host?.cpus ? t("{0} 核", host.cpus) : null],
    [t("内存"), formatBytes(host?.memoryTotalBytes).replace(/\.0 /, " ")],
  ] as const;
});
</script>

<template>
  <section v-if="overview?.available" class="hd-overview hd-num" :aria-label="t('总览')">
    <div class="hd-summary hd-panel">
      <section>
        <h3>{{ t("容器状态") }}</h3>
        <div class="hd-status">
          <ContainerStatusRing :total="overview.containersTotal" :states="states" />
          <dl class="hd-legend">
            <div v-for="state in states" :key="state.label">
              <dt><i :style="{ backgroundColor: `var(${state.color})` }" />{{ state.label }}</dt>
              <dd>{{ state.count }}</dd>
            </div>
          </dl>
        </div>
      </section>
      <section class="hd-storage">
        <h3>{{ t("存储占用") }}</h3>
        <div class="hd-total">
          <strong>{{ formatBytes(storage.bytes) }}</strong>
          <span v-if="storage.partial">{{ t("仅统计已知项") }}</span>
          <span v-else-if="storage.bytes === null">{{ t("暂无统计数据") }}</span>
        </div>
        <div class="hd-bar" aria-hidden="true">
          <i
            v-for="item in storage.items"
            :key="item.label"
            :style="{
              flexGrow: Math.max(0, item.value ?? 0),
              backgroundColor: `var(${item.color})`,
            }"
          />
        </div>
        <dl class="hd-legend">
          <div v-for="item in storage.items" :key="item.label">
            <dt><i :style="{ backgroundColor: `var(${item.color})` }" />{{ item.label }}</dt>
            <dd>{{ formatBytes(item.value).replace(/(\.\d)0 /, "$1 ") }}</dd>
          </div>
        </dl>
      </section>
    </div>
    <div class="hd-resources hd-panel">
      <button
        v-for="item in resources"
        :key="item.id"
        :data-resource="item.id"
        type="button"
        @click="emit('navigate', item.id)"
      >
        <component :is="item.icon" :size="16" aria-hidden="true" />
        {{ item.label }}
        <strong>{{ item.value ?? "—" }}</strong>
        <ChevronRight :size="16" aria-hidden="true" />
      </button>
    </div>
    <section class="hd-runtime hd-panel">
      <h3>{{ t("引擎信息") }}</h3>
      <dl>
        <div v-for="[label, value] in engine" :key="label">
          <dt>{{ label }}</dt>
          <dd>{{ value || "—" }}</dd>
        </div>
      </dl>
    </section>
  </section>
  <div v-else class="hd-empty-state" role="status">
    <EmptyState
      v-if="error || overview"
      icon="lucide:container"
      :title="t('Docker 未就绪')"
      :description="
        error ||
        (overview?.hostAgentConnected
          ? t('Docker 引擎未就绪，请检查宿主机 docker.service 状态。')
          : t('HostAgent 未连接，请检查宿主机服务。'))
      "
    />
    <span v-else>{{ t("正在读取 Docker 引擎信息…") }}</span>
  </div>
</template>

<style scoped>
.hd-overview {
  --hd-gutter: 16px;
  --hd-running: oklch(from var(--success) 67% 0.17 calc(h + 12));
  --hd-neutral: color-mix(in srgb, var(--text-subtle) 26%, var(--surface-subtle));
  --hd-paused: oklch(from var(--warning) 78% 0.17 73);
  --hd-container: oklch(from var(--info) 64% 0.16 302);
  --hd-volume: oklch(from var(--info) 69% 0.12 191);
  --panel-pad: var(--hd-gutter);
  --row-gap: 12px;
  flex: 1;
  overflow: auto;
  padding: var(--row-gap) var(--hd-gutter);
  display: flex;
  flex-direction: column;
  gap: var(--row-gap);
}
h3,
dl,
dd {
  margin: 0;
}
h3 {
  color: var(--text-strong);
  font-size: 16px;
  line-height: 24px;
  font-weight: 600;
}
.hd-panel {
  flex: none;
  background: var(--surface);
  border-radius: 8px;
  border: 1px solid var(--border);
}
.hd-summary {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  padding-block: var(--row-gap);
}
.hd-summary section {
  padding: 0 var(--panel-pad);
  display: flex;
  flex-direction: column;
  gap: var(--row-gap);
}
.hd-status {
  display: flex;
  flex: 1;
  align-items: center;
  justify-content: space-around;
  gap: var(--panel-pad);
}
.hd-legend {
  display: grid;
  gap: 8px;
}
.hd-status .hd-legend {
  width: 36%;
  gap: 16px;
}
.hd-status dd {
  font-weight: 500;
}
.hd-legend div,
dt {
  display: flex;
  align-items: center;
  gap: 8px;
}
.hd-legend div {
  justify-content: space-between;
}
.hd-legend i {
  width: 12px;
  height: 12px;
  border-radius: 4px;
}
.hd-storage {
  border-left: 1px solid var(--border);
  justify-content: space-between;
}
.hd-total {
  display: flex;
  align-items: baseline;
  flex-wrap: wrap;
  gap: 8px;
  color: var(--text-muted);
  font-size: 13px;
}
.hd-total strong {
  color: var(--text-strong);
  font-size: 20px;
  line-height: 28px;
  font-weight: 600;
  white-space: nowrap;
}
.hd-bar {
  height: 12px;
  border-radius: 6px;
  display: flex;
  overflow: hidden;
  background: var(--surface-subtle);
}
.hd-storage dl {
  padding-inline: 4px;
}
.hd-resources {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  padding: 8px 0;
}
.hd-resources button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  line-height: 1;
  padding: 0 14px;
  gap: 8px;
  border: 0;
  color: var(--accent-text);
  background: transparent;
  cursor: pointer;
  height: 32px;
  font-weight: 400;
  font-size: 13px;
}
.hd-resources button + button {
  border-left: 1px solid var(--border);
}
.hd-resources button:hover {
  background: var(--control-hover);
}
.hd-resources button:active {
  background: var(--control-active);
}
.hd-resources strong {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
}
.hd-resources :deep(svg) {
  display: block;
  flex: none;
  stroke-width: 1.75;
  color: var(--accent);
}
[data-resource="containers"] :deep(svg:first-child) {
  color: var(--hd-running);
}
[data-resource="images"] :deep(svg:first-child) {
  color: var(--hd-container);
}
[data-resource="networks-volumes"] :deep(svg:first-child) {
  color: var(--hd-paused);
}
.hd-resources :deep(svg:last-child) {
  margin-left: auto;
  color: var(--text-muted);
}
.hd-runtime {
  padding: var(--row-gap) var(--panel-pad);
}
.hd-runtime dl {
  margin-top: 8px;
  display: grid;
  grid-auto-flow: column;
  grid-template: repeat(3, auto) / repeat(2, minmax(0, 1fr));
  column-gap: calc(var(--panel-pad) * 3);
  position: relative;
}
.hd-runtime dl::before {
  content: "";
  position: absolute;
  left: 50%;
  height: 100%;
  border-left: 1px solid var(--border);
}
.hd-runtime dl div {
  display: grid;
  grid-template-columns: 34% 1fr;
  align-items: center;
  min-height: 44px;
  padding: 10px 0;
  overflow-wrap: anywhere;
}
.hd-runtime dl div:not(:nth-child(3n + 1)) {
  border-top: 1px solid var(--border);
}
.hd-runtime dt {
  color: var(--text-muted);
}
@media (max-height: 630px) {
  .hd-overview {
    --row-gap: 8px;
  }
  .hd-legend {
    gap: 4px;
  }
  .hd-resources {
    padding: 4px 0;
  }
  .hd-runtime dl {
    margin-top: 4px;
  }
}
@media (max-width: 1000px) {
  .hd-status .hd-legend {
    width: 40%;
  }
}
@media (max-width: 800px) {
  .hd-resources {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .hd-summary,
  .hd-runtime dl {
    grid-template-columns: 1fr;
    grid-auto-flow: row;
  }
  .hd-runtime dl::before {
    display: none;
  }
  .hd-storage {
    border-left: 0;
    margin-top: var(--row-gap);
  }
}
</style>
