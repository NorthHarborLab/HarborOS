<script setup lang="ts">
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import { computed } from "vue";
import {
  engineApplyLabel,
  engineKeys,
  engineLabel,
  engineShortLabel,
} from "../definitions/constants";
import type { Dialog, Engine, Overview, Tab } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  overview: Overview;
  activeTab: Tab;
  canManage: boolean;
  busy: boolean;
  engine: Engine;
}>();
const emit = defineEmits<{
  open: [dialog: Dialog];
  selectEngine: [engine: Engine];
  packages: [];
  apply: [];
  refresh: [];
}>();

const status = computed(() =>
  engineKeys.map((key) => {
    const installed = props.overview[`${key}Installed`];
    const active = installed && props.overview[`${key}Active`];
    const version = props.overview[`${key}Version`];
    return {
      key,
      label: engineShortLabel(key),
      fullLabel: engineLabel(key),
      version,
      active,
      installed,
      text: !installed ? t("engineNotInstalled") : active ? t("engineRunning") : t("engineReady"),
    };
  }),
);
const missing = computed(() => !props.overview.caddyInstalled || !props.overview.nginxInstalled);
const applyButtonText = computed(() =>
  t("applyEngineBtn", { engine: engineApplyLabel(props.engine) }),
);
</script>

<template>
  <div class="gateway-toolbar">
    <div class="engine-badges" role="group" :aria-label="t('switchTargetEngine')">
      <button
        v-for="item in status"
        :key="item.key"
        type="button"
        class="badge engine-chip"
        :class="{
          active: engine === item.key,
          success: item.active,
          warning: !item.active && item.installed && item.key !== 'builtin',
        }"
        :aria-pressed="engine === item.key"
        :aria-description="item.version || item.fullLabel"
        @click="emit('selectEngine', item.key)"
      >
        {{ item.label }} · {{ item.text }}
      </button>
    </div>
    <button
      v-if="missing"
      :aria-label="t('packageManager')"
      class="button"
      type="button"
      @click="emit('packages')"
    >
      <AppIcon name="lucide:package" :size="16" /><span>{{ t("packageManager") }}</span>
    </button>
    <span class="spacer" />
    <template v-if="canManage">
      <button
        v-if="activeTab === 'sites'"
        class="button primary"
        type="button"
        :disabled="busy"
        @click="emit('open', { kind: 'site' })"
      >
        <AppIcon name="lucide:plus" :size="16" />{{ t("createProxySite") }}
      </button>
      <template v-else-if="activeTab === 'certificates'">
        <button
          :aria-label="t('requestAcmeCert')"
          class="button primary"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'acme' })"
        >
          <AppIcon name="lucide:shield-check" :size="16" /><span>{{ t("acmeCertShort") }}</span>
        </button>
        <button
          :aria-label="t('generateSelfSignedCert')"
          class="button"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'generate' })"
        >
          <AppIcon name="lucide:shield-plus" :size="16" /><span>{{ t("selfSignedShort") }}</span>
        </button>
        <button
          :aria-label="t('importPemCert')"
          class="button"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'import' })"
        >
          <AppIcon name="lucide:upload" :size="16" /><span>{{ t("importPemShort") }}</span>
        </button>
      </template>
    </template>
    <button v-if="canManage" class="button" type="button" :disabled="busy" @click="emit('apply')">
      <AppIcon name="lucide:rotate-cw" :size="16" />{{ applyButtonText }}
    </button>
    <button
      :aria-label="t('refresh')"
      class="button"
      type="button"
      :disabled="busy"
      @click="emit('refresh')"
    >
      <AppIcon name="lucide:refresh-cw" :size="16" /><span>{{ t("refresh") }}</span>
    </button>
  </div>
</template>
