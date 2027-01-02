<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import type {
  DesktopDevGitBranchOperationResult,
  DesktopDevGitMergeMode,
  DesktopDevGitRebaseAction,
  DesktopDevGitCherryPickAction,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import type { BranchActionRequest } from "../helpers/gitMenu";

const feedback = useAppFeedback();
const t = useEditorText();
const props = defineProps<{
  api: DesktopDevWorkbench;
  workspaceId?: string | null;
  request: BranchActionRequest;
  currentBranch?: string | null;
  preferredRemote?: string;
  busy: boolean;
  blocked?: string;
}>();

const emit = defineEmits<{
  close: [];
  busy: [value: boolean];
  done: [result: DesktopDevGitBranchOperationResult];
}>();

const submitting = ref(false);

// Delete state
const forceDelete = ref(false);
const deleteRemote = ref(false);
const remoteName = ref("origin");
const remoteBranch = ref("");

// Rename state
const newBranchName = ref("");

// Merge state
const mergeMode = ref<DesktopDevGitMergeMode>("default");

// Rebase state
const rebaseAction = ref<DesktopDevGitRebaseAction>("start");

// Cherry-pick state
const cherryPickAction = ref<DesktopDevGitCherryPickAction>("apply");

function initFromRequest(req: BranchActionRequest): void {
  if (req.kind === "delete") {
    forceDelete.value = false;
    deleteRemote.value = false;
    if (req.upstream && req.upstream.includes("/")) {
      const idx = req.upstream.indexOf("/");
      remoteName.value = req.upstream.slice(0, idx) || props.preferredRemote || "origin";
      remoteBranch.value = req.upstream.slice(idx + 1) || req.branch;
    } else {
      remoteName.value = props.preferredRemote || "origin";
      remoteBranch.value = req.branch;
    }
  } else if (req.kind === "rename") {
    newBranchName.value = req.branch;
  } else if (req.kind === "merge") {
    mergeMode.value = "default";
  } else if (req.kind === "rebase") {
    rebaseAction.value = "start";
  } else if (req.kind === "cherry-pick") {
    cherryPickAction.value = "apply";
  }
}

watch(() => props.request, initFromRequest, { immediate: true });

const title = computed(() => {
  const req = props.request;
  if (req.kind === "delete") return req.isRemote ? "删除远程分支" : "删除本地分支";
  if (req.kind === "rename") return "重命名本地分支";
  if (req.kind === "merge") return "合并分支";
  if (req.kind === "rebase") return "变基分支 (Rebase)";
  return "拣选提交 (Cherry-pick)";
});

const confirmText = computed(() => {
  const req = props.request;
  if (req.kind === "delete") return deleteRemote.value ? "删除本地与远程分支" : "确认删除";
  if (req.kind === "rename") return "确认重命名";
  if (req.kind === "merge") return mergeMode.value === "abort" ? "中止合并" : "执行合并";
  if (req.kind === "rebase") {
    if (rebaseAction.value === "abort") return "中止变基";
    if (rebaseAction.value === "continue") return "继续变基";
    return "执行变基";
  }
  if (cherryPickAction.value === "abort") return "中止拣选";
  if (cherryPickAction.value === "continue") return "继续拣选";
  return "执行拣选";
});

const blockedReason = computed(() =>
  props.request.kind !== "delete" && props.request.kind !== "rename" ? props.blocked : undefined,
);
watch(
  blockedReason,
  (reason) => {
    if (reason) void feedback.tip.warning(reason);
  },
  { immediate: true },
);

const confirmDisabled = computed(() => {
  if (submitting.value || props.busy || !props.workspaceId) return true;
  if (blockedReason.value) {
    return true;
  }
  if (props.request.kind === "rename") {
    const trimmed = newBranchName.value.trim();
    return !trimmed || trimmed === props.request.branch;
  }
  if (props.request.kind === "delete" && !props.request.isRemote && deleteRemote.value) {
    return !remoteName.value.trim() || !remoteBranch.value.trim();
  }
  return false;
});

async function submit(): Promise<void> {
  const id = props.workspaceId;
  if (!id || confirmDisabled.value) return;
  submitting.value = true;
  emit("busy", true);
  try {
    const req = props.request;
    let result: DesktopDevGitBranchOperationResult;
    if (req.kind === "delete") {
      result = await props.api.gitDeleteBranch(id, {
        branch: req.branch,
        isRemote: req.isRemote,
        force: req.isRemote ? false : forceDelete.value,
        deleteRemote: req.isRemote ? false : deleteRemote.value,
        remoteName: !req.isRemote && deleteRemote.value ? remoteName.value.trim() : null,
        remoteBranch: !req.isRemote && deleteRemote.value ? remoteBranch.value.trim() : null,
      });
    } else if (req.kind === "rename") {
      result = await props.api.gitRenameBranch(id, {
        oldBranch: req.branch,
        newBranch: newBranchName.value.trim(),
      });
    } else if (req.kind === "merge") {
      result = await props.api.gitMergeBranch(id, {
        sourceBranch: mergeMode.value === "abort" ? null : req.branch,
        mode: mergeMode.value,
      });
    } else if (req.kind === "rebase") {
      result = await props.api.gitRebaseBranch(id, {
        ontoBranch: rebaseAction.value === "start" ? req.branch : null,
        action: rebaseAction.value,
      });
    } else {
      result = await props.api.gitCherryPick(id, {
        commitHash: cherryPickAction.value === "apply" ? req.commitHash : null,
        action: cherryPickAction.value,
      });
    }
    emit("done", result);
    emit("close");
  } catch (e) {
    void feedback.notifyError(e, t("执行 Git 分支操作失败", "Git branch operation failed"));
  } finally {
    submitting.value = false;
    emit("busy", false);
  }
}
</script>

<template>
  <FormModal
    class="hw-compact-modal"
    open
    :title="title"
    :confirm-text="confirmText"
    busy-text="执行中…"
    :busy="submitting"
    :maximizable="false"
    :show-reset="false"
    :confirm-disabled="confirmDisabled"
    @cancel="emit('close')"
    @confirm="submit"
  >
    <div class="gba-body">
      <template v-if="request.kind === 'delete'">
        <p v-if="request.isRemote" class="gba-desc">
          确定要从远程仓库永久删除分支 <code>{{ request.branch }}</code> 吗？此操作会执行
          <code>git push --delete</code>，不可撤销。
        </p>
        <template v-else>
          <p class="gba-desc">
            确定要删除本地分支 <code>{{ request.branch }}</code> 吗？
            <template v-if="request.upstream">
              （跟踪上游：<code>{{ request.upstream }}</code
              >）
            </template>
          </p>
          <label class="square-switch-row">
            <input
              v-model="forceDelete"
              type="checkbox"
              class="square-switch-input"
              :disabled="submitting"
            />
            <strong>强制删除未合并分支 (git branch -D)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="deleteRemote"
              type="checkbox"
              class="square-switch-input"
              :disabled="submitting"
            />
            <strong>同时删除远程分支 (git push --delete)</strong>
          </label>
          <div v-if="deleteRemote" class="gba-remote-grid">
            <label class="gba-field">
              <span>远程仓库</span>
              <TextInput
                :model-value="remoteName"
                placeholder="origin"
                :disabled="submitting"
                @update:model-value="remoteName = $event"
              />
            </label>
            <label class="gba-field">
              <span>远端分支名</span>
              <TextInput
                :model-value="remoteBranch"
                :placeholder="request.branch"
                :disabled="submitting"
                @update:model-value="remoteBranch = $event"
              />
            </label>
          </div>
        </template>
      </template>

      <template v-else-if="request.kind === 'rename'">
        <p class="gba-desc">
          原分支名称：<code>{{ request.branch }}</code>
        </p>
        <label class="gba-field">
          <span>新分支名称</span>
          <TextInput
            :model-value="newBranchName"
            placeholder="例如 feature/new-name"
            :disabled="submitting"
            @update:model-value="newBranchName = $event"
          />
        </label>
      </template>

      <template v-else-if="request.kind === 'merge'">
        <p class="gba-desc">
          将 <code>{{ request.branch }}</code> 合并到当前分支
          <code>{{ currentBranch || "HEAD" }}</code>
        </p>
        <label class="gba-field">
          <span>合并策略</span>
          <select v-model="mergeMode" :disabled="submitting">
            <option value="default">默认合并（允许快进 Fast-Forward）</option>
            <option value="no-ff">保留合并提交 (--no-ff)</option>
            <option value="squash">压缩合并至暂存区 (--squash)</option>
            <option value="abort">中止当前进行中的冲突合并 (--abort)</option>
          </select>
        </label>
      </template>

      <template v-else-if="request.kind === 'rebase'">
        <p class="gba-desc">
          将当前分支 <code>{{ currentBranch || "HEAD" }}</code> 变基到
          <code>{{ request.branch }}</code>
        </p>
        <label class="gba-field">
          <span>变基操作</span>
          <select v-model="rebaseAction" :disabled="submitting">
            <option value="start">开始变基 (git rebase {{ request.branch }})</option>
            <option value="continue">继续已解决冲突的变基 (--continue)</option>
            <option value="abort">中止当前变基并恢复 (--abort)</option>
          </select>
        </label>
      </template>

      <template v-else>
        <p class="gba-desc">
          将提交 <code>{{ request.shortHash }}</code
          >（{{ request.subject }}）拣选到当前分支
          <code>{{ currentBranch || "HEAD" }}</code>
        </p>
        <label class="gba-field">
          <span>拣选操作</span>
          <select v-model="cherryPickAction" :disabled="submitting">
            <option value="apply">应用此提交 (git cherry-pick {{ request.shortHash }})</option>
            <option value="continue">继续已解决冲突的拣选 (--continue)</option>
            <option value="abort">中止当前拣选并恢复 (--abort)</option>
          </select>
        </label>
      </template>
    </div>
  </FormModal>
</template>

<style scoped>
.gba-body {
  display: grid;
  gap: 10px;
  font: 13px/1.55 var(--font-sans);
}
.gba-desc {
  margin: 0;
  color: var(--text);
}
.gba-desc code {
  font-family: var(--font-mono);
  font-size: 12px;
  padding: 1px 4px;
  border-radius: 3px;
  background: var(--surface-subtle);
}
.gba-field {
  display: grid;
  gap: 4px;
}
.gba-field span {
  font-size: 12px;
  color: var(--text-muted);
}
.gba-field select {
  width: 100%;
  height: 30px;
  padding: 0 8px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: inherit;
}
.gba-remote-grid {
  display: grid;
  grid-template-columns: 1fr 1.4fr;
  gap: 8px;
}
</style>
