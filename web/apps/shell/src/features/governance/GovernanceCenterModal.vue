<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import { CheckCircle2, RefreshCw, ShieldAlert, ShieldCheck, X, XCircle } from "lucide-vue-next";
import { useSudoStore } from "../sudo/store";
import { getGovernanceLabels } from "./i18n";
import { useGovernanceStore } from "./store";
import type { GovernedOperationViewDto, GovernanceSection } from "./types";

const props = defineProps<{
  locale?: string;
}>();

const governance = useGovernanceStore();
const sudo = useSudoStore();
const labels = computed(() => getGovernanceLabels(props.locale));

const notes = reactive<Record<string, string>>({});
const proofs = reactive<Record<string, string>>({});
const newDelegation = reactive({
  appId: "",
  scopes: "read.host,read.tasks,read.packages",
  ttlDays: 30,
});
const aiCosts = reactive<Record<string, string>>({});
const newDissent = reactive({
  target: "",
  summary: "",
  detail: "",
});
const forgeSourcePath = ref("");
const forgeReason = ref("");

const activeBreakGlassId = ref<string | null>(null);
const breakGlassRemaining = ref(0);
const breakGlassForm = reactive({
  challengeToken: "",
  code: "",
  reason: "",
});
let breakGlassTimer: ReturnType<typeof setInterval> | undefined;

function getBreakGlassHoldSeconds(): number {
  if (typeof window !== "undefined") {
    const override = (window as { __MISTYBERRY_TEST_TIMELOCK_SECONDS__?: number })
      .__MISTYBERRY_TEST_TIMELOCK_SECONDS__;
    if (typeof override === "number" && override >= 0 && Number.isFinite(override)) {
      return Math.floor(override);
    }
  }
  return 180;
}

function stopBreakGlassTimer(): void {
  if (breakGlassTimer !== undefined) {
    clearInterval(breakGlassTimer);
    breakGlassTimer = undefined;
  }
}

function toggleBreakGlass(id: string): void {
  if (activeBreakGlassId.value === id) {
    activeBreakGlassId.value = null;
    stopBreakGlassTimer();
    return;
  }
  activeBreakGlassId.value = id;
  breakGlassForm.challengeToken = "";
  breakGlassForm.code = "";
  breakGlassForm.reason = "";
  breakGlassRemaining.value = getBreakGlassHoldSeconds();
  stopBreakGlassTimer();
  if (breakGlassRemaining.value > 0) {
    breakGlassTimer = setInterval(() => {
      breakGlassRemaining.value = Math.max(0, breakGlassRemaining.value - 1);
      if (breakGlassRemaining.value === 0) {
        stopBreakGlassTimer();
      }
    }, 1000);
  }
}

const breakGlassStats = computed(() => {
  const trimmed = breakGlassForm.reason.trim();
  const distinct = new Set<string>();
  for (const ch of trimmed) {
    if (!/\s/.test(ch)) {
      distinct.add(ch);
    }
  }
  return { length: trimmed.length, distinct: distinct.size };
});

function isBreakGlassValid(lockId: string): boolean {
  return (
    breakGlassRemaining.value === 0 &&
    breakGlassForm.challengeToken.trim().length > 0 &&
    breakGlassForm.code.trim() === `BREAK-GLASS:${lockId}` &&
    breakGlassStats.value.length >= 40 &&
    breakGlassStats.value.distinct >= 10
  );
}

onBeforeUnmount(() => {
  stopBreakGlassTimer();
});

const navItems = computed<Array<{ id: GovernanceSection; label: string; count?: number }>>(() => [
  {
    id: "pending",
    label: labels.value.navPending,
    count: governance.pendingOperations.length,
  },
  {
    id: "unresolved",
    label: labels.value.navUnresolved,
    count: governance.unresolvedOperations.length + governance.overview.unconfirmedAi.length,
  },
  {
    id: "delegations",
    label: labels.value.navDelegations,
    count: governance.overview.delegations.length,
  },
  {
    id: "timelocks",
    label: labels.value.navTimeLocks,
    count: governance.overview.timeLocks.length,
  },
  {
    id: "forge",
    label: labels.value.navForge,
    count: governance.forgeBuilds.filter((b) => b.status === "verified_pending_approval").length,
  },
]);

watch(
  () => governance.open,
  (isOpen) => {
    if (isOpen) {
      void governance.refresh();
    }
  },
);

function statusText(status: string): string {
  return labels.value.statusMap[status] ?? status;
}

function formatTime(ms?: number | null): string {
  if (!ms) return "-";
  return new Date(ms).toLocaleString(props.locale?.startsWith("en") ? "en-US" : "zh-CN");
}

function shortDigest(digest: string): string {
  if (!digest) return "-";
  return digest.length > 20 ? `${digest.slice(0, 12)}...${digest.slice(-8)}` : digest;
}

async function ensureSudo(reason: string): Promise<boolean> {
  if (sudo.isElevated) return true;
  try {
    await sudo.requestElevation({ appName: labels.value.title, reason });
    return true;
  } catch {
    return false;
  }
}

async function onApprove(item: GovernedOperationViewDto): Promise<void> {
  const note = notes[item.consentId]?.trim() || labels.value.approve;
  if (!(await ensureSudo(note))) return;
  await governance.approve(item.consentId, note, labels.value.actionDone);
}

async function onReject(item: GovernedOperationViewDto): Promise<void> {
  const note = notes[item.consentId]?.trim() || labels.value.reject;
  await governance.reject(item.consentId, note, labels.value.actionDone);
}

async function onCancel(item: GovernedOperationViewDto): Promise<void> {
  await governance.cancel(item.consentId, labels.value.actionDone);
}

async function onResolveProxy(item: GovernedOperationViewDto, executed: boolean): Promise<void> {
  const proof = (proofs[item.consentId] ?? "").trim();
  if (!/^[a-fA-F0-9]{64}$/.test(proof)) {
    governance.error = labels.value.proofPlaceholder;
    return;
  }
  if (!(await ensureSudo(labels.value.reconcileExecuted))) return;
  await governance.resolveProxy(item.consentId, proof.toLowerCase(), executed, labels.value.actionDone);
}

async function onManualTakeover(
  item: GovernedOperationViewDto,
  resolutionState: "manual" | "executed" | "failed",
): Promise<void> {
  const note = notes[item.consentId]?.trim() || labels.value.takeoverManual;
  if (resolutionState !== "manual" && !(await ensureSudo(note))) return;
  await governance.manualTakeover(item.consentId, resolutionState, note, labels.value.actionDone);
}

async function onSaveNewDelegation(): Promise<void> {
  const appId = newDelegation.appId.trim();
  const scopes = newDelegation.scopes
    .split(",")
    .map((part) => part.trim())
    .filter(Boolean);
  if (!appId || scopes.length === 0) return;
  const ok = await governance.saveDelegation(
    appId,
    {
      scopes,
      ttlDays: Math.min(90, Math.max(1, Number(newDelegation.ttlDays) || 30)),
      paused: false,
    },
    labels.value.actionDone,
  );
  if (ok) {
    newDelegation.appId = "";
  }
}

async function onToggleDelegationPause(appId: string, scopes: string[], paused: boolean): Promise<void> {
  await governance.saveDelegation(appId, { scopes, ttlDays: 30, paused }, labels.value.actionDone);
}

async function onSettleAi(invocationId: string, defaultCost: string): Promise<void> {
  const costText = (aiCosts[invocationId] ?? defaultCost).trim();
  const parsed = Number(costText);
  if (costText.length === 0 || !Number.isFinite(parsed) || parsed < 0) {
    governance.error = labels.value.aiSettleCostInvalid;
    return;
  }
  if (!(await ensureSudo(labels.value.aiSettleBtn))) return;
  await governance.settleAi(invocationId, costText, labels.value.actionDone);
}

async function onSubmitDissent(): Promise<void> {
  const target = newDissent.target.trim();
  const summary = newDissent.summary.trim();
  const detail = newDissent.detail.trim();
  if (!target || !summary || !detail) return;
  const ok = await governance.submitDissent({ target, summary, detail }, labels.value.actionDone);
  if (ok) {
    newDissent.target = "";
    newDissent.summary = "";
    newDissent.detail = "";
  }
}

async function onSubmitBreakGlass(lockId: string, operationDigest: string): Promise<void> {
  if (!isBreakGlassValid(lockId)) return;
  if (!(await ensureSudo(labels.value.breakGlassTitle))) return;
  const ok = await governance.consumeBreakGlass(
    lockId,
    {
      challengeToken: breakGlassForm.challengeToken.trim(),
      operationDigest,
      breakGlassReason: breakGlassForm.reason.trim(),
      breakGlassCode: breakGlassForm.code.trim(),
    },
    labels.value.actionDone,
  );
  if (ok) {
    activeBreakGlassId.value = null;
    stopBreakGlassTimer();
  }
}

async function onVerifyForge(): Promise<void> {
  const sourcePath = forgeSourcePath.value.trim();
  if (!sourcePath) return;
  const ok = await governance.verifyForge(
    sourcePath,
    forgeReason.value.trim(),
    labels.value.actionDone,
  );
  if (ok) {
    forgeSourcePath.value = "";
    forgeReason.value = "";
  }
}

async function onSignInstallForge(buildId: string): Promise<void> {
  if (!(await ensureSudo(labels.value.forgeSignInstallBtn))) return;
  await governance.signInstallForge(buildId, labels.value.forgeSignInstallBtn, labels.value.actionDone);
}

async function onRollbackForge(buildId: string): Promise<void> {
  if (!(await ensureSudo(labels.value.forgeRollbackBtn))) return;
  await governance.rollbackForge(buildId, labels.value.forgeRollbackBtn, labels.value.actionDone);
}

const activeError = ref("");
watch(
  () => governance.error,
  (val) => {
    activeError.value = val;
  },
  { immediate: true },
);
</script>

<template>
  <div
    v-if="governance.open"
    class="gov-backdrop"
    role="dialog"
    aria-modal="true"
    :aria-label="labels.title"
    data-testid="governance-center-modal"
    @keydown.esc.stop="governance.closeCenter()"
  >
    <div class="gov-shell">
      <aside class="gov-sidebar">
        <div class="gov-brand">
          <ShieldCheck :size="18" />
          <div class="gov-brand-copy">
            <strong>{{ labels.title }}</strong>
            <span>{{ labels.subtitle }}</span>
          </div>
        </div>
        <nav class="gov-nav" :aria-label="labels.title">
          <button
            v-for="item in navItems"
            :key="item.id"
            type="button"
            class="gov-nav-item"
            :class="{ active: governance.section === item.id }"
            :data-testid="`gov-nav-${item.id}`"
            @click="governance.section = item.id"
          >
            <span>{{ item.label }}</span>
            <span v-if="item.count" class="gov-count">{{ item.count }}</span>
          </button>
        </nav>
      </aside>

      <section class="gov-content">
        <header class="gov-header">
          <strong>{{ navItems.find((item) => item.id === governance.section)?.label }}</strong>
          <div class="gov-header-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="governance.loading"
              data-testid="gov-refresh-btn"
              @click="governance.refresh()"
            >
              <RefreshCw :size="14" />
              <span>{{ labels.refresh }}</span>
            </button>
            <button
              type="button"
              class="gov-icon-btn"
              :aria-label="labels.close"
              data-testid="gov-close-btn"
              @click="governance.closeCenter()"
            >
              <X :size="16" />
            </button>
          </div>
        </header>

        <div v-if="activeError" class="gov-banner gov-banner-error" role="alert">
          <ShieldAlert :size="14" />
          <span>{{ activeError }}</span>
        </div>
        <div v-else-if="governance.notice" class="gov-banner gov-banner-ok" role="status">
          <CheckCircle2 :size="14" />
          <span>{{ governance.notice }}</span>
        </div>

        <div class="gov-body">
          <p v-if="governance.loading && governance.overview.operations.length === 0" class="gov-empty">
            {{ labels.loading }}
          </p>

          <template v-else-if="governance.section === 'pending'">
            <p v-if="governance.pendingOperations.length === 0" class="gov-empty">
              {{ labels.emptyPending }}
            </p>
            <article
              v-for="item in governance.pendingOperations"
              :key="item.consentId"
              class="gov-card"
              :data-testid="`gov-pending-${item.consentId}`"
            >
              <div class="gov-card-head">
                <div class="gov-card-title">
                  <strong>{{ item.title }}</strong>
                  <span class="gov-badge">{{ statusText(item.status) }}</span>
                  <span class="gov-badge" :class="item.reversible ? 'is-ok' : 'is-warn'">
                    {{ item.reversible ? labels.reversible : labels.irreversible }}
                  </span>
                </div>
                <span class="gov-meta">{{ item.operationKind }}</span>
              </div>
              <p class="gov-boundary">{{ item.recoveryBoundary }}</p>
              <dl class="gov-details">
                <div>
                  <dt>{{ labels.targetLabel }}</dt>
                  <dd class="gov-mono">{{ item.targetVersion }}</dd>
                </div>
                <div>
                  <dt>{{ labels.digestLabel }}</dt>
                  <dd class="gov-mono">{{ shortDigest(item.inputDigest) }}</dd>
                </div>
              </dl>
              <div class="gov-controls">
                <input
                  v-model="notes[item.consentId]"
                  type="text"
                  class="gov-input"
                  :placeholder="labels.reasonPlaceholder"
                />
                <div class="table-row-actions">
                  <button
                    type="button"
                    class="table-row-action is-primary"
                    :disabled="governance.busyId === item.consentId"
                    :data-testid="`gov-approve-${item.consentId}`"
                    @click="onApprove(item)"
                  >
                    {{ labels.approve }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    :disabled="governance.busyId === item.consentId"
                    :data-testid="`gov-reject-${item.consentId}`"
                    @click="onReject(item)"
                  >
                    {{ labels.reject }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    :disabled="governance.busyId === item.consentId"
                    @click="onCancel(item)"
                  >
                    {{ labels.cancel }}
                  </button>
                </div>
              </div>
            </article>
          </template>

          <template v-else-if="governance.section === 'unresolved'">
            <p v-if="governance.unresolvedOperations.length === 0" class="gov-empty">
              {{ labels.emptyUnresolved }}
            </p>
            <article
              v-for="item in governance.unresolvedOperations"
              :key="item.consentId"
              class="gov-card"
              :data-testid="`gov-unresolved-${item.consentId}`"
            >
              <div class="gov-card-head">
                <div class="gov-card-title">
                  <strong>{{ item.title }}</strong>
                  <span class="gov-badge is-warn">{{ statusText(item.status) }}</span>
                  <span class="gov-badge" :class="item.reversible ? 'is-ok' : 'is-warn'">
                    {{ item.reversible ? labels.reversible : labels.irreversible }}
                  </span>
                </div>
                <span class="gov-meta">{{ formatTime(item.dispatchedAtMs ?? item.createdAtMs) }}</span>
              </div>
              <p class="gov-boundary">{{ item.recoveryBoundary }}</p>
              <dl class="gov-details">
                <div>
                  <dt>{{ labels.targetLabel }}</dt>
                  <dd class="gov-mono">{{ item.targetVersion }}</dd>
                </div>
                <div>
                  <dt>{{ labels.digestLabel }}</dt>
                  <dd class="gov-mono">{{ shortDigest(item.inputDigest) }}</dd>
                </div>
              </dl>
              <div v-if="item.journal.length > 0" class="gov-journal">
                <span class="gov-section-label">{{ labels.journalTitle }}</span>
                <ol>
                  <li v-for="(evt, idx) in item.journal" :key="idx">
                    <span class="gov-mono">{{ statusText(evt.state) }}</span>
                    <span>{{ formatTime(evt.atMs) }}</span>
                  </li>
                </ol>
              </div>
              <div v-if="item.operationKind === 'proxy.write' && item.status === 'unknown'" class="gov-controls">
                <input
                  v-model="proofs[item.consentId]"
                  type="text"
                  class="gov-input gov-mono"
                  :placeholder="labels.proofPlaceholder"
                />
                <div class="table-row-actions">
                  <button
                    type="button"
                    class="table-row-action is-primary"
                    :disabled="governance.busyId === item.consentId"
                    :data-testid="`gov-proof-exec-${item.consentId}`"
                    @click="onResolveProxy(item, true)"
                  >
                    {{ labels.reconcileExecuted }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    :disabled="governance.busyId === item.consentId"
                    @click="onResolveProxy(item, false)"
                  >
                    {{ labels.reconcileNotExecuted }}
                  </button>
                </div>
              </div>
              <div class="gov-controls">
                <input
                  v-model="notes[item.consentId]"
                  type="text"
                  class="gov-input"
                  :placeholder="labels.reasonPlaceholder"
                />
                <div class="table-row-actions">
                  <button
                    v-if="item.status !== 'manual'"
                    type="button"
                    class="table-row-action"
                    :disabled="governance.busyId === item.consentId"
                    :data-testid="`gov-takeover-${item.consentId}`"
                    @click="onManualTakeover(item, 'manual')"
                  >
                    {{ labels.takeoverManual }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action is-primary"
                    :disabled="governance.busyId === item.consentId"
                    @click="onManualTakeover(item, 'executed')"
                  >
                    {{ labels.markExecuted }}
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    :disabled="governance.busyId === item.consentId"
                    @click="onManualTakeover(item, 'failed')"
                  >
                    {{ labels.markFailed }}
                  </button>
                </div>
              </div>
            </article>

            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.aiLedgerTitle }}</strong>
                <span class="gov-meta">{{ labels.aiSettleHint }}</span>
              </header>
              <p v-if="governance.overview.unconfirmedAi.length === 0" class="gov-empty">
                {{ labels.emptyAi }}
              </p>
              <div
                v-for="ai in governance.overview.unconfirmedAi"
                :key="ai.invocationId"
                class="gov-list-row"
                :data-testid="`gov-ai-row-${ai.invocationId}`"
              >
                <div>
                  <strong class="gov-mono">{{ ai.modelLogicalName }}</strong>
                  <span class="gov-meta">{{ ai.callerSource }} · {{ formatTime(ai.createdAtMs) }}</span>
                </div>
                <div class="gov-ai-settle-controls">
                  <input
                    :value="aiCosts[ai.invocationId] ?? ai.costDecimal"
                    type="text"
                    class="gov-input gov-input-num gov-mono"
                    :placeholder="labels.aiSettleCostPlaceholder"
                    :data-testid="`gov-ai-cost-${ai.invocationId}`"
                    @input="aiCosts[ai.invocationId] = ($event.target as HTMLInputElement).value"
                  />
                  <button
                    type="button"
                    class="table-row-action is-primary"
                    :disabled="governance.busyId === ai.invocationId"
                    :data-testid="`gov-ai-settle-${ai.invocationId}`"
                    @click="onSettleAi(ai.invocationId, ai.costDecimal)"
                  >
                    {{ labels.aiSettleBtn }}
                  </button>
                </div>
              </div>
            </section>
          </template>

          <template v-else-if="governance.section === 'delegations'">
            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.delegationGrantTitle }}</strong>
              </header>
              <form class="gov-delegation-form" @submit.prevent="onSaveNewDelegation">
                <input
                  v-model="newDelegation.appId"
                  type="text"
                  class="gov-input"
                  :placeholder="labels.delegationAppPlaceholder"
                />
                <input
                  v-model="newDelegation.scopes"
                  type="text"
                  class="gov-input"
                  :placeholder="labels.delegationScopesPlaceholder"
                />
                <input
                  v-model.number="newDelegation.ttlDays"
                  type="number"
                  min="1"
                  max="90"
                  class="gov-input gov-input-num"
                  :aria-label="labels.delegationDaysLabel"
                />
                <button type="submit" class="table-row-action is-primary">
                  {{ labels.delegationSave }}
                </button>
              </form>
            </section>
            <p v-if="governance.overview.delegations.length === 0" class="gov-empty">
              {{ labels.emptyDelegations }}
            </p>
            <article
              v-for="del in governance.overview.delegations"
              :key="del.id"
              class="gov-card"
              :data-testid="`gov-delegation-${del.appId}`"
            >
              <div class="gov-card-head">
                <div class="gov-card-title">
                  <strong class="gov-mono">{{ del.appId }}</strong>
                  <span class="gov-badge" :class="del.paused ? 'is-warn' : 'is-ok'">
                    {{ del.paused ? labels.delegationPaused : labels.delegationActive }}
                  </span>
                </div>
                <span class="gov-meta">{{ del.scopes.join(", ") }} · gen {{ del.generation }}</span>
              </div>
              <div class="table-row-actions">
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="governance.busyId === del.appId"
                  :data-testid="`gov-delegation-toggle-${del.appId}`"
                  @click="onToggleDelegationPause(del.appId, del.scopes, !del.paused)"
                >
                  {{ del.paused ? labels.delegationResume : labels.delegationPause }}
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  :disabled="governance.busyId === del.appId"
                  @click="governance.revokeDelegation(del.appId, labels.actionDone)"
                >
                  {{ labels.delegationRevoke }}
                </button>
              </div>
            </article>
          </template>

          <template v-else-if="governance.section === 'timelocks'">
            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.auditVerifyTitle }}</strong>
                <button
                  type="button"
                  class="table-row-action is-primary"
                  :disabled="governance.busyId === 'audit'"
                  data-testid="gov-audit-verify-btn"
                  @click="governance.runAuditVerify()"
                >
                  {{ labels.auditVerifyBtn }}
                </button>
              </header>
              <div v-if="governance.auditReport" class="gov-banner" :class="governance.auditReport.valid ? 'gov-banner-ok' : 'gov-banner-error'">
                <CheckCircle2 v-if="governance.auditReport.valid" :size="14" />
                <XCircle v-else :size="14" />
                <span>
                  {{ governance.auditReport.valid ? labels.auditValid : labels.auditInvalid }}
                  ({{ governance.auditReport.month }} · {{ governance.auditReport.entryCount }})
                </span>
              </div>
            </section>

            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.dissentTitle }}</strong>
              </header>
              <form class="gov-dissent-form" @submit.prevent="onSubmitDissent">
                <input
                  v-model="newDissent.target"
                  type="text"
                  class="gov-input"
                  data-testid="gov-dissent-target"
                  :placeholder="labels.dissentTargetPlaceholder"
                />
                <input
                  v-model="newDissent.summary"
                  type="text"
                  class="gov-input"
                  data-testid="gov-dissent-summary"
                  :placeholder="labels.dissentSummaryPlaceholder"
                />
                <textarea
                  v-model="newDissent.detail"
                  class="gov-textarea"
                  rows="2"
                  data-testid="gov-dissent-detail"
                  :placeholder="labels.dissentDetailPlaceholder"
                />
                <button
                  type="submit"
                  class="table-row-action is-primary"
                  :disabled="governance.busyId === 'dissent'"
                  data-testid="gov-dissent-submit"
                >
                  {{ labels.dissentSubmit }}
                </button>
              </form>
              <p v-if="governance.dissents.length === 0" class="gov-empty">
                {{ labels.dissentEmpty }}
              </p>
              <article
                v-for="dissent in governance.dissents"
                :key="dissent.id"
                class="gov-card"
                :data-testid="`gov-dissent-item-${dissent.id}`"
              >
                <div class="gov-card-head">
                  <strong class="gov-mono">{{ dissent.target }}</strong>
                  <span class="gov-meta">{{ dissent.actorUsername }} · {{ formatTime(dissent.createdAtMs) }}</span>
                </div>
                <p class="gov-boundary">{{ dissent.detail }}</p>
              </article>
            </section>

            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.timeLockTitle }}</strong>
              </header>
              <p v-if="governance.overview.timeLocks.length === 0" class="gov-empty">
                {{ labels.emptyTimeLocks }}
              </p>
              <div
                v-for="lk in governance.overview.timeLocks"
                :key="lk.id"
                class="gov-card"
                :data-testid="`gov-timelock-${lk.id}`"
              >
                <div class="gov-card-head">
                  <div>
                    <strong>{{ lk.operationKind }}</strong>
                    <span class="gov-meta"> · {{ lk.reason }} · {{ statusText(lk.status) }}</span>
                  </div>
                  <div class="table-row-actions">
                    <button
                      v-if="lk.status === 'active' || lk.status === 'cooling_off'"
                      type="button"
                      class="table-row-action"
                      :data-testid="`gov-bg-toggle-${lk.id}`"
                      @click="toggleBreakGlass(lk.id)"
                    >
                      {{ activeBreakGlassId === lk.id ? labels.breakGlassClose : labels.breakGlassOpen }}
                    </button>
                    <button
                      v-if="lk.status === 'active' || lk.status === 'cooling_off'"
                      type="button"
                      class="table-row-action"
                      :disabled="governance.busyId === lk.id"
                      @click="governance.cancelLock(lk.id, labels.actionDone)"
                    >
                      {{ labels.cancel }}
                    </button>
                  </div>
                </div>
                <div
                  v-if="activeBreakGlassId === lk.id"
                  class="gov-bg-panel"
                  :data-testid="`gov-bg-panel-${lk.id}`"
                >
                  <strong class="gov-section-label">{{ labels.breakGlassTitle }}</strong>
                  <p class="gov-meta" data-testid="gov-bg-countdown">
                    {{
                      breakGlassRemaining > 0
                        ? labels.breakGlassCountdown.replace("{s}", String(breakGlassRemaining))
                        : labels.breakGlassReady
                    }}
                  </p>
                  <input
                    v-model="breakGlassForm.challengeToken"
                    type="text"
                    class="gov-input gov-mono"
                    data-testid="gov-bg-token"
                    :placeholder="labels.breakGlassTokenPlaceholder"
                  />
                  <input
                    v-model="breakGlassForm.code"
                    type="text"
                    class="gov-input gov-mono"
                    data-testid="gov-bg-code"
                    :placeholder="labels.breakGlassCodePlaceholder.replace('{code}', `BREAK-GLASS:${lk.id}`)"
                  />
                  <textarea
                    v-model="breakGlassForm.reason"
                    class="gov-textarea"
                    rows="3"
                    data-testid="gov-bg-reason"
                    :placeholder="labels.breakGlassReasonPlaceholder"
                  />
                  <span class="gov-meta">
                    {{
                      labels.breakGlassReasonHint
                        .replace("{n}", String(breakGlassStats.length))
                        .replace("{d}", String(breakGlassStats.distinct))
                    }}
                  </span>
                  <button
                    type="button"
                    class="table-row-action is-primary"
                    :disabled="!isBreakGlassValid(lk.id) || governance.busyId === lk.id"
                    data-testid="gov-bg-submit"
                    @click="onSubmitBreakGlass(lk.id, lk.operationDigest)"
                  >
                    {{ labels.breakGlassSubmit }}
                  </button>
                </div>
              </div>
            </section>
          </template>

          <template v-else>
            <section class="gov-subpanel">
              <header class="gov-subhead">
                <strong>{{ labels.forgeTitle }}</strong>
              </header>
              <form class="gov-delegation-form" @submit.prevent="onVerifyForge">
                <input
                  v-model="forgeSourcePath"
                  type="text"
                  class="gov-input gov-mono"
                  data-testid="gov-forge-source"
                  :placeholder="labels.forgeSourcePlaceholder"
                />
                <input
                  v-model="forgeReason"
                  type="text"
                  class="gov-input"
                  :placeholder="labels.reasonPlaceholder"
                />
                <button
                  type="submit"
                  class="table-row-action is-primary"
                  :disabled="governance.busyId === 'forge-verify'"
                  data-testid="gov-forge-verify-btn"
                >
                  {{ labels.forgeVerifyBtn }}
                </button>
              </form>
            </section>
            <p v-if="governance.forgeBuilds.length === 0" class="gov-empty">
              {{ labels.forgeEmpty }}
            </p>
            <article
              v-for="build in governance.forgeBuilds"
              :key="build.id"
              class="gov-card"
              :data-testid="`gov-forge-build-${build.id}`"
            >
              <div class="gov-card-head">
                <div class="gov-card-title">
                  <strong class="gov-mono">{{ build.appId }}@{{ build.version }}</strong>
                  <span
                    class="gov-badge"
                    :class="build.status === 'installed' ? 'is-ok' : build.status === 'verify_failed' ? 'is-warn' : ''"
                  >
                    {{ statusText(build.status) }}
                  </span>
                </div>
                <span class="gov-meta">{{ formatTime(build.updatedAtMs) }}</span>
              </div>
              <dl class="gov-details">
                <div v-if="build.consentTicketId">
                  <dt>{{ labels.forgeTicketLabel }}</dt>
                  <dd class="gov-mono">{{ build.consentTicketId }}</dd>
                </div>
                <div v-if="build.packageSha256">
                  <dt>{{ labels.forgeShaLabel }}</dt>
                  <dd class="gov-mono">{{ shortDigest(build.packageSha256) }}</dd>
                </div>
              </dl>
              <pre v-if="build.verificationLog" class="gov-log">{{ build.verificationLog.slice(-400) }}</pre>
              <div class="table-row-actions">
                <button
                  v-if="build.status === 'verified_pending_approval'"
                  type="button"
                  class="table-row-action is-primary"
                  :disabled="governance.busyId === build.id"
                  :data-testid="`gov-forge-install-${build.id}`"
                  @click="onSignInstallForge(build.id)"
                >
                  {{ labels.forgeSignInstallBtn }}
                </button>
                <button
                  v-if="build.status === 'installed'"
                  type="button"
                  class="table-row-action"
                  :disabled="governance.busyId === build.id"
                  :data-testid="`gov-forge-rollback-${build.id}`"
                  @click="onRollbackForge(build.id)"
                >
                  {{ labels.forgeRollbackBtn }}
                </button>
              </div>
            </article>
          </template>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
.gov-backdrop {
  position: fixed;
  inset: 0;
  z-index: 10120;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
  background: color-mix(in srgb, var(--text-strong, var(--text)) 32%, transparent);
}
.gov-shell {
  display: grid;
  grid-template-columns: 240px 1fr;
  width: min(980px, 100%);
  height: min(680px, calc(100dvh - 64px));
  background: var(--surface-elevated, var(--surface));
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  overflow: hidden;
  color: var(--text);
}
.gov-sidebar {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 16px 12px;
  background: var(--surface-muted, var(--surface));
  border-right: 1px solid var(--border);
}
.gov-brand {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  padding: 0 4px;
  color: var(--accent-text, var(--accent));
}
.gov-brand-copy {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.gov-brand-copy strong {
  font-size: 14px;
  color: var(--text-strong, var(--text));
}
.gov-brand-copy span {
  font-size: 11px;
  line-height: 1.4;
  color: var(--text-muted);
}
.gov-nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.gov-nav-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 10px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text);
  font-size: 13px;
  cursor: pointer;
  text-align: left;
}
.gov-nav-item:hover {
  background: var(--control-hover, var(--control));
}
.gov-nav-item.active {
  background: var(--accent-soft);
  color: var(--accent-text, var(--accent));
  font-weight: 600;
}
.gov-count {
  min-width: 20px;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--control);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  text-align: center;
}
.gov-content {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
}
.gov-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 48px;
  padding: 0 16px;
  border-bottom: 1px solid var(--border);
}
.gov-header-actions {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}
.gov-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.gov-icon-btn:hover {
  background: var(--control-hover, var(--control));
  color: var(--text-strong, var(--text));
}
.gov-banner {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 12px 16px 0;
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 12px;
}
.gov-banner-error {
  background: var(--danger-soft);
  color: var(--danger);
}
.gov-banner-ok {
  background: var(--success-soft);
  color: var(--success);
}
.gov-body {
  flex: 1;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px;
}
.gov-card,
.gov-subpanel {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}
.gov-card-head,
.gov-subhead,
.gov-list-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}
.gov-card-title {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.gov-badge {
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--control);
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 600;
}
.gov-badge.is-ok {
  background: var(--success-soft);
  color: var(--success);
}
.gov-badge.is-warn {
  background: var(--warning-soft);
  color: var(--warning);
}
.gov-meta,
.gov-boundary,
.gov-empty {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}
.gov-details {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 8px;
  margin: 0;
}
.gov-details dt {
  font-size: 11px;
  color: var(--text-muted);
}
.gov-details dd {
  margin: 2px 0 0;
  font-size: 12px;
  word-break: break-all;
}
.gov-mono {
  font-family: var(--font-mono);
  font-variant-numeric: tabular-nums;
}
.gov-journal {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-top: 6px;
  border-top: 1px dashed var(--border);
}
.gov-section-label {
  font-size: 11px;
  color: var(--text-muted);
}
.gov-journal ol {
  margin: 0;
  padding-left: 18px;
  font-size: 12px;
}
.gov-journal li {
  display: flex;
  justify-content: space-between;
  gap: 12px;
}
.gov-controls,
.gov-delegation-form {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.gov-input {
  flex: 1 1 200px;
  min-width: 160px;
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-size: 12px;
}
.gov-input-num {
  flex: 0 0 88px;
  min-width: 72px;
  font-variant-numeric: tabular-nums;
}
.gov-cost {
  font-weight: 600;
}
.gov-ai-settle-controls {
  display: flex;
  align-items: center;
  gap: 8px;
}
.gov-dissent-form,
.gov-bg-panel {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.gov-bg-panel {
  margin-top: 8px;
  padding: 10px;
  border: 1px dashed var(--warning);
  border-radius: 6px;
  background: var(--warning-soft);
}
.gov-textarea {
  width: 100%;
  padding: 8px 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-size: 12px;
  font-family: inherit;
  resize: vertical;
}
.gov-log {
  margin: 0;
  padding: 8px;
  max-height: 120px;
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface-muted, var(--surface));
  font-family: var(--font-mono);
  font-size: 11px;
  white-space: pre-wrap;
  word-break: break-all;
}
.table-row-action.is-primary {
  background: var(--accent);
  color: var(--on-accent);
  border-color: transparent;
}
@media (max-width: 760px) {
  .gov-shell {
    grid-template-columns: 1fr;
  }
  .gov-sidebar {
    border-right: 0;
    border-bottom: 1px solid var(--border);
  }
}
</style>
