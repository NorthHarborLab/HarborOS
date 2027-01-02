<script setup lang="ts">
import {
  desktopLocale,
  type DesktopAiModel,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import EmptyState from "@mistyberry/desktop-sdk/ui/EmptyState.vue";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Bot, Plus, RefreshCw } from "lucide-vue-next";
import { computed, onMounted, watch } from "vue";
import { buildModelColumns } from "../definitions/columns";
import { capabilityLabel, capabilityTokens } from "../definitions/settingsRules";
import { t } from "../i18n";

const props = defineProps<{
  rows: DesktopAiModel[];
  providerLabel: string;
  editable: boolean;
  creatable: boolean;
  pricingReadable: boolean;
  busy: boolean;
  dictionaries: DesktopEnumDictionaries;
}>();
const emit = defineEmits<{
  create: [];
  edit: [row: DesktopAiModel];
  remove: [row: DesktopAiModel];
  refresh: [];
}>();

const visibleColumns = computed(() => {
  const columns = buildModelColumns();
  return props.pricingReadable
    ? columns
    : columns.filter((column) => column.field !== "tokenPricing");
});

const [ModelsGrid, gridApi] = useVbenVxeGrid<DesktopAiModel>({
  dataResources: ["ai.settings"],
  tableFeatures: { export: false, refresh: false },
  gridOptions: {
    cellConfig: { padding: false, verticalAlign: "center" },
    columns: buildModelColumns(),
    height: "100%",
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: props.rows, page: { total: props.rows.length } }) },
    },
    rowConfig: { isHover: true, keyField: "id" },
    showOverflow: false,
    toolbarConfig: { custom: true },
    virtualXConfig: { enabled: false },
    virtualYConfig: { enabled: false },
  },
});

function pricingSummary(row: DesktopAiModel): { className: string; label: string } {
  if (row.tokenPricing) {
    const mode = row.tokenPricing.inputTiers?.length
      ? t("pricingModeTiered")
      : row.tokenPricing.timeOfUse
        ? t("pricingModeScheduled")
        : t("pricingModeToken");
    return {
      className: "status-positive",
      label: `${mode} · ${row.tokenPricing.currency}`,
    };
  }
  if (row.embeddingPricing) {
    return {
      className: "status-positive",
      label: t("pricingVector", { currency: row.embeddingPricing.currency }),
    };
  }
  if (row.speech?.pricing) {
    return {
      className: "status-positive",
      label: t("pricingSpeech", { currency: row.speech.pricing.currency }),
    };
  }
  if (row.pricing && row.pricing.length > 0) {
    const currency = row.pricing[0]?.currency?.trim();
    return {
      className: "status-positive",
      label: currency ? t("pricingMedia", { currency }) : t("pricingMediaPlain"),
    };
  }
  return { className: "status-muted", label: t("pricingUnconfigured") };
}

function syncColumns(): void {
  if (!gridApi.isMounted) return;
  gridApi.setGridOptions({ columns: visibleColumns.value });
}

function reload(): void {
  if (!gridApi.isMounted) return;
  syncColumns();
  void gridApi.reload();
}

watch(() => props.rows, reload, { deep: true });
watch([() => props.pricingReadable, desktopLocale], syncColumns);
onMounted(reload);
defineExpose({ reload });
</script>

<template>
  <section class="settings-grid-shell" :aria-label="t('providerModelsAria')">
    <ModelsGrid>
      <template #table-title>
        <div class="grid-title-block">
          <Bot :size="16" />
          <strong>{{ t("modelListTitle") }}</strong>
          <span class="tabular-nums">{{ t("itemCount", { count: rows.length }) }}</span>
        </div>
      </template>
      <template #toolbar-tools>
        <button
          key="refresh-settings"
          data-grid-action="refresh"
          class="button"
          type="button"
          :disabled="busy"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" />{{ t("refresh") }}
        </button>
        <button
          key="create-model"
          data-grid-action="business"
          class="button primary"
          type="button"
          :disabled="!creatable || busy"
          @click="emit('create')"
        >
          <Plus :size="14" />{{ t("registerModel") }}
        </button>
      </template>
      <template #empty>
        <EmptyState
          compact
          icon="lucide:bot"
          :title="t('noProviderModelsTitle')"
          :description="t('noProviderModelsDesc', { provider: providerLabel })"
        >
          <button
            class="button primary"
            type="button"
            :disabled="!creatable || busy"
            @click="emit('create')"
          >
            <Plus :size="14" />{{ t("registerModel") }}
          </button>
        </EmptyState>
      </template>
      <template #model="{ row }">
        <div class="model-cell">
          <span class="model-cell-icon" aria-hidden="true">
            <Bot :size="14" />
          </span>
          <div class="cell-primary">
            <strong>{{ row.upstreamModel }}</strong>
            <code>{{ row.id }}</code>
          </div>
        </div>
      </template>
      <template #capabilities="{ row }">
        <div class="tag-list">
          <span v-for="item in capabilityTokens(row.capabilities)" :key="item" class="soft-tag">{{
            capabilityLabel(item)
          }}</span>
        </div>
      </template>
      <template #pricing="{ row }">
        <span :class="pricingSummary(row).className">{{ pricingSummary(row).label }}</span>
      </template>
      <template #enabled="{ row }">
        <EnumTag
          :dictionaries="dictionaries"
          dictionary="enum.activation-state"
          :value="row.enabled"
        />
      </template>
      <template #actions="{ row }">
        <div role="group" :aria-label="t('rowActionsAria')" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :disabled="busy"
            @click="emit('edit', row)"
          >
            {{ editable ? t("editAction") : t("viewAction") }}
          </button>
          <button
            data-danger="true"
            type="button"
            class="table-row-action"
            :disabled="!editable || busy"
            @click="emit('remove', row)"
          >
            {{ t("deleteAction") }}
          </button>
        </div>
      </template>
    </ModelsGrid>
  </section>
</template>
