<script setup lang="ts">
import { copyTextToClipboard, clipboardMessage } from "@harbor/desktop-sdk";
import { Check, Copy, FolderOpen, Network, RefreshCw, ShieldAlert, X } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { HostProcessDetail, HostProcessItem } from "../definitions/types";
import {
  classifyProcessState,
  formatByteRate,
  formatBytes,
  formatCpuDurationSeconds,
  formatDateTime,
  formatNiceLabel,
  formatPercent,
  resolveProcessTargetDirectory,
} from "../helpers";

const props = defineProps<{
  open: boolean;
  summary?: HostProcessItem;
  detail?: HostProcessDetail;
  loading: boolean;
}>();

const emit = defineEmits<{
  close: [];
  refresh: [];
  "focus-ports": [pid: number];
  "open-directory": [targetDir: string];
}>();

const copiedCmd = ref(false);
let copyTimer: number | undefined;

watch(
  () => [props.open, props.summary?.pid] as const,
  () => {
    copiedCmd.value = false;
  },
);

const activeRecord = computed(() => props.detail ?? props.summary);
const stateInfo = computed(() => classifyProcessState(activeRecord.value?.state));
const targetDirectory = computed(() => resolveProcessTargetDirectory(props.detail));

const commandText = computed(() => {
  const cmd = activeRecord.value?.commandLine?.trim();
  return cmd || activeRecord.value?.name || "—";
});

async function copyCommandLine(): Promise<void> {
  if (!activeRecord.value) return;
  try {
    if (!(await copyTextToClipboard(commandText.value))) {
      window.alert(clipboardMessage("copyFailed"));
      return;
    }
    copiedCmd.value = true;
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copiedCmd.value = false;
    }, 1800);
  } catch {
    copiedCmd.value = false;
  }
}
</script>

<template>
  <Transition name="hm-drawer-slide">
    <div
      v-if="open && activeRecord"
      class="hm-drawer-backdrop"
      role="dialog"
      aria-modal="true"
      :aria-label="`进程详情 ${activeRecord.name} (PID ${activeRecord.pid})`"
      data-testid="process-detail-drawer"
      @click.self="emit('close')"
    >
      <aside class="hm-drawer">
        <header class="hm-drawer-header">
          <div class="hm-drawer-heading">
            <div class="hm-drawer-title-row">
              <h2>{{ activeRecord.name }}</h2>
              <span class="hm-status-pill" :data-tone="stateInfo.tone">
                {{ stateInfo.label }}
              </span>
              <span v-if="activeRecord.isProtected" class="hm-status-pill" data-tone="warning">
                系统保护
              </span>
            </div>
            <span class="hm-drawer-sub hm-mono hm-num">
              PID {{ activeRecord.pid }} · PPID {{ activeRecord.ppid }} · 用户
              {{ activeRecord.username }} (UID {{ activeRecord.uid }})
            </span>
          </div>

          <div class="hm-drawer-header-actions">
            <button type="button" class="button" :disabled="loading" @click="emit('refresh')">
              <RefreshCw :size="14" :class="{ 'hm-spin': loading }" />
              刷新
            </button>
            <button
              type="button"
              class="button"
              aria-label="关闭进程详情抽屉"
              @click="emit('close')"
            >
              <X :size="14" />
              关闭
            </button>
          </div>
        </header>

        <div class="hm-drawer-intent-bar">
          <button
            type="button"
            class="button"
            :disabled="activeRecord.pid < 1"
            data-testid="drawer-focus-ports"
            @click="emit('focus-ports', activeRecord.pid)"
          >
            <Network :size="14" />
            查看监听端口
          </button>
          <button
            type="button"
            class="button"
            :disabled="loading || !targetDirectory"
            :aria-description="
              targetDirectory
                ? `在「本机文件」中定位 ${targetDirectory}`
                : '当前进程无可读工作目录或可执行文件所在目录'
            "
            data-testid="drawer-open-directory"
            @click="targetDirectory && emit('open-directory', targetDirectory)"
          >
            <FolderOpen :size="14" />
            打开所在目录
          </button>
        </div>

        <div class="hm-drawer-body">
          <div v-if="activeRecord.isProtected" class="hm-alert-banner warning">
            <ShieldAlert :size="16" />
            <span>
              该进程属于 Linux 内核关键守护进程或 Harbor
              核心基础设施进程，已启用防自杀保护，禁止终止或降级关键状态。
            </span>
          </div>

          <section class="hm-detail-section">
            <div class="hm-section-head">
              <h3>完整命令行 (cmdline)</h3>
              <button type="button" class="table-row-action" @click="copyCommandLine">
                <Check v-if="copiedCmd" :size="14" />
                <Copy v-else :size="14" />
                {{ copiedCmd ? "已复制" : "复制命令行" }}
              </button>
            </div>
            <pre class="hm-code-box hm-mono">{{ commandText }}</pre>
          </section>

          <section class="hm-detail-section">
            <h3>路径与服务归属</h3>
            <dl class="hm-kv-list">
              <div class="hm-kv-row">
                <dt>可执行文件 (/proc/exe)</dt>
                <dd class="hm-mono hm-break">
                  {{ detail?.executablePath || (loading ? "读取中…" : "无权限或内核线程") }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>工作目录 (cwd)</dt>
                <dd class="hm-mono hm-break">
                  {{ detail?.cwd || (loading ? "读取中…" : "无权限或不可读") }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>关联 systemd 单元</dt>
                <dd class="hm-mono">
                  {{ activeRecord.unitName || "未绑定独立 systemd 服务单元" }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>打开文件句柄数 (FD)</dt>
                <dd class="hm-num hm-mono">
                  {{
                    detail?.openFileDescriptors !== null &&
                    detail?.openFileDescriptors !== undefined
                      ? detail.openFileDescriptors
                      : loading
                        ? "读取中…"
                        : "—"
                  }}
                </dd>
              </div>
            </dl>
          </section>

          <section class="hm-detail-section">
            <h3>CPU、内存与磁盘 I/O 明细</h3>
            <div class="hm-detail-cards">
              <div class="hm-metric-card">
                <span class="hm-metric-label">实时 CPU 占比</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatPercent(activeRecord.cpuPercent) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  累计时长 {{ formatCpuDurationSeconds(activeRecord.cpuTimeSeconds) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">常驻内存 (RSS)</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatBytes(activeRecord.memoryRssBytes) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  占整机 {{ formatPercent(activeRecord.memoryPercent) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">虚拟 / 共享内存</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatBytes(activeRecord.memoryVmsBytes) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  共享 {{ formatBytes(detail?.memorySharedBytes ?? null) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">线程与调度优先级</span>
                <strong class="hm-metric-val hm-num">{{ activeRecord.threads }} 线程</strong>
                <small class="hm-metric-sub hm-num">
                  Nice {{ formatNiceLabel(activeRecord.nice) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">实时磁盘读 / 写速率</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatByteRate(activeRecord.diskReadBytesPerSec) }} /
                  {{ formatByteRate(activeRecord.diskWriteBytesPerSec) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  累计 {{ formatBytes(detail?.diskReadTotalBytes ?? null) }} /
                  {{ formatBytes(detail?.diskWriteTotalBytes ?? null) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">进程启动时间</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatDateTime(activeRecord.startTimeUtc) }}
                </strong>
                <small class="hm-metric-sub hm-mono">PID {{ activeRecord.pid }}</small>
              </div>
            </div>
          </section>
        </div>
      </aside>
    </div>
  </Transition>
</template>
