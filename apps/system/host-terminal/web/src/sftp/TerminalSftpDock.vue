<script setup lang="ts">
import { AppLoadingState, EmptyState, useAppFeedback } from "@mistyberry/desktop-sdk";
import { operationMessage } from "../operationMessages";
import {
  AlertTriangle,
  ArrowLeftRight,
  ChevronDown,
  ChevronUp,
  FolderSync,
  RefreshCw,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { createTerminalSftpApi } from "./api";
import LocalFilesPane from "./components/LocalFilesPane.vue";
import RemoteChmodModal from "./components/RemoteChmodModal.vue";
import RemoteDeleteModal from "./components/RemoteDeleteModal.vue";
import RemoteFilesPane from "./components/RemoteFilesPane.vue";
import RemoteMkdirModal from "./components/RemoteMkdirModal.vue";
import RemoteRenameModal from "./components/RemoteRenameModal.vue";
import RemoteTextEditorModal from "./components/RemoteTextEditorModal.vue";
import TransferQueuePanel from "./components/TransferQueuePanel.vue";
import {
  DEFAULT_SFTP_DOCK_HEIGHT,
  DEFAULT_SPLIT_RATIO,
  MAX_SFTP_DOCK_HEIGHT_FALLBACK,
  MAX_SPLIT_RATIO,
  MIN_SFTP_DOCK_HEIGHT,
  MIN_SPLIT_RATIO,
  SFTP_DOCK_HEIGHT_STORAGE_KEY,
  SPLIT_RATIO_STORAGE_KEY,
  TRANSFER_POLL_INTERVAL_MS,
} from "./definitions/constants";
import type {
  DesktopLocalFileMount,
  DesktopLocalFilePlace,
  DesktopSftpDownloadTicket,
  DesktopSftpEntry,
  DesktopSftpHost,
  DesktopSftpTransferJob,
  RemoteFilesDesktopClient,
  SftpDockTab,
  SftpDragPayload,
  SftpUnsupportedIssue,
  UntrustedFingerprintIssue,
} from "./definitions/types";
import {
  buildTransferTargetPaths,
  clampSftpDockHeight,
  clampSplitRatio,
  countActiveTransferJobs,
  errorMessage,
  hasActiveTransferJobs,
  isFileConflictError,
  isFingerprintMismatchError,
  isForbiddenError,
  isSftpUnsupportedError,
  isUntrustedFingerprintError,
  normalizePosixPath,
} from "./helpers";
import "./sftp.css";

const props = defineProps<{
  client: RemoteFilesDesktopClient;
  open: boolean;
  hostId: string;
  hostLabel: string;
  defaultRemotePath?: string | null;
  preferredLocalPath?: string | null;
  preferredRemotePath?: string | null;
  preferredRemoteNonce?: number;
  hostRefreshNonce?: number;
  permissionNonce?: number;
  maxDockHeight?: number;
}>();

const emit = defineEmits<{
  "update:open": [value: boolean];
  "probe-fingerprint": [hostId: string];
}>();

const feedback = useAppFeedback(props.client);
const api = createTerminalSftpApi(props.client);

const dockHeight = ref(DEFAULT_SFTP_DOCK_HEIGHT);
const activeDockTab = ref<SftpDockTab>("files");

const initialized = ref(false);
const canReadSftp = ref(false);
const canWritePermission = ref(false);
const canTransferPermission = ref(false);
const canReadLocalPermission = ref(false);
const localReadDeniedByServer = ref(false);

const serverCanWrite = ref(true);
const serverCanTransfer = ref(true);

const sftpHosts = ref<DesktopSftpHost[]>([]);
const hostPathMemory = new Map<string, string>();
const remotePath = ref("/");
const localPath = ref("/");

const localPlaces = ref<DesktopLocalFilePlace[]>([]);
const localMounts = ref<DesktopLocalFileMount[]>([]);

const fingerprintIssue = ref<UntrustedFingerprintIssue | null>(null);
const unsupportedIssue = ref<SftpUnsupportedIssue | null>(null);

const transferJobs = ref<DesktopSftpTransferJob[]>([]);
const transferBusy = ref(false);
const busyJobId = ref<string | null>(null);
const pollingActive = ref(false);

const refreshBusy = ref(false);
const mutationBusy = ref(false);

const mkdirModalOpen = ref(false);
const renameModalOpen = ref(false);
const renameTarget = ref<DesktopSftpEntry | null>(null);
const chmodModalOpen = ref(false);
const chmodTarget = ref<DesktopSftpEntry | null>(null);
const deleteModalOpen = ref(false);
const deleteTarget = ref<DesktopSftpEntry | null>(null);

const editorState = reactive({
  open: false,
  filePath: "",
  loading: false,
  saving: false,
  content: "",
  etag: null as string | null,
  sizeBytes: 0,
  isBinary: false,
  isTooLarge: false,
  conflictDetected: false,
  loadError: "",
});

const splitStageRef = ref<HTMLElement>();
const splitRatio = ref(DEFAULT_SPLIT_RATIO);
let activeSplitPointerId: number | undefined;
let heightResizeState: { pointerId: number; startY: number; startHeight: number } | undefined;

const localPaneRef = ref<{
  refresh: (silent?: boolean) => Promise<void>;
  reload: () => Promise<void>;
}>();
const remotePaneRef = ref<{
  refresh: (silent?: boolean) => Promise<void>;
  reload: () => Promise<void>;
}>();

let transferPollTimer: number | undefined;
let pollInFlight = false;
const trackedActiveJobDirections = new Map<string, "upload" | "download">();

const maxAllowedHeight = computed(() =>
  Math.max(MIN_SFTP_DOCK_HEIGHT, props.maxDockHeight ?? MAX_SFTP_DOCK_HEIGHT_FALLBACK),
);

const effectiveDockHeight = computed(() =>
  clampSftpDockHeight(dockHeight.value, maxAllowedHeight.value),
);

const effectiveCanWrite = computed(() => canWritePermission.value && serverCanWrite.value);
const effectiveCanTransfer = computed(() => canTransferPermission.value && serverCanTransfer.value);
const effectiveCanReadLocal = computed(
  () => canReadLocalPermission.value && !localReadDeniedByServer.value,
);

const selectedHost = computed(
  () => sftpHosts.value.find((item) => item.id === props.hostId) ?? null,
);

const activeUnsupportedForHost = computed(() =>
  Boolean(unsupportedIssue.value && unsupportedIssue.value.hostId === props.hostId),
);

const activeFingerprintForHost = computed(() => {
  if (!selectedHost.value || activeUnsupportedForHost.value) return false;
  if (fingerprintIssue.value && fingerprintIssue.value.hostId === props.hostId) return true;
  return !selectedHost.value.hasPinnedFingerprint;
});

const activeTransferCount = computed(() => countActiveTransferJobs(transferJobs.value));

const anyModalOpen = computed(
  () =>
    mkdirModalOpen.value ||
    renameModalOpen.value ||
    chmodModalOpen.value ||
    deleteModalOpen.value ||
    editorState.open,
);

const leftPaneStyle = computed(() => ({
  flexBasis: `${(splitRatio.value * 100).toFixed(2)}%`,
}));

const panelStyle = computed(() => ({
  height: `${effectiveDockHeight.value}px`,
}));

function notify(message: string, kind: "success" | "error" | "warning" | "info" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else if (kind === "warning") {
    void feedback.tip.warning(message);
  } else if (kind === "info") {
    void feedback.tip.info(message);
  } else {
    void feedback.tip.success(message);
  }
}

function handleTabButtonClick(tab: SftpDockTab): void {
  if (props.open && activeDockTab.value === tab) {
    emit("update:open", false);
    return;
  }
  activeDockTab.value = tab;
  if (!props.open) {
    emit("update:open", true);
  }
}

function toggleDockOpen(): void {
  emit("update:open", !props.open);
}

async function hydratePreferences(): Promise<void> {
  try {
    const [ratioEntry, heightEntry] = await Promise.all([
      props.client.storage.get<string | number>(SPLIT_RATIO_STORAGE_KEY),
      props.client.storage.get<string | number>(SFTP_DOCK_HEIGHT_STORAGE_KEY),
    ]);
    const rawRatio = Number(ratioEntry?.value);
    if (Number.isFinite(rawRatio)) splitRatio.value = clampSplitRatio(rawRatio);
    const rawHeight = Number(heightEntry?.value);
    if (Number.isFinite(rawHeight)) {
      dockHeight.value = clampSftpDockHeight(rawHeight, maxAllowedHeight.value);
    }
  } catch {
    // Keep defaults when host storage is unavailable.
  }
}

function persistSplitRatio(): void {
  void props.client.storage
    .set(SPLIT_RATIO_STORAGE_KEY, splitRatio.value.toFixed(4), { ttlMs: null })
    .catch(() => undefined);
}

function persistDockHeight(): void {
  void props.client.storage
    .set(SFTP_DOCK_HEIGHT_STORAGE_KEY, String(effectiveDockHeight.value), { ttlMs: null })
    .catch(() => undefined);
}

function beginDockHeightResize(event: PointerEvent): void {
  if (event.button !== 0 || !props.open) return;
  heightResizeState = {
    pointerId: event.pointerId,
    startY: event.clientY,
    startHeight: effectiveDockHeight.value,
  };
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
}

function moveDockHeightResize(event: PointerEvent): void {
  if (!heightResizeState || heightResizeState.pointerId !== event.pointerId) return;
  const delta = heightResizeState.startY - event.clientY;
  dockHeight.value = clampSftpDockHeight(
    heightResizeState.startHeight + delta,
    maxAllowedHeight.value,
  );
}

function endDockHeightResize(event: PointerEvent): void {
  if (!heightResizeState || heightResizeState.pointerId !== event.pointerId) return;
  const handle = event.currentTarget as HTMLElement;
  if (handle.hasPointerCapture(event.pointerId)) {
    handle.releasePointerCapture(event.pointerId);
  }
  heightResizeState = undefined;
  persistDockHeight();
}

function handleDockGripKeydown(event: KeyboardEvent): void {
  if (event.key === "ArrowUp") {
    dockHeight.value = clampSftpDockHeight(effectiveDockHeight.value + 20, maxAllowedHeight.value);
  } else if (event.key === "ArrowDown") {
    dockHeight.value = clampSftpDockHeight(effectiveDockHeight.value - 20, maxAllowedHeight.value);
  } else if (event.key === "Home") {
    dockHeight.value = MIN_SFTP_DOCK_HEIGHT;
  } else if (event.key === "End") {
    dockHeight.value = maxAllowedHeight.value;
  } else {
    return;
  }
  event.preventDefault();
  persistDockHeight();
}

function beginSplitResize(event: PointerEvent): void {
  if (event.button !== 0) return;
  activeSplitPointerId = event.pointerId;
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
}

function moveSplitResize(event: PointerEvent): void {
  if (activeSplitPointerId !== event.pointerId || !splitStageRef.value) return;
  const rect = splitStageRef.value.getBoundingClientRect();
  if (rect.width <= 0) return;
  splitRatio.value = clampSplitRatio((event.clientX - rect.left) / rect.width);
}

function endSplitResize(event: PointerEvent): void {
  if (activeSplitPointerId !== event.pointerId) return;
  const handle = event.currentTarget as HTMLElement;
  if (handle.hasPointerCapture(event.pointerId)) {
    handle.releasePointerCapture(event.pointerId);
  }
  activeSplitPointerId = undefined;
  persistSplitRatio();
}

function handleSplitterKeydown(event: KeyboardEvent): void {
  if (event.key === "ArrowLeft") {
    splitRatio.value = clampSplitRatio(splitRatio.value - 0.03);
  } else if (event.key === "ArrowRight") {
    splitRatio.value = clampSplitRatio(splitRatio.value + 0.03);
  } else if (event.key === "Home") {
    splitRatio.value = MIN_SPLIT_RATIO;
  } else if (event.key === "End") {
    splitRatio.value = MAX_SPLIT_RATIO;
  } else {
    return;
  }
  event.preventDefault();
  persistSplitRatio();
}

function clearTransferPollTimer(): void {
  if (transferPollTimer !== undefined) {
    window.clearInterval(transferPollTimer);
    transferPollTimer = undefined;
  }
  pollingActive.value = false;
}

function applyTransferListSnapshot(items: readonly DesktopSftpTransferJob[]): void {
  let completedUpload = false;
  let completedDownload = false;

  for (const job of items) {
    if (job.status === "queued" || job.status === "running") {
      trackedActiveJobDirections.set(job.id, job.direction);
    } else if (trackedActiveJobDirections.has(job.id)) {
      const direction = trackedActiveJobDirections.get(job.id);
      trackedActiveJobDirections.delete(job.id);
      if (job.status === "completed") {
        if (direction === "upload") completedUpload = true;
        if (direction === "download") completedDownload = true;
      }
    }
  }

  transferJobs.value = [...items];

  if (completedUpload) {
    void remotePaneRef.value?.refresh(true);
  }
  if (completedDownload) {
    void localPaneRef.value?.refresh(true);
  }

  syncTransferPolling();
}

async function fetchTransfers(silent = true): Promise<void> {
  if (!canReadSftp.value || pollInFlight) return;
  pollInFlight = true;
  try {
    const response = await api.listTransfers();
    applyTransferListSnapshot(response.items);
  } catch (error) {
    if (!silent) {
      await feedback.notifyError(error, operationMessage("sftpTransfersLoadFailed"));
    }
  } finally {
    pollInFlight = false;
  }
}

function syncTransferPolling(): void {
  const active = hasActiveTransferJobs(transferJobs.value);
  if (active && transferPollTimer === undefined) {
    pollingActive.value = true;
    transferPollTimer = window.setInterval(() => {
      void fetchTransfers(true);
    }, TRANSFER_POLL_INTERVAL_MS);
  } else if (!active && transferPollTimer !== undefined) {
    clearTransferPollTimer();
  }
}

function captureRemoteError(hostId: string, error: unknown): boolean {
  if (isSftpUnsupportedError(error)) {
    fingerprintIssue.value = null;
    unsupportedIssue.value = {
      hostId,
      message: errorMessage(
        error,
        "当前远程 SSH 服务器未启用或不支持 SFTP 子系统（Subsystem sftp），无法使用文件传输功能。",
      ),
    };
    return true;
  }
  if (isUntrustedFingerprintError(error)) {
    unsupportedIssue.value = null;
    fingerprintIssue.value = {
      hostId,
      kind: "untrusted",
      message: errorMessage(
        error,
        "该远程主机尚未完成首次公钥指纹确认（428），请先探测并信任指纹。",
      ),
    };
    return true;
  }
  if (isFingerprintMismatchError(error)) {
    unsupportedIssue.value = null;
    fingerprintIssue.value = {
      hostId,
      kind: "mismatch",
      message: errorMessage(error, "远程主机公钥指纹与已钉扎记录不一致（409），请核验主机指纹。"),
    };
    return true;
  }
  return false;
}

async function refreshPermissions(): Promise<void> {
  const [readOk, writeOk, transferOk, localReadOk] = await Promise.all([
    api.canReadSftp(),
    api.canWriteSftp(),
    api.canTransferSftp(),
    api.canReadLocalFiles(),
  ]);
  canReadSftp.value = readOk;
  canWritePermission.value = writeOk;
  canTransferPermission.value = transferOk;
  canReadLocalPermission.value = localReadOk;
  if (localReadOk) {
    localReadDeniedByServer.value = false;
  }
}

async function loadLocalPlacesIfPermitted(fallbackLocalHome: string | null): Promise<string> {
  if (!effectiveCanReadLocal.value) {
    localPlaces.value = [];
    localMounts.value = [];
    return normalizePosixPath(fallbackLocalHome, "/");
  }
  try {
    const placesResult = await api.localPlaces();
    localPlaces.value = placesResult.places;
    localMounts.value = placesResult.mounts;
    return normalizePosixPath(placesResult.homePath || fallbackLocalHome, "/");
  } catch (error) {
    if (isForbiddenError(error)) {
      localReadDeniedByServer.value = true;
    }
    localPlaces.value = [];
    localMounts.value = [];
    return normalizePosixPath(fallbackLocalHome, "/");
  }
}

async function loadHostCatalog(): Promise<string | null> {
  const hostList = await api.listHosts();
  serverCanWrite.value = hostList.canWrite;
  serverCanTransfer.value = hostList.canTransfer;
  sftpHosts.value = hostList.items;
  return hostList.localHomePath;
}

function syncRemotePathForCurrentHost(explicitPath?: string | null): void {
  const id = props.hostId;
  if (!id) {
    remotePath.value = "/";
    return;
  }
  if (explicitPath) {
    const normalized = normalizePosixPath(explicitPath, "/");
    remotePath.value = normalized;
    hostPathMemory.set(id, normalized);
    return;
  }
  const remembered = hostPathMemory.get(id);
  if (remembered) {
    remotePath.value = remembered;
    return;
  }
  const matched = sftpHosts.value.find((item) => item.id === id);
  const initial = normalizePosixPath(props.defaultRemotePath ?? matched?.defaultCwd, "/");
  remotePath.value = initial;
  hostPathMemory.set(id, initial);
}

function handleRemotePathUpdate(nextPath: string): void {
  const normalized = normalizePosixPath(nextPath, "/");
  remotePath.value = normalized;
  if (props.hostId) {
    hostPathMemory.set(props.hostId, normalized);
  }
}

async function initializeSftpState(): Promise<void> {
  await refreshPermissions();
  if (!canReadSftp.value) {
    initialized.value = true;
    return;
  }
  try {
    const fallbackHome = await loadHostCatalog();
    const resolvedLocal = await loadLocalPlacesIfPermitted(fallbackHome);
    if (props.preferredLocalPath) {
      localPath.value = normalizePosixPath(props.preferredLocalPath, resolvedLocal);
    } else if (localPath.value === "/") {
      localPath.value = resolvedLocal;
    }
    syncRemotePathForCurrentHost(props.preferredRemotePath);
    await fetchTransfers(true);
  } catch (error) {
    await feedback.notifyError(error, operationMessage("sftpInitFailed"));
  } finally {
    initialized.value = true;
  }
}

async function refreshAll(): Promise<void> {
  if (!canReadSftp.value || refreshBusy.value) return;
  refreshBusy.value = true;
  try {
    const fallbackHome = await loadHostCatalog();
    if (effectiveCanReadLocal.value && localPlaces.value.length === 0) {
      await loadLocalPlacesIfPermitted(fallbackHome);
    }
    if (unsupportedIssue.value?.hostId === props.hostId) {
      unsupportedIssue.value = null;
    }
    if (fingerprintIssue.value?.hostId === props.hostId) {
      fingerprintIssue.value = null;
    }
    await Promise.all([
      localPaneRef.value?.refresh(false),
      remotePaneRef.value?.refresh(false),
      fetchTransfers(false),
    ]);
  } catch (error) {
    await feedback.notifyError(error, operationMessage("sftpRefreshFailed"));
  } finally {
    refreshBusy.value = false;
  }
}

async function handleRetryAfterTrust(): Promise<void> {
  if (!canReadSftp.value || refreshBusy.value) return;
  refreshBusy.value = true;
  try {
    await loadHostCatalog();
    if (fingerprintIssue.value?.hostId === props.hostId) {
      fingerprintIssue.value = null;
    }
    if (unsupportedIssue.value?.hostId === props.hostId) {
      unsupportedIssue.value = null;
    }
    await remotePaneRef.value?.reload();
  } catch (error) {
    await feedback.notifyError(error, operationMessage("sftpReconnectFailed"));
  } finally {
    refreshBusy.value = false;
  }
}

async function handleRevealLocalPath(targetPath: string): Promise<void> {
  try {
    await api.revealLocalPath(normalizePosixPath(targetPath, "/"));
  } catch (error) {
    await feedback.notifyError(error, operationMessage("sftpRevealFailed"));
  }
}

async function enqueueTransfer(options: {
  hostId: string;
  direction: "upload" | "download";
  localPath: string;
  remotePath: string;
  overwrite?: boolean;
  resume?: boolean;
}): Promise<boolean> {
  if (!effectiveCanTransfer.value) {
    notify(operationMessage("transferDenied"), "error");
    return false;
  }
  if (activeUnsupportedForHost.value) {
    notify(operationMessage("unsupported"), "error");
    return false;
  }
  try {
    const created = await api.startTransfer({
      hostId: options.hostId,
      direction: options.direction,
      localPath: options.localPath,
      remotePath: options.remotePath,
      ...(options.overwrite !== undefined ? { overwrite: options.overwrite } : {}),
      resume: options.resume ?? true,
    });
    trackedActiveJobDirections.set(created.id, created.direction);
    const others = transferJobs.value.filter((item) => item.id !== created.id);
    transferJobs.value = [created, ...others];
    activeDockTab.value = "transfers";
    if (!props.open) emit("update:open", true);
    syncTransferPolling();
    void fetchTransfers(true);
    return true;
  } catch (error) {
    if (captureRemoteError(options.hostId, error)) {
      notify(
        isSftpUnsupportedError(error)
          ? operationMessage("unsupported")
          : operationMessage("sftpUntrustedTip"),
        "error",
      );
      return false;
    }
    await feedback.notifyError(error, operationMessage("sftpTransferStartFailed"));
    return false;
  }
}

async function handleUploadLocalPaths(sourcePaths: string[]): Promise<void> {
  if (!props.hostId || sourcePaths.length === 0 || transferBusy.value) return;
  transferBusy.value = true;
  try {
    let started = 0;
    for (const source of sourcePaths) {
      const pair = buildTransferTargetPaths({
        direction: "upload",
        sourcePath: source,
        targetDirectory: remotePath.value,
      });
      if (!pair) continue;
      const ok = await enqueueTransfer({
        hostId: props.hostId,
        direction: "upload",
        localPath: pair.localPath,
        remotePath: pair.remotePath,
        resume: true,
      });
      if (ok) started += 1;
    }
    if (started > 0) {
      notify(operationMessage("queued", started));
    }
  } finally {
    transferBusy.value = false;
  }
}

async function handleDownloadRemoteEntry(entry: DesktopSftpEntry): Promise<void> {
  if (!props.hostId || transferBusy.value) return;
  const pair = buildTransferTargetPaths({
    direction: "download",
    sourcePath: entry.fullPath,
    targetDirectory: localPath.value,
  });
  if (!pair) {
    notify(operationMessage("badPath"), "error");
    return;
  }
  transferBusy.value = true;
  try {
    const ok = await enqueueTransfer({
      hostId: props.hostId,
      direction: "download",
      localPath: pair.localPath,
      remotePath: pair.remotePath,
      resume: true,
    });
    if (ok) {
      notify(operationMessage("receiving", pair.localPath));
    }
  } finally {
    transferBusy.value = false;
  }
}

async function handleDropLocalOntoRemote(payload: SftpDragPayload): Promise<void> {
  if (payload.side !== "local") return;
  await handleUploadLocalPaths([payload.path]);
}

async function handleDropRemoteOntoLocal(payload: SftpDragPayload): Promise<void> {
  if (payload.side !== "remote") return;
  const targetHostId = payload.hostId || props.hostId;
  if (!targetHostId || transferBusy.value) return;
  const pair = buildTransferTargetPaths({
    direction: "download",
    sourcePath: payload.path,
    targetDirectory: localPath.value,
  });
  if (!pair) return;
  transferBusy.value = true;
  try {
    const ok = await enqueueTransfer({
      hostId: targetHostId,
      direction: "download",
      localPath: pair.localPath,
      remotePath: pair.remotePath,
      resume: true,
    });
    if (ok) {
      notify(operationMessage("dragDownload", pair.localPath));
    }
  } finally {
    transferBusy.value = false;
  }
}

async function handleCancelTransferJob(jobId: string): Promise<void> {
  if (busyJobId.value) return;
  busyJobId.value = jobId;
  try {
    const updated = await api.cancelTransfer(jobId);
    trackedActiveJobDirections.delete(jobId);
    transferJobs.value = transferJobs.value.map((item) => (item.id === jobId ? updated : item));
    syncTransferPolling();
    notify(operationMessage("cancelled"));
  } catch (error) {
    await feedback.notifyError(error, operationMessage("sftpTransferCancelFailed"));
  } finally {
    busyJobId.value = null;
  }
}

async function handleRetryResumeTransfer(job: DesktopSftpTransferJob): Promise<void> {
  if (busyJobId.value) return;
  busyJobId.value = job.id;
  try {
    const ok = await enqueueTransfer({
      hostId: job.hostId,
      direction: job.direction,
      localPath: job.localPath,
      remotePath: job.remotePath,
      resume: true,
      overwrite: false,
    });
    if (ok) {
      notify(operationMessage("resuming"));
    }
  } finally {
    busyJobId.value = null;
  }
}

async function handleRetryOverwriteTransfer(job: DesktopSftpTransferJob): Promise<void> {
  if (busyJobId.value) return;
  busyJobId.value = job.id;
  try {
    const ok = await enqueueTransfer({
      hostId: job.hostId,
      direction: job.direction,
      localPath: job.localPath,
      remotePath: job.remotePath,
      resume: false,
      overwrite: true,
    });
    if (ok) {
      notify(operationMessage("overwrite"));
    }
  } finally {
    busyJobId.value = null;
  }
}

function triggerTicketDownload(ticket: DesktopSftpDownloadTicket): void {
  const anchor = document.createElement("a");
  anchor.href = ticket.downloadUrl;
  anchor.download = ticket.fileName;
  anchor.rel = "noopener";
  anchor.style.display = "none";
  document.body.appendChild(anchor);
  anchor.click();
  document.body.removeChild(anchor);
}

async function handleBrowserDownload(entry: DesktopSftpEntry): Promise<void> {
  if (!props.hostId || entry.kind !== "file") return;
  try {
    const ticket = await api.createDownloadTicket(props.hostId, entry.fullPath);
    triggerTicketDownload(ticket);
    notify(operationMessage("streaming", ticket.fileName));
  } catch (error) {
    if (captureRemoteError(props.hostId, error)) {
      notify(
        isSftpUnsupportedError(error)
          ? operationMessage("unsupported")
          : operationMessage("sftpUntrustedTip"),
        "error",
      );
      return;
    }
    await feedback.notifyError(error, operationMessage("sftpDownloadTicketFailed"));
  }
}

async function confirmCreateDirectory(targetPath: string): Promise<void> {
  if (!props.hostId || mutationBusy.value) return;
  mutationBusy.value = true;
  try {
    await api.createRemoteDirectory(props.hostId, targetPath);
    mkdirModalOpen.value = false;
    notify(operationMessage("remoteFolder", targetPath));
    await remotePaneRef.value?.refresh(true);
  } catch (error) {
    if (!captureRemoteError(props.hostId, error)) {
      await feedback.notifyError(error, operationMessage("sftpMkdirFailed"));
    }
  } finally {
    mutationBusy.value = false;
  }
}

function openRenameModal(entry: DesktopSftpEntry): void {
  renameTarget.value = entry;
  renameModalOpen.value = true;
}

async function confirmRenameEntry(payload: {
  fromPath: string;
  toPath: string;
  overwrite: boolean;
}): Promise<void> {
  if (!props.hostId || mutationBusy.value) return;
  mutationBusy.value = true;
  try {
    await api.renameRemoteEntry(props.hostId, payload);
    renameModalOpen.value = false;
    renameTarget.value = null;
    notify(operationMessage("renamed", payload.toPath));
    await remotePaneRef.value?.refresh(true);
  } catch (error) {
    if (!captureRemoteError(props.hostId, error)) {
      await feedback.notifyError(error, operationMessage("sftpRenameFailed"));
    }
  } finally {
    mutationBusy.value = false;
  }
}

function openChmodModal(entry: DesktopSftpEntry): void {
  chmodTarget.value = entry;
  chmodModalOpen.value = true;
}

async function confirmChmodEntry(payload: {
  path: string;
  permissionsOctal: string;
}): Promise<void> {
  if (!props.hostId || mutationBusy.value) return;
  mutationBusy.value = true;
  try {
    const result = await api.setRemotePermissions(props.hostId, payload);
    chmodModalOpen.value = false;
    chmodTarget.value = null;
    notify(operationMessage("permissions", result.permissionsOctal, result.path));
    await remotePaneRef.value?.refresh(true);
  } catch (error) {
    if (!captureRemoteError(props.hostId, error)) {
      await feedback.notifyError(error, operationMessage("sftpChmodFailed"));
    }
  } finally {
    mutationBusy.value = false;
  }
}

function openDeleteModal(entry: DesktopSftpEntry): void {
  deleteTarget.value = entry;
  deleteModalOpen.value = true;
}

async function confirmDeleteEntry(payload: { path: string; recursive: boolean }): Promise<void> {
  if (!props.hostId || mutationBusy.value) return;
  mutationBusy.value = true;
  try {
    await api.removeRemoteEntry(props.hostId, payload);
    deleteModalOpen.value = false;
    deleteTarget.value = null;
    notify(operationMessage("removed", payload.path));
    await remotePaneRef.value?.refresh(true);
  } catch (error) {
    if (!captureRemoteError(props.hostId, error)) {
      await feedback.notifyError(error, operationMessage("sftpDeleteFailed"));
    }
  } finally {
    mutationBusy.value = false;
  }
}

async function loadRemoteTextIntoEditor(filePath: string): Promise<void> {
  if (!props.hostId) return;
  editorState.loading = true;
  editorState.loadError = "";
  editorState.conflictDetected = false;
  try {
    const file = await api.readRemoteText(props.hostId, filePath);
    editorState.content = file.content;
    editorState.etag = file.etag;
    editorState.sizeBytes = file.sizeBytes;
    editorState.isBinary = file.isBinary;
    editorState.isTooLarge = file.isTooLarge;
    if (file.isBinary) {
      notify(operationMessage("editorBinaryDesc"), "warning");
    } else if (file.isTooLarge) {
      notify(operationMessage("editorTooLargeDesc", file.sizeBytes), "warning");
    }
  } catch (error) {
    if (captureRemoteError(props.hostId, error)) {
      editorState.loadError = isSftpUnsupportedError(error)
        ? operationMessage("unsupported")
        : operationMessage("sftpUntrustedTip");
      notify(editorState.loadError, "error");
    } else {
      editorState.loadError = errorMessage(error, operationMessage("sftpReadTextFailed"));
      await feedback.notifyError(error, operationMessage("sftpReadTextFailed"));
    }
  } finally {
    editorState.loading = false;
  }
}

function openTextEditorModal(entry: DesktopSftpEntry): void {
  editorState.open = true;
  editorState.filePath = entry.fullPath;
  editorState.content = "";
  editorState.etag = null;
  editorState.sizeBytes = entry.sizeBytes;
  editorState.isBinary = false;
  editorState.isTooLarge = false;
  editorState.conflictDetected = false;
  editorState.loadError = "";
  void loadRemoteTextIntoEditor(entry.fullPath);
}

async function handleSaveRemoteText(payload: {
  content: string;
  expectedEtag: string | null;
}): Promise<void> {
  if (!props.hostId || !editorState.filePath || editorState.saving) return;
  editorState.saving = true;
  try {
    const saved = await api.writeRemoteText(props.hostId, {
      path: editorState.filePath,
      content: payload.content,
      expectedEtag: payload.expectedEtag,
    });
    editorState.content = payload.content;
    editorState.etag = saved.etag;
    editorState.sizeBytes = saved.sizeBytes;
    editorState.conflictDetected = false;
    notify(operationMessage("saved", saved.path));
    await remotePaneRef.value?.refresh(true);
  } catch (error) {
    if (isFileConflictError(error)) {
      editorState.conflictDetected = true;
      notify(operationMessage("conflict"), "error");
    } else if (!captureRemoteError(props.hostId, error)) {
      await feedback.notifyError(error, operationMessage("sftpWriteTextFailed"));
    }
  } finally {
    editorState.saving = false;
  }
}

watch(
  () => props.hostId,
  () => {
    fingerprintIssue.value = null;
    unsupportedIssue.value = null;
    syncRemotePathForCurrentHost();
  },
);

watch(
  () => props.preferredLocalPath,
  (next) => {
    if (next) {
      localPath.value = normalizePosixPath(next, localPath.value);
    }
  },
);

watch(
  () => props.preferredRemoteNonce,
  () => {
    if (props.preferredRemotePath) {
      syncRemotePathForCurrentHost(props.preferredRemotePath);
    }
  },
);

watch(
  () => props.hostRefreshNonce,
  () => {
    if (initialized.value && canReadSftp.value) {
      void handleRetryAfterTrust();
    }
  },
);

watch(
  () => props.permissionNonce,
  () => {
    void initializeSftpState();
  },
);

onMounted(async () => {
  await Promise.all([hydratePreferences(), initializeSftpState()]);
});

onBeforeUnmount(() => {
  clearTransferPollTimer();
});
</script>

<template>
  <section
    class="ht-sftp-dock"
    aria-label="底部 SFTP 文件传输面板"
    data-testid="terminal-sftp-dock"
  >
    <div
      v-if="open"
      class="ht-sftp-grip"
      role="separator"
      tabindex="0"
      aria-label="调整 SFTP 面板高度"
      aria-orientation="horizontal"
      :aria-valuenow="effectiveDockHeight"
      :aria-valuemin="MIN_SFTP_DOCK_HEIGHT"
      :aria-valuemax="maxAllowedHeight"
      @pointerdown="beginDockHeightResize"
      @pointermove="moveDockHeightResize"
      @pointerup="endDockHeightResize"
      @pointercancel="endDockHeightResize"
      @keydown="handleDockGripKeydown"
    />

    <div class="ht-sftp-rail" role="tablist" aria-label="SFTP 工具视图">
      <button
        type="button"
        role="tab"
        class="ht-sftp-tab"
        :aria-selected="open && activeDockTab === 'files'"
        :aria-pressed="open && activeDockTab === 'files'"
        data-testid="sftp-dock-tab-files"
        @click="handleTabButtonClick('files')"
      >
        <FolderSync :size="14" />
        <span>SFTP 文件传输</span>
      </button>

      <button
        type="button"
        role="tab"
        class="ht-sftp-tab"
        :aria-selected="open && activeDockTab === 'transfers'"
        :aria-pressed="open && activeDockTab === 'transfers'"
        data-testid="sftp-dock-tab-transfers"
        @click="handleTabButtonClick('transfers')"
      >
        <ArrowLeftRight :size="14" />
        <span>传输队列</span>
        <span
          v-if="activeTransferCount > 0 || transferJobs.length > 0"
          class="ht-sftp-badge rf-num"
          :data-tone="activeTransferCount > 0 ? 'accent' : 'neutral'"
        >
          {{ activeTransferCount > 0 ? activeTransferCount : transferJobs.length }}
        </span>
      </button>

      <span class="ht-sftp-rail-status">
        <span v-if="!canReadSftp" class="rf-pill" data-tone="warning">缺少 host.sftp/read</span>
        <span
          v-else-if="activeUnsupportedForHost"
          class="rf-pill"
          data-tone="warning"
          data-testid="sftp-rail-unsupported-badge"
        >
          <AlertTriangle :size="12" />
          不支持 SFTP
        </span>
        <span v-else-if="activeFingerprintForHost" class="rf-pill" data-tone="warning">
          待核验指纹
        </span>
        <span v-else class="rf-mono rf-muted ht-ellipsis">
          {{ hostLabel }} · {{ remotePath }}
        </span>
      </span>

      <div class="ht-sftp-rail-actions">
        <button
          v-if="open && canReadSftp"
          type="button"
          class="ht-icon"
          aria-label="刷新 SFTP 目录与传输队列"
          :disabled="refreshBusy"
          @click="refreshAll"
        >
          <RefreshCw :size="14" :class="{ 'rf-spin': refreshBusy }" />
        </button>
        <button
          type="button"
          class="ht-icon"
          :aria-label="open ? '收起 SFTP 面板' : '展开 SFTP 面板'"
          data-testid="sftp-dock-toggle-btn"
          @click="toggleDockOpen"
        >
          <ChevronDown v-if="open" :size="14" />
          <ChevronUp v-else :size="14" />
        </button>
      </div>
    </div>

    <div v-if="open" class="ht-sftp-body" :style="panelStyle" data-testid="terminal-sftp-body">
      <div v-if="!initialized" class="rf-state-box">
        <AppLoadingState :text="operationMessage('sftpLoading')" />
      </div>

      <div v-else-if="!canReadSftp" class="rf-state-box">
        <EmptyState
          compact
          icon="lucide:lock"
          :title="operationMessage('sftpReadDeniedTitle')"
          :description="operationMessage('sftpReadDeniedDesc')"
        />
      </div>

      <template v-else>
        <div
          v-if="activeDockTab === 'files'"
          ref="splitStageRef"
          class="rf-dual-stage"
          data-testid="sftp-dual-stage"
        >
          <div class="rf-stage-pane rf-stage-left" :style="leftPaneStyle">
            <LocalFilesPane
              ref="localPaneRef"
              :api="api"
              :current-path="localPath"
              :can-read-local-files="effectiveCanReadLocal"
              :can-transfer="effectiveCanTransfer"
              :remote-unsupported="activeUnsupportedForHost"
              :selected-host-id="hostId"
              :remote-path="remotePath"
              :places="localPlaces"
              :mounts="localMounts"
              :transfer-busy="transferBusy"
              @notify="notify"
              @update:current-path="localPath = $event"
              @upload-paths="handleUploadLocalPaths"
              @reveal-local="handleRevealLocalPath"
              @drop-remote-entry="handleDropRemoteOntoLocal"
              @local-read-denied="localReadDeniedByServer = true"
            />
          </div>

          <div
            class="rf-splitter"
            role="separator"
            tabindex="0"
            aria-label="调整本机与远程目录双栏宽度比例"
            aria-orientation="vertical"
            :aria-valuenow="Math.round(splitRatio * 100)"
            :aria-valuemin="Math.round(MIN_SPLIT_RATIO * 100)"
            :aria-valuemax="Math.round(MAX_SPLIT_RATIO * 100)"
            @pointerdown="beginSplitResize"
            @pointermove="moveSplitResize"
            @pointerup="endSplitResize"
            @pointercancel="endSplitResize"
            @keydown="handleSplitterKeydown"
          />

          <div class="rf-stage-pane rf-stage-right">
            <RemoteFilesPane
              ref="remotePaneRef"
              :api="api"
              :host="selectedHost"
              :current-path="remotePath"
              :local-path="localPath"
              :can-write="effectiveCanWrite"
              :can-transfer="effectiveCanTransfer"
              :fingerprint-issue="fingerprintIssue"
              :unsupported-issue="unsupportedIssue"
              :transfer-busy="transferBusy"
              :mutation-busy="mutationBusy"
              :modal-blocking="anyModalOpen"
              @notify="notify"
              @update:current-path="handleRemotePathUpdate"
              @fingerprint-issue="fingerprintIssue = $event"
              @unsupported-issue="unsupportedIssue = $event"
              @probe-fingerprint="emit('probe-fingerprint', $event)"
              @retry-after-trust="handleRetryAfterTrust"
              @request-mkdir="mkdirModalOpen = true"
              @download-to-local="handleDownloadRemoteEntry"
              @browser-download="handleBrowserDownload"
              @request-edit="openTextEditorModal"
              @request-rename="openRenameModal"
              @request-chmod="openChmodModal"
              @request-delete="openDeleteModal"
              @drop-local-entry="handleDropLocalOntoRemote"
            />
          </div>
        </div>

        <TransferQueuePanel
          v-else
          :jobs="transferJobs"
          :can-transfer="effectiveCanTransfer"
          :polling-active="pollingActive"
          :busy-job-id="busyJobId"
          @refresh-transfers="fetchTransfers(false)"
          @cancel-job="handleCancelTransferJob"
          @retry-resume="handleRetryResumeTransfer"
          @retry-overwrite="handleRetryOverwriteTransfer"
        />
      </template>
    </div>

    <RemoteMkdirModal
      :open="mkdirModalOpen"
      :parent-path="remotePath"
      :busy="mutationBusy"
      @cancel="mkdirModalOpen = false"
      @submit="confirmCreateDirectory"
    />

    <RemoteRenameModal
      :open="renameModalOpen"
      :entry="renameTarget"
      :busy="mutationBusy"
      @cancel="
        renameModalOpen = false;
        renameTarget = null;
      "
      @submit="confirmRenameEntry"
    />

    <RemoteChmodModal
      :open="chmodModalOpen"
      :entry="chmodTarget"
      :busy="mutationBusy"
      @cancel="
        chmodModalOpen = false;
        chmodTarget = null;
      "
      @submit="confirmChmodEntry"
    />

    <RemoteDeleteModal
      :open="deleteModalOpen"
      :entry="deleteTarget"
      :busy="mutationBusy"
      @cancel="
        deleteModalOpen = false;
        deleteTarget = null;
      "
      @submit="confirmDeleteEntry"
    />

    <RemoteTextEditorModal
      :open="editorState.open"
      :file-path="editorState.filePath"
      :loading="editorState.loading"
      :saving="editorState.saving"
      :initial-content="editorState.content"
      :etag="editorState.etag"
      :size-bytes="editorState.sizeBytes"
      :is-binary="editorState.isBinary"
      :is-too-large="editorState.isTooLarge"
      :conflict-detected="editorState.conflictDetected"
      :load-error="editorState.loadError"
      :can-write="effectiveCanWrite"
      @cancel="editorState.open = false"
      @reload="loadRemoteTextIntoEditor(editorState.filePath)"
      @save="handleSaveRemoteText"
    />
  </section>
</template>
