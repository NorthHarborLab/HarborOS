<script setup lang="ts">
import { Plus, Trash2 } from "lucide-vue-next";
import {
  changeNodeType,
  emptyNode,
  type SecretValueNode,
  type SecretValueType,
} from "../definitions/secretForm";
defineOptions({ name: "SecretValueNode" });
const props = defineProps<{ node: SecretValueNode; root?: boolean }>();
const types: Array<{ value: SecretValueType; label: string }> = [
  { value: "string", label: "字符串" },
  { value: "number", label: "数字" },
  { value: "boolean", label: "布尔值" },
  { value: "null", label: "空值" },
  { value: "object", label: "对象" },
  { value: "array", label: "数组" },
];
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
          <label class="key-field"
            >字段名<input v-model="entry.key" data-secret-key autocomplete="off"
          /></label>
          <label class="type-field"
            >值类型<select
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
            </select></label
          >
          <button
            class="remove-field"
            type="button"
            data-secret-remove
            :aria-label="`删除字段 ${entry.key || index + 1}`"
            @click="node.entries.splice(index, 1)"
          >
            <Trash2 :size="16" />
          </button>
          <SecretValueNode :node="entry.value" />
        </div>
        <button class="add-value" type="button" data-secret-add-field @click="addField">
          <Plus :size="16" />添加字段
        </button>
      </div>
    </template>
    <template v-else-if="node.type === 'array'">
      <div class="array-items">
        <div v-for="(item, index) in node.items" :key="item.id" class="array-row">
          <span class="array-index">{{ index }}</span>
          <label class="type-field"
            >值类型<select
              :value="item.type"
              data-secret-type
              @change="
                changeNodeType(item, ($event.target as HTMLSelectElement).value as SecretValueType)
              "
            >
              <option v-for="type in types" :key="type.value" :value="type.value">
                {{ type.label }}
              </option>
            </select></label
          >
          <button
            class="remove-field"
            type="button"
            data-secret-remove
            :aria-label="`删除数组项 ${index}`"
            @click="node.items.splice(index, 1)"
          >
            <Trash2 :size="16" />
          </button>
          <SecretValueNode :node="item" />
        </div>
        <button class="add-value" type="button" data-secret-add-item @click="addItem">
          <Plus :size="16" />添加数组项
        </button>
      </div>
    </template>
    <textarea
      v-else-if="node.type === 'string'"
      v-model="node.text"
      data-secret-value
      rows="2"
      aria-label="字符串值"
    />
    <input
      v-else-if="node.type === 'number'"
      v-model="node.text"
      data-secret-value
      inputmode="decimal"
      aria-label="数字值"
      autocomplete="off"
    />
    <select
      v-else-if="node.type === 'boolean'"
      v-model="node.boolean"
      data-secret-value
      aria-label="布尔值"
    >
      <option :value="true">true</option>
      <option :value="false">false</option>
    </select>
    <span v-else class="null-value" data-secret-value>值为 null</span>
  </div>
</template>
