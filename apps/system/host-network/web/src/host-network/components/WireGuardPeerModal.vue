<script setup lang="ts">
import { FormModal, SquareSwitch } from "@mistyberry/desktop-sdk";
import { computed, reactive, watch } from "vue";
import { t } from "../i18n";
import type { WireGuardPeer, WireGuardPeerInput, WireGuardProfile } from "../types";
import { splitTokenList, validateWgPeerFormDraft, type ValidationErrorKey } from "../validators";

const props = defineProps<{
  open: boolean;
  profile: WireGuardProfile | null;
  editingPeer: WireGuardPeer | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [profileId: string, payload: WireGuardPeerInput, editingPeerId: string | null];
  "validation-error": [key: ValidationErrorKey];
}>();

const draft = reactive({
  name: "",
  autoGenerateKeys: true,
  generatePresharedKey: true,
  publicKey: "",
  presharedKey: "",
  allowedIpsText: "",
  endpoint: "",
  persistentKeepaliveSec: "25",
  enabled: true,
});

const isEditing = computed(() => Boolean(props.editingPeer));
const isHubMode = computed(() => props.profile?.mode === "hub");
const usingAutoKeys = computed(() => isHubMode.value && !isEditing.value && draft.autoGenerateKeys);

function populateDraft(): void {
  const peer = props.editingPeer;
  if (peer) {
    draft.name = peer.name;
    draft.autoGenerateKeys = false;
    draft.generatePresharedKey = false;
    draft.publicKey = peer.publicKey;
    draft.presharedKey = "";
    draft.allowedIpsText = peer.allowedIps.join(", ");
    draft.endpoint = peer.endpoint ?? "";
    draft.persistentKeepaliveSec =
      peer.persistentKeepaliveSec !== null && peer.persistentKeepaliveSec !== undefined
        ? String(peer.persistentKeepaliveSec)
        : "";
    draft.enabled = peer.enabled;
    return;
  }

  draft.name = "";
  draft.autoGenerateKeys = isHubMode.value;
  draft.generatePresharedKey = isHubMode.value;
  draft.publicKey = "";
  draft.presharedKey = "";
  draft.allowedIpsText = isHubMode.value ? "" : "0.0.0.0/0";
  draft.endpoint = "";
  draft.persistentKeepaliveSec = "25";
  draft.enabled = true;
}

watch(
  () => [props.open, props.profile, props.editingPeer] as const,
  ([isOpen]) => {
    if (isOpen) populateDraft();
  },
  { immediate: true },
);

function handleSubmit(): void {
  if (!props.profile) return;
  const err = validateWgPeerFormDraft({
    name: draft.name,
    autoGenerateKeys: draft.autoGenerateKeys,
    publicKey: draft.publicKey,
    presharedKey: draft.presharedKey,
    allowedIpsText: draft.allowedIpsText,
    endpoint: draft.endpoint,
    persistentKeepaliveSec: draft.persistentKeepaliveSec,
    isHubMode: isHubMode.value,
    isEditing: isEditing.value,
  });
  if (err) {
    emit("validation-error", err);
    return;
  }

  const keepalive = draft.persistentKeepaliveSec.trim()
    ? Number(draft.persistentKeepaliveSec.trim())
    : null;

  const payload: WireGuardPeerInput = {
    name: draft.name.trim(),
    autoGenerateKeys: usingAutoKeys.value,
    publicKey: usingAutoKeys.value ? null : draft.publicKey.trim(),
    ...(usingAutoKeys.value
      ? { generatePresharedKey: draft.generatePresharedKey }
      : draft.presharedKey.trim()
        ? { presharedKey: draft.presharedKey.trim() }
        : {}),
    allowedIps: splitTokenList(draft.allowedIpsText),
    endpoint: draft.endpoint.trim() || null,
    persistentKeepaliveSec: keepalive && keepalive > 0 ? keepalive : null,
    enabled: draft.enabled,
  };

  emit("submit", props.profile.id, payload, props.editingPeer?.id ?? null);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="
      editingPeer
        ? t('peerModalEditTitle', { name: editingPeer.name })
        : t('peerModalCreateTitle', { iface: profile?.interfaceName ?? '' })
    "
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    @cancel="emit('cancel')"
    @reset="populateDraft"
    @confirm="handleSubmit"
  >
    <div class="hn-form-grid">
      <label class="hn-field hn-span-all">
        <span>{{ t("peerFieldName") }}</span>
        <input
          v-model="draft.name"
          type="text"
          :placeholder="t('peerNamePlaceholder')"
          :disabled="busy"
          data-testid="wg-peer-name-input"
        />
      </label>

      <div v-if="isHubMode && !isEditing" class="hn-field hn-span-all hn-switches-stack">
        <SquareSwitch
          v-model="draft.autoGenerateKeys"
          :label="t('peerFieldAutoKeys')"
          :disabled="busy"
          data-testid="wg-peer-autokey-switch"
        />
        <SquareSwitch
          v-if="draft.autoGenerateKeys"
          v-model="draft.generatePresharedKey"
          :label="t('peerFieldGeneratePsk')"
          :disabled="busy"
        />
      </div>

      <template v-if="!usingAutoKeys">
        <label class="hn-field hn-span-all">
          <span>{{ t("peerFieldPublicKey") }}</span>
          <input
            v-model="draft.publicKey"
            type="text"
            class="hn-mono"
            placeholder="44-char Base64 PublicKey="
            :disabled="busy"
            data-testid="wg-peer-pubkey-input"
          />
        </label>

        <label class="hn-field hn-span-all">
          <span>{{ t("peerFieldPresharedKey") }}</span>
          <input
            v-model="draft.presharedKey"
            type="password"
            autocomplete="off"
            class="hn-mono"
            placeholder="Optional 44-char Base64 PresharedKey="
            :disabled="busy"
          />
        </label>
      </template>

      <label class="hn-field hn-span-all">
        <span>{{
          usingAutoKeys ? t("peerFieldAllowedIpsAutoHint") : t("peerFieldAllowedIps")
        }}</span>
        <input
          v-model="draft.allowedIpsText"
          type="text"
          class="hn-mono"
          :placeholder="usingAutoKeys ? '192.168.50.0/24' : '10.66.66.2/32'"
          :disabled="busy"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("peerFieldEndpoint") }}</span>
        <input
          v-model="draft.endpoint"
          type="text"
          class="hn-mono"
          placeholder="203.0.113.10:51820"
          :disabled="busy"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("peerFieldKeepalive") }}</span>
        <input
          v-model="draft.persistentKeepaliveSec"
          type="number"
          min="0"
          max="3600"
          class="hn-mono hn-num"
          placeholder="25"
          :disabled="busy"
        />
      </label>

      <div class="hn-field hn-span-all">
        <SquareSwitch v-model="draft.enabled" :label="t('peerFieldEnabled')" :disabled="busy" />
      </div>
    </div>
  </FormModal>
</template>
