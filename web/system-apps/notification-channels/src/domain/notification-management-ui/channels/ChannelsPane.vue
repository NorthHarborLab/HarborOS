<script setup lang="ts">
import type { DesktopNotificationChannel as Channel } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Inbox } from "lucide-vue-next";
import { onMounted, onBeforeUnmount, ref, watch } from "vue";
import { gridPage, errorMessage, type PaneProps } from "../api";
import { channelColumns } from "../definitions/columns";
import { dateTime, stateText } from "../shared/presentation";
import { canConfigure, channelDraft, channelKind, type ChannelDraft } from "./channelSettings";
import ChannelEditor from "./ChannelEditor.vue";
import ChannelTestDialog from "./ChannelTestDialog.vue";
const props = defineProps<PaneProps>();
const emit = defineEmits<{ dirty: [value: boolean] }>();
const error = props.toast.feedback("error"),
  success = props.toast.feedback("success");
const editing = ref<{
  code: string;
  kind: string;
  draft: ChannelDraft;
  references: string[];
}>();
const testing = ref<Channel>();
const opening = ref(false);
let disposed = false;
watch([editing, testing], () => emit("dirty", Boolean(editing.value || testing.value)));
onBeforeUnmount(() => {
  disposed = true;
  emit("dirty", false);
});
const [Grid, api] = useVbenVxeGrid<Channel>({
  dataResources: ["notification.channel"],
  permissionResource: "notification.channel",
  persistenceKey: "notification-channels.global",
  tableFeatures: { export: false, views: false },
  gridOptions: {
    columns: channelColumns(new Set(), props.canEdit || props.canTest),
    height: "100%",
    rowConfig: { isHover: true, keyField: "id" },
    pagerConfig: { enabled: false },
    toolbarConfig: { custom: true },
    showOverflow: "ellipsis",
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: () =>
          gridPage(
            async () => {
              const rows = await props.admin.channels();
              const fields = new Set(rows.flatMap((row) => Object.keys(row) as (keyof Channel)[]));
              if (!disposed)
                api.setGridOptions({
                  columns: channelColumns(fields, props.canEdit || props.canTest),
                });
              return rows;
            },
            (message) => (error.value = message),
          ),
      },
    },
  },
});
onMounted(() => {
  if (api.isMounted) void api.reload();
});
async function configure(row: Channel) {
  if (opening.value || !props.canEdit || !canConfigure(row)) return;
  opening.value = true;
  try {
    const access = await props.admin.channelEditAccess(row.id);
    if (disposed) return;
    const draft = channelDraft(row, access);
    const references = await props.admin.channelSecretReferences();
    if (!disposed)
      editing.value = { code: row.id, kind: channelKind(row), draft, references };
  } catch (caught) {
    if (!disposed) error.value = errorMessage(caught);
  } finally {
    opening.value = false;
  }
}
function saved() {
  editing.value = undefined;
  success.value = "渠道配置已保存";
  if (api.isMounted) void api.query();
}
function tested(message: string) {
  testing.value = undefined;
  success.value = message;
}
</script>
<template>
  <p class="notice"><Inbox :size="16" />桌面站内信（inbox）为系统内置默认开启，无需配置外部凭据</p>
  <section class="notification-grid-shell">
    <Grid>
      <template #name="{ row }">{{ row.name ?? row.id }}</template>
      <template #enabled="{ row }"
        ><span class="tag" :class="{ ready: row.isEnabled }">{{
          stateText(row.isEnabled)
        }}</span></template
      >
      <template #secret="{ row }"
        ><span v-if="row.hasSecret !== undefined">{{
          row.hasSecret ? "已绑定" : "未绑定"
        }}</span></template
      >
      <template #updated="{ row }">{{ dateTime(row.updatedAt) }}</template>
      <template #actions="{ row }">
        <div role="group" aria-label="行操作" class="table-row-actions">
          <button
            v-if="canEdit && canConfigure(row)"
            class="table-row-action"
            type="button"
            :disabled="opening"
            :data-testid="'configure-' + row.id"
            @click="configure(row)"
          >
            配置
          </button>
          <button
            v-if="canTest"
            class="table-row-action"
            type="button"
            :disabled="opening || row.isAvailable === false"
            :data-testid="'test-' + row.id"
            @click="testing = row"
          >
            测试
          </button>
        </div>
      </template>
    </Grid>
  </section>
  <ChannelEditor
    v-if="editing"
    :admin="admin"
    :code="editing.code"
    :kind="editing.kind"
    :initial="editing.draft"
    :references="editing.references"
    @cancel="editing = undefined"
    @saved="saved"
  />
  <ChannelTestDialog
    v-if="testing"
    :admin="admin"
    :channel="testing"
    @cancel="testing = undefined"
    @tested="tested"
  />
</template>
