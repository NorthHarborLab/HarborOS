<script setup lang="ts">
import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import type { CommitPreferences } from "../workspace/layout";
import "./gitReview.css";
import { useGitMenu } from "../helpers/gitMenu";
import {
  Archive,
  CloudDownload,
  Settings2,
  Files,
  GitFork,
  Bookmark,
  ArrowDownToLine,
  ArrowUpFromLine,
  Copy,
  GitBranch,
  History,
  RefreshCw,
} from "lucide-vue-next";
import { computed, ref } from "vue";
import type {
  CategorizedGitFile,
  DesktopDevGitBranchItem,
  DesktopDevGitCommitItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitRemoteItem,
  DesktopDevGitStashItem,
  DesktopDevGitStatus,
  DesktopDevGitSyncOperation,
  DesktopDevProject,
  DesktopDevWorkspace,
  GitCollabTab,
  SelectedDiffTarget,
} from "../helpers/gitReview";
import { shouldAutoSetUpstream } from "../helpers/gitReview";
import { shortSha } from "../helpers/gitReview";
import GitBranchesRemotesTab from "./GitBranchesRemotesTab.vue";
import GitChangesTab from "./GitChangesTab.vue";
import GitSyncBadge from "./GitSyncBadge.vue";
import GitHistoryGraphTab from "./GitHistoryGraphTab.vue";

const props = defineProps<{
  logEnabled?: boolean;
  client?: ReturnType<typeof createDesktopClient>;
  preferences?: CommitPreferences;
  project: DesktopDevProject | null;
  workspace: Pick<DesktopDevWorkspace, "id" | "worktreePath" | "branchName"> | null;
  activeTab: GitCollabTab;
  gitStatus: DesktopDevGitStatus | null;
  gitLoading: boolean;
  gitActionBusy: boolean;
  syncingOp: DesktopDevGitSyncOperation | null;
  pullRebase: boolean;
  pushSetUpstream: boolean;
  canWriteGit: boolean;
  forgeAvailable: boolean;
  checkpointAvailable: boolean;
  canManageProject: boolean;
  stagedFiles: CategorizedGitFile[];
  unstagedFiles: CategorizedGitFile[];
  untrackedFiles: CategorizedGitFile[];
  totalCount: number;
  selectedTarget: SelectedDiffTarget | null;
  commitMessage: string;
  autoStageAll: boolean;
  committing: boolean;
  stashes: DesktopDevGitStashItem[];
  stashLoading: boolean;
  stashDrawerOpen: boolean;
  commits: DesktopDevGitCommitItem[];
  logLoading: boolean;
  selectedCommitHash: string | null;
  branches: DesktopDevGitBranchItem[];
  branchesLoading: boolean;
  remotes: DesktopDevGitRemoteItem[];
  remotesLoading: boolean;
  connectionTestResult: DesktopDevGitConnectionTestResult | null;
  testingConnection: boolean;
}>();

const emit = defineEmits<{
  "update:activeTab": [tab: GitCollabTab];
  "update:pullRebase": [value: boolean];
  "update:pushSetUpstream": [value: boolean];
  refresh: [];
  fetch: [];
  pull: [];
  push: [];
  "quick-stash": [];
  forge: [];
  checkpoints: [];
  "copy-path": [path: string];
  "edit-file": [file: CategorizedGitFile];
  "stage-paths": [paths: string[], unstage: boolean];
  "discard-file": [file: CategorizedGitFile];
  "stage-all": [];
  "unstage-all": [];
  "discard-all": [];
  preview: [file?: CategorizedGitFile];
  log: [];
  "update:commitMessage": [value: string];
  "update:autoStageAll": [value: boolean];
  commit: [];
  "toggle-stash-drawer": [];
  "stash-push": [payload: { message: string; includeUntracked: boolean }];
  "stash-apply": [payload: { index: number; pop: boolean }];
  "stash-drop": [stash: DesktopDevGitStashItem];
  "refresh-log": [];
  "select-commit": [commit: DesktopDevGitCommitItem];
  "refresh-branches": [];
  "open-create-branch": [startPoint?: string];
  "checkout-branch": [branch: string];
  "refresh-remotes": [];
  "open-add-remote": [];
  "open-edit-remote": [remote: DesktopDevGitRemoteItem];
  "remove-remote": [remote: DesktopDevGitRemoteItem];
  "test-connection": [remoteName?: string];
  "open-ssh-center": [];
  "open-edit-project": [];
}>();

const optionsOpen = ref(false);
const currentBranchDisplay = computed(
  () =>
    props.gitStatus?.branchName ??
    props.gitStatus?.branch ??
    props.workspace?.branchName ??
    "未连接仓库",
);

const noUpstreamBound = computed(() => shouldAutoSetUpstream(props.gitStatus));
const effectiveSetUpstream = computed(() => noUpstreamBound.value || props.pushSetUpstream);
const stashCountBadge = computed(() =>
  Math.max(props.gitStatus?.stashCount ?? 0, props.stashes.length),
);
const menu = useGitMenu();
</script>

<template>
  <aside class="dw-right-pane" aria-label="Git 源代码管理">
    <!-- 顶部同步状态栏：当前分支、上游 upstream、ahead/behind 计数与 Fetch / Pull / Push / Stash -->
    <header
      class="dw-git-summary"
      tabindex="0"
      @contextmenu="menu?.branch($event)"
      @keydown.shift.f10="menu?.branch($event)"
    >
      <div class="dw-git-branch-row">
        <span class="dw-git-branch-badge dw-mono">
          <GitBranch :size="14" />
          <strong
            :title="[currentBranchDisplay, gitStatus?.upstream].filter(Boolean).join(' → ')"
            >{{ currentBranchDisplay }}</strong
          >
        </span>
        <span
          v-if="gitStatus?.isGitRepository"
          class="dw-upstream-badge dw-mono dw-truncate"
          :data-bound="!noUpstreamBound"
          :title="
            gitStatus.upstream
              ? `已跟踪上游分支: ${gitStatus.upstream}`
              : '当前分支尚未绑定上游远程分支'
          "
        >
          {{ gitStatus.upstream || "未绑定上游" }}
        </span>
        <span v-if="gitStatus?.headOid" class="dw-head-sha dw-mono" :title="gitStatus.headOid">
          {{ shortSha(gitStatus.headOid) }}
        </span>
        <GitSyncBadge v-if="gitStatus" :tracking="gitStatus" />
        <span class="dw-spacer" />
        <button
          v-if="workspace?.worktreePath"
          type="button"
          class="hw-icon"
          :title="`复制工作区路径: ${workspace.worktreePath}`"
          aria-label="复制当前工作区路径"
          data-testid="copy-worktree-path-btn"
          @click="emit('copy-path', workspace.worktreePath)"
        >
          <Copy :size="14" />
        </button>
        <button
          type="button"
          class="hw-icon"
          :disabled="gitLoading || !workspace"
          title="刷新当前 Worktree Git 全量状态"
          aria-label="刷新 Git 状态"
          data-testid="refresh-git-btn"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" :class="{ 'dw-spin': gitLoading }" />
        </button>
      </div>

      <!-- 快捷远程同步操作条：Fetch / Pull (↓behind + --rebase) / Push (↑ahead + 自动 setUpstream) / Stash -->
      <div v-if="workspace && (!gitStatus || gitStatus.isGitRepository)" class="dw-git-sync-bar">
        <div class="dw-git-commands">
          <!-- 三标签切换栏：变更 / 历史 / 分支与远程 -->
          <nav class="dw-git-tabs" role="tablist" aria-label="Git 视图">
            <button
              type="button"
              role="tab"
              class="dw-git-tab-btn"
              :class="{ active: activeTab === 'changes' }"
              :aria-selected="activeTab === 'changes'"
              title="变更"
              aria-label="变更"
              data-testid="git-tab-btn-changes"
              @click="emit('update:activeTab', 'changes')"
            >
              <Files :size="16" />
              <em v-if="totalCount > 0" class="dw-count-badge dw-num">{{ totalCount }}</em>
            </button>

            <button
              type="button"
              role="tab"
              class="dw-git-tab-btn"
              :class="{ active: activeTab === 'history' }"
              :aria-selected="activeTab === 'history'"
              title="历史"
              aria-label="历史"
              data-testid="git-tab-btn-history"
              @click="logEnabled ? emit('log') : emit('update:activeTab', 'history')"
            >
              <History :size="14" />
            </button>

            <button
              type="button"
              role="tab"
              class="dw-git-tab-btn"
              :class="{ active: activeTab === 'branches' }"
              :aria-selected="activeTab === 'branches'"
              title="分支与远程"
              aria-label="分支与远程"
              data-testid="git-tab-btn-branches"
              @click="emit('update:activeTab', 'branches')"
            >
              <GitFork :size="16" />
            </button>
          </nav>

          <div class="dw-git-sync-actions">
            <button
              type="button"
              class="hw-icon"
              :disabled="!canWriteGit || gitActionBusy || syncingOp !== null"
              title="拉取最新远程分支与标签引用 (git fetch --prune)"
              aria-label="抓取远程更新 Fetch"
              data-testid="git-fetch-btn"
              @click="emit('fetch')"
            >
              <CloudDownload :size="16" :class="{ 'dw-spin': syncingOp === 'fetch' }" />
            </button>

            <button
              type="button"
              class="hw-icon"
              :disabled="!canWriteGit || gitActionBusy || syncingOp !== null"
              :title="
                pullRebase
                  ? '以变基模式拉取远程更新 (git pull --rebase)'
                  : '拉取并合并远程更新 (git pull)'
              "
              aria-label="拉取 Pull"
              data-testid="git-pull-btn"
              @click="emit('pull')"
            >
              <ArrowDownToLine :size="14" />

              <em v-if="(gitStatus?.behind ?? 0) > 0" class="dw-sync-count dw-num dw-mono">
                ↓{{ gitStatus?.behind }}
              </em>
            </button>

            <button
              type="button"
              class="hw-icon"
              :disabled="!canWriteGit || gitActionBusy || syncingOp !== null"
              :title="
                effectiveSetUpstream
                  ? '推送当前分支并绑定同名上游分支 (git push --set-upstream)'
                  : '推送本地提交至上游远程分支 (git push)'
              "
              aria-label="推送 Push"
              data-testid="git-push-btn"
              @click="emit('push')"
            >
              <ArrowUpFromLine :size="14" />

              <em v-if="(gitStatus?.ahead ?? 0) > 0" class="dw-sync-count dw-num dw-mono">
                ↑{{ gitStatus?.ahead }}
              </em>
            </button>

            <button
              type="button"
              class="hw-icon"
              :class="{ active: activeTab === 'changes' && stashDrawerOpen }"
              :disabled="!workspace"
              title="展开或收起 Git Stash 暂存栈"
              aria-label="暂存栈 Stash"
              data-testid="git-stash-shortcut-btn"
              @click="emit('quick-stash')"
            >
              <Archive :size="14" />

              <em v-if="stashCountBadge > 0" class="dw-count-badge dw-num">
                {{ stashCountBadge }}
              </em>
            </button>
            <button
              type="button"
              v-if="forgeAvailable"
              class="hw-icon"
              aria-label="代码托管"
              title="代码托管"
              data-testid="open-forge"
              @click="emit('forge')"
            >
              <GitBranch :size="14" />
            </button>
            <button
              type="button"
              v-if="checkpointAvailable"
              class="hw-icon"
              :disabled="gitActionBusy || syncingOp !== null"
              aria-label="检查点"
              title="检查点"
              data-testid="open-checkpoints"
              @click="emit('checkpoints')"
            >
              <Bookmark :size="14" />
            </button>
            <button
              type="button"
              class="hw-icon"
              title="同步选项"
              aria-label="同步选项"
              :aria-expanded="optionsOpen"
              :aria-pressed="optionsOpen"
              @click="optionsOpen = !optionsOpen"
            >
              <Settings2 :size="16" />
            </button>
          </div>
        </div>
        <div v-show="optionsOpen" class="dw-git-sync-options">
          <label class="square-switch-row" title="Pull 时使用 --rebase 保持线性提交历史">
            <input
              type="checkbox"
              class="square-switch-input"
              :checked="pullRebase"
              :disabled="!canWriteGit || syncingOp !== null"
              data-testid="git-pull-rebase-checkbox"
              @change="emit('update:pullRebase', ($event.target as HTMLInputElement).checked)"
            />
            <strong>Pull --rebase</strong>
          </label>

          <label
            class="square-switch-row"
            :title="
              noUpstreamBound
                ? '当前分支未绑定上游，推送时自动启用 --set-upstream'
                : '推送时附加 --set-upstream 更新上游绑定'
            "
          >
            <input
              type="checkbox"
              class="square-switch-input"
              :checked="effectiveSetUpstream"
              :disabled="!canWriteGit || syncingOp !== null || noUpstreamBound"
              data-testid="git-push-upstream-checkbox"
              @change="emit('update:pushSetUpstream', ($event.target as HTMLInputElement).checked)"
            />
            <strong>{{ noUpstreamBound ? "自动绑定上游 (-u)" : "绑定上游 (-u)" }}</strong>
          </label>
        </div>
      </div>
    </header>

    <template v-if="!workspace">
      <div class="dw-pane-empty">请先选择工作区</div>
    </template>
    <template v-else-if="gitStatus && !gitStatus.isGitRepository">
      <div class="dw-pane-empty">当前目录尚未初始化为有效 Git 工作树</div>
    </template>
    <template v-else>
      <!-- 标签 1：变更 (Changes & Stash & Diff & Commit) -->
      <GitChangesTab
        :key="workspace.id"
        :client="client"
        :preferences="preferences"
        :workspace-id="workspace.id"
        v-if="activeTab === 'changes'"
        :can-write-git="canWriteGit"
        :git-action-busy="gitActionBusy"
        :staged-files="stagedFiles"
        :unstaged-files="unstagedFiles"
        :untracked-files="untrackedFiles"
        :total-count="totalCount"
        :selected-target="selectedTarget"
        :commit-message="commitMessage"
        :auto-stage-all="autoStageAll"
        :committing="committing"
        :stashes="stashes"
        :stash-loading="stashLoading"
        :stash-drawer-open="stashDrawerOpen"
        @edit-file="emit('edit-file', $event)"
        @stage-paths="(paths, unstage) => emit('stage-paths', paths, unstage)"
        @discard-file="emit('discard-file', $event)"
        @stage-all="emit('stage-all')"
        @unstage-all="emit('unstage-all')"
        @discard-all="emit('discard-all')"
        @preview="emit('preview', $event)"
        @update:commit-message="emit('update:commitMessage', $event)"
        @update:auto-stage-all="emit('update:autoStageAll', $event)"
        @commit="emit('commit')"
        @toggle-stash-drawer="emit('toggle-stash-drawer')"
        @stash-push="emit('stash-push', $event)"
        @stash-apply="emit('stash-apply', $event)"
        @stash-drop="emit('stash-drop', $event)"
      />

      <!-- 标签 2：历史 (SVG Commit Graph) -->
      <GitHistoryGraphTab
        v-else-if="activeTab === 'history'"
        :commits="commits"
        :tracking="gitStatus"
        :loading="logLoading"
        :selected-commit-hash="selectedCommitHash"
        @refresh="emit('refresh-log')"
        @select-commit="emit('select-commit', $event)"
      />

      <!-- 标签 3：分支与远程 (Branches & Remotes & SSH Key Center) -->
      <GitBranchesRemotesTab
        v-else
        :project="project"
        :workspace="workspace"
        :branches="branches"
        :branches-loading="branchesLoading"
        :remotes="remotes"
        :remotes-loading="remotesLoading"
        :connection-test-result="connectionTestResult"
        :testing-connection="testingConnection"
        :git-action-busy="gitActionBusy"
        :can-write-git="canWriteGit"
        :can-manage-project="canManageProject"
        @refresh-branches="emit('refresh-branches')"
        @open-create-branch="emit('open-create-branch', $event)"
        @checkout-branch="emit('checkout-branch', $event)"
        @refresh-remotes="emit('refresh-remotes')"
        @open-add-remote="emit('open-add-remote')"
        @open-edit-remote="emit('open-edit-remote', $event)"
        @remove-remote="emit('remove-remote', $event)"
        @test-connection="emit('test-connection', $event)"
        @open-ssh-center="emit('open-ssh-center')"
        @open-edit-project="emit('open-edit-project')"
      />
    </template>
  </aside>
</template>
