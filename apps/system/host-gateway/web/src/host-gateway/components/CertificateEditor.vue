<script setup lang="ts">
import type { DesktopGatewaySecretOption } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import {
  getAcmeChallengeTypes,
  getAcmeDnsProviders,
  getAcmeProviders,
} from "../definitions/constants";
import { acmeCertInput, pemInput, selfSignedInput } from "../definitions/fields";
import type {
  AcmeChallengeType,
  AcmeDnsProvider,
  AcmeIssueInput,
  AcmeProvider,
  CertificateDialogKind,
} from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  mode: CertificateDialogKind;
  secretOptions: DesktopGatewaySecretOption[];
  busy: boolean;
}>();
const emit = defineEmits<{
  acme: [input: AcmeIssueInput];
  generate: [input: ReturnType<typeof selfSignedInput>];
  importPem: [input: ReturnType<typeof pemInput>];
  error: [message: string];
  close: [];
}>();

const initial = {
  name: "",
  san: "",
  validityDays: 365,
  certificatePem: "",
  privateKeyPem: "",
  email: "",
  provider: "letsencrypt" as AcmeProvider,
  challengeType: "http-01" as AcmeChallengeType,
  dnsProvider: "cloudflare" as AcmeDnsProvider,
  dnsSecretReference: "",
  autoRenew: true,
  renewBeforeDays: 30,
};
const draft = ref({ ...initial });
const acmeProviders = computed(() => getAcmeProviders());
const acmeChallengeTypes = computed(() => getAcmeChallengeTypes());
const acmeDnsProviders = computed(() => getAcmeDnsProviders());

const title = computed(() => {
  if (props.mode === "acme") return t("certTitleAcme");
  if (props.mode === "import") return t("certTitleImport");
  return t("certTitleSelfSigned");
});
const confirmText = computed(() => {
  if (props.mode === "acme") return t("certConfirmAcme");
  if (props.mode === "import") return t("certConfirmImport");
  return t("certConfirmGenerate");
});

function submit() {
  const d = draft.value;
  try {
    if (props.mode === "acme") {
      emit(
        "acme",
        acmeCertInput({
          name: d.name,
          domainsText: d.san,
          email: d.email,
          provider: d.provider,
          challengeType: d.challengeType,
          dnsProvider: d.dnsProvider,
          dnsSecretReference: d.dnsSecretReference,
          autoRenew: d.autoRenew,
          renewBeforeDays: d.renewBeforeDays,
        }),
      );
    } else if (props.mode === "import") {
      emit("importPem", pemInput(d.name, d.certificatePem, d.privateKeyPem));
    } else {
      emit("generate", selfSignedInput(d.name, d.san, d.validityDays));
    }
  } catch (cause) {
    emit("error", cause instanceof Error && cause.message ? cause.message : t("checkInput"));
  }
}

function reset() {
  draft.value = { ...initial };
}
</script>

<template>
  <FormModal
    open
    class="cert-editor"
    :title="title"
    :confirm-text="confirmText"
    :busy="busy"
    @cancel="emit('close')"
    @confirm="submit"
    @reset="reset"
  >
    <fieldset :class="mode === 'acme' ? 'desktop-form-grid' : 'fields'" :disabled="busy">
      <label class="field">
        {{ t("fieldCertName") }}
        <input
          v-model="draft.name"
          maxlength="128"
          required
          :placeholder="t('placeholderCertName')"
        />
      </label>
      <template v-if="mode === 'acme'">
        <label class="field">
          {{ t("fieldContactEmail") }}
          <input
            v-model="draft.email"
            type="email"
            maxlength="254"
            required
            placeholder="ops@example.com"
          />
        </label>
        <label class="field span-all">
          {{ t("fieldDomainsList") }}
          <textarea
            v-model="draft.san"
            rows="2"
            required
            spellcheck="false"
            :placeholder="
              draft.challengeType === 'dns-01'
                ? 'example.com, *.example.com'
                : 'app.example.com, www.example.com'
            "
          />
        </label>
        <label class="field">
          {{ t("fieldCaEnv") }}
          <select v-model="draft.provider">
            <option v-for="item in acmeProviders" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <label class="field">
          {{ t("fieldChallengeType") }}
          <select v-model="draft.challengeType">
            <option v-for="item in acmeChallengeTypes" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <template v-if="draft.challengeType === 'dns-01'">
          <label class="field">
            {{ t("fieldDnsProvider") }}
            <select v-model="draft.dnsProvider">
              <option v-for="item in acmeDnsProviders" :key="item.id" :value="item.id">
                {{ item.label }}
              </option>
            </select>
          </label>
          <label class="field">
            {{ t("fieldSecretRef") }}
            <input
              v-model="draft.dnsSecretReference"
              list="mistyberry-gateway-secrets"
              maxlength="256"
              required
              spellcheck="false"
              placeholder="secrets/dns/cloudflare"
            />
            <datalist id="mistyberry-gateway-secrets">
              <option v-for="item in secretOptions" :key="item.reference" :value="item.reference">
                {{ item.label }}
              </option>
            </datalist>
          </label>
        </template>
        <label class="check">
          <input v-model="draft.autoRenew" type="checkbox" />
          {{ t("fieldAutoRenewByTasks") }}
        </label>
        <label class="field">
          {{ t("fieldRenewBeforeDays") }}
          <input
            v-model.number="draft.renewBeforeDays"
            type="number"
            min="1"
            max="89"
            :disabled="!draft.autoRenew"
            required
          />
        </label>
        <small class="span-all">
          {{ draft.challengeType === "dns-01" ? t("hintDns01") : t("hintHttp01") }}
        </small>
      </template>
      <template v-else-if="mode === 'import'">
        <label class="field">
          {{ t("fieldCertPem") }}
          <textarea
            v-model="draft.certificatePem"
            class="pem"
            rows="5"
            required
            spellcheck="false"
            autocomplete="off"
            placeholder="-----BEGIN CERTIFICATE-----"
          />
        </label>
        <label class="field">
          {{ t("fieldPrivateKeyPem") }}
          <textarea
            v-model="draft.privateKeyPem"
            class="pem"
            rows="5"
            required
            spellcheck="false"
            autocomplete="off"
            placeholder="-----BEGIN PRIVATE KEY-----"
          />
        </label>
        <small>{{ t("hintImportPem") }}</small>
      </template>
      <template v-else>
        <label class="field">
          {{ t("fieldSanDomainsOrIp") }}
          <textarea
            v-model="draft.san"
            rows="3"
            required
            spellcheck="false"
            placeholder="app.example.com, localhost, 127.0.0.1"
          />
        </label>
        <small>{{ t("hintSelfSigned") }}</small>
        <label class="field">
          {{ t("fieldValidityDays") }}
          <input v-model.number="draft.validityDays" type="number" min="1" max="3650" required />
        </label>
      </template>
    </fieldset>
  </FormModal>
</template>
