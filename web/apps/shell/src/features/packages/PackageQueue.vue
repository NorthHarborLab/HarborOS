<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { Pause, Play, X } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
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

function disposeQueue() {
  controller.abort();
  resume?.();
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

async function execute(retry?: Task) {
  if (
    busy.value ||
    !props.canManage ||
    (retry ? retry.state !== "failed" || !retry.retryable : !selected.value.length)
  )
    return;
  const { signal } = controller;
  busy.value = true;
  try {
    if (retry) {
      if (!(await props.refresh(false)) || signal.aborted) return;
      reconcile(retry);
      if (!retry.retryable || retry.state !== "failed") return;
    }
    if (!(await props.authorize()) || signal.aborted) return;
    if (!retry) {
      approvedAutoInstall = autoInstall.value;
      tasks.value = selected.value;
      reviewing.value = false;
      drafts.value = [];
    }
    for (const task of retry ? [retry] : tasks.value) {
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
      (await props.refresh(tasks.value.some((task) => task.attempted))) &&
      !signal.aborted
    ) {
      tasks.value.forEach(reconcile);
    }
  } finally {
    if (!signal.aborted) busy.value = false;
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

  <section v-if="tasks.length" class="queue" :aria-label="t('queue')">
    <header>
      <strong
        >{{ t("queue") }} · {{ tasks.filter((task) => task.state === "succeeded").length }} /
        {{ tasks.length }}</strong
      >
      <button
        v-if="!busy"
        class="button"
        type="button"
        :aria-label="t('dismiss')"
        @click="tasks = []"
      >
        <X :size="14" />
      </button>
    </header>
    <div v-for="task in tasks" :key="task.pkg.appId" class="queue-item">
      <span>{{ task.pkg.name }} · v{{ task.pkg.version }}</span>
      <span role="status">{{ t(task.state) }}</span>
      <template v-if="['downloading', 'pausing', 'paused'].includes(task.state)">
        <progress :aria-label="task.pkg.name" :value="task.bytes" :max="task.total || 1" />
        <span>{{ formatSize(task.bytes) }} / {{ formatSize(task.total) }}</span>
        <button
          v-if="task.state === 'downloading'"
          class="button"
          type="button"
          @click="task.state = 'pausing'"
        >
          <Pause :size="14" />{{ t("pause") }}
        </button>
        <button v-if="task.state === 'paused'" class="button" type="button" @click="resume?.()">
          <Play :size="14" />{{ t("resume") }}
        </button>
      </template>
      <template v-if="task.state === 'failed'">
        <span role="alert">{{ task.error }}</span>
        <button
          v-if="task.retryable"
          class="button"
          type="button"
          :disabled="busy || !canManage"
          @click="execute(task)"
        >
          {{ t("retry") }}
        </button>
      </template>
    </div>
  </section>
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
.approval label,
.queue header,
.queue-item {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
}
.approval input {
  width: auto;
}
.approval small {
  color: var(--text-muted);
}
.warning {
  color: var(--warning);
}
.queue {
  max-height: 35%;
  overflow: auto;
  padding: 8px 16px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
  font-variant-numeric: tabular-nums;
}
.queue header {
  justify-content: space-between;
}
.queue-item {
  padding-block: 4px;
  overflow-wrap: anywhere;
}
.queue-item [role="alert"] {
  color: var(--danger);
}
.queue progress {
  width: 100px;
  accent-color: var(--accent);
}
</style>
