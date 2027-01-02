<script setup lang="ts">
import { t } from "../locale";
import { Plus } from "lucide-vue-next";
import type { DesktopApiKeyValue, PlaceholderTokenOption } from "../definitions/types";
import { insertPlaceholderAtCursor } from "../helpers";

const props = defineProps<{
  rows: DesktopApiKeyValue[];
  keyPlaceholder?: string;
  valuePlaceholder?: string;
  placeholderOptions: PlaceholderTokenOption[];
  presets?: readonly { key: string; value: string }[];
  disabled?: boolean;
}>();

const emit = defineEmits<{
  "update:rows": [rows: DesktopApiKeyValue[]];
}>();

function cloneWithPatch(index: number, patch: Partial<DesktopApiKeyValue>): void {
  const next = props.rows.map((item, idx) => (idx === index ? { ...item, ...patch } : { ...item }));
  emit("update:rows", next);
}

function addRow(preset?: { key: string; value: string }): void {
  emit("update:rows", [
    ...props.rows.map((item) => ({ ...item })),
    {
      key: preset?.key ?? "",
      value: preset?.value ?? "",
      enabled: true,
    },
  ]);
}

function removeRow(index: number): void {
  const next = props.rows.filter((_, idx) => idx !== index).map((item) => ({ ...item }));
  emit("update:rows", next);
}

function handleInsertToken(index: number, event: Event): void {
  const select = event.target as HTMLSelectElement;
  const token = select.value;
  if (!token) return;
  const current = props.rows[index]?.value ?? "";
  const { nextValue } = insertPlaceholderAtCursor(current, token);
  cloneWithPatch(index, { value: nextValue });
  select.value = "";
}
</script>

<template>
  <div class="ac-kv-editor">
    <div class="ac-kv-toolbar">
      <button type="button" class="button" :disabled="disabled" @click="addRow()">
        <Plus :size="14" />
        <span>{{ t("添加参数行") }}</span>
      </button>

      <div v-if="presets && presets.length > 0" class="ac-preset-pills">
        <span class="ac-muted-caption">{{ t("常用预设：") }}</span>
        <button
          v-for="preset in presets"
          :key="`${preset.key}:${preset.value}`"
          type="button"
          class="ac-token-chip ac-mono"
          :disabled="disabled"
          @click="addRow(preset)"
        >
          {{ preset.key }}: {{ preset.value }}
        </button>
      </div>
    </div>

    <div v-if="rows.length === 0" class="ac-kv-empty">
      {{ t("暂无条目，点击上方“添加参数行”录入键值对（值字段支持插入环境变量与密钥占位符）。") }}
    </div>

    <div v-else class="ac-kv-table-wrap">
      <table class="ac-kv-table">
        <thead>
          <tr>
            <th class="ac-col-enable">{{ t("启用") }}</th>
            <th class="ac-col-key">{{ t("名称 (Key)") }}</th>
            <th>{{ t("值 (Value · 支持变量与密钥占位符)") }}</th>
            <th v-if="placeholderOptions.length > 0" class="ac-col-token">{{ t("插入占位符") }}</th>
            <th class="ac-col-action">{{ t("操作") }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(row, idx) in rows" :key="idx">
            <td class="ac-col-enable">
              <input
                type="checkbox"
                class="square-switch-input"
                :checked="row.enabled"
                :disabled="disabled"
                :aria-label="t('启用该参数')"
                @change="
                  cloneWithPatch(idx, { enabled: ($event.target as HTMLInputElement).checked })
                "
              />
            </td>
            <td class="ac-col-key">
              <input
                type="text"
                class="ac-mono"
                :value="row.key"
                :placeholder="keyPlaceholder || t('参数名')"
                :disabled="disabled"
                @input="cloneWithPatch(idx, { key: ($event.target as HTMLInputElement).value })"
              />
            </td>
            <td>
              <input
                type="text"
                class="ac-mono"
                :value="row.value"
                :placeholder="
                  valuePlaceholder || t('参数值，可含 {{var}} 或 {{secret:secrets/...}}')
                "
                :disabled="disabled"
                @input="cloneWithPatch(idx, { value: ($event.target as HTMLInputElement).value })"
              />
            </td>
            <td v-if="placeholderOptions.length > 0" class="ac-col-token">
              <select
                class="ac-compact-select ac-token-select"
                :disabled="disabled"
                :aria-label="t('向当前参数值插入占位符')"
                @change="handleInsertToken(idx, $event)"
              >
                <option value="">{{ t("+ 占位符") }}</option>
                <option v-for="opt in placeholderOptions" :key="opt.token" :value="opt.token">
                  {{ opt.label }}
                </option>
              </select>
            </td>
            <td class="ac-col-action">
              <div class="table-row-actions">
                <button
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  :disabled="disabled"
                  @click="removeRow(idx)"
                >
                  {{ t("移除") }}
                </button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>
