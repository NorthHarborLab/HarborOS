<script setup lang="ts">
import { t, setLocale, timeZone, locale } from "./i18n";
import {
  type DesktopOpenParams,
  type DesktopHostDockerContainerAction,
  type DesktopHostDockerContainerActionInput,
  type DesktopHostDockerContainerItem,
  type DesktopHostDockerExecTicketInput,
  type DesktopHostDockerImageItem,
  type DesktopHostDockerOverview,
  type DesktopHostDockerPruneResult,
  type DesktopHostDockerPruneTarget,
  type DesktopHostDockerSaveStackInput,
  type DesktopHostDockerStackAction,
  type DesktopHostDockerStackDetail,
  type DesktopHostDockerStackSummary,
  type DesktopHostDockerStreamJob,
  type DesktopSudoStatus,
} from "@harbor/desktop-sdk";
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { BrushCleaning, RefreshCw, Shield, ShieldAlert, ShieldCheck } from "lucide-vue-next";
import { computed, defineAsyncComponent, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { createHostDockerModuleApi } from "./api";
import ComposeEditorModal from "./components/ComposeEditorModal.vue";
import ComposeStacksWorkspace from "./components/ComposeStacksWorkspace.vue";
import ContainerConfirmModal from "./components/ContainerConfirmModal.vue";
import { client } from "./desktop";
import ContainerLogsWorkspace from "./components/ContainerLogsWorkspace.vue";
import DockerContainersWorkspace from "./components/DockerContainersWorkspace.vue";
import DockerImagesWorkspace from "./components/DockerImagesWorkspace.vue";
import DockerJobStreamDrawer from "./components/DockerJobStreamDrawer.vue";
import DockerNetworksVolumesWorkspace from "./components/DockerNetworksVolumesWorkspace.vue";
import DockerOverviewWorkspace from "./components/DockerOverviewWorkspace.vue";
import DockerRegistryWorkspace from "./components/DockerRegistryWorkspace.vue";
import DockerPruneModal from "./components/DockerPruneModal.vue";
import DockerPullImageModal from "./components/DockerPullImageModal.vue";
import ImageRemoveConfirmModal from "./components/ImageRemoveConfirmModal.vue";
import {
  DOCKER_HOST_TARGETS,
  DOCKER_SECTIONS,
  PRUNE_TARGET_MAP,
  STACK_ACTION_META,
} from "./definitions/constants";
import type {
  DockerWorkspaceTab,
  StreamJobSourceKind,
  StreamJobTrackerState,
} from "./definitions/types";
import {
  computeSudoRemainingSeconds,
  errorMessage,
  formatBytes,
  formatCpuPercent,
  formatCountdownMmSs,
  getContainerActionMeta,
  isUserCancelledError,
  pollDockerStreamJob,
} from "./helpers";

import { containerUsage, summarizeStorage } from "./overview";
const ComposeImportModal = defineAsyncComponent(
  () => import("./components/ComposeImportModal.vue"),
);
const ContainerExecModal = defineAsyncComponent(
  () => import("./components/ContainerExecModal.vue"),
);

const widget = ref(false);
let widgetTicker: number | undefined;
const theme = bindModuleTheme(client);
const themeMode = ref<"light" | "dark">("light");

const ready = ref(false);
const actionBusy = ref(false);
const sudoBusy = ref(false);

const selectedHostId = ref(DOCKER_HOST_TARGETS[0]!.id);
const activeTab = ref<DockerWorkspaceTab>("containers");

const overview = ref<DesktopHostDockerOverview>();
const projects = shallowRef<DesktopHostDockerStackSummary[]>();
const inventory = shallowRef<DesktopHostDockerContainerItem[]>();
const usage = computed(() => containerUsage(inventory.value));
const storage = computed(() => summarizeStorage(overview.value));
const projectName = ref("");
const importTarget = ref<DesktopHostDockerStackSummary>();
const inventoryPending = ref(true);
let inventoryRequest = 0;
function openProject(name: string) {
  projectName.value = name;
  activeTab.value = "stacks";
}
async function afterImport(name: string) {
  importTarget.value = undefined;
  notify(t("已纳管 {0}，未执行部署。", name));
  await refreshInventory();
}
const overviewError = ref("");
const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());

const workspaceRef = ref<{ refresh: () => Promise<void> }>();

let sudoTicker: number | undefined;
let stopThemeWatch: (() => void) | undefined;
let jobAbortController: AbortController | undefined;

const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
let toastSeq = 0;
let toastTimer: number | undefined;

function notify(message: string, kind: "success" | "error" = "success"): void {
  toast.value = { id: ++toastSeq, type: kind, message };
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.value = undefined;
  }, 4000);
}

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));
const allowSudo = computed(() => sudoStatus.value?.allowSudo ?? true);
const effectiveCanManage = computed(() => allowSudo.value || isSudoElevated.value);

const engineLabel = computed(() => {
  const engine = overview.value;
  if (!engine) return overviewError.value ? t("无法连接") : t("连接中…");
  if (!engine.available) return t("Docker 未就绪");
  return engine.serverVersion ? `Engine v${engine.serverVersion}` : t("Engine 已就绪");
});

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

function applySudoStatus(next: DesktopSudoStatus): void {
  nowMs.value = Date.now();
  sudoStatus.value = next;
  syncSudoTicker();
}

const api = createHostDockerModuleApi({
  client,
  isCurrentlyElevated: () => isSudoElevated.value,
  onSudoStatus: applySudoStatus,
});

// Container confirmation modal state
const containerConfirmOpen = ref(false);
const containerConfirmTarget = ref<DesktopHostDockerContainerItem>();
const containerConfirmAction = ref<DesktopHostDockerContainerAction>();

const logContainerId = ref("");

// Container interactive xterm modal state
const execModalOpen = ref(false);
const execTarget = ref<DesktopHostDockerContainerItem>();

// Compose editor modal state
const composeEditorOpen = ref(false);
const composeEditorMode = ref<"create" | "edit">("create");
const composeDetail = ref<DesktopHostDockerStackDetail>();
const composeDetailLoading = ref(false);
const composeSaving = ref(false);

// Pull & remove image modal state
const pullModalOpen = ref(false);
const pullReference = ref("");
const removeImageModalOpen = ref(false);
const removeImageTarget = ref<DesktopHostDockerImageItem>();

// Prune modal state
const pruneModalOpen = ref(false);
const pruneInitialTarget = ref<DesktopHostDockerPruneTarget>("containers");
const lastPruneResult = ref<DesktopHostDockerPruneResult>();

// Streaming job drawer state (Compose & Image Pull)
const jobDrawerOpen = ref(false);
const activeStreamJob = ref<StreamJobTrackerState>();

async function refreshSudoStatus(): Promise<void> {
  try {
    const status = await client.sudo.status();
    applySudoStatus(status);
  } catch {
    // Non-fatal fallback
  }
}

async function refreshOverview(silent = false): Promise<void> {
  try {
    overview.value = await api.overview();
    overviewError.value = "";
  } catch (error) {
    overview.value = undefined;
    overviewError.value = errorMessage(error, t("读取 Docker 引擎信息失败"));
    if (!silent && activeTab.value !== "overview") notify(overviewError.value, "error");
  }
}

async function refreshInventory(): Promise<void> {
  const id = ++inventoryRequest;
  inventoryPending.value = true;
  const [containers, stacks] = await Promise.allSettled([
    api.containers({ all: true, sortBy: "name", sortOrder: "asc" }),
    api.stacks(),
  ]);
  if (id !== inventoryRequest) return;
  inventoryPending.value = false;
  inventory.value = containers.status === "fulfilled" ? containers.value.items : undefined;
  projects.value = stacks.status === "fulfilled" ? stacks.value : undefined;
  if (containers.status === "rejected")
    notify(errorMessage(containers.reason, t("加载容器列表失败")), "error");
  if (stacks.status === "rejected")
    notify(errorMessage(stacks.reason, t("加载项目列表失败")), "error");
}

async function refreshActiveWorkspace(): Promise<void> {
  await Promise.all([refreshInventory(), workspaceRef.value?.refresh()]);
}

async function refreshAll(): Promise<void> {
  await Promise.all([refreshSudoStatus(), refreshOverview(), refreshActiveWorkspace()]);
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation(t("使用 Harbor Docker 管理宿主机 Docker"));
    applySudoStatus(next);
    notify(t("已开启短时 Sudo 管理员提权"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("Sudo 提权失败")), "error");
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
    notify(t("已退出 Sudo 提权状态"));
  } catch (error) {
    notify(errorMessage(error, t("退出 Sudo 提权失败")), "error");
  } finally {
    sudoBusy.value = false;
  }
}

// Container actions, logs, and exec terminal
function handleRequestContainerAction(
  row: DesktopHostDockerContainerItem,
  action: DesktopHostDockerContainerAction,
): void {
  if (actionBusy.value) return;
  const meta = getContainerActionMeta(action);
  if (meta.requiresConfirm || row.protected) {
    containerConfirmTarget.value = row;
    containerConfirmAction.value = action;
    containerConfirmOpen.value = true;
    return;
  }
  void executeContainerAction(row, { action });
}

async function confirmContainerAction(input: DesktopHostDockerContainerActionInput): Promise<void> {
  const target = containerConfirmTarget.value;
  if (!target) return;
  await executeContainerAction(target, input, () => {
    containerConfirmOpen.value = false;
    containerConfirmTarget.value = undefined;
    containerConfirmAction.value = undefined;
  });
}

async function executeContainerAction(
  row: DesktopHostDockerContainerItem,
  input: DesktopHostDockerContainerActionInput,
  onDone?: () => void,
): Promise<void> {
  if (actionBusy.value) return;
  const meta = getContainerActionMeta(input.action);
  actionBusy.value = true;
  try {
    await api.containerAction(row.id, `${meta.label} ${row.name}`, input);
    onDone?.();
    notify(t("容器 {0} 已执行「{1}」", row.name, meta.label));
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("容器「{0}」操作失败", meta.label)), "error");
    }
  } finally {
    actionBusy.value = false;
  }
}

function handleOpenContainerLogs(row: DesktopHostDockerContainerItem): void {
  logContainerId.value = row.id;
  activeTab.value = "logs";
}

function handleOpenContainerExec(row: DesktopHostDockerContainerItem): void {
  execTarget.value = row;
  execModalOpen.value = true;
}

function openContainerTerminal(
  containerId: string,
  containerName: string,
  input: DesktopHostDockerExecTicketInput,
) {
  return api.openTerminal(containerId, containerName, input);
}

// Stream Job Runner (Compose & Image Pull)
function launchStreamJobPolling(
  sourceKind: StreamJobSourceKind,
  title: string,
  initialJob: DesktopHostDockerStreamJob,
): void {
  jobAbortController?.abort();
  const controller = new AbortController();
  jobAbortController = controller;
  jobDrawerOpen.value = true;

  const fetchNext =
    sourceKind === "stack"
      ? (jobId: string, afterSeq: number) => api.getStackJob(jobId, afterSeq)
      : (jobId: string, afterSeq: number) => api.getImageJob(jobId, afterSeq);

  void pollDockerStreamJob({
    initial: initialJob,
    sourceKind,
    title,
    fetchNext,
    signal: controller.signal,
    onUpdate: (state) => {
      activeStreamJob.value = state;
    },
  })
    .then(async (finalState) => {
      if (controller.signal.aborted) return;
      if (finalState.status === "succeeded") {
        notify(t("{0} 执行完成", title));
      } else if (finalState.status === "failed") {
        notify(finalState.errorMessage || t("{0} 执行失败", title), "error");
      }
      await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
    })
    .catch((error) => {
      if (!controller.signal.aborted) {
        notify(errorMessage(error, t("轮询后台流式作业状态失败")), "error");
      }
    });
}

// Compose Stack Create / Edit / Actions
function handleOpenCreateStack(): void {
  composeEditorMode.value = "create";
  composeDetail.value = undefined;
  composeDetailLoading.value = false;
  composeEditorOpen.value = true;
}

async function handleOpenEditStack(stack: DesktopHostDockerStackSummary): Promise<void> {
  composeEditorMode.value = "edit";
  composeDetail.value = undefined;
  composeDetailLoading.value = true;
  composeEditorOpen.value = true;
  try {
    composeDetail.value = await api.readStack(stack.name);
  } catch (error) {
    notify(errorMessage(error, t("读取 Compose 项目栈 {0} 失败", stack.name)), "error");
    composeEditorOpen.value = false;
  } finally {
    composeDetailLoading.value = false;
  }
}

async function handleSaveComposeStack(payload: {
  name: string;
  input: DesktopHostDockerSaveStackInput;
  deployUp: boolean;
}): Promise<void> {
  if (composeSaving.value) return;
  composeSaving.value = true;
  try {
    await api.saveStack(payload.name, payload.input);
    composeEditorOpen.value = false;
    notify(t("Compose 项目栈 {0} 编排文件已保存", payload.name));
    await refreshActiveWorkspace();

    if (payload.deployUp) {
      const job = await api.startStackJob(payload.name, "up -d", {
        action: "up",
        removeOrphans: true,
      });
      launchStreamJobPolling("stack", t("Compose 部署 ({0} · up -d)", payload.name), job);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("保存 Compose 项目栈 {0} 失败", payload.name)), "error");
    }
  } finally {
    composeSaving.value = false;
  }
}

async function handleTriggerStackAction(
  stack: DesktopHostDockerStackSummary,
  action: DesktopHostDockerStackAction,
): Promise<void> {
  if (actionBusy.value) return;
  const meta = STACK_ACTION_META[action];
  actionBusy.value = true;
  try {
    const job = await api.startStackJob(stack.name, meta.commandHint, {
      action,
      ...(action === "up" || action === "down" ? { removeOrphans: true } : {}),
    });
    launchStreamJobPolling(
      "stack",
      t("Compose 编排 ({0} · {1})", stack.name, meta.commandHint),
      job,
    );
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("启动 Compose 作业 ({0}) 失败", meta.commandHint)), "error");
    }
  } finally {
    actionBusy.value = false;
  }
}

function openPullDialog(reference = ""): void {
  pullReference.value = reference;
  pullModalOpen.value = true;
}

async function handleConfirmPullImage(reference: string): Promise<void> {
  if (actionBusy.value) return;
  actionBusy.value = true;
  try {
    const job = await api.pullImage({ reference });
    pullModalOpen.value = false;
    launchStreamJobPolling("image", t("拉取镜像 ({0})", reference), job);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("启动镜像拉取 ({0}) 失败", reference)), "error");
    }
  } finally {
    actionBusy.value = false;
  }
}

function handleRequestRemoveImage(image: DesktopHostDockerImageItem): void {
  removeImageTarget.value = image;
  removeImageModalOpen.value = true;
}

async function handleConfirmRemoveImage(payload: {
  id: string;
  label: string;
  force: boolean;
}): Promise<void> {
  if (actionBusy.value) return;
  actionBusy.value = true;
  try {
    await api.removeImage(payload.id, payload.label, payload.force);
    removeImageModalOpen.value = false;
    removeImageTarget.value = undefined;
    notify(t("镜像 {0} 已移除", payload.label));
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("删除镜像 {0} 失败", payload.label)), "error");
    }
  } finally {
    actionBusy.value = false;
  }
}

// Prune
function openPruneDialog(target: DesktopHostDockerPruneTarget = "containers"): void {
  pruneInitialTarget.value = target;
  pruneModalOpen.value = true;
}

async function handleConfirmPrune(target: DesktopHostDockerPruneTarget): Promise<void> {
  if (actionBusy.value) return;
  const meta = PRUNE_TARGET_MAP[target];
  actionBusy.value = true;
  try {
    const res = await api.prune(target, meta.label);
    lastPruneResult.value = res;
    notify(
      t("清理完成：移除 {0} 项，回收空间 {1}", res.deletedCount, formatBytes(res.reclaimedBytes)),
    );
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, t("执行 Docker 资源清理失败")), "error");
    }
  } finally {
    actionBusy.value = false;
  }
}

async function openFile(params?: DesktopOpenParams) {
  if (params?.intent !== "open-compose" || typeof params.filePath !== "string") return;
  activeTab.value = "stacks";
  try {
    // File associations carry a path. Only a desktop file grant authorizes access.
    const grant =
      typeof params.grantToken === "string"
        ? params.grantToken
        : (
            await client.dialogs.openFile({
              title: t("选择 Compose 文件"),
              initialPath: params.filePath,
              accept: [".yml", ".yaml"],
            })
          )?.grantToken;
    if (!grant) return;
    const { content } = await api.importCompose(grant);
    const { previewCompose } = await import("./composeImport");
    const draft = previewCompose(content, "");
    handleOpenCreateStack();
    composeDetail.value = {
      name: draft.declared,
      directory: "",
      composeFile: "compose.yaml",
      managed: false,
      content,
      envContent: null,
      updatedAt: null,
    };
  } catch (error) {
    notify(errorMessage(error, t("导入 Compose 文件失败")), "error");
  }
}

const offLocale = client.locale.subscribe(setLocale);
const offTimeZone = client.timeZone.subscribe((zone) => {
  timeZone.value = zone;
});
const stopCommand = client.commands.onExecute(({ id }) => {
  if (id === "refresh-containers") {
    activeTab.value = "containers";
    void refreshAll();
  }
});
const stopOpened = client.on(
  "window-opened",
  (params) => void openFile(params as DesktopOpenParams),
);

onMounted(async () => {
  stopThemeWatch = client.theme.subscribe((nextTheme) => {
    themeMode.value = nextTheme.mode === "dark" ? "dark" : "light";
  });
  try {
    const context = await client.ready();
    theme.initialize(context);
    setLocale(context.locale);
    timeZone.value = context.timeZone;
    themeMode.value = context.theme === "dark" ? "dark" : "light";
    widget.value = context.mode === "widget" || context.mode === "widget-popover";
    ready.value = true;
    if (widget.value) {
      await refreshOverview(true);
      widgetTicker = window.setInterval(() => void refreshOverview(true), 30000);
    } else {
      await Promise.all([refreshSudoStatus(), refreshOverview(), refreshInventory()]);
      await openFile(context.params);
    }
  } catch (error) {
    notify(errorMessage(error, t("连接桌面工作台宿主失败")), "error");
  }
});

onBeforeUnmount(() => {
  jobAbortController?.abort();
  stopOpened();
  stopCommand();
  offLocale();
  offTimeZone();
  window.clearInterval(widgetTicker);
  stopThemeWatch?.();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="hd-app" data-testid="host-docker-app">
    <FeedbackToast :notice="toast" @dismiss="toast = undefined" />

    <section v-if="widget" class="hd-widget">
      <strong>Harbor Docker</strong>
      <span>{{ engineLabel }}</span>
      <span v-if="overview?.available" class="hd-num">
        {{ overview.containersRunning }} / {{ overview.containersTotal }} {{ t("容器运行中") }}
      </span>
      <button type="button" class="button" @click="client.widgets.openApp()">
        {{ t("打开") }}
      </button>
    </section>
    <template v-else-if="ready">
      <nav class="hd-nav" :aria-label="t('Harbor Docker 功能导航')">
        <button
          v-for="section in DOCKER_SECTIONS"
          :key="section.id"
          type="button"
          :aria-current="activeTab === section.id ? 'page' : undefined"
          :data-testid="`docker-tab-${section.id}`"
          @click="activeTab = section.id"
        >
          <component :is="section.icon" :size="16" aria-hidden="true" />
          {{ section.label }}
        </button>
      </nav>
      <div :key="locale" class="hd-content" :class="{ 'hd-home': activeTab === 'overview' }">
        <div v-if="activeTab === 'overview'" class="hd-topbar">
          <h2>{{ t("资源总览") }}</h2>
          <button
            v-if="effectiveCanManage"
            type="button"
            class="button primary"
            :disabled="actionBusy"
            data-testid="docker-open-prune"
            @click="openPruneDialog('containers')"
          >
            <BrushCleaning :size="14" />
            {{ t("清理资源") }}
          </button>
        </div>
        <DockerOverviewWorkspace
          v-if="activeTab === 'overview'"
          :overview="overview"
          :error="overviewError"
          :stacks-count="projects?.length"
          @navigate="activeTab = $event"
        />

        <div
          v-else-if="
            inventoryPending && !inventory && (activeTab === 'containers' || activeTab === 'stacks')
          "
          role="status"
          class="hd-empty-state"
        >
          {{ t("正在读取容器和项目…") }}
        </div>
        <DockerContainersWorkspace
          v-else-if="activeTab === 'containers'"
          :items="inventory ?? []"
          :projects="projects ?? []"
          :usage="usage"
          @open-project="openProject"
          @import-stack="importTarget = $event"
          :overview="overview"
          :can-manage="effectiveCanManage"
          :busy="actionBusy"
          @notify="notify"
          @request-action="handleRequestContainerAction"
          @open-logs="handleOpenContainerLogs"
          @open-exec="handleOpenContainerExec"
        />

        <ComposeStacksWorkspace
          v-else-if="activeTab === 'stacks'"
          v-model:project-name="projectName"
          :api="api"
          :items="inventory ?? []"
          :projects="projects ?? []"
          :can-manage="effectiveCanManage"
          :busy="actionBusy"
          :has-recent-job="activeStreamJob?.sourceKind === 'stack'"
          @notify="notify"
          @import-stack="importTarget = $event"
          @request-action="handleRequestContainerAction"
          @open-exec="handleOpenContainerExec"
          @create-stack="handleOpenCreateStack"
          @edit-stack="handleOpenEditStack"
          @stack-action="handleTriggerStackAction"
          @open-job-drawer="jobDrawerOpen = true"
        />

        <DockerImagesWorkspace
          v-else-if="activeTab === 'images'"
          ref="workspaceRef"
          :api="api"
          :can-manage="effectiveCanManage"
          :busy="actionBusy"
          :has-recent-job="Boolean(activeStreamJob && activeStreamJob.sourceKind === 'image')"
          @notify="notify"
          @open-pull="openPullDialog"
          :overview="overview"
          @refresh-storage="refreshOverview()"
          @open-registry="activeTab = 'registry'"
          @remove-image="handleRequestRemoveImage"
          @open-prune="openPruneDialog"
          @open-job-drawer="jobDrawerOpen = true"
        />

        <DockerRegistryWorkspace
          v-else-if="activeTab === 'registry'"
          ref="workspaceRef"
          :api="api"
          :can-manage="effectiveCanManage"
          :busy="actionBusy"
          :has-recent-job="activeStreamJob?.sourceKind === 'image'"
          @notify="notify"
          @open-pull="openPullDialog"
          @open-job-drawer="jobDrawerOpen = true"
        />

        <ContainerLogsWorkspace
          v-else-if="activeTab === 'logs'"
          ref="workspaceRef"
          v-model="logContainerId"
          :api="api"
          @notify="notify"
        />

        <DockerNetworksVolumesWorkspace
          v-else
          ref="workspaceRef"
          :api="api"
          :can-manage="effectiveCanManage"
          :busy="actionBusy"
          @notify="notify"
          @open-prune="openPruneDialog"
        />
      </div>
      <footer class="hd-footer">
        <span
          class="hd-engine-badge"
          :data-ready="!!overview?.available"
          :data-tone="overviewError || (overview && !overview.available) ? 'danger' : undefined"
        >
          {{ overview?.available ? t("引擎运行中") : engineLabel }}</span
        >
        <span v-if="overview?.serverVersion" class="hd-version hd-mono">{{ engineLabel }}</span>
        <span>CPU {{ formatCpuPercent(usage.cpu) }}</span>
        <span>{{ t("内存") }} {{ formatBytes(usage.memory) }}</span>
        <span class="hd-storage"
          >{{ t("存储") }} {{ storage.partial ? "≥ " : "" }}{{ formatBytes(storage.bytes) }}</span
        >
        <div class="hd-host-selector">
          <select
            v-model="selectedHostId"
            :aria-label="t('选择目标 Docker 主机')"
            data-testid="docker-host-selector"
          >
            <option
              v-for="host in DOCKER_HOST_TARGETS"
              :key="host.id"
              :value="host.id"
              :disabled="host.disabled"
            >
              {{ host.kind === "local" ? t("本机") : host.label }}
            </option>
          </select>
        </div>

        <div v-if="isSudoElevated" class="hd-sudo-group">
          <span class="hd-sudo-badge elevated hd-num">
            <ShieldCheck :size="14" />
            {{ t("Sudo 已提权 (") }}{{ sudoCountdownLabel }})
          </span>
          <button
            type="button"
            class="hd-sudo-revoke"
            :disabled="sudoBusy"
            @click="handleRevokeSudo"
          >
            {{ t("退出提权") }}
          </button>
        </div>
        <button
          v-else-if="allowSudo"
          type="button"
          class="button"
          :disabled="sudoBusy"
          data-testid="docker-sudo-elevate"
          @click="handleManualElevate"
        >
          <Shield :size="14" />
          {{ t("Sudo 提权") }}
        </button>
        <span v-else class="hd-sudo-badge readonly">
          <ShieldAlert :size="14" />
          {{ t("只读模式") }}
        </span>

        <button
          type="button"
          class="button"
          :disabled="actionBusy"
          data-testid="docker-refresh-all"
          @click="refreshAll"
        >
          <RefreshCw :size="14" />
          {{ t("刷新") }}
        </button>
      </footer>
      <ComposeImportModal
        v-if="effectiveCanManage && importTarget"
        :stack="importTarget"
        :api="api"
        @cancel="importTarget = undefined"
        @imported="afterImport"
      />
    </template>

    <section v-else class="hd-empty-state" role="status">
      {{ t("正在连接工作台…") }}
    </section>

    <ContainerConfirmModal
      :open="containerConfirmOpen"
      :container="containerConfirmTarget"
      :action="containerConfirmAction"
      :busy="actionBusy"
      @cancel="containerConfirmOpen = false"
      @confirm="confirmContainerAction"
    />

    <ContainerExecModal
      v-if="execModalOpen"
      :open="execModalOpen"
      :container="execTarget"
      :theme-mode="themeMode"
      :open-terminal="openContainerTerminal"
      @close="execModalOpen = false"
    />

    <ComposeEditorModal
      :open="composeEditorOpen"
      :mode="composeEditorMode"
      :initial-detail="composeDetail"
      :loading="composeDetailLoading"
      :saving="composeSaving"
      :can-manage="effectiveCanManage"
      :fetch-latest-detail="(name) => api.readStack(name)"
      @cancel="composeEditorOpen = false"
      @save="handleSaveComposeStack"
    />

    <DockerPullImageModal
      :open="pullModalOpen"
      :initial-reference="pullReference"
      :busy="actionBusy"
      @cancel="pullModalOpen = false"
      @confirm="handleConfirmPullImage"
    />

    <ImageRemoveConfirmModal
      :open="removeImageModalOpen"
      :image="removeImageTarget"
      :busy="actionBusy"
      @cancel="removeImageModalOpen = false"
      @confirm="handleConfirmRemoveImage"
    />

    <DockerPruneModal
      :open="pruneModalOpen"
      :initial-target="pruneInitialTarget"
      :overview="overview"
      :busy="actionBusy"
      :last-result="lastPruneResult"
      @cancel="pruneModalOpen = false"
      @confirm="handleConfirmPrune"
    />

    <DockerJobStreamDrawer
      :open="jobDrawerOpen"
      :job="activeStreamJob"
      @close="jobDrawerOpen = false"
    />
  </main>
</template>
