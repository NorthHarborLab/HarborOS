<script setup lang="ts">
import { computed, ref, reactive, watch, nextTick, onBeforeUnmount } from "vue";
import { RouterLink, useRoute, useRouter } from "vue-router";
import {
  AppSidebarLayout,
  bindModuleTheme,
  useAppLoading,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";
import {
  ShieldCheck,
  Images,
  BookImage,
  Users,
  FolderPlus,
  FolderCog,
  RefreshCw,
  Search,
  Plus,
  ArrowLeft,
  X,
  Share2,
  Trash2,
  Pencil,
  Unlink,
  ScanFace,
  MapPin,
  Mountain,
  ScanSearch,
  Heart,
  Tags,
  Settings2,
  CirclePause,
  Layers,
  FolderOpen,
  Album,
  ChevronLeft,
  ChevronRight,
  ImagePlus,
} from "lucide-vue-next";
import { choose } from "./sources";
import {
  client,
  feedback,
  syncPhotoLocale,
  uiMessages,
  useLibrary,
  request,
  reference,
  identity,
  label,
  video,
  type Media,
  type Asset,
} from "./library";
import { groupsOf, type Group, type Kind } from "./groups";
import Timeline from "./PhotoTimeline.vue";
import { difference, matches } from "./discover";
import PhotoDetails from "./PhotoDetails.vue";
import PhotoFilters from "./PhotoFilters.vue";
import { hasLimits, screenMedia } from "./display-filter";
import IndexSettings from "./IndexSettings.vue";
import PrivacyCenter from "./PrivacyCenter.vue";
import OriginalActions from "./OriginalActions.vue";
import PhotoImport from "./PhotoImport.vue";
import FolderBranch from "./FolderBranch.vue";
import MediaView from "./MediaView.vue";
import FaceEditor from "./FaceEditor.vue";
import LocalPlaces from "./LocalPlaces.vue";
import SemanticSearch from "./SemanticSearch.vue";
import VisualSearch from "./VisualSearch.vue";
import ShareOptions from "./ShareOptions.vue";
import SharePanel from "./SharePanel.vue";
import ShareLinks from "./ShareLinks.vue";
import { shareDefaults } from "./sharing";

const route = useRoute();
const router = useRouter();
const openedResult = ref<Set<string>>();
let lastReference = "";
let unsubscribeIntent: (() => void) | undefined;
async function receiveSearch(intent: unknown, payload: unknown) {
  if (
    intent !== "open-results" ||
    !payload ||
    typeof payload !== "object" ||
    !("reference" in payload)
  )
    return;
  const id = payload.reference;
  if (typeof id !== "string" || !/^[0-9a-f]{32}$/.test(id) || id === lastReference) return;
  lastReference = id;
  await router.push("/photos");
  reset();
  try {
    const response = JSON.parse(await request("/results/" + id, "POST", {})) as {
      items: Array<{ source: string; key: string }>;
      album?: string | null;
    };
    if (typeof response.album === "string") {
      await router.push("/albums");
      await refresh();
      if (response.album) {
        if (!/^[0-9a-f]{32}$/.test(response.album)) throw new Error();
        groupKey.value = "manual" + response.album;
      } else {
        await nextTick();
        documentScroll("manual");
      }
      return;
    }
    openedResult.value = new Set(response.items.map((x) => x.source + x.key));
    await refresh();
  } catch {
    void feedback.tip.error(
      t("搜索结果已过期或授权已变更。", "Search results expired or access changed."),
    );
  }
}
const theme = bindModuleTheme(client);
const appLoading = useAppLoading({ delayMs: 100 });
const lib = useLibrary();
const t = lib.t;
const activeNav = computed(() => String(route.name || "photos"));
const sidebarCollapsed = ref(false);
const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "photos", label: t("照片", "Photos"), icon: "lucide:images" },
  { id: "albums", label: t("相册", "Albums"), icon: "lucide:book-image" },
  { id: "shared", label: t("共享", "Sharing"), icon: "lucide:users" },
]);
function selectNav(item: AppNavItem) {
  if (route.name === item.id) {
    reset();
  } else {
    void router.push("/" + item.id);
  }
}
const sections = computed(
  () =>
    [
      { kind: "person", name: t("人物", "People"), icon: ScanFace },
      { kind: "scene", name: t("场景", "Scenes"), icon: Mountain },
      { kind: "tone", name: t("色彩与光线", "Color and light"), icon: Images },
      { kind: "place", name: t("地点", "Places"), icon: MapPin },
      { kind: "favorite", name: t("收藏", "Favorites"), icon: Heart },
      { kind: "tag", name: t("标签", "Tags"), icon: Tags },
      { kind: "folder", name: t("文件夹", "Folders"), icon: FolderOpen },
      { kind: "similar", name: t("相似与连拍", "Similar and burst photos"), icon: Images },
      { kind: "manual", name: t("我的相册", "My albums"), icon: Album },
    ] as const,
);
function documentScroll(id: string) {
  document.getElementById(id)?.scrollIntoView({ block: "start" });
}
const busy = ref(true);
const loadFailed = ref(false);
let warnedSkipped = false;
const filter = ref("all");
const source = ref("");
const query = ref("");
const sent = computed(() => lib.sent);
function sharePage(outgoing: boolean, page = 0) {
  lib.sent = outgoing;
  lib.sharePage = page;
  lib.shares = [];
  lib.moreShares = false;
  void refresh(false, true);
}
const indexing = ref<InstanceType<typeof IndexSettings>>();
const privacy = ref<InstanceType<typeof PrivacyCenter>>();
const selected = ref<string[]>([]);
const groupKey = ref("");
const groups = computed(() => groupsOf(lib.items, lib.albums, t, lib.zone));
const folderChildren = computed(() => {
  const result = new Map<string, Group[]>();
  for (const folder of groups.value.filter((g) => g.kind === "folder")) {
    const parent = folder.parent ?? "";
    if (!result.has(parent)) result.set(parent, []);
    result.get(parent)!.push(folder);
  }
  return result;
});
const similarTo = ref("");
const collapseSimilar = ref(false);
async function showFailed() {
  overlay.value?.close();
  await router.push("/photos");
  reset();
  query.value = "!failed";
}
async function findSimilar(item: Asset) {
  lightbox.value?.close();
  await router.push("/photos");
  reset();
  similarTo.value = identity(item);
}
const period = ref<"day" | "month" | "year">("day");
const original = ref(false);
const rule = ref("");
const dynamic = ref(false);
const shareOptions = ref(shareDefaults());
const untag = ref(false);
const mergeTarget = ref("");
const periods = computed(() => ({
  day: t("日", "Day"),
  month: t("月", "Month"),
  year: t("年", "Year"),
}));
const manual = computed(() => lib.albums.filter((a) => !a.rule));
const byKind = (kind: Kind) => groups.value.filter((g) => g.kind === kind);
const current = computed(() =>
  groupKey.value ? groups.value.find((g) => g.kind + g.id === groupKey.value) : undefined,
);
const adding = ref(false);
const shares = computed(() => lib.shares.filter((x) => x.sent === sent.value));
const browseResults = computed(() => {
  const list = adding.value
    ? lib.items.filter((item) => !item.albums.includes(current.value?.id ?? ""))
    : (current.value?.items ?? lib.items);
  const result = list.filter(
    (item) =>
      (!openedResult.value || openedResult.value.has(identity(item))) &&
      (!source.value || source.value === item.source) &&
      (filter.value === "all" || video(item) === (filter.value === "video")) &&
      matches(item, query.value, lib.zone, "browse"),
  );
  if (!similarTo.value) return result;
  const hash = lib.items.find((x) => identity(x) === similarTo.value)?.detail?.visual;
  if (!hash) return [];
  return result
    .map((item) => ({ item, score: difference(hash, item.detail?.visual ?? "") }))
    .filter((x) => x.score <= 24)
    .sort((a, b) => a.score - b.score)
    .map((x) => x.item);
});
const limited = computed(() => route.name !== "shared" && hasLimits(lib.displayFilter));
const screened = computed(() => screenMedia(browseResults.value, lib.displayFilter));
const visible = computed(() => (limited.value ? screened.value.items : browseResults.value));
const limits = computed(() => JSON.stringify(lib.displayFilter));
const selection = computed(() => visible.value.filter((x) => selected.value.includes(identity(x))));
async function loadMore() {
  if (busy.value || !lib.next || lib.loading || loadFailed.value) return;
  try {
    await lib.more();
  } catch {
    loadFailed.value = true;
    void feedback.tip.error(
      t("加载下一页失败，请刷新。", "Could not load more. Refresh to retry."),
    );
  }
}
const needsAll = computed(
  () =>
    route.name === "albums" ||
    limited.value ||
    !!openedResult.value ||
    !!similarTo.value ||
    !!(query.value || source.value) ||
    filter.value !== "all",
);
watch(
  () => [lib.next, needsAll.value, busy.value, lib.loading],
  () => {
    if (needsAll.value) void loadMore();
  },
);
watch([filter, source, period, query, limits], () =>
  document.querySelector("main")?.scrollTo(0, 0),
);
const overlay = ref<HTMLDialogElement>();
const lightbox = ref<HTMLDialogElement>();
const focus = ref("");
const rankedOrder = ref<string[]>();
const viewing = computed<Media[]>(() => {
  if (route.name === "shared") return shares.value.filter((x) => x.info);
  if (!rankedOrder.value) return visible.value;
  const available = new Map(visible.value.filter((x) => x.semantic).map((x) => [identity(x), x]));
  return rankedOrder.value.flatMap((id) => available.get(id) ?? []);
});
const index = computed(() => viewing.value.findIndex((x) => identity(x) === focus.value));
const active = computed(() => viewing.value[index.value]);
const activeFolder = computed(() => {
  const item = active.value;
  if (item && "source" in item) return lib.sources.find((s) => s.id === item.source);
  return undefined;
});
const limitedFolders = computed(() =>
  lib.sources.filter((s) => !s.media && (!source.value || source.value === s.id)),
);
const permissionHint = computed(() =>
  t(
    "请在文件夹选择器中勾选「读取原件」，再点「选择并授权」。",
    "Check “Read originals” in the folder picker, then click “Select and allow”.",
  ),
);
const renewalNote = computed(() =>
  lib.items.some(
    (item) => item.albums.length && lib.sources.some((s) => s.id === item.source && !s.media),
  )
    ? t(
        "请保留原有授权范围。缩小权限或移除来源后，原相册成员可能失效。",
        "Keep existing access when renewing. Reducing access or removing a source can invalidate album entries.",
      )
    : "",
);
watch(focus, () => {
  original.value = false;
});
watch(active, (item) => {
  if (!item) lightbox.value?.close();
});
function openRanked(item: Asset, results: Asset[]) {
  rankedOrder.value = results.map(identity);
  open(item);
}
function open(item: Media) {
  focus.value = identity(item);
  lightbox.value?.showModal();
  if (index.value >= viewing.value.length - 3) void loadMore();
}
function step(delta: number) {
  const item = viewing.value[index.value + delta];
  if (item) {
    focus.value = identity(item);
    if (index.value >= viewing.value.length - 3) void loadMore();
  }
}
function reset(group?: Group) {
  openedResult.value = undefined;
  similarTo.value = "";
  groupKey.value = group ? group.kind + group.id : "";
  adding.value = false;
  filter.value = "all";
  source.value = "";
  query.value = "";
  selected.value = [];
  loadFailed.value = false;
  document.querySelector("main")?.scrollTo(0, 0);
}
watch([filter, source, query, limits], () => (selected.value = []));
watch(
  () => route.name,
  () => {
    reset();
    void refresh(true, true);
  },
);
let timer: ReturnType<typeof setInterval>;
let refreshQueued = false;
async function refresh(force = true, showOverlay = force) {
  if (busy.value) {
    refreshQueued ||= force;
    return;
  }
  busy.value = true;
  if (showOverlay) appLoading.start();
  try {
    const visibilityChanged = await privacy.value?.check();
    await lib.refresh(force || !!visibilityChanged, route.name === "shared");
    if (!lib.sources.some((s) => s.id === source.value)) source.value = "";
    selected.value = selection.value.map(identity);
    if (!current.value) adding.value = false;
    loadFailed.value = false;
    if (!lib.skipped) {
      warnedSkipped = false;
    } else if (!warnedSkipped && route.name !== "shared") {
      warnedSkipped = true;
      void feedback.tip.warning(
        t("部分目录暂时无法读取，请检查授权。", "Some folders are unavailable. Check permissions."),
      );
    }
  } catch {
    lib.next = null;
    lib.revision++;
    lib.items = [];
    lib.shares = [];
    lib.sources = [];
    lib.albums = [];
    selected.value = [];
    loadFailed.value = true;
    void feedback.tip.error(
      t("无法读取媒体库，请刷新重试。", "Unable to load your library. Try refreshing."),
    );
  } finally {
    if (showOverlay) appLoading.stop();
    busy.value = false;
    if (refreshQueued) {
      refreshQueued = false;
      void refresh(true, true);
    }
  }
}
appLoading.start();
void client
  .ready()
  .then(async (ctx) => {
    theme.initialize(ctx);
    lib.en = syncPhotoLocale(ctx.locale);
    lib.zone = ctx.timeZone ?? "UTC";
    busy.value = false;
    appLoading.stop();
    await refresh(true, true);
    unsubscribeIntent = client.intents.onReceive(
      ({ intent, payload }) => void receiveSearch(intent, payload),
    );
    await receiveSearch(ctx.params?.intent, ctx.params);
    let lastRefresh = Date.now();
    timer = setInterval(() => {
      if (document.hidden) return;
      if (indexing.value?.isOpen) {
        void indexing.value.sync();
      } else if (!overlay.value?.open && Date.now() - lastRefresh >= 15000) {
        lastRefresh = Date.now();
        void refresh(false, false);
      }
    }, 3000);
  })
  .catch(() => {
    appLoading.stop();
    busy.value = false;
    loadFailed.value = true;
    void feedback.tip.error(t("无法连接桌面", "Desktop unavailable"));
  });
onBeforeUnmount(() => {
  clearInterval(timer);
  unsubscribeIntent?.();
  controller?.abort();
  theme.stop();
  client.destroy();
});
type Mode =
  | "tag"
  | "move"
  | "merge"
  | "split"
  | "ignore"
  | "unpublish"
  | "folders"
  | "create"
  | "rename"
  | "person"
  | "delete"
  | "add"
  | "share"
  | "analysis"
  | "clear"
  | "disconnect"
  | "revoke";
const mode = ref<Mode>("folders");
const titles = computed(() => ({
  settings: t("后台索引与缓存", "Background indexing and cache"),
  tag: t("管理标签", "Manage tags"),
  move: t("更正人物", "Move to person"),
  merge: t("合并人物", "Merge people"),
  split: t("拆分人物", "Split person"),
  ignore: t("移除此人物标记", "Remove face match"),
  unpublish: t("停止共享相册", "Stop sharing album"),
  folders: t("相册目录", "Photo folders"),
  create: t("新建相册", "Create album"),
  rename: t("重命名相册", "Rename album"),
  person: t("为人物命名", "Name person"),
  delete: t("删除相册", "Delete album"),
  add: t("加入相册", "Add to album"),
  share: t("共享给用户", "Share with a user"),
  analysis: t("智能分类", "Smart albums"),
  clear: t("清除分类数据", "Clear analysis"),
  disconnect: t("解除目录授权", "Disconnect folder"),
  revoke: t("撤回共享", "Revoke access"),
}));
const name = ref("");
const target = ref("");
const draft = ref<Asset[]>([]);
const saving = ref(false);
const progress = ref("");
const options = reactive({ scene: false, people: false, place: false });
let controller: AbortController | undefined;
async function show(action: Mode, id = "") {
  mode.value = action;
  rule.value = "";
  untag.value = false;
  dynamic.value = false;
  shareOptions.value = shareDefaults();
  mergeTarget.value = byKind("person").find((x) => x.id !== current.value?.id)?.id ?? "";
  target.value = id;
  name.value = action === "rename" ? (current.value?.name ?? "") : "";
  progress.value = "";
  draft.value = selection.value.length ? selection.value : action === "share" ? visible.value : [];
  if (action === "add") target.value = manual.value[0]?.id ?? "";
  await nextTick();
  overlay.value?.showModal();
  overlay.value?.querySelector<HTMLInputElement>("input:not([type=checkbox])")?.focus();
}
async function folder({ reindex, initialPath }: { reindex?: string; initialPath?: string } = {}) {
  saving.value = true;
  try {
    if (reindex) await request("/sources/" + reindex, "POST");
    else if (!(await choose(client.dialogs, initialPath))) return;
    lightbox.value?.close();
    await refresh();
    if (!reindex) {
      source.value = "";
      query.value = "";
      filter.value = "all";
      overlay.value?.close();
    }
  } catch {
    lightbox.value?.close();
    void feedback.tip.error(
      t("目录操作失败，请重新选择。", "Unable to update folder. Choose it again."),
    );
  } finally {
    saving.value = false;
  }
}
const allowed = (item: Asset) => lib.access(item) === "original";
const candidates = computed(() =>
  lib.items.filter(
    (x) =>
      allowed(x) &&
      !video(x) &&
      ((options.scene && !x.scene) ||
        (options.people && !x.scanned) ||
        (options.place && !x.place)),
  ),
);
async function classify() {
  controller = new AbortController();
  const signal = controller.signal;
  while (lib.next && !loadFailed.value && !signal.aborted) {
    if (lib.loading || busy.value) await new Promise((done) => setTimeout(done, 100));
    else await loadMore();
  }
  const batch = candidates.value;
  let ok = 0,
    failed = 0;
  const { analyze } = await import("./analysis");
  for (const asset of batch) {
    if (signal.aborted) break;
    progress.value = ok + failed + 1 + " / " + batch.length;
    try {
      const data = await analyze(await lib.blob(asset, signal), {
        people: options.people && !asset.scanned,
        scene: options.scene && !asset.scene,
        place: options.place && !asset.place,
      });
      signal.throwIfAborted();
      await request("/analysis", "POST", { ...reference(asset), ...data });
      ok++;
    } catch {
      if (!signal.aborted) failed++;
    }
  }
  void feedback.tip.success(uiMessages("analyzedSummary", { ok, failed }));
}
async function edit(action: string, items: Asset[], id?: string) {
  await request("/albums", "POST", {
    action,
    id,
    name: name.value.trim(),
    rule: action === "create" ? rule.value.trim() : undefined,
    items: action === "create" && rule.value.trim() ? [] : items.map(reference),
  });
  selected.value = [];
  adding.value = false;
}
async function save(action: string = mode.value) {
  if (saving.value) return;
  saving.value = true;
  try {
    if (action === "unpublish") await request("/collections/" + target.value, "DELETE");
    else if (["tag", "favorite", "move", "merge", "split", "ignore"].includes(action)) {
      await request("/organize", "POST", {
        action:
          action === "tag" && untag.value ? "untag" : action === "ignore" ? "dismiss" : action,
        name: name.value.trim(),
        id: current.value?.id,
        target: mergeTarget.value,
        value: !selection.value.every((item) => item.favorite),
        items: selection.value.map(reference),
      });
      selected.value = [];
      if (action === "merge") reset();
    } else if (action === "share" && dynamic.value) {
      await request("/collections", "POST", {
        id: current.value?.id,
        zone: lib.zone,
        recipient: name.value.trim(),
        ...shareOptions.value,
      });
      void feedback.tip.success(
        t("已共享相册，成员变更将自动同步。", "Album shared. Membership changes will sync."),
      );
    } else if (action === "analysis") await classify();
    else if (action === "disconnect") await request("/sources/" + target.value, "DELETE");
    else if (action === "revoke") await request("/shares/" + target.value, "DELETE");
    else if (action === "share") {
      let published = 0;
      const recipient = name.value.trim();
      for (const item of draft.value) {
        await request("/shares", "POST", {
          ...reference(item),
          recipient,
          ...shareOptions.value,
        });
        published++;
        progress.value = published + " / " + draft.value.length;
      }
      selected.value = [];
      void feedback.tip.success(uiMessages("sharedWith", { name: recipient }));
    } else if (action === "include" || action === "remove")
      await edit(action === "include" ? "add" : "remove", selection.value, current.value?.id);
    else await edit(action, draft.value, target.value || current.value?.id);
    overlay.value?.close();
    await refresh();
  } catch {
    void feedback.tip.error(
      action === "share"
        ? t(
            "未全部发送。请核对用户名、应用授权和原件权限。",
            "Not all items were sent. Check the username and permissions.",
          )
        : t(
            "操作失败，请检查名称、权限或原件是否可用。",
            "Check the name, permissions or original and try again.",
          ),
    );
  } finally {
    progress.value = "";
    saving.value = false;
    controller = undefined;
  }
}
const destructive = computed(() =>
  ["delete", "clear", "disconnect", "revoke", "unpublish", "ignore"].includes(mode.value),
);
const canSubmit = computed(() =>
  mode.value === "share"
    ? !!name.value.trim() &&
      (dynamic.value || (draft.value.length > 0 && (!lib.next || selection.value.length > 0))) &&
      draft.value.every(allowed)
    : ["merge", "move"].includes(mode.value)
      ? !!mergeTarget.value
      : mode.value === "analysis"
        ? candidates.value.length > 0 ||
          (!!lib.next && (options.scene || options.people || options.place))
        : destructive.value || (mode.value === "add" ? !!target.value : !!name.value.trim()),
);
</script>
<template>
  <AppSidebarLayout
    :model-value="activeNav"
    v-model:collapsed="sidebarCollapsed"
    :items="navItems"
    :loading="appLoading.visible.value"
    :loading-text="t('正在读取媒体库…', 'Loading media library…')"
    :content-padding="false"
    :aria-label="t('主导航', 'Main navigation')"
    persistence-key="mistyberry-photos.sidebar"
    @select="selectNav"
  >
    <template #sidebar-footer="{ collapsed }">
      <div
        class="sidebar-tools"
        :class="{ 'is-collapsed': collapsed }"
        role="group"
        :aria-label="t('相册工具', 'Photo tools')"
      >
        <PrivacyCenter
          ref="privacy"
          :collapsed="collapsed"
          @changed="refresh()"
          @settings="indexing?.open()"
        />
        <button
          type="button"
          class="sidebar-tool-btn"
          :aria-label="titles.settings"
          :title="titles.settings"
          @click="indexing?.open()"
        >
          <CirclePause v-if="lib.settings.paused" class="pause-icon" />
          <Settings2 v-else />
          <span v-if="!collapsed" class="sidebar-tool-label">{{ titles.settings }}</span>
        </button>
        <button
          type="button"
          class="sidebar-tool-btn"
          :title="t('刷新', 'Refresh')"
          :aria-label="t('刷新', 'Refresh')"
          :disabled="busy"
          @click="refresh()"
        >
          <RefreshCw :class="{ spin: busy }" />
          <span v-if="!collapsed" class="sidebar-tool-label">{{ t("刷新", "Refresh") }}</span>
        </button>
        <button
          type="button"
          class="sidebar-tool-btn"
          :title="titles.folders"
          :aria-label="titles.folders"
          @click="show('folders')"
        >
          <FolderCog />
          <span v-if="!collapsed" class="sidebar-tool-label">{{ titles.folders }}</span>
        </button>
      </div>
    </template>
    <main>
      <template v-if="route.name === 'shared'">
        <div class="share-tabs" role="group" :aria-label="t('共享范围', 'Sharing views')">
          <button :aria-pressed="!sent" :disabled="busy" @click="sharePage(false)">
            {{ t("共享给我", "Shared with me") }}
          </button>
          <button :aria-pressed="sent" :disabled="busy" @click="sharePage(true)">
            {{ t("我共享的", "Shared by me") }}
          </button>
          <ShareLinks />
        </div>
        <div v-if="lib.sharePage || lib.moreShares" class="tools">
          <button :disabled="busy || !lib.sharePage" @click="sharePage(sent, lib.sharePage - 1)">
            {{ t("上一页", "Previous") }}
          </button>
          <span>{{ lib.sharePage + 1 }}</span>
          <button :disabled="busy || !lib.moreShares" @click="sharePage(sent, lib.sharePage + 1)">
            {{ t("下一页", "Next") }}
          </button>
        </div>
        <template v-if="sent">
          <div
            v-for="policy in lib.policies"
            :key="policy.id"
            class="line policy-item"
            style="flex-wrap: wrap"
          >
            <strong>{{ policy.name }}</strong
            ><span> → {{ policy.recipient }}</span>
            <SharePanel :item="policy" @refresh="refresh()" />
            <button @click="show('unpublish', policy.id)">{{ titles.unpublish }}</button>
          </div>
        </template>
        <div
          v-if="
            !shares.length &&
            !busy &&
            !lib.moreShares &&
            !lib.sharePage &&
            (!sent || !lib.policies.length)
          "
          class="empty"
        >
          <Users :size="46" />
          <h2>
            {{
              sent
                ? t("还没有发布共享", "Nothing shared yet")
                : t("还没有收到共享", "No shared items yet")
            }}
          </h2>
          <p>
            {{
              sent
                ? t(
                    "从照片或相册选择内容，指定接收用户。",
                    "Choose photos or an album, then specify a recipient.",
                  )
                : t(
                    "其他用户指定共享给你的照片和视频会显示在这里。",
                    "Photos and videos shared with you will appear here.",
                  )
            }}
          </p>
          <RouterLink v-if="sent" to="/photos">{{ t("选择照片", "Choose photos") }}</RouterLink>
        </div>
        <div class="cards">
          <article v-for="share in shares" :key="share.id">
            <button class="cover" :disabled="!share.info" @click="open(share)">
              <MediaView :item="share" />
            </button>
            <div class="line">
              <strong>{{ share.info?.name ?? t("原件不可用", "Original unavailable") }}</strong>
              <button
                v-if="sent && !share.policy"
                :title="titles.revoke"
                :aria-label="titles.revoke"
                @click="show('revoke', share.id)"
              >
                <Unlink />
              </button>
            </div>
            <small v-if="share.album">{{ share.album }} · {{ t("动态相册", "Live album") }}</small>
            <small
              >{{
                sent ? t("接收人 ", "To ") + share.recipient : t("来自 ", "From ") + share.sender
              }}
              ·
              {{
                new Date(share.created).toLocaleDateString(t("zh-CN", "en-US"), {
                  timeZone: lib.zone,
                })
              }}</small
            >
            <SharePanel :item="share" @refresh="refresh()" />
          </article>
        </div>
      </template>
      <template v-else-if="route.name === 'albums' && !current">
        <div class="tools album-tools">
          <h2 class="section-heading">{{ t("自动相册", "Automatic albums") }}</h2>
          <OriginalActions :items="[]" @changed="refresh()" />
          <FaceEditor @changed="refresh()" />
          <button @click="indexing?.open()"><ScanSearch />{{ titles.analysis }}</button>
          <button class="primary" @click="show('create')"><Plus />{{ titles.create }}</button>
        </div>
        <div class="auto">
          <button
            v-for="section in sections.slice(0, 3)"
            :key="section.kind"
            :class="section.kind"
            @click="byKind(section.kind).length ? documentScroll(section.kind) : indexing?.open()"
          >
            <component :is="section.icon" :size="26" /><span
              >{{ section.name
              }}<small>{{ byKind(section.kind).length }} {{ t("组", "groups") }}</small></span
            ><ChevronRight />
          </button>
        </div>
        <SemanticSearch @changed="refresh()" @open="openRanked" />
        <VisualSearch @changed="refresh()" @open="open" />
        <LocalPlaces
          @changed="refresh()"
          @open="(place) => reset(byKind('place').find((g) => g.id === place))"
        />
        <section v-for="section in sections" :id="section.kind" :key="section.kind">
          <h2 v-if="section.kind === 'manual' || byKind(section.kind).length">
            {{ section.name }}
          </h2>
          <div v-if="section.kind === 'manual' && !lib.albums.length" class="empty compact">
            <BookImage :size="40" />
            <h3>{{ t("创建第一本相册", "Create your first album") }}</h3>
            <p>
              {{
                t(
                  "把不同目录的照片和视频放在一起，原件留在原处。",
                  "Collect photos and videos across folders without moving originals.",
                )
              }}
            </p>
            <button @click="show('create')"><Plus />{{ titles.create }}</button>
          </div>
          <ul v-if="section.kind === 'folder'" class="folder-tree">
            <FolderBranch
              v-for="entry in folderChildren.get('')"
              :key="entry.id"
              :node="entry"
              :children="folderChildren"
              :expand-label="t('展开或折叠', 'Toggle')"
              :source="lib.sources.find((s) => s.id === entry.items[0]?.source)?.root"
              @open="reset"
            />
          </ul>
          <div v-else class="cards">
            <button
              v-for="group in byKind(section.kind)"
              :key="group.id"
              class="card"
              @click="reset(group)"
            >
              <span class="cover" :class="{ portrait: group.kind === 'person' }">
                <MediaView
                  v-if="group.image"
                  :key="identity(group.image)"
                  :item="group.image"
                  :crop="group.crop"
                /><BookImage v-else :size="32" />
              </span>
              <strong>{{ group.name }}</strong>
              <small v-if="group.rule" class="ellipsis"
                >{{ t("条件", "Rule") }} · {{ group.rule }}</small
              >
              <small
                >{{ group.items.length }}
                {{ t("项", group.items.length === 1 ? "item" : "items") }}</small
              >
            </button>
          </div>
        </section>
      </template>
      <template v-else>
        <div v-if="current" class="tools">
          <button :aria-label="t('返回', 'Back')" @click="adding ? reset(current) : reset()">
            <ArrowLeft />
          </button>
          <h2 class="section-heading">
            {{ adding ? t("添加到 ", "Add to ") : "" }}{{ current.name }}
          </h2>
          <template v-if="!adding">
            <button v-if="current.kind === 'person'" @click="show('person')">
              <Pencil />{{ titles.person }}
            </button>
            <button
              v-if="current.kind === 'person' && byKind('person').length > 1"
              @click="show('merge')"
            >
              {{ titles.merge }}
            </button>
            <template v-if="current.kind === 'manual'">
              <PhotoDetails :items="[]" :album="current" @changed="refresh()" />
              <button :title="titles.rename" :aria-label="titles.rename" @click="show('rename')">
                <Pencil />
              </button>
              <button :title="titles.delete" :aria-label="titles.delete" @click="show('delete')">
                <Trash2 />
              </button>
              <button
                v-if="!current.rule"
                @click="
                  reset(current);
                  adding = true;
                "
              >
                <ImagePlus />{{ t("添加照片", "Add photos") }}
              </button>
            </template>
            <button
              v-if="
                !selection.length && (current.kind === 'manual' || (visible.length && !lib.next))
              "
              @click="show('share')"
            >
              <Share2 />{{ t("共享", "Share") }}
            </button>
          </template>
        </div>
        <div v-if="lib.sources.length" class="tools">
          <template v-if="selection.length">
            <button :aria-label="t('取消选择', 'Deselect')" @click="selected = []"><X /></button>
            <b>{{ t("已选 ", "Selected ") }}{{ selection.length }}</b>
            <button v-if="adding" class="primary" :disabled="saving" @click="save('include')">
              <Plus />{{ titles.add }}
            </button>
            <template v-else>
              <button @click="save('favorite')" :disabled="saving">
                <Heart />{{
                  selection.every((a) => a.favorite)
                    ? t("取消收藏", "Unfavorite")
                    : t("收藏", "Favorite")
                }}
              </button>
              <button @click="privacy?.open(selection)">
                <ShieldCheck />{{ t("隐私保护", "Protect") }}
              </button>
              <OriginalActions :items="selection" @changed="refresh()" />
              <PhotoDetails
                :items="selection"
                :album="current?.kind === 'manual' ? current : undefined"
                @changed="refresh()"
                @similar="findSimilar"
              />
              <button @click="show('tag')"><Tags />{{ titles.tag }}</button>
              <template v-if="current?.kind === 'person'">
                <button @click="show('split')">{{ titles.split }}</button>
                <button v-if="byKind('person').length > 1" @click="show('move')">
                  {{ titles.move }}
                </button>
                <button @click="show('ignore')">{{ titles.ignore }}</button>
              </template>
              <button
                v-if="current?.kind === 'manual' && !current.rule"
                :disabled="saving"
                @click="save('remove')"
              >
                {{ t("移出相册", "Remove from album") }}
              </button>
              <button @click="show(manual.length ? 'add' : 'create')">
                <ImagePlus />{{ titles.add }}
              </button>
              <ShareLinks
                v-if="selection.length === 1 && allowed(selection[0]!)"
                :asset="selection[0]"
              />
              <button class="primary" @click="show('share')">
                <Share2 />{{ t("共享", "Share") }}
              </button>
            </template>
          </template>
          <template v-else>
            <div class="segment">
              <button
                v-for="(title, key) in {
                  all: t('全部', 'All'),
                  photo: t('照片', 'Photos'),
                  video: t('视频', 'Videos'),
                }"
                :key="key"
                :aria-pressed="filter === key"
                @click="filter = key"
              >
                {{ title }}
              </button>
            </div>
            <div class="segment" :aria-label="t('时间粒度', 'Time scale')">
              <button
                v-for="(title, key) in periods"
                :key="key"
                :aria-pressed="period === key"
                @click="period = key"
              >
                {{ title }}
              </button>
            </div>
            <select v-if="lib.sources.length > 1" v-model="source" :aria-label="titles.folders">
              <option value="">{{ t("所有目录", "All folders") }}</option>
              <option v-for="s in lib.sources" :key="s.id" :value="s.id">{{ s.root }}</option>
            </select>
            <PhotoImport v-if="!current" @changed="refresh()" />
            <button
              v-if="!current && !similarTo && lib.items.some((x) => x.detail?.visual)"
              :aria-pressed="collapseSimilar"
              :aria-label="t('折叠相似照片', 'Stack similar photos')"
              :title="t('折叠相似照片', 'Stack similar photos')"
              @click="collapseSimilar = !collapseSimilar"
            >
              <Layers />
            </button>
            <PhotoFilters v-model="query" :candidates="browseResults" />
            <label class="search"
              ><Search :size="16" /><input
                v-model="query"
                type="search"
                :placeholder="t('搜索照片、人物或地点', 'Search photos, people or places')"
                :aria-label="t('搜索', 'Search')"
            /></label>
            <button
              v-if="!current"
              :title="t('添加目录', 'Add folder')"
              :aria-label="t('添加目录', 'Add folder')"
              :disabled="busy || saving"
              @click="folder()"
            >
              <FolderPlus />
            </button>
          </template>
        </div>
        <div v-if="!lib.sources.length && !busy && !loadFailed" class="empty">
          <Images :size="50" />
          <h2>{{ t("添加照片和视频", "Add photos and videos") }}</h2>
          <p>
            {{
              t(
                "可以逐个添加多个目录。勾选「读取原件」即可浏览照片和视频，勾选「后台处理」可自动生成缩略图。",
                "Add one or more folders. Choose “Read originals” to browse and “Background processing” for automatic thumbnails.",
              )
            }}
          </p>
          <button class="primary" :disabled="saving" @click="folder()">
            <FolderPlus />{{ t("添加目录", "Add folder") }}
          </button>
        </div>
        <template v-else>
          <div v-if="limitedFolders.length" class="context-bar line">
            <span>
              {{ t("带锁的文件需要原件权限。", "Locked files need original access.") }}
              {{ permissionHint }} {{ renewalNote }}
            </span>
            <button
              :disabled="saving || busy"
              @click="
                limitedFolders.length === 1
                  ? folder({ initialPath: limitedFolders[0]?.root })
                  : show('folders')
              "
            >
              {{ limitedFolders.length === 1 ? t("重新授权", "Review access") : titles.folders }}
            </button>
          </div>
          <div v-if="limited" class="context-bar">
            {{ t("当前结果已过滤", "Filtered from these results") }} {{ screened.hidden }} ·
            {{ t("文件大小", "File size") }} {{ screened.sizeHits }} · {{ t("像素", "Pixels") }}
            {{ screened.pixelHits }} ·
            {{ t("尺寸未知，仅按大小判断", "Unknown dimensions, file size only") }}
            {{ screened.unknown }}
            <template v-if="lib.next || lib.skipped">
              · {{ t("仅统计已加载项", "Loaded items only") }}</template
            >
          </div>
          <div v-if="!visible.length && !busy && !(limited && lib.next)" class="empty">
            <Images :size="40" />
            <h3>
              {{
                lib.sources.some((s) => !s.completed)
                  ? t("正在等待索引", "Waiting for indexing")
                  : t("暂无匹配的照片或视频", "No matching photos or videos")
              }}
            </h3>
          </div>
          <div v-if="openedResult" class="line context-bar">
            {{ t("授权搜索结果", "Authorized search results")
            }}<button @click="reset()">{{ t("显示全部", "Show all") }}</button>
          </div>
          <div v-if="similarTo" class="line context-bar">
            {{ t("按画面相似度排列", "Ranked by visual similarity")
            }}<button @click="reset()">{{ t("清除", "Clear") }}</button>
          </div>
          <Timeline
            v-model="selected"
            :items="visible"
            :collapse="collapseSimilar && !current && !similarTo"
            :period="period"
            :flat="
              !!similarTo || (!adding && (current?.order === 'name' || current?.order === 'rating'))
            "
            :more="!!lib.next && !lib.loading && !busy"
            @open="open"
            @load="loadMore"
          />
          <button class="link" v-if="lib.next" :disabled="lib.loading" @click="loadMore">
            {{ lib.loading ? t("加载中…", "Loading…") : t("加载更多", "Load more") }}
          </button>
        </template>
      </template>
    </main>
  </AppSidebarLayout>
  <IndexSettings
    ref="indexing"
    @changed="refresh()"
    @navigate="show"
    @failed="showFailed"
    @review="privacy?.open()"
  />
  <dialog
    ref="lightbox"
    class="viewer"
    @close="
      focus = '';
      rankedOrder = undefined;
    "
    @keydown.left="step(-1)"
    @keydown.right="step(1)"
  >
    <template v-if="active">
      <div class="bar">
        <strong>{{ label(active) }}</strong>
        <FaceEditor
          v-if="'key' in active && !video(active) && lib.access(active) === 'original'"
          :item="active"
          @changed="refresh()"
        />
        <PhotoDetails
          v-if="'key' in active"
          :items="[active]"
          :album="current?.kind === 'manual' ? current : undefined"
          compact
          @changed="refresh()"
          @similar="findSimilar"
        />
        <button
          v-if="
            (!('id' in active) || active.download !== false) &&
            !video(active) &&
            ['original', 'shared'].includes(lib.access(active))
          "
          class="original"
          @click="original = !original"
        >
          {{ original ? t("高清预览", "Preview") : t("查看原图", "Original") }}</button
        ><span>{{ index + 1 }} / {{ viewing.length }}</span
        ><button :aria-label="t('关闭', 'Close')" @click="lightbox?.close()"><X /></button>
      </div>
      <MediaView :key="identity(active)" :item="active" :original="original" full>
        <template #access>
          <div v-if="activeFolder" class="permission">
            <h2>{{ t("需要原件读取权限", "Original access required") }}</h2>
            <strong :title="activeFolder.root">{{ activeFolder.root }}</strong>
            <p>{{ permissionHint }} {{ renewalNote }}</p>
            <button
              class="primary"
              :disabled="saving || busy"
              @click="folder({ initialPath: activeFolder.root })"
            >
              {{ t("重新授权此目录", "Review folder access") }}
            </button>
          </div>
        </template>
      </MediaView>
      <button
        class="prev"
        :aria-label="t('上一个', 'Previous')"
        :disabled="index === 0"
        @click="step(-1)"
      >
        <ChevronLeft />
      </button>
      <button
        class="next"
        :aria-label="t('下一个', 'Next')"
        :disabled="index === viewing.length - 1"
        @click="step(1)"
      >
        <ChevronRight />
      </button>
    </template>
  </dialog>
  <dialog ref="overlay" :aria-label="titles[mode]" @cancel="saving && $event.preventDefault()">
    <form @submit.prevent="save()">
      <div class="line">
        <h2>{{ titles[mode] }}</h2>
        <button
          type="button"
          :aria-label="t('关闭', 'Close')"
          :disabled="saving"
          @click="overlay?.close()"
        >
          <X />
        </button>
      </div>
      <template v-if="mode === 'folders'">
        <p>
          {{
            t(
              "逐个添加目录。文件管理的“相册”库会合并显示这些目录。",
              "Add folders individually. Files shows them together in the Photos library.",
            )
          }}
        </p>
        <p v-if="lib.sources.some((s) => !s.media)">{{ permissionHint }} {{ renewalNote }}</p>
        <div v-for="s in lib.sources" :key="s.id" class="folder">
          <div>
            <strong :title="s.root">{{ s.root }}</strong>
            <small
              >{{
                s.derive
                  ? t("后台生成已开启", "Background enabled")
                  : t("未授权后台生成", "Background off")
              }}
              ·
              {{
                s.largeVideo ? t("大视频", "Large videos") : t("上限 128 MiB", "128 MiB limit")
              }}</small
            >
            <small
              >{{
                s.media
                  ? t("原件预览", "Original access")
                  : s.preview
                    ? t("小图预览", "Small previews")
                    : t("仅索引", "Index only")
              }}
              ·
              {{
                s.derive
                  ? t("后台已授权", "Background enabled")
                  : t("后台未授权", "Background disabled")
              }}
              ·
              {{
                s.failures
                  ? t("索引失败", "Index failed")
                  : !s.completed
                    ? t("等待索引", "Pending")
                    : s.count + t(" 项", " items")
              }}</small
            >
            <small
              >{{ t("授权至 ", "Expires ")
              }}{{
                new Date(s.expires).toLocaleString(t("zh-CN", "en-US"), { timeZone: lib.zone })
              }}</small
            >
          </div>
          <button
            v-if="!s.media || !s.derive || !s.largeVideo"
            type="button"
            :disabled="saving || busy"
            @click="folder({ initialPath: s.root })"
          >
            {{ t("重新授权", "Review access") }}
          </button>
          <button
            type="button"
            :title="t('重新索引', 'Reindex')"
            :aria-label="t('重新索引', 'Reindex')"
            :disabled="saving || busy"
            @click="folder({ reindex: s.id })"
          >
            <RefreshCw />
          </button>
          <button
            type="button"
            :title="titles.disconnect"
            :aria-label="titles.disconnect"
            :disabled="saving"
            @click="show('disconnect', s.id)"
          >
            <Unlink />
          </button>
        </div>
        <button type="button" class="primary" :disabled="saving || busy" @click="folder()">
          <FolderPlus />{{ t("添加目录", "Add folder") }}
        </button>
      </template>
      <template v-else-if="mode === 'analysis'">
        <p>
          {{
            t(
              "仅分析允许读取原件的照片，并读取拍摄时间。保持窗口打开，浏览器会使用本机 CPU 逐张计算。",
              "Keep the window open. The browser uses your CPU to analyze authorized photos and read capture dates.",
            )
          }}
        </p>
        <label
          ><input v-model="options.people" type="checkbox" :disabled="saving" />{{
            t(
              "人物 · 在相册中保存人脸特征并归类",
              "People · save face descriptors and group matches",
            )
          }}</label
        >
        <label
          ><input v-model="options.scene" type="checkbox" :disabled="saving" />{{
            t("色彩与光线", "Color and light")
          }}</label
        >
        <label
          ><input v-model="options.place" type="checkbox" :disabled="saving" />{{
            t(
              "地点 · 按照片 GPS 坐标分组（约 0.1°）",
              "Places · group photo GPS coordinates by 0.1°",
            )
          }}</label
        >
        <small
          >{{ t("待分析 ", "Pending ") }}{{ candidates.length }}
          {{
            t(
              "张。结果仅自己可见，人物可能归错。",
              "photos. Private results may contain incorrect matches.",
            )
          }}</small
        >
        <button v-if="!saving" type="button" class="link" @click="show('clear')">
          {{ titles.clear }}
        </button>
      </template>
      <template v-else-if="mode === 'merge' || mode === 'move'">
        <p>
          {{
            mode === "merge"
              ? t("将此人物的全部照片归入所选人物。", "Merge all photos into the selected person.")
              : t("将所选照片中的此人重新归类。", "Reassign this person in selected photos.")
          }}
        </p>
        <p v-if="mode === 'merge' && current">
          {{ current.name }} → {{ byKind("person").find((p) => p.id === mergeTarget)?.name }} ·
          {{ t("同框照片", "Shared photos") }}
          {{ current.items.filter((item) => item.people.some((p) => p.id === mergeTarget)).length }}
          {{
            t(
              "。保留所有人脸框，可在人物管理中撤销上一次操作。",
              ". All boxes are retained. Undo the last edit in Manage people.",
            )
          }}
        </p>
        <select v-model="mergeTarget" :aria-label="titles[mode]">
          <option
            v-for="person in byKind('person').filter((p) => p.id !== current?.id)"
            :key="person.id"
            :value="person.id"
          >
            {{ person.name }} · {{ person.id.slice(0, 6) }}
          </option>
        </select>
      </template>
      <p v-else-if="mode === 'ignore'">
        {{
          t("移除所选照片中的此人物标记？原件保留。", "Remove this face match from the selection?")
        }}
      </p>
      <p v-else-if="mode === 'unpublish'">
        {{
          t(
            "该用户将不能再通过此相册查看已有或后续照片。",
            "This recipient will lose access to current and future album items.",
          )
        }}
      </p>
      <p v-else-if="mode === 'clear'">
        {{
          t(
            "将清除所有人脸特征、人物名称、场景、拍摄时间和位置分组。手动相册与原件保留。",
            "Delete face descriptors, names, scenes, capture dates and places. Manual albums and originals remain.",
          )
        }}
      </p>
      <p v-else-if="mode === 'disconnect'">
        {{
          t(
            "将移除该目录的索引、相册引用和所有共享。磁盘上的原件保留。",
            "Remove this folder’s index, album entries and shares. Originals stay on disk.",
          )
        }}
      </p>
      <p v-else-if="mode === 'delete'">
        {{
          t(
            "删除相册并撤回动态共享？原件与单项共享将保留。",
            "Delete this album and stop live sharing? Originals and individual shares remain.",
          )
        }}
      </p>
      <p v-else-if="mode === 'revoke'">
        {{
          t(
            "撤回后对方将无法再读取此项，已经保存的副本仍会保留。",
            "Block further access? Copies already saved will remain.",
          )
        }}
      </p>
      <template v-else-if="mode === 'add'">
        <select v-model="target" :aria-label="titles.add">
          <option v-for="album in manual" :key="album.id" :value="album.id">
            {{ album.name }}
          </option>
        </select>
        <button type="button" class="link" @click="show('create')">
          <Plus />{{ titles.create }}
        </button>
      </template>
      <template v-else>
        <label v-if="mode === 'share' && current?.kind === 'manual' && !selection.length">
          <input type="checkbox" v-model="dynamic" />{{
            t("动态共享整本相册", "Share entire live album")
          }}
        </label>
        <p v-if="mode === 'share' && lib.next && !selection.length">
          {{
            t(
              "还有照片未载入。动态共享包含未载入的成员，单独共享请先选中照片。",
              "Live sharing includes items still loading. Select specific photos to share only those.",
            )
          }}
        </p>
        <p v-if="mode === 'share' && dynamic && current?.rule">
          {{
            t(
              "只同步当前授权目录。修改条件、标签或识别结果可能自动公开更多照片。",
              "Only current folders are included. Changes to rules, labels or analysis may share more items.",
            )
          }}
        </p>
        <ShareOptions
          v-if="mode === 'share'"
          v-model="shareOptions"
          :dynamic="dynamic"
          :count="draft.length"
        />
        <small v-if="mode === 'share' && !draft.every(allowed)">
          {{ t("所选项目需要原件预览权限。", "Selected items require original access.") }}
        </small>
        <label v-if="mode === 'tag'"
          ><input type="checkbox" v-model="untag" />{{
            t("从选择中移除此标签", "Remove tag from selection")
          }}</label
        >
        <input
          v-model="name"
          required
          :disabled="saving"
          :maxlength="mode === 'share' ? 128 : 80"
          :aria-label="titles[mode]"
          :placeholder="
            mode === 'share'
              ? t('输入接收方用户名', 'Recipient username')
              : mode === 'person'
                ? t('人物姓名', 'Person name')
                : t('相册名称', 'Album name')
          "
        />
        <template v-if="mode === 'create' && !draft.length">
          <input
            v-model="rule"
            :placeholder="t('条件相册 · 关键词（可选）', 'Smart album keywords (optional)')"
            maxlength="128"
          />
          <small>{{
            t(
              "留空则手动添加。条件按路径、人物、场景、地点或标签自动匹配。空格同时匹配，- 排除，★ 表示收藏，rating:4 表示至少四星。",
              "Blank for manual albums. Match path, person, scene, place or tag. Use - to exclude, ★ for favorites and rating:4 for four stars or more.",
            )
          }}</small>
        </template>
      </template>
      <small v-if="saving && progress">{{ progress }}</small>
      <footer v-if="mode !== 'folders'">
        <button v-if="mode === 'analysis' && saving" type="button" @click="controller?.abort()">
          {{ t("停止", "Stop") }}
        </button>
        <button v-else type="button" :disabled="saving" @click="overlay?.close()">
          {{ t("取消", "Cancel") }}
        </button>
        <button
          :class="destructive ? 'danger' : 'primary'"
          :disabled="!canSubmit || saving || busy"
        >
          {{
            mode === "analysis"
              ? t("开始分析", "Start analysis")
              : mode === "share"
                ? t("发布共享", "Share")
                : destructive
                  ? titles[mode]
                  : t("确定", "OK")
          }}
        </button>
      </footer>
    </form>
  </dialog>
</template>
