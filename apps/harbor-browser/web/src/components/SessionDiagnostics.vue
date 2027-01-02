<script setup lang="ts">
import { AppIcon, useDesktopFormatters } from "@mistyberry/desktop-sdk";
import { computed, onMounted, ref, shallowRef } from "vue";
import { t } from "../i18n";
import type { BrowserSession, SessionDiagnostics } from "../types";

const props = defineProps<{
  session: BrowserSession;
  load: (id: string) => Promise<SessionDiagnostics>;
}>();
const sample = shallowRef<SessionDiagnostics>();
const format = useDesktopFormatters();
const loading = ref(false);
const network = computed(() => sample.value?.network);
const resources = computed(() => sample.value?.resources);
const usage = computed(() =>
  resources.value ? resources.value.usageBytes / resources.value.limitBytes : 0,
);
const route = computed(() => {
  switch (network.value?.route) {
    case "host":
      return t("hostRoute");
    case "http":
      return "HTTP";
    case "socks5":
      return "SOCKS5";
    default:
      return "—";
  }
});
async function refresh() {
  if (loading.value) return;
  loading.value = true;
  try {
    sample.value = await props.load(props.session.id);
  } catch {
    sample.value = undefined;
  } finally {
    loading.value = false;
  }
}
onMounted(refresh);
</script>
<template>
  <section class="session-diagnostics" :aria-busy="loading">
    <header>
      <strong>{{ t("diagnostics") }}</strong>
      <button
        type="button"
        class="icon-btn"
        :aria-label="t('refreshDiagnostics')"
        :title="t('refreshDiagnostics')"
        :disabled="loading"
        @click="refresh"
      >
        <AppIcon name="lucide:refresh-cw" :size="14" />
      </button>
    </header>
    <template v-if="network">
      <template v-if="session.engine === 'selkies'">
        <dl>
          <dt>{{ t("desktopMemory") }}</dt>
          <dd v-if="resources" :class="{ pressure: usage >= 0.85 }">
            {{ format.formatBytes(resources.usageBytes) }} /
            {{ format.formatBytes(resources.limitBytes) }}
          </dd>
          <dd v-else>—</dd>
          <dt v-if="sample?.desktop">{{ t("cpuAndShm") }}</dt>
          <dd v-if="sample?.desktop">
            {{ format.formatNumber(sample.desktop.cpuMilli / 1000) }} ·
            {{ format.formatBytes(sample.desktop.shmMiB * 1048576) }}
          </dd>
          <dt>{{ t("cpuThrottled") }}</dt>
          <dd>
            {{ resources?.throttled == null ? "—" : format.formatNumber(resources.throttled) }}
          </dd>
        </dl>
        <small v-if="usage >= 0.85" class="pressure">{{ t("memoryHigh") }}</small>
      </template>
      <dl>
        <dt>{{ t("lastRoute") }}</dt>
        <dd>
          {{ route
          }}<template v-if="network.rule">
            · {{ t(network.rule === "public" ? "publicTarget" : "intranetTarget") }}</template
          >
        </dd>
        <dt>{{ t("connectCount") }}</dt>
        <dd>
          {{ format.formatNumber(network.connected) }} ·
          {{ network.connectMs == null ? "—" : format.formatNumber(network.connectMs) + " ms" }}
        </dd>
        <dt>{{ t("dnsCounts") }}</dt>
        <dd>
          {{ format.formatNumber(network.systemDns) }} /
          {{ format.formatNumber(network.fallbackDns) }} /
          {{ format.formatNumber(network.literals) }}
        </dd>
        <dt>{{ t("dnsAndPolicy") }}</dt>
        <dd>
          {{ format.formatNumber(network.dnsErrors) }} / {{ format.formatNumber(network.blocked) }}
        </dd>
        <dt>{{ t("failedConnect") }}</dt>
        <dd>
          {{ format.formatNumber(network.timeouts) }} /
          {{ format.formatNumber(network.connectErrors) }}
        </dd>
      </dl>
      <small>{{ t("networkHint") }}</small>
    </template>
    <small v-else role="status">{{ t(loading ? "loadingState" : "snapshotMissing") }}</small>
  </section>
</template>
<style scoped>
.session-diagnostics {
  margin-top: 10px;
  padding-top: 6px;
  border-top: 1px solid var(--border);
}
.session-diagnostics header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.session-diagnostics small {
  display: block;
  margin-top: 8px;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.5;
}
.session-diagnostics .pressure {
  font-weight: 600;
  color: var(--warning);
}
</style>
