<script setup lang="ts">
import {
  validateSshKeyGenerateDraft,
  buildGenerateSshKeyPayload,
  type SshKeyGenerateErrors,
} from "../helpers/sshKeys";
import type {
  DesktopDevSshKeyList,
  DesktopDevGitStashPushInput,
  DesktopDevGitStashApplyInput,
} from "@mistyberry/desktop-sdk";
import SshKeyCenterModal from "./SshKeyCenterModal.vue";
import type {
  createDesktopClient,
  DesktopDevGitStatus,
  DesktopDevProject,
  DesktopDevGitStashItem,
  DesktopDevGitRemoteItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitBranchItem,
  DesktopDevGitCommitItem,
} from "@mistyberry/desktop-sdk";
import { ref, computed, watch, onBeforeUnmount } from "vue";
import { useGitMenu, confirmGitAction } from "../helpers/gitMenu";
import { commitSelection, stageSelection } from "../helpers/repositoryActions";
import {
  categorizeGitFiles,
  normalizeHostPath,
  validateRemoteDraft,
  buildSaveRemotePayload,
  type CategorizedGitFile,
  type GitCollabTab,
  type RemoteFormDraft,
  type RemoteFormErrors,
} from "../helpers/gitReview";
import type { GitPatchFile } from "../helpers/gitLog";
import type { CommitPreferences } from "../workspace/layout";
import GitReviewPane from "./GitReviewPane.vue";
import RemoteFormModal from "./RemoteFormModal.vue";

const props = defineProps<{
  client: ReturnType<typeof createDesktopClient>;
  id: string;
  projectId: string;
  root: string;
  revision: number;
  writable: boolean;
  manage: boolean;
  busy: boolean;
  blocked: string;
  logEnabled: boolean;
  preferences: CommitPreferences;
}>();
const tab = defineModel<GitCollabTab>("tab", { required: true });
const draft = defineModel<string>("draft", { required: true });
const rebase = defineModel<boolean>("rebase", { required: true });
const upstream = defineModel<boolean>("upstream", { required: true });
const emit = defineEmits<{
  status: [status: DesktopDevGitStatus | null];
  log: [];
  edit: [path: string];
  compare: [path: string];
  patch: [file: GitPatchFile];
  create: [start?: string];
  checkout: [branch: string];
  agent: [];
  error: [msg: string];
  busy: [value: boolean];
  refresh: [branch: string | null, close: boolean];
}>();
const api = props.client.devWorkbench;
const menu = useGitMenu();
const { id, projectId, root } = props;
let alive = true;
onBeforeUnmount(() => {
  alive = false;
});
const status = ref<DesktopDevGitStatus | null>(null);
watch(status, (value) => emit("status", value));
const project = ref<DesktopDevProject | null>(null);
const workspace = computed(() => ({
  id,
  worktreePath: root,
  branchName: status.value?.branchName ?? status.value?.branch ?? "",
}));
const groups = computed(() => categorizeGitFiles(status.value));
const loading = ref(false),
  stashing = ref(false),
  all = ref(false),
  committing = ref(false),
  testing = ref(false);
const stashes = ref<DesktopDevGitStashItem[]>([]);
const commits = ref<DesktopDevGitCommitItem[]>([]);
const branches = ref<DesktopDevGitBranchItem[]>([]);
const remotes = ref<DesktopDevGitRemoteItem[]>([]);
const connection = ref<DesktopDevGitConnectionTestResult | null>(null);
const selectedHash = ref<string | null>(null);
const valid = () => alive && props.writable && !!status.value?.isGitRepository;
function report(error: unknown) {
  if (alive) emit("error", error instanceof Error ? error.message : "Git 操作失败");
}
let generation = 0;
async function refresh() {
  const seq = ++generation;
  loading.value = true;
  try {
    const result = await api.gitStatus(id);
    if (seq !== generation || !alive) return;
    if (
      (result.workspaceId && result.workspaceId !== id) ||
      (result.worktreePath && normalizeHostPath(result.worktreePath) !== normalizeHostPath(root))
    )
      throw Error("工作树路径已变化，请重新打开工作区");
    status.value = result;
    if (!result.isGitRepository) return;
    if (tab.value === "branches") {
      const [refs, urls, projects] = await Promise.all([
        api.gitBranches(id),
        api.gitRemotes(projectId),
        api.projects(),
      ]);
      if (seq !== generation) return;
      branches.value = refs.items;
      remotes.value = urls.items;
      project.value = Array.isArray(projects)
        ? (projects.find((p) => p.id === projectId) ?? null)
        : null;
    } else if (tab.value === "history") {
      const log = await api.gitLog(id, 300);
      if (seq === generation) commits.value = log.items;
    } else if (stashing.value) {
      const stack = await api.gitStashes(id);
      if (seq === generation) stashes.value = stack.items;
    }
  } catch (e) {
    if (seq === generation) {
      status.value = null;
      report(e);
    }
  } finally {
    if (seq === generation) loading.value = false;
  }
}
watch([tab, stashing, () => props.revision], refresh, { immediate: true });
async function run(action: () => Promise<void>, close = false, manage = false) {
  if (props.busy || !valid() || (manage && !props.manage)) return;
  if (close && props.blocked) return emit("error", props.blocked);
  emit("busy", true);
  try {
    await action();
    if (alive) emit("refresh", workspace.value.branchName, close);
  } catch (e) {
    report(e);
    if (alive) void refresh();
  } finally {
    emit("busy", false);
  }
}
function stage(paths: string[], unstage: boolean) {
  void run(() => stageSelection(api, id, paths, unstage, valid, (next) => (status.value = next)));
}
function stageAll(unstage: boolean) {
  void run(async () => {
    status.value = await api.gitStage(id, { all: true, unstage });
  });
}
function commit() {
  void run(async () => {
    committing.value = true;
    try {
      await commitSelection(api, id, groups.value, draft.value, all.value, valid);
      if (alive) {
        draft.value = "";
        all.value = false;
      }
    } finally {
      committing.value = false;
    }
  });
}
async function discard(file?: CategorizedGitFile) {
  const includeUntracked = file ? file.raw.untracked : !!groups.value.untrackedFiles.length;
  try {
    if (
      !(await confirmGitAction(
        props.client.message,
        "放弃变更",
        (file ? "放弃 " + file.path + " 的修改？" : "放弃全部变更？") +
          (includeUntracked ? "未跟踪文件也会被删除。" : "") +
          "此操作无法撤销。",
        "放弃",
        true,
      ))
    )
      return;
    await run(async () => {
      status.value = await api.gitDiscard(id, {
        ...(file ? { paths: [file.path] } : { all: true }),
        includeUntracked,
      });
    }, true);
  } catch (e) {
    report(e);
  }
}
async function drop(item: DesktopDevGitStashItem) {
  try {
    if (
      await confirmGitAction(
        props.client.message,
        "删除暂存记录",
        "永久删除 " + item.stashRef + "？",
        "删除",
        true,
      )
    )
      await run(async () => {
        stashes.value = (await api.gitStashDrop(id, { index: item.index })).items;
      });
  } catch (e) {
    report(e);
  }
}
let previewSeq = 0;
async function preview(file?: CategorizedGitFile) {
  if (!file) return;
  const seq = ++previewSeq;
  if (!file.stagedQuery && file.badge !== "D" && !file.raw.staged)
    return emit("compare", file.path);
  try {
    const result = await api.gitDiff(id, { path: file.path, staged: file.stagedQuery });
    if (alive && seq === previewSeq)
      emit("patch", {
        path: file.path,
        hash: file.stagedQuery ? "已暂存" : "工作树",
        diff: result.diff,
        truncated: result.truncated,
      });
  } catch (e) {
    report(e);
  }
}
async function history(commit: DesktopDevGitCommitItem) {
  const seq = ++previewSeq;
  try {
    selectedHash.value = commit.hash;
    const result = await api.gitCommitDetail(id, commit.hash);
    if (alive && seq === previewSeq)
      emit("patch", {
        path: result.subject,
        hash: result.shortHash,
        diff: result.diff,
        truncated: result.truncated,
      });
  } catch (e) {
    report(e);
  }
}
const remote = ref<RemoteFormDraft>({ name: "", url: "" }),
  initial = ref<RemoteFormDraft>(),
  editing = ref<string | null>(null),
  errors = ref<RemoteFormErrors>({});
function openRemote(item?: DesktopDevGitRemoteItem) {
  if (!props.manage) return;
  editing.value = item?.name ?? null;
  initial.value = {
    name: item?.name ?? (remotes.value.some((r) => r.name === "origin") ? "" : "origin"),
    url: item?.fetchUrl || item?.pushUrl || "",
  };
  remote.value = { ...initial.value };
  errors.value = {};
}
function saveRemote() {
  errors.value = validateRemoteDraft(remote.value).errors;
  if (Object.keys(errors.value).length || !initial.value) return;
  void run(
    async () => {
      remotes.value = (
        await api.gitSaveRemote(projectId, buildSaveRemotePayload(remote.value))
      ).items;
      initial.value = undefined;
      connection.value = null;
    },
    false,
    true,
  );
}
async function removeRemote(item: DesktopDevGitRemoteItem) {
  try {
    if (
      await confirmGitAction(
        props.client.message,
        "删除远程仓库配置",
        "移除 " + item.name + " 的本地配置？",
        "移除",
        true,
      )
    )
      await run(
        async () => {
          remotes.value = (await api.gitRemoveRemote(projectId, item.name)).items;
          connection.value = null;
        },
        false,
        true,
      );
  } catch (e) {
    report(e);
  }
}
async function test(remoteName?: string) {
  if (testing.value) return;
  testing.value = true;
  try {
    connection.value = await api.testGitConnection(projectId, { remoteName });
  } catch (e) {
    report(e);
  } finally {
    testing.value = false;
  }
}

const keys = ref<DesktopDevSshKeyList>(),
  sshOpen = ref(false),
  sshBusy = ref(false),
  generating = ref(false);
const keyDraft = ref({ name: "", comment: "" }),
  keyErrors = ref<SshKeyGenerateErrors>({});
async function readKeys() {
  if (sshBusy.value) return;
  sshBusy.value = true;
  try {
    keys.value = await api.listSshKeys();
    sshOpen.value = true;
  } catch (e) {
    report(e);
  } finally {
    sshBusy.value = false;
  }
}
async function generateKey() {
  if (!props.manage || generating.value || sshBusy.value) return;
  const check = validateSshKeyGenerateDraft(keyDraft.value);
  keyErrors.value = check.errors;
  if (!check.valid) return;
  generating.value = true;
  try {
    await api.generateSshKey(buildGenerateSshKeyPayload(keyDraft.value));
    keyDraft.value = { name: "", comment: "" };
    await readKeys();
  } catch (e) {
    report(e);
  } finally {
    generating.value = false;
  }
}
function pushStash(input: DesktopDevGitStashPushInput) {
  void run(async () => {
    stashes.value = (await api.gitStashPush(id, input)).items;
  }, true);
}
function applyStash(input: DesktopDevGitStashApplyInput) {
  void run(async () => {
    stashes.value = (await api.gitStashApply(id, input)).items;
  }, true);
}
</script>
<template>
  <GitReviewPane
    :client="client"
    :preferences="preferences"
    :workspace="workspace"
    :project="project"
    :active-tab="tab"
    :git-status="status"
    :git-loading="loading"
    :git-action-busy="busy || loading"
    :syncing-op="null"
    :pull-rebase="rebase"
    :push-set-upstream="upstream"
    :can-write-git="writable && !!status?.isGitRepository"
    :can-manage-project="manage"
    :forge-available="false"
    :checkpoint-available="false"
    v-bind="groups"
    :selected-target="null"
    v-model:commit-message="draft"
    v-model:auto-stage-all="all"
    :committing="committing"
    :stashes="stashes"
    :stash-loading="loading"
    :stash-drawer-open="stashing"
    :commits="commits"
    :log-loading="loading"
    :selected-commit-hash="selectedHash"
    :branches="branches"
    :branches-loading="loading"
    :remotes="remotes"
    :remotes-loading="loading"
    :connection-test-result="connection"
    :testing-connection="testing"
    :log-enabled="logEnabled"
    @update:active-tab="tab = $event"
    @update:pull-rebase="rebase = $event"
    @update:push-set-upstream="upstream = $event"
    @refresh="refresh"
    @refresh-branches="refresh"
    @refresh-remotes="refresh"
    @refresh-log="refresh"
    @select-commit="history"
    @log="emit('log')"
    @copy-path="menu?.copy($event)"
    @fetch="menu?.sync('fetch')"
    @pull="menu?.sync('pull')"
    @push="menu?.sync('push')"
    @preview="preview"
    @edit-file="emit('edit', $event.path)"
    @stage-paths="stage"
    @stage-all="stageAll(false)"
    @unstage-all="stageAll(true)"
    @discard-file="discard"
    @discard-all="discard()"
    @commit="commit"
    @quick-stash="
      stashing = !stashing;
      tab = 'changes';
    "
    @toggle-stash-drawer="stashing = !stashing"
    @stash-push="pushStash"
    @stash-apply="applyStash"
    @stash-drop="drop"
    @open-create-branch="emit('create', $event)"
    @checkout-branch="emit('checkout', $event)"
    @open-add-remote="openRemote()"
    @open-edit-remote="openRemote"
    @remove-remote="removeRemote"
    @test-connection="test"
    @open-ssh-center="readKeys"
    @open-edit-project="emit('agent')"
  />
  <SshKeyCenterModal
    v-if="keys && sshOpen"
    open
    :ssh-directory="keys.sshDirectory"
    :keys="keys.items"
    :loading="sshBusy"
    :generating="generating"
    :can-manage-project="manage"
    :allow-pick-for-project="false"
    :selected-project-key-name="project?.gitSshKeyName ?? ''"
    v-model:draft="keyDraft"
    :errors="keyErrors"
    @close="sshOpen = false"
    @refresh="readKeys"
    @generate="generateKey"
    @copy-public-key="menu?.copy($event.publicKey)"
  />
  <RemoteFormModal
    v-if="initial"
    open
    :busy="busy"
    :editing-remote-name="editing"
    v-model:draft="remote"
    :errors="errors"
    @reset="
      remote = { ...initial };
      errors = {};
    "
    @cancel="initial = undefined"
    @submit="saveRemote"
  />
</template>
