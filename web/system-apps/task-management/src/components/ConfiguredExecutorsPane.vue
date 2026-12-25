<script setup lang="ts">
import type {
  ConfiguredTaskExecutorInput,
  ConfiguredTaskExecutorRecord,
} from "@harbor/desktop-sdk";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { Plus } from "lucide-vue-next";
import { nextTick, onMounted, ref } from "vue";
import { client, errorMessage } from "../api";
import { executorColumns } from "../definitions/columns";
import { executorKindLabel, time } from "../definitions/format";
import { executorResource } from "../definitions/permissions";
import ConfiguredExecutorEditor from "./ConfiguredExecutorEditor.vue";

const props = defineProps<{
  canCreate: boolean;
  canEdit: boolean;
  canDelete: boolean;
}>();
const emit = defineEmits<{ notice: [text: string]; error: [text: string] }>();

const busy = ref(false);
const editorOpen = ref(false);
const editorError = ref("");
const editing = ref<ConfiguredTaskExecutorRecord>();
const secretOptions = ref<string[]>([]);

const [ExecutorGrid, gridApi] = useVbenVxeGrid<ConfiguredTaskExecutorRecord>({
  permissionResource: executorResource,
  tableFeatures: { export: false, filter: false, refresh },
  gridOptions: {
    columns: executorColumns,
    cellConfig: { height: 52, padding: false },
    height: "100%",
    pagerConfig: { enabled: false },
    rowConfig: { height: 52, isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
    proxyConfig: {
      ajax: {
        query: async () => {
          const items = await client.scheduledTasks.listConfiguredExecutors();
          return { result: items, page: { total: items.length } };
        },
      },
    },
  },
});

async function refresh() {
  if (!gridApi.isMounted) return;
  try {
    await gridApi.query();
  } catch (caught) {
    emit("error", errorMessage(caught));
  }
}

async function openEditor(row?: ConfiguredTaskExecutorRecord) {
  editing.value = row;
  editorError.value = "";
  try {
    secretOptions.value = await client.scheduledTasks.secretOptions();
  } catch {
    secretOptions.value = [];
  }
  editorOpen.value = true;
}

async function save(input: ConfiguredTaskExecutorInput, id?: string) {
  if (busy.value) return;
  busy.value = true;
  editorError.value = "";
  try {
    if (input.kind === "host-command") {
      await client.sudo.requestElevation(id ? "修改宿主机命令执行器" : "创建宿主机命令执行器");
    }
    if (id) {
      await client.scheduledTasks.updateConfiguredExecutor(id, input);
      emit("notice", "执行器配置已更新");
    } else {
      await client.scheduledTasks.createConfiguredExecutor(input);
      emit("notice", "执行器配置已创建");
    }
    editorOpen.value = false;
    await refresh();
  } catch (caught) {
    editorError.value = errorMessage(caught);
  } finally {
    busy.value = false;
  }
}

async function remove(row: ConfiguredTaskExecutorRecord) {
  if (busy.value) return;
  if (
    !(await client.message.question({
      title: "删除执行器",
      content: `确定删除执行器“${row.name}”吗？`,
    }))
  ) {
    return;
  }
  busy.value = true;
  try {
    await client.scheduledTasks.deleteConfiguredExecutor(row.id);
    emit("notice", "执行器配置已删除");
    await refresh();
  } catch (caught) {
    emit("error", errorMessage(caught));
  } finally {
    busy.value = false;
  }
}

onMounted(async () => {
  await nextTick();
  await refresh();
});
</script>

<template>
  <section class="grid-shell">
    <ExecutorGrid>
      <template #toolbar-actions>
        <span class="toolbar-hint">管理可供手动任务绑定的 Webhook、宿主机命令与消息通知执行器</span>
      </template>
      <template #toolbar-tools>
        <button
          v-if="props.canCreate"
          type="button"
          class="button primary"
          :disabled="busy"
          @click="openEditor()"
        >
          <Plus :size="14" />新建执行器
        </button>
      </template>
      <template #name="{ row }">
        <div class="task-link">
          <strong>{{ row.name }}</strong>
          <small>{{ row.code }}</small>
        </div>
      </template>
      <template #kind="{ row }">{{ executorKindLabel(row.kind) }}</template>
      <template #enabled="{ row }">
        <span :class="row.enabled ? 'enabled' : 'muted'">{{ row.enabled ? "启用" : "停用" }}</span>
      </template>
      <template #updatedAt="{ row }">{{ time(row.updatedAt) }}</template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="props.canEdit"
            type="button"
            class="table-row-action"
            :disabled="busy"
            @click="openEditor(row)"
          >
            编辑
          </button>
          <button
            v-if="props.canDelete"
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="busy"
            @click="remove(row)"
          >
            删除
          </button>
        </div>
      </template>
    </ExecutorGrid>
    <ConfiguredExecutorEditor
      :open="editorOpen"
      :busy="busy"
      :error="editorError"
      :editing="editing"
      :secret-options="secretOptions"
      @cancel="editorOpen = false"
      @save="save"
    />
  </section>
</template>
