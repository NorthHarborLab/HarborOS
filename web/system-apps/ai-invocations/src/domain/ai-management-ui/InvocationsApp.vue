<script setup lang="ts">
import type { DesktopOpenParams } from "@harbor/desktop-sdk";
import { BarChart3, Gauge, ListOrdered } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, type Component } from "vue";
import type { connectAi } from "./api";
import CliAndBillingStrip from "./components/CliAndBillingStrip.vue";
import InvocationDetailDrawer from "./components/InvocationDetailDrawer.vue";
import InvocationFilters from "./components/InvocationFilters.vue";
import InvocationRecords from "./components/InvocationRecords.vue";
import UsageOverview from "./components/UsageOverview.vue";
import type { InvocationView } from "./definitions/types";
import { useInvocationManagement } from "./useInvocationManagement";
import "./style.css";
import "./invocations.css";

interface RecordsExpose {
  query(): Promise<void>;
  reload(): Promise<void>;
}

interface NavTabItem {
  description: string;
  icon: Component;
  id: InvocationView;
  label: string;
  testId: string;
}

const props = defineProps<{
  client?: ReturnType<typeof connectAi>;
  initialParams?: DesktopOpenParams;
}>();

const navTabs: NavTabItem[] = [
  {
    id: "usage",
    label: "用量统计",
    testId: "usage-tab",
    icon: BarChart3,
    description: "查看 API 调用量、分币种固化账单、时段分布与多维成本排行",
  },
  {
    id: "cli",
    label: "用量指南",
    testId: "cli-tab",
    icon: Gauge,
    description: "查看本机 Antigravity CLI 与 Codex CLI 的用量节奏和重置时间，管理桌面小部件",
  },
  {
    id: "records",
    label: "调用记录",
    testId: "records-tab",
    icon: ListOrdered,
    description: "按时间区间、业务、模型与状态检索逐笔调用流水与计价明细",
  },
];

const manager = useInvocationManagement(props.client);
const view = ref<InvocationView>(resolveInitialView(props.initialParams));
const records = ref<RecordsExpose>();
const busy = computed(() => manager.state.loadingRecords || manager.state.loadingUsage);
const activeTab = computed(() => navTabs.find((tab) => tab.id === view.value) ?? navTabs[0]!);

let stopWindowOpened: (() => void) | undefined;

function resolveInitialView(params?: DesktopOpenParams): InvocationView {
  const requested = params ? Reflect.get(params, "view") : undefined;
  if (requested === "cli" || requested === "records" || requested === "usage") {
    return requested;
  }
  return "usage";
}

onMounted(async () => {
  stopWindowOpened = manager.client.window.onOpened((params) => {
    const target = resolveInitialView(params);
    void changeView(target);
  });
  try {
    await manager.initialize();
    await Promise.all([manager.loadUsage(), manager.loadOverview(), manager.loadCliQuotas(false)]);
  } catch (error) {
    manager.state.error = error instanceof Error ? error.message : "模块初始化失败";
  }
});

onBeforeUnmount(() => {
  stopWindowOpened?.();
});

async function applyFilters(): Promise<void> {
  try {
    manager.commitFilters();
  } catch (error) {
    manager.state.error = error instanceof Error ? error.message : "筛选条件无效";
    return;
  }
  const tasks: Array<Promise<void> | undefined> = [manager.loadUsage()];
  if (view.value === "records") tasks.push(records.value?.reload());
  await Promise.all(tasks);
}

async function resetFilters(): Promise<void> {
  manager.resetFilters();
  await applyFilters();
}

async function openModelRecords(model: string): Promise<void> {
  manager.updateFilter("model", model);
  manager.updateFilter("status", "");
  manager.commitFilters();
  view.value = "records";
  await nextTick();
  await manager.loadUsage();
}

async function openSceneRecords(scene: string): Promise<void> {
  manager.updateFilter("scene", scene);
  manager.updateFilter("status", "");
  manager.commitFilters();
  view.value = "records";
  await nextTick();
  await manager.loadUsage();
}

async function changeView(next: InvocationView): Promise<void> {
  if (view.value === next) return;
  if (next !== "records") manager.selectInvocation();
  view.value = next;
  await nextTick();
  if (next === "usage" && !manager.state.usage) await manager.loadUsage();
  if (next === "cli" && !manager.state.cliQuotas) await manager.loadCliQuotas(false);
}
</script>

<template>
  <main
    class="invocations-page"
    :class="{ 'detail-open': manager.state.selected && view === 'records' }"
    data-testid="ai-management-invocations"
  >
    <aside class="invocations-nav-rail" aria-label="调用与用量导航">
      <header class="invocations-nav-header">
        <BarChart3 :size="16" aria-hidden="true" />
        <strong>统计与流水</strong>
      </header>

      <div
        class="invocations-nav-tabs"
        role="tablist"
        aria-orientation="vertical"
        aria-label="调用与用量视图"
      >
        <button
          v-for="tab in navTabs"
          :key="tab.id"
          type="button"
          role="tab"
          :data-testid="tab.testId"
          :class="{ active: view === tab.id }"
          :aria-selected="view === tab.id"
          :aria-current="view === tab.id ? 'page' : undefined"
          @click="changeView(tab.id)"
        >
          <component :is="tab.icon" :size="16" aria-hidden="true" />
          <span class="nav-tab-label">{{ tab.label }}</span>
        </button>
      </div>

      <footer class="invocations-nav-footer">
        <span class="nav-scope-status" :class="{ pending: !manager.state.ready }">
          <i aria-hidden="true" />
          <span>北京时间 · 当前账号</span>
        </span>
      </footer>
    </aside>

    <section class="invocations-workspace" role="tabpanel" :aria-label="activeTab.label">
      <header class="workspace-context-bar">
        <div class="workspace-context-title">
          <h2>{{ activeTab.label }}</h2>
          <p>{{ activeTab.description }}</p>
        </div>
      </header>

      <div v-if="view !== 'cli'" class="workspace-filter-wrap">
        <InvocationFilters
          :busy="busy"
          :filters="manager.filters"
          :model-options="manager.modelOptions.value"
          :scene-options="manager.sceneOptions.value"
          :show-status="view === 'records'"
          @apply="applyFilters"
          @preset="manager.applyPreset"
          @reset="resetFilters"
          @update="manager.updateFilter"
        />
        <p v-if="manager.filtersDirty.value" class="pending-filter" role="status">
          筛选条件已修改，点击“查询”后应用
        </p>
      </div>

      <p v-if="manager.state.error" class="page-error workspace-error" role="alert">
        {{ manager.state.error }}
      </p>

      <section
        v-if="manager.state.ready"
        class="view-content"
        :class="{ 'records-mode': view === 'records' }"
      >
        <UsageOverview
          v-if="view === 'usage'"
          :can-read="manager.state.canReadUsage"
          :cli-quotas="manager.state.cliQuotas"
          :cli-quotas-error="manager.state.cliQuotasError"
          :dictionaries="manager.client.enumDictionaries"
          :filters="manager.appliedFilters"
          :loading="manager.state.loadingUsage"
          :loading-cli-quotas="manager.state.loadingCliQuotas"
          :loading-overview="manager.state.loadingOverview"
          :overview="manager.state.overview"
          :overview-error="manager.state.overviewError"
          :usage="manager.state.usage"
          :widget-added="manager.state.widgetAdded"
          @open-cli-settings="manager.openCliSettings"
          @refresh-billing="manager.loadOverview"
          @refresh-cli-quotas="manager.loadCliQuotas(true)"
          @select-model="openModelRecords"
          @select-scene="openSceneRecords"
          @toggle-widget="manager.toggleWidget"
        />

        <div v-else-if="view === 'cli'" class="cli-tab-page" data-testid="cli-tab-page">
          <div v-if="!manager.state.canReadUsage" class="empty-state">
            <strong>无查看用量指南与账单的权限</strong>
            <span>请联系管理员授予 ai.usage 读取权限</span>
          </div>
          <CliAndBillingStrip
            v-else
            :cli-quotas="manager.state.cliQuotas"
            :cli-quotas-error="manager.state.cliQuotasError"
            :loading-cli-quotas="manager.state.loadingCliQuotas"
            :loading-overview="manager.state.loadingOverview"
            mode="full"
            :overview="manager.state.overview"
            :overview-error="manager.state.overviewError"
            :widget-added="manager.state.widgetAdded"
            @open-cli-settings="manager.openCliSettings"
            @refresh-billing="manager.loadOverview"
            @refresh-cli-quotas="manager.loadCliQuotas(true)"
            @toggle-widget="manager.toggleWidget"
          />
        </div>

        <InvocationRecords
          v-else
          ref="records"
          :dictionaries="manager.client.enumDictionaries"
          :query-page="manager.queryInvocations"
          :readable-fields="manager.readableFields.value"
          @select="manager.selectInvocation"
        />
      </section>
      <div v-else class="page-loading" aria-live="polite">正在加载调用数据…</div>
    </section>

    <InvocationDetailDrawer
      :dictionaries="manager.client.enumDictionaries"
      :readable-fields="manager.readableFields.value"
      :row="manager.state.selected"
      @close="manager.selectInvocation()"
    />
  </main>
</template>
