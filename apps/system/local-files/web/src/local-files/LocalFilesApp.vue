<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import {
  AppLoadingOverlay,
  AppPageTransition,
  copyTextToClipboard,
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  type DesktopBucketAccessSummary,
  type DesktopBucketEntry,
  type DesktopBucketSummary,
  type DesktopLocalArchiveConflictPolicy,
  type DesktopLocalArchiveFormat,
  type DesktopLocalArchiveJob,
  type DesktopLocalFileBreadcrumb,
  type DesktopLocalFileEntry,
  type DesktopLocalFileIndexStatus,
  type DesktopLocalFileList,
  type DesktopLocalFileMount,
  type DesktopLocalFileProperties,
  type DesktopLocalFileSize,
  type DesktopLocalFileTreeNode,
  type DesktopMatchedFileHandler,
  type DesktopOpenParams,
  type DesktopSudoStatus,
  type DesktopWriteLocalFileContentInput,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid, TableRowMore, TableRowMoreItem } from "@mistyberry/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import {
  ArrowLeft,
  ArrowRight,
  ArrowUp,
  ChevronDown,
  ChevronRight,
  ClipboardPaste,
  Cloud,
  Code2,
  Copy,
  Database,
  Download,
  Edit3,
  Eye,
  EyeOff,
  FileArchive,
  FileCode2,
  Files,
  FolderInput,
  FolderOpen,
  FolderOutput,
  FolderPlus,
  FolderUp,
  Globe,
  HardDrive,
  Home,
  LayoutGrid,
  Link2,
  List,
  Package,
  RefreshCw,
  Trash,
  Scissors,
  Search,
  Shield,
  ShieldCheck,
  Sparkles,
  Terminal,
  Trash2,
  Upload,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import {
  extractUploadCandidatesFromDataTransfer,
  extractUploadCandidatesFromFiles,
  isSupportedArchiveEntry,
  resolveSudoBulkGuard,
  SUDO_BULK_UNSUPPORTED_TITLE,
  type UploadFileCandidate,
} from "./bulkOperations";
import {
  bucketAccessBadge,
  bucketEntryToLocalRow,
  detectBucketMediaKind,
  formatBucketPath,
  isBucketPath,
  normalizeMountedBucketKeys,
  parseBucketPath,
} from "./bucketSource";
import { isTextPreviewable, resolveFileVisual, type FileVisualInfo } from "./fileIcons";
import { errorMessage, formatBytes } from "./format";
import { isPureMediaVisual } from "./mediaPreview";
import {
  expandHomeAlias,
  formatPasteCommandLabel,
  isWithinHome,
  OUTSIDE_HOME_FORBIDDEN_NOTICE,
  OUTSIDE_HOME_SUDO_NOTICE,
  resolveAddressBarNavigation,
  resolveCommandBarStatus,
  resolveSudoExitState,
} from "./homeScope";
import {
  normalizePosixPath,
  parseLocalFilesRevealIntent,
  resolveRevealPathNavigation,
} from "./intents";
import LocalFileArchiveBrowserModal from "./LocalFileArchiveBrowserModal.vue";
import LocalFileCompressModal from "./LocalFileCompressModal.vue";
import LocalFileDestinationModal from "./LocalFileDestinationModal.vue";
import LocalFileExtractModal from "./LocalFileExtractModal.vue";
import ReviewFilesModal from "./ReviewFilesModal.vue";
import { parseRecovery, parseReview, type Review } from "./reviewFiles";
import LocalTrashModal from "./LocalTrashModal.vue";
import LocalTrashPolicyModal from "./LocalTrashPolicyModal.vue";
import LocalFileIndexModal from "./LocalFileIndexModal.vue";
import LocalFileMenu from "./LocalFileMenu.vue";
import LocalFileMountsView from "./LocalFileMountsView.vue";
import LocalFilePreviewModal from "./LocalFilePreviewModal.vue";
import LocalFilePropertiesModal from "./LocalFilePropertiesModal.vue";
import FileLibrary from "./FileLibrary.vue";
import { discoverLibraries, libraryLocation, type Library } from "./libraries";
import LocalFileSidebar from "./LocalFileSidebar.vue";
import { useFileSelection } from "./fileSelection";
import { createFileTransfers } from "./fileTransfers";
import { mergeTargets, planTargets, observeTransfer, type FileRow } from "./transferTargets";
import {
  computeSudoRemainingSeconds,
  formatCountdownMmSs,
  isUserCancelledError,
  runWithLocalSudoRetry,
} from "./sudoHelpers";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const workspaceLoading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const busy = ref(false);
const sudoBusy = ref(false);
const sizeBusy = ref(false);
const mountsRefreshing = ref(false);
const activePanel = ref<"files" | "mounts" | "library">("files");
const libraryView = ref<InstanceType<typeof FileLibrary>>();
const libraries = ref<Library[]>([]);
const selectedLibrary = ref<Library>();
const inLibrary = computed(() => activePanel.value === "library" && !!selectedLibrary.value);
const activePanelKey = computed(() =>
  inLibrary.value && selectedLibrary.value
    ? `library:${selectedLibrary.value.key}`
    : activePanel.value,
);
let libraryRevision = 0;
let libraryTimer: number | undefined;
const viewMode = ref<"list" | "grid">("list");
const showHidden = ref(false);
const searchMode = ref<"dir" | "index">("dir");
const searchQuery = ref("");
const editingPath = ref(false);
const pathInputRef = ref<HTMLInputElement>();
const pathDraft = ref("");
const currentPath = ref("");
const navigationLocation = computed(() =>
  inLibrary.value && selectedLibrary.value
    ? libraryLocation(selectedLibrary.value.key)
    : currentPath.value,
);
const parentPath = ref<string | null>(null);
const currentWritable = ref(true);
const currentBlockedReason = ref<string | null>(null);
const currentIndexed = ref(false);
const breadcrumbs = ref<DesktopLocalFileBreadcrumb[]>([]);
const mounts = ref<DesktopLocalFileMount[]>([]);
const treeRoots = ref<DesktopLocalFileTreeNode[]>([]);
const treeChildren = reactive<Record<string, DesktopLocalFileTreeNode[]>>({});
const expandedPaths = ref(new Set<string>());
const loadingTreePaths = ref(new Set<string>());
const indexStatus = ref<DesktopLocalFileIndexStatus>();
const homePath = ref("");
const hostName = ref("");
const operatingSystem = ref("");

// Host Linux identity & Sudo elevation state
const currentUser = ref<string>();
const currentUid = ref<number>();
const allowSudo = ref(false);
const hostAgentConnected = ref<boolean>();
const sudoStatus = ref<DesktopSudoStatus>();
const sudoMode = ref(false);
const nowMs = ref(Date.now());
let sudoTicker: number | undefined;

const historyBack = ref<string[]>([]);
const historyForward = ref<string[]>([]);
let directoryRevision = 0;
const rows = ref<DesktopLocalFileEntry[]>([]);
const total = ref(0);
const page = ref(1);
const pageSize = ref(50);
type FileSortField = "name" | "size" | "kind" | "modifiedAt";
const sortBy = ref<FileSortField>("name");
const sortOrder = ref<"asc" | "desc">("asc");

function gridFieldToSort(field?: string): FileSortField {
  if (field === "extension") return "kind";
  if (field === "sizeBytes") return "size";
  if (field === "modifiedAt") return "modifiedAt";
  return "name";
}

function sortToGridField(field: FileSortField): string {
  if (field === "kind") return "extension";
  if (field === "size") return "sizeBytes";
  if (field === "modifiedAt") return "modifiedAt";
  return "name";
}

function bucketSortField(field: FileSortField): "name" | "size" | "updatedAt" | "kind" {
  return field === "modifiedAt" ? "updatedAt" : field;
}

function applySortChange(field: FileSortField, order: "asc" | "desc"): void {
  sortBy.value = field;
  sortOrder.value = order;
  page.value = 1;
  void reloadView(true);
}

function toggleGridSortOrder(): void {
  applySortChange(sortBy.value, sortOrder.value === "asc" ? "desc" : "asc");
}

const clipboard = ref<{
  mode: "copy" | "move";
  paths: string[];
  entries: DesktopLocalFileEntry[];
} | null>(null);
const sidebarWidth = ref(248);
const sidebarCollapsed = ref(false);
let dragStartX = 0;
let dragStartWidth = 248;

function toggleSidebarCollapse(): void {
  const next = !sidebarCollapsed.value;
  sidebarCollapsed.value = next;
  void client.storage.set("sidebar-collapsed:v1", next, { ttlMs: null }).catch(() => undefined);
}

const perms = reactive({
  read: false,
  create: false,
  edit: false,
  delete: false,
  move: false,
  copy: false,
  chmod: false,
  index: false,
  bucketFileRead: false,
  bucketRead: false,
  bucketEdit: false,
});

const availableBuckets = ref<DesktopBucketSummary[]>([]);
const mountedBucketKeys = ref<string[]>([]);
const currentBucketAccess = ref<DesktopBucketAccessSummary | null>(null);
const bucketEntryMap = reactive(new Map<string, DesktopBucketEntry>());
const currentBucket = computed(() => parseBucketPath(currentPath.value));
const isBucketView = computed(() => currentBucket.value !== null);
const mountedBuckets = computed(() => {
  const byKey = new Map(availableBuckets.value.map((item) => [item.key, item]));
  return mountedBucketKeys.value
    .map((key) => byKey.get(key))
    .filter((item): item is DesktopBucketSummary => Boolean(item));
});

let stopWindowOpened: (() => void) | undefined;
let stopVisibility: (() => void) | undefined;
let stopNavigation: (() => void) | undefined;
let prefetchedDirectoryList: DesktopLocalFileList | null = null;
let pendingRevealPath: string | null = null;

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

// Modals
const createOpen = ref(false);
const newFolderName = ref("");
const renameOpen = ref(false);
const renameTarget = ref<DesktopLocalFileEntry>();
const renameDraft = ref("");
const deleteOpen = ref(false);
const permanentDelete = ref(false);
const trashOpen = ref(false);
const review = ref<Review>();
const trashRevision = ref(0);
const settingsOpen = ref(false);
const policyRevision = ref(0);
useWindowSettings(client, {
  enabled: () => ready.value && perms.read,
  open: settingsOpen,
  label: "回收站自动清理策略",
});
const deleting = reactive(new Set<string>());
let disposed = false;
const deleteTargets = ref<string[]>([]);
const propertiesOpen = ref(false);
const propertiesData = ref<DesktopLocalFileProperties>();
const calculatedSize = ref<DesktopLocalFileSize>();
const destinationOpen = ref(false);
const destinationMode = ref<"copy" | "move">("copy");
const destinationSources = ref<DesktopLocalFileEntry[]>([]);
const indexModalOpen = ref(false);
const previewOpen = ref(false);
const previewEntry = ref<DesktopLocalFileEntry>();
const compressModalOpen = ref(false);
const compressSources = ref<DesktopLocalFileEntry[]>([]);
const compressBusy = ref(false);
const extractModalOpen = ref(false);
const extractTarget = ref<DesktopLocalFileEntry>();
const extractBusy = ref(false);
const archiveBrowserOpen = ref(false);
const archiveBrowserTarget = ref<DesktopLocalFileEntry>();

// Streaming download, chunked upload queue & background archive jobs
const downloadBusy = ref(false);
const fileUploadInputRef = ref<HTMLInputElement>();
const folderUploadInputRef = ref<HTMLInputElement>();
const dragDepth = ref(0);
const transfers = createFileTransfers({
  api: client.storageAdmin,
  tasks: client.tasks,
  report: (message) => notify(message, "error"),
  refresh: async () => {
    await reloadView(false);
    await loadIndexStatus();
  },
});
const stopCancellation = client.tasks.onCancelRequested(transfers.cancel);

const menuLabels = {
  upload: "上传",
  more: "更多操作",
  entry: "所选项目操作",
  directory: "当前目录操作",
};
const contextMenu = ref<{
  kind: keyof typeof menuLabels;
  x: number;
  y: number;
  trigger?: HTMLElement;
} | null>(null);

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));

watch(isSudoElevated, (elevated) => {
  if (!elevated && sudoMode.value) {
    void applySudoExitTransition();
  }
});

const selectedEntries = computed(() =>
  rows.value.filter((item) => selectedPaths.value.includes(item.path)),
);
const canMutateSelection = computed(
  () => selectedEntries.value.length > 0 && selectedEntries.value.every(canMutateEntry),
);
const canCreateInView = computed(() =>
  isBucketView.value ? Boolean(currentBucketAccess.value?.canWrite) : perms.create,
);
const canEditInView = computed(() =>
  isBucketView.value
    ? Boolean(currentBucketAccess.value?.canWrite && !currentBucketAccess.value?.writeOnlyDropBox)
    : perms.edit,
);
const canDeleteInView = computed(() =>
  isBucketView.value ? Boolean(currentBucketAccess.value?.canDelete) : perms.delete,
);
const canCopyInView = computed(() =>
  isBucketView.value ? Boolean(currentBucketAccess.value?.canRead) : perms.copy,
);
const canDownloadInView = computed(() =>
  isBucketView.value ? Boolean(currentBucketAccess.value?.canRead) : perms.read,
);
const canMoveSelection = computed(() =>
  isBucketView.value
    ? Boolean(
        currentBucketAccess.value?.canRead &&
        currentBucketAccess.value?.canWrite &&
        selectedEntries.value.length > 0,
      )
    : perms.move && canMutateSelection.value,
);
const singleEntry = computed(() =>
  selectedEntries.value.length === 1 ? selectedEntries.value[0] : undefined,
);
const singleArchive = computed(() =>
  !isBucketView.value && singleEntry.value && isSupportedArchiveEntry(singleEntry.value)
    ? singleEntry.value
    : undefined,
);
const primaryLabel = computed(() => {
  const entry = singleEntry.value;
  if (!entry) return "";
  if (entry.entryKind === "directory") return "打开目录";
  return singleArchive.value ? "浏览归档" : contextEntryPreviewLabel(entry);
});
const downloadLabel = computed(() =>
  !singleEntry.value || singleEntry.value.entryKind === "directory" ? "打包下载" : "下载",
);
const hasMoreCommands = computed(() =>
  Boolean(
    singleEntry.value || canCreateInView.value || canCopyInView.value || canMoveSelection.value,
  ),
);
const isSearchingIndex = computed(
  () => !isBucketView.value && searchMode.value === "index" && searchQuery.value.trim().length > 0,
);
const canWriteCurrentDir = computed(() =>
  isBucketView.value
    ? Boolean(currentBucketAccess.value?.canWrite)
    : (currentWritable.value || sudoMode.value) && !currentBlockedReason.value,
);
const isMountsPanel = computed(() => activePanel.value === "mounts");
const sudoUploadFileGuard = computed(() =>
  isBucketView.value
    ? { disabled: false, title: "分片断点上传一个或多个文件到当前逻辑桶目录" }
    : resolveSudoBulkGuard(sudoMode.value, "分片断点上传一个或多个本地文件到当前目录"),
);
const sudoUploadFolderGuard = computed(() =>
  isBucketView.value
    ? { disabled: false, title: "分片断点上传整个文件夹并保留逻辑目录结构" }
    : resolveSudoBulkGuard(sudoMode.value, "分片断点上传整个文件夹并保留目录层级结构"),
);
const sudoCompressGuard = computed(() =>
  resolveSudoBulkGuard(sudoMode.value, "将所选文件或目录在线压缩为 zip / tar.gz / tar 归档"),
);
const sudoExtractGuard = computed(() =>
  resolveSudoBulkGuard(sudoMode.value, "在线解压归档文件到目标目录"),
);
const isDropActive = computed(() => dragDepth.value > 0 && !isMountsPanel.value);
const canPasteHere = computed(() => {
  if (isMountsPanel.value || !clipboard.value?.paths.length || isSearchingIndex.value) return false;
  const srcIsBucket = isBucketPath(clipboard.value.paths[0]);
  if (isBucketView.value) {
    return Boolean(currentBucketAccess.value?.canWrite);
  }
  if (srcIsBucket) {
    return perms.create && canWriteCurrentDir.value;
  }
  return canWriteCurrentDir.value && (clipboard.value.mode === "copy" ? perms.copy : perms.move);
});
const pasteCommandLabel = computed(() => formatPasteCommandLabel(clipboard.value?.paths.length));
const commandBarStatus = computed(() =>
  resolveCommandBarStatus({
    isMountsView: isMountsPanel.value,
    mountCount: mounts.value.length,
    isSearchingIndex: isSearchingIndex.value,
    searchQuery: searchQuery.value,
    selectedCount: selectedPaths.value.length,
    sudoMode: sudoMode.value,
    sudoCountdownLabel: sudoCountdownLabel.value,
    currentWritable: currentWritable.value,
    currentBlockedReason: currentBlockedReason.value,
    homePath: homePath.value,
  }),
);

const visibleTargets = computed(() =>
  isSearchingIndex.value
    ? []
    : [...transfers.active].filter(
        (target) =>
          target.parentPath === currentPath.value &&
          (showHidden.value || !target.name.startsWith(".")) &&
          target.name.toLowerCase().includes(searchQuery.value.trim().toLowerCase()),
      ),
);
const displayRows = computed(() => mergeTargets(rows.value, visibleTargets.value));

const selectablePaths = computed(() =>
  displayRows.value.filter((row) => !("progress" in row)).map((row) => row.path),
);
const {
  selectedPaths,
  marquee,
  select,
  selectItem,
  startDrag,
  guardClick,
  cancelDrag,
  retainSelection,
} = useFileSelection(selectablePaths);

function entryVisual(entry: FileRow): FileVisualInfo {
  return resolveFileVisual({
    name: entry.name,
    entryKind: entry.entryKind,
    extension: entry.extension,
  });
}

function canMutateEntry(entry: DesktopLocalFileEntry): boolean {
  if (isBucketPath(entry.path)) {
    return (
      !deleting.has(entry.path) &&
      Boolean(currentBucketAccess.value?.canWrite && !currentBucketAccess.value?.writeOnlyDropBox)
    );
  }
  return !deleting.has(entry.path) && (entry.writable || sudoMode.value);
}

const [FileGrid, gridApi] = useVbenVxeGrid<FileRow>({
  persistenceKey: "storage-local-files-v3",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridEvents: {
    checkboxChange: ({ row }) => syncGridSelection(row.path),
    checkboxAll: () => syncGridSelection(),
    sortChange: ({ field, order }) => {
      sortBy.value = order ? gridFieldToSort(field) : "name";
      sortOrder.value = order === "desc" ? "desc" : "asc";
      page.value = 1;
    },
    cellClick: ({ row, column, $event }) => {
      if ("progress" in row || column.type === "checkbox" || column.slots?.default === "actions")
        return;
      selectItem(row.path, $event as MouseEvent);
    },
    cellDblclick: ({ row, column }) => {
      if ("progress" in row || column.type === "checkbox" || column.slots?.default === "actions")
        return;
      if (row.entryKind === "directory") {
        void navigate(row.path);
      } else {
        openPreview(row);
      }
    },
  },
  gridOptions: {
    height: "100%",
    rowConfig: { keyField: "path", isHover: true, isCurrent: false },
    rowClassName: ({ row }) => ("progress" in row ? "lf-ghost" : "lf-file-row"),
    checkboxConfig: {
      highlight: true,
      reserve: false,
      checkMethod: ({ row }) => !("progress" in row),
    },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "name", order: "asc" },
      orders: ["asc", "desc"],
    },
    pagerConfig: { enabled: true, pageSize: 50, currentPage: 1 },
    proxyConfig: {
      autoLoad: false,
      sort: true,
      ajax: {
        query: async ({ page: pager, sort }) => {
          if (!ready.value) return { result: [], page: { total: 0 } };
          if (sort?.field && sort.order) {
            sortBy.value = gridFieldToSort(sort.field);
            sortOrder.value = sort.order === "desc" ? "desc" : "asc";
          }
          page.value = pager?.currentPage ?? 1;
          pageSize.value = pager?.pageSize ?? 50;
          await loadEntries(false);
          return { result: displayRows.value, page: { total: total.value } };
        },
      },
    },
    columns: [
      { type: "checkbox", width: 40 },
      { field: "name", title: "名称", minWidth: 220, sortable: true, slots: { default: "name" } },
      { field: "extension", title: "类型", width: 138, sortable: true, slots: { default: "type" } },
      {
        field: "sizeBytes",
        title: "大小",
        width: 112,
        align: "right",
        sortable: true,
        slots: { default: "size" },
      },
      { field: "modeText", title: "权限", width: 145, slots: { default: "mode" } },
      {
        field: "modifiedAt",
        title: "修改时间",
        width: 162,
        sortable: true,
        slots: { default: "modified" },
      },
      {
        field: "path",
        title: "操作",
        width: 198,
        align: "right",
        fixed: "right",
        slots: { default: "actions" },
      },
    ],
  },
});

watch(visibleTargets, async (targets, previous) => {
  if (!targets.length && !previous.length) return;
  cancelDrag();
  retainSelection();
  await updateTableRows();
});

async function updateTableRows(): Promise<void> {
  if (viewMode.value !== "list" || !gridApi.isMounted || !gridApi.grid || isMountsPanel.value)
    return;
  const pager = gridApi.grid.getProxyInfo()?.pager;
  if (pager) {
    pager.currentPage = page.value;
    pager.pageSize = pageSize.value;
    pager.total = total.value;
  }
  await gridApi.grid.loadData(displayRows.value);
  reflectSelection();
}

function reflectSelection(): void {
  if (viewMode.value !== "list" || !gridApi.isMounted || !gridApi.grid || isMountsPanel.value)
    return;
  const selected = new Set(selectedPaths.value);
  const checked = gridApi.grid.getCheckboxRecords();
  const remove = checked.filter((row) => !selected.has(row.path));
  const current = new Set(checked.map((row) => row.path));
  const add = selectedEntries.value.filter((row) => !current.has(row.path));
  if (remove.length) void gridApi.grid.setCheckboxRow(remove, false);
  if (add.length) void gridApi.grid.setCheckboxRow(add, true);
}

watch(selectedPaths, reflectSelection, { flush: "post" });

function syncGridSelection(anchor?: string): void {
  if (!gridApi.grid) return;
  const checked = gridApi.grid.getCheckboxRecords().filter((row) => !("progress" in row));
  select(
    checked.map((item) => item.path),
    anchor,
  );
}

function clearSelection(): void {
  select([]);
}

function exitIndexSearch(): void {
  searchMode.value = "dir";
  searchQuery.value = "";
  void reloadView(true);
}

function openPrimary(entry: DesktopLocalFileEntry): void {
  if (
    !isBucketView.value &&
    entry.entryKind === "file" &&
    entry.name.toLowerCase().endsWith(".mbpkg")
  ) {
    void client.fileHandlers.openWith({
      appId: "builtin-package-manager",
      handlerId: "sideload-mbpkg",
      path: entry.path,
      isDirectory: false,
    });
    return;
  }
  if (!isBucketView.value && isSupportedArchiveEntry(entry)) openArchiveBrowser(entry);
  else openPreview(entry);
}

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
  allowSudo.value = next.allowSudo;
  hostAgentConnected.value = next.hostAgentConnected;
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const status = await client.sudo.status();
    applySudoStatus(status);
  } catch {
    // Fallback to fields reported by localPlaces()
  }
}

function onElevatedFromOperation(status: DesktopSudoStatus): void {
  const wasSudo = sudoMode.value;
  applySudoStatus(status);
  sudoMode.value = true;
  if (!wasSudo) {
    clearTreeCache();
    void Promise.all([loadPlacesAndTree(), loadIndexStatus()]);
  }
}

async function withSudoRetry<T>(reason: string, run: (sudo: boolean) => Promise<T>): Promise<T> {
  return runWithLocalSudoRetry({
    sudoMode: sudoMode.value,
    requestElevation: (r) => client.sudo.requestElevation(r),
    onElevated: onElevatedFromOperation,
    reason,
    run,
  });
}

function clearTreeCache(): void {
  for (const key of Object.keys(treeChildren)) {
    delete treeChildren[key];
  }
  expandedPaths.value = new Set();
}

async function applySudoExitTransition(): Promise<void> {
  sudoMode.value = false;
  const nextNav = resolveSudoExitState({
    currentPath: currentPath.value,
    homePath: homePath.value,
    historyBack: historyBack.value,
    historyForward: historyForward.value,
  });
  currentPath.value = nextNav.currentPath;
  pathDraft.value = nextNav.pathDraft;
  historyBack.value = nextNav.historyBack;
  historyForward.value = nextNav.historyForward;
  editingPath.value = false;
  clearTreeCache();
  await Promise.all([loadPlacesAndTree(), loadIndexStatus()]);
  await reloadView(nextNav.snappedToHome);
}

async function enableSudoMode(): Promise<void> {
  if (sudoBusy.value || !allowSudo.value) return;
  sudoBusy.value = true;
  try {
    if (!isSudoElevated.value) {
      const status = await client.sudo.requestElevation("开启 MistyBerry File Sudo 管理员模式");
      applySudoStatus(status);
    }
    await workspaceLoading.withLoading(async () => {
      sudoMode.value = true;
      clearTreeCache();
      await Promise.all([loadPlacesAndTree(), loadIndexStatus()]);
      await reloadView(false);
    }, operationMessage("switchingSudoMode"));
    notify(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "开启 Sudo 管理员模式失败"), "error");
    }
  } finally {
    sudoBusy.value = false;
  }
}

async function exitSudoMode(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    sudoMode.value = false;
    try {
      const next = await client.sudo.revoke();
      applySudoStatus(next);
    } catch {
      // Even if revoke fails, turn off local-files sudoMode flag immediately
    }
    await workspaceLoading.withLoading(
      () => applySudoExitTransition(),
      operationMessage("switchingSudoMode"),
    );
    notify(operationMessage("dropped"));
  } finally {
    sudoBusy.value = false;
  }
}

async function refreshPermissions(): Promise<void> {
  const [
    read,
    create,
    edit,
    del,
    move,
    copy,
    chmod,
    index,
    bucketFileRead,
    bucketRead,
    bucketEdit,
  ] = await Promise.all([
    client.permissions.can("storage.local-file", "read"),
    client.permissions.can("storage.local-file", "create"),
    client.permissions.can("storage.local-file", "edit"),
    client.permissions.can("storage.local-file", "delete"),
    client.permissions.can("storage.local-file", "move"),
    client.permissions.can("storage.local-file", "copy"),
    client.permissions.can("storage.local-file", "chmod"),
    client.permissions.can("storage.local-file", "index"),
    client.permissions.can("storage.file", "read"),
    client.permissions.can("storage.bucket", "read"),
    client.permissions.can("storage.bucket", "edit"),
  ]);
  perms.read = read;
  perms.create = create;
  perms.edit = edit;
  perms.delete = del;
  perms.move = move;
  perms.copy = copy;
  perms.chmod = chmod;
  perms.index = index;
  perms.bucketFileRead = bucketFileRead;
  perms.bucketRead = bucketRead;
  perms.bucketEdit = bucketEdit;
}

async function loadBuckets(): Promise<void> {
  if (!perms.bucketFileRead) {
    availableBuckets.value = [];
    mountedBucketKeys.value = [];
    return;
  }
  try {
    const [list, saved] = await Promise.all([
      client.buckets.list(),
      client.storage.get<string[]>("mounted-buckets:v1").catch(() => null),
    ]);
    availableBuckets.value = list;
    mountedBucketKeys.value = normalizeMountedBucketKeys(saved?.value, list);
  } catch {
    // Logical buckets are optional if storage bucket access is temporarily unavailable.
  }
}

async function toggleBucketMount(bucketKey: string): Promise<void> {
  const exists = mountedBucketKeys.value.includes(bucketKey);
  const next = exists
    ? mountedBucketKeys.value.filter((item) => item !== bucketKey)
    : [...mountedBucketKeys.value, bucketKey];
  mountedBucketKeys.value = next;
  await client.storage.set("mounted-buckets:v1", next, { ttlMs: null }).catch(() => undefined);
  notify(operationMessage(exists ? "bucketUnmounted" : "bucketMounted"));
}

async function selectBucketMount(bucketKey: string): Promise<void> {
  await navigate(formatBucketPath(bucketKey));
}

async function loadPlacesAndTree(initial = false): Promise<void> {
  const elevated = sudoMode.value;
  const data = sudoMode.value
    ? await withSudoRetry("读取本机位置与挂载信息", (sudo) => client.storageAdmin.localPlaces(sudo))
    : await client.storageAdmin.localPlaces(false);
  if (elevated !== sudoMode.value) return;
  mounts.value = data.mounts;
  homePath.value = data.homePath;
  hostName.value = data.hostName;
  operatingSystem.value = data.operatingSystem;
  if (data.currentUser !== undefined) currentUser.value = data.currentUser;
  if (data.currentUid !== undefined) currentUid.value = data.currentUid;
  if (data.allowSudo !== undefined && !sudoStatus.value) {
    allowSudo.value = data.allowSudo;
  }
  if (data.hostAgentConnected !== undefined && hostAgentConnected.value === undefined) {
    hostAgentConnected.value = data.hostAgentConnected;
  }
  if (!sudoStatus.value && data.sudoElevated !== undefined && data.allowSudo !== undefined) {
    const until = data.sudoElevatedUntil ?? null;
    const rem =
      until && Number.isFinite(Date.parse(until))
        ? Math.max(0, Math.ceil((Date.parse(until) - Date.now()) / 1_000))
        : 0;
    sudoStatus.value = {
      allowSudo: data.allowSudo,
      isSuperAdmin: false,
      elevated: data.sudoElevated,
      elevatedUntil: until,
      remainingSeconds: rem,
      requireMfa: false,
      hostAgentConnected: Boolean(data.hostAgentConnected),
    };
    syncSudoTicker();
  }

  if (!initial && !currentPath.value) {
    currentPath.value = data.homePath || "/";
    pathDraft.value = currentPath.value;
  }
  const roots = data.places
    .filter((p) => p.id === "home" || p.id === "root")
    .map<DesktopLocalFileTreeNode>((p) => ({
      name: p.name,
      path: p.path,
      hasChildren: true,
      isHidden: false,
      isSymlink: false,
      writable: !data.blockedWritePaths.includes(p.path),
    }));
  treeRoots.value = roots;

  // Auto-expand $HOME in directory tree
  const targetHome = homePath.value;
  if (
    targetHome &&
    roots.some((node) => node.path === targetHome) &&
    !expandedPaths.value.has(targetHome)
  ) {
    const nextExpanded = new Set(expandedPaths.value);
    nextExpanded.add(targetHome);
    expandedPaths.value = nextExpanded;
    if (!treeChildren[targetHome]) {
      const loading = new Set(loadingTreePaths.value);
      loading.add(targetHome);
      loadingTreePaths.value = loading;
      try {
        treeChildren[targetHome] = sudoMode.value
          ? await withSudoRetry(`读取目录树 ${targetHome}`, (sudo) =>
              client.storageAdmin.localTree(targetHome, showHidden.value, sudo),
            )
          : await client.storageAdmin.localTree(targetHome, showHidden.value, false);
      } catch {
        // Supplemental initial tree expansion
      } finally {
        const done = new Set(loadingTreePaths.value);
        done.delete(targetHome);
        loadingTreePaths.value = done;
      }
    }
  }
}

async function toggleTreeNode(node: DesktopLocalFileTreeNode): Promise<void> {
  if (!client) return;
  const next = new Set(expandedPaths.value);
  if (next.has(node.path)) {
    next.delete(node.path);
    expandedPaths.value = next;
    return;
  }
  next.add(node.path);
  expandedPaths.value = next;
  if (!treeChildren[node.path]) {
    const loading = new Set(loadingTreePaths.value);
    loading.add(node.path);
    loadingTreePaths.value = loading;
    try {
      treeChildren[node.path] = await withSudoRetry(`读取目录树 ${node.path}`, (sudo) =>
        client.storageAdmin.localTree(node.path, showHidden.value, sudo),
      );
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "加载目录树失败"), "error");
      }
    } finally {
      const done = new Set(loadingTreePaths.value);
      done.delete(node.path);
      loadingTreePaths.value = done;
    }
  }
}

async function loadIndexStatus(): Promise<void> {
  if (!client) return;
  try {
    indexStatus.value = sudoMode.value
      ? await withSudoRetry("读取 SQLite 索引状态", (sudo) =>
          client.storageAdmin.localIndexStatus(sudo),
        )
      : await client.storageAdmin.localIndexStatus(false);
  } catch {
    // Index status is supplemental in the sidebar.
  }
}

function applyDirectory(res: DesktopLocalFileList, preserve = false): void {
  currentPath.value = res.currentPath;
  if (!preserve || !editingPath.value) pathDraft.value = res.currentPath;
  parentPath.value = res.parentPath;
  currentWritable.value = res.writable;
  currentBlockedReason.value = res.blockedReason;
  currentIndexed.value = res.indexed;
  breadcrumbs.value = res.breadcrumbs;
  rows.value = res.items;
  total.value = res.total;
  if (preserve) retainSelection();
  else clearSelection();
}

async function refreshHomeSnapshot(path: string, revision: number): Promise<void> {
  const hidden = showHidden.value;
  const size = pageSize.value;
  const currentSortBy = sortBy.value;
  const currentSortOrder = sortOrder.value;
  const isCurrent = () =>
    revision === directoryRevision &&
    currentPath.value === path &&
    !sudoMode.value &&
    !searchQuery.value.trim() &&
    !isSearchingIndex.value &&
    page.value === 1 &&
    pageSize.value === size &&
    showHidden.value === hidden &&
    sortBy.value === currentSortBy &&
    sortOrder.value === currentSortOrder;
  try {
    const live = await client.storageAdmin.localEntries({
      path,
      showHidden: hidden,
      sortBy: currentSortBy,
      sortOrder: currentSortOrder,
      page: 1,
      pageSize: size,
      sudo: false,
    });
    if (!isCurrent() || live.currentPath !== path) return;
    if (marquee.value) {
      await new Promise<void>((resolve) => {
        const stop = watch(marquee, () => {
          if (!marquee.value) {
            stop();
            resolve();
          }
        });
      });
    }
    if (!isCurrent()) return;
    applyDirectory(live, true);
    await updateTableRows();
  } catch (error) {
    if (isCurrent()) notify(errorMessage(error, "刷新主目录失败，仍显示索引快照"), "error");
  }
}

async function loadEntries(resetPage: boolean): Promise<void> {
  if (!client) return;
  cancelDrag();
  const revision = ++directoryRevision;
  if (resetPage) page.value = 1;
  if (prefetchedDirectoryList) {
    applyDirectory(prefetchedDirectoryList);
    prefetchedDirectoryList = null;
    return;
  }
  const bucketTarget = parseBucketPath(currentPath.value);
  if (bucketTarget) {
    try {
      const res = await client.buckets.listEntries({
        bucketKey: bucketTarget.bucketKey,
        parentId: bucketTarget.entryId,
        search: searchQuery.value.trim() || undefined,
        sortBy: bucketSortField(sortBy.value),
        sortOrder: sortOrder.value,
        page: page.value,
        pageSize: pageSize.value,
      });
      if (revision !== directoryRevision) return;
      bucketEntryMap.clear();
      const mapped = res.items.map((item) => {
        const row = bucketEntryToLocalRow(res.bucketKey, item, res.access.canWrite);
        bucketEntryMap.set(row.path, item);
        return row;
      });
      const rootPath = formatBucketPath(res.bucketKey);
      const crumbs: DesktopLocalFileBreadcrumb[] = [
        { name: res.bucketName, path: rootPath },
        ...res.breadcrumbs.map((crumb) => ({
          name: crumb.name,
          path: formatBucketPath(res.bucketKey, crumb.id),
        })),
      ];
      const nextParent =
        res.breadcrumbs.length > 1
          ? formatBucketPath(res.bucketKey, res.breadcrumbs[res.breadcrumbs.length - 2]!.id)
          : res.breadcrumbs.length === 1
            ? rootPath
            : null;
      currentBucketAccess.value = res.access;
      parentPath.value = nextParent;
      currentWritable.value = res.access.canWrite;
      currentBlockedReason.value = null;
      currentIndexed.value = false;
      breadcrumbs.value = crumbs;
      rows.value = mapped;
      total.value = res.total;
      clearSelection();
    } catch (error) {
      if (revision === directoryRevision && !isUserCancelledError(error)) {
        notify(errorMessage(error, "读取逻辑桶目录失败"), "error");
      }
    }
    return;
  }
  currentBucketAccess.value = null;
  try {
    if (isSearchingIndex.value) {
      const res = sudoMode.value
        ? await withSudoRetry(`检索本地索引 ${searchQuery.value.trim()}`, (sudo) =>
            client.storageAdmin.localSearch({
              query: searchQuery.value.trim(),
              showHidden: showHidden.value,
              sortBy: sortBy.value,
              sortOrder: sortOrder.value,
              page: page.value,
              pageSize: pageSize.value,
              sudo,
            }),
          )
        : await client.storageAdmin.localSearch({
            query: searchQuery.value.trim(),
            showHidden: showHidden.value,
            sortBy: sortBy.value,
            sortOrder: sortOrder.value,
            page: page.value,
            pageSize: pageSize.value,
            sudo: false,
          });
      if (revision !== directoryRevision) return;
      rows.value = res.items;
      total.value = res.total;
      clearSelection();
      return;
    }
    const openingHome = !currentPath.value && !sudoMode.value && !searchQuery.value.trim();
    const res = await withSudoRetry(`读取目录 ${currentPath.value || homePath.value}`, (sudo) =>
      client.storageAdmin.localEntries({
        path: currentPath.value || undefined,
        showHidden: showHidden.value,
        search: searchQuery.value.trim() || undefined,
        sortBy: sortBy.value,
        sortOrder: sortOrder.value,
        page: page.value,
        pageSize: pageSize.value,
        sudo,
      }),
    );
    if (revision !== directoryRevision) return;
    applyDirectory(res);
    if (openingHome) {
      homePath.value ||= res.currentPath;
      if (res.indexed) void refreshHomeSnapshot(res.currentPath, revision);
    }
  } catch (error) {
    if (revision !== directoryRevision) return;
    if (!sudoMode.value && homePath.value && !isWithinHome(currentPath.value, homePath.value)) {
      currentPath.value = homePath.value;
      pathDraft.value = homePath.value;
      try {
        const fallback = await client.storageAdmin.localEntries({
          path: homePath.value,
          showHidden: showHidden.value,
          sortBy: sortBy.value,
          sortOrder: sortOrder.value,
          page: 1,
          pageSize: pageSize.value,
          sudo: false,
        });
        if (revision === directoryRevision) applyDirectory(fallback);
        return;
      } catch {
        // Proceed to standard error notification
      }
    }
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "读取目录失败"), "error");
    }
  }
}

async function reloadView(resetPage = true): Promise<void> {
  if (resetPage) page.value = 1;
  if (activePanel.value === "files" && viewMode.value === "list") {
    if (!gridApi.isMounted && ready.value) {
      await nextTick();
    }
    if (gridApi.isMounted) {
      if (resetPage) await gridApi.reload();
      else await gridApi.query();
      return;
    }
  }
  await loadEntries(resetPage);
}

async function toggleMountsPanel(): Promise<void> {
  closeContextMenu();
  if (activePanel.value === "mounts") {
    activePanel.value = "files";
    await reloadView(false);
  } else {
    activePanel.value = "mounts";
  }
}

async function backToFilesPanel(): Promise<void> {
  if (activePanel.value !== "files") {
    activePanel.value = "files";
    await reloadView(false);
  }
}

async function selectFileViewMode(mode: "list" | "grid"): Promise<void> {
  const wasMounts = activePanel.value === "mounts";
  const switchedToList = mode === "list" && viewMode.value !== "list";
  activePanel.value = "files";
  viewMode.value = mode;
  if (wasMounts) {
    await reloadView(false);
  } else if (switchedToList) {
    await nextTick();
    await updateTableRows();
    await gridApi.grid?.sort(sortToGridField(sortBy.value), sortOrder.value);
  }
}

async function refreshActiveView(): Promise<void> {
  if (activePanel.value === "mounts") {
    mountsRefreshing.value = true;
    try {
      await workspaceLoading.withLoading(
        () => Promise.all([loadPlacesAndTree(), loadBuckets()]),
        operationMessage("loadingMounts"),
      );
    } catch (error) {
      if (!isUserCancelledError(error)) {
        notify(errorMessage(error, "刷新磁盘与挂载信息失败"), "error");
      }
    } finally {
      mountsRefreshing.value = false;
    }
    return;
  }
  await reloadView(false);
}

async function submitSearchForm(): Promise<void> {
  activePanel.value = "files";
  await reloadView(true);
}

async function refreshLibraries() {
  const revision = ++libraryRevision;
  const next = await discoverLibraries(client.appBackend).catch(() => []);
  if (disposed || revision !== libraryRevision) return;
  libraries.value = next;
  const valid = new Set(next.map((item) => libraryLocation(item.key)));
  const keep = (path: string) => !path.startsWith("library:") || valid.has(path);
  historyBack.value = historyBack.value.filter(keep);
  historyForward.value = historyForward.value.filter(keep);
  if (!inLibrary.value) return;
  selectedLibrary.value = next.find((item) => item.key === selectedLibrary.value?.key);
  if (!selectedLibrary.value) {
    previewOpen.value = false;
    await backToFilesPanel();
  }
}

function rememberLocation(next: string, record: boolean) {
  if (record && navigationLocation.value && navigationLocation.value !== next) {
    historyBack.value = [...historyBack.value.slice(-30), navigationLocation.value];
    historyForward.value = [];
  }
}

async function navigate(targetPath: string, recordHistory = true): Promise<void> {
  if (targetPath.startsWith("library:")) {
    const target = libraries.value.find((item) => libraryLocation(item.key) === targetPath);
    if (!target) return;
    if (inLibrary.value && selectedLibrary.value?.key === target.key) {
      libraryView.value?.refresh();
      return;
    }
    rememberLocation(targetPath, recordHistory);
    closeContextMenu();
    clearSelection();
    editingPath.value = false;
    selectedLibrary.value = target;
    activePanel.value = "library";
    return;
  }
  if (isBucketPath(targetPath)) {
    const cleanBucket = targetPath.trim().replace(/\/+$/, "");
    if (!parseBucketPath(cleanBucket)) return;
    rememberLocation(cleanBucket, recordHistory);
    activePanel.value = "files";
    searchMode.value = "dir";
    searchQuery.value = "";
    editingPath.value = false;
    currentPath.value = cleanBucket;
    pathDraft.value = cleanBucket;
    await reloadView(true);
    return;
  }
  const cleanTarget = expandHomeAlias(targetPath, homePath.value);
  if (!cleanTarget) return;
  if (!sudoMode.value && homePath.value && !isWithinHome(cleanTarget, homePath.value)) {
    pathDraft.value = currentPath.value;
    editingPath.value = false;
    notify(allowSudo.value ? OUTSIDE_HOME_SUDO_NOTICE : OUTSIDE_HOME_FORBIDDEN_NOTICE, "error");
    return;
  }
  rememberLocation(cleanTarget, recordHistory);
  activePanel.value = "files";
  searchMode.value = "dir";
  searchQuery.value = "";
  editingPath.value = false;
  currentPath.value = cleanTarget;
  pathDraft.value = cleanTarget;
  await reloadView(true);
}

async function goBack(): Promise<void> {
  const prev = historyBack.value.at(-1);
  if (!prev) return;
  historyBack.value = historyBack.value.slice(0, -1);
  if (navigationLocation.value)
    historyForward.value = [...historyForward.value, navigationLocation.value];
  await navigate(prev, false);
}

async function goForward(): Promise<void> {
  const next = historyForward.value.at(-1);
  if (!next) return;
  historyForward.value = historyForward.value.slice(0, -1);
  if (navigationLocation.value)
    historyBack.value = [...historyBack.value, navigationLocation.value];
  await navigate(next, false);
}

async function goUp(): Promise<void> {
  if (parentPath.value) await navigate(parentPath.value);
}

function startPathEdit(): void {
  pathDraft.value = currentPath.value;
  editingPath.value = true;
  void nextTick(() => {
    pathInputRef.value?.focus();
    pathInputRef.value?.select();
  });
}

function cancelPathEdit(): void {
  pathDraft.value = currentPath.value;
  editingPath.value = false;
}

async function submitPathEdit(): Promise<void> {
  const trimmedDraft = pathDraft.value.trim();
  if (isBucketPath(trimmedDraft)) {
    editingPath.value = false;
    if (!parseBucketPath(trimmedDraft)) {
      pathDraft.value = currentPath.value;
      notify(operationMessage("badBucket"), "error");
      return;
    }
    await navigate(trimmedDraft);
    return;
  }
  const decision = resolveAddressBarNavigation({
    draftPath: pathDraft.value,
    currentPath: currentPath.value,
    homePath: homePath.value,
    sudoMode: sudoMode.value,
    allowSudo: allowSudo.value,
  });
  editingPath.value = false;
  if (!decision.allowed) {
    pathDraft.value = decision.restoredDraft;
    notify(decision.message, "error");
    return;
  }
  if (decision.noop) {
    pathDraft.value = currentPath.value;
    if (activePanel.value !== "files") {
      activePanel.value = "files";
      await reloadView(false);
    }
    return;
  }
  await navigate(decision.targetPath);
}

async function toggleHidden(): Promise<void> {
  showHidden.value = !showHidden.value;
  clearTreeCache();
  await Promise.all([loadPlacesAndTree(), reloadView(true)]);
}

function toggleSearchScope(): void {
  searchMode.value = searchMode.value === "dir" ? "index" : "dir";
  if (searchQuery.value.trim()) {
    void reloadView(true);
  }
}

function toggleCommandMenu(kind: "upload" | "more", event: MouseEvent): void {
  contextMenu.value =
    contextMenu.value?.kind === kind
      ? null
      : { kind, x: 0, y: 0, trigger: event.currentTarget as HTMLElement };
}

function openDirectoryMenu(event: MouseEvent): void {
  if (isMountsPanel.value || !currentPath.value || event.target instanceof HTMLInputElement) return;
  event.preventDefault();
  contextMenu.value = { kind: "directory", x: event.clientX, y: event.clientY };
  void loadMatchedFileHandlers("", true);
}

function openWorkspaceMenu(event: MouseEvent): void {
  if (isMountsPanel.value || !(event.target instanceof Element)) return;
  if (event.target.closest(".lf-ghost")) {
    event.preventDefault();
    return;
  }
  const row = event.target.closest<HTMLElement>(".lf-file-row");
  if (row) {
    const entry = gridApi.grid?.getRowNode(row)?.item;
    if (entry) openContextMenu(entry, event);
    return;
  }
  if (!event.target.closest(".vxe-table--header-wrapper, .vxe-pager, button, input"))
    openDirectoryMenu(event);
}

const matchedFileHandlers = ref<DesktopMatchedFileHandler[]>([]);
const previewFileHandlers = ref<DesktopMatchedFileHandler[]>([]);
const rowHandlersCache = ref<Record<string, DesktopMatchedFileHandler[]>>({});
let handlerQueryGeneration = 0;

function fileExtensionOf(name: string): string {
  const dot = name.lastIndexOf(".");
  return dot > 0 ? name.slice(dot).toLowerCase() : "";
}

function fileHandlerIcon(icon?: string) {
  switch (icon) {
    case "lucide:terminal":
      return Terminal;
    case "lucide:globe":
      return Globe;
    case "lucide:package":
      return Package;
    case "lucide:database":
      return Database;
    case "lucide:code":
    case "lucide:code-xml":
      return Code2;
    default:
      return Sparkles;
  }
}

const contextHandlerTarget = computed<{ path: string; isDirectory: boolean } | null>(() => {
  if (isBucketView.value) return null;
  if (contextMenu.value?.kind === "directory" && currentPath.value) {
    return { path: currentPath.value, isDirectory: true };
  }
  if (contextMenu.value?.kind === "entry" && singleEntry.value) {
    return {
      path: singleEntry.value.path,
      isDirectory: singleEntry.value.entryKind === "directory",
    };
  }
  return null;
});

function handlersForRow(row: DesktopLocalFileEntry): DesktopMatchedFileHandler[] {
  if (isBucketView.value) return [];
  const key = row.entryKind === "directory" ? "__dir__" : fileExtensionOf(row.name);
  return rowHandlersCache.value[key] ?? [];
}

async function queryHandlersForKey(
  key: string,
  extension: string,
  isDirectory: boolean,
): Promise<DesktopMatchedFileHandler[]> {
  try {
    const items = await client.fileHandlers.list(
      isDirectory ? { isDirectory: true } : { extension, isDirectory: false },
    );
    rowHandlersCache.value = { ...rowHandlersCache.value, [key]: items };
    return items;
  } catch {
    return [];
  }
}

watch(
  [displayRows, isBucketView],
  ([list, bucket]) => {
    if (bucket) return;
    const needed = new Map<string, { ext: string; isDir: boolean }>();
    if (!Object.hasOwn(rowHandlersCache.value, "__dir__")) {
      needed.set("__dir__", { ext: "", isDir: true });
    }
    for (const row of list) {
      if ("progress" in row) continue;
      if (row.entryKind === "directory") continue;
      const ext = fileExtensionOf(row.name);
      if (ext && !Object.hasOwn(rowHandlersCache.value, ext)) {
        needed.set(ext, { ext, isDir: false });
      }
    }
    for (const [key, query] of needed) {
      void queryHandlersForKey(key, query.ext, query.isDir);
    }
  },
  { flush: "post" },
);

function invalidateFileHandlersCache(): void {
  rowHandlersCache.value = {};
  if (isBucketView.value) return;
  void queryHandlersForKey("__dir__", "", true);
}

async function loadMatchedFileHandlers(extension: string, isDirectory: boolean): Promise<void> {
  const expected = ++handlerQueryGeneration;
  matchedFileHandlers.value = [];
  if (isBucketView.value) return;
  try {
    const items = await client.fileHandlers.list(
      isDirectory ? { isDirectory: true } : { extension, isDirectory: false },
    );
    if (expected === handlerQueryGeneration) matchedFileHandlers.value = items;
  } catch {
    if (expected === handlerQueryGeneration) matchedFileHandlers.value = [];
  }
}

async function openWithHandler(
  handler: DesktopMatchedFileHandler,
  path: string,
  isDirectory: boolean,
): Promise<void> {
  closeContextMenu();
  previewOpen.value = false;
  try {
    await client.fileHandlers.openWith({
      appId: handler.appId,
      handlerId: handler.handlerId,
      path,
      isDirectory,
    });
  } catch (error) {
    notify(errorMessage(error, `无法用「${handler.handlerName}」打开`), "error");
  }
}

function openContextMenu(entry: FileRow, event: MouseEvent): void {
  event.preventDefault();
  if ("progress" in entry) return;
  if (!selectedPaths.value.includes(entry.path)) {
    select([entry.path]);
  }
  contextMenu.value = { kind: "entry", x: event.clientX, y: event.clientY };
  void loadMatchedFileHandlers(fileExtensionOf(entry.name), entry.entryKind === "directory");
}

function closeContextMenu(): void {
  contextMenu.value = null;
}

// Preview / Online Editor Modal
function openPreview(entry: DesktopLocalFileEntry): void {
  closeContextMenu();
  if (entry.entryKind === "directory") {
    void navigate(entry.path);
    return;
  }
  previewEntry.value = entry;
  previewFileHandlers.value = [];
  previewOpen.value = true;
  if (inLibrary.value || !isBucketView.value) {
    const ext = fileExtensionOf(entry.name);
    void client.fileHandlers
      .list({ extension: ext, isDirectory: false })
      .then((items) => {
        if (previewEntry.value?.path === entry.path) previewFileHandlers.value = items;
      })
      .catch(() => {
        if (previewEntry.value?.path === entry.path) previewFileHandlers.value = [];
      });
  }
}

function contextEntryPreviewLabel(entry: DesktopLocalFileEntry): string {
  const vis = entryVisual(entry);
  const isSvg =
    entry.extension.toLowerCase() === ".svg" || entry.name.toLowerCase().endsWith(".svg");
  if (isPureMediaVisual(vis, isSvg) || !isTextPreviewable(vis)) {
    return "预览";
  }
  return "预览 / 编辑";
}

async function readPreviewContent(path: string, sudo: boolean) {
  const parsed = parseBucketPath(path);
  if (parsed?.entryId) {
    const res = await client.buckets.readText(parsed.bucketKey, parsed.entryId);
    const meta = bucketEntryMap.get(path);
    const canWriteText = Boolean(
      currentBucketAccess.value?.canWrite && !currentBucketAccess.value?.writeOnlyDropBox,
    );
    const ext = res.name.includes(".")
      ? res.name.slice(res.name.lastIndexOf(".")).toLowerCase()
      : "";
    return {
      path,
      name: res.name,
      extension: ext,
      language: ext.replace(/^\./, "") || "plaintext",
      sizeBytes: Number(res.size ?? 0) || 0,
      truncated: false,
      isBinary: false,
      editable: canWriteText,
      writable: canWriteText,
      canSudoWrite: false,
      modeOctal: "",
      ownerName: "",
      groupName: "",
      modifiedAt: meta?.updatedAt ?? new Date().toISOString(),
      sha256: res.version,
      content: res.content,
    };
  }
  return client.storageAdmin.localReadContent(path, sudo);
}

async function writePreviewContent(input: DesktopWriteLocalFileContentInput) {
  const parsed = parseBucketPath(input.path);
  if (parsed?.entryId) {
    const meta = bucketEntryMap.get(input.path);
    const version = input.expectedSha256 || meta?.version || "1";
    const updated = await client.buckets.writeText(
      parsed.bucketKey,
      parsed.entryId,
      input.content,
      version,
    );
    bucketEntryMap.set(input.path, updated);
    const row = bucketEntryToLocalRow(parsed.bucketKey, updated, true);
    return {
      path: input.path,
      sizeBytes: Number(updated.size ?? 0) || 0,
      modifiedAt: updated.updatedAt,
      sha256: updated.version,
      entry: row,
    };
  }
  return client.storageAdmin.localWriteContent(input);
}

async function createPreviewMediaTicket(path: string, sudo: boolean) {
  const parsed = parseBucketPath(path);
  if (parsed?.entryId) {
    const ticket = await client.buckets.createMediaTicket(parsed.bucketKey, parsed.entryId);
    return {
      url: ticket.url,
      mediaKind: detectBucketMediaKind(ticket.contentType, ticket.name),
      contentType: ticket.contentType ?? "application/octet-stream",
      sizeBytes: Number(ticket.size ?? 0) || 0,
      name: ticket.name,
      expiresAt: ticket.expiresAtUtc,
    };
  }
  return client.storageAdmin.localCreateMediaTicket(path, sudo);
}

function requestPreviewElevation(reason: string) {
  return client.sudo.requestElevation(reason);
}

async function onPreviewSaved(): Promise<void> {
  await reloadView(false);
  await loadIndexStatus();
}

// Streaming Download (Single File, Directory, or Multi-Selection ZIP Stream)
async function handleDownloadPaths(paths: string[]): Promise<void> {
  closeContextMenu();
  if (!paths.length || downloadBusy.value) return;
  downloadBusy.value = true;
  try {
    if (isBucketPath(paths[0])) {
      const parsed = paths
        .map((item) => parseBucketPath(item))
        .filter((item): item is { bucketKey: string; entryId: string } => Boolean(item?.entryId));
      if (!parsed.length) return;
      await client.buckets.download(
        parsed[0]!.bucketKey,
        parsed.map((item) => item.entryId),
      );
      return;
    }
    await client.storageAdmin.localDownload([...paths]);
  } catch (error) {
    notify(errorMessage(error, "启动下载失败"), "error");
  } finally {
    downloadBusy.value = false;
  }
}

async function shareBucketFile(entry: DesktopLocalFileEntry): Promise<void> {
  closeContextMenu();
  const parsed = parseBucketPath(entry.path);
  if (!parsed?.entryId) return;
  try {
    const link = await client.buckets.createShareLink(parsed.bucketKey, parsed.entryId);
    await copyTextToClipboard(link.url);
    notify(operationMessage("copied", link.fileName));
  } catch (error) {
    notify(errorMessage(error, "生成分享链接失败"), "error");
  }
}

// Online Archive Browse, Compress & Extract
function loadArchiveEntries(path: string) {
  return client.storageAdmin.localArchiveEntries(path);
}

function openArchiveBrowser(entry: DesktopLocalFileEntry): void {
  closeContextMenu();
  archiveBrowserTarget.value = entry;
  archiveBrowserOpen.value = true;
}

function openCompressModal(entries: DesktopLocalFileEntry[]): void {
  closeContextMenu();
  if (sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  if (!entries.length) return;
  compressSources.value = [...entries];
  compressModalOpen.value = true;
}

function openExtractModal(entry: DesktopLocalFileEntry): void {
  closeContextMenu();
  if (sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  archiveBrowserOpen.value = false;
  extractTarget.value = entry;
  extractModalOpen.value = true;
}

function trackArchiveJobLifecycle(job: DesktopLocalArchiveJob): void {
  void transfers
    .archive(job)
    .catch((error) => notify(errorMessage(error, "归档任务失败"), "error"));
}

async function submitCompress(payload: {
  sourcePaths: string[];
  targetPath: string;
  format: DesktopLocalArchiveFormat;
  overwrite: boolean;
}): Promise<void> {
  if (compressBusy.value) return;
  compressBusy.value = true;
  try {
    const job = await client.storageAdmin.localCompress(payload);
    compressModalOpen.value = false;
    notify(operationMessage("compress"));
    trackArchiveJobLifecycle(job);
  } catch (error) {
    notify(errorMessage(error, "启动在线压缩失败"), "error");
  } finally {
    compressBusy.value = false;
  }
}

async function submitExtract(payload: {
  archivePath: string;
  targetDirectory: string;
  conflictPolicy: DesktopLocalArchiveConflictPolicy;
}): Promise<void> {
  if (extractBusy.value) return;
  extractBusy.value = true;
  try {
    const job = await client.storageAdmin.localExtract(payload);
    extractModalOpen.value = false;
    notify(operationMessage("extract"));
    trackArchiveJobLifecycle(job);
  } catch (error) {
    notify(errorMessage(error, "启动在线解压失败"), "error");
  } finally {
    extractBusy.value = false;
  }
}

// Chunked Resumable Upload Queue (Files, webkitdirectory Folders & Drag-and-Drop)
function triggerFileUploadPicker(): void {
  if (!isBucketView.value && sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  if (!fileUploadInputRef.value) return;
  fileUploadInputRef.value.value = "";
  fileUploadInputRef.value.click();
}

function triggerFolderUploadPicker(): void {
  if (!isBucketView.value && sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  if (!folderUploadInputRef.value) return;
  folderUploadInputRef.value.value = "";
  folderUploadInputRef.value.click();
}

async function uploadBucketCandidates(
  bucketKey: string,
  parentId: string | null,
  candidates: UploadFileCandidate[],
): Promise<void> {
  let succeeded = 0;
  for (const candidate of candidates) {
    try {
      await client.buckets.upload({
        bucketKey,
        parentId,
        file: candidate.file,
        name: candidate.file.name,
        relativePath: candidate.relativePath.includes("/") ? candidate.relativePath : null,
      });
      succeeded += 1;
    } catch (error) {
      notify(errorMessage(error, `上传 ${candidate.file.name} 失败`), "error");
    }
  }
  if (succeeded > 0) {
    notify(operationMessage("uploaded", succeeded));
    await reloadView(false);
  }
}

function enqueueUploadCandidates(candidates: UploadFileCandidate[]): void {
  if (!candidates.length) return;
  const bucketTarget = parseBucketPath(currentPath.value);
  if (bucketTarget) {
    if (!currentBucketAccess.value?.canWrite) {
      notify(operationMessage("writeDenied"), "error");
      return;
    }
    void uploadBucketCandidates(bucketTarget.bucketKey, bucketTarget.entryId, candidates);
    return;
  }
  if (sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  if (!perms.create || !canWriteCurrentDir.value || !currentPath.value) {
    notify(operationMessage("cannotUpload"), "error");
    return;
  }

  transfers.upload({ directory: currentPath.value, candidates });
}

function onFileInputChanged(event: Event): void {
  const input = event.target as HTMLInputElement;
  if (!input.files?.length) return;
  try {
    const candidates = extractUploadCandidatesFromFiles(input.files);
    enqueueUploadCandidates(candidates);
  } catch (error) {
    notify(errorMessage(error, "解析待上传文件失败"), "error");
  } finally {
    input.value = "";
  }
}

function onFolderInputChanged(event: Event): void {
  const input = event.target as HTMLInputElement;
  if (!input.files?.length) return;
  try {
    const candidates = extractUploadCandidatesFromFiles(input.files);
    enqueueUploadCandidates(candidates);
  } catch (error) {
    notify(errorMessage(error, "解析待上传文件夹结构失败"), "error");
  } finally {
    input.value = "";
  }
}

function hasDraggedFiles(event: DragEvent): boolean {
  const types = event.dataTransfer?.types;
  return Boolean(types && Array.from(types).includes("Files"));
}

function onContentDragEnter(event: DragEvent): void {
  if (isMountsPanel.value || !hasDraggedFiles(event)) return;
  dragDepth.value += 1;
}

function onContentDragOver(event: DragEvent): void {
  if (isMountsPanel.value || !hasDraggedFiles(event)) return;
  if (event.dataTransfer) {
    const blocked = isBucketView.value
      ? !currentBucketAccess.value?.canWrite
      : sudoMode.value || !perms.create;
    event.dataTransfer.dropEffect = blocked ? "none" : "copy";
  }
}

function onContentDragLeave(event: DragEvent): void {
  if (isMountsPanel.value || !hasDraggedFiles(event)) return;
  dragDepth.value = Math.max(0, dragDepth.value - 1);
}

async function onContentDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0;
  if (isMountsPanel.value || !hasDraggedFiles(event)) return;
  if (!isBucketView.value && sudoMode.value) {
    notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    return;
  }
  if (!canCreateInView.value || !canWriteCurrentDir.value || isSearchingIndex.value) {
    notify(operationMessage("dropDisabled"), "error");
    return;
  }
  try {
    const candidates = await extractUploadCandidatesFromDataTransfer(event.dataTransfer);
    enqueueUploadCandidates(candidates);
  } catch (error) {
    notify(errorMessage(error, "读取拖拽上传文件或目录失败"), "error");
  }
}

async function applyHighlightedEntrySelection(
  targetPath: string | null,
  targetName: string | null,
): Promise<void> {
  if (!targetPath && !targetName) return;
  await nextTick();
  const matched = rows.value.find(
    (item) => item.path === targetPath || (Boolean(targetName) && item.name === targetName),
  );
  const resolvedPath = matched?.path ?? targetPath;
  if (!resolvedPath) return;
  select([resolvedPath]);
  if (matched && gridApi.grid) {
    await gridApi.grid.clearCheckboxRow?.();
    await gridApi.grid.setCheckboxRow?.(matched, true);
    await gridApi.grid.scrollToRow?.(matched);
  }
}

async function handleRevealPathIntent(rawPath: string): Promise<void> {
  if (!ready.value) {
    pendingRevealPath = rawPath;
    return;
  }
  const expanded = expandHomeAlias(rawPath, homePath.value);
  const cleanTarget = normalizePosixPath(expanded);
  if (!cleanTarget) return;

  if (!sudoMode.value && homePath.value && !isWithinHome(cleanTarget, homePath.value)) {
    if (!allowSudo.value) {
      notify(OUTSIDE_HOME_FORBIDDEN_NOTICE, "error");
      return;
    }
  }

  try {
    const resolved = await resolveRevealPathNavigation({
      rawPath: cleanTarget,
      homePath: homePath.value,
      inspectEntry: async (candidatePath) => {
        const props = await withSudoRetry(`读取目标路径信息 ${candidatePath}`, (sudo) =>
          client.storageAdmin.localProperties(candidatePath, sudo),
        );
        return props.entry;
      },
      readDirectory: (dirPath, opts) =>
        withSudoRetry(`读取目录 ${dirPath}`, (sudo) =>
          client.storageAdmin.localEntries({
            path: dirPath,
            showHidden: showHidden.value || opts.ensureHidden,
            search: opts.search,
            sortBy: "name",
            sortOrder: "asc",
            page: 1,
            pageSize: pageSize.value,
            sudo,
          }),
        ),
    });
    if (!resolved) return;

    closeContextMenu();
    previewOpen.value = false;
    editingPath.value = false;

    if (currentPath.value && currentPath.value !== resolved.revealedDirectoryPath) {
      historyBack.value = [...historyBack.value.slice(-30), currentPath.value];
      historyForward.value = [];
    }

    if (resolved.enabledHidden && !showHidden.value) {
      showHidden.value = true;
    }

    activePanel.value = "files";
    searchMode.value = "dir";
    searchQuery.value = resolved.appliedSearchFilter;
    currentPath.value = resolved.revealedDirectoryPath;
    pathDraft.value = resolved.revealedDirectoryPath;
    prefetchedDirectoryList = resolved.directoryList;

    await reloadView(true);
    await applyHighlightedEntrySelection(resolved.highlightedPath, resolved.highlightedName);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, `无法定位路径 ${cleanTarget}`), "error");
    }
  }
}

async function reviewCompleted() {
  review.value = undefined;
  clearSelection();
  trashRevision.value++;
  clearTreeCache();
  await reloadView(false);
  notify(operationMessage("originalsSubmitted"));
}

function handleIncomingWindowParams(params?: DesktopOpenParams | null): void {
  if (params?.intent === "review-files") {
    if (!params.payload) return;
    const selection = parseReview(params.payload);
    if (!selection || hasOpenModal() || sudoMode.value) {
      notify(operationMessage("originalsUnavailable"), "error");
      return;
    }
    if (selection.action === "restore") trashOpen.value = true;
    else review.value = selection;
    return;
  }
  if (params?.retryTask === true && typeof params.taskId === "string") {
    if (sudoMode.value) notify(SUDO_BULK_UNSUPPORTED_TITLE, "error");
    else if (!perms.create || !transfers.retry(params.taskId))
      notify(operationMessage("reselect"), "error");
    return;
  }
  const reveal = parseLocalFilesRevealIntent(params);
  if (reveal) {
    void handleRevealPathIntent(reveal.path);
  }
}

// Directory & File Actions
function openCreateFolder(): void {
  newFolderName.value = "";
  createOpen.value = true;
}

async function submitCreateFolder(): Promise<void> {
  if (!client || !newFolderName.value.trim()) return;
  const folderName = newFolderName.value.trim();
  busy.value = true;
  try {
    const bucketTarget = parseBucketPath(currentPath.value);
    if (bucketTarget) {
      await client.buckets.createFolder(bucketTarget.bucketKey, bucketTarget.entryId, folderName);
      createOpen.value = false;
      notify(operationMessage("directoryCreated"));
      await reloadView(false);
      return;
    }
    await withSudoRetry(`在 ${currentPath.value} 新建文件夹 ${folderName}`, (sudo) =>
      client.storageAdmin.localCreateDirectory(currentPath.value, folderName, sudo),
    );
    createOpen.value = false;
    notify(operationMessage("folderCreated"));
    await reloadView(false);
    await loadIndexStatus();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "创建文件夹失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

function openRename(entry: DesktopLocalFileEntry): void {
  closeContextMenu();
  renameTarget.value = entry;
  renameDraft.value = entry.name;
  renameOpen.value = true;
}

async function submitRename(): Promise<void> {
  if (!client || !renameTarget.value || !renameDraft.value.trim()) return;
  const target = renameTarget.value;
  const nextName = renameDraft.value.trim();
  busy.value = true;
  try {
    const parsed = parseBucketPath(target.path);
    if (parsed?.entryId) {
      const meta = bucketEntryMap.get(target.path);
      await client.buckets.rename(parsed.bucketKey, parsed.entryId, nextName, meta?.version ?? "1");
      renameOpen.value = false;
      notify(operationMessage("renamed"));
      await reloadView(false);
      return;
    }
    await withSudoRetry(`重命名 ${target.name}`, (sudo) =>
      client.storageAdmin.localRename(target.path, nextName, sudo),
    );
    renameOpen.value = false;
    notify(operationMessage("renamed"));
    await reloadView(false);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "重命名失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

function openDelete(paths: string[]): void {
  closeContextMenu();
  if (!paths.length) return;
  permanentDelete.value = false;
  deleteTargets.value = [...paths];
  deleteOpen.value = true;
}

type TrashAction = "还原" | "永久删除" | "清空回收站";
function observeTrashJob(id: string, count: number, action: TrashAction) {
  trashOpen.value = false;
  notify(operationMessage("submitted") + action + " " + count + " 项，请在任务与下载查看进度");
  void observeFileJob(id, [], action);
}

async function observeFileJob(
  id: string,
  paths: string[],
  action: "删除" | TrashAction,
): Promise<void> {
  try {
    while (!disposed) {
      await new Promise((resolve) => setTimeout(resolve, 650));
      if (disposed) return;
      const job = await client.storageAdmin.localDeleteStatus(id);
      if (job.status === "queued" || job.status === "running") continue;
      if (!job.permanent || job.purgeMode) trashRevision.value++;
      if (job.status === "failed")
        notify(
          job.failedCount
            ? action + "失败 " + job.failedCount + " 项，请在任务与下载查看详情"
            : job.error || "索引更新失败",
          "error",
        );
      break;
    }
  } catch {
    if (!disposed) notify(operationMessage("checkJobs") + action + "结果", "error");
  } finally {
    for (const path of paths) deleting.delete(path);
    if (!disposed) {
      clearTreeCache();
      await reloadView(false);
      await loadIndexStatus();
    }
  }
}

async function submitDelete(): Promise<void> {
  if (!deleteOpen.value || busy.value || !deleteTargets.value.length) return;
  const paths = [...deleteTargets.value];
  if (isBucketPath(paths[0])) {
    const parsed = paths
      .map((item) => parseBucketPath(item))
      .filter((item): item is { bucketKey: string; entryId: string } => Boolean(item?.entryId));
    if (!parsed.length) return;
    busy.value = true;
    try {
      const res = await client.buckets.remove(
        parsed[0]!.bucketKey,
        parsed.map((item) => item.entryId),
        true,
      );
      deleteOpen.value = false;
      clearSelection();
      notify(operationMessage("deleted", res.deletedCount));
      await reloadView(false);
    } catch (error) {
      notify(errorMessage(error, "删除逻辑桶条目失败"), "error");
    } finally {
      busy.value = false;
    }
    return;
  }
  const permanent = permanentDelete.value;
  if (sudoMode.value && !permanent) return;
  busy.value = true;
  try {
    const job = permanent
      ? await withSudoRetry("永久删除 " + paths.length + " 项文件", (sudo) =>
          client.storageAdmin.localStartDelete(paths, true, sudo),
        )
      : await client.storageAdmin.localStartDelete(paths, false, false);
    deleteOpen.value = false;
    for (const path of paths) deleting.add(path);
    clearSelection();
    notify(operationMessage("jobSubmitted", job.total));
    void observeFileJob(job.id, paths, "删除");
  } catch (error) {
    if (!isUserCancelledError(error)) notify(errorMessage(error, "提交删除任务失败"), "error");
  } finally {
    busy.value = false;
  }
}

function stageClipboard(mode: "copy" | "move", paths: string[]): void {
  closeContextMenu();
  if (!paths.length) return;
  clipboard.value = { mode, paths: [...paths], entries: resolveSources(paths) };
}

function resolveSources(paths: string[]) {
  const byPath = new Map(rows.value.map((row) => [row.path, row]));
  return paths
    .map((path) => byPath.get(path))
    .filter((entry): entry is DesktopLocalFileEntry => Boolean(entry));
}

async function transferEntries(
  mode: "copy" | "move",
  sources: DesktopLocalFileEntry[],
  destination: string,
  conflictPolicy: "rename" | "overwrite" | "fail",
) {
  if (busy.value || !sources.length) return;
  busy.value = true;
  const label = mode === "copy" ? operationMessage("copy") : operationMessage("move");
  const sourcePaths = sources.map((entry) => entry.path);
  const clip = clipboard.value;
  destination = normalizePosixPath(destination);
  try {
    const occupied = new Set<string>();
    if (conflictPolicy === "rename") {
      const viewingDestination = currentPath.value === destination && !isSearchingIndex.value;
      if (viewingDestination) {
        for (const row of displayRows.value) occupied.add(row.name);
      }
      if (!viewingDestination || searchQuery.value || total.value > rows.value.length) {
        // A destination outside the current page may already contain a numbered copy.
        const listing = await client.storageAdmin
          .localEntries({
            path: destination,
            page: 1,
            pageSize: 200,
            showHidden: true,
            sudo: sudoMode.value,
            search:
              sources.length === 1
                ? sources[0]!.name.replace(/\.[^.]+$/, "") || undefined
                : undefined,
          })
          .catch(() => undefined);
        for (const row of listing?.items ?? []) occupied.add(row.name);
      }
      for (const source of sources)
        if (source.parentPath === destination) occupied.add(source.name);
    }
    const targets = planTargets(
      sources,
      destination,
      label,
      conflictPolicy === "rename" ? occupied : undefined,
    );
    const result = await transfers.track(
      `${label} ${sources.length === 1 ? sources[0]!.name : sources.length + " 项"}`,
      targets,
      (update) =>
        withSudoRetry(`${label}文件到 ${destination}`, async (sudo) => {
          const input = { sourcePaths, destinationDirectory: destination, conflictPolicy, sudo };
          const stop = observeTransfer(client.storageAdmin, sources, targets, sudo, update);
          try {
            return await (mode === "copy"
              ? client.storageAdmin.localCopy(input)
              : client.storageAdmin.localMove(input));
          } finally {
            stop();
          }
        }),
    );
    if (mode === "move" && sources === clip?.entries && clipboard.value === clip)
      clipboard.value = null;
    notify(operationMessage("affected", label, result.affectedCount));
  } catch (error) {
    if (!isUserCancelledError(error)) notify(errorMessage(error, `${label}失败`), "error");
  } finally {
    busy.value = false;
  }
}

async function observeCrossVolumeJob(jobId: string, label: string): Promise<void> {
  try {
    while (!disposed) {
      await new Promise((resolve) => setTimeout(resolve, 650));
      if (disposed) return;
      const job = await client.storageAdmin.transferJobStatus(jobId);
      if (job.status === "queued" || job.status === "running") continue;
      if (job.status === "completed") {
        notify(operationMessage("complete", label, job.completedFiles));
      } else if (job.status === "cancelled") {
        notify(operationMessage("cancelled", label), "error");
      } else {
        notify(job.errorMessage || operationMessage("jobFailed", label), "error");
      }
      await reloadView(false);
      break;
    }
  } catch (error) {
    if (!disposed) notify(errorMessage(error, `${label}状态查询失败`), "error");
  }
}

async function pasteClipboard(): Promise<void> {
  const clip = clipboard.value;
  if (!clip || !canPasteHere.value) return;
  const srcIsBucket = isBucketPath(clip.paths[0]);
  const dstBucket = parseBucketPath(currentPath.value);

  // Case 1: local -> bucket (server-side streaming transfer)
  if (!srcIsBucket && dstBucket) {
    busy.value = true;
    const label =
      clip.mode === "move" ? operationMessage("moveToBucket") : operationMessage("copyToBucket");
    try {
      const job = await client.storageAdmin.transferLocalToBucket({
        localPaths: clip.paths,
        targetBucketKey: dstBucket.bucketKey,
        targetParentId: dstBucket.entryId,
        moveSource: clip.mode === "move",
        sudo: sudoMode.value,
      });
      if (clip.mode === "move") clipboard.value = null;
      notify(operationMessage("direct", label));
      void observeCrossVolumeJob(job.jobId, label);
    } catch (error) {
      notify(errorMessage(error, `${label}失败`), "error");
    } finally {
      busy.value = false;
    }
    return;
  }

  // Case 2: bucket -> local (server-side streaming pull)
  if (srcIsBucket && !dstBucket) {
    const parsed = clip.paths
      .map((item) => parseBucketPath(item))
      .filter((item): item is { bucketKey: string; entryId: string } => Boolean(item?.entryId));
    if (!parsed.length) return;
    busy.value = true;
    const label =
      clip.mode === "move"
        ? operationMessage("moveFromBucket")
        : operationMessage("fetchFromBucket");
    try {
      const job = await client.storageAdmin.transferBucketToLocal({
        sourceBucketKey: parsed[0]!.bucketKey,
        entryIds: parsed.map((item) => item.entryId),
        targetLocalDirectory: currentPath.value,
        moveSource: clip.mode === "move",
        sudo: sudoMode.value,
      });
      if (clip.mode === "move") clipboard.value = null;
      notify(operationMessage("fetch", label));
      void observeCrossVolumeJob(job.jobId, label);
    } catch (error) {
      notify(errorMessage(error, `${label}失败`), "error");
    } finally {
      busy.value = false;
    }
    return;
  }

  // Case 3: bucket -> bucket
  if (srcIsBucket && dstBucket) {
    const parsed = clip.paths
      .map((item) => parseBucketPath(item))
      .filter((item): item is { bucketKey: string; entryId: string } => Boolean(item?.entryId));
    if (!parsed.length) return;
    const srcBucketKey = parsed[0]!.bucketKey;
    busy.value = true;
    try {
      if (clip.mode === "move") {
        if (srcBucketKey !== dstBucket.bucketKey) {
          notify(operationMessage("crossBucket"), "error");
          return;
        }
        await client.buckets.move(
          srcBucketKey,
          parsed.map((item) => item.entryId),
          dstBucket.entryId,
        );
        clipboard.value = null;
        notify(operationMessage("moved", parsed.length));
      } else {
        let copied = 0;
        for (const item of parsed) {
          const fullPath = formatBucketPath(item.bucketKey, item.entryId);
          const entry = clip.entries.find((row) => row.path === fullPath);
          if (entry?.entryKind === "directory") continue;
          const meta = bucketEntryMap.get(fullPath);
          const version =
            meta?.version ?? (await client.buckets.stat(item.bucketKey, item.entryId)).version;
          await client.buckets.copy({
            bucketKey: item.bucketKey,
            entryId: item.entryId,
            targetParentId: dstBucket.entryId,
            name: null,
            version,
            targetBucketKey: dstBucket.bucketKey,
          });
          copied += 1;
        }
        notify(
          copied > 0
            ? operationMessage("bucketCopiedFiles", copied)
            : operationMessage("bucketCopyFilesOnly"),
        );
      }
      await reloadView(false);
    } catch (error) {
      notify(errorMessage(error, "逻辑桶操作失败"), "error");
    } finally {
      busy.value = false;
    }
    return;
  }

  // Case 4: local -> local
  await transferEntries(clip.mode, clip.entries, currentPath.value, "rename");
}

function openDestination(mode: "copy" | "move", paths: string[]): void {
  closeContextMenu();
  if (!paths.length) return;
  destinationMode.value = mode;
  destinationSources.value = resolveSources(paths);
  destinationOpen.value = true;
}

async function submitDestination(payload: {
  destination: string;
  conflictPolicy: "rename" | "overwrite" | "fail";
}): Promise<void> {
  if (!client) return;
  if (!sudoMode.value && homePath.value && !isWithinHome(payload.destination, homePath.value)) {
    notify(allowSudo.value ? OUTSIDE_HOME_SUDO_NOTICE : OUTSIDE_HOME_FORBIDDEN_NOTICE, "error");
    return;
  }
  destinationOpen.value = false;
  await transferEntries(
    destinationMode.value,
    destinationSources.value,
    payload.destination,
    payload.conflictPolicy,
  );
}

async function openProperties(path: string): Promise<void> {
  closeContextMenu();
  if (!client) return;
  calculatedSize.value = undefined;
  const parsed = parseBucketPath(path);
  if (parsed?.entryId) {
    try {
      const detail = await client.buckets.stat(parsed.bucketKey, parsed.entryId);
      bucketEntryMap.set(path, detail);
      const row = bucketEntryToLocalRow(
        parsed.bucketKey,
        detail,
        Boolean(currentBucketAccess.value?.canWrite),
      );
      propertiesData.value = {
        entry: row,
        accessedAt: detail.updatedAt,
        blockedWriteReason: currentBucketAccess.value?.canWrite
          ? null
          : "当前账号对此逻辑桶没有写入权限",
        supportsUnixMode: false,
        directChildCount: 0,
      };
      propertiesOpen.value = true;
    } catch (error) {
      notify(errorMessage(error, "读取逻辑桶条目属性失败"), "error");
    }
    return;
  }
  try {
    propertiesData.value = await withSudoRetry(`读取文件属性 ${path}`, (sudo) =>
      client.storageAdmin.localProperties(path, sudo),
    );
    propertiesOpen.value = true;
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "读取属性失败"), "error");
    }
  }
}

async function calculateDirSize(path: string): Promise<void> {
  if (!client) return;
  sizeBusy.value = true;
  try {
    calculatedSize.value = await withSudoRetry(`统计目录大小 ${path}`, (sudo) =>
      client.storageAdmin.localCalculateSize(path, sudo),
    );
    notify(operationMessage("sizeSaved"));
    await reloadView(false);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "统计目录大小失败"), "error");
    }
  } finally {
    sizeBusy.value = false;
  }
}

async function savePermissions(payload: {
  path: string;
  unixMode: number;
  recursive: boolean;
}): Promise<void> {
  if (!client) return;
  busy.value = true;
  try {
    const res = await withSudoRetry(`修改文件 POSIX 权限 ${payload.path}`, (sudo) =>
      client.storageAdmin.localSetPermissions({ ...payload, sudo }),
    );
    propertiesOpen.value = false;
    notify(operationMessage("updated", res.updatedCount));
    await reloadView(false);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "设置权限失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

async function openIndexModal(): Promise<void> {
  indexModalOpen.value = true;
  await loadIndexStatus();
}

async function startIndexScan(payload: { rootPath: string; watchEnabled: boolean }): Promise<void> {
  if (!client) return;
  if (!sudoMode.value && homePath.value && !isWithinHome(payload.rootPath, homePath.value)) {
    notify(allowSudo.value ? OUTSIDE_HOME_SUDO_NOTICE : OUTSIDE_HOME_FORBIDDEN_NOTICE, "error");
    return;
  }
  busy.value = true;
  try {
    await (sudoMode.value
      ? withSudoRetry(`扫描索引目录 ${payload.rootPath}`, (sudo) =>
          client.storageAdmin.localScanIndex(payload.rootPath, payload.watchEnabled, sudo),
        )
      : client.storageAdmin.localScanIndex(payload.rootPath, payload.watchEnabled, false));
    notify(operationMessage("indexQueued"));
    await loadIndexStatus();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "启动扫描失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

async function saveIndexIgnoreRules(payload: {
  ignoreRules: string;
  respectGitignore: boolean;
  rescanRootPath?: string;
}): Promise<void> {
  if (!client) return;
  busy.value = true;
  try {
    const nextStatus = sudoMode.value
      ? await withSudoRetry("保存索引忽略规则", (sudo) =>
          client.storageAdmin.localUpdateIndexIgnoreRules({
            ignoreRules: payload.ignoreRules,
            respectGitignore: payload.respectGitignore,
            sudo,
          }),
        )
      : await client.storageAdmin.localUpdateIndexIgnoreRules({
          ignoreRules: payload.ignoreRules,
          respectGitignore: payload.respectGitignore,
          sudo: false,
        });
    indexStatus.value = nextStatus;
    notify(operationMessage("ignoreSaved"));
    if (payload.rescanRootPath) {
      await startIndexScan({ rootPath: payload.rescanRootPath, watchEnabled: true });
      await reloadView(false);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "保存索引忽略规则失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

async function removeIndexRoot(rootPath: string): Promise<void> {
  if (!client) return;
  busy.value = true;
  try {
    await (sudoMode.value
      ? withSudoRetry(`移除索引目录 ${rootPath}`, (sudo) =>
          client.storageAdmin.localRemoveIndexRoot(rootPath, sudo),
        )
      : client.storageAdmin.localRemoveIndexRoot(rootPath, false));
    notify(operationMessage("indexRemoved"));
    await loadIndexStatus();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "移除索引目录失败"), "error");
    }
  } finally {
    busy.value = false;
  }
}

function beginResize(event: PointerEvent): void {
  dragStartX = event.clientX;
  dragStartWidth = sidebarWidth.value;
  const move = (ev: PointerEvent) => {
    sidebarWidth.value = Math.min(440, Math.max(196, dragStartWidth + ev.clientX - dragStartX));
  };
  const up = () => {
    window.removeEventListener("pointermove", move);
    window.removeEventListener("pointerup", up);
  };
  window.addEventListener("pointermove", move);
  window.addEventListener("pointerup", up);
}

function hasOpenModal(): boolean {
  return (
    previewOpen.value ||
    propertiesOpen.value ||
    createOpen.value ||
    renameOpen.value ||
    deleteOpen.value ||
    trashOpen.value ||
    !!review.value ||
    settingsOpen.value ||
    destinationOpen.value ||
    indexModalOpen.value ||
    compressModalOpen.value ||
    extractModalOpen.value ||
    archiveBrowserOpen.value
  );
}

function onKeyDown(event: KeyboardEvent): void {
  const target = event.target as HTMLElement | null;
  if (target?.closest("[data-row-more-content]")) return;
  if (target?.closest("button") && event.key === "Enter") return;
  if (contextMenu.value && event.key !== "Escape") return;
  if (
    target &&
    (target.tagName === "INPUT" || target.tagName === "TEXTAREA" || target.isContentEditable)
  ) {
    return;
  }
  if (hasOpenModal()) {
    return;
  }
  if (inLibrary.value) {
    if (event.key === "Escape") void goBack();
    return;
  }
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "l") {
    event.preventDefault();
    startPathEdit();
    return;
  }
  if (isMountsPanel.value) {
    if (event.key === "Escape") {
      event.preventDefault();
      void backToFilesPanel();
    }
    return;
  }
  if (event.key === "Escape" && marquee.value) {
    event.preventDefault();
    cancelDrag();
    return;
  }
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "a") {
    event.preventDefault();
    select([...selectablePaths.value]);
    return;
  }
  if (event.key === "Enter" && selectedEntries.value.length === 1) {
    const selected = selectedEntries.value[0];
    if (selected) {
      event.preventDefault();
      if (selected.entryKind === "directory") {
        void navigate(selected.path);
      } else {
        openPreview(selected);
      }
    }
    return;
  }
  if (
    (event.ctrlKey || event.metaKey) &&
    event.key.toLowerCase() === "c" &&
    selectedPaths.value.length &&
    canCopyInView.value
  ) {
    event.preventDefault();
    stageClipboard("copy", selectedPaths.value);
    return;
  }
  if (
    (event.ctrlKey || event.metaKey) &&
    event.key.toLowerCase() === "x" &&
    selectedPaths.value.length &&
    canMoveSelection.value
  ) {
    event.preventDefault();
    stageClipboard("move", selectedPaths.value);
    return;
  }
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "v" && canPasteHere.value) {
    event.preventDefault();
    void pasteClipboard();
    return;
  }
  if (event.key === "F2" && selectedEntries.value.length === 1 && canEditInView.value) {
    event.preventDefault();
    const targetEntry = selectedEntries.value[0];
    if (targetEntry && canMutateEntry(targetEntry)) openRename(targetEntry);
    return;
  }
  if (event.key === "Delete" && canMutateSelection.value && canDeleteInView.value) {
    event.preventDefault();
    openDelete(selectedPaths.value);
    return;
  }
  if (event.key === "Escape") {
    if (contextMenu.value) {
      closeContextMenu();
    } else if (selectedPaths.value.length > 0) {
      clearSelection();
    }
  }
}

onMounted(async () => {
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("click", closeContextMenu);
  window.addEventListener("resize", closeContextMenu);
  stopWindowOpened = client.onWindowOpened((params) => {
    invalidateFileHandlersCache();
    handleIncomingWindowParams(params);
  });
  stopVisibility = client.on("visibility", (event) => {
    if (event && typeof event === "object" && "visible" in event && event.visible === true) {
      invalidateFileHandlersCache();
      void refreshLibraries();
      libraryView.value?.refresh();
    }
  });
  stopNavigation = client.navigation.onNavigate(({ direction }) => {
    if (hasOpenModal()) return;
    if (isMountsPanel.value) {
      if (direction === "back") void backToFilesPanel();
      return;
    }
    if (direction === "back") void goBack();
    else void goForward();
  });
  const stopInitLoading = workspaceLoading.start(operationMessage("loadingWorkspace"));
  try {
    const context = await client.ready();
    theme.initialize(context);
    void client.storage
      .get<boolean>("sidebar-collapsed:v1")
      .then((saved) => {
        if (typeof saved?.value === "boolean") {
          sidebarCollapsed.value = saved.value;
        }
      })
      .catch(() => undefined);
    void refreshLibraries();
    libraryTimer = window.setInterval(() => {
      if (!document.hidden) void refreshLibraries();
    }, 15000);
    const initialReveal = parseLocalFilesRevealIntent(context.params);
    const needsContext = Boolean(
      pendingRevealPath ||
      initialReveal?.path ||
      context.params?.retryTask ||
      context.params?.intent === "review-files",
    );
    const access = Promise.all([refreshPermissions(), refreshSudoStatus()])
      .then(() => loadBuckets())
      .catch((error) => {
        notify(errorMessage(error, "读取文件操作权限失败"), "error");
      });
    const placesReady = loadPlacesAndTree(!needsContext).catch((error) => {
      notify(errorMessage(error, "读取位置与挂载失败"), "error");
    });
    if (needsContext) await Promise.all([access, placesReady]);
    ready.value = true;
    if (context.params?.retryTask || context.params?.intent === "review-files")
      handleIncomingWindowParams(context.params);
    if (!needsContext && !review.value && !hasOpenModal()) {
      void client.appBackend
        .request({ method: "GET", path: "/library-recovery" })
        .then((reply) => {
          if (reply.status !== 200 || sudoMode.value || hasOpenModal()) return;
          const pending = parseRecovery(JSON.parse(reply.bodyText));
          if (pending) review.value = pending;
        })
        .catch(() => notify(operationMessage("originalsUnavailable"), "error"));
    }
    const targetToReveal = pendingRevealPath ?? initialReveal?.path ?? null;
    pendingRevealPath = null;
    if (targetToReveal) {
      await handleRevealPathIntent(targetToReveal);
    } else {
      await reloadView(true);
    }
    void loadIndexStatus();
  } catch (error) {
    notify(errorMessage(error, "连接工作台失败"), "error");
  } finally {
    stopInitLoading();
  }
});

onBeforeUnmount(() => {
  disposed = true;
  workspaceLoading.reset();
  window.clearInterval(libraryTimer);
  directoryRevision++;
  stopCancellation();
  transfers.dispose();
  window.removeEventListener("resize", closeContextMenu);
  stopWindowOpened?.();
  stopVisibility?.();
  stopNavigation?.();
  window.removeEventListener("keydown", onKeyDown);
  window.removeEventListener("click", closeContextMenu);
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  theme.stop();
});
</script>

<template>
  <main class="local-files-app">
    <input
      ref="fileUploadInputRef"
      type="file"
      multiple
      class="lf-hidden-file-input"
      tabindex="-1"
      aria-hidden="true"
      data-testid="local-file-upload-files-input"
      @change="onFileInputChanged"
    />
    <input
      ref="folderUploadInputRef"
      type="file"
      webkitdirectory
      directory
      multiple
      class="lf-hidden-file-input"
      tabindex="-1"
      aria-hidden="true"
      data-testid="local-file-upload-folder-input"
      @change="onFolderInputChanged"
    />

    <!-- Row 1: Navigation + Address/Breadcrumb + Search + View/Hidden/Sudo Controls -->
    <header v-show="!inLibrary" class="local-files-toolbar" :class="{ 'sudo-active': sudoMode }">
      <div class="lf-nav-buttons">
        <button
          type="button"
          class="lf-icon-btn"
          aria-label="后退"
          :disabled="!historyBack.length"
          @click="goBack"
        >
          <ArrowLeft :size="16" />
        </button>
        <button
          type="button"
          class="lf-icon-btn"
          aria-label="前进"
          :disabled="!historyForward.length"
          @click="goForward"
        >
          <ArrowRight :size="16" />
        </button>
        <button
          type="button"
          class="lf-icon-btn"
          aria-label="上一级"
          :disabled="!parentPath"
          @click="goUp"
        >
          <ArrowUp :size="16" />
        </button>
      </div>

      <div class="lf-path-bar" @click="startPathEdit" @contextmenu="openDirectoryMenu">
        <form
          v-if="editingPath"
          style="display: flex; flex: 1; min-width: 0"
          @submit.prevent="submitPathEdit"
        >
          <input
            ref="pathInputRef"
            v-model="pathDraft"
            class="lf-path-input"
            aria-label="输入绝对路径"
            :placeholder="sudoMode ? '/path/to/directory' : `${homePath || '/home/user'}/...`"
            data-testid="local-file-path-input"
            @blur="cancelPathEdit"
            @keydown.escape.stop.prevent="cancelPathEdit"
            @click.stop
          />
        </form>
        <div v-else class="lf-breadcrumbs">
          <template v-for="(crumb, idx) in breadcrumbs" :key="crumb.path">
            <ChevronRight v-if="idx > 0" :size="12" class="lf-crumb-sep" />
            <button
              type="button"
              class="lf-crumb"
              :class="{ current: idx === breadcrumbs.length - 1 }"
              :aria-description="crumb.path"
              @click.stop="navigate(crumb.path)"
            >
              {{ crumb.name }}
            </button>
          </template>
        </div>
        <button
          type="button"
          class="lf-icon-btn"
          style="width: 24px; height: 24px"
          aria-label="编辑路径"
          data-testid="local-file-edit-path"
          @click.stop="startPathEdit"
        >
          <Edit3 :size="14" />
        </button>
      </div>

      <form class="lf-search-form" role="search" @submit.prevent="submitSearchForm">
        <Search :size="14" aria-hidden="true" />
        <input
          v-model="searchQuery"
          type="search"
          :placeholder="searchMode === 'index' ? 'SQLite 全索引检索…' : '筛选当前目录…'"
          aria-label="搜索 MistyBerry File"
          data-testid="local-file-search"
        />
        <button
          v-if="!isBucketView"
          type="button"
          class="lf-search-scope"
          :class="{ indexed: searchMode === 'index' }"
          :aria-description="
            searchMode === 'index' ? '切换为当前目录筛选' : '切换为 SQLite 全索引检索'
          "
          @click="toggleSearchScope"
        >
          {{ searchMode === "index" ? "索引" : "目录" }}
        </button>
      </form>

      <div class="lf-toolbar-actions">
        <!-- Toolbar Sudo Elevation Mode Toggle Pill -->
        <template v-if="allowSudo">
          <div v-if="sudoMode" class="lf-sudo-pill active" data-testid="local-file-sudo-active">
            <span class="lf-sudo-pill-label lf-num">
              <ShieldCheck :size="14" />
              Sudo 提权模式 {{ sudoCountdownLabel }}
            </span>
            <button
              type="button"
              class="lf-sudo-exit-btn"
              :disabled="sudoBusy"
              data-testid="local-file-sudo-exit"
              @click="exitSudoMode"
            >
              退出 Sudo
            </button>
          </div>
          <button
            v-else
            type="button"
            class="lf-btn lf-sudo-toggle-btn"
            :disabled="sudoBusy"
            aria-description="开启 Sudo 管理员模式以浏览与编辑受保护系统目录"
            data-testid="local-file-sudo-enable"
            @click="enableSudoMode"
          >
            <Shield :size="14" />
            Sudo 管理员模式
          </button>
        </template>

        <button
          type="button"
          class="lf-btn lf-mounts-toggle-btn"
          :class="{ active: isMountsPanel }"
          aria-label="磁盘与挂载"
          :aria-pressed="isMountsPanel"
          data-testid="local-file-mounts-toggle"
          @click="toggleMountsPanel"
        >
          <HardDrive :size="14" />
          <span>磁盘与挂载</span>
          <span v-if="mounts.length" class="lf-mounts-badge lf-num">{{ mounts.length }}</span>
        </button>

        <button
          type="button"
          class="lf-icon-btn"
          :class="{ active: showHidden }"
          aria-label="显示隐藏文件"
          @click="toggleHidden"
        >
          <Eye v-if="showHidden" :size="16" />
          <EyeOff v-else :size="16" />
        </button>
        <button
          type="button"
          class="lf-icon-btn"
          :class="{ active: !isMountsPanel && viewMode === 'list' }"
          aria-label="列表视图"
          @click="selectFileViewMode('list')"
        >
          <List :size="16" />
        </button>
        <button
          type="button"
          class="lf-icon-btn"
          :class="{ active: !isMountsPanel && viewMode === 'grid' }"
          aria-label="图标网格视图"
          @click="selectFileViewMode('grid')"
        >
          <LayoutGrid :size="16" />
        </button>
        <button type="button" class="lf-icon-btn" aria-label="刷新" @click="refreshActiveView">
          <RefreshCw :size="16" />
        </button>
      </div>
    </header>

    <!-- Row 2: Permanent Fixed-Height (40px) Win11 Fluent Command Bar (Zero CLS) -->
    <div
      v-show="!inLibrary"
      class="lf-command-bar"
      data-testid="local-file-command-bar"
      @contextmenu.self="openDirectoryMenu"
    >
      <div v-if="!isMountsPanel" class="lf-command-actions" role="group" aria-label="文件操作">
        <template v-if="!selectedEntries.length">
          <template v-if="canCreateInView && !isSearchingIndex">
            <button
              type="button"
              class="lf-btn lf-cmd-btn primary"
              :disabled="!canWriteCurrentDir"
              data-testid="local-file-mkdir"
              @click="openCreateFolder"
            >
              <FolderPlus :size="14" />新建文件夹
            </button>
            <button
              type="button"
              class="lf-btn lf-cmd-btn"
              :disabled="!canWriteCurrentDir || sudoUploadFileGuard.disabled"
              :aria-description="
                sudoUploadFileGuard.disabled ? sudoUploadFileGuard.title : '上传文件或文件夹'
              "
              :aria-expanded="contextMenu?.kind === 'upload'"
              @click.stop="toggleCommandMenu('upload', $event)"
            >
              <Upload :size="14" />上传<ChevronDown :size="14" />
            </button>
          </template>
          <button
            v-if="!isBucketView && perms.delete"
            type="button"
            class="lf-btn lf-cmd-btn"
            @click="trashOpen = true"
          >
            <Trash :size="14" />回收站
          </button>
        </template>
        <template v-else>
          <button
            v-if="singleEntry && (singleEntry.entryKind === 'directory' || canDownloadInView)"
            type="button"
            class="lf-btn lf-cmd-btn"
            data-testid="local-file-toolbar-preview"
            @click="openPrimary(singleEntry)"
          >
            <FolderOpen v-if="singleEntry.entryKind === 'directory'" :size="14" />
            <FileArchive v-else-if="singleArchive" :size="14" />
            <FileCode2 v-else :size="14" />
            {{ primaryLabel }}
          </button>
          <button
            v-if="canDownloadInView"
            type="button"
            class="lf-btn lf-cmd-btn"
            :disabled="downloadBusy"
            data-testid="local-file-toolbar-download"
            @click="handleDownloadPaths(selectedPaths)"
          >
            <Download :size="14" />{{ downloadLabel }}
          </button>
          <span
            v-if="canCopyInView || canMoveSelection"
            class="lf-cmd-divider"
            aria-hidden="true"
          />
          <button
            v-if="canCopyInView"
            type="button"
            class="lf-btn lf-cmd-btn lf-compact-command"
            aria-label="复制"
            @click="stageClipboard('copy', selectedPaths)"
          >
            <Copy :size="14" /><span>复制</span>
          </button>
          <button
            v-if="canMoveSelection"
            type="button"
            class="lf-btn lf-cmd-btn lf-compact-command"
            aria-label="剪切"
            @click="stageClipboard('move', selectedPaths)"
          >
            <Scissors :size="14" /><span>剪切</span>
          </button>
          <button
            v-if="canDeleteInView && canMutateSelection"
            type="button"
            class="lf-btn lf-cmd-btn lf-compact-command danger"
            aria-label="删除"
            @click="openDelete(selectedPaths)"
          >
            <Trash2 :size="14" /><span>删除</span>
          </button>
          <button
            v-if="hasMoreCommands"
            type="button"
            class="lf-btn lf-cmd-btn"
            :aria-expanded="contextMenu?.kind === 'more'"
            @click.stop="toggleCommandMenu('more', $event)"
          >
            更多<ChevronDown :size="14" />
          </button>
        </template>
        <div v-if="clipboard && !isSearchingIndex" class="lf-cmd-paste-group">
          <button
            type="button"
            class="lf-btn lf-cmd-btn lf-num"
            :disabled="!canPasteHere || busy"
            :aria-description="
              clipboard.mode === 'copy' ? '复制到当前目录 (Ctrl+V)' : '移动到当前目录 (Ctrl+V)'
            "
            @click="pasteClipboard"
          >
            <ClipboardPaste :size="14" /><span aria-live="polite">{{ pasteCommandLabel }}</span>
          </button>
          <button
            type="button"
            class="lf-cmd-clear-btn"
            aria-label="清空剪贴板"
            data-testid="local-file-clear-clipboard"
            @click="clipboard = null"
          >
            <X :size="14" />
          </button>
        </div>
      </div>

      <div class="lf-command-status">
        <template v-if="commandBarStatus.kind === 'mounts'">
          <span class="lf-cmd-pill info lf-num">
            <HardDrive :size="14" />
            <span class="lf-cmd-pill-text">{{ commandBarStatus.label }}</span>
          </span>
          <button type="button" class="lf-cmd-link-btn" @click="backToFilesPanel">返回目录</button>
        </template>

        <template v-else-if="commandBarStatus.kind === 'index-search' && !selectedEntries.length">
          <span class="lf-cmd-pill info">
            <Database :size="14" />
            <span class="lf-cmd-pill-text">{{ commandBarStatus.label }}</span>
          </span>
          <button type="button" class="lf-cmd-link-btn" @click="exitIndexSearch">返回目录</button>
        </template>

        <template v-else-if="selectedEntries.length">
          <span class="lf-cmd-pill selection lf-num">已选中 {{ selectedEntries.length }} 项</span>
          <button
            type="button"
            class="lf-cmd-link-btn"
            data-testid="local-file-clear-selection"
            @click="clearSelection"
          >
            取消选择
          </button>
        </template>

        <template v-else-if="isBucketView && currentBucketAccess">
          <span class="lf-cmd-pill info" data-testid="local-file-bucket-acl-pill">
            <Cloud :size="14" />
            <span class="lf-cmd-pill-text">
              逻辑桶 · {{ bucketAccessBadge(currentBucketAccess) }}
              <template v-if="currentBucketAccess.writeOnlyDropBox">（仅可见本人上传）</template>
            </span>
          </span>
        </template>

        <template v-else-if="commandBarStatus.kind === 'sudo'">
          <span class="lf-cmd-pill sudo lf-num">
            <ShieldCheck :size="14" />
            <span>{{ commandBarStatus.label }}</span>
          </span>
        </template>

        <template v-else-if="commandBarStatus.kind === 'readonly'">
          <span class="lf-cmd-pill muted">
            <Shield :size="14" />
            <span>{{ commandBarStatus.label }}</span>
          </span>
        </template>

        <template v-else>
          <span class="lf-cmd-pill home">
            <Home :size="14" />
            <span class="lf-cmd-pill-text">{{ commandBarStatus.label }}</span>
          </span>
        </template>
      </div>
    </div>

    <!-- Row 3: Sidebar + Zero-Shift File Content Workspace -->
    <div class="lf-workspace">
      <LocalFileSidebar
        :width="sidebarWidth"
        :collapsed="sidebarCollapsed"
        :home-path="homePath"
        :libraries="libraries"
        :tree-roots="treeRoots"
        :tree-children="treeChildren"
        :expanded="expandedPaths"
        :loading-paths="loadingTreePaths"
        :active-path="navigationLocation"
        :mounts-view-active="isMountsPanel"
        :sudo-mode="sudoMode"
        :index-status="indexStatus"
        :can-use-buckets="perms.bucketFileRead"
        :mounted-buckets="mountedBuckets"
        :can-use-trash="!isBucketView && perms.delete"
        @navigate="navigate"
        @toggle-tree="toggleTreeNode"
        @open-index="openIndexModal"
        @manage-buckets="activePanel = 'mounts'"
        @open-mounts="toggleMountsPanel"
        @open-trash="trashOpen = true"
        @toggle-collapse="toggleSidebarCollapse"
      />
      <div v-if="!sidebarCollapsed" class="lf-splitter" @pointerdown="beginResize" />

      <section class="lf-main">
        <div class="lf-content">
          <AppLoadingOverlay
            :visible="workspaceLoading.visible.value"
            :text="workspaceLoading.text.value"
          />
          <AppPageTransition :page-key="activePanelKey" direction="vertical">
            <FileLibrary
              v-if="inLibrary && selectedLibrary"
              :key="selectedLibrary.key"
              ref="libraryView"
              :library="selectedLibrary"
              :backend="client.appBackend"
              :back="historyBack.length > 0"
              :forward="historyForward.length > 0"
              @go-back="goBack"
              @go-forward="goForward"
              @open="openPreview"
              @locate="navigate"
            />
            <div
              v-else
              class="lf-drop-stage"
              @pointerdown.capture="!isMountsPanel && startDrag($event)"
              @click.capture="guardClick"
              @contextmenu="openWorkspaceMenu"
              :class="{ 'drop-active': isDropActive }"
              @dragenter.prevent="onContentDragEnter"
              @dragover.prevent="onContentDragOver"
              @dragleave="onContentDragLeave"
              @drop.prevent="onContentDrop"
            >
              <div v-if="marquee" class="lf-marquee" :style="marquee" aria-hidden="true" />
              <div v-if="isDropActive" class="lf-drop-overlay" role="status">
                <div class="lf-drop-overlay-card">
                  <Upload :size="24" />
                  <strong>
                    {{
                      sudoMode
                        ? SUDO_BULK_UNSUPPORTED_TITLE
                        : "释放鼠标以分片断点上传文件或文件夹到当前目录"
                    }}
                  </strong>
                  <span v-if="!sudoMode" class="lf-mono lf-muted">{{ currentPath }}</span>
                </div>
              </div>
              <LocalFileMountsView
                v-if="isMountsPanel"
                :mounts="mounts"
                :buckets="availableBuckets"
                :mounted-bucket-keys="mountedBucketKeys"
                :can-use-buckets="perms.bucketFileRead"
                :current-path="currentPath"
                :home-path="homePath"
                :host-name="hostName"
                :operating-system="operatingSystem"
                :sudo-mode="sudoMode"
                :allow-sudo="allowSudo"
                :sudo-busy="sudoBusy"
                :refreshing="mountsRefreshing"
                @select-mount="navigate"
                @select-bucket="selectBucketMount"
                @toggle-bucket-mount="toggleBucketMount"
                @refresh="refreshActiveView"
                @back-to-files="backToFilesPanel"
                @enable-sudo="enableSudoMode"
              />

              <FileGrid v-else-if="viewMode === 'list'">
                <template #name="{ row }">
                  <div
                    class="lf-entry-cell"
                    :data-file-path="'progress' in row ? undefined : row.path"
                    @contextmenu.stop="openContextMenu(row, $event)"
                  >
                    <span
                      class="lf-icon-badge"
                      :style="{ '--lf-icon-accent': entryVisual(row).colorVar }"
                    >
                      <component :is="entryVisual(row).icon" :size="14" />
                    </span>
                    <span class="lf-entry-name">{{ row.name }}</span>
                    <progress
                      v-if="'progress' in row"
                      class="lf-progress"
                      max="100"
                      :value="row.progress ?? undefined"
                      :aria-label="row.operation + row.name"
                    />
                    <small v-else-if="!row.writable && !sudoMode" class="lf-muted">(受保护)</small>
                  </div>
                </template>
                <template #type="{ row }">
                  <span class="lf-type-label">
                    {{ entryVisual(row).label }}
                  </span>
                </template>
                <template #size="{ row }">
                  <span class="lf-num">
                    <template v-if="row.entryKind === 'directory'">
                      {{
                        "sizeIndexed" in row && row.sizeIndexed ? formatBytes(row.sizeBytes) : "—"
                      }}
                    </template>
                    <template v-else>{{ formatBytes(row.sizeBytes) }}</template>
                  </span>
                </template>
                <template #mode="{ row }">
                  <span v-if="!('progress' in row)" class="lf-mono">
                    {{ row.modeText }}
                    <small v-if="row.modeOctal" class="lf-muted">{{ row.modeOctal }}</small>
                  </span>
                </template>
                <template #modified="{ row }">
                  <span v-if="!('progress' in row)" class="lf-num lf-muted">{{
                    formatDesktopDateTime(row.modifiedAt, { includeZoneLabel: false })
                  }}</span>
                </template>
                <template #actions="{ row }">
                  <span v-if="'progress' in row" class="lf-num"
                    >{{ row.operation }}中
                    {{ row.progress === null ? "" : row.progress + "%" }}</span
                  >
                  <div v-else class="table-row-actions">
                    <button
                      type="button"
                      class="table-row-action"
                      @click="openProperties(row.path)"
                    >
                      属性
                    </button>
                    <button
                      v-if="canEditInView && canMutateEntry(row)"
                      type="button"
                      class="table-row-action"
                      @click="openRename(row)"
                    >
                      重命名
                    </button>
                    <TableRowMore>
                      <template v-if="row.entryKind === 'directory'">
                        <TableRowMoreItem
                          v-if="canDownloadInView"
                          :disabled="downloadBusy"
                          title="以流式 ZIP 下载该文件夹"
                          @click="handleDownloadPaths([row.path])"
                        >
                          下载
                        </TableRowMoreItem>
                        <TableRowMoreItem
                          v-if="!isBucketView && perms.create"
                          :disabled="sudoCompressGuard.disabled || !canWriteCurrentDir"
                          :title="sudoCompressGuard.title"
                          @click="openCompressModal([row])"
                        >
                          压缩为…
                        </TableRowMoreItem>
                        <TableRowMoreItem
                          v-for="handler in handlersForRow(row)"
                          :key="`${handler.appId}:${handler.handlerId}`"
                          @click="openWithHandler(handler, row.path, true)"
                        >
                          {{ handler.handlerName }}
                        </TableRowMoreItem>
                      </template>
                      <template v-else>
                        <TableRowMoreItem v-if="canDownloadInView" @click="openPreview(row)">
                          预览
                        </TableRowMoreItem>
                        <TableRowMoreItem
                          v-if="isBucketView && canDownloadInView"
                          @click="shareBucketFile(row)"
                        >
                          复制分享链接
                        </TableRowMoreItem>
                        <template v-if="!isBucketView && isSupportedArchiveEntry(row)">
                          <TableRowMoreItem @click="openArchiveBrowser(row)">
                            浏览归档
                          </TableRowMoreItem>
                          <TableRowMoreItem
                            v-if="perms.create"
                            :disabled="sudoExtractGuard.disabled || !canWriteCurrentDir"
                            :title="sudoExtractGuard.title"
                            @click="openExtractModal(row)"
                          >
                            解压到…
                          </TableRowMoreItem>
                        </template>
                        <TableRowMoreItem
                          v-for="handler in handlersForRow(row)"
                          :key="`${handler.appId}:${handler.handlerId}`"
                          @click="openWithHandler(handler, row.path, false)"
                        >
                          {{ handler.handlerName }}
                        </TableRowMoreItem>
                        <TableRowMoreItem
                          v-if="canDownloadInView"
                          :disabled="downloadBusy"
                          @click="handleDownloadPaths([row.path])"
                        >
                          下载
                        </TableRowMoreItem>
                        <TableRowMoreItem
                          v-if="!isBucketView && perms.create && !isSupportedArchiveEntry(row)"
                          :disabled="sudoCompressGuard.disabled || !canWriteCurrentDir"
                          :title="sudoCompressGuard.title"
                          @click="openCompressModal([row])"
                        >
                          压缩为…
                        </TableRowMoreItem>
                      </template>
                      <TableRowMoreItem
                        v-if="canCopyInView"
                        @click="stageClipboard('copy', [row.path])"
                        >复制</TableRowMoreItem
                      >
                      <TableRowMoreItem
                        v-if="isBucketView ? canEditInView : perms.move"
                        @click="stageClipboard('move', [row.path])"
                        >剪切</TableRowMoreItem
                      >
                      <TableRowMoreItem
                        v-if="!isBucketView && perms.copy"
                        @click="openDestination('copy', [row.path])"
                        >复制到…</TableRowMoreItem
                      >
                      <TableRowMoreItem
                        v-if="!isBucketView && perms.move"
                        @click="openDestination('move', [row.path])"
                        >移动到…</TableRowMoreItem
                      >
                      <TableRowMoreItem
                        v-if="canDeleteInView && canMutateEntry(row)"
                        danger
                        @click="openDelete([row.path])"
                      >
                        删除
                      </TableRowMoreItem>
                    </TableRowMore>
                  </div>
                </template>
              </FileGrid>

              <div
                v-else
                style="display: flex; flex-direction: column; height: 100%; min-height: 0"
              >
                <div class="lf-grid-sort-bar" data-testid="local-file-grid-sort">
                  <span class="lf-muted">排序</span>
                  <select
                    class="lf-grid-sort-select"
                    :value="sortBy"
                    aria-label="排序字段"
                    data-testid="local-file-grid-sort-field"
                    @change="
                      applySortChange(
                        ($event.target as HTMLSelectElement).value as FileSortField,
                        sortOrder,
                      )
                    "
                  >
                    <option value="name">名称</option>
                    <option value="kind">类型</option>
                    <option value="size">大小</option>
                    <option value="modifiedAt">修改时间</option>
                  </select>
                  <button
                    type="button"
                    class="lf-btn"
                    style="min-height: 26px; padding: 0 8px"
                    data-testid="local-file-grid-sort-order"
                    @click="toggleGridSortOrder"
                  >
                    {{ sortOrder === "asc" ? "升序 ↑" : "降序 ↓" }}
                  </button>
                </div>
                <div class="lf-cards-wrap" style="flex: 1; min-height: 0">
                  <button
                    v-for="entry in displayRows"
                    :key="entry.path"
                    type="button"
                    class="lf-card"
                    :data-file-path="'progress' in entry ? undefined : entry.path"
                    :aria-pressed="selectedPaths.includes(entry.path)"
                    :disabled="'progress' in entry"
                    :class="{
                      selected: selectedPaths.includes(entry.path),
                      'lf-ghost': 'progress' in entry,
                    }"
                    :aria-description="
                      'measurement' in entry && entry.measurement
                        ? entry.measurement
                        : entry.path + ' · ' + entryVisual(entry).label
                    "
                    @click="!('progress' in entry) && selectItem(entry.path, $event)"
                    @dblclick="!('progress' in entry) && openPreview(entry)"
                    @contextmenu.stop="openContextMenu(entry, $event)"
                  >
                    <span
                      class="lf-icon-badge grid"
                      :style="{ '--lf-icon-accent': entryVisual(entry).colorVar }"
                    >
                      <component :is="entryVisual(entry).icon" :size="20" />
                    </span>
                    <span class="lf-card-name">{{ entry.name }}</span>
                    <template v-if="'progress' in entry">
                      <span class="lf-card-meta"
                        >{{ entry.operation }}中
                        {{ entry.progress === null ? "" : entry.progress + "%" }}</span
                      >
                      <progress
                        class="lf-progress"
                        max="100"
                        :value="entry.progress ?? undefined"
                        :aria-label="entry.operation + entry.name"
                      />
                    </template>
                    <span v-else class="lf-card-meta">
                      {{
                        entry.entryKind === "directory"
                          ? entry.sizeIndexed
                            ? formatBytes(entry.sizeBytes)
                            : entryVisual(entry).label
                          : `${entryVisual(entry).label} · ${formatBytes(entry.sizeBytes)}`
                      }}
                    </span>
                  </button>
                </div>
              </div>
            </div>
          </AppPageTransition>
        </div>

        <footer v-show="!inLibrary" class="lf-statusbar">
          <span>
            <template v-if="isMountsPanel"
              >共 {{ mounts.length.toLocaleString(desktopLocale) }} 个挂载卷</template
            >
            <template v-else>
              共 {{ total.toLocaleString(desktopLocale) }} 项
              <template v-if="currentIndexed"> · 已纳入 SQLite 索引</template>
            </template>
            <template v-if="currentUser">
              · 身份：{{
                sudoMode
                  ? "root (Sudo 提权)"
                  : `${currentUser}${currentUid !== undefined ? ` (UID ${currentUid})` : ""}`
              }}
            </template>
          </span>
          <span class="lf-mono">{{
            isMountsPanel && hostName ? `${hostName} · ${currentPath}` : currentPath
          }}</span>
        </footer>
      </section>
    </div>

    <LocalFileMenu
      v-if="contextMenu"
      :anchor="contextMenu"
      :label="menuLabels[contextMenu.kind]"
      @close="closeContextMenu"
    >
      <template v-if="contextMenu.kind === 'upload'">
        <button
          type="button"
          :disabled="sudoUploadFileGuard.disabled || !canWriteCurrentDir"
          :aria-description="sudoUploadFileGuard.title"
          data-testid="local-file-upload-files"
          @click="triggerFileUploadPicker"
        >
          <Upload :size="14" />上传文件
        </button>
        <button
          type="button"
          :disabled="sudoUploadFolderGuard.disabled || !canWriteCurrentDir"
          :aria-description="sudoUploadFolderGuard.title"
          data-testid="local-file-upload-folder"
          @click="triggerFolderUploadPicker"
        >
          <FolderUp :size="14" />上传文件夹
        </button>
      </template>
      <template v-else>
        <template v-if="contextMenu.kind === 'entry' && selectedEntries.length">
          <button
            v-if="singleEntry && (singleEntry.entryKind === 'directory' || canDownloadInView)"
            type="button"
            @click="openPrimary(singleEntry)"
          >
            <FolderOpen v-if="singleEntry.entryKind === 'directory'" :size="14" />
            <FileArchive v-else-if="singleArchive" :size="14" />
            <FileCode2 v-else :size="14" />{{ primaryLabel }}
          </button>
          <button
            v-if="
              isBucketView && singleEntry && singleEntry.entryKind === 'file' && canDownloadInView
            "
            type="button"
            @click="shareBucketFile(singleEntry)"
          >
            <Link2 :size="14" />复制分享链接
          </button>
          <button v-if="singleArchive" type="button" @click="openPreview(singleArchive)">
            <FileCode2 :size="14" />预览
          </button>
        </template>
        <template v-if="contextHandlerTarget && matchedFileHandlers.length">
          <div v-if="contextMenu.kind === 'entry' && singleEntry" class="lf-context-sep" />
          <button
            v-for="handler in matchedFileHandlers"
            :key="`${handler.appId}:${handler.handlerId}`"
            type="button"
            :data-testid="`local-file-handler-${handler.appId}-${handler.handlerId}`"
            @click="
              openWithHandler(handler, contextHandlerTarget.path, contextHandlerTarget.isDirectory)
            "
          >
            <component :is="fileHandlerIcon(handler.icon)" :size="14" />{{ handler.handlerName }}
          </button>
        </template>
        <template v-if="contextMenu.kind === 'directory'">
          <template v-if="canPasteHere">
            <div class="lf-context-sep" />
            <button type="button" :disabled="busy" @click="pasteClipboard">
              <ClipboardPaste :size="14" /><span aria-live="polite">{{ pasteCommandLabel }}</span>
            </button>
          </template>
        </template>
        <template v-else-if="selectedEntries.length">
          <template v-if="contextMenu.kind === 'entry' && canDownloadInView">
            <div v-if="singleEntry" class="lf-context-sep" />
            <button
              type="button"
              :disabled="downloadBusy"
              @click="handleDownloadPaths(selectedPaths)"
            >
              <Download :size="14" />{{ downloadLabel }}
            </button>
          </template>
          <button
            v-if="!isBucketView && perms.create && singleArchive"
            type="button"
            :disabled="sudoExtractGuard.disabled || !canWriteCurrentDir"
            :aria-description="sudoExtractGuard.title"
            @click="openExtractModal(singleArchive)"
          >
            <FolderOutput :size="14" />解压到…
          </button>
          <button
            v-if="!isBucketView && perms.create"
            type="button"
            :disabled="sudoCompressGuard.disabled || !canWriteCurrentDir"
            :aria-description="sudoCompressGuard.title"
            data-testid="local-file-toolbar-compress"
            @click="openCompressModal(selectedEntries)"
          >
            <FileArchive :size="14" />压缩为…
          </button>
          <template v-if="canCopyInView || canMoveSelection">
            <div v-if="canCreateInView || contextMenu.kind === 'entry'" class="lf-context-sep" />
            <template v-if="contextMenu.kind === 'entry'">
              <button
                v-if="canCopyInView"
                type="button"
                @click="stageClipboard('copy', selectedPaths)"
              >
                <Copy :size="14" />复制
              </button>
              <button
                v-if="canMoveSelection"
                type="button"
                @click="stageClipboard('move', selectedPaths)"
              >
                <Scissors :size="14" />剪切
              </button>
            </template>
            <button
              v-if="!isBucketView && perms.copy"
              type="button"
              @click="openDestination('copy', selectedPaths)"
            >
              <Files :size="14" />复制到…
            </button>
            <button
              v-if="!isBucketView && canMoveSelection"
              type="button"
              @click="openDestination('move', selectedPaths)"
            >
              <FolderInput :size="14" />移动到…
            </button>
          </template>
          <template v-if="singleEntry">
            <div
              v-if="
                canCreateInView || canCopyInView || canMoveSelection || contextMenu.kind === 'entry'
              "
              class="lf-context-sep"
            />
            <button
              v-if="canEditInView && canMutateEntry(singleEntry)"
              type="button"
              @click="openRename(singleEntry)"
            >
              <Edit3 :size="14" />重命名
            </button>
            <button type="button" @click="openProperties(singleEntry.path)">
              <Shield :size="14" />{{ isBucketView ? "对象属性" : "属性与权限" }}
            </button>
          </template>
          <template v-if="contextMenu.kind === 'entry' && canDeleteInView && canMutateSelection">
            <div class="lf-context-sep" />
            <button type="button" class="danger" @click="openDelete(selectedPaths)">
              <Trash2 :size="14" />删除
            </button>
          </template>
        </template>
      </template>
    </LocalFileMenu>

    <FormModal
      :open="createOpen"
      title="新建文件夹"
      :busy="busy"
      :maximizable="false"
      :show-reset="false"
      confirm-text="创建"
      @cancel="createOpen = false"
      @confirm="submitCreateFolder"
    >
      <label class="lf-field">
        <span>文件夹名称</span>
        <input
          v-model="newFolderName"
          type="text"
          maxlength="255"
          placeholder="例如：docs"
          required
        />
      </label>
    </FormModal>

    <FormModal
      :open="renameOpen"
      title="重命名"
      :busy="busy"
      :maximizable="false"
      :show-reset="false"
      confirm-text="保存"
      @cancel="renameOpen = false"
      @confirm="submitRename"
    >
      <label class="lf-field">
        <span>新名称</span>
        <input v-model="renameDraft" type="text" maxlength="255" required />
      </label>
    </FormModal>

    <FormModal
      :open="deleteOpen"
      title="确认删除"
      :busy="busy"
      :maximizable="false"
      :show-reset="false"
      initial-focus="cancel"
      :confirm-disabled="!isBucketPath(deleteTargets[0]) && sudoMode && !permanentDelete"
      :confirm-text="isBucketPath(deleteTargets[0]) || permanentDelete ? '永久删除' : '移入回收站'"
      @cancel="deleteOpen = false"
      @confirm="submitDelete"
    >
      <div class="lf-form-stack">
        <p style="margin: 0; font-size: 13px">
          已选择 <strong>{{ deleteTargets.length }}</strong> 项。
          <template v-if="isBucketPath(deleteTargets[0])">
            逻辑桶对象删除后无法恢复（包含目录内全部子项）。
          </template>
          <template v-else>确认后可在“任务与下载”查看进度。</template>
        </p>
        <template v-if="!isBucketPath(deleteTargets[0])">
          <label class="lf-check-row"
            ><input
              v-model="permanentDelete"
              type="checkbox"
              :disabled="busy"
            />跳过回收站，永久删除</label
          >
          <strong v-if="permanentDelete">永久删除后无法还原。</strong>
          <span v-else-if="sudoMode">回收站仅支持普通用户模式。请退出 Sudo 后再移入回收站。</span>
          <span v-else>移入回收站后可还原，满 30 天后自动清理。</span>
        </template>
        <ul
          style="margin: 0; padding-left: 18px; max-height: 160px; overflow: auto; font-size: 12px"
          class="lf-mono"
        >
          <li v-for="p in deleteTargets.slice(0, 50)" :key="p">{{ p }}</li>
          <li v-if="deleteTargets.length > 50">另有 {{ deleteTargets.length - 50 }} 项</li>
        </ul>
      </div>
    </FormModal>

    <ReviewFilesModal
      v-if="review"
      :client="client"
      :review="review"
      :allowed="ready && !sudoMode && (review.action === 'move' ? perms.move : perms.delete)"
      @cancel="review = undefined"
      @changed="reviewCompleted"
    />
    <LocalTrashModal
      :open="trashOpen"
      :revision="trashRevision"
      :policy-revision="policyRevision"
      :api="client.storageAdmin"
      :can-restore="perms.create"
      :can-purge="perms.delete"
      @close="trashOpen = false"
      @submitted="observeTrashJob"
    />
    <LocalTrashPolicyModal
      :open="settingsOpen"
      :api="client.storageAdmin"
      :can-purge="perms.delete"
      :can-view-cache="perms.bucketRead"
      :can-clear-cache="perms.bucketEdit"
      @close="settingsOpen = false"
      @saved="
        (msg) => {
          policyRevision++;
          notify(msg);
        }
      "
    />
    <LocalFilePropertiesModal
      :open="propertiesOpen"
      :properties="propertiesData"
      :can-chmod="perms.chmod"
      :sudo-mode="sudoMode"
      :busy="busy"
      :size-busy="sizeBusy"
      :calculated-size="calculatedSize"
      @cancel="propertiesOpen = false"
      @save-permissions="savePermissions"
      @calculate-size="calculateDirSize"
    />

    <LocalFileDestinationModal
      :open="destinationOpen"
      :mode="destinationMode"
      :source-count="destinationSources.length"
      :initial-destination="currentPath"
      :home-path="homePath"
      :sudo-mode="sudoMode"
      :busy="busy"
      @cancel="destinationOpen = false"
      @confirm="submitDestination"
    />

    <LocalFileIndexModal
      :open="indexModalOpen"
      :status="indexStatus"
      :default-root="currentPath || homePath"
      :home-path="homePath"
      :sudo-mode="sudoMode"
      :can-manage-index="perms.index"
      :busy="busy"
      @cancel="indexModalOpen = false"
      @refresh="loadIndexStatus"
      @scan="startIndexScan"
      @remove-root="removeIndexRoot"
      @save-ignore-rules="saveIndexIgnoreRules"
    />

    <LocalFilePreviewModal
      :open="previewOpen"
      :entry="previewEntry"
      :sudo-mode="!inLibrary && !isBucketView && sudoMode"
      :allow-sudo="!inLibrary && !isBucketView && allowSudo"
      :can-edit-permission="!inLibrary && canEditInView"
      :can-create-permission="!inLibrary && canCreateInView"
      :file-handlers="previewFileHandlers"
      :read-content="readPreviewContent"
      :write-content="writePreviewContent"
      :create-media-ticket="createPreviewMediaTicket"
      :request-elevation="requestPreviewElevation"
      @close="previewOpen = false"
      @saved="onPreviewSaved"
      @elevated="onElevatedFromOperation"
      @open-with="
        (handler) => previewEntry && void openWithHandler(handler, previewEntry.path, false)
      "
      @browse-archive="
        (entry) => {
          previewOpen = false;
          openArchiveBrowser(entry);
        }
      "
      @extract-archive="
        (entry) => {
          previewOpen = false;
          openExtractModal(entry);
        }
      "
      @download-entry="(entry) => void handleDownloadPaths([entry.path])"
    />

    <LocalFileCompressModal
      :open="compressModalOpen"
      :sources="compressSources"
      :current-directory-path="currentPath"
      :home-path="homePath"
      :sudo-mode="sudoMode"
      :busy="compressBusy"
      @cancel="compressModalOpen = false"
      @confirm="submitCompress"
    />

    <LocalFileExtractModal
      :open="extractModalOpen"
      :archive="extractTarget"
      :current-directory-path="currentPath"
      :home-path="homePath"
      :sudo-mode="sudoMode"
      :busy="extractBusy"
      @cancel="extractModalOpen = false"
      @confirm="submitExtract"
    />

    <LocalFileArchiveBrowserModal
      :open="archiveBrowserOpen"
      :entry="archiveBrowserTarget"
      :sudo-mode="sudoMode"
      :can-create="perms.create"
      :load-archive-entries="loadArchiveEntries"
      @close="archiveBrowserOpen = false"
      @request-extract="openExtractModal"
    />
  </main>
</template>
