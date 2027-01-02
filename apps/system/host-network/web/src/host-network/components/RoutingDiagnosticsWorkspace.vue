<script setup lang="ts">
import {
  CopyButton,
  EmptyState,
  EnumTag,
  SearchBox,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import { Play } from "lucide-vue-next";
import { computed, reactive, ref } from "vue";
import { t } from "../i18n";
import type {
  DiagnoseInput,
  DiagnoseMode,
  DiagnoseResponse,
  HostInterfaceSnapshot,
  HostRouteEntry,
} from "../types";
import { validateDiagnoseInput, type ValidationErrorKey } from "../validators";

const props = defineProps<{
  routes: HostRouteEntry[];
  dnsServers: string[];
  interfaces: HostInterfaceSnapshot[];
  enumDictionaries: DesktopEnumDictionaries;
  diagnoseBusy: boolean;
  diagnoseResult: DiagnoseResponse | null;
}>();

const emit = defineEmits<{
  "run-diagnose": [payload: DiagnoseInput];
  "validation-error": [key: ValidationErrorKey];
  copied: [];
  "copy-failed": [];
}>();

const routeSearch = ref("");
const familyFilter = ref<"all" | "ipv4" | "ipv6">("all");
const ifaceFilter = ref("");

const probeDraft = reactive({
  mode: "ping" as DiagnoseMode,
  target: "",
  port: "443",
  interfaceName: "",
});

const routeInterfaces = computed(() => {
  const names = new Set<string>();
  for (const r of props.routes) {
    if (r.interfaceName) names.add(r.interfaceName);
  }
  for (const i of props.interfaces) {
    if (i.name) names.add(i.name);
  }
  return [...names].sort((a, b) => a.localeCompare(b));
});

const activeSourceInterfaces = computed(() =>
  props.interfaces.filter((i) => i.isUp && i.kind !== "veth"),
);

const filteredRoutes = computed(() => {
  const kw = routeSearch.value.trim().toLowerCase();
  return props.routes.filter((route) => {
    if (familyFilter.value === "ipv4" && route.isIpv6) return false;
    if (familyFilter.value === "ipv6" && !route.isIpv6) return false;
    if (ifaceFilter.value && route.interfaceName !== ifaceFilter.value) return false;
    if (!kw) return true;
    const fields = [
      route.destination,
      route.gateway ?? "",
      route.interfaceName,
      route.table ?? "",
      route.protocol ?? "",
      route.scope ?? "",
    ];
    return fields.some((f) => f.toLowerCase().includes(kw));
  });
});

function submitProbe(): void {
  const err = validateDiagnoseInput({
    mode: probeDraft.mode,
    target: probeDraft.target,
    port: probeDraft.port,
  });
  if (err) {
    emit("validation-error", err);
    return;
  }

  emit("run-diagnose", {
    mode: probeDraft.mode,
    target: probeDraft.target.trim(),
    ...(probeDraft.mode === "tcp" ? { port: Number(probeDraft.port.trim()) } : {}),
    interfaceName: probeDraft.interfaceName.trim() || null,
    timeoutSeconds: 5,
  });
}
</script>

<template>
  <div class="hn-routing-page">
    <div class="hn-routing-top-grid">
      <section class="hn-card hn-dns-card">
        <h2 class="hn-subsection-title">{{ t("globalDnsCardTitle") }}</h2>
        <div v-if="dnsServers.length > 0" class="hn-dns-list">
          <div v-for="dns in dnsServers" :key="dns" class="hn-dns-row">
            <code class="hn-mono-strong">{{ dns }}</code>
            <CopyButton
              :value="dns"
              :label="t('copy')"
              :copied-label="t('copied')"
              icon-only
              @copied="emit('copied')"
              @failed="emit('copy-failed')"
            />
          </div>
        </div>
        <p v-else class="hn-muted">{{ t("noGlobalDns") }}</p>
      </section>

      <section class="hn-card hn-diagnose-card">
        <h2 class="hn-subsection-title">{{ t("diagnoseCardTitle") }}</h2>
        <form class="hn-probe-form" @submit.prevent="submitProbe">
          <label class="hn-field">
            <span>{{ t("diagnoseModeLabel") }}</span>
            <select
              v-model="probeDraft.mode"
              :disabled="diagnoseBusy"
              data-testid="diagnose-mode-select"
            >
              <option value="ping">{{ t("diagnoseModePing") }}</option>
              <option value="tcp">{{ t("diagnoseModeTcp") }}</option>
            </select>
          </label>

          <label class="hn-field hn-probe-target">
            <span>{{ t("diagnoseTargetLabel") }}</span>
            <input
              v-model="probeDraft.target"
              type="text"
              class="hn-mono"
              :placeholder="t('diagnoseTargetPlaceholder')"
              :disabled="diagnoseBusy"
              data-testid="diagnose-target-input"
            />
          </label>

          <label v-if="probeDraft.mode === 'tcp'" class="hn-field hn-probe-port">
            <span>{{ t("diagnosePortLabel") }}</span>
            <input
              v-model="probeDraft.port"
              type="number"
              min="1"
              max="65535"
              class="hn-mono hn-num"
              :disabled="diagnoseBusy"
              data-testid="diagnose-port-input"
            />
          </label>

          <label class="hn-field">
            <span>{{ t("diagnoseSourceIfaceLabel") }}</span>
            <select
              v-model="probeDraft.interfaceName"
              :disabled="diagnoseBusy"
              data-testid="diagnose-iface-select"
            >
              <option value="">{{ t("diagnoseAutoIface") }}</option>
              <option v-for="nic in activeSourceInterfaces" :key="nic.name" :value="nic.name">
                {{ nic.name }} ({{ nic.ipv4Addresses[0] ?? nic.kind }})
              </option>
            </select>
          </label>

          <div class="hn-probe-submit">
            <button
              type="submit"
              class="button primary"
              :disabled="diagnoseBusy"
              data-testid="diagnose-run-btn"
            >
              <Play :size="14" aria-hidden="true" />
              <span>{{ diagnoseBusy ? t("diagnoseRunningBtn") : t("diagnoseRunBtn") }}</span>
            </button>
          </div>
        </form>

        <div v-if="diagnoseResult" class="hn-probe-result" data-testid="diagnose-result">
          <div class="hn-probe-result-head">
            <EnumTag
              :dictionaries="enumDictionaries"
              dictionary="probeStatus"
              :value="diagnoseResult.ok ? 'pass' : 'fail'"
            />
            <span
              v-if="diagnoseResult.latencyMs !== null && diagnoseResult.latencyMs !== undefined"
              class="hn-badge info hn-num"
            >
              {{
                t("diagnoseLatencyBadge", { ms: Math.round(diagnoseResult.latencyMs * 10) / 10 })
              }}
            </span>
            <strong>{{ diagnoseResult.summary }}</strong>
          </div>
          <pre v-if="diagnoseResult.output" class="hn-diag-output">{{ diagnoseResult.output }}</pre>
        </div>
        <p v-else class="hn-muted hn-probe-idle">{{ t("diagnoseIdleHint") }}</p>
      </section>
    </div>

    <section class="hn-card hn-routes-card">
      <div class="hn-section-header">
        <h2 class="hn-subsection-title">{{ t("routingTableTitle") }}</h2>
        <span class="hn-badge hn-num">{{ filteredRoutes.length }}</span>
        <span class="hn-spacer" />

        <select v-model="familyFilter" class="hn-filter-select" :aria-label="t('colRouteFamily')">
          <option value="all">{{ t("routingFilterAllFamilies") }}</option>
          <option value="ipv4">IPv4</option>
          <option value="ipv6">IPv6</option>
        </select>

        <select v-model="ifaceFilter" class="hn-filter-select" :aria-label="t('colRouteInterface')">
          <option value="">{{ t("routingFilterAllIfaces") }}</option>
          <option v-for="ifaceName in routeInterfaces" :key="ifaceName" :value="ifaceName">
            {{ ifaceName }}
          </option>
        </select>

        <SearchBox
          v-model="routeSearch"
          :placeholder="t('routingSearchPlaceholder')"
          :aria-label="t('routingSearchPlaceholder')"
          compact
        />
      </div>

      <div v-if="filteredRoutes.length > 0" class="hn-table-wrap">
        <table class="hn-table">
          <thead>
            <tr>
              <th>{{ t("colRouteFamily") }}</th>
              <th>{{ t("colRouteDestination") }}</th>
              <th>{{ t("colRouteGateway") }}</th>
              <th>{{ t("colRouteInterface") }}</th>
              <th>{{ t("colRouteTableProto") }}</th>
              <th>{{ t("colRouteMetric") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="(route, index) in filteredRoutes"
              :key="`${route.destination}-${route.interfaceName}-${route.table ?? ''}-${index}`"
            >
              <td>
                <EnumTag
                  :dictionaries="enumDictionaries"
                  dictionary="ipFamily"
                  :value="route.isIpv6 ? 'ipv6' : 'ipv4'"
                />
              </td>
              <td>
                <code class="hn-mono-strong">{{ route.destination }}</code>
              </td>
              <td>
                <code v-if="route.gateway" class="hn-mono">{{ route.gateway }}</code>
                <span v-else class="hn-muted">{{ t("routeDirectLink") }}</span>
              </td>
              <td>
                <code class="hn-code-chip">{{ route.interfaceName || "—" }}</code>
              </td>
              <td>
                <span class="hn-mono">
                  {{ route.table || "main" }}
                  <template v-if="route.protocol"> · {{ route.protocol }}</template>
                </span>
              </td>
              <td class="hn-mono hn-num">
                {{ route.metric ?? "—" }}
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <EmptyState v-else icon="lucide:route" :title="t('emptyRoutesTitle')" />
    </section>
  </div>
</template>
