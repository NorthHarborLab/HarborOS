<script setup lang="ts">
import { createTranslator, desktopLocale } from "@harbor/desktop-sdk";
import type {
  DesktopBucketSummary,
  DesktopLocalFileIndexStatus,
  DesktopLocalFileTreeNode,
} from "@harbor/desktop-sdk";
import { Cloud, Database, FolderOpen, SlidersHorizontal } from "lucide-vue-next";
import { libraryLocation, type Library } from "./libraries";
import { bucketAccessBadge, formatBucketPath, parseBucketPath } from "./bucketSource";
import { formatBytes } from "./format";
import LocalFileTreeBranch from "./LocalFileTreeBranch.vue";

const props = defineProps<{
  width: number;
  libraries: Library[];
  treeRoots: DesktopLocalFileTreeNode[];
  treeChildren: Record<string, DesktopLocalFileTreeNode[]>;
  expanded: Set<string>;
  loadingPaths: Set<string>;
  activePath: string;
  mountsViewActive?: boolean;
  sudoMode: boolean;
  indexStatus?: DesktopLocalFileIndexStatus;
  canUseBuckets?: boolean;
  mountedBuckets?: DesktopBucketSummary[];
}>();

const emit = defineEmits<{
  navigate: [path: string];
  toggleTree: [node: DesktopLocalFileTreeNode];
  openIndex: [];
  manageBuckets: [];
}>();

const t = createTranslator({
  libraries: { "zh-CN": "库", "en-US": "Libraries" },
  sidebar: { "zh-CN": "库与目录树", "en-US": "Libraries and folder tree" },
});

function isBucketActive(bucketKey: string): boolean {
  if (props.mountsViewActive) return false;
  return parseBucketPath(props.activePath)?.bucketKey === bucketKey;
}
</script>

<template>
  <aside class="lf-sidebar" :style="{ width: `${width}px` }" :aria-label="t('sidebar')">
    <div
      v-if="libraries.length"
      class="lf-nav-group lf-libraries"
      data-testid="local-file-libraries"
    >
      <div class="lf-nav-heading">{{ t("libraries") }}</div>
      <button
        v-for="library in libraries"
        :key="library.key"
        type="button"
        class="lf-nav-item"
        :class="{ active: !mountsViewActive && activePath === libraryLocation(library.key) }"
        :aria-current="
          !mountsViewActive && activePath === libraryLocation(library.key) ? 'page' : undefined
        "
        :data-testid="'local-file-library-' + library.key"
        @click="emit('navigate', libraryLocation(library.key))"
      >
        <FolderOpen :size="16" />
        <span :title="library.name">{{ library.name }}</span>
      </button>
    </div>

    <template v-if="canUseBuckets">
      <div v-if="libraries.length" class="lf-sidebar-divider" role="separator" aria-hidden="true" />
      <div class="lf-nav-group lf-buckets-section" data-testid="local-file-buckets-section">
        <div class="lf-nav-heading lf-nav-heading-row">
          <span>云存储（逻辑桶）</span>
          <button
            type="button"
            class="lf-nav-heading-action"
            aria-label="管理挂载的逻辑桶"
            data-testid="local-file-manage-buckets"
            @click="emit('manageBuckets')"
          >
            <SlidersHorizontal :size="12" />
            <span>挂载</span>
          </button>
        </div>
        <template v-if="mountedBuckets && mountedBuckets.length">
          <button
            v-for="bucket in mountedBuckets"
            :key="bucket.key"
            type="button"
            class="lf-nav-item lf-bucket-nav-item"
            :class="{ active: isBucketActive(bucket.key) }"
            :aria-description="`bucket://${bucket.key} · ${bucketAccessBadge(bucket)}`"
            :data-testid="`local-file-bucket-nav-${bucket.key}`"
            @click="emit('navigate', formatBucketPath(bucket.key))"
          >
            <Cloud :size="16" />
            <span class="lf-bucket-nav-name" :title="bucket.name">{{ bucket.name }}</span>
            <span v-if="bucket.writeOnlyDropBox || !bucket.canWrite" class="lf-bucket-nav-tag">
              {{ bucketAccessBadge(bucket) }}
            </span>
          </button>
        </template>
        <button
          v-else
          type="button"
          class="lf-nav-item lf-bucket-empty-btn"
          @click="emit('manageBuckets')"
        >
          <Cloud :size="15" />
          <span>挂载逻辑桶…</span>
        </button>
      </div>
    </template>

    <div
      v-if="libraries.length || canUseBuckets"
      class="lf-sidebar-divider"
      role="separator"
      aria-hidden="true"
    />

    <div class="lf-tree-section" data-testid="local-file-tree-section">
      <div class="lf-nav-heading">目录树</div>
      <div class="lf-tree-scroll" data-testid="local-file-tree-scroll">
        <LocalFileTreeBranch
          v-if="treeRoots.length"
          :nodes="treeRoots"
          :children-map="treeChildren"
          :expanded="expanded"
          :loading-paths="loadingPaths"
          :active-path="mountsViewActive ? '' : activePath"
          :depth="0"
          @toggle="emit('toggleTree', $event)"
          @select="emit('navigate', $event)"
        />
        <div v-else class="lf-tree-empty">暂无可展开目录</div>
      </div>
    </div>

    <button
      type="button"
      class="lf-index-card"
      data-testid="local-file-index-card"
      @click="emit('openIndex')"
    >
      <div class="lf-index-card-head">
        <Database :size="14" />
        <span>{{ sudoMode ? "系统全局索引 (Sudo)" : "个人主目录索引" }}</span>
      </div>
      <div class="lf-index-card-sub">
        <template v-if="indexStatus">
          <span v-if="!sudoMode" class="lf-mono">~/.harbor</span>
          <span v-if="!sudoMode"> · </span>
          {{ indexStatus.totalEntries.toLocaleString(desktopLocale) }} 条 ·
          {{ formatBytes(indexStatus.databaseBytes) }}
          <span v-if="indexStatus.scanningCount > 0"> · 扫描中</span>
        </template>
        <template v-else>
          <template v-if="sudoMode">点击管理系统索引</template>
          <template v-else><span class="lf-mono">~/.harbor</span> · 点击管理索引</template>
        </template>
      </div>
    </button>
  </aside>
</template>
