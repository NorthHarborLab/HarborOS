<script setup lang="ts">
import type { DesktopHostFirewallRule } from "@mistyberry/desktop-sdk";
import { operationMessage } from "../../operationMessages";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Ban, CircleCheck, ShieldCheck } from "lucide-vue-next";
import { nextTick, watch } from "vue";
import { hostFirewallColumns } from "../definitions/columns";
import { PAGE_SIZE } from "../definitions/constants";
import {
  classifyTargetMeta,
  formatProtocolAndPorts,
  formatScopeCell,
} from "../definitions/formatters";
import { verdict, type TrafficSample } from "../definitions/traffic";
import type { FirewallRuleRow } from "../definitions/types";
import RuleTrafficCell from "./RuleTrafficCell.vue";

const props = defineProps<{
  rows: FirewallRuleRow[];
  compact: boolean;
  selectedRuleId?: string;
  canManage: boolean;
  draftEditable: boolean;
  history: TrafficSample[];
  counters: Map<string, DesktopHostFirewallRule>;
  canMoveUp: (row: FirewallRuleRow) => boolean;
  canMoveDown: (row: FirewallRuleRow) => boolean;
  canEditRow: (row: FirewallRuleRow) => boolean;
  canDeleteRow: (row: FirewallRuleRow) => boolean;
}>();

const emit = defineEmits<{
  selectRule: [id: string];
  moveRule: [row: FirewallRuleRow, offset: -1 | 1];
  editRule: [row: FirewallRuleRow];
  deleteRule: [row: FirewallRuleRow];
}>();

const [RuleGrid, gridApi] = useVbenVxeGrid<FirewallRuleRow>({
  persistenceKey: "host-firewall-rules-grid-v2",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: hostFirewallColumns(props.compact),
    border: "inner",
    stripe: false,
    rowClassName: ({ row }) => (row.id === props.selectedRuleId ? "fw-selected" : ""),
    height: "100%",
    cellConfig: { height: 46 },
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          const all = props.rows;
          const currentPage = Math.max(1, page?.currentPage ?? 1);
          const pageSize = Math.max(1, page?.pageSize ?? PAGE_SIZE);
          const offset = (currentPage - 1) * pageSize;
          return {
            result: all.slice(offset, offset + pageSize),
            page: { total: all.length },
          };
        },
      },
    },
  },
});

watch(
  () => props.compact,
  (compact) => {
    gridApi.setGridOptions({ columns: hostFirewallColumns(compact) });
  },
);

async function reload(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
}

async function query(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.query();
}

defineExpose({
  reload,
  query,
});
</script>

<template>
  <section class="hf-grid-wrap" :aria-label="operationMessage('rulesGridAria')">
    <RuleGrid @vue:mounted="query()">
      <template #index="{ row }">
        <div class="hf-index-cell hf-num">
          <span>{{ row.index }}</span>
          <span v-if="row.origin === 'draft-added'" class="hf-origin-tag" data-tone="success">
            {{ operationMessage("originAdded") }}
          </span>
          <span v-else-if="row.origin === 'draft-edited'" class="hf-origin-tag" data-tone="warning">
            {{ operationMessage("originEdited") }}
          </span>
        </div>
      </template>

      <template #summary="{ row }">
        <div class="hf-summary-line">
          <span class="hf-summary-title">{{
            row.comment?.replace(/^场景向导: /, "") || row.humanSummary
          }}</span>
          <ShieldCheck
            v-if="row.protected && draftEditable"
            :size="14"
            :aria-label="operationMessage('antiLockoutBadge')"
          />
        </div>
      </template>

      <template #target="{ row }">
        <span class="fw-verdict" :data-kind="verdict(row.target)">
          <CircleCheck v-if="verdict(row.target) === 'allow'" :size="16" />
          <Ban v-else-if="verdict(row.target) === 'block'" :size="16" />
          {{ classifyTargetMeta(row.target).shortLabel }}
        </span>
      </template>

      <template #protocolPort="{ row }">
        <div class="hf-two-line-cell">
          <span>{{ formatProtocolAndPorts(row).primary }}</span>
          <small v-if="compact" class="hf-muted">{{
            row.chain === "OUTPUT"
              ? row.destination || operationMessage("anyDestination")
              : formatScopeCell(row).primary
          }}</small>
        </div>
      </template>

      <template #scope="{ row }">
        <div class="hf-two-line-cell">
          <span>{{ formatScopeCell(row).primary }}</span>
          <small v-if="row.inInterface || row.outInterface || row.destination" class="hf-muted">{{
            formatScopeCell(row).secondary
          }}</small>
        </div>
      </template>

      <template #traffic="{ row }">
        <RuleTrafficCell
          :row="row"
          :history="history"
          :counter="counters.get(row.id)"
          :active="selectedRuleId === row.id"
          @select="emit('selectRule', row.id)"
        />
      </template>

      <template #actions="{ row }">
        <div v-if="canManage && draftEditable" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :disabled="!canMoveUp(row)"
            @click="emit('moveRule', row, -1)"
          >
            {{ operationMessage("moveUpBtn") }}
          </button>
          <button
            type="button"
            class="table-row-action"
            :disabled="!canMoveDown(row)"
            @click="emit('moveRule', row, 1)"
          >
            {{ operationMessage("moveDownBtn") }}
          </button>
          <button
            type="button"
            class="table-row-action"
            :disabled="!canEditRow(row)"
            @click="emit('editRule', row)"
          >
            {{ operationMessage("editBtn") }}
          </button>
          <button
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="!canDeleteRow(row)"
            @click="emit('deleteRule', row)"
          >
            {{ operationMessage("deleteBtn") }}
          </button>
        </div>
        <span v-else class="hf-muted">{{ operationMessage("readonlySuffix") }}</span>
      </template>
    </RuleGrid>
  </section>
</template>
