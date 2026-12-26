<script setup lang="ts">
import { certificateColumns } from "../definitions/columns";
import type { Certificate } from "../definitions/types";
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
  certificateColumns,
  () => props.certificates,
);

function sourceLabel(kind: Certificate["sourceKind"]) {
  if (kind === "acme") return "ACME 自动";
  if (kind === "self-signed") return "自签名";
  return "导入";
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
                    ? "续期异常"
                    : row.autoRenew
                      ? `提前 ${row.renewBeforeDays} 天`
                      : "已关闭"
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
            >{{ row.isExpired ? "已过期" : row.daysRemaining + " 天" }}</span
          >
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
              立即续期
            </button>
            <button
              v-if="row.sourceKind === 'acme'"
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('toggleAutoRenew', row)"
            >
              {{ row.autoRenew ? "关闭续期" : "开启续期" }}
            </button>
            <button
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="busy"
              @click="emit('remove', row)"
            >
              删除
            </button>
          </div>
          <span v-else>只读</span>
        </template>
      </Grid>
    </div>
  </div>
</template>
