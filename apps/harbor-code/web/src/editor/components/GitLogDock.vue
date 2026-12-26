<script setup lang="ts">
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import type {
  DesktopDevWorkbench,
  DesktopDevGitBranchItem as Branch,
  DesktopDevGitCommitItem as Commit,
  DesktopDevGitCommitDetail as Detail,
  DesktopDevGitCompareResult as CompareResult,
} from "@harbor/desktop-sdk";
import { computed, ref, shallowRef, watch, onBeforeUnmount } from "vue";
import {
  GitBranch,
  Folder,
  ChevronRight,
  ChevronDown,
  Tag,
  Plus,
  CornerDownLeft,
  Search,
  RefreshCw,
  ChevronsDownUp,
  ChevronsUpDown,
  GitCommitHorizontal,
  Files,
  LocateFixed,
  Globe,
  Copy,
  Check,
  ArrowDown,
  LockKeyhole,
  GitCompareArrows,
  X,
} from "lucide-vue-next";
import { useGitMenu } from "../helpers/gitMenu";
import GitChangeTree from "./GitChangeTree.vue";
import { buildCommitGraphLayout } from "../helpers/commitGraph";
import GitSyncBadge from "./GitSyncBadge.vue";
import {
  ancestors,
  outgoingCommits,
  type GitTracking,
  filePatch,
  type GitPatchFile,
} from "../helpers/gitLog";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "gitLog" | "gitBranches" | "gitCommitDetail" | "gitCompare">;
  workspaceId?: string | null;
  revision?: string | number | null;
  writable: boolean;
  actionBusy?: boolean;
  blocked?: string;
  remotes?: boolean;
  compareRequest?: { base: string; target: string; revision: number } | null;
}>();
const emit = defineEmits<{
  checkout: [name: string];
  create: [start?: string];
  preview: [file: GitPatchFile];
  remotes: [];
  "clear-compare": [];
}>();
const menu = useGitMenu();
const branches = shallowRef<Branch[]>([]);
const commits = shallowRef<Commit[]>([]);
const current = ref("");
const headHash = ref("");
const tracking = shallowRef<GitTracking>();
const currentView = computed(() => !branch.value || branch.value.isCurrent);
const outgoing = computed(() => {
  const tip = branches.value.find((b) => b.isRemote && b.name === tracking.value?.upstream);
  return outgoingCommits(
    ancestors(commits.value, headHash.value),
    tracking.value,
    tip?.commitShortHash,
  );
});
const detail = shallowRef<Detail>();
const selected = ref("");
const path = ref("");
const branchQuery = ref("");
const query = ref("");
const pane = ref("branches");
const collapsed = ref(new Set<string>());
const busy = ref(false);
const loading = ref(false);
const error = ref("");
const detailError = ref("");
const copied = ref("");
const active = ref("");
const compareState = shallowRef<CompareResult | null>(null);
const compareLoading = ref(false);
const compareError = ref("");
const compareSide = ref<"target" | "base">("target");
const compareDetailTab = ref<"files" | "commit">("files");
const comparePath = ref("");
const isComparing = computed(() => Boolean(props.compareRequest));
let compareGeneration = 0;

async function runCompare(baseRef: string, targetRef: string) {
  const id = props.workspaceId;
  const token = ++compareGeneration;
  compareLoading.value = true;
  compareError.value = "";
  compareState.value = null;
  comparePath.value = "";
  compareSide.value = "target";
  compareDetailTab.value = "files";
  void choose("");
  if (!id) {
    compareLoading.value = false;
    return;
  }
  try {
    const result = await props.api.gitCompare(id, baseRef, targetRef, 120);
    if (token !== compareGeneration) return;
    compareState.value = result;
    const initialCommits =
      result.commitsOnlyInTarget.length > 0 ? result.commitsOnlyInTarget : result.commitsOnlyInBase;
    if (result.commitsOnlyInTarget.length === 0 && result.commitsOnlyInBase.length > 0) {
      compareSide.value = "base";
    }
    if (initialCommits[0]) {
      void choose(initialCommits[0].hash);
    }
  } catch (e) {
    if (token === compareGeneration) {
      compareError.value = e instanceof Error ? e.message : "分支对比失败";
    }
  } finally {
    if (token === compareGeneration) compareLoading.value = false;
  }
}

function exitCompare() {
  compareGeneration++;
  compareState.value = null;
  compareError.value = "";
  comparePath.value = "";
  emit("clear-compare");
}

function previewCompareFile(name: string) {
  const result = compareState.value;
  if (!result) return;
  comparePath.value = name;
  emit("preview", {
    path: name,
    hash: `${result.baseRef}..${result.targetRef}`,
    diff: filePatch(result.diff, name),
    truncated: result.truncated,
  });
}
const items = computed(() => {
  const list = branches.value.map((branch) => ({
    ...branch,
    key: (branch.isRemote ? "remote:" : "local:") + branch.name,
    tag: false,
  }));
  for (const item of commits.value)
    for (const name of item.refs) {
      if (!name.startsWith("tag: ")) continue;
      list.push({
        key: name,
        name: name.slice(5),
        tag: true,
        isRemote: false,
        isCurrent: false,
        commitShortHash: item.shortHash,
        upstream: null,
        checkedOutWorkspacePath: null,
      });
    }
  return list;
});
const branch = computed(() => items.value.find((item) => item.key === active.value));
const groups = computed(() => {
  const result = new Map<string, typeof items.value>();
  for (const item of items.value) {
    if (!item.name.toLowerCase().includes(branchQuery.value.trim().toLowerCase())) continue;
    const group = item.tag ? "标签" : item.isRemote ? "远程/" + item.name.split("/")[0] : "本地";
    if (!result.has(group)) result.set(group, []);
    result.get(group)!.push(item);
  }
  return Array.from(result, ([name, rows]) => ({ name, rows }));
});
function toggle(name: string) {
  if (!collapsed.value.delete(name)) collapsed.value.add(name);
}
const canCheckout = computed(
  () =>
    branch.value &&
    !branch.value.isCurrent &&
    !branch.value.isRemote &&
    !branch.value.tag &&
    !branch.value.checkedOutWorkspacePath,
);
const compareCommits = computed(() => {
  if (!compareState.value) return [];
  return compareSide.value === "target"
    ? compareState.value.commitsOnlyInTarget
    : compareState.value.commitsOnlyInBase;
});
const compareFiles = computed(() => [
  {
    id: "compare-changed",
    label: "分支文件差异",
    files: (compareState.value?.filesChanged ?? []).map((item) => ({
      key: item.path,
      path: item.path,
      badge: item.status,
    })),
  },
]);
const graph = computed(() =>
  buildCommitGraphLayout(
    isComparing.value
      ? compareCommits.value
      : ancestors(commits.value, branch.value?.commitShortHash ?? headHash.value),
    {
      rowHeight: 28,
    },
  ),
);
const rows = computed(() => {
  const match = query.value.trim().toLowerCase();
  return graph.value.rows.filter(
    ({ commit: c }) =>
      !match ||
      [c.subject, c.authorName, c.authorEmail, c.hash, ...c.refs, date(c.committedAt)].some(
        (value) => value.toLowerCase().includes(match),
      ),
  );
});
const files = computed(() => [
  {
    id: "changed",
    label: "变更",
    files: (detail.value?.filesChanged ?? []).map((name) => ({ key: name, path: name, badge: "" })),
  },
]);
function date(value: string) {
  return formatDesktopDateTime(value, { includeSeconds: false, includeZoneLabel: false });
}
function preview(name: string) {
  const item = detail.value;
  if (!item) return;
  path.value = name;
  emit("preview", {
    path: name,
    hash: item.shortHash,
    diff: filePatch(item.diff, name),
    truncated: item.truncated,
  });
}
let generation = 0;
let selection = 0;
let tipDetail: Detail | undefined;
async function choose(hash: string) {
  const id = props.workspaceId;
  const token = ++selection;
  selected.value = hash;
  path.value = "";
  detail.value = undefined;
  detailError.value = "";
  loading.value = !!hash;
  if (!id || !hash) return;
  try {
    const value = tipDetail?.hash === hash ? tipDetail : await props.api.gitCommitDetail(id, hash);
    if (token === selection) detail.value = value;
  } catch (e) {
    if (token === selection)
      detailError.value = e instanceof Error ? e.message : "读取提交详情失败";
  } finally {
    if (token === selection) loading.value = false;
  }
}
function focusCommit(hash: string) {
  pane.value = "detail";
  if (isComparing.value) compareDetailTab.value = "commit";
  void choose(hash);
}
const nextParent = computed(() =>
  graph.value.rows
    .flatMap((row) => row.commit.parents)
    .find((hash) => !commits.value.some((commit) => commit.hash === hash)),
);
async function load(key: string, refresh = false, more = false) {
  const id = props.workspaceId;
  const token = ++generation;
  const previous = selected.value;
  if (!more) {
    active.value = key;
    void choose("");
  }
  busy.value = true;
  error.value = "";
  try {
    if (refresh) {
      branches.value = [];
      commits.value = [];
      current.value = "";
      tracking.value = undefined;
      headHash.value = "";
      tipDetail = undefined;
      if (!id) return;
      const [refs, log] = await Promise.all([props.api.gitBranches(id), props.api.gitLog(id, 300)]);
      if (token !== generation) return;
      branches.value = refs.items;
      current.value = log.branch ?? refs.current ?? "";
      if (current.value && (!refs.current || refs.current === current.value)) {
        tracking.value = { upstream: log.upstream, ahead: log.ahead, behind: log.behind };
      }
      headHash.value = log.items[0]?.hash ?? "";
      commits.value = log.items;
      if (!branch.value) active.value = "";
    }
    if (!id) return;
    const tip = branch.value?.commitShortHash;
    // 其他分支可能在 HEAD 日志之外。按需读取其提交，不检出或修改工作区。
    let missing = more
      ? nextParent.value
      : tip && !commits.value.some((c) => c.hash.startsWith(tip))
        ? tip
        : undefined;
    for (let count = 0; missing && count < (more ? 8 : 1); count++) {
      const item: Detail = await props.api.gitCommitDetail(id, missing);
      if (token !== generation) return;
      if (!more) tipDetail = item;
      const { hash, shortHash, parents, subject, authorName, authorEmail, committedAt } = item;
      const commit = {
        hash,
        shortHash,
        parents,
        subject,
        authorName,
        authorEmail,
        committedAt,
        refs: !more && branch.value ? [branch.value.name] : [],
      };
      if (commits.value.some((c) => c.hash === hash)) break;
      const child = commits.value.reduce((last, c, i) => (c.parents.includes(hash) ? i : last), -1);
      commits.value = [
        ...commits.value.slice(0, child + 1),
        commit,
        ...commits.value.slice(child + 1),
      ];
      missing = nextParent.value;
    }
    if (!more)
      void choose(
        (refresh && rows.value.find((row) => row.commit.hash === previous)?.commit.hash) ||
          rows.value[0]?.commit.hash ||
          "",
      );
  } catch (e) {
    if (token === generation) error.value = e instanceof Error ? e.message : "读取 Git 日志失败";
  } finally {
    if (token === generation) busy.value = false;
  }
}
function selectRef(key: string) {
  if (isComparing.value) exitCompare();
  pane.value = "log";
  query.value = "";
  void load(key);
}
async function copyHash(hash: string) {
  let ok = false;
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(hash);
      ok = true;
    }
  } catch {
    ok = false;
  }
  if (!ok) {
    try {
      const textarea = document.createElement("textarea");
      textarea.value = hash;
      textarea.setAttribute("readonly", "");
      textarea.style.position = "fixed";
      textarea.style.top = "-9999px";
      textarea.style.left = "-9999px";
      document.body.appendChild(textarea);
      textarea.select();
      ok = document.execCommand("copy");
      document.body.removeChild(textarea);
    } catch {
      ok = false;
    }
  }
  if (ok) {
    copied.value = hash;
  } else {
    detailError.value = "无法复制，请手动选择提交哈希。";
  }
}
watch(query, () => {
  if (!busy.value) void choose(rows.value[0]?.commit.hash ?? "");
});
watch(
  () => props.workspaceId,
  () => {
    branchQuery.value = "";
    query.value = "";
    pane.value = "branches";
    collapsed.value.clear();
    void load("", true);
  },
  { immediate: true },
);
watch(
  () => props.compareRequest,
  (req) => {
    if (!req) {
      compareGeneration++;
      compareState.value = null;
      compareError.value = "";
      return;
    }
    pane.value = "log";
    query.value = "";
    void runCompare(req.base, req.target);
  },
  { immediate: true },
);
watch(
  () => props.revision,
  () => {
    void load(active.value, true);
    if (props.compareRequest) {
      void runCompare(props.compareRequest.base, props.compareRequest.target);
    }
  },
);
onBeforeUnmount(() => {
  generation++;
  selection++;
  compareGeneration++;
});
</script>
<template>
  <div v-if="!workspaceId" class="hw-note">请选择已登记的 Git 工作区以查看分支和日志。</div>
  <div v-else class="gl-dock" :data-pane="pane">
    <nav>
      <button
        v-for="(icon, key) in { branches: GitBranch, log: GitCommitHorizontal, detail: Files }"
        :key="key"
        type="button"
        class="hw-icon"
        :aria-pressed="pane === key"
        :title="{ branches: '分支', log: '日志', detail: '提交详情' }[key]"
        :aria-label="{ branches: '分支', log: '日志', detail: '提交详情' }[key]"
        @click="pane = key"
      >
        <component :is="icon" :size="15" />
      </button>
    </nav>
    <section class="gl-branches">
      <aside>
        <button
          v-if="writable"
          type="button"
          class="hw-icon"
          aria-label="新建并切换分支"
          :title="blocked || '基于 ' + (branch?.name || 'HEAD') + ' 新建分支'"
          :disabled="busy || props.actionBusy || !!blocked"
          @click="emit('create', branch?.name)"
        >
          <Plus :size="16" />
        </button>
        <button
          v-if="writable"
          type="button"
          class="hw-icon"
          aria-label="检出所选本地分支"
          :title="blocked || branch?.checkedOutWorkspacePath || '检出所选本地分支'"
          :disabled="busy || props.actionBusy || !!blocked || !canCheckout"
          @click="branch && emit('checkout', branch.name)"
        >
          <CornerDownLeft :size="15" />
        </button>
        <button
          type="button"
          class="hw-icon"
          title="定位当前分支"
          aria-label="定位当前分支"
          @click="
            branchQuery = '';
            collapsed.clear();
            selectRef('');
          "
        >
          <LocateFixed :size="15" />
        </button>
        <button
          type="button"
          class="hw-icon"
          title="折叠或展开分支"
          aria-label="折叠或展开分支"
          @click="collapsed = collapsed.size ? new Set() : new Set(groups.map((g) => g.name))"
        >
          <component :is="collapsed.size ? ChevronsUpDown : ChevronsDownUp" :size="15" />
        </button>
        <button
          v-if="remotes"
          type="button"
          class="hw-icon"
          title="远程仓库与 SSH"
          aria-label="远程仓库与 SSH"
          @click="emit('remotes')"
        >
          <Globe :size="15" />
        </button>
      </aside>
      <div class="gl-tree">
        <label
          ><Search :size="14" /><input
            v-model="branchQuery"
            type="search"
            placeholder="分支或标签"
            aria-label="分支或标签"
        /></label>
        <div class="gl-scroll" @contextmenu.self="menu?.branch($event)">
          <button
            class="gl-row"
            type="button"
            :aria-pressed="!active"
            @contextmenu="menu?.branch($event, undefined, () => selectRef(''))"
            @keydown.shift.f10="menu?.branch($event, undefined, () => selectRef(''))"
            @click="selectRef('')"
          >
            <GitBranch :size="14" />HEAD (当前分支)
          </button>
          <template v-for="(group, i) in groups" :key="group.name">
            <button
              v-if="group.name.startsWith('远程/') && !groups[i - 1]?.name.startsWith('远程/')"
              class="gl-row"
              type="button"
              :aria-expanded="!collapsed.has('远程')"
              @click="toggle('远程')"
            >
              <component :is="collapsed.has('远程') ? ChevronRight : ChevronDown" :size="14" />远程
            </button>
            <template v-if="!group.name.startsWith('远程/') || !collapsed.has('远程')">
              <button
                type="button"
                class="gl-row"
                :class="{ remote: group.name.includes('/') }"
                :aria-expanded="!collapsed.has(group.name)"
                @click="toggle(group.name)"
              >
                <component
                  :is="collapsed.has(group.name) ? ChevronRight : ChevronDown"
                  :size="14"
                /><Folder v-if="group.name.includes('/')" :size="14" />{{
                  group.name.split("/").pop()
                }}
              </button>
              <template v-if="!collapsed.has(group.name)">
                <button
                  v-for="item in group.rows"
                  :key="item.key"
                  type="button"
                  class="gl-row gl-ref"
                  :class="{ remote: item.isRemote }"
                  :aria-pressed="active === item.key"
                  :title="
                    [item.name, item.commitShortHash, item.upstream, item.checkedOutWorkspacePath]
                      .filter(Boolean)
                      .join(' · ')
                  "
                  @contextmenu="menu?.branch($event, item, () => selectRef(item.key))"
                  @keydown.shift.f10="menu?.branch($event, item, () => selectRef(item.key))"
                  @click="selectRef(item.key)"
                >
                  <component
                    :is="
                      item.tag || item.isCurrent
                        ? Tag
                        : item.checkedOutWorkspacePath
                          ? LockKeyhole
                          : GitBranch
                    "
                    :class="{ current: item.isCurrent }"
                    :size="14"
                  /><span>{{
                    item.isRemote ? item.name.slice(item.name.indexOf("/") + 1) : item.name
                  }}</span>
                  <GitSyncBadge v-if="item.isCurrent && tracking" :tracking="tracking" />
                </button>
              </template>
            </template>
          </template>
          <p v-if="branchQuery && !groups.length" class="hw-note">未找到分支或标签</p>
        </div>
      </div>
    </section>
    <section class="gl-log">
      <header>
        <label
          ><Search :size="14" /><input
            v-model="query"
            type="search"
            aria-label="搜索提交"
            placeholder="文本、作者、邮箱、日期或哈希" /></label
        ><span
          :title="
            isComparing
              ? `${compareRequest?.target} ↔ ${compareRequest?.base}`
              : branch?.name || current
          "
          >{{
            isComparing
              ? `${compareRequest?.target} ↔ ${compareRequest?.base}`
              : branch?.name || current
          }}</span
        >
        <GitSyncBadge v-if="!isComparing && currentView && tracking" :tracking="tracking" />
        <button
          class="hw-icon"
          type="button"
          title="刷新分支与日志"
          aria-label="刷新分支与日志"
          :disabled="busy || compareLoading"
          @click="
            isComparing && compareRequest
              ? runCompare(compareRequest.base, compareRequest.target)
              : load(active, true)
          "
        >
          <RefreshCw :size="15" />
        </button>
      </header>
      <div
        v-if="isComparing && compareRequest"
        class="gl-compare-bar"
        role="region"
        aria-label="分支对比状态"
      >
        <GitCompareArrows :size="14" />
        <button
          type="button"
          class="gl-compare-pill"
          :aria-pressed="compareSide === 'target'"
          @click="
            compareSide = 'target';
            void choose(compareState?.commitsOnlyInTarget[0]?.hash ?? '');
          "
        >
          仅在 {{ compareRequest.target }} ({{ compareState?.aheadCount ?? 0 }})
        </button>
        <button
          type="button"
          class="gl-compare-pill"
          :aria-pressed="compareSide === 'base'"
          @click="
            compareSide = 'base';
            void choose(compareState?.commitsOnlyInBase[0]?.hash ?? '');
          "
        >
          仅在 {{ compareRequest.base }} ({{ compareState?.behindCount ?? 0 }})
        </button>
        <button
          type="button"
          class="hw-icon gl-compare-close"
          title="退出分支对比"
          aria-label="退出分支对比"
          @click="exitCompare"
        >
          <X :size="14" />
        </button>
      </div>
      <div class="gl-scroll">
        <p v-if="isComparing ? compareError : error" role="alert" class="hw-note">
          {{ isComparing ? compareError : error }}
        </p>
        <p v-else-if="!rows.length" class="hw-note">
          {{
            isComparing
              ? compareLoading
                ? "正在对比分支差异…"
                : query
                  ? "未找到匹配的提交"
                  : "该方向没有独有提交"
              : busy
                ? "正在读取日志…"
                : query
                  ? "未找到匹配的提交"
                  : "暂无提交"
          }}
        </p>
        <button
          v-for="row in rows"
          :key="row.commit.hash"
          type="button"
          class="gl-row gl-commit"
          :aria-pressed="row.commit.hash === selected"
          :title="
            row.commit.subject +
            ' · ' +
            row.commit.shortHash +
            ' · ' +
            row.commit.authorName +
            (row.commit.authorEmail ? ' <' + row.commit.authorEmail + '>' : '')
          "
          @contextmenu="menu?.commit($event, row.commit, () => focusCommit(row.commit.hash))"
          @keydown.shift.f10="menu?.commit($event, row.commit, () => focusCommit(row.commit.hash))"
          @click="focusCommit(row.commit.hash)"
        >
          <svg :width="query ? 18 : row.svgWidth" height="28" aria-hidden="true">
            <template v-if="!query">
              <path
                v-for="(segment, index) in row.segments"
                :key="index"
                :d="segment.d"
                :stroke="segment.colorVar"
                stroke-width="1.5"
                fill="none"
              />
            </template>
            <circle
              :cx="query ? 9 : row.nodeCx"
              :cy="row.nodeCy"
              r="3.8"
              :fill="row.nodeColorVar"
            />
          </svg>
          <GitSyncBadge
            v-if="!isComparing && currentView && tracking && outgoing.has(row.commit.hash)"
            :tracking="tracking"
            commit
          />
          <span class="gl-title">{{ row.commit.subject || row.commit.shortHash }}</span>
          <small v-if="row.refBadges.length" :title="row.commit.refs.join(', ')"
            ><Tag :size="12" />{{ row.refBadges.map((b) => b.label).join(" · ") }}</small
          >
          <span
            class="gl-author"
            :title="
              row.commit.authorEmail
                ? `${row.commit.authorName} <${row.commit.authorEmail}>`
                : row.commit.authorName
            "
            >{{ row.commit.authorName
            }}<span v-if="row.commit.authorEmail" class="gl-email">
              &lt;{{ row.commit.authorEmail }}&gt;</span
            ></span
          ><time>{{ date(row.commit.committedAt) }}</time>
        </button>
        <button
          v-if="!isComparing && nextParent"
          type="button"
          class="hw-icon"
          title="加载更早提交"
          aria-label="加载更早提交"
          :disabled="busy"
          @click="load(active, false, true)"
        >
          <ArrowDown :size="15" />
        </button>
      </div>
    </section>
    <section class="gl-detail">
      <div v-if="isComparing" class="gl-detail-tabs" role="tablist" aria-label="对比详情视图">
        <button
          type="button"
          role="tab"
          class="gl-compare-pill"
          :aria-selected="compareDetailTab === 'files'"
          :aria-pressed="compareDetailTab === 'files'"
          @click="compareDetailTab = 'files'"
        >
          文件差异 ({{ compareState?.filesChanged.length ?? 0 }})
        </button>
        <button
          type="button"
          role="tab"
          class="gl-compare-pill"
          :aria-selected="compareDetailTab === 'commit'"
          :aria-pressed="compareDetailTab === 'commit'"
          @click="compareDetailTab = 'commit'"
        >
          提交详情
        </button>
      </div>
      <template v-if="isComparing && compareDetailTab === 'files'">
        <p v-if="compareError" class="hw-note" role="alert">{{ compareError }}</p>
        <GitChangeTree
          v-else-if="compareState"
          :key="`${compareState.baseRef}..${compareState.targetRef}`"
          :groups="compareFiles"
          :selected="comparePath"
          empty="两个分支之间没有文件差异"
          @select="comparePath = $event.path"
          @preview="previewCompareFile($event.path)"
        />
        <p v-else class="hw-note">
          {{ compareLoading ? "正在对比分支文件差异…" : "暂无对比数据" }}
        </p>
      </template>
      <template v-else>
        <p v-if="detailError" class="hw-note" role="alert">{{ detailError }}</p>
        <template v-if="detail">
          <GitChangeTree
            :key="detail.hash"
            :groups="files"
            :selected="path"
            empty="此提交没有文件变更"
            @select="path = $event.path"
            @preview="preview($event.path)"
          />
          <article>
            <GitSyncBadge
              v-if="!isComparing && currentView && tracking && outgoing.has(detail.hash)"
              :tracking="tracking"
              commit
            />
            <strong>{{ detail.subject }}</strong>
            <p v-if="detail.body">{{ detail.body }}</p>
            <footer>
              <code :title="detail.hash">{{ detail.shortHash }}</code
              ><button
                type="button"
                class="hw-icon"
                title="复制提交哈希"
                aria-label="复制提交哈希"
                @click="copyHash(detail.hash)"
              >
                <component :is="copied === detail.hash ? Check : Copy" :size="13" /></button
              >{{ detail.authorName
              }}<template v-if="detail.authorEmail"> &lt;{{ detail.authorEmail }}&gt;</template> ·
              {{ date(detail.committedAt) }}
            </footer>
          </article>
        </template>
        <p v-else-if="!detailError" class="hw-note">
          {{ loading ? "正在读取提交…" : "选择要查看的提交" }}
        </p>
      </template>
    </section>
  </div>
</template>
<style scoped>
.gl-dock {
  display: grid;
  flex: 1;
  grid-template-columns: 22% minmax(0, 1fr) 28%;
  min-height: 0;
  min-width: 0;
  container: gitlog / inline-size;
  overflow: hidden;
  background: var(--surface);
  font-size: 13px;
}
.gl-dock > section,
.gl-tree,
aside {
  display: flex;
  min-width: 0;
  min-height: 0;
  flex-direction: column;
  overflow: hidden;
}
.gl-dock > .gl-branches {
  flex-direction: row;
}
.gl-log,
.gl-detail {
  border-left: 1px solid var(--border);
}
aside {
  padding: 3px;
  overflow-y: auto;
  border-right: 1px solid var(--border);
  gap: 2px;
}
nav {
  display: none;
}
.gl-tree,
.gl-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}
.gl-scroll {
  padding: 0 5px 4px;
}
header,
label,
footer,
.gl-row {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}
header,
label {
  flex: none;
  height: 37px;
  padding: 4px 6px;
}
label {
  height: 27px;
  margin: 5px 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  color: var(--text-muted);
}
label:focus-within {
  border-color: var(--accent);
}
header label {
  flex: 1;
  margin: 0;
}
label input {
  flex: 1;
  min-width: 0;
  width: 0;
  border: 0;
  background: transparent;
  font: inherit;
  color: var(--text);
  outline: none;
  padding: 0;
  box-shadow: none;
}
.gl-row {
  width: 100%;
  height: 25px;
  padding: 0 6px;
  background: transparent;
  color: var(--text);
  border: 0;
  cursor: pointer;
  font: inherit;
  border-radius: 3px;
  text-align: left;
  white-space: nowrap;
  overflow: hidden;
}
.gl-row:hover {
  background: var(--control-hover);
}
.gl-row[aria-pressed="true"] {
  background: color-mix(in srgb, var(--accent) 22%, var(--surface));
}
.gl-row svg {
  flex: none;
}
.gl-ref,
.remote {
  padding-left: 24px;
}
.gl-ref.remote {
  padding-left: 44px;
}
.gl-ref .git-sync-badge {
  margin-left: auto;
}
article .git-sync-badge {
  margin-right: 6px;
  vertical-align: middle;
}
.current {
  color: var(--warning);
}
.gl-commit {
  height: 28px;
  gap: 10px;
}
.gl-dock span,
small,
time {
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
.gl-title {
  flex: 1;
}
header span,
small {
  max-width: 28%;
  color: var(--accent-text);
}
small svg {
  margin-right: 4px;
  vertical-align: middle;
}
.gl-author {
  width: 24%;
  font-weight: 550;
}
.gl-email {
  font-weight: 400;
  font-size: 12px;
  color: var(--text-muted);
}
.gl-compare-bar,
.gl-detail-tabs {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 5px 8px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-subtle);
  flex: none;
  min-width: 0;
}
.gl-compare-pill {
  height: 24px;
  padding: 0 8px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: 12px/1 var(--font-sans);
  cursor: pointer;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.gl-compare-pill:hover {
  background: var(--control-hover);
}
.gl-compare-pill[aria-pressed="true"] {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent-text);
  font-weight: 600;
}
.gl-compare-close {
  margin-left: auto;
}
footer,
time {
  font-size: 12px;
  color: var(--text-muted);
}
time {
  width: 112px;
  text-align: right;
}
article {
  border-top: 1px solid var(--border);
  overflow: auto;
  max-height: 43%;
  padding: 7px 10px;
  overflow-wrap: anywhere;
}
article p {
  white-space: pre-wrap;
  margin: 6px 0;
}
footer {
  flex-wrap: wrap;
}
@container gitlog (max-width:1100px) {
  time {
    display: none;
  }
}
@container gitlog (max-width:820px) {
  .gl-author {
    display: none;
  }
}
@container gitlog (max-width:720px) {
  nav {
    display: flex;
    grid-column: 1/-1;
    grid-row: 1;
    height: 30px;
    border-bottom: 1px solid var(--border);
    align-items: center;
    padding: 0 5px;
  }
  .gl-dock > section {
    grid-column: 1/-1;
    grid-row: 2;
  }
  .gl-dock[data-pane="branches"] > section:not(.gl-branches),
  .gl-dock[data-pane="log"] > section:not(.gl-log),
  .gl-dock[data-pane="detail"] > section:not(.gl-detail) {
    display: none;
  }
}
.gl-dock {
  grid-auto-rows: minmax(0, 1fr);
}
.gl-dock:has(nav) {
  grid-template-rows: auto minmax(0, 1fr);
}
.gl-dock > section {
  grid-row: 2;
}
</style>
