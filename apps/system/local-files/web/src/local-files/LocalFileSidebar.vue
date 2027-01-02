<script setup lang="ts">
import { createTranslator, desktopLocale } from "@mistyberry/desktop-sdk";
import type {
  DesktopBucketSummary,
  DesktopLocalFileIndexStatus,
  DesktopLocalFileTreeNode,
} from "@mistyberry/desktop-sdk";
import {
  Cloud,
  Database,
  FolderOpen,
  HardDrive,
  Home,
  PanelLeftClose,
  PanelLeftOpen,
  SlidersHorizontal,
  Trash2,
} from "lucide-vue-next";
import { ref } from "vue";
import { libraryLocation, type Library } from "./libraries";
import { bucketAccessBadge, formatBucketPath, parseBucketPath } from "./bucketSource";
import { formatBytes } from "./format";
import LocalFileTreeBranch from "./LocalFileTreeBranch.vue";

const props = defineProps<{
  width: number;
  collapsed?: boolean;
  homePath?: string;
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
  canUseTrash?: boolean;
}>();

const emit = defineEmits<{
  navigate: [path: string];
  toggleTree: [node: DesktopLocalFileTreeNode];
  openIndex: [];
  manageBuckets: [];
  openMounts: [];
  openTrash: [];
  toggleCollapse: [];
}>();

const t = createTranslator({
  libraries: { "zh-CN": "库", "en-US": "Libraries" },
  sidebar: { "zh-CN": "库与目录树", "en-US": "Libraries and folder tree" },
  quickNav: { "zh-CN": "快捷导航栏", "en-US": "Quick navigation rail" },
  home: { "zh-CN": "主目录", "en-US": "Home Directory" },
  storageMounts: { "zh-CN": "存储与挂载", "en-US": "Storage & Mounts" },
  homeIndex: { "zh-CN": "个人主目录索引", "en-US": "Personal Home Index" },
  globalIndex: { "zh-CN": "系统全局索引 (Sudo)", "en-US": "Global System Index (Sudo)" },
  trash: { "zh-CN": "回收站", "en-US": "Trash" },
  collapseSidebar: { "zh-CN": "收起侧栏", "en-US": "Collapse sidebar" },
  expandSidebar: { "zh-CN": "展开侧栏", "en-US": "Expand sidebar" },
});

const railRef = ref<HTMLElement>();

function isBucketActive(bucketKey: string): boolean {
  if (props.mountsViewActive) return false;
  return parseBucketPath(props.activePath)?.bucketKey === bucketKey;
}

function isHomeActive(): boolean {
  if (props.mountsViewActive) return false;
  if (props.activePath.startsWith("library:") || parseBucketPath(props.activePath)) return false;
  if (!props.homePath) return true;
  return props.activePath === props.homePath;
}

function onRailKeydown(event: KeyboardEvent): void {
  if (!["ArrowUp", "ArrowDown", "Home", "End"].includes(event.key)) return;
  const container = railRef.value;
  if (!container) return;
  const buttons = Array.from(
    container.querySelectorAll<HTMLButtonElement>("button.lf-rail-btn:not(:disabled)"),
  );
  if (!buttons.length) return;
  const currentIdx = buttons.indexOf(document.activeElement as HTMLButtonElement);
  event.preventDefault();
  let nextIdx = 0;
  if (event.key === "Home") {
    nextIdx = 0;
  } else if (event.key === "End") {
    nextIdx = buttons.length - 1;
  } else if (event.key === "ArrowDown") {
    nextIdx = currentIdx < 0 ? 0 : (currentIdx + 1) % buttons.length;
  } else {
    nextIdx = currentIdx <= 0 ? buttons.length - 1 : currentIdx - 1;
  }
  buttons[nextIdx]?.focus();
}
</script>

<template>
  <aside
    class="lf-sidebar"
    :class="{ 'is-collapsed': collapsed }"
    :style="{ width: collapsed ? '52px' : `${width}px` }"
    :aria-label="t('sidebar')"
  >
    <div
      v-if="collapsed"
      ref="railRef"
      class="lf-sidebar-rail"
      role="navigation"
      :aria-label="t('quickNav')"
      data-testid="local-file-sidebar-rail"
      @keydown="onRailKeydown"
    >
      <button
        type="button"
        class="lf-rail-btn"
        :class="{ active: isHomeActive() }"
        :aria-current="isHomeActive() ? 'page' : undefined"
        :aria-label="t('home')"
        :title="t('home')"
        @click="homePath && emit('navigate', homePath)"
      >
        <Home :size="18" />
      </button>

      <button
        type="button"
        class="lf-rail-btn"
        :class="{ active: Boolean(mountsViewActive) }"
        :aria-current="mountsViewActive ? 'page' : undefined"
        :aria-label="t('storageMounts')"
        :title="t('storageMounts')"
        @click="emit('openMounts')"
      >
        <HardDrive :size="18" />
      </button>

      <template v-if="libraries.length">
        <div class="lf-rail-divider" role="separator" aria-hidden="true" />
        <button
          v-for="lib in libraries"
          :key="lib.key"
          type="button"
          class="lf-rail-btn"
          :class="{ active: !mountsViewActive && activePath === libraryLocation(lib.key) }"
          :aria-current="
            !mountsViewActive && activePath === libraryLocation(lib.key) ? 'page' : undefined
          "
          :aria-label="lib.name"
          :title="lib.name"
          @click="emit('navigate', libraryLocation(lib.key))"
        >
          <FolderOpen :size="18" />
        </button>
      </template>

      <template v-if="canUseBuckets && mountedBuckets && mountedBuckets.length">
        <div class="lf-rail-divider" role="separator" aria-hidden="true" />
        <button
          v-for="bucket in mountedBuckets"
          :key="bucket.key"
          type="button"
          class="lf-rail-btn"
          :class="{ active: isBucketActive(bucket.key) }"
          :aria-current="isBucketActive(bucket.key) ? 'page' : undefined"
          :aria-label="bucket.name"
          :title="bucket.name"
          @click="emit('navigate', formatBucketPath(bucket.key))"
        >
          <Cloud :size="18" />
        </button>
      </template>

      <span class="lf-rail-spacer" aria-hidden="true" />

      <button
        type="button"
        class="lf-rail-btn"
        :aria-label="sudoMode ? t('globalIndex') : t('homeIndex')"
        :title="sudoMode ? t('globalIndex') : t('homeIndex')"
        @click="emit('openIndex')"
      >
        <Database :size="18" />
      </button>

      <button
        v-if="canUseTrash"
        type="button"
        class="lf-rail-btn"
        :aria-label="t('trash')"
        :title="t('trash')"
        @click="emit('openTrash')"
      >
        <Trash2 :size="18" />
      </button>

      <button
        type="button"
        class="lf-rail-btn lf-rail-toggle"
        :aria-expanded="false"
        :aria-label="t('expandSidebar')"
        :title="t('expandSidebar')"
        data-testid="local-file-sidebar-toggle"
        @click="emit('toggleCollapse')"
      >
        <PanelLeftOpen :size="18" />
      </button>
    </div>

    <template v-else>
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
        <div
          v-if="libraries.length"
          class="lf-sidebar-divider"
          role="separator"
          aria-hidden="true"
        />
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
            <span v-if="!sudoMode" class="lf-mono">~/.mistyberry</span>
            <span v-if="!sudoMode"> · </span>
            {{ indexStatus.totalEntries.toLocaleString(desktopLocale) }} 条 ·
            {{ formatBytes(indexStatus.databaseBytes) }}
            <span v-if="indexStatus.scanningCount > 0"> · 扫描中</span>
          </template>
          <template v-else>
            <template v-if="sudoMode">点击管理系统索引</template>
            <template v-else><span class="lf-mono">~/.mistyberry</span> · 点击管理索引</template>
          </template>
        </div>
      </button>

      <button
        type="button"
        class="lf-sidebar-collapse-btn"
        :aria-expanded="true"
        :aria-label="t('collapseSidebar')"
        :title="t('collapseSidebar')"
        data-testid="local-file-sidebar-toggle"
        @click="emit('toggleCollapse')"
      >
        <PanelLeftClose :size="16" />
        <span>{{ t("collapseSidebar") }}</span>
      </button>
    </template>
  </aside>
</template>
