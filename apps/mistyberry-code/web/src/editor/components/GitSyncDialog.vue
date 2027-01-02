<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevWorkbench, DesktopDevGitSyncResult } from "@mistyberry/desktop-sdk";
import { computed, ref, watch, onBeforeUnmount } from "vue";
import { syncPlan, type SyncRequest } from "../helpers/gitMenu";

const feedback = useAppFeedback();
const t = useEditorText();
const props = defineProps<{
  api: DesktopDevWorkbench;
  workspaceId?: string | null;
  request: SyncRequest;
  writable: boolean;
  busy: boolean;
  blocked?: string;
  preferredRemote?: string;
  defaultRebase?: boolean;
  setUpstream?: boolean;
  closeSaved?: boolean;
}>();
const emit = defineEmits<{
  close: [];
  syncing: [value: boolean];
  done: [result: DesktopDevGitSyncResult];
}>();
const labels = { fetch: "抓取", pull: "拉取", push: "推送" };
const action = computed(() => labels[props.request.operation]);
const plan = ref<ReturnType<typeof syncPlan>>();
const checking = ref(true);
const saving = ref(false);
const rebase = ref(false);
const bind = ref(false);
const prune = ref(false);
const id = props.workspaceId;
let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
  if (saving.value) emit("syncing", false);
});
const reason = computed(() =>
  !props.writable
    ? t("当前账号无 Git 操作权限", "Git operations are not allowed for this account")
    : props.busy && !saving.value
      ? t("另一个 Git 操作正在进行", "Another Git operation is in progress")
      : props.request.operation === "pull"
        ? props.blocked
        : "",
);
watch(
  reason,
  (value) => {
    if (value) void feedback.tip.warning(value);
  },
  { immediate: true },
);
function reset() {
  rebase.value = !!props.defaultRebase;
  bind.value = !!props.setUpstream || !plan.value?.upstream;
  prune.value = false;
}
async function inspect() {
  if (!id || id !== props.workspaceId || !props.writable) throw new Error("工作区或权限已变化");
  const status = await props.api.gitStatus(id);
  if (disposed || id !== props.workspaceId || !props.writable)
    throw new Error("工作区或权限已变化");
  return syncPlan(props.request, status, props.preferredRemote);
}
async function prepare() {
  try {
    plan.value = await inspect();
    reset();
  } catch (e) {
    if (!disposed) {
      void feedback.notifyError(e, t("无法读取分支状态", "Could not read branch status"));
      emit("close");
    }
  } finally {
    checking.value = false;
  }
}
watch(
  () => props.workspaceId,
  () => emit("close"),
);
void prepare();
async function confirm() {
  const initial = plan.value;
  if (!id || !initial || saving.value || reason.value || props.busy) return;
  saving.value = true;
  emit("syncing", true);
  try {
    const latest = await inspect();
    if (reason.value) throw new Error(reason.value);
    const { operation } = props.request;
    if (
      latest.target !== initial.target ||
      latest.upstream !== initial.upstream ||
      latest.head !== initial.head
    ) {
      plan.value = latest;
      reset();
      void feedback.tip.warning(
        t(
          "分支状态发生变化，请核对最新目标后再确认。",
          "Branch state changed. Review the target and confirm again.",
        ),
      );
      return;
    }
    const remoteName = latest.remote;
    const result =
      operation === "fetch"
        ? await props.api.gitFetch(id, { remoteName, prune: prune.value })
        : operation === "pull"
          ? await props.api.gitPull(id, {
              ...(latest.upstream ? {} : { remoteName }),
              rebase: rebase.value,
            })
          : await props.api.gitPush(id, { remoteName, setUpstream: bind.value });
    if (!disposed && props.workspaceId === id) {
      emit("done", result);
      emit("close");
    }
  } catch (e) {
    if (!disposed)
      void feedback.notifyError(
        e,
        t(action.value + "失败，请检查远程配置。", "Git sync failed. Check the remote settings."),
      );
  } finally {
    saving.value = false;
    if (!disposed) emit("syncing", false);
  }
}
</script>
<template>
  <FormModal
    class="hw-compact-modal"
    open
    initial-focus="cancel"
    :busy-text="action + '中…'"
    :title="'Git ' + action"
    :maximizable="false"
    :busy="saving"
    :confirm-text="action"
    :confirm-disabled="!plan || !!reason"
    @cancel="emit('close')"
    @confirm="confirm"
    @reset="reset"
  >
    <div class="gm-sync desktop-form-grid">
      <template v-if="plan">
        <p v-if="request.operation === 'fetch'">
          从远程仓库 <strong>{{ plan.target }}</strong> 抓取更新，保留当前工作树。
        </p>
        <p v-else-if="request.operation === 'pull'">
          从 <strong>{{ plan.target }}</strong> 拉取到本地分支 <strong>{{ plan.branch }}</strong
          >。
        </p>
        <p v-else>
          将本地分支 <strong>{{ plan.branch }}</strong> 推送到 <strong>{{ plan.target }}</strong
          >。
        </p>
        <p v-if="closeSaved && request.operation === 'pull'" class="gm-hint">
          拉取成功后，当前工作区已保存的标签页将关闭。
        </p>
        <label v-if="request.operation === 'pull'"
          ><input v-model="rebase" type="checkbox" :disabled="saving" />使用变基拉取</label
        >
        <label v-else-if="request.operation === 'push'"
          ><input
            v-model="bind"
            type="checkbox"
            :disabled="saving || !plan.upstream"
          />将目标分支设为上游</label
        >
        <label v-else
          ><input
            v-model="prune"
            type="checkbox"
            :disabled="saving"
          />清理远端已删除的跟踪引用</label
        >
      </template>
      <p v-else-if="checking">{{ t("正在核对当前分支…", "Checking the current branch…") }}</p>
    </div>
  </FormModal>
</template>
<style scoped>
.gm-sync {
  line-height: 1.6;
  overflow-wrap: anywhere;
  font-size: 14px;
}
.gm-hint {
  font-size: 13px;
  color: var(--text-muted);
}
.gm-sync p {
  margin: 0;
}
.gm-sync label {
  display: flex;
  gap: 8px;
  align-items: center;
}
.gm-sync input {
  margin: 0;
  height: 18px;
  width: 18px;
  accent-color: var(--accent);
}
</style>
