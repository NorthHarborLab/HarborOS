<script setup lang="ts">
import { FormModal, SquareSwitch } from "@mistyberry/desktop-sdk";
import { computed, reactive, watch } from "vue";
import { t } from "../i18n";
import type {
  HostInterfaceSnapshot,
  WireGuardInterfaceInput,
  WireGuardMode,
  WireGuardProfile,
} from "../types";
import {
  splitTokenList,
  validateWgInterfaceFormDraft,
  type ValidationErrorKey,
} from "../validators";

const props = defineProps<{
  open: boolean;
  editingProfile: WireGuardProfile | null;
  existingNames: string[];
  outboundCandidates: HostInterfaceSnapshot[];
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [payload: WireGuardInterfaceInput, editingId: string | null];
  "validation-error": [key: ValidationErrorKey];
}>();

const draft = reactive({
  interfaceName: "wg0",
  displayName: "",
  mode: "hub" as WireGuardMode,
  listenPort: "51820",
  addressesText: "10.66.66.1/24",
  clientPoolCidr: "10.66.66.0/24",
  publicEndpoint: "",
  dnsText: "223.5.5.5, 1.1.1.1",
  mtu: "1420",
  enableNatMasquerade: true,
  natOutInterface: "",
  allowLanForwarding: true,
  enabled: true,
  privateKey: "",
});

const isEditing = computed(() => Boolean(props.editingProfile));

const modeDescriptions = computed<Record<WireGuardMode, string>>(() => ({
  hub: t("wgModeHubDesc"),
  "site-to-site": t("wgModeSiteToSiteDesc"),
  client: t("wgModeClientDesc"),
}));

function nextAvailableWgName(): string {
  const taken = new Set(props.existingNames.map((n) => n.toLowerCase()));
  for (let i = 0; i < 32; i += 1) {
    const candidate = `wg${i}`;
    if (!taken.has(candidate)) return candidate;
  }
  return "wg0";
}

function populateDraft(): void {
  const src = props.editingProfile;
  if (src) {
    draft.interfaceName = src.interfaceName;
    draft.displayName = src.displayName;
    draft.mode = src.mode;
    draft.listenPort = src.listenPort ? String(src.listenPort) : "";
    draft.addressesText = src.addresses.join(", ");
    draft.clientPoolCidr = src.clientPoolCidr ?? "";
    draft.publicEndpoint = src.publicEndpoint ?? "";
    draft.dnsText = src.dnsServers.join(", ");
    draft.mtu = src.mtu ? String(src.mtu) : "1420";
    draft.enableNatMasquerade = src.enableNatMasquerade;
    draft.natOutInterface = src.natOutInterface ?? "";
    draft.allowLanForwarding = src.allowLanForwarding;
    draft.enabled = src.enabled;
    draft.privateKey = "";
    return;
  }

  draft.interfaceName = nextAvailableWgName();
  draft.displayName = "";
  draft.mode = "hub";
  draft.listenPort = "51820";
  draft.addressesText = "10.66.66.1/24";
  draft.clientPoolCidr = "10.66.66.0/24";
  draft.publicEndpoint = "";
  draft.dnsText = "223.5.5.5, 1.1.1.1";
  draft.mtu = "1420";
  draft.enableNatMasquerade = true;
  draft.natOutInterface = "";
  draft.allowLanForwarding = true;
  draft.enabled = true;
  draft.privateKey = "";
}

function selectMode(mode: WireGuardMode): void {
  if (props.busy) return;
  draft.mode = mode;
  if (!isEditing.value) {
    if (mode === "hub") {
      if (!draft.listenPort) draft.listenPort = "51820";
      if (!draft.addressesText) draft.addressesText = "10.66.66.1/24";
      if (!draft.clientPoolCidr) draft.clientPoolCidr = "10.66.66.0/24";
      draft.enableNatMasquerade = true;
      draft.allowLanForwarding = true;
    } else if (mode === "site-to-site") {
      if (!draft.listenPort) draft.listenPort = "51821";
      draft.enableNatMasquerade = false;
      draft.allowLanForwarding = true;
    } else {
      draft.listenPort = "";
      draft.enableNatMasquerade = false;
      draft.allowLanForwarding = false;
    }
  }
}

watch(
  () => [props.open, props.editingProfile] as const,
  ([isOpen]) => {
    if (isOpen) populateDraft();
  },
  { immediate: true },
);

function handleSubmit(): void {
  const err = validateWgInterfaceFormDraft({
    interfaceName: draft.interfaceName,
    displayName: draft.displayName,
    mode: draft.mode,
    listenPort: draft.listenPort,
    addressesText: draft.addressesText,
    clientPoolCidr: draft.clientPoolCidr,
    publicEndpoint: draft.publicEndpoint,
    dnsText: draft.dnsText,
    mtu: draft.mtu,
    privateKey: draft.privateKey,
  });
  if (err) {
    emit("validation-error", err);
    return;
  }

  const payload: WireGuardInterfaceInput = {
    interfaceName: draft.interfaceName.trim(),
    displayName: draft.displayName.trim(),
    mode: draft.mode,
    enabled: draft.enabled,
    ...(draft.privateKey.trim() ? { privateKey: draft.privateKey.trim() } : {}),
    listenPort: draft.listenPort.trim() ? Number(draft.listenPort.trim()) : null,
    addresses: splitTokenList(draft.addressesText),
    clientPoolCidr:
      draft.mode === "hub" && draft.clientPoolCidr.trim() ? draft.clientPoolCidr.trim() : null,
    mtu: draft.mtu.trim() ? Number(draft.mtu.trim()) : 1420,
    dnsServers: splitTokenList(draft.dnsText),
    publicEndpoint: draft.publicEndpoint.trim() || null,
    enableNatMasquerade: draft.enableNatMasquerade,
    natOutInterface: draft.natOutInterface.trim() || null,
    allowLanForwarding: draft.allowLanForwarding,
    ...(props.editingProfile ? { version: props.editingProfile.version } : {}),
  };

  emit("submit", payload, props.editingProfile?.id ?? null);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="
      editingProfile
        ? t('wgModalEditTitle', { name: editingProfile.interfaceName })
        : t('wgModalCreateTitle')
    "
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    @cancel="emit('cancel')"
    @reset="populateDraft"
    @confirm="handleSubmit"
  >
    <div class="hn-form-grid">
      <div class="hn-field hn-span-all">
        <span>{{ t("wgFieldMode") }}</span>
        <div class="hn-mode-cards" role="radiogroup" :aria-label="t('wgFieldMode')">
          <button
            v-for="modeKey in ['hub', 'site-to-site', 'client'] as const"
            :key="modeKey"
            type="button"
            role="radio"
            class="hn-mode-card"
            :class="{ 'is-active': draft.mode === modeKey }"
            :aria-checked="draft.mode === modeKey"
            :disabled="busy"
            @click="selectMode(modeKey)"
          >
            <strong>{{
              modeKey === "hub"
                ? t("wgModeHub")
                : modeKey === "site-to-site"
                  ? t("wgModeSiteToSite")
                  : t("wgModeClient")
            }}</strong>
            <small>{{ modeDescriptions[modeKey] }}</small>
          </button>
        </div>
      </div>

      <label class="hn-field">
        <span>{{ t("wgFieldInterfaceName") }}</span>
        <input
          v-model="draft.interfaceName"
          type="text"
          class="hn-mono"
          placeholder="wg0"
          :disabled="busy || isEditing"
          data-testid="wg-iface-name-input"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("wgFieldDisplayName") }}</span>
        <input
          v-model="draft.displayName"
          type="text"
          :placeholder="t('wgDisplayNamePlaceholder')"
          :disabled="busy"
          data-testid="wg-display-name-input"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("wgListenPortLabel") }}</span>
        <input
          v-model="draft.listenPort"
          type="number"
          min="1"
          max="65535"
          class="hn-mono hn-num"
          placeholder="51820"
          :disabled="busy"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("fieldMtu") }}</span>
        <input
          v-model="draft.mtu"
          type="number"
          min="1280"
          max="9000"
          class="hn-mono hn-num"
          placeholder="1420"
          :disabled="busy"
        />
      </label>

      <label class="hn-field hn-span-all">
        <span>{{ t("wgFieldAddresses") }}</span>
        <input
          v-model="draft.addressesText"
          type="text"
          class="hn-mono"
          placeholder="10.66.66.1/24"
          :disabled="busy"
        />
      </label>

      <template v-if="draft.mode === 'hub'">
        <label class="hn-field">
          <span>{{ t("wgFieldClientPool") }}</span>
          <input
            v-model="draft.clientPoolCidr"
            type="text"
            class="hn-mono"
            placeholder="10.66.66.0/24"
            :disabled="busy"
          />
        </label>

        <label class="hn-field">
          <span>{{ t("wgFieldPublicEndpoint") }}</span>
          <input
            v-model="draft.publicEndpoint"
            type="text"
            class="hn-mono"
            placeholder="vpn.example.com"
            :disabled="busy"
          />
        </label>

        <label class="hn-field hn-span-all">
          <span>{{ t("wgFieldClientDns") }}</span>
          <input
            v-model="draft.dnsText"
            type="text"
            class="hn-mono"
            placeholder="223.5.5.5, 1.1.1.1"
            :disabled="busy"
          />
        </label>
      </template>

      <label class="hn-field hn-span-all">
        <span>{{ t("wgFieldNatOutInterface") }}</span>
        <select v-model="draft.natOutInterface" :disabled="busy || !draft.enableNatMasquerade">
          <option value="">{{ t("wgAutoOutInterface") }}</option>
          <option v-for="nic in outboundCandidates" :key="nic.name" :value="nic.name">
            {{ nic.name }} ({{ nic.ipv4Addresses[0] ?? nic.kind }})
          </option>
        </select>
      </label>

      <div class="hn-field hn-span-all hn-switches-stack">
        <SquareSwitch
          v-model="draft.enableNatMasquerade"
          :label="t('wgFieldNatMasquerade')"
          :disabled="busy"
        />
        <SquareSwitch
          v-model="draft.allowLanForwarding"
          :label="t('wgFieldAllowLanForward')"
          :disabled="busy"
        />
        <SquareSwitch v-model="draft.enabled" :label="t('wgFieldEnableNow')" :disabled="busy" />
      </div>

      <label class="hn-field hn-span-all">
        <span>{{ t("wgFieldPrivateKeyOptional") }}</span>
        <input
          v-model="draft.privateKey"
          type="password"
          autocomplete="off"
          class="hn-mono"
          placeholder="Base64 X25519 (44 chars)"
          :disabled="busy"
        />
      </label>
    </div>
  </FormModal>
</template>
