<script setup lang="ts">
import { Plus, RefreshCw, ServerCog, ShieldCheck, Upload } from "lucide-vue-next";
import { formatPersistenceBackendLabel, t } from "../i18n";
import type { NetworkNavTab, PersistenceBackend } from "../types";

defineProps<{
  activeTab: NetworkNavTab;
  hostAgentConnected: boolean;
  physicalNicCount: number;
  activeWgCount: number;
  totalWgCount: number;
  primaryPersistenceBackend: PersistenceBackend;
  isAdmin: boolean;
  isSudoElevated: boolean;
  sudoCountdownLabel: string;
  busy: boolean;
  sudoBusy: boolean;
}>();

const emit = defineEmits<{
  refresh: [];
  "request-sudo": [];
  "revoke-sudo": [];
  "create-wg": [];
  "import-wg": [];
}>();
</script>

<template>
  <div class="hn-toolbar" data-testid="network-toolbar">
    <span class="hn-badge" :class="hostAgentConnected ? 'success' : 'warning'">
      <ServerCog :size="14" aria-hidden="true" />
      <span>{{ hostAgentConnected ? t("hostAgentConnected") : t("hostAgentOffline") }}</span>
    </span>

    <span class="hn-badge hn-num">
      {{ t("summaryPhysicalNics", { count: physicalNicCount }) }}
    </span>

    <span class="hn-badge hn-num" :class="{ info: activeWgCount > 0 }">
      {{ t("summaryActiveWg", { active: activeWgCount, total: totalWgCount }) }}
    </span>

    <span class="hn-badge info" data-testid="persistence-backend-badge">
      {{
        t("summaryPersistence", {
          backend: formatPersistenceBackendLabel(primaryPersistenceBackend),
        })
      }}
    </span>

    <span class="hn-spacer" />

    <button
      v-if="isSudoElevated"
      type="button"
      class="table-row-action hn-num"
      :disabled="sudoBusy"
      data-testid="network-sudo-revoke"
      @click="emit('revoke-sudo')"
    >
      <ShieldCheck :size="14" aria-hidden="true" />
      <span>{{ t("sudoElevatedCountdown", { time: sudoCountdownLabel }) }}</span>
    </button>
    <button
      v-else-if="isAdmin"
      type="button"
      class="table-row-action"
      :disabled="sudoBusy"
      data-testid="network-sudo-elevate"
      @click="emit('request-sudo')"
    >
      {{ t("sudoElevateBtn") }}
    </button>
    <span v-else class="hn-badge">{{ t("readOnlyAdminHint") }}</span>

    <button
      type="button"
      class="button"
      :disabled="busy"
      data-testid="network-refresh-btn"
      @click="emit('refresh')"
    >
      <RefreshCw :size="14" aria-hidden="true" />
      <span>{{ t("refresh") }}</span>
    </button>

    <template v-if="activeTab === 'wireguard' && isAdmin">
      <button
        type="button"
        class="button"
        :disabled="busy"
        data-testid="wg-import-btn"
        @click="emit('import-wg')"
      >
        <Upload :size="14" aria-hidden="true" />
        <span>{{ t("wgImportConfBtn") }}</span>
      </button>
      <button
        type="button"
        class="button primary"
        :disabled="busy"
        data-testid="wg-create-btn"
        @click="emit('create-wg')"
      >
        <Plus :size="16" aria-hidden="true" />
        <span>{{ t("wgCreateInterfaceBtn") }}</span>
      </button>
    </template>
  </div>
</template>
