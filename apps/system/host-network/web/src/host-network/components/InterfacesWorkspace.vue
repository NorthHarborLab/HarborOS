<script setup lang="ts">
import {
  AppSplitPaneLayout,
  CopyButton,
  EmptyState,
  EnumTag,
  SearchBox,
  SquareSwitch,
  useDesktopFormatters,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import { ArrowRight, Settings2, ShieldCheck } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { formatInterfaceKindLabel, formatPersistenceBackendLabel, t } from "../i18n";
import type { HostInterfaceSnapshot } from "../types";
import { filterVisibleInterfaces } from "../validators";

const props = defineProps<{
  interfaces: HostInterfaceSnapshot[];
  enumDictionaries: DesktopEnumDictionaries;
  canEdit: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  "configure-nic": [iface: HostInterfaceSnapshot];
  "jump-wireguard": [interfaceName: string];
  copied: [];
  "copy-failed": [];
}>();

const { formatBytes, formatNumber } = useDesktopFormatters();
const searchQuery = ref("");
const showTransientVeth = ref(false);
const selectedName = ref("");

const filteredInterfaces = computed(() =>
  filterVisibleInterfaces(props.interfaces, {
    search: searchQuery.value,
    showTransientVeth: showTransientVeth.value,
  }),
);

watch(
  filteredInterfaces,
  (list) => {
    if (!list.length) {
      selectedName.value = "";
      return;
    }
    if (!list.some((item) => item.name === selectedName.value)) {
      const preferred = list.find((item) => item.kind === "physical") ?? list[0];
      selectedName.value = preferred?.name ?? "";
    }
  },
  { immediate: true },
);

const selectedInterface = computed<HostInterfaceSnapshot | null>(
  () => filteredInterfaces.value.find((item) => item.name === selectedName.value) ?? null,
);

function primaryAddressSummary(iface: HostInterfaceSnapshot): string {
  return iface.ipv4Addresses[0] ?? iface.ipv6Addresses[0] ?? "—";
}

function isConfigurableNic(iface: HostInterfaceSnapshot): boolean {
  return iface.kind === "physical" || iface.kind === "bridge" || iface.kind === "vlan";
}

function formatIpv4Mode(mode: string): string {
  if (mode === "dhcp") return t("modeDhcp");
  if (mode === "static") return t("modeStatic");
  return t("modeUnknown");
}
</script>

<template>
  <AppSplitPaneLayout
    :list-width="336"
    :min-list-width="260"
    :max-list-width="460"
    :collapse-breakpoint="640"
    :resizable="true"
    :has-selection="Boolean(selectedInterface)"
  >
    <template #list-header>
      <div class="hn-list-filter-stack">
        <SearchBox
          v-model="searchQuery"
          :placeholder="t('searchInterfacesPlaceholder')"
          :aria-label="t('searchInterfacesPlaceholder')"
          compact
        />
        <SquareSwitch
          v-model="showTransientVeth"
          :label="t('showTransientVethLabel')"
          data-testid="toggle-veth-switch"
        />
      </div>
    </template>

    <template #list="{ openDetail }">
      <div v-if="filteredInterfaces.length > 0" class="hn-master-list" role="list">
        <button
          v-for="iface in filteredInterfaces"
          :key="iface.name"
          type="button"
          class="hn-master-item"
          :class="{ 'is-selected': selectedName === iface.name }"
          :aria-current="selectedName === iface.name ? 'true' : undefined"
          :data-testid="`nic-item-${iface.name}`"
          @click="
            selectedName = iface.name;
            openDetail();
          "
        >
          <div class="hn-master-row-top">
            <code class="hn-mono-strong">{{ iface.name }}</code>
            <span class="hn-badge">{{ formatInterfaceKindLabel(iface.kind) }}</span>
            <span class="hn-spacer" />
            <EnumTag
              :dictionaries="enumDictionaries"
              dictionary="nicState"
              :value="iface.isUp ? 'up' : 'down'"
            />
          </div>
          <div class="hn-master-row-sub">
            <code class="hn-mono hn-truncate">{{ primaryAddressSummary(iface) }}</code>
            <span v-if="iface.isManagementInterface" class="hn-badge warning">
              {{ t("mgmtProtectedBadge") }}
            </span>
          </div>
          <div class="hn-master-row-metrics hn-num">
            <span>↓ {{ formatBytes(iface.rxBytes) }}</span>
            <span>↑ {{ formatBytes(iface.txBytes) }}</span>
            <span v-if="iface.speedMbps">{{
              t("speedMbpsValue", { speed: iface.speedMbps })
            }}</span>
          </div>
        </button>
      </div>

      <EmptyState v-else icon="lucide:network" :title="t('emptyInterfacesTitle')" />
    </template>

    <template #empty>
      <EmptyState icon="lucide:network" :title="t('selectInterfacePrompt')" />
    </template>

    <template #detail>
      <div v-if="selectedInterface" class="hn-detail-scroll">
        <section class="hn-card hn-header-card">
          <div class="hn-header-card-top">
            <div class="hn-title-group">
              <h2 class="hn-section-title hn-mono">{{ selectedInterface.name }}</h2>
              <span class="hn-badge">{{ formatInterfaceKindLabel(selectedInterface.kind) }}</span>
              <EnumTag
                :dictionaries="enumDictionaries"
                dictionary="nicState"
                :value="selectedInterface.isUp ? 'up' : 'down'"
              />
              <span class="hn-badge" :class="selectedInterface.carrier ? 'success' : ''">
                {{ selectedInterface.carrier ? t("carrierConnected") : t("carrierDisconnected") }}
              </span>
              <span
                v-if="selectedInterface.persistenceBackend !== 'unmanaged'"
                class="hn-badge info"
              >
                {{ formatPersistenceBackendLabel(selectedInterface.persistenceBackend) }}
              </span>
            </div>

            <div class="hn-header-actions">
              <button
                v-if="selectedInterface.kind === 'wireguard'"
                type="button"
                class="button"
                @click="emit('jump-wireguard', selectedInterface.name)"
              >
                <span>{{ t("jumpToWgTabBtn") }}</span>
                <ArrowRight :size="14" aria-hidden="true" />
              </button>
              <button
                v-else-if="isConfigurableNic(selectedInterface) && canEdit"
                type="button"
                class="button primary"
                :disabled="busy"
                data-testid="configure-nic-btn"
                @click="emit('configure-nic', selectedInterface)"
              >
                <Settings2 :size="14" aria-hidden="true" />
                <span>{{ t("configureNicBtn") }}</span>
              </button>
            </div>
          </div>

          <div v-if="selectedInterface.isManagementInterface" class="hn-security-card">
            <div class="hn-security-card-top">
              <span class="hn-security-card-title">
                <ShieldCheck :size="16" aria-hidden="true" />
                <strong>{{ t("mgmtProtectedBadge") }}</strong>
              </span>
              <span class="hn-badge warning">{{ t("stateUp") }}</span>
            </div>
            <small>{{ t("mgmtProtectedDesc") }}</small>
          </div>
        </section>

        <section class="hn-card">
          <h3 class="hn-subsection-title">{{ t("sectionLinkHardware") }}</h3>
          <div class="hn-kv-grid">
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldOperState") }}</span>
              <code class="hn-mono">{{ selectedInterface.operState || "—" }}</code>
            </div>
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldMacAddress") }}</span>
              <div class="hn-inline-copy">
                <code class="hn-mono">{{ selectedInterface.macAddress || "—" }}</code>
                <CopyButton
                  v-if="selectedInterface.macAddress"
                  :value="selectedInterface.macAddress"
                  :label="t('copy')"
                  :copied-label="t('copied')"
                  icon-only
                  @copied="emit('copied')"
                  @failed="emit('copy-failed')"
                />
              </div>
            </div>
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldMtu") }}</span>
              <span class="hn-mono hn-num">{{ selectedInterface.mtu }}</span>
            </div>
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldLinkSpeed") }}</span>
              <span class="hn-num">
                {{
                  selectedInterface.speedMbps
                    ? t("speedMbpsValue", { speed: selectedInterface.speedMbps })
                    : "—"
                }}
              </span>
            </div>
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldPersistenceBackend") }}</span>
              <span>{{ formatPersistenceBackendLabel(selectedInterface.persistenceBackend) }}</span>
            </div>
            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldIpv4Mode") }}</span>
              <span>{{ formatIpv4Mode(selectedInterface.ipv4Mode) }}</span>
            </div>
          </div>
        </section>

        <section class="hn-card">
          <h3 class="hn-subsection-title">{{ t("sectionIpAddressing") }}</h3>
          <div class="hn-kv-grid">
            <div class="hn-kv-item hn-span-all">
              <span class="hn-kv-label">{{ t("fieldIpv4Cidrs") }}</span>
              <div v-if="selectedInterface.ipv4Addresses.length" class="hn-chip-list">
                <code
                  v-for="cidr in selectedInterface.ipv4Addresses"
                  :key="cidr"
                  class="hn-code-chip"
                >
                  {{ cidr }}
                </code>
              </div>
              <span v-else class="hn-muted">—</span>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldGatewayIpv4") }}</span>
              <code class="hn-mono">{{ selectedInterface.gatewayIpv4 || "—" }}</code>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldGatewayIpv6") }}</span>
              <code class="hn-mono">{{ selectedInterface.gatewayIpv6 || "—" }}</code>
            </div>

            <div class="hn-kv-item hn-span-all">
              <span class="hn-kv-label">{{ t("fieldIpv6Cidrs") }}</span>
              <div v-if="selectedInterface.ipv6Addresses.length" class="hn-chip-list">
                <code
                  v-for="cidr in selectedInterface.ipv6Addresses"
                  :key="cidr"
                  class="hn-code-chip"
                >
                  {{ cidr }}
                </code>
              </div>
              <span v-else class="hn-muted">—</span>
            </div>

            <div class="hn-kv-item hn-span-all">
              <span class="hn-kv-label">{{ t("fieldDnsServers") }}</span>
              <div v-if="selectedInterface.dnsServers.length" class="hn-chip-list">
                <code v-for="dns in selectedInterface.dnsServers" :key="dns" class="hn-code-chip">
                  {{ dns }}
                </code>
              </div>
              <span v-else class="hn-muted">—</span>
            </div>
          </div>
        </section>

        <section class="hn-card">
          <h3 class="hn-subsection-title">{{ t("sectionTrafficCounters") }}</h3>
          <div class="hn-stats-grid hn-num">
            <div class="hn-stat-box">
              <span class="hn-kv-label">{{ t("fieldRxTraffic") }}</span>
              <strong class="hn-stat-primary">{{ formatBytes(selectedInterface.rxBytes) }}</strong>
              <small>{{
                t("packetsUnit", { count: formatNumber(selectedInterface.rxPackets) })
              }}</small>
            </div>
            <div class="hn-stat-box">
              <span class="hn-kv-label">{{ t("fieldTxTraffic") }}</span>
              <strong class="hn-stat-primary">{{ formatBytes(selectedInterface.txBytes) }}</strong>
              <small>{{
                t("packetsUnit", { count: formatNumber(selectedInterface.txPackets) })
              }}</small>
            </div>
            <div class="hn-stat-box">
              <span class="hn-kv-label">{{ t("fieldRxHealth") }}</span>
              <strong
                class="hn-stat-secondary"
                :class="{
                  'hn-danger-text':
                    selectedInterface.rxDropped > 0 || selectedInterface.rxErrors > 0,
                }"
              >
                {{
                  t("droppedErrorsValue", {
                    dropped: formatNumber(selectedInterface.rxDropped),
                    errors: formatNumber(selectedInterface.rxErrors),
                  })
                }}
              </strong>
            </div>
            <div class="hn-stat-box">
              <span class="hn-kv-label">{{ t("fieldTxHealth") }}</span>
              <strong
                class="hn-stat-secondary"
                :class="{
                  'hn-danger-text':
                    selectedInterface.txDropped > 0 || selectedInterface.txErrors > 0,
                }"
              >
                {{
                  t("droppedErrorsValue", {
                    dropped: formatNumber(selectedInterface.txDropped),
                    errors: formatNumber(selectedInterface.txErrors),
                  })
                }}
              </strong>
            </div>
          </div>
        </section>
      </div>
    </template>
  </AppSplitPaneLayout>
</template>
