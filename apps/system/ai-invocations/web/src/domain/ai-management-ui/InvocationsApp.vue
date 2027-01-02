<script setup lang="ts">
import {
  AppIcon,
  AppSidebarLayout,
  EmptyState,
  useAppLoading,
  type AppNavItem,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch, type Directive } from "vue";
import type { connectAi } from "./api";
import CliAndBillingStrip from "./components/CliAndBillingStrip.vue";
import InvocationDetailDrawer from "./components/InvocationDetailDrawer.vue";
import InvocationFilters from "./components/InvocationFilters.vue";
import InvocationRecords from "./components/InvocationRecords.vue";
import UsageOverview from "./components/UsageOverview.vue";
import type { DatePreset } from "./definitions/dateRange";
import type { InvocationView } from "./definitions/types";
import { t, useScopeStatusText } from "./i18n";
import { useInvocationManagement } from "./useInvocationManagement";
import "./style.css";
import "./invocations.css";

interface RecordsExpose {
  query(): Promise<void>;
  reload(): Promise<void>;
}

const props = defineProps<{
  client?: ReturnType<typeof connectAi>;
  initialParams?: DesktopOpenParams;
}>();

const vParentTestid: Directive<HTMLElement, string> = {
  mounted(el, binding) {
    el.closest("button[role='tab']")?.setAttribute("data-testid", binding.value);
  },
  updated(el, binding) {
    el.closest("button[role='tab']")?.setAttribute("data-testid", binding.value);
  },
};

const manager = useInvocationManagement(props.client);
const loading = useAppLoading({ delayMs: 100 });
const { scopeText } = useScopeStatusText();
const view = ref<InvocationView>(resolveInitialView(props.initialParams));
const collapsed = ref(false);
const records = ref<RecordsExpose>();
const busy = computed(() => manager.state.loadingRecords || manager.state.loadingUsage);

const routingAvailable = ref(false);
const routingTarget = { appId: "builtin-ai-routing", intent: "ai.routing.open" };
async function discoverRouting() {
  try {
    const entries = await manager.client.intents.list(routingTarget.intent);
    routingAvailable.value = entries.some((entry) =>
      !entry.isPackage && entry.appId === routingTarget.appId && entry.intentId === routingTarget.intent,
    );
  } catch {
    routingAvailable.value = false;
  }
}
async function openRouting() {
  if (!routingAvailable.value) return;
  try {
    await manager.client.intents.send(routingTarget);
  } catch (error) {
    await manager.feedback.notifyError(error, t("routingUnavailable"));
    await discoverRouting();
  }
}

const limitsAvailable = ref(false);
const limitsIntent = "ai.budgets.open";
const limitsHost = "builtin-ai-limits";

async function discoverLimits() {
  void discoverRouting();
  try {
    const handlers = await manager.client.intents.list(limitsIntent);
    limitsAvailable.value = handlers.some(
      (entry) => entry.appId === limitsHost && entry.intentId === limitsIntent && !entry.isPackage,
    );
  } catch {
    // Older desktop versions may not offer this action.
    limitsAvailable.value = false;
  }
}

async function selectSection(id: string) {
  if (id === "routing") return openRouting();
  if (id === "usage" || id === "cli" || id === "records") {
    view.value = id;
    return;
  }
  if (id !== "limits" || !limitsAvailable.value) return;
  try {
    await manager.client.intents.send({ appId: limitsHost, intent: limitsIntent });
  } catch (error) {
    await manager.feedback.notifyError(error, t("limitsUnavailable"));
    await discoverLimits();
  }
}

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "usage",
    label: t("nav.usage"),
    title: t("nav.usage"),
    icon: "lucide:chart-column",
  },
  {
    id: "cli",
    label: t("nav.cli"),
    title: t("nav.cli"),
    icon: "lucide:gauge",
  },
  {
    id: "records",
    label: t("nav.records"),
    title: t("nav.records"),
    icon: "lucide:list-ordered",
  },
  ...(routingAvailable.value ? [{ id: "routing", label: t("navRouting"), icon: "lucide:route" }] : []),
  ...(limitsAvailable.value
    ? [{ id: "limits", label: t("navLimits"), icon: "lucide:sliders-horizontal" }]
    : []),
]);

let stopWindowOpened: (() => void) | undefined;

function resolveInitialView(params?: DesktopOpenParams): InvocationView {
  const requested = params ? Reflect.get(params, "view") : undefined;
  if (requested === "cli" || requested === "records" || requested === "usage") {
    return requested;
  }
  return "usage";
}

watch(view, async (next, prev) => {
  if (next === prev) return;
  if (next !== "records") manager.selectInvocation();
  await nextTick();
  if (!manager.state.ready) return;
  if (next === "usage" && !manager.state.usage) await manager.loadUsage();
  if (next === "cli" && !manager.state.cliQuotas) await manager.loadCliQuotas(false);
});

onMounted(async () => {
  stopWindowOpened = manager.client.window.onOpened((params) => {
    view.value = resolveInitialView(params);
  });
  try {
    await loading.withLoading(() => manager.initialize(), t("app.loadingData"));
    void discoverLimits();
    await Promise.all([manager.loadUsage(), manager.loadOverview(), manager.loadCliQuotas(false)]);
  } catch (error) {
    await manager.feedback.notifyError(error, t("errors.initFailed"));
  }
});

onBeforeUnmount(() => {
  stopWindowOpened?.();
});

async function applyFilters(): Promise<void> {
  try {
    manager.commitFilters();
  } catch (error) {
    await manager.feedback.notifyError(error, t("errors.invalidFilters"));
    return;
  }
  const tasks: Array<Promise<void> | undefined> = [manager.loadUsage()];
  if (view.value === "records") tasks.push(records.value?.reload());
  await Promise.all(tasks);
}

async function onDateChange(range: {
  startDate: string;
  endDate: string;
  preset: DatePreset;
}): Promise<void> {
  manager.setDateRange(range);
  await applyFilters();
}

async function onFilterUpdate(key: "model" | "status", value: string): Promise<void> {
  manager.updateFilter(key, value);
  await applyFilters();
}

async function resetFilters(): Promise<void> {
  manager.resetFilters();
  await applyFilters();
}

async function openModelRecords(model: string): Promise<void> {
  manager.updateFilter("model", model);
  manager.updateFilter("status", "");
  manager.commitFilters();
  const alreadyRecords = view.value === "records";
  view.value = "records";
  await nextTick();
  const tasks: Array<Promise<void> | undefined> = [manager.loadUsage()];
  if (alreadyRecords) tasks.push(records.value?.reload());
  await Promise.all(tasks);
}
</script>

<template>
  <main
    class="invocations-page"
    :class="{ 'detail-open': Boolean(manager.state.selected && view === 'records') }"
    data-testid="ai-management-invocations"
  >
    <AppSidebarLayout
      :model-value="view"
      @update:model-value="selectSection"
      v-model:collapsed="collapsed"
      collapsible
      persistence-key="ai-invocations.sidebar"
      :items="navItems"
      :loading="loading.visible.value"
      :loading-text="t('app.loadingData')"
      :content-padding="false"
      :aria-label="t('nav.ariaLabel')"
    >
      <template #item="{ item, collapsed: isRailCollapsed }">
        <span
          v-parent-testid="`${item.id}-tab`"
          class="invocations-sidebar-icon"
          aria-hidden="true"
        >
          <AppIcon :name="item.icon || 'lucide:chart-column'" :size="isRailCollapsed ? 18 : 16" />
        </span>
        <span v-if="!isRailCollapsed" class="invocations-sidebar-label">
          {{ item.label }}
        </span>
      </template>

      <template #sidebar-footer="{ collapsed: isRailCollapsed }">
        <div
          class="sidebar-scope-footer"
          :class="{ 'is-collapsed': isRailCollapsed }"
          :title="isRailCollapsed ? scopeText : undefined"
          :aria-label="isRailCollapsed ? scopeText : undefined"
        >
          <span class="nav-scope-status" :class="{ pending: !manager.state.ready }">
            <i aria-hidden="true" />
            <span v-if="!isRailCollapsed" class="nav-scope-text">{{ scopeText }}</span>
          </span>
        </div>
      </template>

      <template #toolbar>
        <InvocationFilters
          v-if="view !== 'cli'"
          :busy="busy"
          :filters="manager.filters"
          :model-options="manager.modelOptions.value"
          :show-status="view === 'records'"
          @date-change="onDateChange"
          @reset="resetFilters"
          @update="onFilterUpdate"
        />
        <div v-else class="cli-toolbar-summary">
          <span class="cli-toolbar-desc">{{ t("nav.cliDesc") }}</span>
          <span class="filter-scope">{{ scopeText }}</span>
        </div>
      </template>

      <section
        v-if="manager.state.ready"
        class="view-content"
        :class="{ 'records-mode': view === 'records' }"
      >
        <UsageOverview
          v-if="view === 'usage'"
          :can-read="manager.state.canReadUsage"
          :cli-quotas="manager.state.cliQuotas"
          :cli-quotas-denied="manager.state.cliQuotasDenied"
          :dictionaries="manager.client.enumDictionaries"
          :filters="manager.appliedFilters"
          :loading="manager.state.loadingUsage"
          :loading-cli-quotas="manager.state.loadingCliQuotas"
          :loading-overview="manager.state.loadingOverview"
          :overview="manager.state.overview"
          :overview-denied="manager.state.overviewDenied"
          :usage="manager.state.usage"
          :widget-added="manager.state.widgetAdded"
          @open-cli-settings="manager.openCliSettings"
          @refresh-billing="manager.loadOverview"
          @refresh-cli-quotas="manager.loadCliQuotas(true)"
          @select-model="openModelRecords"
          @toggle-widget="manager.toggleWidget"
        />

        <div v-else-if="view === 'cli'" class="cli-tab-page" data-testid="cli-tab-page">
          <EmptyState
            v-if="!manager.state.canReadUsage"
            icon="lucide:shield-off"
            :title="t('cli.pageNoPermissionTitle')"
            :description="t('cli.pageNoPermissionDesc')"
          />
          <CliAndBillingStrip
            v-else
            :cli-quotas="manager.state.cliQuotas"
            :cli-quotas-denied="manager.state.cliQuotasDenied"
            :loading-cli-quotas="manager.state.loadingCliQuotas"
            :loading-overview="manager.state.loadingOverview"
            mode="full"
            :overview="manager.state.overview"
            :overview-denied="manager.state.overviewDenied"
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
    </AppSidebarLayout>

    <InvocationDetailDrawer
      :dictionaries="manager.client.enumDictionaries"
      :readable-fields="manager.readableFields.value"
      :row="manager.state.selected"
      @close="manager.selectInvocation()"
    />
  </main>
</template>
