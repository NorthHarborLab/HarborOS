<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  FormModal,
  type AppNavItem,
  type DesktopHostFirewallPolicy,
} from "@mistyberry/desktop-sdk";
import {
  AlertTriangle,
  Ban,
  CircleCheck,
  Info,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldCheck,
  X,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import FirewallPreviewDiffModal from "./components/FirewallPreviewDiffModal.vue";
import FirewallRollbackCountdownModal from "./components/FirewallRollbackCountdownModal.vue";
import FirewallRuleEditorModal from "./components/FirewallRuleEditorModal.vue";
import FirewallRulesGrid from "./components/FirewallRulesGrid.vue";
import FirewallTraffic from "./components/FirewallTraffic.vue";
import { PRIMARY_CHAIN_TABS } from "./definitions/constants";
import { formatPolicyLabel } from "./definitions/formatters";
import { verdict, type RuleFilter } from "./definitions/traffic";
import type { FirewallRuleRow, ScenarioPresetId, ScenarioPresetParams } from "./definitions/types";
import { useFirewallManagement } from "./useFirewallManagement";
import { useFirewallTraffic } from "./useFirewallTraffic";

const manager = useFirewallManagement();
const {
  selectedChain,
  currentChain,
  ruleFilter,
  canManageFirewall,
  actionBusy,
  serverState,
  diffSummary,
} = manager;

const navCollapsed = ref(false);
const rulesGridRef = ref<InstanceType<typeof FirewallRulesGrid>>();

const sampling = computed(
  () =>
    manager.ready.value &&
    manager.canRead.value &&
    !actionBusy.value &&
    !manager.countdown.value.open,
);
const { history, paused, failed, changed, counters } = useFirewallTraffic(
  () => manager.client.hostFirewall.state(),
  serverState,
  selectedChain,
  sampling,
);
const selectedId = ref("");
const selectedRule = computed(() =>
  manager.filteredCurrentRules.value.find(
    (row) => row.id === selectedId.value && row.origin === "server",
  ),
);
const canEdit = computed(() =>
  Boolean(
    currentChain.value?.draftEditable &&
    canManageFirewall.value &&
    !changed.value &&
    !manager.loadingState.value,
  ),
);
const activeChainAvailable = computed(() =>
  Boolean(
    serverState.value?.available &&
    serverState.value.chains.some((c) => c.name === selectedChain.value),
  ),
);
const navChains = computed(() => {
  const order = ["INPUT", "OUTPUT", "FORWARD", "DOCKER-USER"];
  const rank = (name: string) => (order.includes(name) ? order.indexOf(name) : order.length);
  return [...manager.draftChains.value].sort((a, b) => rank(a.name) - rank(b.name));
});

function iconNameFor(name: string): string {
  if (name === "INPUT") return "lucide:arrow-right-to-line";
  if (name === "OUTPUT") return "lucide:arrow-left-from-line";
  if (name.startsWith("DOCKER")) return "lucide:box";
  return "lucide:network";
}

function chainTabLabel(name: string) {
  return PRIMARY_CHAIN_TABS.find((item) => item.name === name)?.label ?? name;
}

function chainHasDraftDiff(name: string): boolean {
  return (
    manager.diffSummary.value.policyChanges.some((p) => p.chain === name) ||
    manager.diffSummary.value.ruleChanges.some((r) => r.chain === name) ||
    manager.diffSummary.value.reorderedChains.includes(name)
  );
}

const navItems = computed<readonly AppNavItem[]>(() =>
  navChains.value.map((chain) => ({
    id: chain.name,
    label: chainTabLabel(chain.name),
    icon: iconNameFor(chain.name),
    badge: chainHasDraftDiff(chain.name)
      ? operationMessage("draftBadge")
      : chain.draftEditable
        ? chain.rules.length
        : undefined,
  })),
);

const activeChainModel = computed({
  get: () => selectedChain.value,
  set: (name: string) => selectChain(name),
});

const filters = computed(() => {
  const counts = { all: currentChain.value?.rules.length ?? 0, allow: 0, block: 0, other: 0 };
  for (const rule of currentChain.value?.rules ?? []) counts[verdict(rule.target)]++;
  const options: { key: RuleFilter; label: string }[] = [
    { key: "all", label: operationMessage("filterAll") },
    { key: "allow", label: operationMessage("filterAllow") },
    { key: "block", label: operationMessage("filterBlock") },
    { key: "other", label: operationMessage("filterOther") },
  ];
  return options
    .filter((o) => o.key !== "other" || counts.other > 0)
    .map((o) => ({ ...o, count: counts[o.key] }));
});
const filtered = computed(() => Boolean(manager.appliedSearch.value) || ruleFilter.value !== "all");
const discardOpen = ref(false);
const refreshAfterDiscard = ref(false);
const locked = computed(() => actionBusy.value || manager.loadingState.value || changed.value);

const compactMedia = window.matchMedia("(max-width: 1120px)");
const compact = ref(compactMedia.matches);
function updateColumns() {
  compact.value = compactMedia.matches;
}

const firewallStatusMeta = computed(() => {
  if (failed.value) return { label: operationMessage("statusReadFailed"), tone: "warning" };
  if (changed.value) return { label: operationMessage("statusConfigChanged"), tone: "warning" };
  if (!manager.firewallAvailable.value) {
    return { label: operationMessage("statusUnavailable"), tone: "danger" as const };
  }
  if (!manager.hostAgentConnected.value) {
    return { label: operationMessage("statusReadonlyDegraded"), tone: "warning" as const };
  }
  return { label: operationMessage("statusRunning"), tone: "success" as const };
});

const policyLabel = computed(() => {
  if (!serverState.value?.chains.some((chain) => chain.name === selectedChain.value))
    return operationMessage("policyDisabled");
  if (currentChain.value?.policy)
    return currentChain.value.policy === "ACCEPT"
      ? operationMessage("policyDefaultAllow")
      : operationMessage("policyDefaultBlock");
  return formatPolicyLabel(selectedChain.value, currentChain.value?.policy);
});

function changePolicy(event: Event) {
  const chain = selectedChain.value;
  if (canEdit.value && (chain === "INPUT" || chain === "OUTPUT"))
    manager.setChainPolicy(
      chain,
      (event.target as HTMLSelectElement).value as DesktopHostFirewallPolicy,
    );
}

function canMoveUp(row: FirewallRuleRow): boolean {
  if (locked.value || filtered.value) return false;
  if (!manager.canMutateRuleInChain(row.chain)) return false;
  return row.index > 1;
}

function canMoveDown(row: FirewallRuleRow): boolean {
  if (locked.value || filtered.value) return false;
  if (!manager.canMutateRuleInChain(row.chain)) return false;
  const total = manager.currentChain.value?.rules.length ?? 0;
  return row.index < total;
}

function canEditRow(row: FirewallRuleRow): boolean {
  if (locked.value) return false;
  return manager.canMutateRuleInChain(row.chain) && row.editable;
}

function canDeleteRow(row: FirewallRuleRow): boolean {
  if (locked.value) return false;
  return manager.canMutateRuleInChain(row.chain);
}

function clearFilters() {
  selectedId.value = "";
  ruleFilter.value = "all";
  manager.searchDraft.value = "";
  manager.appliedSearch.value = "";
}

function selectChain(name: string) {
  if (selectedChain.value === name) return;
  selectedChain.value = name;
  clearFilters();
}

watch(
  [ruleFilter, manager.appliedSearch],
  () => {
    selectedId.value = "";
    void rulesGridRef.value?.reload();
  },
  { flush: "post" },
);

watch(serverState, () => {
  selectedId.value = "";
  if (manager.ready.value && manager.canRead.value) {
    void rulesGridRef.value?.query();
  }
});

function submitSearch() {
  manager.appliedSearch.value = manager.searchDraft.value.trim();
}

function clearSearch() {
  manager.searchDraft.value = "";
  submitSearch();
}

async function handleRefresh() {
  if (diffSummary.value.hasChanges) {
    refreshAfterDiscard.value = true;
    discardOpen.value = true;
    return;
  }
  await Promise.all([manager.refreshSudoStatus(), manager.refreshFromServer()]);
}

async function handleDiscardDraft() {
  discardOpen.value = false;
  if (refreshAfterDiscard.value) {
    if (!(await manager.refreshFromServer())) return;
  } else manager.discardDraft();
  clearFilters();
  await rulesGridRef.value?.reload();
}

async function handleMoveRule(row: FirewallRuleRow, offset: -1 | 1): Promise<void> {
  if (manager.moveRule(row, offset)) {
    await rulesGridRef.value?.query();
  }
}

async function handleConfirmDeleteRule(): Promise<void> {
  if (!locked.value && manager.confirmDeleteRule()) {
    await rulesGridRef.value?.query();
  }
}

async function handleSaveRuleEditor() {
  if (locked.value) return;
  const creating = manager.editorCreating.value;
  if (manager.saveRuleEditor().saved) {
    if (creating) clearFilters();
    await rulesGridRef.value?.query();
  }
}

async function handlePreset(id: ScenarioPresetId, params: ScenarioPresetParams) {
  if (!locked.value && manager.confirmPresetWizard(id, params)) {
    clearFilters();
    await rulesGridRef.value?.reload();
  }
}

async function handleApplyChanges(): Promise<void> {
  if (locked.value) return;
  if (await manager.applyVerifiedChanges()) clearFilters();
}

async function handleConfirmRollbackKeep(): Promise<void> {
  await manager.confirmAppliedRules();
}

async function handleRollbackNow(): Promise<void> {
  await manager.rollbackAppliedRules();
}

onMounted(() => {
  compactMedia.addEventListener("change", updateColumns);
  void manager.initialize();
});

onBeforeUnmount(() => {
  compactMedia.removeEventListener("change", updateColumns);
  manager.dispose();
});
</script>

<template>
  <main class="host-firewall-app" data-testid="host-firewall-app">
    <template v-if="manager.ready.value && manager.canRead.value">
      <AppSidebarLayout
        v-model="activeChainModel"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :content-padding="false"
        :loading="manager.appLoading.visible.value"
        :loading-text="operationMessage('connecting')"
        persistence-key="host-firewall.sidebar"
      >
        <template #sidebar-footer="{ collapsed }">
          <div
            class="fw-protection"
            :class="{ 'is-collapsed': collapsed }"
            :title="operationMessage('antiLockoutBadge')"
            data-testid="anti-lockout-badge"
          >
            <ShieldCheck :size="16" />
            <span v-if="!collapsed">{{ operationMessage("antiLockoutBadge") }}</span>
          </div>
        </template>

        <template #toolbar>
          <strong :data-tone="firewallStatusMeta.tone" class="fw-health">{{
            firewallStatusMeta.label
          }}</strong>
          <label v-if="canEdit && currentChain?.policy" class="fw-policy"
            >{{ operationMessage("defaultPolicyLabel") }}
            <select
              :value="currentChain.policy"
              :data-testid="
                selectedChain === 'INPUT' ? 'input-policy-select' : 'output-policy-select'
              "
              :disabled="actionBusy"
              @change="changePolicy"
            >
              <option value="ACCEPT">{{ operationMessage("filterAllow") }}</option>
              <option value="DROP">{{ operationMessage("filterBlock") }}</option>
            </select>
          </label>
          <span v-else class="hf-muted"
            >{{ policyLabel }} · {{ operationMessage("readonlySuffix") }}</span
          >
          <span class="fw-spacer" />
          <button
            v-if="manager.isSudoElevated.value"
            type="button"
            class="table-row-action"
            :disabled="manager.sudoBusy.value"
            @click="manager.handleRevokeSudo"
          >
            {{ operationMessage("revokeSudoBtn", manager.sudoCountdownLabel.value) }}
          </button>
          <button
            v-else-if="manager.allowSudo.value && canManageFirewall"
            type="button"
            class="table-row-action"
            :disabled="manager.sudoBusy.value"
            data-testid="firewall-sudo-elevate"
            @click="manager.handleManualElevate"
          >
            {{ operationMessage("elevateSudoBtn") }}
          </button>
          <button
            type="button"
            class="button"
            :disabled="manager.loadingState.value || actionBusy"
            data-testid="firewall-refresh-btn"
            @click="handleRefresh"
          >
            <RefreshCw :size="14" />{{ operationMessage("refreshBtn") }}
          </button>
          <button
            v-if="canManageFirewall"
            type="button"
            class="button primary"
            :disabled="!canEdit || actionBusy"
            data-testid="firewall-add-rule-btn"
            @click="manager.openCreateRule"
          >
            <Plus :size="16" />{{ operationMessage("addRuleBtn") }}
          </button>
        </template>

        <div class="fw-main">
          <div v-if="diffSummary.hasChanges" class="fw-line fw-drafts">
            <span>{{ operationMessage("pendingChangesCount", diffSummary.totalChanges) }}</span>
            <span class="fw-spacer" />
            <button
              type="button"
              class="button"
              data-testid="firewall-discard-draft"
              :disabled="actionBusy"
              @click="
                refreshAfterDiscard = false;
                discardOpen = true;
              "
            >
              <RotateCcw :size="14" />{{ operationMessage("discardDraftBtn") }}
            </button>
            <button
              type="button"
              class="button primary"
              data-testid="firewall-preview-apply-btn"
              :disabled="locked || !canManageFirewall"
              @click="manager.runPreviewPreflight(false)"
            >
              <ShieldCheck :size="14" />{{ operationMessage("previewAndApplyBtn") }}
            </button>
          </div>

          <FirewallTraffic
            :chain="chainTabLabel(selectedChain)"
            :history="history"
            :selected="selectedRule"
            :paused="paused"
            :changed="changed"
            :failed="failed"
            :available="activeChainAvailable"
            @clear="selectedId = ''"
            @pause="paused = !paused"
          />

          <div class="fw-line fw-tools">
            <div
              class="fw-filters"
              role="group"
              :aria-label="operationMessage('filterByActionAria')"
            >
              <button
                v-for="item in filters"
                :key="item.key"
                type="button"
                :aria-pressed="ruleFilter === item.key"
                @click="ruleFilter = item.key"
              >
                <CircleCheck v-if="item.key === 'allow'" :size="16" data-kind="allow" />
                <Ban v-if="item.key === 'block'" :size="16" data-kind="block" />
                {{ item.label }} {{ item.count }}
              </button>
            </div>
            <span class="fw-spacer" />
            <form class="hf-search-form" role="search" @submit.prevent="submitSearch">
              <Search :size="14" aria-hidden="true" />
              <input
                v-model="manager.searchDraft.value"
                type="search"
                :placeholder="operationMessage('searchPlaceholder')"
                :aria-label="operationMessage('searchAria')"
                data-testid="firewall-search-input"
                @input="
                  manager.appliedSearch.value = ($event.target as HTMLInputElement).value.trim()
                "
              />
              <button
                v-if="manager.searchDraft.value || manager.appliedSearch.value"
                type="button"
                class="hf-clear-btn"
                :aria-label="operationMessage('clearSearchAria')"
                @click="clearSearch"
              >
                <X :size="14" />
              </button>
            </form>
          </div>

          <FirewallRulesGrid
            ref="rulesGridRef"
            :rows="manager.filteredCurrentRules.value"
            :compact="compact"
            :selected-rule-id="selectedRule?.id"
            :can-manage="canManageFirewall"
            :draft-editable="Boolean(currentChain?.draftEditable)"
            :history="history"
            :counters="counters"
            :can-move-up="canMoveUp"
            :can-move-down="canMoveDown"
            :can-edit-row="canEditRow"
            :can-delete-row="canDeleteRow"
            @select-rule="selectedId = selectedId === $event ? '' : $event"
            @move-rule="handleMoveRule"
            @edit-rule="manager.openEditRule"
            @delete-rule="manager.requestDeleteRule"
          />

          <div class="fw-hint"><Info :size="14" />{{ operationMessage("rateTrendHint") }}</div>
        </div>
      </AppSidebarLayout>
    </template>

    <section v-else-if="manager.ready.value" class="hf-empty-state" role="status">
      <EmptyState icon="lucide:shield-alert" :title="operationMessage('readDenied')" />
    </section>

    <AppLoadingOverlay
      v-if="!manager.ready.value || !manager.canRead.value"
      :visible="manager.appLoading.visible.value"
      :text="operationMessage('connecting')"
    />

    <FormModal
      :open="discardOpen && manager.canRead.value"
      :title="
        refreshAfterDiscard
          ? operationMessage('refreshAndDiscardTitle')
          : operationMessage('discardDraftBtn')
      "
      :maximizable="false"
      :show-reset="false"
      initial-focus="cancel"
      :confirm-text="operationMessage('discardDraftBtn')"
      @cancel="discardOpen = false"
      @confirm="handleDiscardDraft"
    >
      {{ operationMessage("discardConfirmBody", diffSummary.totalChanges) }}
    </FormModal>

    <FirewallRuleEditorModal
      v-model="manager.editorForm.value"
      :open="manager.editorOpen.value"
      :creating="manager.editorCreating.value"
      :start-with-template="manager.startWithTemplate.value"
      :disabled="locked || !canManageFirewall"
      :chains="manager.draftChains.value"
      :busy="manager.actionBusy.value"
      @preset="handlePreset"
      @reset="manager.resetRuleEditor"
      @cancel="manager.editorOpen.value = false"
      @submit="handleSaveRuleEditor"
    />

    <FormModal
      :open="Boolean(manager.deletingRule.value)"
      :title="operationMessage('removeRuleTitle')"
      :maximizable="false"
      :show-reset="false"
      :confirm-text="operationMessage('confirmRemoveBtn')"
      :confirm-disabled="locked || !canManageFirewall"
      initial-focus="cancel"
      @cancel="manager.deletingRule.value = undefined"
      @confirm="handleConfirmDeleteRule"
    >
      <div v-if="manager.deletingRule.value" class="hf-delete-confirm-stack">
        <p class="hf-confirm-lead">
          <code class="hf-inline-code">{{ manager.deletingRule.value.chain }}</code>
          <strong class="hf-num"> #{{ manager.deletingRule.value.index }}</strong>
        </p>
        <p class="hf-confirm-desc">{{ manager.deletingRule.value.humanSummary }}</p>
        <div v-if="manager.deletingRule.value.protected" class="hf-callout-card warning">
          <AlertTriangle :size="16" />
          <span>{{ operationMessage("protectedDeleteNote") }}</span>
        </div>
      </div>
    </FormModal>

    <FirewallPreviewDiffModal
      :open="manager.previewModalOpen.value"
      :loading="manager.previewLoading.value"
      :applying="manager.actionBusy.value"
      :can-manage="canManageFirewall && !changed"
      :ensure-anti-lockout="manager.previewEnsureAntiLockout.value"
      :diff="manager.diffSummary.value"
      :preview="manager.previewResult.value"
      :error-message="manager.previewError.value"
      :preserved-tables="manager.serverState.value?.preservedTables ?? []"
      :preserved-chains="manager.serverState.value?.preservedChains ?? []"
      @cancel="manager.previewModalOpen.value = false"
      @confirm="handleApplyChanges"
      @rerun-with-anti-lockout="manager.runPreviewPreflight($event)"
    />

    <FirewallRollbackCountdownModal
      :snapshot="manager.countdown.value"
      :progress="manager.countdownProgress.value"
      :busy="manager.countdownBusy.value"
      @confirm="handleConfirmRollbackKeep"
      @rollback="handleRollbackNow"
    />
  </main>
</template>
