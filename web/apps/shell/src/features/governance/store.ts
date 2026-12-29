import { defineStore } from "pinia";
import { computed, ref } from "vue";
import {
  cancelConsent,
  cancelTimeLock,
  consumeTimeLock,
  decideConsent,
  getGovernanceOverview,
  listDissents,
  listForgeBuilds,
  manualTakeoverConsent,
  recordDissent,
  resolveProxyConsent,
  revokeBackgroundDelegation,
  rollbackForgeBuild,
  settleAiInvocation,
  signAndInstallForgeBuild,
  upsertBackgroundDelegation,
  verifyAuditChain,
  verifyForgeBuild,
} from "./api";
import type {
  AuditChainVerificationResult,
  DissentingOpinionDto,
  ForgeBuildDto,
  GovernanceOverviewResponse,
  GovernanceSection,
} from "./types";

export const useGovernanceStore = defineStore("desktop-governance", () => {
  const open = ref(false);
  const section = ref<GovernanceSection>("pending");
  const loading = ref(false);
  const busyId = ref<string>("");
  const error = ref("");
  const notice = ref("");
  const overview = ref<GovernanceOverviewResponse>({
    pendingCount: 0,
    unresolvedCount: 0,
    unconfirmedAiCount: 0,
    operations: [],
    unconfirmedAi: [],
    timeLocks: [],
    delegations: [],
  });
  const auditReport = ref<AuditChainVerificationResult | null>(null);
  const dissents = ref<DissentingOpinionDto[]>([]);
  const forgeBuilds = ref<ForgeBuildDto[]>([]);

  const badgeCount = computed(
    () => overview.value.pendingCount + overview.value.unresolvedCount,
  );

  const pendingOperations = computed(() =>
    overview.value.operations.filter(
      (item) => item.status === "pending" && item.expiresAtMs > Date.now(),
    ),
  );

  const unresolvedOperations = computed(() =>
    overview.value.operations.filter((item) =>
      ["unknown", "compensation_failed", "manual"].includes(item.status),
    ),
  );

  function setBadgeCounts(pendingCount: number, unresolvedCount: number): void {
    overview.value = {
      ...overview.value,
      pendingCount: Math.max(0, pendingCount),
      unresolvedCount: Math.max(0, unresolvedCount),
    };
  }

  async function refresh(): Promise<void> {
    loading.value = true;
    error.value = "";
    try {
      const [ov, ds, fb] = await Promise.all([
        getGovernanceOverview(),
        listDissents().catch(() => [] as DissentingOpinionDto[]),
        listForgeBuilds().catch(() => [] as ForgeBuildDto[]),
      ]);
      overview.value = ov;
      dissents.value = ds;
      forgeBuilds.value = fb;
    } catch (reason) {
      error.value = reason instanceof Error ? reason.message : "load_failed";
    } finally {
      loading.value = false;
    }
  }

  async function openCenter(targetSection?: GovernanceSection): Promise<void> {
    if (targetSection) section.value = targetSection;
    open.value = true;
    await refresh();
  }

  function closeCenter(): void {
    open.value = false;
    error.value = "";
    notice.value = "";
  }

  async function runAction(id: string, fn: () => Promise<void>, doneText: string): Promise<boolean> {
    busyId.value = id;
    error.value = "";
    notice.value = "";
    try {
      await fn();
      notice.value = doneText;
      await refresh();
      return true;
    } catch (reason) {
      error.value = reason instanceof Error ? reason.message : "action_failed";
      return false;
    } finally {
      busyId.value = "";
    }
  }

  return {
    open,
    section,
    loading,
    busyId,
    error,
    notice,
    overview,
    auditReport,
    dissents,
    forgeBuilds,
    badgeCount,
    pendingOperations,
    unresolvedOperations,
    setBadgeCounts,
    refresh,
    openCenter,
    closeCenter,
    approve: (id: string, reason: string, doneText: string) =>
      runAction(id, () => decideConsent(id, true, reason), doneText),
    reject: (id: string, reason: string, doneText: string) =>
      runAction(id, () => decideConsent(id, false, reason), doneText),
    cancel: (id: string, doneText: string) => runAction(id, () => cancelConsent(id), doneText),
    resolveProxy: (id: string, proofDigest: string, executed: boolean, doneText: string) =>
      runAction(id, () => resolveProxyConsent(id, proofDigest, executed), doneText),
    manualTakeover: (
      id: string,
      resolutionState: "manual" | "executed" | "failed",
      reason: string,
      doneText: string,
    ) => runAction(id, () => manualTakeoverConsent(id, resolutionState, reason), doneText),
    cancelLock: (id: string, doneText: string) =>
      runAction(id, () => cancelTimeLock(id), doneText),
    saveDelegation: (
      appId: string,
      payload: { scopes: string[]; ttlDays: number; paused: boolean },
      doneText: string,
    ) =>
      runAction(
        appId,
        async () => {
          await upsertBackgroundDelegation(appId, payload);
        },
        doneText,
      ),
    revokeDelegation: (appId: string, doneText: string) =>
      runAction(appId, () => revokeBackgroundDelegation(appId), doneText),
    settleAi: (invocationId: string, cost: string, doneText: string) =>
      runAction(invocationId, () => settleAiInvocation(invocationId, cost), doneText),
    submitDissent: (
      payload: { target: string; summary: string; detail: string },
      doneText: string,
    ) => runAction("dissent", () => recordDissent(payload), doneText),
    consumeBreakGlass: (
      id: string,
      payload: {
        challengeToken: string;
        operationDigest: string;
        breakGlassReason: string;
        breakGlassCode: string;
      },
      doneText: string,
    ) =>
      runAction(
        id,
        async () => {
          const result = await consumeTimeLock({ ...payload, breakGlass: true });
          if (!result.allowed) {
            throw new Error(result.errorCode || "break_glass_denied");
          }
        },
        doneText,
      ),
    verifyForge: (sourcePath: string, reason: string, doneText: string) =>
      runAction(
        "forge-verify",
        async () => {
          await verifyForgeBuild(sourcePath, reason);
        },
        doneText,
      ),
    signInstallForge: (buildId: string, reason: string, doneText: string) =>
      runAction(
        buildId,
        async () => {
          await signAndInstallForgeBuild(buildId, undefined, reason);
        },
        doneText,
      ),
    rollbackForge: (buildId: string, reason: string, doneText: string) =>
      runAction(
        buildId,
        async () => {
          await rollbackForgeBuild(buildId, reason);
        },
        doneText,
      ),
    runAuditVerify: async () => {
      busyId.value = "audit";
      error.value = "";
      try {
        auditReport.value = await verifyAuditChain();
      } catch (reason) {
        error.value = reason instanceof Error ? reason.message : "verify_failed";
      } finally {
        busyId.value = "";
      }
    },
  };
});
