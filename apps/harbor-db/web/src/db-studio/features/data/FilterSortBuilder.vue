<script setup lang="ts">
import { ArrowDown, ArrowUp, Check, Plus, RotateCcw, Trash2 } from "lucide-vue-next";
import { computed } from "vue";
import { dt } from "./dataLocale";
import type { FilterGroupNode, RichTableColumnMeta, SortRuleItem } from "./dataTypes";
import FilterGroupTreeItem from "./FilterGroupTreeItem.vue";
import {
  addConditionToGroupById,
  addSubgroupToGroupById,
  createSortRule,
  formatFilterTreeSummary,
  removeNodeFromGroupById,
  toggleGroupLogicById,
} from "./filterTreeUtils";

const props = defineProps<{
  filterTree: FilterGroupNode;
  sorts: SortRuleItem[];
  columns: readonly RichTableColumnMeta[];
  busy?: boolean;
}>();

const emit = defineEmits<{
  "update:filterTree": [next: FilterGroupNode];
  "update:sorts": [next: SortRuleItem[]];
  apply: [];
  reset: [];
}>();

const defaultColumnName = computed(() => props.columns[0]?.name ?? "");

const filterPreviewText = computed(() => formatFilterTreeSummary(props.filterTree));

function notifyTreeChanged(): void {
  emit("update:filterTree", props.filterTree);
}

function setGroupEnabledById(root: FilterGroupNode, groupId: string, enabled: boolean): boolean {
  if (root.id === groupId) {
    root.enabled = enabled;
    return true;
  }
  for (const child of root.children) {
    if (child.kind === "group" && setGroupEnabledById(child, groupId, enabled)) {
      return true;
    }
  }
  return false;
}

function handleToggleGroupEnabled(groupId: string, enabled: boolean): void {
  setGroupEnabledById(props.filterTree, groupId, enabled);
  notifyTreeChanged();
}

function handleToggleGroupLogic(groupId: string): void {
  toggleGroupLogicById(props.filterTree, groupId);
  notifyTreeChanged();
}

function handleAddCondition(groupId: string): void {
  addConditionToGroupById(props.filterTree, groupId, defaultColumnName.value);
  notifyTreeChanged();
}

function handleAddSubgroup(groupId: string): void {
  addSubgroupToGroupById(props.filterTree, groupId, defaultColumnName.value);
  notifyTreeChanged();
}

function handleRemoveNode(nodeId: string): void {
  removeNodeFromGroupById(props.filterTree, nodeId);
  notifyTreeChanged();
}

function handleAddSort(): void {
  const usedCols = new Set(props.sorts.map((s) => s.column));
  const candidate =
    props.columns.find((c) => !usedCols.has(c.name))?.name ?? defaultColumnName.value;
  const next = [...props.sorts, createSortRule(candidate, "asc")];
  emit("update:sorts", next);
}

function handleRemoveSort(idx: number): void {
  const next = props.sorts.slice();
  next.splice(idx, 1);
  emit("update:sorts", next);
}

function handleMoveSort(idx: number, delta: -1 | 1): void {
  const targetIdx = idx + delta;
  if (targetIdx < 0 || targetIdx >= props.sorts.length) return;
  const next = props.sorts.slice();
  const current = next[idx]!;
  next[idx] = next[targetIdx]!;
  next[targetIdx] = current;
  emit("update:sorts", next);
}

function notifySortsChanged(): void {
  emit("update:sorts", [...props.sorts]);
}
</script>

<template>
  <section
    class="dw-filter-panel"
    :aria-label="dt('筛选 & 排序')"
    data-testid="filter-sort-builder"
  >
    <div class="dw-section-caption">{{ dt("筛选条件树") }}</div>

    <FilterGroupTreeItem
      :group="props.filterTree"
      :columns="props.columns"
      :is-root="true"
      @toggle-group-enabled="handleToggleGroupEnabled"
      @toggle-group-logic="handleToggleGroupLogic"
      @add-condition="handleAddCondition"
      @add-subgroup="handleAddSubgroup"
      @remove-node="handleRemoveNode"
      @change="notifyTreeChanged"
    />

    <!-- Multi-Column ORDER BY Builder -->
    <div class="dw-sort-section">
      <div class="dw-filter-group-head">
        <span class="dw-section-caption">{{ dt("排序方式") }}</span>
        <button type="button" class="button db-toolbar-btn" @click="handleAddSort">
          <Plus :size="14" />
          <span>{{ dt("新增排序") }}</span>
        </button>
      </div>

      <div v-if="props.sorts.length > 0" class="dw-filter-children">
        <div
          v-for="(sortItem, idx) in props.sorts"
          :key="sortItem.id"
          class="dw-filter-row"
          :class="{ 'is-disabled': !sortItem.enabled }"
          data-testid="sort-rule-row"
        >
          <input
            v-model="sortItem.enabled"
            type="checkbox"
            class="square-switch-input"
            :aria-label="dt('启用或停用此排序规则')"
            @change="notifySortsChanged"
          />

          <select
            v-model="sortItem.column"
            class="db-compact-select dw-mono"
            :aria-label="dt('选择字段')"
            @change="notifySortsChanged"
          >
            <option value="">{{ dt("选择字段") }}</option>
            <option v-for="col in props.columns" :key="col.name" :value="col.name">
              {{ col.name }} ({{ col.dataType }})
            </option>
          </select>

          <select
            v-model="sortItem.direction"
            class="db-compact-select"
            :aria-label="dt('排序方式')"
            @change="notifySortsChanged"
          >
            <option value="asc">{{ dt("升序 (ASC)") }}</option>
            <option value="desc">{{ dt("降序 (DESC)") }}</option>
          </select>

          <button
            type="button"
            class="db-mini-icon-btn"
            :disabled="idx === 0"
            :aria-label="dt('上移排序优先级')"
            :title="dt('上移排序优先级')"
            @click="handleMoveSort(idx, -1)"
          >
            <ArrowUp :size="14" />
          </button>

          <button
            type="button"
            class="db-mini-icon-btn"
            :disabled="idx === props.sorts.length - 1"
            :aria-label="dt('下移排序优先级')"
            :title="dt('下移排序优先级')"
            @click="handleMoveSort(idx, 1)"
          >
            <ArrowDown :size="14" />
          </button>

          <button
            type="button"
            class="db-mini-icon-btn is-danger"
            :aria-label="dt('删除排序规则')"
            :title="dt('删除排序规则')"
            @click="handleRemoveSort(idx)"
          >
            <Trash2 :size="14" />
          </button>
        </div>
      </div>

      <div v-else class="db-muted-text">
        {{ dt("暂无自定义排序，默认按数据库物理或主键顺序返回。") }}
      </div>
    </div>

    <div class="dw-filter-footer">
      <div class="dw-sql-preview-inline dw-mono" :title="filterPreviewText">
        <strong>{{ dt("条件预览") }}:</strong>
        {{ filterPreviewText || dt("无活动筛选条件") }}
      </div>

      <div class="dw-toolbar-group">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="props.busy"
          @click="emit('reset')"
        >
          <RotateCcw :size="14" />
          <span>{{ dt("重置筛选与排序") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn primary"
          :disabled="props.busy"
          data-testid="btn-apply-filter-sort"
          @click="emit('apply')"
        >
          <Check :size="14" />
          <span>{{ dt("应用") }}</span>
        </button>
      </div>
    </div>
  </section>
</template>
