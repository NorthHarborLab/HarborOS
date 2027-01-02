<script setup lang="ts">
import { FormModal, SquareSwitch } from "@mistyberry/desktop-sdk";
import { ShieldAlert } from "lucide-vue-next";
import { computed, reactive, watch } from "vue";
import { formatPersistenceBackendLabel, t } from "../i18n";
import type { HostInterfaceSnapshot, NicApplyInput, PersistenceBackend } from "../types";
import { splitTokenList, validateNicFormDraft, type ValidationErrorKey } from "../validators";

const props = defineProps<{
  open: boolean;
  iface: HostInterfaceSnapshot | null;
  primaryPersistenceBackend: PersistenceBackend;
  isSoleManagementInterface: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [name: string, payload: NicApplyInput];
  "validation-error": [key: ValidationErrorKey];
}>();

const draft = reactive({
  isUp: true,
  mtu: "1500",
  ipv4Mode: "dhcp" as "dhcp" | "static",
  staticIpv4Text: "",
  gatewayIpv4: "",
  ipv6Mode: "auto" as "auto" | "static" | "disabled",
  staticIpv6Text: "",
  gatewayIpv6: "",
  dnsText: "",
});

const effectiveBackendLabel = computed(() => {
  const b =
    props.iface?.persistenceBackend && props.iface.persistenceBackend !== "unmanaged"
      ? props.iface.persistenceBackend
      : props.primaryPersistenceBackend;
  return formatPersistenceBackendLabel(b);
});

function populateFromInterface(): void {
  const src = props.iface;
  if (!src) return;
  draft.isUp = src.isUp;
  draft.mtu = String(src.mtu || 1500);
  draft.ipv4Mode = src.ipv4Mode === "static" ? "static" : "dhcp";
  draft.staticIpv4Text = src.ipv4Addresses.join("\n");
  draft.gatewayIpv4 = src.gatewayIpv4 ?? "";
  if (src.ipv6Mode === "static") {
    draft.ipv6Mode = "static";
  } else if (src.ipv6Mode === "disabled") {
    draft.ipv6Mode = "disabled";
  } else {
    draft.ipv6Mode = "auto";
  }
  draft.staticIpv6Text = src.ipv6Addresses
    .filter((addr) => !addr.toLowerCase().startsWith("fe80:"))
    .join("\n");
  draft.gatewayIpv6 = src.gatewayIpv6 ?? "";
  draft.dnsText = src.dnsServers.join(", ");
}

watch(
  () => [props.open, props.iface] as const,
  ([isOpen]) => {
    if (isOpen) populateFromInterface();
  },
  { immediate: true },
);

function handleSubmit(): void {
  if (!props.iface) return;
  const err = validateNicFormDraft({
    isUp: draft.isUp,
    mtu: draft.mtu,
    ipv4Mode: draft.ipv4Mode,
    staticIpv4Text: draft.staticIpv4Text,
    gatewayIpv4: draft.gatewayIpv4,
    ipv6Mode: draft.ipv6Mode,
    staticIpv6Text: draft.staticIpv6Text,
    gatewayIpv6: draft.gatewayIpv6,
    dnsText: draft.dnsText,
    isSoleManagementInterface: props.isSoleManagementInterface,
  });
  if (err) {
    emit("validation-error", err);
    return;
  }

  emit("submit", props.iface.name, {
    isUp: draft.isUp,
    mtu: Number(draft.mtu.trim()),
    ipv4Mode: draft.ipv4Mode,
    staticIpv4Cidrs: draft.ipv4Mode === "static" ? splitTokenList(draft.staticIpv4Text) : [],
    gatewayIpv4:
      draft.ipv4Mode === "static" && draft.gatewayIpv4.trim() ? draft.gatewayIpv4.trim() : null,
    ipv6Mode: draft.ipv6Mode,
    staticIpv6Cidrs: draft.ipv6Mode === "static" ? splitTokenList(draft.staticIpv6Text) : [],
    gatewayIpv6:
      draft.ipv6Mode === "static" && draft.gatewayIpv6.trim() ? draft.gatewayIpv6.trim() : null,
    dnsServers: splitTokenList(draft.dnsText),
    requireConfirm: true,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('nicModalTitle', { name: iface?.name ?? '' })"
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    @cancel="emit('cancel')"
    @reset="populateFromInterface"
    @confirm="handleSubmit"
  >
    <div class="hn-form-grid">
      <div class="hn-field hn-span-all">
        <SquareSwitch
          v-model="draft.isUp"
          :label="t('nicLinkSwitchLabel')"
          :show-status="true"
          :disabled="busy || (isSoleManagementInterface && draft.isUp)"
        />
        <small v-if="isSoleManagementInterface" class="hn-field-hint">
          {{ t("nicSoleMgmtDisableHint") }}
        </small>
      </div>

      <label class="hn-field">
        <span>{{ t("fieldMtu") }}</span>
        <input
          v-model="draft.mtu"
          type="number"
          min="576"
          max="9216"
          class="hn-mono hn-num"
          :disabled="busy"
        />
      </label>

      <label class="hn-field">
        <span>{{ t("fieldIpv4Mode") }}</span>
        <select v-model="draft.ipv4Mode" :disabled="busy" data-testid="nic-ipv4-mode-select">
          <option value="dhcp">{{ t("modeDhcp") }}</option>
          <option value="static">{{ t("modeStatic") }}</option>
        </select>
      </label>

      <template v-if="draft.ipv4Mode === 'static'">
        <label class="hn-field hn-span-all">
          <span>{{ t("nicIpv4CidrsLabel") }}</span>
          <textarea
            v-model="draft.staticIpv4Text"
            rows="2"
            class="hn-mono"
            placeholder="192.168.1.10/24"
            :disabled="busy"
            data-testid="nic-static-ipv4-input"
          />
        </label>

        <label class="hn-field hn-span-all">
          <span>{{ t("fieldGatewayIpv4") }}</span>
          <input
            v-model="draft.gatewayIpv4"
            type="text"
            class="hn-mono"
            placeholder="192.168.1.1"
            :disabled="busy"
          />
        </label>
      </template>

      <label class="hn-field">
        <span>IPv6</span>
        <select v-model="draft.ipv6Mode" :disabled="busy">
          <option value="auto">{{ t("ipv6ModeAuto") }}</option>
          <option value="static">{{ t("ipv6ModeStatic") }}</option>
          <option value="disabled">{{ t("ipv6ModeDisabled") }}</option>
        </select>
      </label>

      <label class="hn-field">
        <span>{{ t("nicDnsLabel") }}</span>
        <input
          v-model="draft.dnsText"
          type="text"
          class="hn-mono"
          placeholder="223.5.5.5, 1.1.1.1"
          :disabled="busy"
          data-testid="nic-dns-input"
        />
      </label>

      <template v-if="draft.ipv6Mode === 'static'">
        <label class="hn-field hn-span-all">
          <span>{{ t("nicIpv6CidrsLabel") }}</span>
          <textarea
            v-model="draft.staticIpv6Text"
            rows="2"
            class="hn-mono"
            placeholder="2001:db8::10/64"
            :disabled="busy"
          />
        </label>

        <label class="hn-field hn-span-all">
          <span>{{ t("fieldGatewayIpv6") }}</span>
          <input
            v-model="draft.gatewayIpv6"
            type="text"
            class="hn-mono"
            placeholder="2001:db8::1"
            :disabled="busy"
          />
        </label>
      </template>

      <div class="hn-hint-box hn-span-all">
        <ShieldAlert :size="16" aria-hidden="true" />
        <span>{{ t("nicRollbackNotice", { backend: effectiveBackendLabel }) }}</span>
      </div>
    </div>
  </FormModal>
</template>
