<script setup lang="ts">
import type { DesktopDevMcpTool, DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onMounted, onBeforeUnmount, ref, shallowRef } from "vue";
import { tAgent } from "../agentLocale";
import { agentFeedback, tFeedback } from "../agentFeedback";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "mcpTools">;
  workspaceId: string;
  locked: boolean;
  extensions?: Pick<DesktopDevWorkbench, "extensions" | "changeExtension">;
  canManage?: boolean;
}>();
const emit = defineEmits<{ cancel: []; select: [tool: DesktopDevMcpTool] }>();
const tools = shallowRef<DesktopDevMcpTool[]>([]);
type Server = Awaited<ReturnType<DesktopDevWorkbench["extensions"]>>["items"][number];
const servers = shallowRef<Server[]>([]);
const changing = ref(false);
let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
});
async function manage(server: Server) {
  const api = props.extensions;
  if (!api || !props.canManage || !server.manageable || props.locked || changing.value) return;
  const workspace = props.workspaceId;
  const enabled = !server.enabled;
  const title = enabled
    ? tAgent("启用 MCP 服务", "Enable MCP server")
    : tAgent("停用 MCP 服务", "Disable MCP server");
  changing.value = true;
  try {
    const review = await api.changeExtension(workspace, "codex", "mcp", server.name, enabled, null);
    if (!review || disposed) return;
    const answer = await agentFeedback.message.confirm({
      title,
      type: "warning",
      content:
        server.name +
        " · " +
        tAgent(
          "此设置会影响本机账号的所有 Codex 项目。仅启用可信服务。",
          "This affects every Codex project for this local account. Enable only trusted servers.",
        ),
      buttons: [
        { id: "cancel", label: tAgent("取消", "Cancel"), variant: "secondary", autofocus: true },
        { id: "apply", label: title, variant: "primary" },
      ],
    });
    if (
      answer.buttonId !== "apply" ||
      disposed ||
      workspace !== props.workspaceId ||
      !props.canManage ||
      props.locked
    )
      return;
    const pending = await api.changeExtension(
      workspace,
      "codex",
      "mcp",
      server.name,
      enabled,
      review,
    );
    if (pending) throw Error("review_expired");
    if (!disposed) await refresh();
  } catch (error) {
    if (!disposed)
      void agentFeedback.notifyError(error, tAgent("更新服务失败", "Could not update server"));
  } finally {
    changing.value = false;
  }
}
const name = ref("");
const query = ref("");
const filtered = computed(() => {
  const keyword = query.value.trim().toLowerCase();
  return tools.value.filter((tool) =>
    (tool.name + " " + tool.description).toLowerCase().includes(keyword),
  );
});
const loading = ref(true);
const failed = ref(false);
const selected = computed(() => filtered.value.find((tool) => tool.name === name.value));

async function refresh(): Promise<void> {
  name.value = "";
  loading.value = true;
  failed.value = false;
  try {
    servers.value = [];
    if (props.extensions) {
      try {
        const list = await props.extensions.extensions(props.workspaceId, "codex", "mcp");
        if (disposed) return;
        servers.value = list.items;
      } catch (error) {
        if (!disposed)
          void agentFeedback.notifyError(
            error,
            tAgent("服务列表不可用", "Server list unavailable"),
          );
      }
    }
    const items = await props.api.mcpTools(props.workspaceId);
    if (!disposed) tools.value = items;
  } catch (error) {
    failed.value = true;
    if (!disposed) void agentFeedback.notifyError(error, tFeedback("mcpLoadFailed"));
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
    :title="tAgent('Codex MCP 工具', 'Codex MCP tools')"
    :confirm-text="tAgent('用于本轮', 'Use this turn')"
    :confirm-disabled="!selected || locked || loading || failed || changing"
    @reset="
      query = '';
      name = '';
    "
    @confirm="select"
    @cancel="emit('cancel')"
  >
    <p v-if="loading" role="status">{{ tAgent("正在读取工具…", "Loading tools…") }}</p>
    <template v-else>
      <details v-if="servers.length" class="server-list">
        <summary>
          {{ tAgent("账号级 MCP 服务", "Account MCP servers") }} · {{ servers.length }}
        </summary>
        <div v-for="server in servers" :key="server.name" class="server">
          <strong>{{ server.name }}</strong>
          <span
            >{{ server.transport }} ·
            {{ server.enabled ? tAgent("已启用", "Enabled") : tAgent("已停用", "Disabled") }}</span
          >
          <button
            v-if="canManage && server.manageable"
            type="button"
            class="button"
            :disabled="locked || changing"
            @click="manage(server)"
          >
            {{ server.enabled ? tAgent("停用", "Disable") : tAgent("启用", "Enable") }}
          </button>
        </div>
      </details>
      <div class="mcp-search">
        <input
          v-model="query"
          type="search"
          class="dw-input"
          :placeholder="tAgent('搜索服务、工具或说明', 'Search servers, tools or descriptions')"
          :aria-label="tAgent('搜索工具', 'Search tools')"
        />
        <button class="button" type="button" :disabled="changing" @click="refresh">
          {{ failed ? tFeedback("retryLabel") : tAgent("刷新", "Refresh") }}
        </button>
      </div>
      <p v-if="!failed && !tools.length" role="status">
        {{
          tAgent(
            "未发现工具。请在 Codex 中配置并启用 MCP 服务后刷新。",
            "No tools found. Configure and enable an MCP server in Codex, then refresh.",
          )
        }}
      </p>
      <label v-else-if="!failed" class="dw-field">
        <span class="dw-field-label"
          >{{ tAgent("服务与工具", "Server and tool") }} · {{ filtered.length }}</span
        >
        <select v-model="name" :size="Math.min(8, Math.max(3, filtered.length))">
          <option v-for="tool in filtered" :key="tool.name" :value="tool.name">
            {{ tool.name }}
          </option>
        </select>
      </label>
      <p v-if="selected" class="description">{{ selected.description }}</p>
      <p>
        {{
          tAgent(
            "所选工具会加入本轮指令。实际调用和审批遵循 Codex 的配置，其他已启用工具仍可用。",
            "The selection is added to your prompt. Codex settings govern calls and approvals. Other enabled tools remain available.",
          )
        }}
      </p>
    </template>
  </FormModal>
</template>
<style scoped>
.server-list {
  max-height: 160px;
  overflow: auto;
  margin-bottom: 12px;
}
.server-list summary {
  cursor: pointer;
  color: var(--text-strong);
  padding: 6px 0;
}
.server {
  display: flex;
  align-items: center;
  gap: 8px;
  padding-block: 4px;
}
.server strong {
  flex: 1;
  overflow-wrap: anywhere;
}
.server span {
  color: var(--text-muted);
}
.mcp-search {
  display: flex;
  gap: 8px;
  margin-bottom: 12px;
}
.mcp-search input {
  flex: 1;
  min-width: 0;
}
.description {
  max-height: 10em;
  overflow: auto;
  overflow-wrap: anywhere;
}
.dw-field select {
  width: 100%;
  height: auto;
  padding: 4px;
}
.dw-field option {
  padding: 6px 8px;
}
</style>
