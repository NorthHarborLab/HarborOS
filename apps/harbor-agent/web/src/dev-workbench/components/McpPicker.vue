<script setup lang="ts">
import type { DesktopDevMcpTool, DesktopDevWorkbench } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, onMounted, ref, shallowRef } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "mcpTools">;
  workspaceId: string;
  locked: boolean;
}>();
const emit = defineEmits<{ cancel: []; select: [tool: DesktopDevMcpTool] }>();
const tools = shallowRef<DesktopDevMcpTool[]>([]);
const name = ref("");
const loading = ref(true);
const failed = ref(false);
const selected = computed(() => tools.value.find((tool) => tool.name === name.value));

async function refresh(): Promise<void> {
  loading.value = true;
  failed.value = false;
  try {
    tools.value = await props.api.mcpTools(props.workspaceId);
  } catch (error) {
    failed.value = true;
    void agentFeedback.notifyError(error, tFeedback("mcpLoadFailed"));
  } finally {
    loading.value = false;
  }
}
onMounted(refresh);

function select(): void {
  if (selected.value && !props.locked) emit("select", selected.value);
}
</script>
<template>
  <FormModal
    open
    title="本轮项目 MCP 工具"
    confirm-text="用于本轮"
    :confirm-disabled="!selected || locked"
    @reset="name = ''"
    @confirm="select"
    @cancel="emit('cancel')"
  >
    <p v-if="loading" role="status">正在读取项目工具…</p>
    <div v-else-if="failed">
      <button class="button" type="button" @click="refresh">{{ tFeedback("retryLabel") }}</button>
    </div>
    <p v-else-if="!tools.length" role="status">当前项目未配置可用的 MCP 工具。</p>
    <template v-else>
      <label class="dw-field">
        <span class="dw-field-label">允许模型申请的工具</span>
        <select v-model="name">
          <option disabled value="">请选择一个工具</option>
          <option v-for="tool in tools" :key="tool.name" :value="tool.name">{{ tool.name }}</option>
        </select>
      </label>
      <p v-if="selected">{{ selected.description }}</p>
      <p>
        模型会看到工具说明和参数格式。执行前需要核对参数，最多执行一次。参数会保存在会话中，请勿包含密钥。
      </p>
      <p>
        工具以本机账号运行，可能读取或修改文件。批准后，工具返回的文本会发送给模型。仅选择可信工具。
      </p>
    </template>
  </FormModal>
</template>
