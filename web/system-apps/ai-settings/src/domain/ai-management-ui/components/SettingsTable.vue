<script setup lang="ts">
import type { DesktopAiModel, DesktopEnumDictionaries } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Bot, Plus, RefreshCw } from "lucide-vue-next";
import { computed, onMounted, watch } from "vue";
import { modelColumns } from "../definitions/columns";
import { capabilityLabel, capabilityTokens } from "../definitions/settingsRules";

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

const visibleColumns = computed(() =>
  props.pricingReadable
    ? [...modelColumns]
    : modelColumns.filter((column) => column.field !== "tokenPricing"),
);

const [ModelsGrid, gridApi] = useVbenVxeGrid<DesktopAiModel>({
  dataResources: ["ai.settings"],
  tableFeatures: { export: false, refresh: false },
  gridOptions: {
    cellConfig: { padding: false, verticalAlign: "center" },
    columns: [...modelColumns],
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
      ? "阶梯"
      : row.tokenPricing.timeOfUse
        ? "分时"
        : "Token";
    return {
      className: "status-positive",
      label: `${mode} · ${row.tokenPricing.currency}`,
    };
  }
  if (row.embeddingPricing) {
    return {
      className: "status-positive",
      label: `向量 · ${row.embeddingPricing.currency}`,
    };
  }
  if (row.speech?.pricing) {
    return {
      className: "status-positive",
      label: `语音 · ${row.speech.pricing.currency}`,
    };
  }
  if (row.pricing && row.pricing.length > 0) {
    return {
      className: "status-positive",
      label: `媒体 · ${row.pricing[0]?.currency ?? ""}`.trim(),
    };
  }
  return { className: "status-muted", label: "未配置" };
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
watch(() => props.pricingReadable, syncColumns);
onMounted(reload);
defineExpose({ reload });
</script>

<template>
  <section class="settings-grid-shell" aria-label="供应商模型列表">
    <ModelsGrid>
      <template #table-title>
        <div class="grid-title-block">
          <Bot :size="16" />
          <strong>模型列表</strong>
          <span class="tabular-nums">{{ rows.length }} 项</span>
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
          <RefreshCw :size="14" />刷新
        </button>
        <button
          key="create-model"
          data-grid-action="business"
          class="button primary"
          type="button"
          :disabled="!creatable || busy"
          @click="emit('create')"
        >
          <Plus :size="14" />登记模型
        </button>
      </template>
      <template #empty>
        <div class="grid-empty-state">
          <Bot :size="30" />
          <strong>当前供应商下尚未登记模型</strong>
          <p>
            为“{{
              providerLabel
            }}”登记逻辑模型、能力声明与单价配置，保存后即可在测试台与业务中直接调用
          </p>
          <button
            class="button primary"
            type="button"
            :disabled="!creatable || busy"
            @click="emit('create')"
          >
            <Plus :size="14" />登记模型
          </button>
        </div>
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
        <div role="group" aria-label="行操作" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :disabled="busy"
            @click="emit('edit', row)"
          >
            {{ editable ? "编辑" : "查看" }}
          </button>
          <button
            data-danger="true"
            type="button"
            class="table-row-action"
            :disabled="!editable || busy"
            @click="emit('remove', row)"
          >
            删除
          </button>
        </div>
      </template>
    </ModelsGrid>
  </section>
</template>
