<script setup lang="ts">
import type { DesktopHostFirewallPolicy } from "@mistyberry/desktop-sdk";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import {
  AlertTriangle,
  ArrowLeftFromLine,
  ArrowRightToLine,
  Ban,
  Box,
  CircleCheck,
  LockKeyhole,
  Info,
  Network,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldCheck,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import FirewallTraffic from "./components/FirewallTraffic.vue";
import RuleTrafficCell from "./components/RuleTrafficCell.vue";
import { useFirewallTraffic } from "./useFirewallTraffic";
import { verdict, type RuleFilter } from "./definitions/traffic";
import FirewallPreviewDiffModal from "./components/FirewallPreviewDiffModal.vue";
import FirewallRollbackCountdownModal from "./components/FirewallRollbackCountdownModal.vue";
import FirewallRuleEditorModal from "./components/FirewallRuleEditorModal.vue";
import { hostFirewallColumns } from "./definitions/columns";
import { PAGE_SIZE, PRIMARY_CHAIN_TABS } from "./definitions/constants";
import {
  classifyTargetMeta,
  formatPolicyLabel,
  formatProtocolAndPorts,
  formatScopeCell,
} from "./definitions/formatters";
import type { FirewallRuleRow, ScenarioPresetId, ScenarioPresetParams } from "./definitions/types";
import { useFirewallManagement } from "./useFirewallManagement";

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
const filters = computed(() => {
  const counts = { all: currentChain.value?.rules.length ?? 0, allow: 0, block: 0, other: 0 };
  for (const rule of currentChain.value?.rules ?? []) counts[verdict(rule.target)]++;
  const options: { key: RuleFilter; label: string }[] = [
    { key: "all", label: "全部" },
    { key: "allow", label: "放行" },
    { key: "block", label: "禁行" },
    { key: "other", label: "其他" },
  ];
  return options
    .filter((o) => o.key !== "other" || counts.other > 0)
    .map((o) => ({ ...o, count: counts[o.key] }));
});
const filtered = computed(() => Boolean(manager.appliedSearch.value) || ruleFilter.value !== "all");
const iconFor = (name: string) =>
  name === "INPUT"
    ? ArrowRightToLine
    : name === "OUTPUT"
      ? ArrowLeftFromLine
      : name.startsWith("DOCKER")
        ? Box
        : Network;
const discardOpen = ref(false);
const refreshAfterDiscard = ref(false);
const locked = computed(() => actionBusy.value || manager.loadingState.value || changed.value);

const compactMedia = window.matchMedia("(max-width: 1120px)");
const compact = ref(compactMedia.matches);
function updateColumns() {
  compact.value = compactMedia.matches;
  gridApi.setGridOptions({ columns: hostFirewallColumns(compact.value) });
}
const [RuleGrid, gridApi] = useVbenVxeGrid<FirewallRuleRow>({
  persistenceKey: "host-firewall-rules-grid-v2",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: hostFirewallColumns(compact.value),
    border: "inner",
    stripe: false,
    rowClassName: ({ row }) => (row.id === selectedRule.value?.id ? "fw-selected" : ""),
    height: "100%",
    cellConfig: { height: 46 },
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    proxyConfig: {
      autoLoad: false,
      ajax: {
        query: async ({ page }) => {
          const all = manager.filteredCurrentRules.value;
          const currentPage = Math.max(1, page?.currentPage ?? 1);
          const pageSize = Math.max(1, page?.pageSize ?? PAGE_SIZE);
          const offset = (currentPage - 1) * pageSize;
          return {
            result: all.slice(offset, offset + pageSize),
            page: { total: all.length },
          };
        },
      },
    },
  },
});

const firewallStatusMeta = computed(() => {
  if (failed.value) return { label: "状态读取失败", tone: "warning" };
  if (changed.value) return { label: "配置已变化", tone: "warning" };
  if (!manager.firewallAvailable.value) {
    return { label: "iptables 未就绪", tone: "danger" as const };
  }
  if (!manager.hostAgentConnected.value) {
    return { label: "iptables 只读降级", tone: "warning" as const };
  }
  return { label: "防火墙运行中", tone: "success" as const };
});

function chainTabLabel(name: string) {
  return PRIMARY_CHAIN_TABS.find((item) => item.name === name)?.label ?? name;
}
const policyLabel = computed(() => {
  if (!serverState.value?.chains.some((chain) => chain.name === selectedChain.value))
    return "未启用";
  if (currentChain.value?.policy)
    return currentChain.value.policy === "ACCEPT" ? "默认放行" : "默认禁行";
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
function chainHasDraftDiff(name: string): boolean {
  return (
    manager.diffSummary.value.policyChanges.some((p) => p.chain === name) ||
    manager.diffSummary.value.ruleChanges.some((r) => r.chain === name) ||
    manager.diffSummary.value.reorderedChains.includes(name)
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

async function reloadGridFirstPage(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
}

async function queryGridCurrentPage(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.query();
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
  [selectedChain, ruleFilter, manager.appliedSearch],
  () => {
    selectedId.value = "";
    void reloadGridFirstPage();
  },
  { flush: "post" },
);
watch(serverState, () => {
  selectedId.value = "";
  if (manager.ready.value && manager.canRead.value) void queryGridCurrentPage();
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
  await reloadGridFirstPage();
}
async function handleMoveRule(row: FirewallRuleRow, offset: -1 | 1): Promise<void> {
  if (manager.moveRule(row, offset)) {
    await queryGridCurrentPage();
  }
}

async function handleConfirmDeleteRule(): Promise<void> {
  if (!locked.value && manager.confirmDeleteRule()) {
    await queryGridCurrentPage();
  }
}

async function handleSaveRuleEditor() {
  if (locked.value) return;
  const creating = manager.editorCreating.value;
  if (manager.saveRuleEditor().saved) {
    if (creating) clearFilters();
    await queryGridCurrentPage();
  }
}
async function handlePreset(id: ScenarioPresetId, params: ScenarioPresetParams) {
  if (!locked.value && manager.confirmPresetWizard(id, params)) {
    clearFilters();
    await reloadGridFirstPage();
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

watch(
  () => manager.ready.value && manager.canRead.value,
  async (ready) => {
    if (ready) await reloadGridFirstPage();
  },
  { flush: "post" },
);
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
    <FeedbackToast :notice="manager.toast.value" @dismiss="manager.dismissToast" />

    <template v-if="manager.ready.value && manager.canRead.value">
      <aside class="fw-nav">
        <h2>规则管理</h2>
        <nav aria-label="规则链">
          <button
            v-for="chain in navChains"
            :key="chain.name"
            type="button"
            :aria-label="chainTabLabel(chain.name)"
            :aria-current="selectedChain === chain.name ? 'page' : undefined"
            :data-testid="`chain-tab-${chain.name}`"
            @click="selectChain(chain.name)"
          >
            <component :is="iconFor(chain.name)" :size="16" />
            <span>{{ chainTabLabel(chain.name) }}</span>
            <span v-if="chainHasDraftDiff(chain.name)" class="fw-dirty">草稿</span>
            <LockKeyhole v-else-if="!chain.draftEditable" :size="14" aria-label="只读" />
            <span v-else>{{ chain.rules.length }}</span>
          </button>
        </nav>
        <div class="fw-protection" data-testid="anti-lockout-badge">
          <ShieldCheck :size="16" /> 管理连接保护
        </div>
      </aside>
      <div class="fw-main">
        <header class="fw-line fw-top">
          <strong :data-tone="firewallStatusMeta.tone" class="fw-health">{{
            firewallStatusMeta.label
          }}</strong>
          <label v-if="canEdit && currentChain?.policy" class="fw-policy"
            >默认策略
            <select
              :value="currentChain.policy"
              :data-testid="
                selectedChain === 'INPUT' ? 'input-policy-select' : 'output-policy-select'
              "
              :disabled="actionBusy"
              @change="changePolicy"
            >
              <option value="ACCEPT">放行</option>
              <option value="DROP">禁行</option>
            </select>
          </label>
          <span v-else class="hf-muted">{{ policyLabel }} · 只读</span>
          <span class="fw-spacer" />
          <button
            v-if="manager.isSudoElevated.value"
            type="button"
            class="table-row-action"
            :disabled="manager.sudoBusy.value"
            @click="manager.handleRevokeSudo"
          >
            退出提权 {{ manager.sudoCountdownLabel.value }}
          </button>
          <button
            v-else-if="manager.allowSudo.value && canManageFirewall"
            type="button"
            class="table-row-action"
            :disabled="manager.sudoBusy.value"
            data-testid="firewall-sudo-elevate"
            @click="manager.handleManualElevate"
          >
            Sudo 提权
          </button>
          <button
            type="button"
            class="button"
            :disabled="manager.loadingState.value || actionBusy"
            data-testid="firewall-refresh-btn"
            @click="handleRefresh"
          >
            <RefreshCw :size="14" />刷新
          </button>
          <button
            v-if="canManageFirewall"
            type="button"
            class="button primary"
            :disabled="!canEdit || actionBusy"
            data-testid="firewall-add-rule-btn"
            @click="manager.openCreateRule"
          >
            <Plus :size="16" />新增规则
          </button>
        </header>
        <div v-if="diffSummary.hasChanges" class="fw-line fw-drafts">
          <span>{{ diffSummary.totalChanges }} 项变更待应用</span>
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
            <RotateCcw :size="14" />放弃草稿
          </button>
          <button
            type="button"
            class="button primary"
            data-testid="firewall-preview-apply-btn"
            :disabled="locked || !canManageFirewall"
            @click="manager.runPreviewPreflight(false)"
          >
            <ShieldCheck :size="14" />预检并应用变更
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
          <div class="fw-filters" role="group" aria-label="按动作筛选">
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
              @input="
                manager.appliedSearch.value = ($event.target as HTMLInputElement).value.trim()
              "
              placeholder="规则名称、IP 或端口"
              aria-label="搜索防火墙规则"
              data-testid="firewall-search-input"
            />
            <button
              v-if="manager.searchDraft.value || manager.appliedSearch.value"
              type="button"
              class="hf-clear-btn"
              aria-label="清空搜索"
              @click="clearSearch"
            >
              <X :size="14" />
            </button>
          </form>
        </div>
        <section class="hf-grid-wrap" aria-label="防火墙规则列表">
          <RuleGrid>
            <template #index="{ row }">
              <div class="hf-index-cell hf-num">
                <span>{{ row.index }}</span>
                <span v-if="row.origin === 'draft-added'" class="hf-origin-tag" data-tone="success">
                  新增
                </span>
                <span
                  v-else-if="row.origin === 'draft-edited'"
                  class="hf-origin-tag"
                  data-tone="warning"
                >
                  已改
                </span>
              </div>
            </template>

            <template #summary="{ row }">
              <div class="hf-summary-line">
                <span class="hf-summary-title">{{
                  row.comment?.replace(/^场景向导: /, "") || row.humanSummary
                }}</span>
                <ShieldCheck
                  v-if="row.protected && currentChain?.draftEditable"
                  :size="14"
                  aria-label="连接保护"
                />
              </div>
            </template>
            <template #target="{ row }">
              <span class="fw-verdict" :data-kind="verdict(row.target)">
                <CircleCheck v-if="verdict(row.target) === 'allow'" :size="16" />
                <Ban v-else-if="verdict(row.target) === 'block'" :size="16" />
                {{ classifyTargetMeta(row.target).shortLabel }}
              </span>
            </template>
            <template #protocolPort="{ row }">
              <div class="hf-two-line-cell">
                <span>{{ formatProtocolAndPorts(row).primary }}</span>
                <small v-if="compact" class="hf-muted">{{
                  row.chain === "OUTPUT"
                    ? row.destination || "任意目标"
                    : formatScopeCell(row).primary
                }}</small>
              </div>
            </template>
            <template #scope="{ row }">
              <div class="hf-two-line-cell">
                <span>{{ formatScopeCell(row).primary }}</span>
                <small
                  v-if="row.inInterface || row.outInterface || row.destination"
                  class="hf-muted"
                  >{{ formatScopeCell(row).secondary }}</small
                >
              </div>
            </template>
            <template #traffic="{ row }">
              <RuleTrafficCell
                :row="row"
                :history="history"
                :counter="counters.get(row.id)"
                :active="selectedRule?.id === row.id"
                @select="selectedId = selectedId === row.id ? '' : row.id"
              />
            </template>
            <template #actions="{ row }">
              <div
                v-if="canManageFirewall && currentChain?.draftEditable"
                class="table-row-actions"
              >
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="!canMoveUp(row)"
                  @click="handleMoveRule(row, -1)"
                >
                  上移
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="!canMoveDown(row)"
                  @click="handleMoveRule(row, 1)"
                >
                  下移
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="!canEditRow(row)"
                  @click="manager.openEditRule(row)"
                >
                  编辑
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  :disabled="!canDeleteRow(row)"
                  @click="manager.requestDeleteRule(row)"
                >
                  删除
                </button>
              </div>
              <span v-else class="hf-muted">只读</span>
            </template>
          </RuleGrid>
        </section>
        <div class="fw-hint"><Info :size="14" />点击命中速率查看单条规则趋势</div>
      </div>
    </template>

    <section v-else class="hf-empty-state" role="status">
      {{
        manager.ready.value
          ? "当前账号没有宿主机防火墙查看权限 (host.firewall/read)"
          : "正在连接工作台…"
      }}
    </section>

    <FormModal
      :open="discardOpen && manager.canRead.value"
      :title="refreshAfterDiscard ? '刷新并放弃草稿' : '放弃草稿'"
      :maximizable="false"
      :show-reset="false"
      initial-focus="cancel"
      confirm-text="放弃草稿"
      @cancel="discardOpen = false"
      @confirm="handleDiscardDraft"
    >
      将丢弃 {{ diffSummary.totalChanges }} 项未应用的变更。宿主机当前生效的规则不受影响。
    </FormModal>
    <!-- Visual Rule Add/Edit FormModal -->
    <FirewallRuleEditorModal
      v-model="manager.editorForm.value"
      :open="manager.editorOpen.value"
      :creating="manager.editorCreating.value"
      :start-with-template="manager.startWithTemplate.value"
      :disabled="locked || !canManageFirewall"
      :chains="manager.draftChains.value"
      @preset="handlePreset"
      :busy="manager.actionBusy.value"
      @reset="manager.resetRuleEditor"
      @cancel="manager.editorOpen.value = false"
      @submit="handleSaveRuleEditor"
    />

    <!-- Delete Rule Confirmation FormModal -->
    <FormModal
      :open="Boolean(manager.deletingRule.value)"
      title="移除防火墙规则草稿"
      :maximizable="false"
      :show-reset="false"
      confirm-text="确认移除"
      :confirm-disabled="locked || !canManageFirewall"
      initial-focus="cancel"
      @cancel="manager.deletingRule.value = undefined"
      @confirm="handleConfirmDeleteRule"
    >
      <div v-if="manager.deletingRule.value" class="hf-delete-confirm-stack">
        <p class="hf-confirm-lead">
          确认从
          <code class="hf-inline-code">{{ manager.deletingRule.value.chain }}</code>
          链草稿中移除第
          <strong class="hf-num">#{{ manager.deletingRule.value.index }}</strong>
          条规则？
        </p>
        <p class="hf-confirm-desc">{{ manager.deletingRule.value.humanSummary }}</p>
        <div
          v-if="manager.deletingRule.value.protected"
          class="hf-alert-banner warning"
          role="alert"
        >
          <AlertTriangle :size="16" />
          <span>
            该规则属于本机回环或已建立连接回包保护规则。若同时将默认策略设为丢弃（DROP），后续预检阶段会触发防自锁死保护提醒。
          </span>
        </div>
      </div>
    </FormModal>

    <!-- Preflight Diff & Anti-Lockout Review FormModal -->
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

    <!-- Non-Dismissible 30-Second Anti-Lockout Countdown Confirmation Dialog -->
    <FirewallRollbackCountdownModal
      :snapshot="manager.countdown.value"
      :progress="manager.countdownProgress.value"
      :busy="manager.countdownBusy.value"
      @confirm="handleConfirmRollbackKeep"
      @rollback="handleRollbackNow"
    />
  </main>
</template>
