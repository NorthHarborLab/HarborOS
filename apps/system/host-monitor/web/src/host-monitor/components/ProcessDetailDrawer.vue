<script setup lang="ts">
import { AppLoadingState, clipboardMessage, copyTextToClipboard } from "@mistyberry/desktop-sdk";
import { Check, Copy, FolderOpen, Network, RefreshCw, X } from "lucide-vue-next";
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
import { t } from "../i18n";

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
  notify: [message: string, kind?: "success" | "error"];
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
      emit("notify", clipboardMessage("copyFailed"), "error");
      return;
    }
    copiedCmd.value = true;
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copiedCmd.value = false;
    }, 1800);
  } catch {
    copiedCmd.value = false;
    emit("notify", clipboardMessage("copyFailed"), "error");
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
      :aria-label="t('processDetailAria', { name: activeRecord.name, pid: activeRecord.pid })"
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
                {{ t("systemProtected") }}
              </span>
            </div>
            <span class="hm-drawer-sub hm-mono hm-num">
              PID {{ activeRecord.pid }} · PPID {{ activeRecord.ppid }} · {{ t("userLabel") }}
              {{ activeRecord.username }} (UID {{ activeRecord.uid }})
            </span>
          </div>

          <div class="hm-drawer-header-actions">
            <button type="button" class="button" :disabled="loading" @click="emit('refresh')">
              <RefreshCw :size="14" :class="{ 'hm-spin': loading }" />
              {{ t("refresh") }}
            </button>
            <button
              type="button"
              class="button"
              :aria-label="t('closeDrawerAria')"
              @click="emit('close')"
            >
              <X :size="14" />
              {{ t("close") }}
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
            {{ t("viewListeningPorts") }}
          </button>
          <button
            type="button"
            class="button"
            :disabled="loading || !targetDirectory"
            :aria-description="
              targetDirectory
                ? t('locateInFilesDesc', { dir: targetDirectory })
                : t('noReadableDirDesc')
            "
            data-testid="drawer-open-directory"
            @click="targetDirectory && emit('open-directory', targetDirectory)"
          >
            <FolderOpen :size="14" />
            {{ t("openContainingDir") }}
          </button>
        </div>

        <div class="hm-drawer-body">
          <AppLoadingState v-if="loading && !detail" :text="t('reading')" />

          <p v-if="activeRecord.isProtected" class="hm-form-hint">
            {{ t("protectedProcessNote") }}
          </p>

          <section class="hm-detail-section">
            <div class="hm-section-head">
              <h3>{{ t("fullCommandLine") }}</h3>
              <button type="button" class="table-row-action" @click="copyCommandLine">
                <Check v-if="copiedCmd" :size="14" />
                <Copy v-else :size="14" />
                {{ copiedCmd ? t("copied") : t("copyCommandLine") }}
              </button>
            </div>
            <pre class="hm-code-box hm-mono">{{ commandText }}</pre>
          </section>

          <section class="hm-detail-section">
            <h3>{{ t("pathAndServiceSection") }}</h3>
            <dl class="hm-kv-list">
              <div class="hm-kv-row">
                <dt>{{ t("executablePathLabel") }}</dt>
                <dd class="hm-mono hm-break">
                  {{
                    detail?.executablePath || (loading ? t("reading") : t("noPermOrKernelThread"))
                  }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>{{ t("cwdLabel") }}</dt>
                <dd class="hm-mono hm-break">
                  {{ detail?.cwd || (loading ? t("reading") : t("noPermOrUnreadable")) }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>{{ t("systemdUnitLabel") }}</dt>
                <dd class="hm-mono">
                  {{ activeRecord.unitName || t("unboundSystemdUnit") }}
                </dd>
              </div>
              <div class="hm-kv-row">
                <dt>{{ t("openFdLabel") }}</dt>
                <dd class="hm-num hm-mono">
                  {{
                    detail?.openFileDescriptors !== null &&
                    detail?.openFileDescriptors !== undefined
                      ? detail.openFileDescriptors
                      : loading
                        ? t("reading")
                        : "—"
                  }}
                </dd>
              </div>
            </dl>
          </section>

          <section class="hm-detail-section">
            <h3>{{ t("resourceBreakdownSection") }}</h3>
            <div class="hm-detail-cards">
              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("liveCpuShare") }}</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatPercent(activeRecord.cpuPercent) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  {{
                    t("cumulativeTime", {
                      time: formatCpuDurationSeconds(activeRecord.cpuTimeSeconds),
                    })
                  }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("rssMemory") }}</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatBytes(activeRecord.memoryRssBytes) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  {{ t("hostSharePercent", { pct: formatPercent(activeRecord.memoryPercent) }) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("virtualSharedMemory") }}</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatBytes(activeRecord.memoryVmsBytes) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  {{ t("sharedBytes", { bytes: formatBytes(detail?.memorySharedBytes ?? null) }) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("threadsAndNice") }}</span>
                <strong class="hm-metric-val hm-num">
                  {{ t("threadsCount", { count: activeRecord.threads }) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  Nice {{ formatNiceLabel(activeRecord.nice) }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("liveDiskRwRate") }}</span>
                <strong class="hm-metric-val hm-num">
                  {{ formatByteRate(activeRecord.diskReadBytesPerSec) }} /
                  {{ formatByteRate(activeRecord.diskWriteBytesPerSec) }}
                </strong>
                <small class="hm-metric-sub hm-num">
                  {{
                    t("cumulativeRw", {
                      read: formatBytes(detail?.diskReadTotalBytes ?? null),
                      write: formatBytes(detail?.diskWriteTotalBytes ?? null),
                    })
                  }}
                </small>
              </div>

              <div class="hm-metric-card">
                <span class="hm-metric-label">{{ t("processStartTime") }}</span>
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
