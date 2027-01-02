<script setup lang="ts">
import type { DesktopBucketSummary, DesktopLocalFileMount } from "@mistyberry/desktop-sdk";
import {
  ArrowLeft,
  Cloud,
  HardDrive,
  Pin,
  PinOff,
  RefreshCw,
  Search,
  Server,
  Shield,
  X,
} from "lucide-vue-next";
import { computed, ref } from "vue";
import {
  bucketAccessBadge,
  bucketProviderLabel,
  formatBucketPath,
  parseBucketPath,
} from "./bucketSource";
import { formatBytes } from "./format";
import {
  buildMountMetrics,
  filterMounts,
  findActiveMountPath,
  summarizeMounts,
} from "./mountsView";

const props = defineProps<{
  mounts: DesktopLocalFileMount[];
  buckets?: DesktopBucketSummary[];
  mountedBucketKeys?: string[];
  canUseBuckets?: boolean;
  currentPath: string;
  homePath: string;
  hostName?: string;
  operatingSystem?: string;
  sudoMode: boolean;
  allowSudo: boolean;
  sudoBusy: boolean;
  refreshing?: boolean;
}>();

const emit = defineEmits<{
  selectMount: [mountPath: string];
  selectBucket: [bucketKey: string];
  toggleBucketMount: [bucketKey: string];
  refresh: [];
  backToFiles: [];
  enableSudo: [];
}>();

const filterQuery = ref("");

const filteredMounts = computed(() => filterMounts(props.mounts, filterQuery.value));
const filteredItems = computed(() => filteredMounts.value.map((item) => buildMountMetrics(item)));
const filteredBuckets = computed(() => {
  const list = props.buckets ?? [];
  const term = filterQuery.value.trim().toLowerCase();
  if (!term) return list;
  return list.filter(
    (b) =>
      b.name.toLowerCase().includes(term) ||
      b.key.toLowerCase().includes(term) ||
      (b.description ?? "").toLowerCase().includes(term) ||
      bucketProviderLabel(b.providerKind).toLowerCase().includes(term),
  );
});
const mountedKeySet = computed(() => new Set(props.mountedBucketKeys ?? []));
const activeBucketKey = computed(() => parseBucketPath(props.currentPath)?.bucketKey ?? null);
const activeMountPath = computed(() => findActiveMountPath(props.mounts, props.currentPath));
const summary = computed(() => summarizeMounts(filteredMounts.value));
const countBadgeText = computed(() => {
  const localText =
    filteredItems.value.length === props.mounts.length
      ? `${props.mounts.length} 个本地卷`
      : `${filteredItems.value.length} / ${props.mounts.length} 个本地卷`;
  if (!props.canUseBuckets) return localText;
  return `${localText} · ${filteredBuckets.value.length} 个逻辑桶`;
});
</script>

<template>
  <div class="lf-mounts-view" data-testid="local-file-mounts-view">
    <div class="lf-mounts-header">
      <div class="lf-mounts-title-group">
        <HardDrive :size="16" class="lf-mounts-header-icon" />
        <h2 class="lf-mounts-heading">磁盘与云存储卷</h2>
        <span class="lf-mounts-count-pill lf-num">{{ countBadgeText }}</span>
        <span v-if="hostName" class="lf-mounts-host-pill lf-mono">
          <Server :size="12" />
          <span>{{ hostName }}</span>
        </span>
      </div>

      <div class="lf-mounts-controls">
        <form
          v-if="mounts.length > 0 || (buckets && buckets.length > 0)"
          class="lf-mounts-filter"
          role="search"
          @submit.prevent
        >
          <Search :size="14" aria-hidden="true" />
          <input
            v-model="filterQuery"
            type="search"
            placeholder="筛选本地卷或逻辑桶…"
            aria-label="筛选磁盘与云存储卷"
            data-testid="local-file-mounts-filter"
          />
          <button
            v-if="filterQuery"
            type="button"
            class="lf-mounts-filter-clear"
            aria-label="清空筛选"
            @click="filterQuery = ''"
          >
            <X :size="14" />
          </button>
        </form>

        <button
          type="button"
          class="lf-btn"
          :disabled="refreshing"
          data-testid="local-file-mounts-refresh"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" />
          <span>刷新</span>
        </button>

        <button
          type="button"
          class="lf-btn"
          data-testid="local-file-mounts-back"
          @click="emit('backToFiles')"
        >
          <ArrowLeft :size="14" />
          <span>返回文件列表</span>
        </button>
      </div>
    </div>

    <div class="lf-mounts-scroll">
      <section
        v-if="canUseBuckets"
        class="lf-mounts-section"
        data-testid="local-file-cloud-volumes"
      >
        <div class="lf-mounts-section-head">
          <Cloud :size="14" />
          <strong>云存储卷（已授权逻辑桶）</strong>
          <span class="lf-muted lf-num">{{ filteredBuckets.length }} 个</span>
        </div>

        <div v-if="filteredBuckets.length > 0" class="lf-mounts-grid">
          <div
            v-for="bucket in filteredBuckets"
            :key="bucket.key"
            class="lf-mount-tile lf-bucket-tile"
            :class="{ active: activeBucketKey === bucket.key }"
            :data-testid="`local-file-bucket-card-${bucket.key}`"
            role="button"
            tabindex="0"
            @click="emit('selectBucket', bucket.key)"
            @keydown.enter.prevent="emit('selectBucket', bucket.key)"
          >
            <div class="lf-mount-tile-head">
              <span class="lf-mount-tile-icon lf-bucket-tile-icon">
                <Cloud :size="18" />
              </span>

              <div class="lf-mount-tile-titles">
                <strong class="lf-mount-tile-name" :title="bucket.name">{{ bucket.name }}</strong>
                <span
                  class="lf-mount-tile-path lf-mono"
                  :title="formatBucketPath(bucket.key)"
                >
                  {{ formatBucketPath(bucket.key) }}
                </span>
              </div>
            </div>

            <div class="lf-mount-tile-tags">
              <span v-if="activeBucketKey === bucket.key" class="lf-mount-current-tag">
                当前所在卷
              </span>
              <span class="lf-bucket-acl-tag">{{ bucketAccessBadge(bucket) }}</span>
              <span class="lf-mount-fs-tag">{{ bucketProviderLabel(bucket.providerKind) }}</span>
            </div>

            <p v-if="bucket.description" class="lf-bucket-tile-desc">{{ bucket.description }}</p>

            <div class="lf-mount-stats lf-num lf-bucket-tile-foot">
              <span class="lf-muted">
                单文件上限 {{ formatBytes(Number(bucket.maxFileBytes) || 0) }}
              </span>
              <button
                type="button"
                class="lf-btn lf-bucket-pin-btn"
                :class="{ active: mountedKeySet.has(bucket.key) }"
                :data-testid="`local-file-bucket-toggle-${bucket.key}`"
                @click.stop="emit('toggleBucketMount', bucket.key)"
              >
                <PinOff v-if="mountedKeySet.has(bucket.key)" :size="13" />
                <Pin v-else :size="13" />
                <span>{{ mountedKeySet.has(bucket.key) ? "已挂载侧栏" : "挂载到侧栏" }}</span>
              </button>
            </div>
          </div>
        </div>
        <p v-else class="lf-mounts-inline-empty">
          {{
            filterQuery.trim()
              ? "未找到匹配的逻辑桶。"
              : "当前账号暂无已授权的逻辑桶，请联系管理员在「对象存储」中为您分配权限。"
          }}
        </p>
      </section>

      <section class="lf-mounts-section">
        <div class="lf-mounts-section-head">
          <HardDrive :size="14" />
          <strong>本机磁盘与挂载点</strong>
          <span class="lf-muted lf-num">{{ filteredItems.length }} 个</span>
        </div>

        <div v-if="filteredItems.length > 0" class="lf-mounts-summary lf-num">
          <div class="lf-mounts-summary-item">
            <span class="lf-muted">可见挂载卷</span>
            <strong>{{ summary.mountCount }} 个</strong>
          </div>
          <div class="lf-mounts-summary-item">
            <span class="lf-muted">已用空间</span>
            <strong>{{ formatBytes(summary.usedBytes) }} ({{ summary.usedPercent }}%)</strong>
          </div>
          <div class="lf-mounts-summary-item">
            <span class="lf-muted">可用空间</span>
            <strong>{{ formatBytes(summary.freeBytes) }}</strong>
          </div>
          <div class="lf-mounts-summary-item">
            <span class="lf-muted">总容量合计</span>
            <strong>{{ formatBytes(summary.totalBytes) }}</strong>
          </div>
        </div>

        <div v-if="filteredItems.length > 0" class="lf-mounts-grid">
          <button
            v-for="item in filteredItems"
            :key="item.mount.mountPath"
            type="button"
            class="lf-mount-tile"
            :class="{ active: activeMountPath === item.mount.mountPath }"
            :data-severity="item.severity"
            :aria-description="`点击浏览 ${item.mount.mountPath} (${item.mount.fileSystem})`"
            data-testid="local-file-mount-card"
            @click="emit('selectMount', item.mount.mountPath)"
          >
            <div class="lf-mount-tile-head">
              <span class="lf-mount-tile-icon" :data-severity="item.severity">
                <HardDrive :size="18" />
              </span>

              <div class="lf-mount-tile-titles">
                <strong class="lf-mount-tile-name" :title="item.mount.name">{{
                  item.mount.name
                }}</strong>
                <span class="lf-mount-tile-path lf-mono" :title="item.mount.mountPath">{{
                  item.mount.mountPath
                }}</span>
              </div>
            </div>

            <div class="lf-mount-tile-tags">
              <span v-if="activeMountPath === item.mount.mountPath" class="lf-mount-current-tag">
                当前所在卷
              </span>
              <span
                v-if="item.severity !== 'normal'"
                class="lf-mount-severity-tag"
                :data-severity="item.severity"
              >
                {{ item.severityLabel }}
              </span>
              <span class="lf-mount-fs-tag lf-mono">{{ item.mount.fileSystem }}</span>
            </div>

            <div
              class="lf-mount-progress"
              role="progressbar"
              :aria-valuenow="item.usedPercent"
              aria-valuemin="0"
              aria-valuemax="100"
              :aria-label="`${item.mount.name} 已使用 ${item.usedPercent}%`"
            >
              <div
                class="lf-mount-progress-fill"
                :data-severity="item.severity"
                :style="{ width: `${item.usedPercent}%` }"
              />
            </div>

            <div class="lf-mount-stats lf-num">
              <span class="lf-mount-stat-primary">
                可用 <strong>{{ formatBytes(item.freeBytes) }}</strong> / 共
                {{ formatBytes(item.totalBytes) }}
              </span>
              <span class="lf-mount-stat-used" :data-severity="item.severity">
                已用 {{ formatBytes(item.usedBytes) }} ({{ item.usedPercent }}%)
              </span>
            </div>
          </button>
        </div>

        <div v-else-if="mounts.length > 0" class="lf-mounts-empty">
          <div class="lf-mounts-empty-icon">
            <Search :size="32" />
          </div>
          <h3 class="lf-mounts-empty-title">未找到匹配的本地磁盘或挂载点</h3>
          <p class="lf-mounts-empty-desc">
            当前关键字「{{ filterQuery.trim() }}」未命中任何挂载名称、挂载路径或文件系统类型。
          </p>
          <div class="lf-mounts-empty-actions">
            <button type="button" class="lf-btn primary" @click="filterQuery = ''">
              清空筛选条件
            </button>
          </div>
        </div>

        <div v-else-if="!sudoMode" class="lf-mounts-empty">
          <div class="lf-mounts-empty-icon">
            <HardDrive :size="32" />
          </div>
          <h3 class="lf-mounts-empty-title">当前处于个人主目录隔离视角</h3>
          <p class="lf-mounts-empty-desc">
            普通用户模式下仅开放个人主目录（<span class="lf-mono">{{ homePath || "~" }}</span
            >）。
            <template v-if="allowSudo">
              开启 Sudo 管理员模式后即可查看宿主机全部磁盘分区与挂载点，并点击任意卷直接进入浏览。
            </template>
            <template v-else>当前账号未分配查看系统全盘挂载卷的 Sudo 提权许可。</template>
          </p>
          <div class="lf-mounts-empty-actions">
            <button
              v-if="allowSudo"
              type="button"
              class="lf-btn primary"
              :disabled="sudoBusy"
              data-testid="local-file-mounts-enable-sudo"
              @click="emit('enableSudo')"
            >
              <Shield :size="14" />
              <span>开启 Sudo 管理员模式</span>
            </button>
            <button type="button" class="lf-btn" @click="emit('backToFiles')">
              <ArrowLeft :size="14" />
              <span>返回主目录文件</span>
            </button>
          </div>
        </div>

        <div v-else class="lf-mounts-empty">
          <div class="lf-mounts-empty-icon">
            <HardDrive :size="32" />
          </div>
          <h3 class="lf-mounts-empty-title">暂未检测到可用磁盘与挂载卷</h3>
          <p class="lf-mounts-empty-desc">宿主机当前未上报任何可读的非伪文件系统挂载分区。</p>
          <div class="lf-mounts-empty-actions">
            <button type="button" class="lf-btn primary" @click="emit('refresh')">
              <RefreshCw :size="14" />
              <span>重新检测</span>
            </button>
            <button type="button" class="lf-btn" @click="emit('backToFiles')">返回文件列表</button>
          </div>
        </div>
      </section>
    </div>
  </div>
</template>
