<script setup lang="ts">
import GitSyncBadge from "./GitSyncBadge.vue";
import { outgoingCommits, type GitTracking } from "../helpers/gitLog";
import { useGitMenu } from "../helpers/gitMenu";
import { Search, RefreshCw, Tag } from "lucide-vue-next";
import { computed, ref } from "vue";
import type { CommitGraphLayout, DesktopDevGitCommitItem } from "../helpers/gitReview";
import { buildCommitGraphLayout } from "../helpers/commitGraph";
import { formatRelativeOrShortTime, formatShortTime } from "../helpers/gitReview";

const props = defineProps<{
  commits: DesktopDevGitCommitItem[];
  tracking: (GitTracking & { headOid: string | null }) | null;
  loading: boolean;
  selectedCommitHash: string | null;
}>();

const emit = defineEmits<{
  refresh: [];
  "select-commit": [commit: DesktopDevGitCommitItem];
}>();

const query = ref("");
const outgoing = computed(() =>
  outgoingCommits(
    props.commits,
    props.tracking?.headOid === props.commits[0]?.hash ? props.tracking : null,
  ),
);
const graphLayout = computed<CommitGraphLayout>(() => buildCommitGraphLayout(props.commits));

const results = computed(() => {
  const term = query.value.trim().toLowerCase();
  return graphLayout.value.rows.filter(({ commit: c }) =>
    [c.subject, c.hash, c.authorName, c.authorEmail, ...c.refs]
      .join(" ")
      .toLowerCase()
      .includes(term),
  );
});
const graphColumnWidth = computed(() => {
  const maxLanes = Math.max(1, Math.min(8, graphLayout.value.maxLanes));
  return 20 + Math.max(0, maxLanes - 1) * graphLayout.value.laneWidth;
});
const menu = useGitMenu();
</script>

<template>
  <div class="dw-git-tab-panel" data-testid="git-tab-history">
    <div class="dw-git-subtoolbar">
      <Search :size="14" />
      <input
        type="search"
        v-model="query"
        class="dw-git-query"
        aria-label="搜索提交"
        placeholder="提交、作者、分支或哈希"
      />
      <span class="dw-muted dw-num">{{ results.length }}</span>
      <button
        type="button"
        class="hw-icon"
        aria-label="刷新提交历史"
        :disabled="loading"
        title="刷新最近 80 条提交拓扑图"
        data-testid="refresh-git-log-btn"
        @click="emit('refresh')"
      >
        <RefreshCw :size="14" :class="{ 'dw-spin': loading }" />
      </button>
    </div>

    <div v-if="loading && commits.length === 0" class="dw-pane-empty" role="status">
      正在构建 Git 提交历史拓扑图…
    </div>
    <div v-else-if="commits.length === 0" class="dw-pane-empty">
      当前分支暂无可展示的 Git 提交记录
    </div>
    <div v-else-if="!results.length" class="dw-pane-empty">没有匹配的提交</div>
    <div v-else class="dw-graph-scroll" role="list" aria-label="Git 提交历史拓扑列表">
      <button
        v-for="row in results"
        :key="row.commit.hash"
        type="button"
        role="listitem"
        class="dw-graph-row"
        @contextmenu="menu?.commit($event, row.commit, () => emit('select-commit', row.commit))"
        @keydown.shift.f10="
          menu?.commit($event, row.commit, () => emit('select-commit', row.commit))
        "
        :class="{ active: row.commit.hash === selectedCommitHash }"
        :title="`${row.commit.shortHash} · ${row.commit.subject}\n作者: ${row.commit.authorName} <${row.commit.authorEmail}>\n时间: ${formatShortTime(row.commit.committedAt)}`"
        :data-testid="`commit-graph-row-${row.commit.shortHash}`"
        @click="emit('select-commit', row.commit)"
      >
        <!-- SVG 分支合并拓扑轨道线（全部采用语义 CSS 变量着色） -->
        <div
          v-if="!query.trim()"
          class="dw-graph-rail"
          :style="{ width: `${Math.max(graphColumnWidth, row.svgWidth)}px` }"
          aria-hidden="true"
        >
          <svg
            class="dw-graph-svg"
            :width="Math.max(graphColumnWidth, row.svgWidth)"
            :height="row.svgHeight"
            :viewBox="`0 0 ${Math.max(graphColumnWidth, row.svgWidth)} ${row.svgHeight}`"
          >
            <path
              v-for="(seg, sIdx) in row.segments"
              :key="sIdx"
              :d="seg.d"
              fill="none"
              :stroke="seg.colorVar"
              stroke-width="1.85"
              stroke-linecap="round"
              stroke-linejoin="round"
            />
            <circle
              :cx="row.nodeCx"
              :cy="row.nodeCy"
              :r="row.nodeRadius"
              :fill="row.isMerge ? 'var(--surface)' : row.nodeColorVar"
              :stroke="row.nodeColorVar"
              :stroke-width="row.isMerge ? 2.1 : 1.5"
            />
          </svg>
        </div>

        <!-- 提交装饰引用、标题、短 SHA、作者与时间 -->
        <div class="dw-graph-content">
          <div class="dw-graph-primary-line">
            <GitSyncBadge
              v-if="tracking && outgoing.has(row.commit.hash)"
              :tracking="tracking"
              commit
            />
            <span
              v-for="badge in row.refBadges"
              :key="badge.raw"
              class="dw-tag dw-graph-ref-tag dw-mono"
              :data-tone="badge.tone"
            >
              <Tag v-if="badge.kind === 'tag'" :size="10" />
              <span>{{ badge.label }}</span>
            </span>
            <strong class="dw-graph-subject dw-truncate">{{ row.commit.subject }}</strong>
          </div>
          <div class="dw-graph-meta-line">
            <span class="dw-graph-hash dw-mono">{{ row.commit.shortHash }}</span>
            <span class="dw-graph-author dw-truncate">
              {{ row.commit.authorName }}
              <template v-if="row.commit.authorEmail">
                &lt;{{ row.commit.authorEmail }}&gt;</template
              >
            </span>
            <span class="dw-spacer" />
            <time class="dw-graph-time dw-num">
              {{ formatRelativeOrShortTime(row.commit.committedAt) }}
            </time>
          </div>
        </div>
      </button>
    </div>
  </div>
</template>
