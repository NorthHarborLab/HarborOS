<script setup lang="ts">
import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import type { CommitPreferences } from "../workspace/layout";
import CommitHeightGrip from "./CommitHeightGrip.vue";
import CommitMessageDialog from "./CommitMessageDialog.vue";
import { Sparkles } from "lucide-vue-next";
import { handleEnter } from "../helpers/keyboard";
import {
  Archive,
  ArchiveRestore,
  Trash2,
  PackageOpen,
  Minus,
  Eye,
  FilePenLine,
  X,
  GitCommitHorizontal,
  Plus,
  RotateCcw,
} from "lucide-vue-next";
import { useGitMenu, type MenuEvent } from "../helpers/gitMenu";
import GitChangeTree from "./GitChangeTree.vue";
import { computed, ref } from "vue";
import type {
  CategorizedGitFile,
  DesktopDevGitStashItem,
  SelectedDiffTarget,
} from "../helpers/gitReview";
import { formatRelativeOrShortTime } from "../helpers/gitReview";

const props = defineProps<{
  client?: ReturnType<typeof createDesktopClient>;
  preferences?: CommitPreferences;
  workspaceId: string;
  canWriteGit: boolean;
  gitActionBusy: boolean;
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
}>();

const emit = defineEmits<{
  "edit-file": [file: CategorizedGitFile];
  "stage-paths": [paths: string[], unstage: boolean];
  "discard-file": [file: CategorizedGitFile];
  "stage-all": [];
  "unstage-all": [];
  "discard-all": [];
  preview: [file?: CategorizedGitFile];
  "update:commitMessage": [value: string];
  "update:autoStageAll": [value: boolean];
  commit: [];
  "toggle-stash-drawer": [];
  "stash-push": [payload: { message: string; includeUntracked: boolean }];
  "stash-apply": [payload: { index: number; pop: boolean }];
  "stash-drop": [stash: DesktopDevGitStashItem];
}>();

const menu = useGitMenu();
const aiOpen = ref(false);
function stashMenu(event: MenuEvent, item: DesktopDevGitStashItem) {
  if (!props.canWriteGit) return;
  const disabled = props.gitActionBusy ? "正在执行 Git 操作" : "";
  menu.value?.open(event, item.stashRef, [
    {
      label: "应用并保留暂存记录",
      icon: ArchiveRestore,
      disabled,
      run: () => emit("stash-apply", { index: item.index, pop: false }),
    },
    {
      label: "应用并弹出暂存记录",
      icon: PackageOpen,
      disabled,
      run: () => emit("stash-apply", { index: item.index, pop: true }),
    },
    {
      label: "丢弃暂存记录…",
      icon: Trash2,
      disabled,
      divider: true,
      danger: true,
      run: () => emit("stash-drop", item),
    },
  ]);
}
const stashMessage = ref("");
const stashIncludeUntracked = ref(true);

const groups = computed(() => [
  { id: "staged", label: "已暂存", staged: true, files: props.stagedFiles },
  { id: "unstaged", label: "变更", files: props.unstagedFiles },
  { id: "untracked", label: "未跟踪", files: props.untrackedFiles },
]);
const picked = ref("");
const pickedFile = computed(() => {
  const selected = groups.value
    .flatMap((group) => group.files)
    .find((file) => file.key === picked.value);
  if (selected) return selected;
  const target = props.selectedTarget;
  return groups.value
    .find((g) => g.id === target?.section)
    ?.files.find((file) => file.path === target?.path);
});
const canCommit = computed(
  () =>
    props.canWriteGit &&
    !props.committing &&
    !props.gitActionBusy &&
    !!props.commitMessage.trim() &&
    (props.stagedFiles.length > 0 || (props.autoStageAll && props.totalCount > 0)),
);
function onCommitKeydown(event: KeyboardEvent): void {
  if (canCommit.value && (event.ctrlKey || event.metaKey)) handleEnter(event, () => emit("commit"));
}

function handlePushStash(): void {
  if (!props.canWriteGit || props.gitActionBusy || props.totalCount === 0) return;
  emit("stash-push", {
    message: stashMessage.value.trim(),
    includeUntracked: stashIncludeUntracked.value,
  });
  stashMessage.value = "";
}
</script>

<template>
  <div class="dw-git-tab-panel dw-changes" data-testid="git-tab-changes">
    <!-- 可展开 Stash 暂存栈管理区 -->
    <section v-if="stashDrawerOpen" class="dw-stash-section" aria-label="Git Stash 暂存栈">
      <div class="dw-stash-body">
        <div class="dw-stash-top">
          <Archive :size="14" />暂存栈 · {{ stashes.length }}<span class="dw-spacer" /><button
            type="button"
            class="hw-icon"
            aria-label="收起暂存栈"
            title="收起暂存栈"
            data-testid="toggle-stash-panel-btn"
            @click="emit('toggle-stash-drawer')"
          >
            <X :size="14" />
          </button>
        </div>
        <div v-if="canWriteGit" class="dw-stash-create-box">
          <div class="dw-stash-input-row">
            <input
              v-model="stashMessage"
              type="text"
              maxlength="240"
              class="dw-stash-input"
              :disabled="gitActionBusy || totalCount === 0"
              placeholder="可选暂存说明（留空自动生成 WIP 摘要）…"
              aria-label="Stash 暂存说明"
              data-testid="git-stash-message-input"
              @keydown="handleEnter($event, handlePushStash)"
            />
            <button
              type="button"
              class="hw-icon"
              title="压入暂存栈"
              aria-label="压入暂存栈"
              :disabled="gitActionBusy || totalCount === 0"
              data-testid="git-stash-push-btn"
              @click="handlePushStash"
            >
              <Plus :size="14" />
            </button>
          </div>
          <label class="square-switch-row">
            <input
              v-model="stashIncludeUntracked"
              type="checkbox"
              class="square-switch-input"
              :disabled="gitActionBusy"
            />
            <strong>包含未跟踪文件 (-u)</strong>
          </label>
        </div>

        <div v-if="stashLoading && stashes.length === 0" class="dw-stash-empty">
          正在读取暂存栈…
        </div>
        <div v-else-if="stashes.length === 0" class="dw-stash-empty">当前工作区暂无 Stash 记录</div>
        <div v-else class="dw-stash-list">
          <div
            v-for="item in stashes"
            :key="item.stashRef"
            class="dw-stash-row"
            tabindex="0"
            @contextmenu="stashMenu($event, item)"
            @keydown.shift.f10="stashMenu($event, item)"
            :data-testid="`stash-item-${item.index}`"
          >
            <div class="dw-stash-meta">
              <div class="dw-stash-top">
                <span class="dw-head-sha dw-mono">{{ item.stashRef }}</span>
                <span v-if="item.branch" class="dw-muted dw-mono">{{ item.branch }}</span>
                <span class="dw-spacer" />
                <time class="dw-muted dw-num">{{ formatRelativeOrShortTime(item.createdAt) }}</time>
              </div>
              <p class="dw-stash-msg dw-truncate" :title="item.message">{{ item.message }}</p>
            </div>
            <div v-if="canWriteGit" class="dw-head-actions">
              <button
                type="button"
                class="hw-icon"
                aria-label="恢复暂存记录"
                :disabled="gitActionBusy"
                title="应用暂存修改并保留栈记录 (git stash apply)"
                @click="emit('stash-apply', { index: item.index, pop: false })"
              >
                <ArchiveRestore :size="14" />
              </button>
              <button
                type="button"
                class="hw-icon"
                aria-label="弹出暂存记录"
                :disabled="gitActionBusy"
                title="应用暂存修改并从栈中移除 (git stash pop)"
                @click="emit('stash-apply', { index: item.index, pop: true })"
              >
                <PackageOpen :size="14" />
              </button>
              <button
                type="button"
                class="hw-icon"
                aria-label="丢弃暂存记录"
                data-danger="true"
                :disabled="gitActionBusy"
                title="永久移除该暂存记录 (git stash drop)"
                @click="emit('stash-drop', item)"
              >
                <Trash2 :size="14" />
              </button>
            </div>
          </div>
        </div>
      </div>
    </section>

    <GitChangeTree
      :groups="groups"
      editable
      discardable
      @edit="emit('edit-file', $event)"
      @discard="emit('discard-file', $event)"
      :selected="pickedFile?.key"
      :writable="canWriteGit"
      :busy="gitActionBusy"
      @select="picked = $event.key"
      @preview="emit('preview', $event)"
      @stage="(paths, unstage) => emit('stage-paths', paths, unstage)"
    >
      <template #tools>
        <button
          class="hw-icon"
          type="button"
          title="在主工作区预览差异"
          aria-label="在主工作区预览差异"
          :disabled="!pickedFile"
          @click="emit('preview', pickedFile)"
        >
          <Eye :size="14" />
        </button>
        <template v-if="canWriteGit && totalCount">
          <button
            v-if="unstagedFiles.length || untrackedFiles.length"
            class="hw-icon"
            type="button"
            title="全部暂存（含筛选外文件）"
            aria-label="全部暂存"
            :disabled="gitActionBusy"
            data-testid="git-stage-all-btn"
            @click="emit('stage-all')"
          >
            <Plus :size="16" />
          </button>
          <button
            v-if="stagedFiles.length"
            class="hw-icon"
            type="button"
            title="全部取消暂存"
            aria-label="全部取消暂存"
            :disabled="gitActionBusy"
            @click="emit('unstage-all')"
          >
            <Minus :size="16" />
          </button>
          <button
            class="hw-icon"
            type="button"
            title="放弃全部变更（含筛选外文件）"
            aria-label="放弃全部变更"
            data-danger="true"
            :disabled="gitActionBusy"
            data-testid="git-discard-all-btn"
            @click="emit('discard-all')"
          >
            <RotateCcw :size="14" />
          </button>
        </template>
      </template>
      <template #actions="{ file }">
        <button
          type="button"
          class="hw-icon"
          data-testid="git-edit-file-btn"
          :title="'在 MistyBerry Code 中编辑 ' + file.path"
          :aria-label="'编辑 ' + file.path"
          @click="emit('edit-file', file)"
        >
          <FilePenLine :size="14" />
        </button>
        <button
          v-if="canWriteGit && !file.stagedQuery"
          type="button"
          class="hw-icon"
          data-danger="true"
          :title="'放弃变更 ' + file.path"
          :aria-label="'放弃变更 ' + file.path"
          :disabled="gitActionBusy"
          @click="emit('discard-file', file)"
        >
          <RotateCcw :size="14" />
        </button>
      </template>
    </GitChangeTree>
    <!-- 底部一键 Git Commit 提交框 -->
    <CommitMessageDialog
      v-if="aiOpen && client && preferences && canWriteGit"
      :client="client"
      :workspace-id="workspaceId"
      :preferences="preferences"
      :draft="commitMessage"
      :all="autoStageAll"
      :disabled="gitActionBusy || committing"
      @apply="
        emit('update:commitMessage', $event);
        aiOpen = false;
      "
      @close="aiOpen = false"
    />
    <footer class="dw-git-commit-box" aria-label="Git 提交">
      <CommitHeightGrip v-slot="{ height }">
        <textarea
          :style="{ height: height + 'px' }"
          class="dw-commit-input"
          rows="2"
          :disabled="!canWriteGit || gitActionBusy || committing"
          :value="commitMessage"
          placeholder="提交说明 (Ctrl+Enter)"
          aria-label="Git 提交说明"
          data-testid="git-commit-input"
          @input="emit('update:commitMessage', ($event.target as HTMLTextAreaElement).value)"
          @keydown="onCommitKeydown"
        />
      </CommitHeightGrip>
      <div class="dw-commit-footer">
        <label class="square-switch-row" title="启用后会在提交前暂存整个工作区，包括未勾选的文件">
          <input
            type="checkbox"
            class="square-switch-input"
            :checked="autoStageAll"
            :disabled="!canWriteGit || gitActionBusy || committing"
            @change="emit('update:autoStageAll', ($event.target as HTMLInputElement).checked)"
          />
          <strong>提交全部</strong>
        </label>
        <span class="dw-muted dw-num" v-if="!autoStageAll">已暂存 {{ stagedFiles.length }}</span>
        <button
          v-if="client && preferences && canWriteGit"
          type="button"
          class="hw-icon dw-ai"
          :title="
            !stagedFiles.length && !autoStageAll ? '请先暂存文件或勾选提交全部' : 'AI 生成提交消息'
          "
          aria-label="AI 生成提交消息"
          :disabled="
            gitActionBusy || committing || !(autoStageAll ? totalCount : stagedFiles.length)
          "
          @click="aiOpen = true"
        >
          <Sparkles :size="16" />
        </button>
        <button
          type="button"
          class="hw-icon dw-submit"
          :title="autoStageAll ? '暂存并提交全部变更 (Ctrl+Enter)' : '提交已暂存变更 (Ctrl+Enter)'"
          :aria-label="autoStageAll ? '暂存并提交全部变更' : '提交已暂存变更'"
          :disabled="!canCommit"
          data-testid="git-commit-submit"
          @click="emit('commit')"
        >
          <RotateCcw v-if="committing" :size="14" class="dw-spin" />
          <GitCommitHorizontal v-else :size="14" />
        </button>
      </div>
    </footer>
  </div>
</template>
