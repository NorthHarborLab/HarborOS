<script setup lang="ts">
import { agentClient, preview } from "../../agentBackendClient";
import type {
  DesktopDevBrowserPlan,
  DesktopDevLiveResult,
  DesktopDevBrowserReport,
  DesktopDevWorkbench,
} from "@harbor/desktop-sdk";
import { MonitorPlay } from "lucide-vue-next";
import { onBeforeUnmount, ref, shallowRef } from "vue";
import BrowserLiveModal from "./BrowserLiveModal.vue";
import BrowserPlanModal from "./BrowserPlanModal.vue";
import BrowserReportModal from "./BrowserReportModal.vue";
import type { PreviewDraft } from "../helpers/browserPreview";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "runBrowser" | "liveBrowser">;
  workspaceId: string;
}>();
const opened = ref(false);
const busy = ref(false);
const issue = ref("");
const last = shallowRef<PreviewDraft>();
const report = shallowRef<DesktopDevBrowserReport>();
const live = shallowRef<{ id: string; first: DesktopDevLiveResult; plan: DesktopDevBrowserPlan }>();
function endLive(result?: DesktopDevBrowserReport, message?: string) {
  live.value = undefined;
  report.value = result;
  issue.value = message ?? "";
  if (!message && !result) close();
}
let disposed = false;

function close() {
  live.value = undefined;
  opened.value = false;
  report.value = undefined;
  issue.value = "";
  last.value = undefined;
}
onBeforeUnmount(() => {
  disposed = true;
  close();
});

async function run(plan: DesktopDevBrowserPlan, draft: PreviewDraft, interactive: boolean) {
  if (busy.value || disposed || !opened.value || report.value) return;
  busy.value = true;
  last.value = draft;
  issue.value = "";
  try {
    if (!plan.steps.length) {
      await preview(agentClient, plan.port, plan.path);
      close();
      return;
    }
    const id = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) =>
      b.toString(16).padStart(2, "0"),
    ).join("");
    if (interactive) {
      const first = await props.api.liveBrowser(props.workspaceId, id, { kind: "start", plan });
      if (!disposed) live.value = { id, first, plan };
      else
        void props.api
          .liveBrowser(props.workspaceId, id, {
            kind: "stop",
            controlId: first.controlId,
            sequence: first.sequence,
          })
          .catch(() => undefined);
      return;
    }
    const result = await props.api.runBrowser(props.workspaceId, id, plan);
    if (!disposed) report.value = result;
  } catch (error) {
    if (!disposed)
      issue.value =
        formatErrorMessage(error, "未收到完整报告") + "。请核对页面的实际操作结果，避免重复提交。";
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <button
    type="button"
    class="button dw-toolbar-btn"
    aria-label="独立浏览器"
    data-testid="workspace-browser"
    @click="opened = true"
  >
    <MonitorPlay :size="14" /><span>独立浏览器</span>
  </button>
  <BrowserLiveModal
    v-if="live"
    :api="api"
    :workspace-id="workspaceId"
    :session="live"
    @end="endLive"
  />
  <BrowserReportModal
    v-else-if="report"
    :report="report"
    replayable
    @close="close"
    @replay="report = undefined"
  />
  <BrowserPlanModal
    v-else-if="opened"
    :busy="busy"
    standalone
    :preset="last"
    :failure="issue"
    @cancel="close"
    @confirm="run"
  />
</template>
