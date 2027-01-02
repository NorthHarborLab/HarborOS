<script setup lang="ts">
import {
  desktopLocale,
  useAppFeedback,
  type ConfiguredTaskExecutorInput,
  type ConfiguredTaskExecutorRecord,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Plus } from "lucide-vue-next";
import { nextTick, onMounted, ref, watch } from "vue";
import { client } from "../api";
import { buildExecutorColumns } from "../definitions/columns";
import { executorKindLabel, time } from "../definitions/format";
import { executorResource } from "../definitions/permissions";
import { t } from "../i18n";
import ConfiguredExecutorEditor from "./ConfiguredExecutorEditor.vue";

const props = defineProps<{
  canCreate: boolean;
  canEdit: boolean;
  canDelete: boolean;
}>();

const feedback = useAppFeedback(client);
const busy = ref(false);
const editorOpen = ref(false);
const editing = ref<ConfiguredTaskExecutorRecord>();
const secretOptions = ref<string[]>([]);

const [ExecutorGrid, gridApi] = useVbenVxeGrid<ConfiguredTaskExecutorRecord>({
  permissionResource: executorResource,
  tableFeatures: { export: false, filter: false, refresh },
  gridOptions: {
    columns: buildExecutorColumns(),
    cellConfig: { height: 52, padding: false },
    height: "100%",
    pagerConfig: { enabled: false },
    rowConfig: { isHover: true, keyField: "id" },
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

watch(desktopLocale, () => {
  gridApi.setGridOptions({ columns: buildExecutorColumns() });
});

async function refresh() {
  if (!gridApi.isMounted) return;
  try {
    await gridApi.query();
  } catch (caught) {
    await feedback.notifyError(caught, t("loadExecutorsFailed"));
  }
}

async function openEditor(row?: ConfiguredTaskExecutorRecord) {
  editing.value = row;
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
  try {
    if (input.kind === "host-command") {
      await client.sudo.requestElevation(t(id ? "sudoEditHostExecutor" : "sudoCreateHostExecutor"));
    }
    if (id) {
      await client.scheduledTasks.updateConfiguredExecutor(id, input);
      await feedback.tip.success(t("executorUpdated"));
    } else {
      await client.scheduledTasks.createConfiguredExecutor(input);
      await feedback.tip.success(t("executorCreated"));
    }
    editorOpen.value = false;
    await refresh();
  } catch (caught) {
    await feedback.notifyError(caught, t("saveExecutorFailed"));
  } finally {
    busy.value = false;
  }
}

async function remove(row: ConfiguredTaskExecutorRecord) {
  if (busy.value) return;
  if (
    !(await feedback.message.question({
      title: t("deleteExecutorTitle"),
      content: t("deleteExecutorConfirm", { name: row.name }),
    }))
  ) {
    return;
  }
  busy.value = true;
  try {
    await client.scheduledTasks.deleteConfiguredExecutor(row.id);
    await feedback.tip.success(t("executorDeleted"));
    await refresh();
  } catch (caught) {
    await feedback.notifyError(caught, t("deleteExecutorFailed"));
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
        <span class="toolbar-hint">{{ t("executorHint") }}</span>
      </template>
      <template #toolbar-tools>
        <button
          v-if="props.canCreate"
          type="button"
          class="button primary"
          :disabled="busy"
          @click="openEditor()"
        >
          <Plus :size="14" />{{ t("createExecutor") }}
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
        <span :class="row.enabled ? 'enabled' : 'muted'">{{
          row.enabled ? t("activeShort") : t("inactiveShort")
        }}</span>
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
            {{ t("actionEdit") }}
          </button>
          <button
            v-if="props.canDelete"
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="busy"
            @click="remove(row)"
          >
            {{ t("actionDelete") }}
          </button>
        </div>
      </template>
    </ExecutorGrid>
    <ConfiguredExecutorEditor
      :open="editorOpen"
      :busy="busy"
      :editing="editing"
      :secret-options="secretOptions"
      @cancel="editorOpen = false"
      @save="save"
    />
  </section>
</template>
