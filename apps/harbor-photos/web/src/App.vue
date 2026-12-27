<script setup lang="ts">
import { computed, ref, reactive, watch, nextTick, onBeforeUnmount } from "vue";
import { RouterLink, useRoute } from "vue-router";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import {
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
  Check,
  Album,
  Inbox,
  ChevronLeft,
  ChevronRight,
  ImagePlus,
  Send,
} from "lucide-vue-next";
import { choose } from "./sources";
import {
  client,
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
import MediaView from "./MediaView.vue";

const route = useRoute();
const theme = bindModuleTheme(client);
const lib = useLibrary();
const t = lib.t;
const nav = computed(() => [
  { key: "photos", name: t("照片", "Photos"), icon: Images },
  { key: "albums", name: t("相册", "Albums"), icon: BookImage },
  { key: "shared", name: t("共享", "Sharing"), icon: Users },
]);
const sections = computed(
  () =>
    [
      { kind: "person", name: t("人物", "People"), icon: ScanFace },
      { kind: "scene", name: t("场景", "Scenes"), icon: Mountain },
      { kind: "place", name: t("地点", "Places"), icon: MapPin },
      { kind: "manual", name: t("我的相册", "My albums"), icon: Album },
    ] as const,
);
function documentScroll(id: string) {
  document.getElementById(id)?.scrollIntoView({ block: "start" });
}
const busy = ref(true);
const error = ref("");
const message = ref("");
const filter = ref("all");
const source = ref("");
const query = ref("");
const sent = ref(false);
const selected = ref<string[]>([]);
const groupKey = ref("");
const groups = computed(() => groupsOf(lib.items, lib.albums, t));
const byKind = (kind: Kind) => groups.value.filter((g) => g.kind === kind);
const current = computed(() => groups.value.find((g) => g.kind + g.id === groupKey.value));
const adding = ref(false);
const shares = computed(() => lib.shares.filter((x) => x.sent === sent.value));
const visible = computed(() =>
  (adding.value
    ? lib.items.filter((item) => !item.albums.includes(current.value?.id ?? ""))
    : (current.value?.items ?? lib.items)
  ).filter(
    (item) =>
      (!source.value || source.value === item.source) &&
      (filter.value === "all" || video(item) === (filter.value === "video")) &&
      [item.path, ...item.people.map((p) => p.name ?? ""), item.place ?? ""]
        .join(" ")
        .toLowerCase()
        .includes(query.value.trim().toLowerCase()),
  ),
);
const selection = computed(() => visible.value.filter((x) => selected.value.includes(identity(x))));
const days = computed(() => {
  const result = new Map<string, Asset[]>();
  const format = new Intl.DateTimeFormat(t("zh-CN", "en-US"), {
    dateStyle: "long",
    timeZone: lib.zone,
  });
  for (const item of visible.value) {
    const key = format.format(item.taken ?? item.modified);
    if (!result.has(key)) result.set(key, []);
    result.get(key)!.push(item);
  }
  return result;
});
const overlay = ref<HTMLDialogElement>();
const lightbox = ref<HTMLDialogElement>();
const focus = ref("");
const viewing = computed<Media[]>(() =>
  route.name === "shared" ? shares.value.filter((x) => x.info) : visible.value,
);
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
    "请在选择文件夹时勾选「允许在使用应用时读取照片和视频原件」，然后点击「选择」。",
    "In the folder picker, allow the app to read original photos and videos, then confirm.",
  ),
);
const renewalNote = computed(() =>
  lib.items.some(
    (item) => item.albums.length && lib.sources.some((s) => s.id === item.source && !s.media),
  )
    ? t(
        "重新授权会重建该目录的索引，需要将其中的照片重新加入手动相册。",
        "Renewing access rebuilds the folder index. Add its photos back to manual albums afterward.",
      )
    : "",
);
watch(active, (item) => {
  if (!item) lightbox.value?.close();
});
function open(item: Media) {
  focus.value = identity(item);
  lightbox.value?.showModal();
}
function step(delta: number) {
  const item = viewing.value[index.value + delta];
  if (item) focus.value = identity(item);
}
function reset(group?: Group) {
  groupKey.value = group ? group.kind + group.id : "";
  adding.value = false;
  filter.value = "all";
  source.value = "";
  query.value = "";
  selected.value = [];
  message.value = "";
  error.value = "";
  document.querySelector("main")?.scrollTo(0, 0);
}
watch([filter, source, query], () => (selected.value = []));
watch(
  () => route.name,
  () => {
    reset();
    void refresh(true);
  },
);
let timer: ReturnType<typeof setInterval>;
let refreshQueued = false;
async function refresh(force = true) {
  if (busy.value) {
    refreshQueued ||= force;
    return;
  }
  busy.value = true;
  try {
    await lib.refresh(force, route.name === "shared");
    if (!lib.sources.some((s) => s.id === source.value)) source.value = "";
    selected.value = selection.value.map(identity);
    if (!current.value) adding.value = false;
    error.value = "";
  } catch {
    lib.items = [];
    lib.shares = [];
    lib.sources = [];
    lib.albums = [];
    selected.value = [];
    error.value = t("无法读取媒体库，请刷新重试。", "Unable to load your library. Try refreshing.");
  } finally {
    busy.value = false;
    if (refreshQueued) {
      refreshQueued = false;
      void refresh();
    }
  }
}
void client
  .ready()
  .then(async (ctx) => {
    theme.initialize(ctx);
    lib.en = ctx.locale?.startsWith("en") ?? false;
    lib.zone = ctx.timeZone ?? "UTC";
    busy.value = false;
    await refresh();
    timer = setInterval(() => {
      if (!document.hidden && !overlay.value?.open) void refresh(false);
    }, 15000);
  })
  .catch(() => {
    busy.value = false;
    error.value = t("无法连接桌面", "Desktop unavailable");
  });
onBeforeUnmount(() => {
  clearInterval(timer);
  controller?.abort();
  theme.stop();
  client.destroy();
});
type Mode =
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
const problem = ref("");
const saving = ref(false);
const progress = ref("");
const options = reactive({ scene: false, people: false, place: false });
let controller: AbortController | undefined;
async function show(action: Mode, id = "") {
  mode.value = action;
  target.value = id;
  name.value = action === "rename" ? (current.value?.name ?? "") : "";
  problem.value = "";
  progress.value = "";
  message.value = "";
  draft.value = selection.value.length ? selection.value : action === "share" ? visible.value : [];
  if (action === "add") target.value = lib.albums[0]?.id ?? "";
  await nextTick();
  overlay.value?.showModal();
  overlay.value?.querySelector<HTMLInputElement>("input:not([type=checkbox])")?.focus();
}
async function folder({ reindex, initialPath }: { reindex?: string; initialPath?: string } = {}) {
  saving.value = true;
  problem.value = "";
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
      message.value = "";
    }
  } catch {
    lightbox.value?.close();
    problem.value = t("目录操作失败，请重新选择。", "Unable to update folder. Choose it again.");
    if (!overlay.value?.open) error.value = problem.value;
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
  const batch = candidates.value;
  controller = new AbortController();
  const signal = controller.signal;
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
  message.value = t("已分析 ", "Analyzed ") + ok + t(" 项，失败 ", ", failed ") + failed;
}
async function edit(action: string, items: Asset[], id?: string) {
  await request("/albums", "POST", {
    action,
    id,
    name: name.value.trim(),
    items: items.map(reference),
  });
  selected.value = [];
  adding.value = false;
}
async function save(action: string = mode.value) {
  if (saving.value) return;
  saving.value = true;
  problem.value = "";
  try {
    if (action === "analysis") await classify();
    else if (action === "disconnect") await request("/sources/" + target.value, "DELETE");
    else if (action === "revoke") await request("/shares/" + target.value, "DELETE");
    else if (action === "share") {
      let published = 0;
      for (const item of draft.value) {
        await request("/shares", "POST", { ...reference(item), recipient: name.value.trim() });
        published++;
        progress.value = published + " / " + draft.value.length;
      }
      selected.value = [];
      message.value = t("已共享给 ", "Shared with ") + name.value.trim();
    } else if (action === "include" || action === "remove")
      await edit(action === "include" ? "add" : "remove", selection.value, current.value?.id);
    else await edit(action, draft.value, target.value || current.value?.id);
    overlay.value?.close();
    await refresh();
  } catch {
    problem.value =
      action === "share"
        ? t(
            "未全部发送。请核对用户名、应用授权和原件权限。",
            "Not all items were sent. Check the username and permissions.",
          )
        : t(
            "操作失败，请检查名称、权限或原件是否可用。",
            "Check the name, permissions or original and try again.",
          );
    if (!overlay.value?.open) error.value = problem.value;
  } finally {
    saving.value = false;
    controller = undefined;
  }
}
const destructive = computed(() =>
  ["delete", "clear", "disconnect", "revoke"].includes(mode.value),
);
const canSubmit = computed(() =>
  mode.value === "analysis"
    ? candidates.value.length > 0
    : destructive.value ||
      (mode.value === "add"
        ? !!target.value
        : !!name.value.trim() && (mode.value !== "share" || draft.value.every(allowed))),
);
</script>
<template>
  <header>
    <nav>
      <RouterLink
        v-for="tab in nav"
        :key="tab.key"
        :to="'/' + tab.key"
        @click="route.name === tab.key && reset()"
      >
        <component :is="tab.icon" :size="19" />{{ tab.name }}
      </RouterLink>
    </nav>
    <aside>
      <button
        :title="t('刷新', 'Refresh')"
        :aria-label="t('刷新', 'Refresh')"
        :disabled="busy"
        @click="refresh()"
      >
        <RefreshCw :class="{ spin: busy }" />
      </button>
      <button :title="titles.folders" :aria-label="titles.folders" @click="show('folders')">
        <FolderCog />
      </button>
    </aside>
  </header>
  <main>
    <p v-if="error" class="notice danger" role="alert">{{ error }}</p>
    <p v-if="message" class="notice" role="status">{{ message }}</p>
    <p v-if="lib.skipped && route.name !== 'shared'" class="notice">
      {{
        t("部分目录暂时无法读取，请检查授权。", "Some folders are unavailable. Check permissions.")
      }}
    </p>
    <template v-if="route.name === 'shared'">
      <div class="tools">
        <div class="segment">
          <button :aria-pressed="!sent" @click="sent = false">
            <Inbox />{{ t("共享给我", "Shared with me") }}
          </button>
          <button :aria-pressed="sent" @click="sent = true">
            <Send />{{ t("我共享的", "Shared by me") }}
          </button>
        </div>
      </div>
      <div v-if="!shares.length && !busy" class="empty">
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
              v-if="sent"
              :title="titles.revoke"
              :aria-label="titles.revoke"
              @click="show('revoke', share.id)"
            >
              <Unlink />
            </button>
          </div>
          <small
            >{{ sent ? t("接收人 ", "To ") + share.recipient : t("来自 ", "From ") + share.sender }}
            ·
            {{
              new Date(share.created).toLocaleDateString(t("zh-CN", "en-US"), {
                timeZone: lib.zone,
              })
            }}</small
          >
        </article>
      </div>
    </template>
    <template v-else-if="route.name === 'albums' && !current">
      <div class="tools">
        <h1>{{ t("自动相册", "Automatic albums") }}</h1>
        <button @click="show('analysis')"><ScanSearch />{{ titles.analysis }}</button>
        <button class="primary" @click="show('create')"><Plus />{{ titles.create }}</button>
      </div>
      <div class="auto">
        <button
          v-for="section in sections.slice(0, 3)"
          :key="section.kind"
          :class="section.kind"
          @click="byKind(section.kind).length ? documentScroll(section.kind) : show('analysis')"
        >
          <component :is="section.icon" :size="26" /><span
            >{{ section.name
            }}<small>{{ byKind(section.kind).length }} {{ t("组", "groups") }}</small></span
          ><ChevronRight />
        </button>
      </div>
      <section v-for="section in sections" :id="section.kind" :key="section.kind">
        <h2 v-if="section.kind === 'manual' || byKind(section.kind).length">{{ section.name }}</h2>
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
        <div class="cards">
          <button
            v-for="group in byKind(section.kind)"
            :key="group.id"
            class="card"
            @click="reset(group)"
          >
            <span class="cover" :class="{ portrait: group.kind === 'person' }">
              <MediaView
                v-if="group.items[0]"
                :key="identity(group.items[0])"
                :item="group.items[0]"
                :crop="
                  group.kind === 'person'
                    ? group.items[0].people.find((p) => p.id === group.id)?.crop
                    : undefined
                "
              /><BookImage v-else :size="32" />
            </span>
            <strong>{{ group.name }}</strong>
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
        <h1>{{ adding ? t("添加到 ", "Add to ") : "" }}{{ current.name }}</h1>
        <template v-if="!adding">
          <button v-if="current.kind === 'person'" @click="show('person')">
            <Pencil />{{ titles.person }}
          </button>
          <template v-if="current.kind === 'manual'">
            <button :title="titles.rename" :aria-label="titles.rename" @click="show('rename')">
              <Pencil />
            </button>
            <button :title="titles.delete" :aria-label="titles.delete" @click="show('delete')">
              <Trash2 />
            </button>
            <button
              @click="
                reset(current);
                adding = true;
              "
            >
              <ImagePlus />{{ t("添加照片", "Add photos") }}
            </button>
          </template>
          <button v-if="visible.length && !selection.length" @click="show('share')">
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
            <button v-if="current?.kind === 'manual'" :disabled="saving" @click="save('remove')">
              {{ t("移出相册", "Remove from album") }}
            </button>
            <button @click="show(lib.albums.length ? 'add' : 'create')">
              <ImagePlus />{{ titles.add }}
            </button>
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
          <select v-if="lib.sources.length > 1" v-model="source" :aria-label="titles.folders">
            <option value="">{{ t("所有目录", "All folders") }}</option>
            <option v-for="s in lib.sources" :key="s.id" :value="s.id">{{ s.root }}</option>
          </select>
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
      <div v-if="!lib.sources.length && !busy && !error" class="empty">
        <Images :size="50" />
        <h2>{{ t("添加照片和视频", "Add photos and videos") }}</h2>
        <p>
          {{
            t(
              "选择一个或多个目录。勾选原件预览后，就能浏览媒体、智能分类和共享。",
              "Choose folders and allow original previews to browse, classify and share media.",
            )
          }}
        </p>
        <button class="primary" :disabled="saving" @click="folder()">
          <FolderPlus />{{ t("添加目录", "Add folder") }}
        </button>
      </div>
      <template v-else>
        <div v-if="limitedFolders.length" class="notice line">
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
        <div v-if="!visible.length && !busy" class="empty">
          <Images :size="40" />
          <h3>
            {{
              lib.sources.some((s) => !s.completed)
                ? t("正在等待索引", "Waiting for indexing")
                : t("暂无匹配的照片或视频", "No matching photos or videos")
            }}
          </h3>
        </div>
        <section v-for="[date, assets] in days" :key="date">
          <h2>
            {{ date }} <small>{{ assets.length }}</small>
          </h2>
          <div class="tiles">
            <article
              v-for="item in assets"
              :key="identity(item)"
              :class="{ chosen: selected.includes(identity(item)) }"
            >
              <button class="tile" :aria-label="item.path" @click="open(item)">
                <MediaView :item="item" />
              </button>
              <label class="check"
                ><input
                  v-model="selected"
                  type="checkbox"
                  :value="identity(item)"
                  :aria-label="t('选择 ', 'Select ') + item.path" /><Check :size="15"
              /></label>
            </article>
          </div>
        </section>
      </template>
    </template>
  </main>
  <dialog
    ref="lightbox"
    class="viewer"
    @close="focus = ''"
    @keydown.left="step(-1)"
    @keydown.right="step(1)"
  >
    <template v-if="active">
      <div class="bar">
        <strong>{{ label(active) }}</strong
        ><span>{{ index + 1 }} / {{ viewing.length }}</span
        ><button :aria-label="t('关闭', 'Close')" @click="lightbox?.close()"><X /></button>
      </div>
      <MediaView :key="identity(active)" :item="active" full>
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
            <strong>{{ s.root }}</strong>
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
            v-if="!s.media"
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
            t("场景 · 按光线和颜色分类", "Scenes · classify by lighting and color")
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
            "删除这本相册？原件和已发布的共享将保留。",
            "Delete this album? Originals and existing shares remain.",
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
          <option v-for="album in lib.albums" :key="album.id" :value="album.id">
            {{ album.name }}
          </option>
        </select>
        <button type="button" class="link" @click="show('create')">
          <Plus />{{ titles.create }}
        </button>
      </template>
      <template v-else>
        <p v-if="mode === 'share'">
          {{ draft.length
          }}{{
            t(
              " 项原件将只读共享给指定的本机账号，可能包含定位信息。后续新增内容不会自动共享。",
              " originals will be shared read-only with this local account. Files may contain GPS data. Future additions stay private.",
            )
          }}
        </p>
        <p v-if="mode === 'share' && !draft.every(allowed)" class="danger">
          {{ t("所选项目需要原件预览权限。", "Selected items require original access.") }}
        </p>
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
      </template>
      <p v-if="progress" role="status">{{ progress }}</p>
      <p v-if="problem" class="danger" role="alert">{{ problem }}</p>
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
