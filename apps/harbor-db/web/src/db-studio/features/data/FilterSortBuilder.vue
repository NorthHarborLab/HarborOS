<script setup lang="ts">
import { ArrowDown, ArrowUp, Check, Plus, RotateCcw, X } from "lucide-vue-next";
import { computed } from "vue";
import { dt } from "./dataLocale";
import type {
  DesktopDbEngine,
  FilterGroupNode,
  RichTableColumnMeta,
  SortRuleItem,
} from "./dataTypes";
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
  engine?: DesktopDbEngine;
  busy?: boolean;
}>();

const emit = defineEmits<{
  "update:filterTree": [next: FilterGroupNode];
  "update:sorts": [next: SortRuleItem[]];
  "sort-change": [next: SortRuleItem[]];
  apply: [];
  reset: [];
}>();

const defaultColumnName = computed(() => props.columns[0]?.name ?? "");

const filterPreviewText = computed(() => formatFilterTreeSummary(props.filterTree, props.engine));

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

function emitSyncedSorts(next: SortRuleItem[]): void {
  emit("update:sorts", next);
  emit("sort-change", next);
}

function handleAddSort(): void {
  const usedCols = new Set(props.sorts.map((s) => s.column));
  const candidate =
    props.columns.find((c) => !usedCols.has(c.name))?.name ?? defaultColumnName.value;
  const next = [...props.sorts, createSortRule(candidate, "asc")];
  emitSyncedSorts(next);
}

function handleRemoveSort(idx: number): void {
  const next = props.sorts.slice();
  next.splice(idx, 1);
  emitSyncedSorts(next);
}

function handleClearAllSorts(): void {
  emitSyncedSorts([]);
}

function handleMoveSort(idx: number, delta: -1 | 1): void {
  const targetIdx = idx + delta;
  if (targetIdx < 0 || targetIdx >= props.sorts.length) return;
  const next = props.sorts.slice();
  const current = next[idx]!;
  next[idx] = next[targetIdx]!;
  next[targetIdx] = current;
  emitSyncedSorts(next);
}

function handleToggleSortDirection(sortItem: SortRuleItem): void {
  sortItem.direction = sortItem.direction === "asc" ? "desc" : "asc";
  emitSyncedSorts([...props.sorts]);
}

function notifySortsChanged(): void {
  emitSyncedSorts([...props.sorts]);
}
</script>

<template>
  <section
    class="dw-filter-panel"
    :aria-label="dt('筛选 & 排序')"
    data-testid="filter-sort-builder"
  >
    <!-- Navicat 18 Token-Pill Filter Conditions -->
    <FilterGroupTreeItem
      :group="props.filterTree"
      :columns="props.columns"
      :is-root="true"
      @toggle-group-enabled="handleToggleGroupEnabled"
      @toggle-group-logic="handleToggleGroupLogic"
      @add-condition="handleAddCondition"
      @add-subgroup="handleAddSubgroup"
      @remove-node="handleRemoveNode"
      @quick-apply="emit('apply')"
      @change="notifyTreeChanged"
    />

    <!-- Compact Multi-Column ORDER BY Strip (Bi-directionally Synced with Header & Drawer) -->
    <div class="dw-sort-section">
      <div class="dw-sort-inline-bar">
        <span class="dw-section-caption">{{ dt("排序方式") }}:</span>

        <template v-if="props.sorts.length > 0">
          <div
            v-for="(sortItem, idx) in props.sorts"
            :key="sortItem.id"
            class="dw-sort-pill-item"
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

            <span v-if="props.sorts.length > 1" class="dw-sort-priority-badge dw-tabular">
              {{ idx + 1 }}
            </span>

            <select
              v-model="sortItem.column"
              class="dw-sort-pill-select dw-mono"
              :aria-label="dt('选择字段')"
              @change="notifySortsChanged"
            >
              <option value="">{{ dt("选择字段") }}</option>
              <option v-for="col in props.columns" :key="col.name" :value="col.name">
                {{ col.name }}
              </option>
            </select>

            <button
              type="button"
              class="dw-sort-dir-pill"
              :class="{ 'is-desc': sortItem.direction === 'desc' }"
              :aria-label="dt('排序方式')"
              @click="handleToggleSortDirection(sortItem)"
            >
              <ArrowDown v-if="sortItem.direction === 'desc'" :size="14" />
              <ArrowUp v-else :size="14" />
              <span>{{ sortItem.direction === "desc" ? "DESC" : "ASC" }}</span>
            </button>

            <button
              v-if="props.sorts.length > 1"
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
              v-if="props.sorts.length > 1"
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
              <X :size="14" />
            </button>
          </div>
        </template>

        <span v-else class="db-muted-text dw-empty-filter-hint">
          {{ dt("可点击表头排序按钮、右侧“列与排序”抽屉或在此添加多列排序") }}
        </span>

        <button
          type="button"
          class="dw-token-action-btn"
          data-testid="btn-add-sort-rule"
          @click="handleAddSort"
        >
          <Plus :size="14" />
          <span>{{ dt("添加排序") }}</span>
        </button>

        <button
          v-if="props.sorts.length > 0"
          type="button"
          class="table-row-action"
          @click="handleClearAllSorts"
        >
          {{ dt("清除排序") }}
        </button>
      </div>
    </div>

    <!-- Footer: Live SQL WHERE Preview + Clear / Apply Filter -->
    <div class="dw-filter-footer">
      <div class="dw-sql-preview-inline dw-mono" :title="filterPreviewText">
        <strong>WHERE:</strong>
        <span>{{ filterPreviewText || dt("无活动筛选条件") }}</span>
      </div>

      <div class="dw-toolbar-group">
        <button
          type="button"
          class="button db-toolbar-btn"
          data-testid="btn-reset-filter-sort"
          @click="emit('reset')"
        >
          <RotateCcw :size="14" />
          <span>{{ dt("清空") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn primary"
          data-testid="btn-apply-filter-sort"
          @click="emit('apply')"
        >
          <Check :size="14" />
          <span>{{ dt("应用筛选") }}</span>
        </button>
      </div>
    </div>
  </section>
</template>
