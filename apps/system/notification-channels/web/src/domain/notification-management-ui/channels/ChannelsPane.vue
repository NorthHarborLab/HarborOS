<script setup lang="ts">
import type { DesktopNotificationChannel as Channel } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { gridPage, notifyAdminError, type PaneProps } from "../api";
import { channelColumns } from "../definitions/columns";
import { desktopLocale, t } from "../i18n";
import { dateTime, stateText } from "../shared/presentation";
import ChannelEditor from "./ChannelEditor.vue";
import { canConfigure, channelDraft, channelKind, type ChannelDraft } from "./channelSettings";
import ChannelTestDialog from "./ChannelTestDialog.vue";

const props = defineProps<PaneProps>();
const emit = defineEmits<{ dirty: [value: boolean] }>();

const editing = ref<{
  code: string;
  kind: string;
  draft: ChannelDraft;
  references: string[];
}>();
const testing = ref<Channel>();
const opening = ref(false);
let disposed = false;
let knownFields = new Set<keyof Channel>();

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
    columns: channelColumns(knownFields, props.canEdit || props.canTest),
    height: "100%",
    rowConfig: { isHover: true, keyField: "id" },
    pagerConfig: { enabled: false },
    toolbarConfig: { custom: true },
    showOverflow: "ellipsis",
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: () =>
          gridPage(async () => {
            const rows = await props.admin.channels();
            knownFields = new Set(rows.flatMap((row) => Object.keys(row) as (keyof Channel)[]));
            if (!disposed) {
              api.setGridOptions({
                columns: channelColumns(knownFields, props.canEdit || props.canTest),
              });
            }
            return rows;
          }, props.feedback),
      },
    },
  },
});

watch(desktopLocale, () => {
  if (!disposed) {
    api.setGridOptions({
      columns: channelColumns(knownFields, props.canEdit || props.canTest),
    });
  }
});

onMounted(() => {
  if (api.isMounted) void api.reload();
});

async function configure(row: Channel) {
  if (opening.value || !props.canEdit || !canConfigure(row)) return;
  opening.value = true;
  const runLoad = async () => {
    const access = await props.admin.channelEditAccess(row.id);
    if (disposed) return;
    const draft = channelDraft(row, access);
    const references = await props.admin.channelSecretReferences();
    if (!disposed) {
      editing.value = { code: row.id, kind: channelKind(row), draft, references };
    }
  };
  try {
    if (props.loading) {
      await props.loading.withLoading(runLoad, t("loadingChannelConfig"));
    } else {
      await runLoad();
    }
  } catch (caught) {
    if (!disposed) await notifyAdminError(props.feedback, caught).catch(() => undefined);
  } finally {
    opening.value = false;
  }
}

function saved() {
  editing.value = undefined;
  void props.feedback.tip.success(t("channelSaved")).catch(() => undefined);
  if (api.isMounted) void api.query();
}

function tested(message: string) {
  testing.value = undefined;
  void props.feedback.tip.success(message).catch(() => undefined);
}
</script>

<template>
  <section class="notification-grid-shell">
    <Grid>
      <template #name="{ row }">{{ row.name ?? row.id }}</template>
      <template #enabled="{ row }">
        <span class="tag" :class="{ ready: row.isEnabled }">
          {{ stateText(row.isEnabled) }}
        </span>
      </template>
      <template #secret="{ row }">
        <span v-if="row.hasSecret !== undefined">
          {{ row.hasSecret ? t("secretBound") : t("secretUnbound") }}
        </span>
      </template>
      <template #updated="{ row }">{{ dateTime(row.updatedAt) }}</template>
      <template #actions="{ row }">
        <div role="group" :aria-label="t('rowActions')" class="table-row-actions">
          <button
            v-if="canEdit && canConfigure(row)"
            class="table-row-action"
            type="button"
            :disabled="opening"
            :data-testid="'configure-' + row.id"
            @click="configure(row)"
          >
            {{ t("actionConfigure") }}
          </button>
          <button
            v-if="canTest"
            class="table-row-action"
            type="button"
            :disabled="opening || row.isAvailable === false"
            :data-testid="'test-' + row.id"
            @click="testing = row"
          >
            {{ t("actionTest") }}
          </button>
        </div>
      </template>
    </Grid>
  </section>

  <ChannelEditor
    v-if="editing"
    :admin="admin"
    :feedback="feedback"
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
    :feedback="feedback"
    :channel="testing"
    @cancel="testing = undefined"
    @tested="tested"
  />
</template>
