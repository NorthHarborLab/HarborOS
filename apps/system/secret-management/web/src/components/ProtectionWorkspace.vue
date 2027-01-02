<script setup lang="ts">
import type { DesktopSecretProtectionMode, DesktopUsbKeyStatus } from "@mistyberry/desktop-sdk";
import {
  ArrowUpCircle,
  Download,
  LockKeyhole,
  Settings2,
  ShieldCheck,
  Upload,
  Usb,
} from "lucide-vue-next";
import { computed } from "vue";
import { t } from "../i18n";

const props = defineProps<{
  tpmReady: boolean;
  activeProtectionMode: DesktopSecretProtectionMode;
  hasUsbKey: boolean;
  usbKeyLabel?: string;
  usbDriver: DesktopUsbKeyStatus | null;
  hasMasterPassword: boolean;
  canUseUsbKey: boolean;
  canSetPassword: boolean;
  writable: boolean;
  saving: boolean;
  protectionLabel: string;
  canManageDevice: boolean;
  canExport: boolean;
  canReveal: boolean;
  canCreate: boolean;
  canReadSshSettings: boolean;
}>();

const emit = defineEmits<{
  openUsb: [mode: "bind" | "unlock" | "unbind" | "upgrade"];
  lockUsb: [];
  exportRecovery: [];
  restoreRecovery: [];
  openSshSettings: [];
}>();

const usbStatusText = computed(() => {
  if (!props.hasUsbKey) return t("protectionPane.usbUnbound");
  return props.usbDriver?.unlocked
    ? t("protectionPane.usbUnlocked")
    : t("protectionPane.usbBoundLocked");
});

const usbStatusTone = computed(() => {
  if (!props.hasUsbKey) return "neutral";
  return props.usbDriver?.unlocked ? "success" : "warning";
});

const usbDescription = computed(() => {
  const details: string[] = [t("protectionPane.usbDescBase")];
  if (props.hasUsbKey && props.usbKeyLabel) {
    details.push(t("protectionPane.usbDescDevice", { label: props.usbKeyLabel }));
  }
  if (props.usbDriver?.provider) {
    details.push(t("protectionPane.usbDescProvider", { provider: props.usbDriver.provider }));
  }
  return details.join(" ");
});

const activeTone = computed(() => {
  if (!props.writable) return "danger";
  if (props.activeProtectionMode === "tpm2") return "success";
  if (props.activeProtectionMode === "usb-key") {
    return props.usbDriver?.unlocked ? "success" : "warning";
  }
  if (props.activeProtectionMode === "password") return "warning";
  return "danger";
});
</script>

<template>
  <section class="protection-stage" :aria-label="t('protectionPane.aria')">
    <div class="protection-layout">
      <article class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <ShieldCheck :size="16" aria-hidden="true" />
            <h2>{{ t("protectionPane.tiersHeading") }}</h2>
          </div>
          <span class="secret-badge" :data-tone="activeTone">{{ protectionLabel }}</span>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.tier1Title") }}</strong>
                <span class="secret-badge" :data-tone="tpmReady ? 'success' : 'neutral'">
                  {{ tpmReady ? t("protectionPane.tpmReady") : t("protectionPane.tpmUnavailable") }}
                </span>
              </div>
              <p class="secret-tier-desc">
                {{ t("protectionPane.tier1Desc") }}
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canManageDevice && tpmReady && hasMasterPassword"
                type="button"
                class="button primary"
                :disabled="saving"
                @click="emit('openUsb', 'upgrade')"
              >
                <ArrowUpCircle :size="14" aria-hidden="true" />{{
                  t("protectionPane.upgradeToTpm")
                }}
              </button>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.tier2Title") }}</strong>
                <span class="secret-badge" :data-tone="usbStatusTone">
                  {{ usbStatusText }}
                </span>
              </div>
              <p class="secret-tier-desc">{{ usbDescription }}</p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="hasUsbKey && !usbDriver?.unlocked"
                type="button"
                class="button primary"
                :disabled="saving"
                @click="emit('openUsb', 'unlock')"
              >
                <Usb :size="14" aria-hidden="true" />{{ t("protectionPane.unlockUsb") }}
              </button>
              <button
                v-if="hasUsbKey && usbDriver?.unlocked"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('lockUsb')"
              >
                <LockKeyhole :size="14" aria-hidden="true" />{{ t("toolbar.lockUsb") }}
              </button>
              <button
                v-if="canManageDevice && canUseUsbKey && !hasUsbKey"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openUsb', 'bind')"
              >
                <Usb :size="14" aria-hidden="true" />{{ t("protectionPane.bindUsb") }}
              </button>
              <button
                v-if="canManageDevice && !tpmReady && hasUsbKey && hasMasterPassword"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openUsb', 'upgrade')"
              >
                <ArrowUpCircle :size="14" aria-hidden="true" />{{
                  t("protectionPane.upgradeToUsb")
                }}
              </button>
              <button
                v-if="canManageDevice && hasUsbKey"
                type="button"
                class="button danger-soft"
                :disabled="saving"
                @click="emit('openUsb', 'unbind')"
              >
                {{ t("protectionPane.unbindUsb") }}
              </button>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.tier3Title") }}</strong>
                <span class="secret-badge" :data-tone="hasMasterPassword ? 'warning' : 'neutral'">
                  {{
                    hasMasterPassword
                      ? t("protectionPane.configured")
                      : t("protectionPane.unconfigured")
                  }}
                </span>
              </div>
              <p class="secret-tier-desc">
                {{ t("protectionPane.tier3Desc") }}
              </p>
            </div>
            <div class="secret-tier-actions">
              <span
                v-if="!tpmReady && !hasUsbKey && canSetPassword && !hasMasterPassword"
                class="secret-hint"
              >
                {{ t("protectionPane.setOnFirstCreate") }}
              </span>
            </div>
          </div>
        </div>
      </article>

      <article class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <Download :size="16" aria-hidden="true" />
            <h2>{{ t("protectionPane.recoveryHeading") }}</h2>
          </div>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.exportTitle") }}</strong>
              </div>
              <p class="secret-tier-desc">
                {{ t("protectionPane.exportDesc") }}
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canExport && canReveal"
                type="button"
                class="button"
                :disabled="saving || (!tpmReady && !hasUsbKey && !hasMasterPassword)"
                @click="emit('exportRecovery')"
              >
                <Download :size="14" aria-hidden="true" />{{ t("protectionPane.exportAction") }}
              </button>
              <span v-else class="secret-hint">{{ t("protectionPane.needExportPerm") }}</span>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.restoreTitle") }}</strong>
              </div>
              <p class="secret-tier-desc">
                {{ t("protectionPane.restoreDesc") }}
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canCreate"
                type="button"
                class="button"
                :disabled="saving || !writable"
                @click="emit('restoreRecovery')"
              >
                <Upload :size="14" aria-hidden="true" />{{ t("protectionPane.restoreAction") }}
              </button>
              <span v-else class="secret-hint">{{ t("protectionPane.needCreatePerm") }}</span>
            </div>
          </div>
        </div>
      </article>

      <article v-if="canReadSshSettings" class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <Settings2 :size="16" aria-hidden="true" />
            <h2>{{ t("protectionPane.sshHeading") }}</h2>
          </div>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>{{ t("protectionPane.sshRowTitle") }}</strong>
              </div>
              <p class="secret-tier-desc">
                {{ t("protectionPane.sshRowDesc") }}
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openSshSettings')"
              >
                <Settings2 :size="14" aria-hidden="true" />{{ t("toolbar.caPolicySettings") }}
              </button>
            </div>
          </div>
        </div>
      </article>
    </div>
  </section>
</template>
