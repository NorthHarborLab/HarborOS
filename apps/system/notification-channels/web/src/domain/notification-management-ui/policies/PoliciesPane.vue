<script setup lang="ts">
import type {
  DesktopNotificationLevelPolicy as Policy,
  DesktopNotificationTargetAccountOption as Account,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { gridPage, type PaneProps } from "../api";
import { policyColumns } from "../definitions/columns";
import { desktopLocale, t } from "../i18n";
import { dateTime, stateText } from "../shared/presentation";
import AssignmentDialog from "./AssignmentDialog.vue";
import { targetSummary } from "./targets";

const props = defineProps<PaneProps>();
const emit = defineEmits<{ dirty: [value: boolean] }>();
const options = ref<Account[]>([]);
const editing = ref<Policy>();
let disposed = false;

const names = computed(
  () =>
    new Map(
      options.value.map((account) => [account.accountId, account.displayName || account.username]),
    ),
);

watch(editing, (value) => emit("dirty", Boolean(value)));
onBeforeUnmount(() => {
  disposed = true;
  emit("dirty", false);
});

const [Grid, api] = useVbenVxeGrid<Policy>({
  dataResources: ["notification.channel"],
  permissionResource: "notification.channel",
  permissionFieldAliases: { targetAccountIds: "settings" },
  persistenceKey: "notification-channels.levels",
  tableFeatures: { export: false, views: false },
  gridOptions: {
    columns: policyColumns(props.canEdit),
    height: "100%",
    pagerConfig: { enabled: false },
    rowConfig: { keyField: "level", isHover: true },
    toolbarConfig: { custom: true },
    showOverflow: "ellipsis",
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: () =>
          gridPage(async () => {
            const [policies, recipients] = await Promise.all([
              props.admin.levelPolicies(),
              props.admin.recipientOptions(),
            ]);
            options.value = recipients;
            return policies;
          }, props.feedback),
      },
    },
  },
});

watch(desktopLocale, () => {
  if (!disposed) {
    api.setGridOptions({ columns: policyColumns(props.canEdit) });
  }
});

onMounted(() => {
  if (api.isMounted) void api.reload();
});

function saved() {
  editing.value = undefined;
  void props.feedback.tip.success(t("policySaved")).catch(() => undefined);
  if (api.isMounted) void api.query();
}
</script>

<template>
  <section class="notification-grid-shell">
    <Grid>
      <template #level="{ row }">
        <code>{{ row.level }}</code>
      </template>
      <template #enabled="{ row }">
        <span class="tag" :class="{ ready: row.isEnabled }">
          {{ stateText(row.isEnabled) }}
        </span>
      </template>
      <template #targets="{ row }">{{ targetSummary(row.targetAccountIds, names) }}</template>
      <template #updated="{ row }">{{ dateTime(row.updatedAt) }}</template>
      <template #actions="{ row }">
        <div v-if="canEdit" role="group" :aria-label="t('rowActions')" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :data-testid="'assign-' + row.level"
            @click="editing = row"
          >
            {{ t("actionAssignTargets") }}
          </button>
        </div>
      </template>
    </Grid>
  </section>

  <AssignmentDialog
    v-if="editing"
    :admin="admin"
    :feedback="feedback"
    :policy="editing"
    :accounts="options"
    @cancel="editing = undefined"
    @saved="saved"
  />
</template>
