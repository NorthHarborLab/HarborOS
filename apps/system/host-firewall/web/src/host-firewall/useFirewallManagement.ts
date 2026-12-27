import { operationMessage } from "../operationMessages";
import {
  createDesktopClient,
  type DesktopHostFirewallPolicy,
  type DesktopHostFirewallPreviewResult,
  type DesktopHostFirewallState,
  type DesktopOpenParams,
  type DesktopPrefillFirewallPortIntent,
  type DesktopSudoStatus,
} from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { computed, ref, watch } from "vue";
import {
  clearCachedRollbackToken,
  computeSudoRemainingSeconds,
  errorMessage,
  executeWithSudoAutoElevation,
  formatCountdownMmSs,
  isUserCancelledError,
  readCachedRollbackToken,
  saveCachedRollbackToken,
} from "./api";
import { sameConfiguration, verdict, type RuleFilter } from "./definitions/traffic";
import {
  computeCountdownProgress,
  createIdleCountdownState,
  recoverCountdownFromState,
  startCountdownFromApply,
  tickCountdown,
} from "./definitions/countdown";
import {
  buildMutationInput,
  cloneDraftChains,
  computeFirewallDiff,
  createEmptyRuleForm,
  createPrefilledRuleForm,
  editorFormToRuleRow,
  formatProtectionBadgeText,
  normalizeStateToDraftChains,
  parseFirewallPrefillIntent,
  reindexChainRules,
  ruleRowToEditorForm,
  ruleSemanticFingerprint,
  validateRuleEditorForm,
} from "./definitions/formatters";
import {
  FIREWALL_ACTION_MANAGE,
  FIREWALL_ACTION_READ,
  FIREWALL_RESOURCE,
} from "./definitions/permissions";
import { applyPresetToChains, buildScenarioPresetRules } from "./definitions/presets";
import type {
  FirewallChainDraft,
  FirewallRuleRow,
  RollbackCountdownSnapshot,
  RuleEditorFormModel,
  ScenarioPresetId,
  ScenarioPresetParams,
} from "./definitions/types";

export function useFirewallManagement() {
  const client = createDesktopClient();
  const theme = bindModuleTheme(client);

  const ready = ref(false);
  const loadingState = ref(false);
  const actionBusy = ref(false);
  const sudoBusy = ref(false);

  const canRead = ref(false);
  const canManagePermission = ref(false);

  const serverState = ref<DesktopHostFirewallState>();
  const baselineChains = ref<FirewallChainDraft[]>([]);
  const draftChains = ref<FirewallChainDraft[]>([]);

  const selectedChain = ref<string>("INPUT");
  const searchDraft = ref("");
  const appliedSearch = ref("");

  const sudoStatus = ref<DesktopSudoStatus>();
  const nowMs = ref(Date.now());

  // Toast feedback
  const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
  let toastSeq = 0;
  let toastTimer: number | undefined;

  function notify(message: string, kind: "success" | "error" = "success"): void {
    toast.value = { id: ++toastSeq, type: kind, message };
    if (toastTimer !== undefined) window.clearTimeout(toastTimer);
    toastTimer = window.setTimeout(() => {
      toast.value = undefined;
    }, 4_500);
  }

  function dismissToast(): void {
    toast.value = undefined;
  }

  // Rule Editor Modal state
  const editorOpen = ref(false);
  const editorCreating = ref(true);
  const editingRule = ref<FirewallRuleRow | undefined>();
  const editorForm = ref<RuleEditorFormModel>(createEmptyRuleForm("INPUT"));
  const editorSnapshot = ref<RuleEditorFormModel>(createEmptyRuleForm("INPUT"));

  // Delete Rule Confirmation Modal state
  const deletingRule = ref<FirewallRuleRow | undefined>();

  const startWithTemplate = ref(false);
  const ruleFilter = ref<RuleFilter>("all");

  // Preflight Diff Review Modal state
  const previewModalOpen = ref(false);
  const previewLoading = ref(false);
  const previewEnsureAntiLockout = ref(false);
  const previewResult = ref<DesktopHostFirewallPreviewResult | undefined>();
  const previewError = ref<string>("");

  // 30-second Dead-Man's Switch Rollback Countdown Modal state
  const countdown = ref<RollbackCountdownSnapshot>(createIdleCountdownState());
  const countdownBusy = ref(false);

  let sudoTicker: number | undefined;
  let countdownTicker: number | undefined;
  let expiryRefreshTimer: number | undefined;
  let stopPermissionWatch: (() => void) | undefined;
  let stopWindowOpened: (() => void) | undefined;
  let pendingPrefillIntent: DesktopPrefillFirewallPortIntent | null = null;

  const sudoRemainingSeconds = computed(() =>
    computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
  );
  const isSudoElevated = computed(() =>
    Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
  );
  const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));
  const allowSudo = computed(() =>
    sudoStatus.value !== undefined
      ? Boolean(sudoStatus.value.allowSudo)
      : Boolean(serverState.value?.canManage),
  );

  const canManageFirewall = computed(() =>
    Boolean(
      canRead.value &&
      canManagePermission.value &&
      serverState.value?.canManage &&
      serverState.value.available &&
      serverState.value.hostAgentConnected &&
      !serverState.value.pendingRollback.active,
    ),
  );

  const hostAgentConnected = computed(() => Boolean(serverState.value?.hostAgentConnected));
  const firewallAvailable = computed(() => Boolean(serverState.value?.available));
  const protectionBadgeText = computed(() => formatProtectionBadgeText(serverState.value));

  const diffSummary = computed(() => computeFirewallDiff(baselineChains.value, draftChains.value));

  const currentChain = computed<FirewallChainDraft | undefined>(
    () => draftChains.value.find((c) => c.name === selectedChain.value) ?? draftChains.value[0],
  );

  const filteredCurrentRules = computed<FirewallRuleRow[]>(() => {
    const chain = currentChain.value;
    if (!chain) return [];
    const kw = appliedSearch.value.trim().toLowerCase();
    return chain.rules.filter((rule) => {
      if (ruleFilter.value !== "all" && verdict(rule.target) !== ruleFilter.value) return false;
      if (!kw) return true;
      const fields = [
        rule.humanSummary,
        rule.target,
        rule.protocol,
        rule.source ?? "",
        rule.destination ?? "",
        rule.destinationPorts ?? "",
        rule.sourcePorts ?? "",
        rule.inInterface ?? "",
        rule.outInterface ?? "",
        rule.comment ?? "",
        rule.rawSpec,
      ];
      return fields.some((item) => item.toLowerCase().includes(kw));
    });
  });

  const countdownProgress = computed(() => computeCountdownProgress(countdown.value));

  watch(
    () => diffSummary.value.hasChanges,
    (dirty) => {
      if (!ready.value) return;
      void client.window.setDirty(dirty).catch(() => undefined);
    },
  );

  function syncSudoTicker(): void {
    const active = Boolean(sudoStatus.value?.elevated);
    if (active && sudoTicker === undefined) {
      nowMs.value = Date.now();
      sudoTicker = window.setInterval(() => {
        nowMs.value = Date.now();
      }, 1_000);
    } else if (!active && sudoTicker !== undefined) {
      window.clearInterval(sudoTicker);
      sudoTicker = undefined;
    }
  }

  function stopCountdownTicker(): void {
    if (countdownTicker !== undefined) {
      window.clearInterval(countdownTicker);
      countdownTicker = undefined;
    }
  }

  function startCountdownTicker(): void {
    stopCountdownTicker();
    countdownTicker = window.setInterval(() => {
      const next = tickCountdown(countdown.value, Date.now());
      const justExpired = !countdown.value.expired && next.expired;
      countdown.value = next;
      if (justExpired) {
        stopCountdownTicker();
        clearCachedRollbackToken();
        notify(operationMessage("rollbackTimeout"), "error");
        if (expiryRefreshTimer !== undefined) window.clearTimeout(expiryRefreshTimer);
        expiryRefreshTimer = window.setTimeout(() => {
          void refreshFromServer();
        }, 1_200);
      }
    }, 250);
  }

  function applySudoStatus(next: DesktopSudoStatus): void {
    nowMs.value = Date.now();
    sudoStatus.value = next;
    syncSudoTicker();
  }

  async function refreshSudoStatus(): Promise<void> {
    try {
      const status = await client.sudo.status();
      applySudoStatus(status);
    } catch {
      // Non-fatal fallback to read-only state
    }
  }

  async function refreshPermissions(): Promise<void> {
    const [readAllowed, manageAllowed] = await Promise.all([
      client.permissions.can(FIREWALL_RESOURCE, FIREWALL_ACTION_READ),
      client.permissions.can(FIREWALL_RESOURCE, FIREWALL_ACTION_MANAGE),
    ]);
    const gainedRead = ready.value && !canRead.value && readAllowed;
    canRead.value = readAllowed;
    canManagePermission.value = manageAllowed;
    if (!readAllowed || !manageAllowed) {
      editorOpen.value = false;
      deletingRule.value = undefined;
      previewModalOpen.value = false;
    }
    if (!readAllowed) {
      serverState.value = undefined;
      baselineChains.value = [];
      draftChains.value = [];
    } else if (gainedRead) await refreshFromServer();
  }

  function syncStateFromServer(nextState: DesktopHostFirewallState): void {
    serverState.value = nextState;
    const normalized = normalizeStateToDraftChains(nextState);
    baselineChains.value = cloneDraftChains(normalized);
    draftChains.value = cloneDraftChains(normalized);

    // Auto-recover 30s dead-man's switch confirmation dialog if server has pending rollback
    if (nextState.pendingRollback?.active) {
      const recovered = recoverCountdownFromState(nextState, readCachedRollbackToken(), Date.now());
      if (recovered.open) {
        countdown.value = recovered;
        startCountdownTicker();
      }
    } else if (countdown.value.open) {
      stopCountdownTicker();
      clearCachedRollbackToken();
      countdown.value = createIdleCountdownState();
    }
  }

  async function refreshFromServer(): Promise<boolean> {
    loadingState.value = true;
    try {
      const state = await client.hostFirewall.state();
      if (!canRead.value) return false;
      syncStateFromServer(state);
      return true;
    } catch (error) {
      notify(errorMessage(error, "读取宿主机 iptables 防火墙状态失败"), "error");
      return false;
    } finally {
      loadingState.value = false;
    }
  }

  function discardDraft(): void {
    draftChains.value = cloneDraftChains(baselineChains.value);
    notify(operationMessage("draftDiscarded"));
  }

  function setChainPolicy(chainName: "INPUT" | "OUTPUT", policy: DesktopHostFirewallPolicy): void {
    if (!canMutateRuleInChain(chainName)) return;
    draftChains.value = draftChains.value.map((chain) =>
      chain.name === chainName ? { ...chain, policy } : chain,
    );
  }

  function canMutateRuleInChain(chainName: string): boolean {
    if (!canManageFirewall.value) return false;
    const chain = draftChains.value.find((c) => c.name === chainName);
    return Boolean(chain?.draftEditable);
  }

  function moveRule(row: FirewallRuleRow, offset: -1 | 1): boolean {
    if (!canMutateRuleInChain(row.chain)) return false;
    let moved = false;
    draftChains.value = draftChains.value.map((chain) => {
      if (chain.name !== row.chain) return chain;
      const idx = chain.rules.findIndex((item) => item.id === row.id);
      const targetIdx = idx + offset;
      if (idx < 0 || targetIdx < 0 || targetIdx >= chain.rules.length) return chain;
      const nextRules = [...chain.rules];
      const current = nextRules[idx];
      const neighbor = nextRules[targetIdx];
      if (!current || !neighbor) return chain;
      nextRules[idx] = neighbor;
      nextRules[targetIdx] = current;
      moved = true;
      return {
        ...chain,
        rules: reindexChainRules(nextRules, chain.name),
      };
    });
    return moved;
  }

  function requestDeleteRule(row: FirewallRuleRow): void {
    if (!canMutateRuleInChain(row.chain)) return;
    deletingRule.value = row;
  }

  function confirmDeleteRule(): boolean {
    const target = deletingRule.value;
    if (!target || !canMutateRuleInChain(target.chain)) return false;
    draftChains.value = draftChains.value.map((chain) => {
      if (chain.name !== target.chain) return chain;
      const nextRules = chain.rules.filter((item) => item.id !== target.id);
      return {
        ...chain,
        rules: reindexChainRules(nextRules, chain.name),
      };
    });
    deletingRule.value = undefined;
    notify(operationMessage("ruleRemoved", target.chain, target.index));
    return true;
  }

  function openCreateRule(): void {
    if (!canMutateRuleInChain(selectedChain.value)) return;
    const defaultChain = selectedChain.value === "OUTPUT" ? "OUTPUT" : "INPUT";
    startWithTemplate.value = defaultChain === "INPUT";
    const blank: RuleEditorFormModel = {
      ...createEmptyRuleForm(defaultChain),
      servicePreset: "custom",
      destinationPorts: "",
    };
    editorCreating.value = true;
    editingRule.value = undefined;
    editorForm.value = { ...blank, connectionStates: [] };
    editorSnapshot.value = { ...blank, connectionStates: [] };
    editorOpen.value = true;
  }

  function openPrefilledCreateRule(intent: DesktopPrefillFirewallPortIntent): boolean {
    if (!canRead.value || actionBusy.value || countdown.value.open) return false;
    if (!canMutateRuleInChain("INPUT")) {
      notify(operationMessage("manageDenied"), "error");
      return false;
    }
    startWithTemplate.value = false;
    previewModalOpen.value = false;
    deletingRule.value = undefined;
    selectedChain.value = "INPUT";

    const prefilled = createPrefilledRuleForm(intent, "INPUT");
    editorCreating.value = true;
    editingRule.value = undefined;
    editorForm.value = { ...prefilled, connectionStates: [] };
    editorSnapshot.value = { ...prefilled, connectionStates: [] };
    editorOpen.value = true;
    return true;
  }

  function handleIncomingWindowParams(params?: DesktopOpenParams | null): void {
    const prefill = parseFirewallPrefillIntent(params);
    if (!prefill) return;
    if (!ready.value) {
      pendingPrefillIntent = prefill;
      return;
    }
    openPrefilledCreateRule(prefill);
  }

  function openEditRule(row: FirewallRuleRow): void {
    if (!canMutateRuleInChain(row.chain) || !row.editable) return;
    const mapped = ruleRowToEditorForm(row);
    startWithTemplate.value = false;
    editorCreating.value = false;
    editingRule.value = row;
    editorForm.value = { ...mapped, connectionStates: [...mapped.connectionStates] };
    editorSnapshot.value = { ...mapped, connectionStates: [...mapped.connectionStates] };
    editorOpen.value = true;
  }

  function resetRuleEditor(): void {
    editorForm.value = {
      ...editorSnapshot.value,
      connectionStates: [...editorSnapshot.value.connectionStates],
    };
  }

  function saveRuleEditor(): { saved: boolean; targetChain?: string } {
    if (!canMutateRuleInChain(editorForm.value.chain)) return { saved: false };
    const errors = validateRuleEditorForm(editorForm.value);
    if (Object.keys(errors).length > 0) {
      return { saved: false };
    }
    const existing = editorCreating.value ? undefined : editingRule.value;
    const built = editorFormToRuleRow(editorForm.value, existing);
    const original = baselineChains.value
      .find((c) => c.name === built.chain)
      ?.rules.find((r) => r.id === built.id);
    if (original && ruleSemanticFingerprint(original) === ruleSemanticFingerprint(built)) {
      Object.assign(built, original);
    }

    draftChains.value = draftChains.value.map((chain) => {
      if (existing && existing.chain !== built.chain && chain.name === existing.chain) {
        return {
          ...chain,
          rules: reindexChainRules(
            chain.rules.filter((r) => r.id !== existing.id),
            chain.name,
          ),
        };
      }
      if (chain.name !== built.chain) return chain;
      let nextRules: FirewallRuleRow[];
      if (existing && existing.chain === built.chain) {
        nextRules = chain.rules.map((r) => (r.id === existing.id ? built : r));
      } else if (editorForm.value.placement === "prepend") {
        nextRules = [built, ...chain.rules];
      } else {
        nextRules = [...chain.rules, built];
      }
      return {
        ...chain,
        rules: reindexChainRules(nextRules, chain.name),
      };
    });

    const targetChain = built.chain;
    selectedChain.value = targetChain;
    editorOpen.value = false;
    editingRule.value = undefined;
    notify(
      editorCreating.value
        ? `已在 ${targetChain} 链生成规则草稿：${built.humanSummary}`
        : `已更新 ${targetChain} 链规则草稿：${built.humanSummary}`,
    );
    return { saved: true, targetChain };
  }

  function confirmPresetWizard(presetId: ScenarioPresetId, params: ScenarioPresetParams): boolean {
    const outcome = buildScenarioPresetRules(presetId, params);
    if (!canMutateRuleInChain(outcome.targetChain) || outcome.validationError) return false;
    const { chains, addedCount } = applyPresetToChains(draftChains.value, outcome);
    if (!addedCount) {
      notify(operationMessage("duplicate"));
      editorOpen.value = false;
      return false;
    }
    draftChains.value = chains;
    selectedChain.value = outcome.targetChain;
    editorOpen.value = false;
    notify(operationMessage("rulesAdded", addedCount));
    return true;
  }

  async function runPreviewPreflight(ensureAntiLockout = false): Promise<void> {
    if (!canManageFirewall.value || previewLoading.value || !diffSummary.value.hasChanges) return;
    previewResult.value = undefined;
    previewEnsureAntiLockout.value = ensureAntiLockout;
    previewModalOpen.value = true;
    previewLoading.value = true;
    previewError.value = "";
    try {
      const mutation = buildMutationInput(draftChains.value, { ensureAntiLockout });
      previewResult.value = await client.hostFirewall.preview(mutation);
    } catch (error) {
      previewResult.value = undefined;
      previewError.value = errorMessage(error, "防火墙规则编译与防自锁死预检失败");
    } finally {
      previewLoading.value = false;
    }
  }

  async function applyVerifiedChanges(): Promise<boolean> {
    if (actionBusy.value || previewLoading.value || !canManageFirewall.value) return false;
    if (
      !previewResult.value ||
      !previewResult.value.valid ||
      previewResult.value.blockingReasons.length > 0 ||
      !previewResult.value.antiLockoutPassed
    ) {
      notify(operationMessage("lockoutCheck"), "error");
      return false;
    }
    actionBusy.value = true;
    try {
      const mutation = buildMutationInput(draftChains.value, {
        ensureAntiLockout: previewEnsureAntiLockout.value,
      });
      const result = await executeWithSudoAutoElevation({
        isCurrentlyElevated: () => isSudoElevated.value,
        requestElevation: (reason) => client.sudo.requestElevation(reason),
        onElevated: applySudoStatus,
        reason: "应用宿主机 iptables 防火墙规则并启动 30 秒防锁死保护",
        operation: async () => {
          // A paused graph cannot detect concurrent rule changes during the Sudo prompt.
          const current = await client.hostFirewall.state();
          if (
            !serverState.value ||
            !canManageFirewall.value ||
            !current.canManage ||
            !current.available ||
            !current.hostAgentConnected ||
            current.pendingRollback.active ||
            !sameConfiguration(serverState.value.chains, current.chains)
          ) {
            throw new Error("宿主机状态已变化，请刷新后重新核对规则");
          }
          return client.hostFirewall.apply(mutation);
        },
      });

      saveCachedRollbackToken(result.rollbackToken, result.expiresAt);
      previewModalOpen.value = false;

      // Sync state from apply response without prematurely closing countdown
      serverState.value = result.state;
      const normalized = normalizeStateToDraftChains(result.state);
      baselineChains.value = cloneDraftChains(normalized);
      draftChains.value = cloneDraftChains(normalized);

      countdown.value = startCountdownFromApply(result, Date.now());
      startCountdownTicker();
      return true;
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "应用防火墙规则失败"), "error");
      }
      return false;
    } finally {
      actionBusy.value = false;
    }
  }

  async function confirmAppliedRules(): Promise<boolean> {
    const token = countdown.value.rollbackToken;
    if (!token || countdownBusy.value) return false;
    countdownBusy.value = true;
    try {
      const res = await executeWithSudoAutoElevation({
        isCurrentlyElevated: () => isSudoElevated.value,
        requestElevation: (reason) => client.sudo.requestElevation(reason),
        onElevated: applySudoStatus,
        reason: "确认保留新生效的宿主机 iptables 防火墙规则",
        operation: () => client.hostFirewall.confirm(token),
      });

      stopCountdownTicker();
      clearCachedRollbackToken();
      countdown.value = createIdleCountdownState();
      if (res.state) {
        syncStateFromServer(res.state);
      } else {
        await refreshFromServer();
      }
      notify(operationMessage("confirmed"));
      return true;
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "确认保留新防火墙规则失败"), "error");
      }
      return false;
    } finally {
      countdownBusy.value = false;
    }
  }

  async function rollbackAppliedRules(): Promise<boolean> {
    if (countdownBusy.value) return false;
    const token = countdown.value.rollbackToken ?? undefined;
    countdownBusy.value = true;
    try {
      const res = await executeWithSudoAutoElevation({
        isCurrentlyElevated: () => isSudoElevated.value,
        requestElevation: (reason) => client.sudo.requestElevation(reason),
        onElevated: applySudoStatus,
        reason: "立即回滚宿主机 iptables 防火墙至上一份安全快照",
        operation: () => client.hostFirewall.rollback(token),
      });

      stopCountdownTicker();
      clearCachedRollbackToken();
      countdown.value = createIdleCountdownState();
      if (res.state) {
        syncStateFromServer(res.state);
      } else {
        await refreshFromServer();
      }
      notify(operationMessage("restored"));
      return true;
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "立即回滚防火墙规则失败"), "error");
      }
      return false;
    } finally {
      countdownBusy.value = false;
    }
  }

  async function handleManualElevate(): Promise<void> {
    if (sudoBusy.value) return;
    sudoBusy.value = true;
    try {
      const next = await client.sudo.requestElevation("管理宿主机 iptables 防火墙规则");
      applySudoStatus(next);
      notify(operationMessage("elevated"));
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "Sudo 提权失败"), "error");
      }
    } finally {
      sudoBusy.value = false;
    }
  }

  async function handleRevokeSudo(): Promise<void> {
    if (sudoBusy.value) return;
    sudoBusy.value = true;
    try {
      const next = await client.sudo.revoke();
      applySudoStatus(next);
      notify(operationMessage("dropped"));
    } catch (error) {
      notify(errorMessage(error, "退出 Sudo 提权失败"), "error");
    } finally {
      sudoBusy.value = false;
    }
  }

  async function initialize(): Promise<void> {
    stopPermissionWatch = client.on("permissions-changed", () => {
      void refreshPermissions().catch(() => {
        canRead.value = false;
        canManagePermission.value = false;
        editorOpen.value = false;
        deletingRule.value = undefined;
        previewModalOpen.value = false;
        notify(operationMessage("refreshFailed"), "error");
      });
    });
    stopWindowOpened = client.onWindowOpened((params) => {
      handleIncomingWindowParams(params);
    });
    try {
      const context = await client.ready();
      theme.initialize(context);
      await Promise.all([refreshPermissions(), refreshSudoStatus()]);
      if (canRead.value) {
        await refreshFromServer();
      }
      ready.value = true;
      const initialPrefill = parseFirewallPrefillIntent(context.params);
      const targetPrefill = pendingPrefillIntent ?? initialPrefill;
      pendingPrefillIntent = null;
      if (targetPrefill) {
        openPrefilledCreateRule(targetPrefill);
      }
    } catch (error) {
      notify(errorMessage(error, "连接桌面工作台失败"), "error");
    }
  }

  function dispose(): void {
    stopWindowOpened?.();
    stopPermissionWatch?.();
    if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
    stopCountdownTicker();
    if (expiryRefreshTimer !== undefined) window.clearTimeout(expiryRefreshTimer);
    if (toastTimer !== undefined) window.clearTimeout(toastTimer);
    theme.stop();
  }

  return {
    client,
    ready,
    loadingState,
    actionBusy,
    sudoBusy,
    canRead,
    canManagePermission,
    canManageFirewall,
    allowSudo,
    isSudoElevated,
    sudoCountdownLabel,
    hostAgentConnected,
    firewallAvailable,
    protectionBadgeText,
    serverState,
    baselineChains,
    draftChains,
    selectedChain,
    currentChain,
    filteredCurrentRules,
    searchDraft,
    appliedSearch,
    diffSummary,
    toast,
    notify,
    dismissToast,
    editorOpen,
    editorCreating,
    editingRule,
    editorForm,
    deletingRule,
    startWithTemplate,
    ruleFilter,
    previewModalOpen,
    previewLoading,
    previewEnsureAntiLockout,
    previewResult,
    previewError,
    countdown,
    countdownBusy,
    countdownProgress,
    initialize,
    dispose,
    refreshFromServer,
    refreshSudoStatus,
    discardDraft,
    setChainPolicy,
    canMutateRuleInChain,
    moveRule,
    requestDeleteRule,
    confirmDeleteRule,
    openCreateRule,
    openPrefilledCreateRule,
    openEditRule,
    resetRuleEditor,
    saveRuleEditor,

    confirmPresetWizard,
    runPreviewPreflight,
    applyVerifiedChanges,
    confirmAppliedRules,
    rollbackAppliedRules,
    handleManualElevate,
    handleRevokeSudo,
  };
}
