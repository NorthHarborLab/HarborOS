import type {
  DesktopDevWorkflow,
  DesktopDevWorkbench,
  DesktopDevSession,
} from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, onScopeDispose, type Ref } from "vue";
import { createRequestId } from "./helpers/turnSubmission";
import { formatErrorMessage } from "./helpers/validationAndState";

export type WorkflowApi = Pick<
  DesktopDevWorkbench,
  "listWorkflows" | "previewWorkflow" | "runWorkflowStep"
>;

export function useWorkflow(
  api: WorkflowApi,
  sessionId: string,
  locked: Ref<boolean>,
  onSent: (session: DesktopDevSession) => void,
) {
  const names = shallowRef<string[]>([]);
  const selected = ref("");
  const preview = shallowRef<DesktopDevWorkflow>();
  const restart = ref(false);
  const busy = ref(false);
  const loading = ref(false);
  const issue = ref("");
  const step = computed(() => {
    const row = preview.value;
    if (!row) return 0;
    if (restart.value) return 1;
    return row.completed < row.steps.length ? row.completed + 1 : 0;
  });
  let version = 0;
  onScopeDispose(() => {
    version++;
  });
  async function load(name = "") {
    if (busy.value) return;
    const current = ++version;
    selected.value = name;
    preview.value = undefined;
    restart.value = false;
    loading.value = true;
    issue.value = "";
    try {
      if (!name) {
        names.value = [];
        const list = await api.listWorkflows(sessionId);
        if (current === version) names.value = list;
      } else {
        if (!names.value.includes(name)) throw new Error("请刷新工作流列表");
        const result = await api.previewWorkflow(sessionId, name);
        if (current !== version) return;
        if (result.name !== name || result.sessionId !== sessionId)
          throw new Error("工作流预览范围错误");
        preview.value = result;
      }
    } catch (error) {
      if (current === version)
        issue.value = formatErrorMessage(error, "读取工作流失败，请刷新后重试");
    } finally {
      if (current === version) loading.value = false;
    }
  }
  async function submit() {
    const row = preview.value;
    if (!row || busy.value || loading.value || locked.value || !step.value) return;
    const current = version;
    busy.value = true;
    issue.value = "";
    try {
      const result = await api.runWorkflowStep(sessionId, {
        name: row.name,
        revision: row.revision,
        step: step.value,
        expectedSequence: row.sequence,
        clientRequestId: createRequestId(),
      });
      if (current !== version) return;
      if (result.id !== sessionId) throw new Error("工作流会话已变化");
      preview.value = undefined;
      onSent(result);
    } catch (error) {
      if (current !== version) return;
      preview.value = undefined;
      issue.value = formatErrorMessage(error, "无法核实提交结果，请检查会话后重新预览");
    } finally {
      if (current === version) busy.value = false;
    }
  }
  return { names, selected, preview, restart, busy, loading, issue, step, load, submit };
}
