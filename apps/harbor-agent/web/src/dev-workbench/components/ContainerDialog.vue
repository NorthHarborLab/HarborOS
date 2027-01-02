<script setup lang="ts">
import type { DesktopDevWorkbench, DesktopDevContainer, DesktopSudo } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { matchesContainer, type TerminalTarget } from "../helpers/workspaceTerminal";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "workspaceContainer">;
  target: TerminalTarget;
  sudo: DesktopSudo;
  connect: boolean;
}>();
const emit = defineEmits<{ close: []; start: [container: DesktopDevContainer] }>();
const busy = ref(false);
const issue = ref("");
const current = shallowRef<DesktopDevContainer>();
let request = 0;
async function inspect() {
  const token = ++request;
  current.value = undefined;
  issue.value = "";
  busy.value = true;
  try {
    const { projectId, id, root } = props.target;
    const row = await props.api.workspaceContainer(projectId, id, root);
    if (token !== request) return;
    if (!matchesContainer(props.target, row)) throw Error();
    current.value = Object.freeze({ ...row });
  } catch (error) {
    if (token !== request) return;
    const status = error && typeof error === "object" && "status" in error ? error.status : 0;
    issue.value =
      status === 403
        ? tFeedback("containerForbidden")
        : status === 409
          ? tFeedback("containerConflict")
          : tFeedback("containerInspectFailed");
    void agentFeedback.tip.error(issue.value);
  } finally {
    if (token === request) busy.value = false;
  }
}
async function submit() {
  if (busy.value) return;
  const target = current.value;
  if (!target) return inspect();
  if (!props.connect) return;
  const token = ++request;
  busy.value = true;
  issue.value = "";
  try {
    const status = await props.sudo.requestElevation(
      "连接" +
        (target.transport === "ssh" ? "远程 SSH" : "本机") +
        " 开发容器 " +
        target.host +
        " · " +
        target.containerId.slice(0, 12) +
        "，允许执行命令",
    );
    if (
      token !== request ||
      !props.connect ||
      current.value !== target ||
      !matchesContainer(props.target, target)
    )
      return;
    if (!status.elevated) throw Error();
    emit("start", target);
  } catch {
    if (token === request) {
      issue.value = tFeedback("containerSudoDenied");
      void agentFeedback.tip.warning(issue.value);
    }
  } finally {
    if (token === request) busy.value = false;
  }
}
onMounted(inspect);
watch(
  [
    () => props.target.projectId,
    () => props.target.id,
    () => props.target.root,
    () => props.connect,
    () => props.api,
    () => props.sudo,
  ],
  () => {
    request++;
    current.value = undefined;
    emit("close");
  },
  { flush: "sync" },
);
onBeforeUnmount(() => {
  request++;
});
</script>
<template>
  <FormModal
    :open="true"
    title="开发容器"
    initial-focus="cancel"
    :busy="busy"
    :show-reset="false"
    :confirm-disabled="busy || (!!current && !connect)"
    :confirm-text="current ? (connect ? '确认连接' : '仅可查看') : '重新检查'"
    @cancel="emit('close')"
    @confirm="submit"
  >
    <div class="dw-single-form-stack" data-testid="container-preview">
      <p v-if="busy" role="status">{{ current ? "正在核对授权…" : "正在检查工作树挂载…" }}</p>
      <template v-if="current">
        <p class="container-identity">
          <strong>{{ current.transport === "ssh" ? "远程 SSH" : "本机" }}</strong>
          · 宿主机 <bdi>{{ current.host }}</bdi> · 用户与组 {{ current.user }}
        </p>
        <code class="dw-source-preview">{{ current.containerId }}</code>
        <p>本地工作树</p>
        <code class="dw-source-preview" dir="ltr">{{ current.root }}</code>
        <p>容器目录</p>
        <code class="dw-source-preview" dir="ltr">{{ current.directory }}</code>
        <p v-if="current.transport === 'ssh'" class="dw-modal-lead">
          远程目录由管理员独立绑定。工作台不会将本地文件自动同步到远程，也不会将远程修改自动写回本地工作树。
        </p>
        <p v-else class="dw-modal-lead">此目录挂载当前工作树，容器内的修改会写回本地。</p>
        <p class="dw-modal-lead">
          连接需要 Docker 管理权限和短时提权。终端使用 /bin/sh，不会向 Agent 授予容器访问权限。
        </p>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.container-identity {
  overflow-wrap: anywhere;
}
</style>
