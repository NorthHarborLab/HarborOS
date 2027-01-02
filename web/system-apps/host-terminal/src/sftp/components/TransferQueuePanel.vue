<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { RefreshCw } from "lucide-vue-next";
import { nextTick, onMounted, watch } from "vue";
import { transferQueueColumns } from "../definitions/columns";
import type { DesktopSftpTransferJob } from "../definitions/types";
import {
  classifyTransferStatusMeta,
  computeTransferProgressPercent,
  formatBytes,
  formatResumedOffsetLabel,
  formatTransferSpeed,
} from "../helpers";

const props = defineProps<{
  jobs: readonly DesktopSftpTransferJob[];
  canTransfer: boolean;
  pollingActive: boolean;
  busyJobId: string | null;
}>();

const emit = defineEmits<{
  "refresh-transfers": [];
  "cancel-job": [jobId: string];
  "retry-resume": [job: DesktopSftpTransferJob];
  "retry-overwrite": [job: DesktopSftpTransferJob];
}>();

const [TransfersGrid, gridApi] = useVbenVxeGrid<DesktopSftpTransferJob>({
  persistenceKey: "host-terminal-sftp-transfer-queue-v1",
  permissionResource: "host.sftp",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: transferQueueColumns(),
    height: "100%",
    size: "mini",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => ({
          result: [...props.jobs],
          page: { total: props.jobs.length },
        }),
      },
    },
  },
});

watch(
  () => props.jobs,
  async () => {
    await nextTick();
    if (gridApi.isMounted) {
      await gridApi.query({}, { silent: true });
    }
  },
  { flush: "post" },
);

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});
</script>

<template>
  <section
    class="rf-transfer-embedded"
    aria-label="SFTP 断点续传任务队列"
    data-testid="transfer-queue-panel"
  >
    <div class="rf-transfer-header">
      <div class="rf-transfer-title">
        <strong>传输队列与断点续传中心</strong>
        <span class="rf-pill rf-num" data-tone="neutral">共 {{ jobs.length }}</span>
        <span v-if="pollingActive" class="rf-poll-indicator rf-num">1.5s 实时同步中</span>
      </div>

      <div class="rf-transfer-tools">
        <button
          type="button"
          class="button rf-compact-btn"
          aria-description="立即刷新传输队列状态"
          @click="emit('refresh-transfers')"
        >
          <RefreshCw :size="14" />
          <span>刷新队列</span>
        </button>
      </div>
    </div>

    <div class="rf-transfer-grid-box">
      <TransfersGrid>
        <template #direction="{ row }">
          <div class="rf-transfer-dir-cell">
            <span class="rf-pill" :data-tone="row.direction === 'upload' ? 'accent' : 'info'">
              {{ row.direction === "upload" ? "上传 ->" : "<- 下载" }}
            </span>
            <strong class="rf-transfer-host">{{ row.hostName }}</strong>
          </div>
        </template>

        <template #paths="{ row }">
          <div class="rf-transfer-paths">
            <code class="rf-mono">本机: {{ row.localPath }}</code>
            <code class="rf-mono rf-muted"> 远程: {{ row.remotePath }} </code>
          </div>
        </template>

        <template #progress="{ row }">
          <div class="rf-progress-cell">
            <div class="rf-progress-top">
              <strong class="rf-mono rf-num">{{ computeTransferProgressPercent(row) }}%</strong>
              <span class="rf-mono rf-num rf-muted">
                {{ formatBytes(row.transferredBytes) }} / {{ formatBytes(row.totalBytes) }}
              </span>
              <span v-if="row.filesTotal > 1" class="rf-mono rf-num rf-muted">
                ({{ row.filesCompleted }}/{{ row.filesTotal }} 文件)
              </span>
            </div>
            <div
              class="rf-progress-track"
              role="progressbar"
              :aria-valuenow="computeTransferProgressPercent(row)"
              aria-valuemin="0"
              aria-valuemax="100"
            >
              <div
                class="rf-progress-fill"
                :data-tone="classifyTransferStatusMeta(row.status).tone"
                :style="{ transform: `scaleX(${computeTransferProgressPercent(row) / 100})` }"
              />
            </div>
            <span
              v-if="row.resumedFromBytes > 0"
              class="rf-resume-tag rf-mono rf-num"
              data-testid="transfer-resumed-badge"
            >
              {{ formatResumedOffsetLabel(row.resumedFromBytes) }}
            </span>
          </div>
        </template>

        <template #speed="{ row }">
          <span class="rf-mono rf-num">
            {{ row.status === "running" ? formatTransferSpeed(row.speedBytesPerSec) : "—" }}
          </span>
        </template>

        <template #status="{ row }">
          <div class="rf-status-cell">
            <span class="rf-pill" :data-tone="classifyTransferStatusMeta(row.status).tone">
              {{ classifyTransferStatusMeta(row.status).label }}
            </span>
            <small v-if="row.error" class="rf-transfer-error">
              {{ row.error }}
            </small>
          </div>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              v-if="classifyTransferStatusMeta(row.status).canCancel"
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="!canTransfer || busyJobId === row.id"
              @click="emit('cancel-job', row.id)"
            >
              取消
            </button>

            <template v-if="classifyTransferStatusMeta(row.status).canRetryResume">
              <button
                type="button"
                class="table-row-action"
                :disabled="!canTransfer || busyJobId === row.id"
                aria-description="从已传字节偏移处继续断点续传 (resume: true)"
                @click="emit('retry-resume', row)"
              >
                续传
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="!canTransfer || busyJobId === row.id"
                aria-description="从头覆盖同名目标文件重新传输 (overwrite: true)"
                @click="emit('retry-overwrite', row)"
              >
                覆盖重传
              </button>
            </template>
          </div>
        </template>
      </TransfersGrid>
    </div>
  </section>
</template>
