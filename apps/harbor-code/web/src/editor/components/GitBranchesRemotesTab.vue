<script setup lang="ts">
import { useGitMenu, type GitAction, type MenuEvent } from "../helpers/gitMenu";
import {
  Activity,
  Trash2,
  Pencil,
  GitPullRequestCreate,
  CornerDownLeft,
  CheckCircle2,
  GitBranch,
  Globe,
  KeyRound,
  Plus,
  RefreshCw,
  Settings2,
  XCircle,
} from "lucide-vue-next";
import { computed, ref } from "vue";
import { formatGitAuthModeLabel } from "../helpers/gitReview";
import type {
  DesktopDevGitBranchItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitRemoteItem,
  DesktopDevProject,
  DesktopDevWorkspace,
} from "../helpers/gitReview";
import { normalizeHostPath } from "../helpers/gitReview";

const props = defineProps<{
  project: DesktopDevProject | null;
  workspace: Pick<DesktopDevWorkspace, "id" | "worktreePath" | "branchName"> | null;
  branches: DesktopDevGitBranchItem[];
  branchesLoading: boolean;
  remotes: DesktopDevGitRemoteItem[];
  remotesLoading: boolean;
  connectionTestResult: DesktopDevGitConnectionTestResult | null;
  testingConnection: boolean;
  gitActionBusy: boolean;
  canWriteGit: boolean;
  canManageProject: boolean;
}>();

const emit = defineEmits<{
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

const query = ref("");
const matches = computed(() =>
  props.branches.filter((b) => b.name.toLowerCase().includes(query.value.trim().toLowerCase())),
);
const localBranches = computed(() => matches.value.filter((b) => !b.isRemote));
const remoteBranches = computed(() => matches.value.filter((b) => b.isRemote));

function isCheckedOutElsewhere(item: DesktopDevGitBranchItem): boolean {
  if (!item.checkedOutWorkspacePath || !props.workspace?.worktreePath) return false;
  return (
    normalizeHostPath(item.checkedOutWorkspacePath) !==
    normalizeHostPath(props.workspace.worktreePath)
  );
}

const projectAuthSummary = computed(() => {
  const proj = props.project;
  if (!proj) return "默认环境";
  const mode = proj.gitAuthMode ?? "default";
  if (mode === "local-ssh-key" && proj.gitSshKeyName) {
    return `${formatGitAuthModeLabel(mode)} · ${proj.gitSshKeyName}`;
  }
  if ((mode === "secret-ssh-key" || mode === "secret-https-token") && proj.gitSecretReference) {
    return `${formatGitAuthModeLabel(mode)} · ${proj.gitSecretReference}`;
  }
  return formatGitAuthModeLabel(mode);
});
const menu = useGitMenu();
function remoteMenu(event: MenuEvent, remote: DesktopDevGitRemoteItem) {
  const disabled = props.gitActionBusy ? "正在执行 Git 操作" : "";
  const actions: GitAction[] = [
    {
      label: "测试连接",
      icon: Activity,
      disabled: props.testingConnection ? "正在测试连接" : "",
      run: () => emit("test-connection", remote.name),
    },
  ];
  if (props.canManageProject)
    actions.push(
      { label: "添加远程仓库…", icon: Plus, disabled, run: () => emit("open-add-remote") },
      {
        label: "修改远程仓库…",
        icon: Pencil,
        disabled,
        run: () => emit("open-edit-remote", remote),
      },
      {
        label: "删除远程仓库…",
        danger: true,
        divider: true,
        icon: Trash2,
        disabled,
        run: () => emit("remove-remote", remote),
      },
    );
  menu.value?.open(event, remote.name, actions);
}
</script>

<template>
  <div class="dw-git-tab-panel dw-branches-scroll" data-testid="git-tab-branches">
    <section class="dw-collab-card" aria-label="本地与远程 Git 分支">
      <div class="dw-collab-card-head">
        <span class="dw-section-title">
          <GitBranch :size="14" />
          <span>本地分支</span>
          <em class="dw-count-badge dw-num">{{ localBranches.length }}</em>
        </span>
        <div class="dw-head-actions">
          <button
            aria-label="新建分支"
            title="新建分支"
            v-if="canWriteGit"
            type="button"
            class="hw-icon"
            :disabled="gitActionBusy"
            data-testid="open-create-branch-btn"
            @click="emit('open-create-branch')"
          >
            <Plus :size="14" />
          </button>
          <button
            type="button"
            class="hw-icon"
            :disabled="branchesLoading"
            title="刷新分支列表"
            aria-label="刷新分支列表"
            @click="emit('refresh-branches')"
          >
            <RefreshCw :size="14" :class="{ 'dw-spin': branchesLoading }" />
          </button>
        </div>
      </div>

      <input
        v-model="query"
        type="search"
        class="dw-git-query"
        aria-label="搜索分支"
        placeholder="搜索本地与远程分支"
      />
      <div v-if="branchesLoading && localBranches.length === 0" class="dw-stash-empty">
        正在读取分支列表…
      </div>
      <div v-else-if="localBranches.length === 0" class="dw-stash-empty">
        {{ query ? "没有匹配的本地分支" : "暂无本地分支记录" }}
      </div>
      <div v-else class="dw-branch-list">
        <div
          v-for="item in localBranches"
          :key="item.name"
          class="dw-branch-row"
          tabindex="0"
          @contextmenu="menu?.branch($event, item)"
          @keydown.shift.f10="menu?.branch($event, item)"
          :class="{ active: item.isCurrent }"
          :data-testid="`local-branch-${item.name}`"
        >
          <div class="dw-branch-info">
            <div class="dw-branch-top">
              <strong class="dw-mono dw-truncate" :title="item.name">{{ item.name }}</strong>
              <span v-if="item.isCurrent" class="dw-tag" data-tone="success">当前检出</span>
              <span v-else-if="isCheckedOutElsewhere(item)" class="dw-tag" data-tone="warning">
                其他工作区占用
              </span>
            </div>
            <div class="dw-branch-sub dw-mono">
              <span>{{ item.commitShortHash || "—" }}</span>
              <span>·</span>
              <span class="dw-truncate" :title="item.upstream ?? '未绑定上游'">
                {{ item.upstream ? `↑ ${item.upstream}` : "未绑定上游" }}
              </span>
            </div>
          </div>

          <div v-if="canWriteGit && !item.isCurrent" class="dw-head-actions">
            <button
              aria-label="切换分支"
              type="button"
              class="hw-icon"
              :disabled="gitActionBusy || isCheckedOutElsewhere(item)"
              :title="
                isCheckedOutElsewhere(item)
                  ? `该分支已在工作区 ${item.checkedOutWorkspacePath} 检出`
                  : `切换当前工作区至分支 ${item.name}`
              "
              @click="emit('checkout-branch', item.name)"
            >
              <CornerDownLeft :size="14" />
            </button>
          </div>
        </div>
      </div>

      <!-- 远程跟踪分支快捷检出 -->
      <template v-if="remoteBranches.length > 0">
        <div class="dw-remote-branches-head">
          <span>远程跟踪分支</span>
          <em class="dw-count-badge dw-num">{{ remoteBranches.length }}</em>
        </div>
        <div class="dw-branch-list">
          <div
            v-for="item in remoteBranches"
            :key="item.name"
            class="dw-branch-row"
            tabindex="0"
            @contextmenu="menu?.branch($event, item)"
            @keydown.shift.f10="menu?.branch($event, item)"
          >
            <div class="dw-branch-info">
              <div class="dw-branch-top">
                <span class="dw-mono dw-truncate" :title="item.name">{{ item.name }}</span>
              </div>
              <div class="dw-branch-sub dw-mono">
                <span>{{ item.commitShortHash || "—" }}</span>
              </div>
            </div>
            <div v-if="canWriteGit" class="dw-head-actions">
              <button
                aria-label="基于此分支新建"
                title="基于此分支新建"
                type="button"
                class="hw-icon"
                :disabled="gitActionBusy"
                @click="emit('open-create-branch', item.name)"
              >
                <GitPullRequestCreate :size="14" />
              </button>
            </div>
          </div>
        </div>
      </template>
    </section>
    <section class="dw-collab-card" aria-label="Git 远程仓库与连通性诊断">
      <div class="dw-collab-card-head">
        <span class="dw-section-title">
          <Globe :size="14" />
          <span>远程仓库</span>
          <em class="dw-count-badge dw-num">{{ remotes.length }}</em>
        </span>
        <div class="dw-head-actions">
          <button
            aria-label="测试远程连接"
            type="button"
            class="hw-icon"
            :disabled="testingConnection || remotes.length === 0"
            title="使用当前项目绑定的凭据执行 git ls-remote 握手诊断"
            data-testid="test-git-connection-btn"
            @click="emit('test-connection')"
          >
            <Activity :size="14" :class="{ 'dw-spin': testingConnection }" />
          </button>
          <button
            aria-label="配置远程"
            title="配置远程"
            v-if="canManageProject"
            type="button"
            class="hw-icon"
            data-testid="add-git-remote-btn"
            @click="emit('open-add-remote')"
          >
            <Plus :size="14" />
          </button>
          <button
            type="button"
            class="hw-icon"
            :disabled="remotesLoading"
            title="刷新远程仓库列表"
            aria-label="刷新远程仓库"
            @click="emit('refresh-remotes')"
          >
            <RefreshCw :size="14" :class="{ 'dw-spin': remotesLoading }" />
          </button>
        </div>
      </div>

      <!-- 连通性测试只读诊断状态卡片（短状态词 nowrap 不换行，排障说明独占整行自然折行） -->
      <div
        v-if="connectionTestResult"
        class="dw-conn-diagnostic-card"
        :data-reachable="connectionTestResult.reachable"
        role="status"
        data-testid="git-connection-test-card"
      >
        <div class="dw-conn-diagnostic-top">
          <span class="dw-conn-title">
            <CheckCircle2 v-if="connectionTestResult.reachable" :size="14" />
            <XCircle v-else :size="14" />
            <strong class="dw-mono">{{ connectionTestResult.remoteName }}</strong>
          </span>
          <span class="dw-tag" :data-tone="connectionTestResult.reachable ? 'success' : 'danger'">
            {{ connectionTestResult.reachable ? "连通正常" : "连接失败" }}
          </span>
        </div>
        <div class="dw-conn-metrics dw-num">
          <span
            >延迟: <strong class="dw-mono">{{ connectionTestResult.latencyMs }} ms</strong></span
          >
          <span>认证: {{ formatGitAuthModeLabel(connectionTestResult.authMode) }}</span>
          <span v-if="connectionTestResult.defaultBranch">
            默认分支: <strong class="dw-mono">{{ connectionTestResult.defaultBranch }}</strong>
          </span>
          <span>远端引用: {{ connectionTestResult.headCount }}</span>
        </div>
        <p class="dw-conn-message">{{ connectionTestResult.message }}</p>
      </div>

      <div v-if="remotesLoading && remotes.length === 0" class="dw-stash-empty">
        正在加载远程仓库配置…
      </div>
      <div v-else-if="remotes.length === 0" class="dw-inline-empty">
        <span>尚未配置 origin 等远程仓库地址</span>
        <button
          aria-label="添加 origin 远程仓库"
          title="添加 origin 远程仓库"
          v-if="canManageProject"
          type="button"
          class="hw-icon"
          @click="emit('open-add-remote')"
        >
          <Plus :size="14" />
        </button>
      </div>
      <div v-else class="dw-remote-list">
        <div
          v-for="remote in remotes"
          :key="remote.name"
          class="dw-remote-item"
          tabindex="0"
          @contextmenu="remoteMenu($event, remote)"
          @keydown.shift.f10="remoteMenu($event, remote)"
          :data-testid="`remote-item-${remote.name}`"
        >
          <div class="dw-remote-main">
            <div class="dw-remote-title-row">
              <strong class="dw-mono">{{ remote.name }}</strong>
              <div class="dw-head-actions">
                <button
                  aria-label="测试连接"
                  title="测试连接"
                  type="button"
                  class="hw-icon"
                  :disabled="testingConnection"
                  @click="emit('test-connection', remote.name)"
                >
                  <Activity :size="14" />
                </button>
                <button
                  aria-label="修改远程仓库"
                  title="修改远程仓库"
                  v-if="canManageProject"
                  type="button"
                  class="hw-icon"
                  :disabled="gitActionBusy"
                  @click="emit('open-edit-remote', remote)"
                >
                  <Pencil :size="14" />
                </button>
                <button
                  aria-label="删除远程仓库"
                  title="删除远程仓库"
                  v-if="canManageProject"
                  type="button"
                  class="hw-icon"
                  data-danger="true"
                  :disabled="gitActionBusy"
                  @click="emit('remove-remote', remote)"
                >
                  <Trash2 :size="14" />
                </button>
              </div>
            </div>
            <span class="dw-remote-url dw-mono dw-truncate" :title="remote.fetchUrl">
              {{ remote.fetchUrl }}
            </span>
          </div>
        </div>
      </div>
    </section>

    <section class="dw-collab-card" aria-label="SSH 密钥与远程凭据配置">
      <div class="dw-collab-card-head">
        <span class="dw-section-title">
          <KeyRound :size="14" />
          <span>SSH 密钥与凭据绑定</span>
        </span>
        <span class="dw-tag" data-tone="info">{{
          formatGitAuthModeLabel(project?.gitAuthMode)
        }}</span>
      </div>

      <p class="dw-collab-card-desc dw-mono dw-truncate" :title="projectAuthSummary">
        当前项目凭据：{{ projectAuthSummary }}
      </p>

      <div class="dw-collab-card-actions">
        <button
          aria-label="SSH 密钥与凭据中心"
          title="SSH 密钥与凭据中心"
          type="button"
          class="hw-icon"
          data-testid="open-ssh-key-center-btn"
          @click="emit('open-ssh-center')"
        >
          <KeyRound :size="14" />
        </button>
        <button
          aria-label="项目凭据设置"
          title="项目凭据设置"
          v-if="canManageProject && project"
          type="button"
          class="hw-icon"
          @click="emit('open-edit-project')"
        >
          <Settings2 :size="14" />
        </button>
      </div>
    </section>
  </div>
</template>
