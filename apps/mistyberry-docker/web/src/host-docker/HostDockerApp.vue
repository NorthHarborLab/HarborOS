<script setup lang="ts">
import { t, setLocale, timeZone, locale } from "./i18n";
import {
  AppLoadingState,
  AppSidebarLayout,
  bindModuleTheme,
  useAppLoading,
  type AppNavItem,
  type DesktopOpenParams,
  type DesktopHostDockerContainerAction,
  type DesktopHostDockerContainerActionInput,
  type DesktopHostDockerContainerItem,
  type DesktopHostDockerExecTicketInput,
  type DesktopHostDockerImageItem,
  type DesktopHostDockerOverview,
  type DesktopHostDockerPruneTarget,
  type DesktopHostDockerSaveStackInput,
  type DesktopHostDockerStackAction,
  type DesktopHostDockerStackDetail,
  type DesktopHostDockerStackSummary,
  type DesktopHostDockerStreamJob,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { BrushCleaning, RefreshCw, Shield, ShieldAlert, ShieldCheck } from "lucide-vue-next";
import { computed, defineAsyncComponent, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { createHostDockerModuleApi } from "./api";
import ComposeEditorModal from "./components/ComposeEditorModal.vue";
import ComposeStacksWorkspace from "./components/ComposeStacksWorkspace.vue";
import ContainerConfirmModal from "./components/ContainerConfirmModal.vue";
import { client, feedback } from "./desktop";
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
let stopWidgetInvalidation: (() => void) | undefined;
let stopWidgetVisibility: (() => void) | undefined;
let onWidgetDocVisibility: (() => void) | undefined;
const widgetRefreshing = ref(false);
let disposed = false;
const theme = bindModuleTheme(client);
const themeMode = ref<"light" | "dark">("light");
const loading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const actionBusy = ref(false);
const sudoBusy = ref(false);

const selectedHostId = ref(DOCKER_HOST_TARGETS[0]!.id);
const activeTab = ref<DockerWorkspaceTab>("containers");
const sidebarCollapsed = ref(false);

const overview = ref<DesktopHostDockerOverview>();
const projects = shallowRef<DesktopHostDockerStackSummary[]>();
const inventory = shallowRef<DesktopHostDockerContainerItem[]>();
const usage = computed(() => containerUsage(inventory.value));
const storage = computed(() => summarizeStorage(overview.value));
const projectName = ref("");
const importTarget = ref<DesktopHostDockerStackSummary>();
const inventoryPending = ref(true);
let inventoryRequest = 0;

function notify(message: string, kind: "success" | "error" | "warning" | "info" = "success"): void {
  void feedback.tip[kind](message);
}

const navItems = computed<readonly AppNavItem[]>(() => {
  void locale.value;
  return DOCKER_SECTIONS.map((section) => ({
    id: section.id,
    label: section.label,
    title: section.label,
    icon: section.icon,
    badge:
      section.id === "stacks"
        ? projects.value?.length
        : section.id === "containers"
          ? (overview.value?.containersTotal ?? inventory.value?.length)
          : section.id === "images"
            ? overview.value?.imagesCount
            : section.id === "networks-volumes"
              ? overview.value?.networksCount
              : undefined,
  }));
});

function setActiveTab(next: string): void {
  activeTab.value = next as DockerWorkspaceTab;
}

function openProject(name: string) {
  projectName.value = name;
  activeTab.value = "stacks";
}

async function afterImport(name: string) {
  importTarget.value = undefined;
  void feedback.tip.success(t("已纳管 {0}，未执行部署。", name));
  await refreshInventory();
}

const overviewError = ref("");
const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());

const workspaceRef = ref<{ refresh: () => Promise<void> }>();

let sudoTicker: number | undefined;
let stopThemeWatch: (() => void) | undefined;
let jobAbortController: AbortController | undefined;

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
  if (widget.value && engine && overviewError.value) return t("更新失败，显示上次结果");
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
  if (widget.value && (disposed || widgetRefreshing.value)) return;
  if (widget.value) widgetRefreshing.value = true;
  try {
    overview.value = await api.overview();
    overviewError.value = "";
  } catch (error) {
    const status = (error as { status?: number } | null)?.status;
    if (!widget.value || status === 401 || status === 403) overview.value = undefined;
    overviewError.value = errorMessage(error, t("读取 Docker 引擎信息失败"));
    if (!silent) {
      await feedback.notifyError(error, t("读取 Docker 引擎信息失败"));
    }
  } finally {
    widgetRefreshing.value = false;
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
  if (containers.status === "rejected") {
    await feedback.notifyError(containers.reason, t("加载容器列表失败"));
  }
  if (stacks.status === "rejected") {
    await feedback.notifyError(stacks.reason, t("加载项目列表失败"));
  }
}

async function refreshActiveWorkspace(): Promise<void> {
  await Promise.all([refreshInventory(), workspaceRef.value?.refresh()]);
}

async function refreshAll(): Promise<void> {
  await loading.withLoading(() =>
    Promise.all([refreshSudoStatus(), refreshOverview(), refreshActiveWorkspace()]),
  );
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation(t("使用 MistyBerry Docker 管理宿主机 Docker"));
    applySudoStatus(next);
    await feedback.tip.success(t("已开启短时 Sudo 管理员提权"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error, t("Sudo 提权失败"));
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
    await feedback.tip.success(t("已退出 Sudo 提权状态"));
  } catch (error) {
    await feedback.notifyError(error, t("退出 Sudo 提权失败"));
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
    await feedback.tip.success(t("容器 {0} 已执行「{1}」", row.name, meta.label));
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error, t("容器「{0}」操作失败", meta.label));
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
        await feedback.tip.success(t("{0} 执行完成", title));
      } else if (finalState.status === "failed") {
        await feedback.tip.error(finalState.errorMessage || t("{0} 执行失败", title));
      }
      await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
    })
    .catch((error) => {
      if (!controller.signal.aborted) {
        void feedback.notifyError(error, t("轮询后台流式作业状态失败"));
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
    await feedback.notifyError(error, t("读取 Compose 项目栈 {0} 失败", stack.name));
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
    await feedback.tip.success(t("Compose 项目栈 {0} 编排文件已保存", payload.name));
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
      await feedback.notifyError(error, t("保存 Compose 项目栈 {0} 失败", payload.name));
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
      await feedback.notifyError(error, t("启动 Compose 作业 ({0}) 失败", meta.commandHint));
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
      await feedback.notifyError(error, t("启动镜像拉取 ({0}) 失败", reference));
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
    await feedback.tip.success(t("镜像 {0} 已移除", payload.label));
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error, t("删除镜像 {0} 失败", payload.label));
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
    pruneModalOpen.value = false;
    await feedback.tip.success(
      t("清理完成：移除 {0} 项，回收空间 {1}", res.deletedCount, formatBytes(res.reclaimedBytes)),
    );
    await Promise.all([refreshOverview(true), refreshActiveWorkspace()]);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error, t("执行 Docker 资源清理失败"));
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
    await feedback.notifyError(error, t("导入 Compose 文件失败"));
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
    if (disposed) return;
    theme.initialize(context);
    setLocale(context.locale);
    timeZone.value = context.timeZone;
    themeMode.value = context.theme === "dark" ? "dark" : "light";
    widget.value = context.mode === "widget" || context.mode === "widget-popover";
    ready.value = true;
    if (widget.value) {
      stopWidgetInvalidation = client.on("data-invalidated", (rawEvent) => {
        const resource = Reflect.get(Object(rawEvent), "resource");
        if (typeof resource === "string" && resource.startsWith("app.mistyberry-docker") && !document.hidden) {
          void refreshOverview(true);
        }
      });
      stopWidgetVisibility = client.widgets.onVisibilityChange((visible) => {
        if (visible && !document.hidden) {
          void refreshOverview(true);
        }
      });
      onWidgetDocVisibility = () => {
        if (!document.hidden) {
          void refreshOverview(true);
        }
      };
      document.addEventListener("visibilitychange", onWidgetDocVisibility);
      void refreshOverview(true);
    } else {
      await loading.withLoading(() =>
        Promise.all([refreshSudoStatus(), refreshOverview(), refreshInventory()]),
      );
      await openFile(context.params);
    }
  } catch (error) {
    await feedback.notifyError(error, t("连接桌面工作台宿主失败"));
  }
});

onBeforeUnmount(() => {
  disposed = true;
  jobAbortController?.abort();
  stopOpened();
  stopCommand();
  offLocale();
  offTimeZone();
  stopWidgetInvalidation?.();
  stopWidgetVisibility?.();
  if (onWidgetDocVisibility) {
    document.removeEventListener("visibilitychange", onWidgetDocVisibility);
    onWidgetDocVisibility = undefined;
  }
  stopThemeWatch?.();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="hd-app" data-testid="host-docker-app">
    <section v-if="widget" class="hd-widget">
      <strong>MistyBerry Docker</strong>
      <span>{{ engineLabel }}</span>
      <span v-if="overview?.available" class="hd-num">
        {{ overview.containersRunning }} / {{ overview.containersTotal }} {{ t("容器运行中") }}
      </span>
      <button
        v-if="overviewError"
        type="button"
        class="button"
        :disabled="widgetRefreshing"
        @click="refreshOverview(true)"
      >
        {{ t("重试") }}
      </button>
      <button type="button" class="button" @click="client.widgets.openApp()">
        {{ t("打开") }}
      </button>
    </section>

    <template v-else-if="ready">
      <div class="hd-layout-host">
        <AppSidebarLayout
          :model-value="activeTab"
          v-model:collapsed="sidebarCollapsed"
          :items="navItems"
          :aria-label="t('MistyBerry Docker 功能导航')"
          :loading="loading.visible.value"
          :loading-text="loading.text.value"
          :content-padding="false"
          persistence-key="mistyberry-docker:sidebar"
          @update:model-value="setActiveTab"
        >
          <template #toolbar="{ activeItem }">
            <div class="hd-toolbar-meta">
              <strong class="hd-toolbar-title">
                {{ activeTab === "overview" ? t("资源总览") : activeItem?.label }}
              </strong>
            </div>

            <div class="hd-toolbar-actions">
              <button
                v-if="activeTab === 'overview' && effectiveCanManage"
                type="button"
                class="button primary"
                :disabled="actionBusy"
                data-testid="docker-open-prune"
                @click="openPruneDialog('containers')"
              >
                <BrushCleaning :size="14" />
                {{ t("清理资源") }}
              </button>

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
                :disabled="actionBusy || loading.isLoading.value"
                data-testid="docker-refresh-all"
                @click="refreshAll"
              >
                <RefreshCw :size="14" :class="{ 'hd-spin': loading.isLoading.value }" />
                {{ t("刷新") }}
              </button>
            </div>
          </template>

          <div :key="locale" class="hd-content" :class="{ 'hd-home': activeTab === 'overview' }">
            <DockerOverviewWorkspace
              v-if="activeTab === 'overview'"
              :overview="overview"
              :error="overviewError"
              :stacks-count="projects?.length"
              @navigate="activeTab = $event"
            />

            <div
              v-else-if="
                inventoryPending &&
                !inventory &&
                (activeTab === 'containers' || activeTab === 'stacks')
              "
              class="hd-empty-state"
            >
              <AppLoadingState :text="t('正在读取容器和项目…')" />
            </div>

            <DockerContainersWorkspace
              v-else-if="activeTab === 'containers'"
              :items="inventory ?? []"
              :projects="projects ?? []"
              :usage="usage"
              :overview="overview"
              :can-manage="effectiveCanManage"
              :busy="actionBusy"
              @open-project="openProject"
              @import-stack="importTarget = $event"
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
              :overview="overview"
              @notify="notify"
              @open-pull="openPullDialog"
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
        </AppSidebarLayout>
      </div>

      <footer class="hd-footer">
        <span
          class="hd-engine-badge"
          :data-ready="!!overview?.available"
          :data-tone="overviewError || (overview && !overview.available) ? 'danger' : undefined"
        >
          {{ overview?.available ? t("引擎运行中") : engineLabel }}
        </span>
        <span v-if="overview?.serverVersion" class="hd-version hd-mono">{{ engineLabel }}</span>
        <span>CPU {{ formatCpuPercent(usage.cpu) }}</span>
        <span>{{ t("内存") }} {{ formatBytes(usage.memory) }}</span>
        <span class="hd-storage">
          {{ t("存储") }} {{ storage.partial ? "≥ " : "" }}{{ formatBytes(storage.bytes) }}
        </span>
      </footer>

      <ComposeImportModal
        v-if="effectiveCanManage && importTarget"
        :stack="importTarget"
        :api="api"
        @cancel="importTarget = undefined"
        @imported="afterImport"
      />
    </template>

    <section v-else class="hd-empty-state">
      <AppLoadingState :text="t('正在连接工作台…')" />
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
