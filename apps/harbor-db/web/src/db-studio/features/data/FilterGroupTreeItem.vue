<script setup lang="ts">
import { Brackets, ChevronDown, Plus, Search, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { resolveSemanticTypeBadge } from "./cellCodecAndMagic";
import { dt } from "./dataLocale";
import type {
  FilterConditionNode,
  FilterGroupNode,
  FilterOperatorCode,
  RichTableColumnMeta,
} from "./dataTypes";
import {
  FILTER_OPERATOR_GROUPS,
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
  "quick-apply": [];
  change: [];
}>();

const vTokenFocus = {
  mounted(el: HTMLElement) {
    el.focus({ preventScroll: true });
    if (el instanceof HTMLInputElement) {
      el.select();
    }
  },
};

const activePopover = ref<{ condId: string; kind: "column" | "operator" } | null>(null);
const columnSearchQuery = ref("");
const editingValueCondId = ref<string | null>(null);
const listDraftByCondId = reactive<Record<string, string>>({});

const filteredColumns = computed<readonly RichTableColumnMeta[]>(() => {
  const kw = columnSearchQuery.value.trim().toLowerCase();
  if (!kw) return props.columns;
  return props.columns.filter(
    (col) =>
      col.name.toLowerCase().includes(kw) ||
      col.dataType.toLowerCase().includes(kw) ||
      (col.comment ?? "").toLowerCase().includes(kw),
  );
});

function closePopovers(): void {
  activePopover.value = null;
  columnSearchQuery.value = "";
}

function toggleColumnPopover(condId: string): void {
  if (activePopover.value?.condId === condId && activePopover.value.kind === "column") {
    closePopovers();
    return;
  }
  columnSearchQuery.value = "";
  activePopover.value = { condId, kind: "column" };
}

function toggleOperatorPopover(condId: string): void {
  if (activePopover.value?.condId === condId && activePopover.value.kind === "operator") {
    closePopovers();
    return;
  }
  activePopover.value = { condId, kind: "operator" };
}

function selectColumn(cond: FilterConditionNode, colName: string): void {
  cond.column = colName;
  closePopovers();
  emit("change");
}

function selectOperator(cond: FilterConditionNode, code: FilterOperatorCode): void {
  cond.operator = code;
  const meta = getFilterOperatorMeta(code);
  if (meta.inputMode === "none") {
    cond.value = "";
    cond.secondValue = "";
    cond.values = [];
    editingValueCondId.value = null;
  } else if (meta.inputMode === "list" && cond.values.length === 0 && cond.value.trim()) {
    cond.values = parseCommaSeparatedListValues(cond.value);
    cond.value = "";
    editingValueCondId.value = null;
  } else if (meta.inputMode === "single" && !cond.value) {
    editingValueCondId.value = cond.id;
  }
  closePopovers();
  emit("change");
}

function openSingleValueInput(cond: FilterConditionNode): void {
  closePopovers();
  editingValueCondId.value = cond.id;
}

function confirmSingleValueInput(triggerApply = false): void {
  editingValueCondId.value = null;
  emit("change");
  if (triggerApply) {
    emit("quick-apply");
  }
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

function findColumnMeta(colName: string): RichTableColumnMeta | undefined {
  return props.columns.find((c) => c.name === colName);
}

function handleDocumentPointerDown(event: MouseEvent): void {
  if (!activePopover.value) return;
  const target = event.target as HTMLElement | null;
  if (target?.closest(".dw-token-anchor")) return;
  closePopovers();
}

function handleDocumentKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape" && activePopover.value) {
    closePopovers();
  }
}

onMounted(() => {
  if (typeof document !== "undefined") {
    document.addEventListener("mousedown", handleDocumentPointerDown);
    document.addEventListener("keydown", handleDocumentKeydown);
  }
});

onBeforeUnmount(() => {
  if (typeof document !== "undefined") {
    document.removeEventListener("mousedown", handleDocumentPointerDown);
    document.removeEventListener("keydown", handleDocumentKeydown);
  }
});
</script>

<template>
  <div
    class="dw-filter-group"
    :class="{
      'is-root': props.isRoot,
      'is-or': props.group.logic === 'OR',
      'is-disabled': !props.group.enabled,
    }"
    :data-testid="props.isRoot ? 'filter-root-group' : 'filter-sub-group'"
  >
    <!-- Subgroup Bracket Header (or Empty Root Starter Bar) -->
    <div v-if="!props.isRoot || props.group.children.length === 0" class="dw-filter-group-head">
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

        <span v-if="props.group.children.length === 0" class="db-muted-text dw-empty-filter-hint">
          {{ dt("暂无筛选条件，点击“+ 添加条件”构建过滤规则") }}
        </span>

        <button
          type="button"
          class="dw-token-action-btn"
          data-testid="btn-filter-add-condition"
          @click="emit('add-condition', props.group.id)"
        >
          <Plus :size="14" />
          <span>{{ dt("添加条件") }}</span>
        </button>

        <button
          type="button"
          class="dw-token-action-btn"
          data-testid="btn-filter-add-subgroup"
          @click="emit('add-subgroup', props.group.id)"
        >
          <Brackets :size="14" />
          <span>{{ dt("()+ 添加括号组") }}</span>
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
        <X :size="14" />
      </button>
    </div>

    <!-- Navicat 18 Compact Token-Pill Condition Rows -->
    <div v-if="props.group.children.length > 0" class="dw-filter-children">
      <template v-for="(node, childIdx) in props.group.children" :key="node.id">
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
          @quick-apply="emit('quick-apply')"
          @change="emit('change')"
        />

        <div
          v-else
          class="dw-filter-row dw-navicat-token-row"
          :class="{ 'is-disabled': !node.enabled }"
          data-testid="filter-condition-row"
        >
          <!-- 1. Enable Checkbox -->
          <input
            v-model="node.enabled"
            type="checkbox"
            class="square-switch-input"
            :aria-label="dt('启用或停用此条件')"
            @change="emit('change')"
          />

          <!-- 2. Clickable AND / OR Logic Pill -->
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

          <!-- 3. Column Token Pill with Searchable Type + Comment Popover -->
          <div class="dw-token-anchor">
            <button
              type="button"
              class="dw-token-pill is-column dw-mono"
              :class="{
                'is-empty': !node.column,
                'is-open': activePopover?.condId === node.id && activePopover?.kind === 'column',
              }"
              :aria-label="dt('选择字段')"
              :title="findColumnMeta(node.column)?.comment || node.column || dt('选择字段')"
              data-testid="filter-token-column"
              @click.stop="toggleColumnPopover(node.id)"
            >
              <span v-if="node.column && findColumnMeta(node.column)" class="dw-type-symbol">
                {{ resolveSemanticTypeBadge(findColumnMeta(node.column)!.dataType).symbol }}
              </span>
              <span class="dw-token-text">
                {{ node.column || dt("选择字段") }}
              </span>
              <ChevronDown :size="14" class="db-muted-icon" />
            </button>

            <div
              v-if="activePopover?.condId === node.id && activePopover?.kind === 'column'"
              class="dw-token-popover is-column-menu"
              @click.stop
            >
              <div class="db-composite-search">
                <Search :size="14" class="db-search-icon" />
                <input
                  v-token-focus
                  v-model="columnSearchQuery"
                  type="text"
                  class="db-composite-input"
                  :placeholder="dt('搜索字段名、类型或注释…')"
                  :aria-label="dt('搜索字段名、类型或注释…')"
                />
              </div>

              <div class="dw-token-menu-scroll">
                <button
                  v-for="col in filteredColumns"
                  :key="col.name"
                  type="button"
                  class="dw-col-option-item"
                  :class="{ 'is-active': node.column === col.name }"
                  @click="selectColumn(node, col.name)"
                >
                  <div class="dw-col-option-main">
                    <span class="dw-type-symbol">
                      {{ resolveSemanticTypeBadge(col.dataType).symbol }}
                    </span>
                    <span class="dw-col-option-name dw-mono">{{ col.name }}</span>
                    <span class="dw-col-option-type dw-mono">{{ col.dataType }}</span>
                  </div>
                  <span v-if="col.comment" class="dw-col-option-comment">
                    {{ col.comment }}
                  </span>
                </button>

                <div v-if="filteredColumns.length === 0" class="db-muted-text dw-token-empty">
                  {{ dt("未找到匹配的字段") }}
                </div>
              </div>
            </div>
          </div>

          <!-- 4. Operator Token Pill with Grouped 22-Operator Popover -->
          <div class="dw-token-anchor">
            <button
              type="button"
              class="dw-token-pill is-operator"
              :class="{
                'is-open': activePopover?.condId === node.id && activePopover?.kind === 'operator',
              }"
              :aria-label="dt('选择运算符')"
              data-testid="filter-token-operator"
              @click.stop="toggleOperatorPopover(node.id)"
            >
              <span>{{ getLocalizedOperatorLabel(getFilterOperatorMeta(node.operator)) }}</span>
              <ChevronDown :size="14" class="db-muted-icon" />
            </button>

            <div
              v-if="activePopover?.condId === node.id && activePopover?.kind === 'operator'"
              class="dw-token-popover is-operator-menu"
              @click.stop
            >
              <div class="dw-token-menu-scroll">
                <div v-for="grp in FILTER_OPERATOR_GROUPS" :key="grp.id" class="dw-op-group">
                  <div class="dw-op-group-title">{{ dt(grp.zhTitle, grp.enTitle) }}</div>
                  <button
                    v-for="op in grp.operators"
                    :key="op.code"
                    type="button"
                    class="dw-menu-item"
                    :class="{ 'is-active': node.operator === op.code }"
                    @click="selectOperator(node, op.code)"
                  >
                    <span>{{ dt(op.zhLabel, op.enLabel) }}</span>
                    <span class="dw-op-symbol dw-mono">{{ op.symbol }}</span>
                  </button>
                </div>
              </div>
            </div>
          </div>

          <!-- 5. Dynamic Value Token Pill / Input (Hidden automatically when inputMode === 'none') -->
          <template v-if="getFilterOperatorMeta(node.operator).inputMode === 'single'">
            <input
              v-if="editingValueCondId === node.id"
              v-token-focus
              v-model="node.value"
              type="text"
              class="dw-token-inline-input dw-mono"
              :placeholder="dt('输入筛选值（回车确认）…')"
              :aria-label="dt('输入筛选值…')"
              data-testid="filter-value-inline-input"
              @input="emit('change')"
              @keydown.enter.prevent="confirmSingleValueInput($event.ctrlKey || $event.metaKey)"
              @keydown.esc.prevent="editingValueCondId = null"
              @blur="confirmSingleValueInput(false)"
            />
            <button
              v-else
              type="button"
              class="dw-token-pill is-value dw-mono"
              :class="{ 'is-placeholder': node.value.length === 0 }"
              :title="dt('点击输入筛选值')"
              :aria-label="dt('点击输入筛选值')"
              data-testid="filter-token-value"
              @click="openSingleValueInput(node)"
            >
              <span>{{ node.value.length > 0 ? node.value : "<?>" }}</span>
            </button>
          </template>

          <!-- Range: Two Side-by-Side Value Boxes -->
          <template v-else-if="getFilterOperatorMeta(node.operator).inputMode === 'range'">
            <input
              v-model="node.value"
              type="text"
              class="dw-token-inline-input is-range dw-mono"
              :placeholder="`<?> ${dt('起始值')}`"
              :aria-label="dt('起始值')"
              @input="emit('change')"
              @keydown.enter.prevent="emit('quick-apply')"
            />
            <span class="db-muted-text">{{ dt("与") }}</span>
            <input
              v-model="node.secondValue"
              type="text"
              class="dw-token-inline-input is-range dw-mono"
              :placeholder="`<?> ${dt('结束值')}`"
              :aria-label="dt('结束值')"
              @input="emit('change')"
              @keydown.enter.prevent="emit('quick-apply')"
            />
          </template>

          <!-- List: Multi-Value Chips / Comma Input -->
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
              :placeholder="
                node.values.length === 0
                  ? `<?> ${dt('输入列表项（回车或逗号添加）…')}`
                  : dt('输入列表项（回车或逗号添加）…')
              "
              :aria-label="dt('输入列表项（回车或逗号添加）…')"
              @keydown="handleListInputKeydown($event, node)"
              @blur="commitListDraftItem(node)"
            />
          </div>

          <!-- 6. Inline Trailing Actions: [+ 添加条件] [()+ 添加括号组] [× 删除] -->
          <div class="dw-token-row-actions">
            <button
              v-if="childIdx === props.group.children.length - 1"
              type="button"
              class="dw-token-action-btn"
              :title="dt('添加条件')"
              data-testid="btn-filter-add-condition"
              @click="emit('add-condition', props.group.id)"
            >
              <Plus :size="14" />
              <span>{{ dt("添加条件") }}</span>
            </button>

            <button
              v-if="childIdx === props.group.children.length - 1"
              type="button"
              class="dw-token-action-btn"
              :title="dt('()+ 添加括号组')"
              data-testid="btn-filter-add-subgroup"
              @click="emit('add-subgroup', props.group.id)"
            >
              <Brackets :size="14" />
              <span>{{ dt("()+ 添加括号组") }}</span>
            </button>

            <button
              type="button"
              class="db-mini-icon-btn is-danger"
              :aria-label="dt('删除条件')"
              :title="dt('删除条件')"
              data-testid="btn-filter-remove-condition"
              @click="emit('remove-node', node.id)"
            >
              <X :size="14" />
            </button>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
