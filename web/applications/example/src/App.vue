<script setup lang="ts">
import { computed, ref } from "vue";
import ActionPanel from "./components/ActionPanel.vue";
import EventsPanel from "./components/EventsPanel.vue";
import NotificationPanel from "./components/NotificationPanel.vue";
import ResourcesPanel from "./components/ResourcesPanel.vue";
import UiPanel from "./components/UiPanel.vue";
import PublicCapabilitiesPanel from "./components/PublicCapabilitiesPanel.vue";
import CommonServicesPanel from "./components/CommonServicesPanel.vue";
import { storageActions } from "./experiments/storage";
import { windowActions } from "./experiments/window";
import { feedbackActions } from "./experiments/feedback";
import { contextActions } from "./experiments/context";
import { useLaboratory } from "./useLaboratory";
declare const __APP_VERSION__: string;
const version = __APP_VERSION__;
const lab = useLaboratory();
const tab = ref("window");
const experiments = ref<HTMLElement>();
function selectTab(id: string) {
  tab.value = id;
  experiments.value?.scrollTo({ top: 0 });
}
const tabs = [
  { id: "window", label: "窗口与连接" },
  { id: "storage", label: "本地存储" },
  { id: "feedback", label: "消息与提示" },
  { id: "notifications", label: "通知与角标" },
  { id: "context", label: "主题与权限" },
  { id: "resources", label: "资源生命周期" },
  { id: "ui", label: "公共 UI" },
  { id: "public-capabilities", label: "公共能力" },
  { id: "common-services", label: "桌面公共服务" },
];
const groups = computed(() => {
  const client = lab.client.value;
  if (!client) return [];
  return [
    {
      id: "window",
      title: "窗口与连接",
      description: "测试宿主窗口控制、模块间打开参数与连接生命周期。",
      actions: windowActions(client, lab.record),
    },
    {
      id: "storage",
      title: "本地存储",
      description:
        "数据按账号、环境、模块隔离。所有操作通过桌面 SDK 执行，结果包含真实版本和错误码。",
      actions: storageActions(client),
    },
    {
      id: "feedback",
      title: "消息与提示",
      description: "消息框等待用户选择，轻提示自动消失。结果会记录 buttonId、布尔值和自定义回调。",
      actions: feedbackActions(client, lab.record),
    },
    {
      id: "context",
      title: "主题、权限与上下文",
      description: "观察主题同步，查询权限和通用查询结构，测试本人资料与服务状态。",
      actions: contextActions(client),
    },
  ];
});
const passed = computed(
  () => lab.results.value.filter((result) => result.state === "passed").length,
);
const failed = computed(
  () => lab.results.value.filter((result) => result.state === "failed").length,
);
</script>
<template>
  <main class="laboratory">
    <header class="heading">
      <p>
        <span class="version-tag">v{{ version }}</span> · 桌面 SDK 通用能力 · 点击执行，查看真实结果
      </p>
      <span class="connection" :class="{ online: lab.connected.value }" role="status">{{
        lab.status.value
      }}</span>
    </header>
    <template v-if="lab.client.value && lab.connected.value">
      <EventsPanel :client="lab.client.value" :record="lab.record" />
      <nav class="tabs" aria-label="实验分类">
        <button
          v-for="item in tabs"
          :key="item.id"
          type="button"
          :aria-current="tab === item.id ? 'page' : undefined"
          :disabled="lab.busy.value"
          @click="selectTab(item.id)"
        >
          {{ item.label }}
        </button>
      </nav>
      <div class="workspace">
        <div ref="experiments" class="experiments">
          <ActionPanel
            v-for="group in groups"
            v-show="tab === group.id"
            :key="group.id"
            :title="group.title"
            :description="group.description"
            :actions="group.actions"
            :busy="lab.busy.value"
            :run="lab.run"
          />
          <NotificationPanel
            v-show="tab === 'notifications'"
            :client="lab.client.value"
            :record="lab.record"
            :busy="lab.busy.value"
            :run="lab.run"
          />
          <ResourcesPanel
            v-show="tab === 'resources'"
            :client="lab.client.value"
            :record="lab.record"
            :busy="lab.busy.value"
            :run="lab.run"
          />
          <UiPanel v-if="tab === 'ui'" :record="lab.record" />
          <PublicCapabilitiesPanel
            v-if="tab === 'public-capabilities'"
            :client="lab.client.value"
            :record="lab.record"
          />
          <CommonServicesPanel
            v-if="tab === 'common-services'"
            :client="lab.client.value"
            :record="lab.record"
          />
        </div>
        <aside class="results" aria-label="运行记录">
          <header>
            <h2>运行记录</h2>
            <button
              type="button"
              class="secondary"
              :disabled="lab.busy.value"
              @click="lab.results.value = []"
            >
              清除记录
            </button>
          </header>
          <p class="muted" role="status">
            {{ lab.busy.value ? "执行中…" : "就绪" }} · 成功 {{ passed }} · 失败 {{ failed }} · 最近
            100 条
          </p>
          <p class="muted">未执行的项目不计为通过。事件记录只表示收到事件。</p>
          <div class="result-list" aria-live="polite" aria-relevant="additions">
            <details
              v-for="(result, index) in lab.results.value"
              :key="result.id"
              :open="index === 0"
              class="result"
              :data-state="result.state"
              :data-action="result.action"
            >
              <summary>
                <span>{{
                  result.state === "passed" ? "成功" : result.state === "failed" ? "失败" : "事件"
                }}</span>
                {{ result.action }} <small>{{ result.time }}</small>
              </summary>
              <pre>{{ result.detail }}</pre>
            </details>
          </div>
        </aside>
      </div>
    </template>
    <p v-else class="empty-state">{{ lab.status.value }}</p>
  </main>
</template>
