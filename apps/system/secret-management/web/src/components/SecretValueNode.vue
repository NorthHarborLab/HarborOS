<script setup lang="ts">
import { Plus, Trash2 } from "lucide-vue-next";
import { computed } from "vue";
import {
  changeNodeType,
  emptyNode,
  type SecretValueNode,
  type SecretValueType,
} from "../definitions/secretForm";
import { t } from "../i18n";

defineOptions({ name: "SecretValueNode" });
const props = defineProps<{ node: SecretValueNode; root?: boolean }>();

const types = computed<Array<{ value: SecretValueType; label: string }>>(() => [
  { value: "string", label: t("node.string") },
  { value: "number", label: t("node.number") },
  { value: "boolean", label: t("node.boolean") },
  { value: "null", label: t("node.null") },
  { value: "object", label: t("node.object") },
  { value: "array", label: t("node.array") },
]);

let nextFieldSeq = 0;
function addField() {
  nextFieldSeq += 1;
  props.node.entries.push({
    id: `${Date.now().toString(36)}-${nextFieldSeq}`,
    key: "",
    value: emptyNode(),
  });
}

function addItem() {
  props.node.items.push(emptyNode());
}
</script>

<template>
  <div class="value-node" :data-secret-node="node.id" :data-value-type="node.type">
    <template v-if="node.type === 'object'">
      <div class="object-fields" :data-testid="root ? 'secret-fields' : undefined">
        <div v-for="(entry, index) in node.entries" :key="entry.id" class="field-row">
          <label class="key-field">
            {{ t("node.fieldName") }}
            <input v-model="entry.key" data-secret-key autocomplete="off" />
          </label>
          <label class="type-field">
            {{ t("node.valueType") }}
            <select
              :value="entry.value.type"
              data-secret-type
              @change="
                changeNodeType(
                  entry.value,
                  ($event.target as HTMLSelectElement).value as SecretValueType,
                )
              "
            >
              <option v-for="type in types" :key="type.value" :value="type.value">
                {{ type.label }}
              </option>
            </select>
          </label>
          <button
            class="remove-field"
            type="button"
            data-secret-remove
            :aria-label="t('node.removeField', { name: entry.key || index + 1 })"
            @click="node.entries.splice(index, 1)"
          >
            <Trash2 :size="16" />
          </button>
          <SecretValueNode :node="entry.value" />
        </div>
        <button class="add-value" type="button" data-secret-add-field @click="addField">
          <Plus :size="16" />{{ t("node.addField") }}
        </button>
      </div>
    </template>
    <template v-else-if="node.type === 'array'">
      <div class="array-items">
        <div v-for="(item, index) in node.items" :key="item.id" class="array-row">
          <span class="array-index">{{ index }}</span>
          <label class="type-field">
            {{ t("node.valueType") }}
            <select
              :value="item.type"
              data-secret-type
              @change="
                changeNodeType(item, ($event.target as HTMLSelectElement).value as SecretValueType)
              "
            >
              <option v-for="type in types" :key="type.value" :value="type.value">
                {{ type.label }}
              </option>
            </select>
          </label>
          <button
            class="remove-field"
            type="button"
            data-secret-remove
            :aria-label="t('node.removeItem', { index })"
            @click="node.items.splice(index, 1)"
          >
            <Trash2 :size="16" />
          </button>
          <SecretValueNode :node="item" />
        </div>
        <button class="add-value" type="button" data-secret-add-item @click="addItem">
          <Plus :size="16" />{{ t("node.addItem") }}
        </button>
      </div>
    </template>
    <textarea
      v-else-if="node.type === 'string'"
      v-model="node.text"
      data-secret-value
      rows="2"
      :aria-label="t('node.stringAria')"
    />
    <input
      v-else-if="node.type === 'number'"
      v-model="node.text"
      data-secret-value
      inputmode="decimal"
      :aria-label="t('node.numberAria')"
      autocomplete="off"
    />
    <select
      v-else-if="node.type === 'boolean'"
      v-model="node.boolean"
      data-secret-value
      :aria-label="t('node.booleanAria')"
    >
      <option :value="true">true</option>
      <option :value="false">false</option>
    </select>
    <span v-else class="null-value" data-secret-value>{{ t("node.nullDisplay") }}</span>
  </div>
</template>
