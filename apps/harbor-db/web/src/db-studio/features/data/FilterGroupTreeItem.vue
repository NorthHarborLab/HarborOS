<script setup lang="ts">
import { Brackets, Plus, Trash2, X } from "lucide-vue-next";
import { reactive } from "vue";
import { dt } from "./dataLocale";
import type {
  FilterConditionNode,
  FilterGroupNode,
  FilterOperatorCode,
  RichTableColumnMeta,
} from "./dataTypes";
import {
  FILTER_OPERATORS,
  getFilterOperatorMeta,
  getLocalizedOperatorLabel,
  parseCommaSeparatedListValues,
} from "./filterTreeUtils";

defineOptions({
  name: "FilterGroupTreeItem",
});

const props = withDefaults(
  defineProps<{
    group: FilterGroupNode;
    columns: readonly RichTableColumnMeta[];
    isRoot?: boolean;
  }>(),
  {
    isRoot: false,
  },
);

const emit = defineEmits<{
  "toggle-group-enabled": [groupId: string, enabled: boolean];
  "toggle-group-logic": [groupId: string];
  "add-condition": [groupId: string];
  "add-subgroup": [groupId: string];
  "remove-node": [nodeId: string];
  change: [];
}>();

const listDraftByCondId = reactive<Record<string, string>>({});

function handleOperatorChange(cond: FilterConditionNode, nextCode: string): void {
  const code = nextCode as FilterOperatorCode;
  cond.operator = code;
  const meta = getFilterOperatorMeta(code);
  if (meta.inputMode === "none") {
    cond.value = "";
    cond.secondValue = "";
    cond.values = [];
  } else if (meta.inputMode === "list" && cond.values.length === 0 && cond.value.trim()) {
    cond.values = parseCommaSeparatedListValues(cond.value);
    cond.value = "";
  }
  emit("change");
}

function commitListDraftItem(cond: FilterConditionNode): void {
  const draft = (listDraftByCondId[cond.id] ?? "").trim();
  if (!draft) return;
  const splitItems = parseCommaSeparatedListValues(draft);
  for (const item of splitItems) {
    if (!cond.values.includes(item)) {
      cond.values.push(item);
    }
  }
  listDraftByCondId[cond.id] = "";
  emit("change");
}

function handleListInputKeydown(event: KeyboardEvent, cond: FilterConditionNode): void {
  if (event.key === "Enter" || event.key === ",") {
    event.preventDefault();
    commitListDraftItem(cond);
  } else if (
    event.key === "Backspace" &&
    !(listDraftByCondId[cond.id] ?? "").length &&
    cond.values.length > 0
  ) {
    cond.values.pop();
    emit("change");
  }
}

function removeListTag(cond: FilterConditionNode, idx: number): void {
  cond.values.splice(idx, 1);
  emit("change");
}
</script>

<template>
  <div
    class="dw-filter-group"
    :class="{
      'is-or': props.group.logic === 'OR',
      'is-disabled': !props.group.enabled,
    }"
    :data-testid="props.isRoot ? 'filter-root-group' : 'filter-sub-group'"
  >
    <div class="dw-filter-group-head">
      <div class="dw-toolbar-group">
        <input
          type="checkbox"
          class="square-switch-input"
          :checked="props.group.enabled"
          :aria-label="dt('启用或停用此条件组')"
          @change="
            emit(
              'toggle-group-enabled',
              props.group.id,
              ($event.target as HTMLInputElement).checked,
            )
          "
        />

        <button
          type="button"
          class="dw-logic-btn"
          :class="{ 'is-or': props.group.logic === 'OR' }"
          :aria-label="dt('切换逻辑与或关系')"
          :title="dt('切换逻辑与或关系')"
          @click="emit('toggle-group-logic', props.group.id)"
        >
          {{ props.group.logic }}
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          @click="emit('add-condition', props.group.id)"
        >
          <Plus :size="14" />
          <span>{{ dt("新增条件") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          @click="emit('add-subgroup', props.group.id)"
        >
          <Brackets :size="14" />
          <span>{{ dt("()+ 新增括号分组") }}</span>
        </button>
      </div>

      <button
        v-if="!props.isRoot"
        type="button"
        class="db-mini-icon-btn is-danger"
        :aria-label="dt('删除分组')"
        :title="dt('删除分组')"
        @click="emit('remove-node', props.group.id)"
      >
        <Trash2 :size="14" />
      </button>
    </div>

    <div v-if="props.group.children.length > 0" class="dw-filter-children">
      <template v-for="node in props.group.children" :key="node.id">
        <FilterGroupTreeItem
          v-if="node.kind === 'group'"
          :group="node"
          :columns="props.columns"
          :is-root="false"
          @toggle-group-enabled="(gid, val) => emit('toggle-group-enabled', gid, val)"
          @toggle-group-logic="(gid) => emit('toggle-group-logic', gid)"
          @add-condition="(gid) => emit('add-condition', gid)"
          @add-subgroup="(gid) => emit('add-subgroup', gid)"
          @remove-node="(nid) => emit('remove-node', nid)"
          @change="emit('change')"
        />

        <div
          v-else
          class="dw-filter-row"
          :class="{ 'is-disabled': !node.enabled }"
          data-testid="filter-condition-row"
        >
          <input
            v-model="node.enabled"
            type="checkbox"
            class="square-switch-input"
            :aria-label="dt('启用或停用此条件')"
            @change="emit('change')"
          />

          <select
            v-model="node.column"
            class="db-compact-select dw-mono"
            :aria-label="dt('选择字段')"
            @change="emit('change')"
          >
            <option value="">{{ dt("选择字段") }}</option>
            <option v-for="col in props.columns" :key="col.name" :value="col.name">
              {{ col.name }} ({{ col.dataType }})
            </option>
          </select>

          <select
            :value="node.operator"
            class="db-compact-select"
            :aria-label="dt('选择运算符')"
            @change="handleOperatorChange(node, ($event.target as HTMLSelectElement).value)"
          >
            <option v-for="op in FILTER_OPERATORS" :key="op.code" :value="op.code">
              {{ getLocalizedOperatorLabel(op) }}
            </option>
          </select>

          <!-- Dynamic Value Input: Single -->
          <input
            v-if="getFilterOperatorMeta(node.operator).inputMode === 'single'"
            v-model="node.value"
            type="text"
            class="db-compact-input dw-mono"
            :placeholder="dt('输入筛选值…')"
            :aria-label="dt('输入筛选值…')"
            @input="emit('change')"
          />

          <!-- Dynamic Value Input: Range (Between / Not Between) -->
          <template v-else-if="getFilterOperatorMeta(node.operator).inputMode === 'range'">
            <input
              v-model="node.value"
              type="text"
              class="db-compact-input dw-mono"
              :placeholder="dt('起始值')"
              :aria-label="dt('起始值')"
              @input="emit('change')"
            />
            <span class="db-muted-text">{{ dt("与") }}</span>
            <input
              v-model="node.secondValue"
              type="text"
              class="db-compact-input dw-mono"
              :placeholder="dt('结束值')"
              :aria-label="dt('结束值')"
              @input="emit('change')"
            />
          </template>

          <!-- Dynamic Value Input: List (In List / Not In List) -->
          <div
            v-else-if="getFilterOperatorMeta(node.operator).inputMode === 'list'"
            class="dw-list-tags-box"
          >
            <span
              v-for="(tag, tagIdx) in node.values"
              :key="`${tag}_${tagIdx}`"
              class="dw-list-tag"
            >
              <span>{{ tag }}</span>
              <button
                type="button"
                class="db-mini-icon-btn"
                :aria-label="dt('移除此项')"
                @click="removeListTag(node, tagIdx)"
              >
                <X :size="14" />
              </button>
            </span>
            <input
              v-model="listDraftByCondId[node.id]"
              type="text"
              class="dw-list-inline-input dw-mono"
              :placeholder="dt('输入列表项（回车或逗号添加）…')"
              :aria-label="dt('输入列表项（回车或逗号添加）…')"
              @keydown="handleListInputKeydown($event, node)"
              @blur="commitListDraftItem(node)"
            />
          </div>

          <!-- Dynamic Value Input: None (IS NULL / IS NOT NULL / IS EMPTY / IS NOT EMPTY) -->
          <span v-else class="db-stat-chip">
            {{ dt("无需输入参数值") }}
          </span>

          <button
            type="button"
            class="db-mini-icon-btn is-danger"
            :aria-label="dt('删除条件')"
            :title="dt('删除条件')"
            @click="emit('remove-node', node.id)"
          >
            <Trash2 :size="14" />
          </button>
        </div>
      </template>
    </div>

    <div v-else class="db-muted-text">
      {{ dt("暂无筛选条件，点击“新增条件”构建参数化过滤规则。") }}
    </div>
  </div>
</template>
