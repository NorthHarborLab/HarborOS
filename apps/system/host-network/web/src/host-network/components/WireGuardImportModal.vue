<script setup lang="ts">
import { FormModal, SquareSwitch } from "@mistyberry/desktop-sdk";
import { FileUp, ShieldAlert } from "lucide-vue-next";
import { reactive, ref, watch } from "vue";
import { t } from "../i18n";
import type { WireGuardImportInput, WireGuardProfile } from "../types";
import { isValidWireGuardInterfaceName } from "../validators";

const props = defineProps<{
  open: boolean;
  targetProfile: WireGuardProfile | null;
  existingNames: string[];
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [targetId: string, payload: WireGuardImportInput];
  "error-msg": [message: string];
}>();

const fileInputRef = ref<HTMLInputElement>();

const draft = reactive({
  interfaceName: "wg0",
  displayName: "",
  configText: "",
  enabled: true,
});

function nextAvailableWgName(): string {
  const taken = new Set(props.existingNames.map((n) => n.toLowerCase()));
  for (let i = 0; i < 32; i += 1) {
    const candidate = `wg${i}`;
    if (!taken.has(candidate)) return candidate;
  }
  return "wg0";
}

function populateDraft(): void {
  if (props.targetProfile) {
    draft.interfaceName = props.targetProfile.interfaceName;
    draft.displayName = props.targetProfile.displayName;
    draft.enabled = props.targetProfile.enabled;
  } else {
    draft.interfaceName = nextAvailableWgName();
    draft.displayName = "";
    draft.enabled = true;
  }
  draft.configText = "";
}

watch(
  () => [props.open, props.targetProfile] as const,
  ([isOpen]) => {
    if (isOpen) populateDraft();
  },
  { immediate: true },
);

async function handleFileChange(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  const text = await file.text();
  draft.configText = text;
  const stem = file.name.replace(/\.conf$/i, "").trim();
  if (!props.targetProfile && stem && isValidWireGuardInterfaceName(stem)) {
    draft.interfaceName = stem;
  }
  if (!draft.displayName.trim() && stem) {
    draft.displayName = stem;
  }
  input.value = "";
}

function handleSubmit(): void {
  if (!isValidWireGuardInterfaceName(draft.interfaceName)) {
    emit("error-msg", t("errInvalidWgInterfaceName"));
    return;
  }
  const displayName = draft.displayName.trim() || draft.interfaceName.trim();
  const configText = draft.configText.trim();
  if (!configText || !/\[Interface\]/i.test(configText)) {
    emit("error-msg", t("wgImportEmptyError"));
    return;
  }

  emit("submit", props.targetProfile?.id ?? "new", {
    interfaceName: draft.interfaceName.trim(),
    displayName,
    configText,
    enabled: draft.enabled,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('wgImportModalTitle')"
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    @cancel="emit('cancel')"
    @reset="populateDraft"
    @confirm="handleSubmit"
  >
    <div class="hn-form-grid">
      <label class="hn-field">
        <span>{{ t("wgFieldInterfaceName") }}</span>
        <input
          v-model="draft.interfaceName"
          type="text"
          class="hn-mono"
          placeholder="wg0"
          :disabled="busy || Boolean(targetProfile)"
          data-testid="wg-import-name-input"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("wgFieldDisplayName") }}</span>
        <input
          v-model="draft.displayName"
          type="text"
          :placeholder="t('wgDisplayNamePlaceholder')"
          :disabled="busy"
        />
      </label>

      <div class="hn-field hn-span-all">
        <div class="hn-label-row">
          <span>{{ t("wgImportConfigLabel") }}</span>
          <input
            ref="fileInputRef"
            type="file"
            accept=".conf,.txt"
            class="hn-hidden-file"
            @change="handleFileChange"
          />
          <button
            type="button"
            class="button hn-compact-btn"
            :disabled="busy"
            @click="fileInputRef?.click()"
          >
            <FileUp :size="14" aria-hidden="true" />
            <span>{{ t("wgImportLoadFileBtn") }}</span>
          </button>
        </div>
        <textarea
          v-model="draft.configText"
          rows="9"
          class="hn-mono"
          placeholder="[Interface]&#10;PrivateKey = ...&#10;Address = 10.66.66.2/24&#10;&#10;[Peer]&#10;PublicKey = ...&#10;AllowedIPs = 0.0.0.0/0&#10;Endpoint = ..."
          :disabled="busy"
          data-testid="wg-import-textarea"
        />
      </div>

      <div class="hn-field hn-span-all">
        <SquareSwitch v-model="draft.enabled" :label="t('wgFieldEnableNow')" :disabled="busy" />
      </div>

      <div class="hn-hint-box hn-span-all">
        <ShieldAlert :size="16" aria-hidden="true" />
        <span>{{ t("wgImportSecurityNote") }}</span>
      </div>
    </div>
  </FormModal>
</template>
