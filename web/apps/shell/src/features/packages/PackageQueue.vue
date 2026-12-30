<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { CheckCircle2, Clock, Loader2, Pause, Play, X, XCircle } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
import { useMotion } from "@desktop/ui/useMotion";
import { useDesktopFeedbackStore } from "../feedback/store";
import PackageChanges from "./PackageChanges.vue";
import { packageStoreApi, type AppStoreOverviewDto, type SourcePackageIdentity } from "./api";
import { indexStatus, packageChanges, type CatalogEntry } from "./catalog";
import type { CatalogTranslator } from "./catalogMessages";

const props = defineProps<{
  t: CatalogTranslator;
  overview: AppStoreOverviewDto;
  canManage: boolean;
  accountId?: string;
  authorize: () => Promise<boolean>;
  refresh: (changed: boolean) => Promise<boolean>;
  formatSize: (bytes: number) => string;
  history: (appId: string) => CatalogEntry[];
}>();
const busy = defineModel<boolean>("busy", { required: true });
const reviewing = defineModel<boolean>("reviewing", { required: true });
const feedback = useDesktopFeedbackStore();
const motion = useMotion();

type Task = {
  pkg: CatalogEntry;
  grants: string[];
  expectedUpdatedAtMs: number;
  attempted: boolean;
  retryable: boolean;
  checked: boolean;
  state: "queued" | "downloading" | "pausing" | "paused" | "installing" | "succeeded" | "failed";
  bytes: number;
  total: number;
  error: string;
};
const drafts = ref<Task[]>([]);
const tasks = ref<Task[]>([]);
const running = ref(false);
const queueOpen = ref(false);
const queueMounted = ref(false);
const queueDialog = ref<HTMLDialogElement>();
const doneButton = ref<HTMLButtonElement>();

const isRunning = computed(() => running.value);
const succeededCount = computed(
  () => tasks.value.filter((task) => task.state === "succeeded").length,
);
const failedCount = computed(() => tasks.value.filter((task) => task.state === "failed").length);
const completedCount = computed(() => succeededCount.value + failedCount.value);
const queuedCount = computed(() => tasks.value.filter((task) => task.state === "queued").length);
const runningCount = computed(
  () =>
    tasks.value.filter((task) =>
      ["downloading", "pausing", "paused", "installing"].includes(task.state),
    ).length,
);
const overallRatio = computed(() => {
  const total = tasks.value.length;
  if (!total) return 0;
  let units = 0;
  for (const task of tasks.value) {
    if (task.state === "succeeded" || task.state === "failed") {
      units += 1;
    } else if (task.state === "installing") {
      units += 0.65;
    } else if (task.state === "downloading" || task.state === "pausing" || task.state === "paused") {
      const part = task.total > 0 ? Math.min(1, task.bytes / task.total) : 0;
      units += 0.5 * part;
    }
  }
  return Math.min(1, units / total);
});
const overallPercent = computed(() => Math.round(overallRatio.value * 100));

const selected = computed(() => drafts.value.filter((task) => task.checked));
const downgrade = computed(() => selected.value.some(({ pkg }) => pkg.action === "downgrade"));
const autoInstall = ref(true);
let approvedAutoInstall = true;
const currentApps = computed(
  () => new Map(props.overview.installed.map((app) => [app.appId, app])),
);
const sources = computed(() => new Map(props.overview.sources.map((src) => [src.id, src])));
const requiresApt = computed(() =>
  selected.value.some(({ pkg }) => pkg.aptDependencies?.some((dep) => !dep.satisfied)),
);
let controller = new AbortController();
let resume: (() => void) | undefined;

watch(queueOpen, async (open) => {
  if (open) {
    queueMounted.value = true;
    await nextTick();
    if (!queueOpen.value || !queueDialog.value) return;
    if (!queueDialog.value.open) queueDialog.value.showModal();
    motion.enter(queueDialog.value, undefined, "dialog");
  } else {
    await nextTick();
    if (queueOpen.value) return;
    if (queueDialog.value?.open) {
      motion.leave(
        queueDialog.value,
        () => {
          if (!queueOpen.value) {
            if (queueDialog.value?.open) queueDialog.value.close();
            queueMounted.value = false;
            tasks.value = [];
          }
        },
        "dialog",
      );
    } else {
      queueMounted.value = false;
      tasks.value = [];
    }
  }
});

watch(isRunning, async (active) => {
  if (!active && queueOpen.value) {
    await nextTick();
    doneButton.value?.focus({ preventScroll: true });
  }
});

function closeQueue() {
  if (isRunning.value) return;
  queueOpen.value = false;
}

function onQueueCancel(event: Event) {
  event.preventDefault();
  if (!isRunning.value) closeQueue();
}

function disposeQueue() {
  controller.abort();
  resume?.();
  running.value = false;
  queueOpen.value = false;
  queueMounted.value = false;
  if (queueDialog.value?.open) queueDialog.value.close();
  drafts.value = [];
  tasks.value = [];
  reviewing.value = false;
}
watch(
  () => props.accountId,
  () => {
    disposeQueue();
    controller = new AbortController();
    busy.value = false;
  },
);
onBeforeUnmount(disposeQueue);

function review(packages: CatalogEntry[]) {
  if (
    busy.value ||
    queueOpen.value ||
    !props.canManage ||
    !packages.length ||
    packages.some((pkg) => !pkg.signatureTrusted || !pkg.action)
  )
    return;
  drafts.value = packages.map((pkg) => ({
    pkg,
    checked: true,
    grants: packageChanges(pkg, currentApps.value.get(pkg.appId)).grants,
    expectedUpdatedAtMs: currentApps.value.get(pkg.appId)?.updatedAtMs ?? 0,
    attempted: false,
    retryable: true,
    state: "queued",
    bytes: 0,
    total: pkg.sizeBytes,
    error: "",
  }));
  autoInstall.value = true;
  reviewing.value = true;
}
defineExpose({ review });

function isCurrent(task: Task) {
  const pkg = task.pkg;
  if ((currentApps.value.get(pkg.appId)?.updatedAtMs ?? 0) !== task.expectedUpdatedAtMs)
    return false;
  const src = sources.value.get(pkg.sourceId);
  if (src) {
    const status = indexStatus(src, props.overview.publishers);
    if (!src.enabled || status === "expiredIndex" || status === "indexBlocked") return false;
  }
  return (
    props.canManage &&
    props
      .history(pkg.appId)
      .some(
        (item) =>
          item.signatureTrusted &&
          item.action === pkg.action &&
          item.installedVersion === pkg.installedVersion &&
          item.sourceId === pkg.sourceId &&
          item.publisherKeyId === pkg.publisherKeyId &&
          item.version === pkg.version &&
          item.sha256 === pkg.sha256 &&
          JSON.stringify(item.capabilities) === JSON.stringify(pkg.capabilities) &&
          JSON.stringify(item.aptDependencies?.map((d) => [d.package, d.minVersion])) ===
            JSON.stringify(pkg.aptDependencies?.map((d) => [d.package, d.minVersion])),
      )
  );
}

async function waitIfPaused(task: Task) {
  if (task.state !== "pausing") return;
  task.state = "paused";
  await new Promise<void>((resolve) => {
    resume = resolve;
  });
  resume = undefined;
  task.state = "downloading";
}

async function install(task: Task, signal: AbortSignal) {
  const pkg = task.pkg;
  const identity: SourcePackageIdentity = {
    sourceId: pkg.sourceId,
    appId: pkg.appId,
    publisherKeyId: pkg.publisherKeyId,
    version: pkg.version,
    sha256: pkg.sha256,
  };
  if (!isCurrent(task)) throw new Error(props.t("staleApproval"));
  if (sources.value.get(pkg.sourceId)?.kind === "http") {
    task.state = "downloading";
    task.bytes = 0;
    for (;;) {
      const part = await packageStoreApi.downloadSource(identity, signal);
      if (signal.aborted) return;
      if (
        !Number.isSafeInteger(part.downloadedBytes) ||
        !Number.isSafeInteger(part.totalBytes) ||
        part.totalBytes !== pkg.sizeBytes ||
        part.totalBytes <= 0 ||
        part.downloadedBytes <= task.bytes ||
        part.downloadedBytes > part.totalBytes ||
        part.complete !== (part.downloadedBytes === part.totalBytes)
      )
        throw new Error(props.t("invalidProgress"));
      task.bytes = part.downloadedBytes;
      task.total = part.totalBytes;
      await waitIfPaused(task);
      if (signal.aborted) return;
      if (!props.canManage) throw new Error(props.t("staleApproval"));
      if (part.complete) break;
    }
  }
  if (!isCurrent(task)) throw new Error(props.t("staleApproval"));
  task.state = "installing";
  task.attempted = true;
  await packageStoreApi.installSource({
    ...identity,
    allowDowngrade: pkg.action === "downgrade",
    expectedUpdatedAtMs: task.expectedUpdatedAtMs,
    grantedCapabilities: task.grants,
    autoInstallAptDependencies: approvedAutoInstall,
  });
  task.state = "succeeded";
}

function reconcile(task: Task) {
  if (task.state !== "failed") return;
  const { pkg } = task;
  const app = currentApps.value.get(pkg.appId);
  if (
    (pkg.action === "install" || pkg.action === "update") &&
    app?.publisherKeyId === pkg.publisherKeyId &&
    app.activeVersion === pkg.version
  ) {
    task.state = "succeeded";
    task.error = "";
  } else if (task.retryable && !isCurrent(task)) {
    task.retryable = false;
    task.error = props.t("staleApproval");
  }
}

async function execute() {
  if (busy.value || !props.canManage || !selected.value.length) return;
  const { signal } = controller;
  busy.value = true;
  try {
    if (!(await props.authorize()) || signal.aborted) return;
    approvedAutoInstall = autoInstall.value;
    const batch = selected.value;
    running.value = true;
    tasks.value = batch;
    queueOpen.value = true;
    reviewing.value = false;
    drafts.value = [];
    for (const task of batch) {
      if (signal.aborted || !props.canManage) break;
      if (task.state === "succeeded") continue;
      task.error = "";
      try {
        await install(task, signal);
      } catch (err) {
        task.state = "failed";
        task.error = err instanceof Error ? err.message : props.t("failed");
        if (task.attempted && task.pkg.action === "reinstall") {
          task.retryable = false;
          task.error = props.t("uncertain");
        } else if ((err as { status?: number })?.status === 409) {
          task.retryable = false;
          task.error = props.t("staleApproval");
        }
      }
    }
    if (
      !signal.aborted &&
      (await props.refresh(batch.some((task) => task.attempted))) &&
      !signal.aborted
    ) {
      batch.forEach(reconcile);
    }
    if (!signal.aborted) {
      for (const task of batch) {
        if (task.state === "succeeded") {
          void feedback.tip({
            type: "success",
            content: `${task.pkg.name} v${task.pkg.version} · ${props.t("succeeded")}`,
          });
        } else if (task.state === "failed") {
          void feedback.tip({
            type: "error",
            content: `${task.pkg.name} · ${task.error || props.t("failed")}`,
          });
        }
      }
      if (batch.length <= 1) {
        queueOpen.value = false;
      }
    }
  } finally {
    if (!signal.aborted) {
      running.value = false;
      busy.value = false;
      if (tasks.value.length <= 1) {
        queueOpen.value = false;
      }
    }
  }
}
</script>

<template>
  <FormModal
    :open="reviewing"
    :title="t(drafts.length > 1 ? 'reviewBatch' : 'review')"
    :busy="busy"
    :busy-text="t('working')"
    :show-reset="false"
    initial-focus="cancel"
    :confirm-disabled="!selected.length || !canManage"
    :confirm-text="t(downgrade ? 'approveDowngrade' : 'approve')"
    @cancel="
      reviewing = false;
      drafts = [];
    "
    @confirm="execute()"
  >
    <div class="approval">
      <section v-for="task in drafts" :key="task.pkg.appId">
        <label class="release-title">
          <input
            v-if="drafts.length > 1"
            v-model="task.checked"
            type="checkbox"
            :aria-label="t('selectPackage') + ' ' + task.pkg.name"
          />
          <strong>{{ task.pkg.name }}</strong>
          <span v-if="task.pkg.installedVersion">v{{ task.pkg.installedVersion }} →</span>
          v{{ task.pkg.version }}
        </label>
        <small
          >{{ task.pkg.appId }} · {{ task.pkg.sourceName }} · {{ t("publisher") }}
          {{ task.pkg.publisherKeyId }}</small
        >
        <p v-if="task.pkg.action === 'downgrade'" class="warning">{{ t("downgradeWarning") }}</p>
        <PackageChanges
          v-if="task.checked"
          v-model="task.grants"
          :pkg="task.pkg"
          :app="currentApps.get(task.pkg.appId)"
          :t="t"
        />
      </section>
      <label v-if="requiresApt"
        ><input v-model="autoInstall" type="checkbox" /> {{ t("autoInstall") }}</label
      >
    </div>
  </FormModal>

  <dialog
    ref="queueDialog"
    class="form-modal queue-modal"
    :aria-label="t('queue')"
    @cancel="onQueueCancel"
  >
    <div v-if="queueMounted" class="form-modal-form queue-modal-content">
      <header class="modal-title">
        <div class="modal-title-content">
          <h2>{{ t(tasks.length > 1 ? "queueBatchTitle" : "queue") }}</h2>
          <span class="queue-counter">{{ completedCount }} / {{ tasks.length }}</span>
        </div>
        <button
          type="button"
          class="queue-close-btn"
          :disabled="isRunning"
          :aria-label="t('closeDialog')"
          @click="closeQueue"
        >
          <X :size="16" />
        </button>
      </header>

      <div class="modal-body queue-modal-body">
        <div class="queue-summary">
          <div class="queue-summary-top">
            <span class="queue-summary-label">
              {{
                isRunning
                  ? t("queueProgress")
                  : failedCount > 0
                    ? t("queueCompletedWithErrors")
                    : t("queueCompleted")
              }}
            </span>
            <span class="queue-summary-percent">{{ overallPercent }}%</span>
          </div>
          <div class="queue-overall-track" aria-hidden="true">
            <div
              class="queue-overall-fill"
              :class="{
                'has-errors': !isRunning && failedCount > 0,
                'is-complete': !isRunning && failedCount === 0,
              }"
              :style="{ transform: `scaleX(${overallRatio})` }"
            />
          </div>
          <div class="queue-stats">
            <span class="queue-stat is-done">
              <CheckCircle2 :size="14" />
              {{ t("queueStatDone") }} {{ succeededCount }}
            </span>
            <span v-if="runningCount > 0" class="queue-stat is-running">
              <Loader2 :size="14" class="spin-icon" />
              {{ t("queueStatRunning") }} {{ runningCount }}
            </span>
            <span v-if="queuedCount > 0" class="queue-stat is-queued">
              <Clock :size="14" />
              {{ t("queueStatQueued") }} {{ queuedCount }}
            </span>
            <span v-if="failedCount > 0" class="queue-stat is-failed">
              <XCircle :size="14" />
              {{ t("queueStatFailed") }} {{ failedCount }}
            </span>
          </div>
        </div>

        <section class="queue" :aria-label="t('queue')">
          <div
            v-for="task in tasks"
            :key="task.pkg.appId"
            class="queue-item"
            :class="`state-${task.state}`"
          >
            <div class="queue-item-main">
              <span class="queue-item-icon" aria-hidden="true">
                <CheckCircle2 v-if="task.state === 'succeeded'" :size="16" />
                <XCircle v-else-if="task.state === 'failed'" :size="16" />
                <Pause v-else-if="task.state === 'paused'" :size="16" />
                <Loader2
                  v-else-if="
                    task.state === 'downloading' ||
                    task.state === 'pausing' ||
                    task.state === 'installing'
                  "
                  :size="16"
                  class="spin-icon"
                />
                <Clock v-else :size="16" />
              </span>
              <div class="queue-item-info">
                <div class="queue-item-head">
                  <strong class="queue-item-name">{{ task.pkg.name }}</strong>
                  <span class="queue-item-ver">
                    <template v-if="task.pkg.installedVersion">
                      v{{ task.pkg.installedVersion }} →
                    </template>
                    v{{ task.pkg.version }}
                  </span>
                </div>
                <p v-if="task.state === 'failed' && task.error" class="queue-item-error">
                  {{ task.error }}
                </p>
              </div>
              <span class="queue-item-status" role="status">{{ t(task.state) }}</span>
            </div>

            <div
              v-if="['downloading', 'pausing', 'paused'].includes(task.state)"
              class="queue-item-transfer"
            >
              <progress :aria-label="task.pkg.name" :value="task.bytes" :max="task.total || 1" />
              <span class="queue-item-bytes">
                {{ formatSize(task.bytes) }} / {{ formatSize(task.total) }}
              </span>
              <button
                v-if="task.state === 'downloading'"
                class="button secondary queue-ctrl-btn"
                type="button"
                @click="task.state = 'pausing'"
              >
                <Pause :size="14" />{{ t("pause") }}
              </button>
              <button
                v-if="task.state === 'paused'"
                class="button primary queue-ctrl-btn"
                type="button"
                @click="resume?.()"
              >
                <Play :size="14" />{{ t("resume") }}
              </button>
            </div>
          </div>
        </section>
      </div>

      <footer class="modal-footer queue-modal-footer">
        <span class="queue-footer-hint">{{ isRunning ? t("queueRunning") : "" }}</span>
        <span class="spacer" />
        <button
          ref="doneButton"
          type="button"
          class="button primary"
          :disabled="isRunning"
          @click="closeQueue"
        >
          {{ isRunning ? t("working") : t("close") }}
        </button>
      </footer>
    </div>
  </dialog>
</template>
<style scoped>
.approval {
  display: grid;
  gap: 12px;
  min-width: min(380px, 55vw);
  overflow-wrap: anywhere;
}
.approval section {
  display: grid;
  gap: 6px;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.approval label {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
}
.approval input {
  width: auto;
  flex: none;
}
.approval small {
  color: var(--text-muted);
}
.warning {
  margin: 0;
  color: var(--warning);
}

.queue-modal {
  box-sizing: border-box;
  width: min(580px, calc(100vw - 32px));
  padding: 0;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  overflow: hidden;
  font-variant-numeric: tabular-nums;
}
.queue-modal::backdrop {
  background: var(--backdrop);
}
.queue-modal .modal-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  min-height: 48px;
  padding: 8px 10px 8px 20px;
  color: var(--text-strong);
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}
.queue-modal .modal-title-content {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}
.queue-modal .modal-title-content h2 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
  line-height: 24px;
  color: var(--text-strong);
}
.queue-counter {
  display: inline-flex;
  align-items: center;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--surface-subtle);
  color: var(--text-muted);
  font-size: 12px;
  font-weight: 600;
  white-space: nowrap;
}
.queue-close-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text);
  cursor: pointer;
}
.queue-close-btn:hover:not(:disabled) {
  background: var(--control-hover);
}
.queue-close-btn:active:not(:disabled) {
  background: var(--control-active);
}
.queue-close-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.queue-modal-body {
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding: 16px 20px;
  background: var(--surface);
  overflow: hidden;
}
.queue-summary {
  display: grid;
  gap: 8px;
  padding: 12px 14px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.queue-summary-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: 13px;
}
.queue-summary-label {
  color: var(--text-strong);
  font-weight: 600;
}
.queue-summary-percent {
  color: var(--accent-text);
  font-weight: 600;
  font-size: 13px;
}
.queue-overall-track {
  position: relative;
  height: 6px;
  width: 100%;
  border-radius: 999px;
  background: var(--surface-subtle);
  overflow: hidden;
}
.queue-overall-fill {
  height: 100%;
  width: 100%;
  border-radius: 999px;
  background: var(--accent);
  transform-origin: left center;
  transition:
    transform var(--motion-normal, 160ms) var(--motion-ease-standard, ease),
    background-color var(--motion-normal, 160ms) var(--motion-ease-standard, ease);
}
.queue-overall-fill.is-complete {
  background: var(--success);
}
.queue-overall-fill.has-errors {
  background: var(--warning);
}
.queue-stats {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  font-size: 12px;
}
.queue-stat {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  color: var(--text-muted);
}
.queue-stat.is-done {
  color: var(--success);
}
.queue-stat.is-running {
  color: var(--accent-text);
}
.queue-stat.is-failed {
  color: var(--danger);
}

.queue {
  display: flex;
  flex-direction: column;
  gap: 8px;
  max-height: min(52vh, 380px);
  overflow-y: auto;
  padding-right: 4px;
}
.queue-item {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow-wrap: anywhere;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.queue-item.state-downloading,
.queue-item.state-pausing,
.queue-item.state-paused,
.queue-item.state-installing {
  background: var(--accent-soft);
  border-color: var(--accent-border);
}
.queue-item.state-failed {
  background: var(--danger-soft);
  border-color: color-mix(in srgb, var(--danger) 32%, var(--border));
}
.queue-item.state-succeeded {
  border-color: color-mix(in srgb, var(--success) 26%, var(--border));
}
.queue-item-main {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  min-width: 0;
}
.queue-item-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  margin-top: 2px;
  flex: none;
  color: var(--text-muted);
}
.queue-item.state-downloading .queue-item-icon,
.queue-item.state-pausing .queue-item-icon,
.queue-item.state-installing .queue-item-icon {
  color: var(--accent-text);
}
.queue-item.state-paused .queue-item-icon {
  color: var(--warning);
}
.queue-item.state-succeeded .queue-item-icon {
  color: var(--success);
}
.queue-item.state-failed .queue-item-icon {
  color: var(--danger);
}
.queue-item-info {
  flex: 1;
  min-width: 0;
  display: grid;
  gap: 4px;
}
.queue-item-head {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 6px;
}
.queue-item-name {
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
}
.queue-item-ver {
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 12px;
}
.queue-item-status {
  flex: none;
  white-space: nowrap;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-muted);
}
.queue-item.state-downloading .queue-item-status,
.queue-item.state-pausing .queue-item-status,
.queue-item.state-installing .queue-item-status {
  color: var(--accent-text);
}
.queue-item.state-paused .queue-item-status {
  color: var(--warning);
}
.queue-item.state-succeeded .queue-item-status {
  color: var(--success);
}
.queue-item.state-failed .queue-item-status {
  color: var(--danger);
}
.queue-item-error {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
  line-height: 1.45;
}
.queue-item-transfer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  padding-left: 26px;
}
.queue-item-transfer progress {
  flex: 1 1 120px;
  min-width: 100px;
  height: 6px;
  accent-color: var(--accent);
}
.queue-item-bytes {
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 12px;
  white-space: nowrap;
}
.queue-ctrl-btn {
  min-height: 28px;
  padding: 0 10px;
  font-size: 12px;
}
.queue-modal-footer {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 12px 20px;
  background: var(--surface-muted);
  border-top: 1px solid var(--border);
}
.queue-footer-hint {
  color: var(--text-muted);
  font-size: 12px;
}

.spin-icon {
  animation: queue-spin 800ms linear infinite;
}
@keyframes queue-spin {
  to {
    transform: rotate(360deg);
  }
}
@media (prefers-reduced-motion: reduce) {
  .spin-icon {
    animation: none;
  }
  .queue-overall-fill,
  .queue-item {
    transition: none;
  }
}
</style>
