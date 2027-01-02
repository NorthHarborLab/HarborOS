<script setup lang="ts">
import { desktopLocale, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { RefreshCw } from "lucide-vue-next";
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  errorMessage,
  errorStatus,
  queryRecords,
  revokeRecord,
  type UserManagementClient,
} from "../api";
import { PAGE_SIZE } from "../definitions/constants";
import {
  governance,
  governanceColumns,
  recordTime,
  type GovernanceAccess,
  type GovernanceKind,
  type GovernanceRecord,
} from "../definitions/governance";
import { t } from "../i18n";
import GovernanceRecordDetailModal from "./GovernanceRecordDetailModal.vue";
import GovernanceRevokeModal from "./GovernanceRevokeModal.vue";

const props = defineProps<{
  client: UserManagementClient;
  feedback: AppFeedbackController;
  kind: GovernanceKind;
  accountId: string;
  userName: string;
  access: GovernanceAccess;
}>();
const emit = defineEmits<{ close: []; denied: [action: "read" | "revoke", message: string] }>();
const config = governance[props.kind];
const detail = ref<GovernanceRecord>();
const target = ref<GovernanceRecord>();
const busy = ref(false);
let generation = 0;
let disposed = false;

const [RecordGrid, gridApi] = useVbenVxeGrid<GovernanceRecord>({
  permissionResource: config.resource,
  dataResources: [config.resource],
  persistenceKey: config.resource,
  dataRefreshBlocked: () => !!(detail.value || target.value || busy.value),
  gridOptions: {
    columns: governanceColumns(props.kind, props.access.fields),
    height: "100%",
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          const current = ++generation;
          const empty = { page: { total: 0 }, result: [] };
          if (!props.access.read) return empty;
          try {
            const result = await queryRecords(
              props.client.users,
              props.kind,
              props.accountId,
              props.access.fields,
              page,
            );
            if (current !== generation) return empty;
            gridApi.setGridOptions({
              columns: governanceColumns(props.kind, props.access.fields, result.result),
            });
            return result;
          } catch (caught) {
            if (current === generation) {
              const msg = errorMessage(caught);
              if (errorStatus(caught) === 403) {
                emit("denied", "read", msg);
              } else {
                void props.feedback.tip.error(msg);
              }
            }
            return empty;
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  if (gridApi.isMounted) {
    gridApi.setGridOptions({
      columns: governanceColumns(props.kind, props.access.fields),
    });
  }
});

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted && props.access.read) await gridApi.reload();
});
onBeforeUnmount(() => {
  disposed = true;
  generation++;
});
watch(
  () => props.access.revoke,
  (allowed) => {
    if (!allowed) target.value = undefined;
  },
);
async function refresh() {
  if (gridApi.isMounted && props.access.read) await gridApi.query();
}
function confirmRevoke(row: GovernanceRecord) {
  if (!props.access.revoke || row.revokedAt || busy.value) return;
  target.value = row;
}
async function revoke() {
  if (!target.value || busy.value) return;
  busy.value = true;
  try {
    const changed = await revokeRecord(props.client.users, props.kind, target.value, props.access);
    if (!changed || disposed) return;
    target.value = undefined;
    void props.feedback.tip.success(t("recordRevoked"));
    await refresh();
  } catch (caught) {
    if (disposed) return;
    const msg = errorMessage(caught);
    if (errorStatus(caught) === 403) {
      target.value = undefined;
      emit("denied", "revoke", msg);
    } else {
      void props.feedback.tip.error(msg);
    }
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    open
    class="governance-modal"
    :title="config.title + ' · ' + userName"
    :show-reset="false"
    :confirm-text="t('close')"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <section class="governance-grid" :aria-label="config.title">
      <RecordGrid>
        <template #toolbar-tools>
          <button class="button" type="button" data-grid-action="refresh" @click="refresh">
            <RefreshCw :size="14" />{{ t("refresh") }}
          </button>
        </template>
        <template #sourceIp="{ row }">{{ row.sourceIp || "—" }}</template>
        <template #name="{ row }">{{ row.name || "—" }}</template>
        <template #step="{ row }"
          ><EnumTag
            v-if="row.step"
            :dictionaries="client.enumDictionaries"
            dictionary="enum.identity-authentication-step"
            :value="row.step"
          /><span v-else>—</span></template
        >
        <template #createdAt="{ row }">{{ recordTime(row.createdAt) }}</template>
        <template #expiresAt="{ row }">{{ recordTime(row.expiresAt) }}</template>
        <template #revokedAt="{ row }">{{ recordTime(row.revokedAt) }}</template>
        <template #actions="{ row }">
          <div class="table-row-actions">
            <button type="button" class="table-row-action" @click="detail = row">
              {{ t("viewDetails") }}
            </button>
            <button
              v-if="access.revoke"
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="!!row.revokedAt || busy"
              @click="confirmRevoke(row)"
            >
              {{ t("revoke") }}
            </button>
          </div>
        </template>
      </RecordGrid>
    </section>
  </FormModal>
  <GovernanceRecordDetailModal
    v-if="detail"
    :title="config.title"
    :fields="access.fields"
    :record="detail"
    @close="detail = undefined"
  />
  <GovernanceRevokeModal
    v-if="target"
    :kind="kind"
    :user-name="userName"
    :busy="busy"
    @cancel="target = undefined"
    @confirm="revoke"
  />
</template>
<style scoped>
.form-modal.governance-modal:not(.expanded) {
  width: min(1032px, calc(100vw - 32px));
}
.governance-grid {
  height: min(500px, 60vh);
  min-height: 320px;
  min-width: 0;
  font-variant-numeric: tabular-nums;
}
.expanded .governance-grid {
  height: 100%;
}
</style>
