<script setup lang="ts">
import {
  AppSplitPaneLayout,
  CopyButton,
  EmptyState,
  EnumTag,
  SquareSwitch,
  useDesktopFormatters,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import { Pencil, Plus, Trash2, Upload } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { t } from "../i18n";
import type { WireGuardPeer, WireGuardProfile } from "../types";

const props = defineProps<{
  profiles: WireGuardProfile[];
  focusedInterfaceName?: string;
  enumDictionaries: DesktopEnumDictionaries;
  canEdit: boolean;
  canPrefillFirewall: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  "create-profile": [];
  "edit-profile": [profile: WireGuardProfile];
  "toggle-profile": [profile: WireGuardProfile, enabled: boolean];
  "delete-profile": [profile: WireGuardProfile];
  "import-profile": [profile: WireGuardProfile | null];
  "add-peer": [profile: WireGuardProfile];
  "edit-peer": [profile: WireGuardProfile, peer: WireGuardPeer];
  "delete-peer": [profile: WireGuardProfile, peer: WireGuardPeer];
  "export-peer-qr": [profile: WireGuardProfile, peer: WireGuardPeer];
  "open-firewall-port": [port: number];
  copied: [];
  "copy-failed": [];
}>();

const { formatBytes, formatDateTime, formatRelativeTime } = useDesktopFormatters();
const selectedId = ref("");

watch(
  () => [props.profiles, props.focusedInterfaceName] as const,
  ([list, focusedName]) => {
    if (!list.length) {
      selectedId.value = "";
      return;
    }
    if (focusedName) {
      const matched = list.find((p) => p.interfaceName === focusedName);
      if (matched) {
        selectedId.value = matched.id;
        return;
      }
    }
    if (!list.some((item) => item.id === selectedId.value)) {
      selectedId.value = list[0]?.id ?? "";
    }
  },
  { immediate: true },
);

const selectedProfile = computed<WireGuardProfile | null>(
  () => props.profiles.find((p) => p.id === selectedId.value) ?? null,
);

function onlinePeerCount(profile: WireGuardProfile): number {
  return profile.peers.filter((p) => p.enabled && p.isOnline).length;
}

function shortenKey(key: string): string {
  if (!key || key.length <= 16) return key || "—";
  return `${key.slice(0, 8)}…${key.slice(-6)}`;
}

function peerStatusValue(peer: WireGuardPeer): "online" | "idle" | "disabled" {
  if (!peer.enabled) return "disabled";
  return peer.isOnline ? "online" : "idle";
}

function peerIpsSummary(peer: WireGuardPeer): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  if (peer.assignedIp?.trim()) {
    seen.add(peer.assignedIp.trim());
    out.push(peer.assignedIp.trim());
  }
  for (const cidr of peer.allowedIps) {
    if (cidr && !seen.has(cidr)) {
      seen.add(cidr);
      out.push(cidr);
    }
  }
  return out;
}
</script>

<template>
  <div v-if="profiles.length === 0" class="hn-empty-stage">
    <EmptyState
      icon="lucide:shield-check"
      :title="t('wgEmptyTitle')"
      :description="t('wgEmptyDesc')"
    >
      <div v-if="canEdit" class="hn-empty-actions">
        <button
          type="button"
          class="button primary"
          :disabled="busy"
          @click="emit('create-profile')"
        >
          <Plus :size="16" aria-hidden="true" />
          <span>{{ t("wgCreateInterfaceBtn") }}</span>
        </button>
        <button type="button" class="button" :disabled="busy" @click="emit('import-profile', null)">
          <Upload :size="14" aria-hidden="true" />
          <span>{{ t("wgImportConfBtn") }}</span>
        </button>
      </div>
    </EmptyState>
  </div>

  <AppSplitPaneLayout
    v-else
    :list-width="344"
    :min-list-width="268"
    :max-list-width="480"
    :collapse-breakpoint="640"
    :resizable="true"
    :has-selection="Boolean(selectedProfile)"
  >
    <template #list="{ openDetail }">
      <div class="hn-master-list" role="list">
        <div
          v-for="profile in profiles"
          :key="profile.id"
          role="listitem"
          class="hn-master-card"
          :class="{ 'is-selected': selectedId === profile.id }"
          :data-testid="`wg-profile-item-${profile.interfaceName}`"
        >
          <button
            type="button"
            class="hn-master-card-select"
            :aria-current="selectedId === profile.id ? 'true' : undefined"
            @click="
              selectedId = profile.id;
              openDetail();
            "
          >
            <div class="hn-master-row-top">
              <code class="hn-mono-strong">{{ profile.interfaceName }}</code>
              <span class="hn-truncate hn-strong">{{ profile.displayName }}</span>
              <span class="hn-spacer" />
              <EnumTag :dictionaries="enumDictionaries" dictionary="wgMode" :value="profile.mode" />
            </div>

            <div class="hn-master-row-sub hn-num">
              <code class="hn-mono">{{ profile.addresses[0] ?? "—" }}</code>
              <span v-if="profile.listenPort" class="hn-mono">UDP :{{ profile.listenPort }}</span>
              <span class="hn-spacer" />
              <span>{{
                t("wgPeersCountBadge", {
                  online: onlinePeerCount(profile),
                  total: profile.peers.length,
                })
              }}</span>
            </div>

            <div class="hn-master-row-metrics hn-num">
              <span>↓ {{ formatBytes(profile.rxBytes) }}</span>
              <span>↑ {{ formatBytes(profile.txBytes) }}</span>
            </div>
          </button>

          <div class="hn-master-card-toggle">
            <SquareSwitch
              :model-value="profile.enabled"
              :on-label="t('wgToggleOn')"
              :off-label="t('wgToggleOff')"
              :show-status="true"
              :disabled="busy || !canEdit"
              @change="emit('toggle-profile', profile, $event)"
            />
            <small class="hn-reboot-note">{{ t("wgRebootPersistHint") }}</small>
          </div>
        </div>
      </div>
    </template>

    <template #empty>
      <EmptyState icon="lucide:shield-check" :title="t('wgSelectPrompt')" />
    </template>

    <template #detail>
      <div v-if="selectedProfile" class="hn-detail-scroll">
        <section class="hn-card hn-header-card">
          <div class="hn-header-card-top">
            <div class="hn-title-group">
              <h2 class="hn-section-title">{{ selectedProfile.displayName }}</h2>
              <code class="hn-code-chip">{{ selectedProfile.interfaceName }}</code>
              <EnumTag
                :dictionaries="enumDictionaries"
                dictionary="wgMode"
                :value="selectedProfile.mode"
              />
              <EnumTag
                :dictionaries="enumDictionaries"
                dictionary="nicState"
                :value="selectedProfile.isUp ? 'up' : 'down'"
              />
              <span class="hn-badge" :class="selectedProfile.enableNatMasquerade ? 'success' : ''">
                {{
                  selectedProfile.enableNatMasquerade
                    ? t("wgNatEnabledBadge")
                    : t("wgNatDisabledBadge")
                }}
              </span>
              <span v-if="selectedProfile.allowLanForwarding" class="hn-badge info">
                {{ t("wgLanForwardBadge") }}
              </span>
            </div>

            <div v-if="canEdit" class="hn-header-actions">
              <button
                type="button"
                class="button"
                :disabled="busy"
                @click="emit('import-profile', selectedProfile)"
              >
                <Upload :size="14" aria-hidden="true" />
                <span>{{ t("wgImportConfBtn") }}</span>
              </button>
              <button
                type="button"
                class="button"
                :disabled="busy"
                @click="emit('edit-profile', selectedProfile)"
              >
                <Pencil :size="14" aria-hidden="true" />
                <span>{{ t("edit") }}</span>
              </button>
              <button
                type="button"
                class="button hn-danger-soft"
                :disabled="busy"
                @click="emit('delete-profile', selectedProfile)"
              >
                <Trash2 :size="14" aria-hidden="true" />
                <span>{{ t("delete") }}</span>
              </button>
            </div>
          </div>

          <div class="hn-kv-grid">
            <div class="hn-kv-item hn-span-all">
              <span class="hn-kv-label">{{ t("wgPublicKeyLabel") }}</span>
              <div class="hn-inline-copy">
                <code class="hn-mono hn-break">{{ selectedProfile.publicKey || "—" }}</code>
                <CopyButton
                  v-if="selectedProfile.publicKey"
                  :value="selectedProfile.publicKey"
                  :label="t('wgCopyPublicKey')"
                  :copied-label="t('copied')"
                  @copied="emit('copied')"
                  @failed="emit('copy-failed')"
                />
              </div>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("wgListenPortLabel") }}</span>
              <div class="hn-inline-copy hn-num">
                <code class="hn-mono">
                  {{
                    selectedProfile.listenPort
                      ? `UDP ${selectedProfile.listenPort}`
                      : t("wgPortRandom")
                  }}
                </code>
                <button
                  v-if="selectedProfile.listenPort && canPrefillFirewall"
                  type="button"
                  class="table-row-action"
                  @click="emit('open-firewall-port', selectedProfile.listenPort)"
                >
                  {{ t("wgOpenFirewallIntentBtn", { port: selectedProfile.listenPort }) }}
                </button>
              </div>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("fieldMtu") }}</span>
              <span class="hn-mono hn-num">{{ selectedProfile.mtu ?? 1420 }}</span>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("wgAddressesLabel") }}</span>
              <div class="hn-chip-list">
                <code v-for="addr in selectedProfile.addresses" :key="addr" class="hn-code-chip">
                  {{ addr }}
                </code>
              </div>
            </div>

            <div v-if="selectedProfile.clientPoolCidr" class="hn-kv-item">
              <span class="hn-kv-label">{{ t("wgClientPoolLabel") }}</span>
              <code class="hn-mono">{{ selectedProfile.clientPoolCidr }}</code>
            </div>

            <div v-if="selectedProfile.publicEndpoint" class="hn-kv-item">
              <span class="hn-kv-label">{{ t("wgPublicEndpointLabel") }}</span>
              <code class="hn-mono">{{ selectedProfile.publicEndpoint }}</code>
            </div>

            <div class="hn-kv-item">
              <span class="hn-kv-label">{{ t("colPeerTraffic") }}</span>
              <span class="hn-num">
                ↓ {{ formatBytes(selectedProfile.rxBytes) }} · ↑
                {{ formatBytes(selectedProfile.txBytes) }}
              </span>
            </div>
          </div>
        </section>

        <section class="hn-card hn-peers-card">
          <div class="hn-section-header">
            <h3 class="hn-subsection-title">{{ t("wgPeersSectionTitle") }}</h3>
            <span class="hn-badge hn-num">
              {{
                t("wgPeersCountBadge", {
                  online: onlinePeerCount(selectedProfile),
                  total: selectedProfile.peers.length,
                })
              }}
            </span>
            <span class="hn-spacer" />
            <button
              v-if="canEdit"
              type="button"
              class="button primary"
              :disabled="busy"
              data-testid="wg-add-peer-btn"
              @click="emit('add-peer', selectedProfile)"
            >
              <Plus :size="14" aria-hidden="true" />
              <span>{{ t("wgAddPeerBtn") }}</span>
            </button>
          </div>

          <div v-if="selectedProfile.peers.length > 0" class="hn-table-wrap">
            <table class="hn-table">
              <thead>
                <tr>
                  <th>{{ t("colPeerName") }}</th>
                  <th>{{ t("colPeerStatus") }}</th>
                  <th>{{ t("colPeerAllowedIps") }}</th>
                  <th>{{ t("colPeerEndpoint") }}</th>
                  <th>{{ t("colPeerHandshake") }}</th>
                  <th>{{ t("colPeerTraffic") }}</th>
                  <th>{{ t("colActions") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="peer in selectedProfile.peers"
                  :key="peer.id"
                  :data-testid="`wg-peer-row-${peer.name}`"
                >
                  <td>
                    <div class="hn-cell-stack">
                      <strong>{{ peer.name }}</strong>
                      <div class="hn-inline-badges">
                        <code class="hn-mono hn-cell-sub" :title="peer.publicKey">
                          {{ shortenKey(peer.publicKey) }}
                        </code>
                        <span v-if="peer.hasPresharedKey" class="hn-badge">
                          {{ t("peerPskBadge") }}
                        </span>
                      </div>
                    </div>
                  </td>
                  <td>
                    <EnumTag
                      :dictionaries="enumDictionaries"
                      dictionary="peerStatus"
                      :value="peerStatusValue(peer)"
                    />
                  </td>
                  <td>
                    <div class="hn-chip-list">
                      <code v-for="ip in peerIpsSummary(peer)" :key="ip" class="hn-code-chip">
                        {{ ip }}
                      </code>
                    </div>
                  </td>
                  <td>
                    <code class="hn-mono">{{ peer.endpoint || "—" }}</code>
                  </td>
                  <td
                    class="hn-num"
                    :title="
                      peer.latestHandshakeUnixSec > 0
                        ? formatDateTime(peer.latestHandshakeUnixSec * 1000)
                        : undefined
                    "
                  >
                    {{
                      peer.latestHandshakeUnixSec > 0
                        ? formatRelativeTime(peer.latestHandshakeUnixSec * 1000)
                        : t("peerNeverHandshaked")
                    }}
                  </td>
                  <td class="hn-num">
                    <div class="hn-cell-stack">
                      <span>↓ {{ formatBytes(peer.rxBytes) }}</span>
                      <span class="hn-cell-sub">↑ {{ formatBytes(peer.txBytes) }}</span>
                    </div>
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        v-if="peer.hasClientPrivateKey && canEdit"
                        type="button"
                        class="table-row-action"
                        :disabled="busy"
                        data-testid="wg-peer-qr-btn"
                        @click="emit('export-peer-qr', selectedProfile, peer)"
                      >
                        {{ t("peerActionQrExport") }}
                      </button>
                      <button
                        v-if="canEdit"
                        type="button"
                        class="table-row-action"
                        :disabled="busy"
                        @click="emit('edit-peer', selectedProfile, peer)"
                      >
                        {{ t("edit") }}
                      </button>
                      <button
                        v-if="canEdit"
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="busy"
                        @click="emit('delete-peer', selectedProfile, peer)"
                      >
                        {{ t("delete") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <EmptyState
            v-else
            icon="lucide:waypoints"
            :title="t('wgEmptyPeersTitle')"
            :description="t('wgEmptyPeersDesc')"
          />
        </section>
      </div>
    </template>
  </AppSplitPaneLayout>
</template>
