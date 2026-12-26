<script setup lang="ts">
import { nextTick, ref, shallowRef, watch, onBeforeUnmount } from "vue";
import type {
  DesktopDevGitBranchOperationResult,
  DesktopDevGitCommitItem,
  DesktopDevWorkbench,
  DesktopDevGitSyncResult,
} from "@harbor/desktop-sdk";
import {
  ArrowDown,
  ArrowUp,
  CloudDownload,
  CornerDownLeft,
  GitBranchPlus,
  GitCommitHorizontal,
  GitCompareArrows,
  GitMerge,
  GitPullRequestArrow,
  Globe,
  History,
  Copy,
  Pencil,
  RefreshCw,
  Trash2,
} from "lucide-vue-next";
import type {
  BranchActionRequest,
  MenuEvent,
  MenuBranch,
  GitAction,
  SyncRequest,
} from "../helpers/gitMenu";
import GitBranchActionDialog from "./GitBranchActionDialog.vue";
import GitSyncDialog from "./GitSyncDialog.vue";

const props = defineProps<{
  api: DesktopDevWorkbench;
  workspaceId?: string | null;
  current?: string | null;
  writable: boolean;
  busy: boolean;
  blocked?: string;
  logEnabled: boolean;
  remotes?: boolean;
  preferredRemote?: string;
  rebase?: boolean;
  setUpstream?: boolean;
  closeSaved?: boolean;
}>();
const emit = defineEmits<{
  log: [];
  compare: [baseRef: string, targetRef: string];
  remotes: [];
  refresh: [];
  create: [start?: string];
  checkout: [name: string];
  syncing: [value: boolean];
  done: [result: DesktopDevGitSyncResult];
  "branch-done": [result: DesktopDevGitBranchOperationResult];
  error: [message: string];
}>();
const request = ref<SyncRequest>();
const branchAction = ref<BranchActionRequest>();
const popup = ref<HTMLElement>();
const title = ref("");
const actions = shallowRef<GitAction[]>([]);
const x = ref(0),
  y = ref(0);
let origin: HTMLElement | undefined;
function close(restore = false) {
  actions.value = [];
  if (restore) origin?.focus({ preventScroll: true });
  origin = undefined;
}
function outside(e: Event) {
  if (e.target instanceof Node && popup.value?.contains(e.target)) return;
  close();
}
function dismiss() {
  close();
}
watch(
  () => actions.value.length > 0,
  (visible, _, cleanup) => {
    if (!visible) return;
    document.addEventListener("pointerdown", outside, true);
    document.addEventListener("scroll", outside, true);
    document.addEventListener("focusin", outside, true);
    window.addEventListener("resize", dismiss);
    window.addEventListener("blur", dismiss);
    cleanup(() => {
      document.removeEventListener("pointerdown", outside, true);
      document.removeEventListener("scroll", outside, true);
      document.removeEventListener("focusin", outside, true);
      window.removeEventListener("resize", dismiss);
      window.removeEventListener("blur", dismiss);
    });
  },
);
watch(
  () => [props.workspaceId, props.current, props.writable, props.busy, props.blocked],
  () => close(),
);
watch(
  () => props.workspaceId,
  () => {
    request.value = undefined;
    branchAction.value = undefined;
  },
);
onBeforeUnmount(dismiss);
function navigate(event: KeyboardEvent) {
  const buttons = Array.from(
    popup.value?.querySelectorAll<HTMLButtonElement>("button:enabled") ?? [],
  );
  const i = buttons.indexOf(document.activeElement as HTMLButtonElement);
  if (event.key === "Escape" || event.key === "Tab") close(true);
  else if (event.key === "ArrowDown") buttons[(i + 1) % buttons.length]?.focus();
  else if (event.key === "ArrowUp") buttons[(i + buttons.length - 1) % buttons.length]?.focus();
  else if (event.key === "Home") buttons[0]?.focus();
  else if (event.key === "End") buttons.at(-1)?.focus();
  else return;
  event.preventDefault();
  event.stopPropagation();
}
async function open(event: MenuEvent, name: string, list: GitAction[]) {
  if (!list.length) return;
  event.preventDefault();
  event.stopPropagation();
  const el = event.currentTarget as HTMLElement;
  origin = el.matches("button,[tabindex]") ? el : (el.querySelector<HTMLElement>(".hg-name") ?? el);
  const box = origin.getBoundingClientRect();
  const fromPointer = "clientX" in event && (event.clientX || event.clientY);
  const left = fromPointer ? event.clientX : box.left + 12;
  const top = fromPointer ? event.clientY : box.bottom;
  title.value = name;
  actions.value = list;
  x.value = y.value = 0;
  await nextTick();
  const node = popup.value;
  if (!node) return;
  x.value = Math.max(5, Math.min(left, innerWidth - node.offsetWidth - 6));
  y.value = Math.max(5, Math.min(top, innerHeight - node.offsetHeight - 6));
  node.querySelector<HTMLButtonElement>("button:enabled")?.focus({ preventScroll: true });
}
async function copy(value: string) {
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(value);
      return;
    }
    const input = document.createElement("textarea");
    input.value = value;
    input.style.position = "fixed";
    input.style.opacity = "0";
    document.body.appendChild(input);
    try {
      input.select();
      if (!document.execCommand("copy")) throw new Error();
    } finally {
      input.remove();
    }
  } catch {
    emit("error", "无法复制，请检查浏览器剪贴板权限。");
  }
}
function run(action: GitAction) {
  if (action.disabled) return;
  close(true);
  action.run();
}
function branch(event: MenuEvent, item?: MenuBranch, view?: () => void) {
  const name = item?.name ?? props.current ?? "";
  const active = !item || (item.isCurrent && !item.isRemote && !item.tag);
  const pending = props.busy ? "正在执行 Git 操作" : "";
  const blocked = pending || props.blocked;
  const write = props.writable && !!props.workspaceId;
  const list: GitAction[] = [];
  if (view || props.logEnabled)
    list.push({
      label: view ? "查看分支日志" : "分支与提交日志",
      icon: History,
      run: view ?? (() => emit("log")),
    });
  if (item && !active && name && props.workspaceId) {
    const baseRef = props.current && props.current !== "detached" ? props.current : "HEAD";
    list.push({
      label: `与 [${baseRef}] 分支对比`,
      icon: GitCompareArrows,
      run: () => emit("compare", baseRef, name),
    });
  }
  if (write) {
    if (item && !active && !item.isRemote && !item.tag)
      list.push({
        label: "检出分支",
        icon: CornerDownLeft,
        disabled: item.checkedOutWorkspacePath ? "其他工作区已检出该分支" : blocked,
        run: () => emit("checkout", name),
      });
    list.push({
      label: item?.isRemote ? "从远程分支新建并检出…" : "新建分支并检出…",
      icon: GitBranchPlus,
      disabled: blocked,
      run: () => emit("create", item ? name : undefined),
    });
    if (item && !active && !item.tag && props.current && props.current !== "detached") {
      list.push(
        {
          label: `合并到 [${props.current}]…`,
          icon: GitMerge,
          divider: true,
          disabled: blocked,
          run: () => {
            branchAction.value = { kind: "merge", branch: name };
          },
        },
        {
          label: `将 [${props.current}] 变基到此分支…`,
          icon: GitPullRequestArrow,
          disabled: blocked,
          run: () => {
            branchAction.value = { kind: "rebase", branch: name };
          },
        },
      );
    }
    if (!item?.isRemote && !item?.tag && name && name !== "detached") {
      list.push({
        label: "重命名分支…",
        icon: Pencil,
        disabled: pending,
        run: () => {
          branchAction.value = { kind: "rename", branch: name };
        },
      });
    }
    if (item && !active && !item.tag) {
      list.push({
        label: item.isRemote ? "删除远程分支…" : "删除分支…",
        icon: Trash2,
        danger: true,
        disabled: item.checkedOutWorkspacePath ? "其他工作区已检出该分支" : pending,
        run: () => {
          branchAction.value = {
            kind: "delete",
            branch: name,
            isRemote: item.isRemote,
            upstream: item.upstream,
          };
        },
      });
    }
    if (active || item?.isRemote)
      list.push({
        label: "抓取…",
        icon: CloudDownload,
        divider: true,
        disabled: pending,
        run: () => {
          request.value = {
            operation: "fetch",
            branch: name,
            remote: item?.isRemote ? name.split("/")[0] : undefined,
          };
        },
      });
    if (active && name && name !== "detached") {
      list.push(
        {
          label: "拉取…",
          icon: ArrowDown,
          disabled: blocked,
          run: () => {
            request.value = { operation: "pull", branch: name };
          },
        },
        {
          label: "推送…",
          icon: ArrowUp,
          disabled: pending,
          run: () => {
            request.value = { operation: "push", branch: name };
          },
        },
      );
    }
  }
  if (props.remotes)
    list.push({ label: "管理远程仓库与 SSH", icon: Globe, run: () => emit("remotes") });
  list.push({ label: "刷新", icon: RefreshCw, divider: true, run: () => emit("refresh") });
  if (name)
    list.push({
      label: item?.tag ? "复制标签名" : "复制分支名",
      icon: Copy,
      run: () => void copy(name),
    });
  void open(event, name || "HEAD", list);
}
function commit(event: MenuEvent, item: DesktopDevGitCommitItem, view: () => void) {
  const list: GitAction[] = [{ label: "查看提交详情", icon: GitCommitHorizontal, run: view }];
  if (props.writable && props.workspaceId)
    list.push(
      {
        label: "从此提交新建分支…",
        icon: GitBranchPlus,
        disabled: props.busy ? "正在执行 Git 操作" : props.blocked,
        run: () => emit("create", item.hash),
      },
      {
        label: "拣选此提交 (Cherry-pick)…",
        icon: GitPullRequestArrow,
        disabled: props.busy ? "正在执行 Git 操作" : props.blocked,
        run: () => {
          branchAction.value = {
            kind: "cherry-pick",
            commitHash: item.hash,
            shortHash: item.shortHash,
            subject: item.subject,
          };
        },
      },
    );
  list.push(
    { label: "复制提交哈希", icon: Copy, divider: true, run: () => void copy(item.hash) },
    { label: "复制提交标题", icon: Copy, run: () => void copy(item.subject) },
  );
  void open(event, item.shortHash + " · " + item.subject, list);
}
function sync(operation: SyncRequest["operation"]) {
  request.value = { operation, branch: props.current ?? "" };
}
defineExpose({ open, branch, commit, copy, sync });
</script>
<template>
  <Teleport to="body">
    <div
      v-if="actions.length"
      ref="popup"
      class="gm-popup"
      :style="{ left: x + 'px', top: y + 'px' }"
      role="menu"
      :aria-label="title"
      @keydown="navigate"
      @contextmenu.prevent
    >
      <strong :title="title">{{ title }}</strong>
      <template v-for="action in actions" :key="action.label">
        <hr v-if="action.divider" />
        <button
          type="button"
          role="menuitem"
          tabindex="-1"
          :disabled="!!action.disabled"
          :title="action.disabled"
          :class="{ danger: action.danger }"
          @click="run(action)"
        >
          <component :is="action.icon" :size="14" />{{ action.label }}
        </button>
      </template>
    </div>
  </Teleport>
  <GitSyncDialog
    v-if="request"
    :api="api"
    :request="request"
    :workspace-id="workspaceId"
    :busy="busy"
    :writable="writable"
    :blocked="blocked"
    :preferred-remote="preferredRemote"
    :default-rebase="rebase"
    :set-upstream="setUpstream"
    :close-saved="closeSaved"
    @close="request = undefined"
    @syncing="emit('syncing', $event)"
    @done="emit('done', $event)"
  />
  <GitBranchActionDialog
    v-if="branchAction"
    :api="api"
    :workspace-id="workspaceId"
    :request="branchAction"
    :current-branch="current"
    :preferred-remote="preferredRemote"
    :busy="busy"
    :blocked="blocked"
    @close="branchAction = undefined"
    @busy="emit('syncing', $event)"
    @done="emit('branch-done', $event)"
  />
</template>
<style scoped>
.gm-popup {
  position: fixed;
  z-index: 10000;
  box-sizing: border-box;
  width: min(236px, 100vw - 12px);
  max-height: calc(100vh - 12px);
  overflow: auto;
  padding: 4px;
  border: 1px solid var(--border-strong);
  border-radius: 7px;
  background: var(--surface-elevated);
  box-shadow: var(--shadow-elevated);
  color: var(--text);
  font: 13px/1.5 var(--font-sans);
}
.gm-popup strong {
  display: block;
  font-weight: 500;
  font-size: 12px;
  color: var(--text-muted);
  padding: 4px 9px 6px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.gm-popup button {
  display: flex;
  align-items: center;
  width: 100%;
  height: 29px;
  padding: 0 9px;
  gap: 10px;
  font: inherit;
  color: inherit;
  cursor: pointer;
  border: none;
  border-radius: 4px;
  background: transparent;
}
.gm-popup button:disabled {
  opacity: 0.45;
  cursor: default;
}
.gm-popup button:enabled:hover {
  background: var(--control-hover);
}
.gm-popup button:focus-visible {
  outline: 1px solid var(--accent);
  outline-offset: -1px;
  background: var(--accent-soft);
}
.gm-popup button:enabled:active {
  background: var(--control-active);
}
.gm-popup .danger {
  color: var(--danger);
}
.gm-popup hr {
  border: 0;
  border-top: 1px solid var(--border);
  margin: 4px 5px;
}
</style>
