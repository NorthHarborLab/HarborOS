<script setup lang="ts">
import { AlertTriangle, ChevronDown, ChevronRight, Code2, GitBranch } from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import { dt } from "./dataLocale";
import type { ExplainPlanNode, ExplainPlanResult } from "./dataTypes";

const props = defineProps<{
  plan: ExplainPlanResult | null;
}>();

interface FlattenedExplainRow {
  node: ExplainPlanNode;
  depth: number;
  hasChildren: boolean;
  costRatio: number;
}

const viewMode = ref<"tree" | "raw">("tree");
const collapsedIds = reactive<Record<string, boolean>>({});

watch(
  () => props.plan,
  () => {
    for (const key of Object.keys(collapsedIds)) {
      delete collapsedIds[key];
    }
    viewMode.value = "tree";
  },
);

const maxCostOrTime = computed<number>(() => {
  if (!props.plan) return 1;
  let maxVal = props.plan.totalCost ?? 0;

  const walk = (nodes: readonly ExplainPlanNode[]) => {
    for (const n of nodes) {
      const candidate = n.actualTimeMs ?? n.totalCost ?? n.planRows ?? 0;
      if (candidate > maxVal) maxVal = candidate;
      walk(n.children);
    }
  };
  walk(props.plan.nodes);
  return maxVal > 0 ? maxVal : 1;
});

const flattenedRows = computed<FlattenedExplainRow[]>(() => {
  if (!props.plan) return [];
  const rows: FlattenedExplainRow[] = [];
  const denom = maxCostOrTime.value;

  const walk = (nodes: readonly ExplainPlanNode[], depth: number) => {
    for (const node of nodes) {
      const metric = node.actualTimeMs ?? node.totalCost ?? node.planRows ?? 0;
      const ratio = Math.max(0, Math.min(1, metric / denom));
      const hasChildren = node.children.length > 0;
      rows.push({
        node,
        depth,
        hasChildren,
        costRatio: ratio,
      });
      if (hasChildren && !collapsedIds[node.id]) {
        walk(node.children, depth + 1);
      }
    }
  };

  walk(props.plan.nodes, 0);
  return rows;
});

function toggleNode(id: string): void {
  collapsedIds[id] = !collapsedIds[id];
}

function expandAll(): void {
  for (const key of Object.keys(collapsedIds)) {
    delete collapsedIds[key];
  }
}

function collapseAll(): void {
  if (!props.plan) return;
  const mark = (nodes: readonly ExplainPlanNode[]) => {
    for (const n of nodes) {
      if (n.children.length > 0) {
        collapsedIds[n.id] = true;
        mark(n.children);
      }
    }
  };
  mark(props.plan.nodes);
}

function formatNum(val: number | null | undefined, digits = 2): string {
  if (val === null || val === undefined || !Number.isFinite(val)) return "—";
  return Number.isInteger(val) ? String(val) : val.toFixed(digits);
}
</script>

<template>
  <section class="dw-explain-root" data-testid="explain-plan-view">
    <template v-if="props.plan">
      <div class="dw-explain-bar">
        <div class="dw-toolbar-group">
          <span class="db-pill" data-tone="info">
            {{ String(props.plan.engine).toUpperCase() }} EXPLAIN
          </span>
          <span class="db-stat-chip dw-tabular">
            {{ dt("耗时") }} {{ props.plan.durationMs }} ms
          </span>

          <span
            v-if="props.plan.hasFullScanWarning"
            class="db-pill"
            data-tone="warning"
            :title="dt('建议检查高频过滤列与连接键是否已建立合适索引。')"
            data-testid="explain-fullscan-warning"
          >
            <AlertTriangle :size="14" />
            <span>{{ dt("检测到全表扫描操作") }}</span>
          </span>
        </div>

        <div class="dw-toolbar-group">
          <template v-if="viewMode === 'tree'">
            <button type="button" class="button db-toolbar-btn" @click="expandAll">
              <span>{{ dt("展开全部节点") }}</span>
            </button>
            <button type="button" class="button db-toolbar-btn" @click="collapseAll">
              <span>{{ dt("折叠全部节点") }}</span>
            </button>
          </template>

          <div class="db-segmented">
            <button
              type="button"
              class="db-segment-btn"
              :class="{ 'is-active': viewMode === 'tree' }"
              @click="viewMode = 'tree'"
            >
              <GitBranch :size="14" />
              <span>{{ dt("树状可视化视图") }}</span>
            </button>
            <button
              type="button"
              class="db-segment-btn"
              :class="{ 'is-active': viewMode === 'raw' }"
              @click="viewMode = 'raw'"
            >
              <Code2 :size="14" />
              <span>{{ dt("查看原始计划文本") }}</span>
            </button>
          </div>
        </div>
      </div>

      <div v-if="viewMode === 'tree'" class="dw-explain-table-wrap">
        <table v-if="flattenedRows.length > 0" class="dw-data-table dw-tabular">
          <thead>
            <tr>
              <th>{{ dt("节点算子") }}</th>
              <th>{{ dt("访问对象与索引") }}</th>
              <th>{{ dt("成本占比") }}</th>
              <th>{{ dt("预估行数") }}</th>
              <th>{{ dt("实际行数") }}</th>
              <th>{{ dt("实际耗时") }}</th>
              <th>{{ dt("过滤与附加信息") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in flattenedRows"
              :key="row.node.id"
              class="dw-explain-row"
              :class="{ 'is-full-scan': row.node.isFullTableScan }"
              data-testid="explain-plan-node-row"
            >
              <td>
                <div
                  class="dw-toolbar-group"
                  :style="{ paddingLeft: `${row.depth * 18}px`, flexWrap: 'nowrap' }"
                >
                  <button
                    v-if="row.hasChildren"
                    type="button"
                    class="db-mini-icon-btn"
                    :aria-label="
                      collapsedIds[row.node.id] ? dt('展开全部节点') : dt('折叠全部节点')
                    "
                    @click="toggleNode(row.node.id)"
                  >
                    <ChevronRight v-if="collapsedIds[row.node.id]" :size="14" />
                    <ChevronDown v-else :size="14" />
                  </button>
                  <span v-else style="display: inline-block; width: 24px; flex: none" />

                  <strong class="dw-mono">{{ row.node.operation }}</strong>

                  <span v-if="row.node.isFullTableScan" class="db-pill" data-tone="danger">
                    <AlertTriangle :size="14" />
                    <span>{{ dt("全表扫描告警") }}</span>
                  </span>
                </div>
              </td>

              <td class="dw-mono">
                <span v-if="row.node.objectName">{{ row.node.objectName }}</span>
                <span v-if="row.node.accessType" class="db-muted-text">
                  ({{ row.node.accessType }})
                </span>
                <span v-if="!row.node.objectName && !row.node.accessType" class="db-muted-text">
                  —
                </span>
              </td>

              <td>
                <div class="dw-cost-bar-wrap">
                  <div class="dw-cost-track">
                    <div
                      class="dw-cost-fill"
                      :class="{ 'is-full-scan': row.node.isFullTableScan }"
                      :style="{ width: `${Math.round(row.costRatio * 100)}%` }"
                    />
                  </div>
                  <span class="dw-mono">
                    {{
                      row.node.totalCost !== null
                        ? formatNum(row.node.totalCost, 2)
                        : `${Math.round(row.costRatio * 100)}%`
                    }}
                  </span>
                </div>
              </td>

              <td class="dw-mono">{{ formatNum(row.node.planRows, 0) }}</td>
              <td class="dw-mono">{{ formatNum(row.node.actualRows, 0) }}</td>
              <td class="dw-mono">
                {{
                  row.node.actualTimeMs !== null ? `${formatNum(row.node.actualTimeMs, 2)} ms` : "—"
                }}
              </td>

              <td class="dw-mono">
                <span v-if="row.node.warning" class="db-pill" data-tone="warning">
                  {{ row.node.warning }}
                </span>
                <span v-if="row.node.filter">{{ row.node.filter }}</span>
                <span v-else-if="row.node.extra" class="db-muted-text">{{ row.node.extra }}</span>
                <span v-else-if="!row.node.warning" class="db-muted-text">—</span>
              </td>
            </tr>
          </tbody>
        </table>

        <div v-else class="db-pane-placeholder">
          {{ dt("暂无执行计划节点") }}
        </div>
      </div>

      <pre v-else class="db-ddl-pre dw-mono">{{
        props.plan.rawPlan || JSON.stringify(props.plan.nodes, null, 2)
      }}</pre>
    </template>

    <div v-else class="db-pane-placeholder">
      {{ dt("暂无执行计划节点") }}
    </div>
  </section>
</template>
