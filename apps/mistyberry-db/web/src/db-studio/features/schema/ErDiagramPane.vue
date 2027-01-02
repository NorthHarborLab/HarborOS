<script setup lang="ts">
import {
  AlertTriangle,
  Loader2,
  Maximize2,
  RefreshCw,
  Search,
  X,
  ZoomIn,
  ZoomOut,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import type { SchemaApi } from "./schemaApi";
import { computeErDiagramLayout } from "./schemaHelpers";
import { st } from "./schemaLocale";
import type { ErDiagramData, ErEdgePath, ErNodeBox, SchemaTargetRef } from "./schemaTypes";

const props = defineProps<{
  target: SchemaTargetRef;
  targetLabel: string;
  schemaApi: SchemaApi;
}>();

const emit = defineEmits<{
  "design-table": [payload: { tableName: string; schema?: string | null }];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const loading = ref(false);
const loadError = ref<string | null>(null);

watch(loading, (busy) => emit("loading-change", busy), { immediate: true });
const filterKeyword = ref("");
const diagramData = ref<ErDiagramData>({
  tables: [],
  relations: [],
});

const scale = ref(1);
const panX = ref(16);
const panY = ref(16);
const panning = ref(false);
let activePointerId: number | null = null;
let dragStartX = 0;
let dragStartY = 0;
let originPanX = 0;
let originPanY = 0;

const hoveredNodeKey = ref<string | null>(null);
const hoveredEdgeId = ref<string | null>(null);

const filteredDiagramData = computed<ErDiagramData>(() => {
  const kw = filterKeyword.value.trim().toLowerCase();
  if (!kw) return diagramData.value;
  const matchedTables = diagramData.value.tables.filter(
    (tbl) =>
      tbl.name.toLowerCase().includes(kw) ||
      tbl.columns.some((c) => c.name.toLowerCase().includes(kw)),
  );
  const nameSet = new Set(matchedTables.map((tItem) => tItem.name.toLowerCase()));
  const matchedRelations = diagramData.value.relations.filter(
    (r) => nameSet.has(r.sourceTable.toLowerCase()) && nameSet.has(r.targetTable.toLowerCase()),
  );
  return {
    ...diagramData.value,
    tables: matchedTables,
    relations: matchedRelations,
  };
});

const layout = computed(() => computeErDiagramLayout(filteredDiagramData.value));

const highlightedSet = computed<{
  active: boolean;
  nodeKeys: Set<string>;
  edgeIds: Set<string>;
}>(() => {
  const nodeKeys = new Set<string>();
  const edgeIds = new Set<string>();

  if (hoveredEdgeId.value) {
    const edge = layout.value.edges.find((e) => e.id === hoveredEdgeId.value);
    if (edge) {
      edgeIds.add(edge.id);
      nodeKeys.add(edge.sourceKey);
      nodeKeys.add(edge.targetKey);
      return { active: true, nodeKeys, edgeIds };
    }
  }

  if (hoveredNodeKey.value) {
    nodeKeys.add(hoveredNodeKey.value);
    for (const edge of layout.value.edges) {
      if (edge.sourceKey === hoveredNodeKey.value || edge.targetKey === hoveredNodeKey.value) {
        edgeIds.add(edge.id);
        nodeKeys.add(edge.sourceKey);
        nodeKeys.add(edge.targetKey);
      }
    }
    return { active: true, nodeKeys, edgeIds };
  }

  return { active: false, nodeKeys, edgeIds };
});

function isNodeHighlighted(node: ErNodeBox): boolean {
  return highlightedSet.value.active && highlightedSet.value.nodeKeys.has(node.key);
}

function isNodeDimmed(node: ErNodeBox): boolean {
  return highlightedSet.value.active && !highlightedSet.value.nodeKeys.has(node.key);
}

function isEdgeHighlighted(edge: ErEdgePath): boolean {
  return highlightedSet.value.active && highlightedSet.value.edgeIds.has(edge.id);
}

function isEdgeDimmed(edge: ErEdgePath): boolean {
  return highlightedSet.value.active && !highlightedSet.value.edgeIds.has(edge.id);
}

function adjustZoom(delta: number): void {
  const next = Math.max(0.25, Math.min(2.4, Number((scale.value + delta).toFixed(2))));
  scale.value = next;
}

function handleWheel(ev: WheelEvent): void {
  const delta = ev.deltaY < 0 ? 0.1 : -0.1;
  adjustZoom(delta);
}

function resetViewport(): void {
  scale.value = 1;
  panX.value = 16;
  panY.value = 16;
}

function beginPan(ev: PointerEvent): void {
  if (ev.button !== 0) return;
  activePointerId = ev.pointerId;
  panning.value = true;
  dragStartX = ev.clientX;
  dragStartY = ev.clientY;
  originPanX = panX.value;
  originPanY = panY.value;
  (ev.currentTarget as HTMLElement).setPointerCapture(ev.pointerId);
}

function movePan(ev: PointerEvent): void {
  if (activePointerId !== ev.pointerId || !panning.value) return;
  panX.value = originPanX + (ev.clientX - dragStartX);
  panY.value = originPanY + (ev.clientY - dragStartY);
}

function endPan(ev: PointerEvent): void {
  if (activePointerId !== ev.pointerId) return;
  const el = ev.currentTarget as HTMLElement;
  if (el.hasPointerCapture(ev.pointerId)) {
    el.releasePointerCapture(ev.pointerId);
  }
  activePointerId = null;
  panning.value = false;
}

async function loadErDiagram(): Promise<void> {
  if (loading.value) return;
  loading.value = true;
  loadError.value = null;
  try {
    diagramData.value = await props.schemaApi.fetchErDiagram(props.target);
    resetViewport();
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载逆向ER图失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

onMounted(() => {
  void loadErDiagram();
});

onBeforeUnmount(() => {
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="er-diagram-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <form role="search" class="db-composite-search" style="width: 220px" @submit.prevent>
          <Search :size="14" class="db-search-icon" />
          <input
            v-model="filterKeyword"
            type="search"
            class="db-composite-input"
            :placeholder="st('过滤表名或字段名')"
            :aria-label="st('过滤表名或字段名')"
          />
          <button
            v-if="filterKeyword"
            type="button"
            class="db-mini-icon-btn"
            :aria-label="t('清除过滤')"
            @click="filterKeyword = ''"
          >
            <X :size="14" />
          </button>
        </form>

        <span class="db-stat-chip db-tabular">
          {{ layout.nodes.length }} {{ st("张表") }} · {{ layout.edges.length }}
          {{ st("条外键关系") }}
        </span>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="db-icon-btn"
          :aria-label="st('缩小画布')"
          @click="adjustZoom(-0.15)"
        >
          <ZoomOut :size="14" />
        </button>
        <span class="db-stat-chip db-tabular">{{ Math.round(scale * 100) }}%</span>
        <button
          type="button"
          class="db-icon-btn"
          :aria-label="st('放大画布')"
          @click="adjustZoom(0.15)"
        >
          <ZoomIn :size="14" />
        </button>
        <button
          type="button"
          class="button db-toolbar-btn"
          :aria-label="st('适应画布重置视图')"
          @click="resetViewport"
        >
          <Maximize2 :size="14" />
          <span>{{ st("适应画布重置视图") }}</span>
        </button>
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          @click="loadErDiagram"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ st("重新生成布局") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-designer-body">
      <div
        v-if="loading"
        class="ns-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
      >
        <Loader2 :size="16" class="db-spin" />
        <span>{{ st("正在加载逆向 ER 关系图…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载逆向ER图失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadErDiagram">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <div v-else-if="layout.nodes.length === 0" class="db-pane-placeholder">
        {{ st("当前数据库或模式暂无可展示的表对象") }}
      </div>

      <div
        v-else
        class="ns-er-stage"
        :class="{ 'is-panning': panning }"
        @wheel.prevent="handleWheel"
        @pointerdown="beginPan"
        @pointermove="movePan"
        @pointerup="endPan"
        @pointercancel="endPan"
      >
        <svg class="ns-er-svg" :aria-label="st('逆向ER关系图工作台')">
          <defs>
            <marker
              id="ns-er-arrow"
              viewBox="0 0 10 10"
              refX="9"
              refY="5"
              markerWidth="6"
              markerHeight="6"
              orient="auto-start-reverse"
            >
              <path d="M 0 1 L 10 5 L 0 9 z" fill="var(--border-strong)" />
            </marker>
            <marker
              id="ns-er-arrow-active"
              viewBox="0 0 10 10"
              refX="9"
              refY="5"
              markerWidth="6"
              markerHeight="6"
              orient="auto-start-reverse"
            >
              <path d="M 0 1 L 10 5 L 0 9 z" fill="var(--accent)" />
            </marker>
          </defs>

          <g :transform="`translate(${panX}, ${panY}) scale(${scale})`">
            <!-- 外键关系贝塞尔曲线 -->
            <g v-for="edge in layout.edges" :key="edge.id">
              <path
                :d="edge.pathD"
                class="ns-er-edge"
                :class="{
                  'is-highlighted': isEdgeHighlighted(edge),
                  'is-dimmed': isEdgeDimmed(edge),
                }"
                :marker-end="
                  isEdgeHighlighted(edge) ? 'url(#ns-er-arrow-active)' : 'url(#ns-er-arrow)'
                "
                @pointerenter="hoveredEdgeId = edge.id"
                @pointerleave="hoveredEdgeId = null"
              >
                <title>
                  {{ edge.relation.constraintName }}: {{ edge.relation.sourceTable }}({{
                    edge.relation.sourceColumns.join(", ")
                  }}) → {{ edge.relation.targetTable }}({{
                    edge.relation.targetColumns.join(", ")
                  }})
                </title>
              </path>
            </g>

            <!-- 表实体卡片节点 -->
            <g
              v-for="node in layout.nodes"
              :key="node.key"
              class="ns-er-node"
              :class="{
                'is-highlighted': isNodeHighlighted(node),
                'is-dimmed': isNodeDimmed(node),
              }"
              :transform="`translate(${node.x}, ${node.y})`"
              @pointerenter="hoveredNodeKey = node.key"
              @pointerleave="hoveredNodeKey = null"
              @dblclick.stop="
                emit('design-table', {
                  tableName: node.table.name,
                  schema: node.table.schema ?? target.schema ?? null,
                })
              "
            >
              <rect
                x="0"
                y="0"
                :width="node.width"
                :height="node.height"
                rx="6"
                ry="6"
                class="ns-er-node-rect"
              />
              <rect
                x="1"
                y="1"
                :width="node.width - 2"
                height="32"
                rx="5"
                ry="5"
                class="ns-er-node-header"
              />
              <line
                x1="0"
                y1="34"
                :x2="node.width"
                y2="34"
                stroke="var(--border)"
                stroke-width="1"
              />

              <text x="10" y="21" class="ns-er-title-text">
                {{
                  node.table.name.length > 21 ? `${node.table.name.slice(0, 20)}…` : node.table.name
                }}
              </text>

              <text
                :x="node.width - 10"
                y="21"
                text-anchor="end"
                class="ns-er-action-text"
                @pointerdown.stop
                @click.stop="
                  emit('design-table', {
                    tableName: node.table.name,
                    schema: node.table.schema ?? target.schema ?? null,
                  })
                "
              >
                {{ st("设计表") }}
              </text>

              <!-- 字段行 -->
              <g
                v-for="(col, colIdx) in node.table.columns.slice(0, 18)"
                :key="col.name"
                :transform="`translate(0, ${34 + colIdx * 24})`"
              >
                <text v-if="col.isPrimaryKey" x="8" y="16" class="ns-er-badge-pk">PK</text>
                <text v-else-if="col.isForeignKey" x="8" y="16" class="ns-er-badge-fk">FK</text>

                <text x="32" y="16" class="ns-er-col-name">
                  {{ col.name.length > 17 ? `${col.name.slice(0, 16)}…` : col.name }}
                </text>

                <text :x="node.width - 8" y="16" text-anchor="end" class="ns-er-col-type">
                  {{ col.dataType.length > 12 ? `${col.dataType.slice(0, 11)}…` : col.dataType }}
                </text>
              </g>

              <text
                v-if="node.table.columns.length > 18"
                x="12"
                :y="34 + 18 * 24 + 16"
                class="ns-er-col-type"
              >
                +{{ node.table.columns.length - 18 }} …
              </text>
            </g>
          </g>
        </svg>
      </div>
    </div>
  </section>
</template>
