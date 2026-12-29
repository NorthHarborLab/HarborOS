<script setup lang="ts">
import { getCertificateColumns } from "../definitions/columns";
import type { Certificate } from "../definitions/types";
import { t } from "../i18n";
import { useGatewayGrid } from "../useGatewayGrid";

const props = defineProps<{
  certificates: Certificate[];
  canManage: boolean;
  busy: boolean;
}>();
const emit = defineEmits<{
  remove: [certificate: Certificate];
  renew: [certificate: Certificate];
  toggleAutoRenew: [certificate: Certificate];
}>();
const Grid = useGatewayGrid<Certificate>(
  "certificates",
  getCertificateColumns,
  () => props.certificates,
);

function sourceLabel(kind: Certificate["sourceKind"]) {
  if (kind === "acme") return t("sourceAcme");
  if (kind === "self-signed") return t("sourceSelfSigned");
  return t("sourceImported");
}
</script>

<template>
  <div class="cert-panel">
    <div class="cert-grid-host">
      <Grid>
        <template #domains="{ row }">
          <code>{{ row.domains.join(", ") }}</code>
        </template>
        <template #source="{ row }">
          <span class="badge" :class="{ info: row.sourceKind === 'acme' }">
            {{ sourceLabel(row.sourceKind) }}
          </span>
        </template>
        <template #renewal="{ row }">
          <template v-if="row.sourceKind === 'acme'">
            <div class="cell-stack">
              <span
                class="badge"
                :class="{
                  success: row.autoRenew && !row.lastRenewalError,
                  danger: Boolean(row.lastRenewalError),
                }"
              >
                {{
                  row.lastRenewalError
                    ? t("renewalErrorBadge")
                    : row.autoRenew
                      ? t("renewBeforeDaysBadge", { days: row.renewBeforeDays })
                      : t("statusOff")
                }}
              </span>
              <span v-if="row.lastRenewalError" class="cell-sub danger-text">
                {{ row.lastRenewalError }}
              </span>
            </div>
          </template>
          <span v-else class="cell-sub">—</span>
        </template>
        <template #fingerprint="{ row }">
          <code>{{ row.thumbprintSha256.slice(0, 12) }}…{{ row.thumbprintSha256.slice(-6) }}</code>
        </template>
        <template #validity="{ row }">
          <span
            class="badge"
            :class="{ danger: row.isExpired, warning: !row.isExpired && row.daysRemaining <= 30 }"
          >
            {{
              row.isExpired
                ? t("statusExpired")
                : t("daysRemainingBadge", { days: row.daysRemaining })
            }}
          </span>
        </template>
        <template #actions="{ row }">
          <div v-if="canManage" class="table-row-actions">
            <button
              v-if="row.sourceKind === 'acme'"
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('renew', row)"
            >
              {{ t("renewNow") }}
            </button>
            <button
              v-if="row.sourceKind === 'acme'"
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('toggleAutoRenew', row)"
            >
              {{ row.autoRenew ? t("disableAutoRenew") : t("enableAutoRenew") }}
            </button>
            <button
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="busy"
              @click="emit('remove', row)"
            >
              {{ t("delete") }}
            </button>
          </div>
          <span v-else>{{ t("readOnly") }}</span>
        </template>
      </Grid>
    </div>
  </div>
</template>
