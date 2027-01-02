<script setup lang="ts">
import type { DesktopGatewaySecretOption } from "@mistyberry/desktop-sdk";
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import {
  getAcmeChallengeTypes,
  getAcmeDnsProviders,
  getAcmeProviders,
  getLoadBalancingPolicies,
} from "../definitions/constants";
import { acmeCertInput, siteDraft, siteInput, splitList } from "../definitions/fields";
import type {
  Certificate,
  Dialog,
  SaveSitePayload,
  SiteDraft,
  SiteEditorAutoAcme,
} from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  dialog: Extract<Dialog, { kind: "site" }>;
  certificates: Certificate[];
  secretOptions: DesktopGatewaySecretOption[];
  busy: boolean;
}>();
const emit = defineEmits<{
  save: [payload: SaveSitePayload];
  error: [message: string];
  close: [];
}>();
type Section = "basic" | "upstream" | "tls" | "security";

const initial = siteDraft(props.dialog.site, props.dialog.intent);
const section = ref<Section>("basic");
const draft = ref<SiteDraft>(cloneDraft(initial));
const aliasesText = ref(initial.domainAliases.join(", "));
const extraUpstreamsText = ref(initial.extraUpstreams.join("\n"));
const allowCidrsText = ref(initial.allowCidrs.join("\n"));
const denyCidrsText = ref(initial.denyCidrs.join("\n"));
const corsOriginsText = ref((initial.cors.allowOrigins ?? []).join(", "));
const corsMethodsText = ref((initial.cors.allowMethods ?? []).join(", "));
const corsHeadersText = ref((initial.cors.allowHeaders ?? []).join(", "));
const autoAcme = ref<SiteEditorAutoAcme>({
  enabled: false,
  email: "",
  provider: "letsencrypt",
  challengeType: "http-01",
  dnsProvider: "cloudflare",
  dnsSecretReference: "",
  autoRenew: true,
  renewBeforeDays: 30,
});
const routeUpstreamsTexts = ref(initial.routes.map((r) => r.upstreams.join(", ")));

const loadBalancingPolicies = computed(() => getLoadBalancingPolicies());
const acmeProviders = computed(() => getAcmeProviders());
const acmeChallengeTypes = computed(() => getAcmeChallengeTypes());
const acmeDnsProviders = computed(() => getAcmeDnsProviders());

function cloneDraft(source: SiteDraft): SiteDraft {
  return {
    ...source,
    domainAliases: [...source.domainAliases],
    extraUpstreams: [...source.extraUpstreams],
    allowCidrs: [...source.allowCidrs],
    denyCidrs: [...source.denyCidrs],
    cors: {
      ...source.cors,
      allowOrigins: [...(source.cors.allowOrigins ?? [])],
      allowMethods: [...(source.cors.allowMethods ?? [])],
      allowHeaders: [...(source.cors.allowHeaders ?? [])],
    },
    requestHeaders: source.requestHeaders.map((h) => ({ ...h })),
    responseHeaders: source.responseHeaders.map((h) => ({ ...h })),
    routes: source.routes.map((r) => ({
      pathPrefix: r.pathPrefix,
      upstreams: [...r.upstreams],
      stripPrefix: Boolean(r.stripPrefix),
      enableWebSocket: r.enableWebSocket ?? true,
      disableBuffering: Boolean(r.disableBuffering),
    })),
  };
}

function toggleTls() {
  if (draft.value.enableTls && draft.value.listenPort === 80) draft.value.listenPort = 443;
  else if (!draft.value.enableTls && draft.value.listenPort === 443) draft.value.listenPort = 80;
}

function addRoute() {
  draft.value.routes.push({
    pathPrefix: "/api",
    upstreams: [],
    stripPrefix: false,
    enableWebSocket: true,
    disableBuffering: false,
  });
  routeUpstreamsTexts.value.push("");
}
function removeRoute(index: number) {
  draft.value.routes.splice(index, 1);
  routeUpstreamsTexts.value.splice(index, 1);
}
function addHeader(kind: "requestHeaders" | "responseHeaders") {
  draft.value[kind].push({ name: "", value: "" });
}
function removeHeader(kind: "requestHeaders" | "responseHeaders", index: number) {
  draft.value[kind].splice(index, 1);
}

function reset() {
  draft.value = cloneDraft(initial);
  aliasesText.value = initial.domainAliases.join(", ");
  extraUpstreamsText.value = initial.extraUpstreams.join("\n");
  allowCidrsText.value = initial.allowCidrs.join("\n");
  denyCidrsText.value = initial.denyCidrs.join("\n");
  corsOriginsText.value = (initial.cors.allowOrigins ?? []).join(", ");
  corsMethodsText.value = (initial.cors.allowMethods ?? []).join(", ");
  corsHeadersText.value = (initial.cors.allowHeaders ?? []).join(", ");
  routeUpstreamsTexts.value = initial.routes.map((r) => r.upstreams.join(", "));
  autoAcme.value = {
    enabled: false,
    email: "",
    provider: "letsencrypt",
    challengeType: "http-01",
    dnsProvider: "cloudflare",
    dnsSecretReference: "",
    autoRenew: true,
    renewBeforeDays: 30,
  };
}

function submit() {
  try {
    const merged: SiteDraft = {
      ...draft.value,
      domainAliases: splitList(aliasesText.value),
      extraUpstreams: splitList(extraUpstreamsText.value),
      allowCidrs: splitList(allowCidrsText.value),
      denyCidrs: splitList(denyCidrsText.value),
      cors: {
        ...draft.value.cors,
        allowOrigins: splitList(corsOriginsText.value),
        allowMethods: splitList(corsMethodsText.value),
        allowHeaders: splitList(corsHeadersText.value),
      },
      routes: draft.value.routes.map((route, idx) => ({
        pathPrefix: route.pathPrefix,
        upstreams: splitList(routeUpstreamsTexts.value[idx] ?? ""),
        stripPrefix: Boolean(route.stripPrefix),
        enableWebSocket: route.enableWebSocket ?? true,
        disableBuffering: Boolean(route.disableBuffering),
      })),
    };
    const validatedSite = siteInput(merged);
    if (validatedSite.enableTls && autoAcme.value.enabled) {
      const domains = [validatedSite.domain, ...validatedSite.domainAliases];
      const acme = acmeCertInput({
        name: t("siteAutoCertSuffix", { name: validatedSite.name }),
        domainsText: domains.join(", "),
        email: autoAcme.value.email,
        provider: autoAcme.value.provider,
        challengeType: autoAcme.value.challengeType,
        dnsProvider: autoAcme.value.dnsProvider,
        dnsSecretReference: autoAcme.value.dnsSecretReference,
        autoRenew: autoAcme.value.autoRenew,
        renewBeforeDays: autoAcme.value.renewBeforeDays,
      });
      emit("save", { draft: validatedSite, autoAcme: acme });
      return;
    }
    emit("save", { draft: validatedSite });
  } catch (cause) {
    emit("error", cause instanceof Error && cause.message ? cause.message : t("checkInputConfig"));
  }
}
</script>

<template>
  <FormModal
    open
    class="site-editor"
    :title="dialog.site ? t('siteTitleEdit') : t('siteTitleCreate')"
    :busy="busy"
    @cancel="emit('close')"
    @confirm="submit"
    @reset="reset"
  >
    <nav class="modal-tabs" :aria-label="t('siteSectionsAria')">
      <button
        type="button"
        :aria-current="section === 'basic' ? 'page' : undefined"
        @click="section = 'basic'"
      >
        {{ t("siteSectionBasic") }}
      </button>
      <button
        type="button"
        :aria-current="section === 'upstream' ? 'page' : undefined"
        @click="section = 'upstream'"
      >
        {{ t("siteSectionUpstream") }}
      </button>
      <button
        type="button"
        :aria-current="section === 'tls' ? 'page' : undefined"
        @click="section = 'tls'"
      >
        {{ t("siteSectionTls") }}
      </button>
      <button
        type="button"
        :aria-current="section === 'security' ? 'page' : undefined"
        @click="section = 'security'"
      >
        {{ t("siteSectionSecurity") }}
      </button>
    </nav>

    <fieldset class="desktop-form-grid" :disabled="busy">
      <template v-if="section === 'basic'">
        <label class="field">
          {{ t("colSiteName") }}
          <input
            v-model="draft.name"
            maxlength="128"
            required
            :placeholder="t('placeholderSiteName')"
          />
        </label>
        <label class="field">
          {{ t("fieldPrimaryDomain") }}
          <input
            v-model="draft.domain"
            maxlength="253"
            required
            placeholder="app.example.com"
            spellcheck="false"
          />
        </label>
        <label class="field span-all">
          {{ t("fieldDomainAliases") }}
          <textarea
            v-model="aliasesText"
            rows="2"
            spellcheck="false"
            placeholder="www.example.com, api.example.com"
          />
        </label>
        <label class="field">
          {{ t("fieldListenPort") }}
          <input v-model.number="draft.listenPort" type="number" min="1" max="65535" required />
        </label>
        <label class="check self-end">
          <input v-model="draft.enabled" type="checkbox" />{{ t("fieldEnableSite") }}
        </label>
        <label class="field span-all">
          {{ t("fieldDescription") }}
          <textarea v-model="draft.description" maxlength="1024" rows="2" />
        </label>
      </template>

      <template v-else-if="section === 'upstream'">
        <label class="field">
          {{ t("fieldPrimaryUpstream") }}
          <input
            v-model="draft.upstreamUrl"
            maxlength="512"
            type="url"
            required
            placeholder="http://127.0.0.1:3000"
            spellcheck="false"
          />
        </label>
        <label class="field">
          {{ t("fieldLbPolicy") }}
          <select v-model="draft.loadBalancingPolicy">
            <option v-for="item in loadBalancingPolicies" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <label class="field span-all">
          {{ t("fieldExtraUpstreams") }}
          <textarea
            v-model="extraUpstreamsText"
            rows="2"
            spellcheck="false"
            placeholder="http://127.0.0.1:3001&#10;http://127.0.0.1:3002"
          />
        </label>
        <label class="field">
          {{ t("fieldConnectTimeout") }}
          <input
            v-model.number="draft.connectTimeoutSeconds"
            type="number"
            min="1"
            max="300"
            required
          />
        </label>
        <label class="field">
          {{ t("fieldReadWriteTimeout") }}
          <input
            v-model.number="draft.readWriteTimeoutSeconds"
            type="number"
            min="1"
            max="3600"
            required
          />
        </label>
        <label class="check">
          <input v-model="draft.preserveHostHeader" type="checkbox" />{{ t("fieldPreserveHost") }}
        </label>
        <label class="check">
          <input v-model="draft.tlsSkipVerify" type="checkbox" />{{ t("fieldTlsSkipVerify") }}
        </label>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>{{ t("subRoutesTitle") }}</span>
            <button type="button" class="button compact" @click="addRoute">
              <AppIcon name="lucide:plus" :size="14" />{{ t("addSubRoute") }}
            </button>
          </div>
          <p v-if="!draft.routes.length" class="hint">{{ t("noSubRoutesHint") }}</p>
          <div v-for="(route, idx) in draft.routes" :key="idx" class="route-row">
            <input
              v-model="route.pathPrefix"
              class="prefix-input"
              placeholder="/api"
              spellcheck="false"
            />
            <input
              v-model="routeUpstreamsTexts[idx]"
              class="upstream-input"
              placeholder="http://127.0.0.1:4000, http://127.0.0.1:4001"
              spellcheck="false"
            />
            <label class="check compact-check">
              <input v-model="route.stripPrefix" type="checkbox" />{{ t("fieldStripPrefix") }}
            </label>
            <label class="check compact-check">
              <input v-model="route.enableWebSocket" type="checkbox" />WS
            </label>
            <label class="check compact-check">
              <input v-model="route.disableBuffering" type="checkbox" />{{ t("fieldZeroBuffer") }}
            </label>
            <button
              type="button"
              class="button icon-only"
              :aria-label="t('removeSubRoute')"
              @click="removeRoute(idx)"
            >
              <AppIcon name="lucide:trash-2" :size="14" />
            </button>
          </div>
        </div>
      </template>

      <template v-else-if="section === 'tls'">
        <label class="check">
          <input v-model="draft.enableTls" type="checkbox" @change="toggleTls" />{{
            t("fieldEnableTls")
          }}
        </label>
        <label class="check">
          <input v-model="draft.forceHttps" :disabled="!draft.enableTls" type="checkbox" />{{
            t("fieldForceHttps")
          }}
        </label>
        <label class="check">
          <input v-model="draft.enableHttp3" :disabled="!draft.enableTls" type="checkbox" />{{
            t("fieldEnableHttp3")
          }}
        </label>
        <label class="check">
          <input v-model="draft.enableHsts" :disabled="!draft.enableTls" type="checkbox" />{{
            t("fieldEnableHsts")
          }}
        </label>
        <template v-if="draft.enableTls">
          <label class="check span-all">
            <input v-model="autoAcme.enabled" type="checkbox" />
            {{ t("fieldAutoAcmeOnSave") }}
          </label>
          <template v-if="autoAcme.enabled">
            <label class="field">
              {{ t("fieldContactEmail") }}
              <input
                v-model="autoAcme.email"
                type="email"
                maxlength="254"
                placeholder="ops@example.com"
              />
            </label>
            <label class="field">
              {{ t("fieldCaEnv") }}
              <select v-model="autoAcme.provider">
                <option v-for="item in acmeProviders" :key="item.id" :value="item.id">
                  {{ item.label }}
                </option>
              </select>
            </label>
            <label class="field">
              {{ t("fieldChallengeType") }}
              <select v-model="autoAcme.challengeType">
                <option v-for="item in acmeChallengeTypes" :key="item.id" :value="item.id">
                  {{ item.label }}
                </option>
              </select>
            </label>
            <label class="field">
              {{ t("fieldRenewBeforeDays") }}
              <input v-model.number="autoAcme.renewBeforeDays" type="number" min="1" max="89" />
            </label>
            <template v-if="autoAcme.challengeType === 'dns-01'">
              <label class="field">
                {{ t("fieldDnsProvider") }}
                <select v-model="autoAcme.dnsProvider">
                  <option v-for="item in acmeDnsProviders" :key="item.id" :value="item.id">
                    {{ item.label }}
                  </option>
                </select>
              </label>
              <label class="field">
                {{ t("fieldSecretRef") }}
                <input
                  v-model="autoAcme.dnsSecretReference"
                  list="site-acme-secrets"
                  placeholder="secrets/dns/cloudflare"
                  spellcheck="false"
                />
                <datalist id="site-acme-secrets">
                  <option
                    v-for="item in secretOptions"
                    :key="item.reference"
                    :value="item.reference"
                  >
                    {{ item.label }}
                  </option>
                </datalist>
              </label>
            </template>
          </template>
          <label v-else class="field span-all">
            {{ t("fieldBindExistingCert") }}
            <select v-model="draft.certificateId">
              <option :value="null">{{ t("certUnbound") }}</option>
              <option v-for="cert in certificates" :key="cert.id" :value="cert.id">
                {{ cert.name }}{{ cert.sourceKind === "acme" ? t("certSuffixAcme") : ""
                }}{{ cert.isExpired ? t("certSuffixExpired") : "" }}
              </option>
            </select>
          </label>
        </template>
      </template>

      <template v-else>
        <label class="field">
          {{ t("fieldMaxBodyMb") }}
          <input v-model.number="draft.maxBodySizeMb" max="65536" type="number" min="1" required />
        </label>
        <div class="check-group">
          <label class="check">
            <input v-model="draft.enableWebSocket" type="checkbox" />{{ t("fieldEnableWs") }}
          </label>
          <label class="check">
            <input v-model="draft.disableBuffering" type="checkbox" />{{ t("fieldSseZeroBuffer") }}
          </label>
          <label class="check">
            <input v-model="draft.enableCompression" type="checkbox" />{{ t("fieldCompression") }}
          </label>
        </div>
        <label class="field">
          {{ t("fieldAllowCidrs") }}
          <textarea
            v-model="allowCidrsText"
            rows="2"
            spellcheck="false"
            placeholder="10.0.0.0/8&#10;192.168.1.0/24"
          />
        </label>
        <label class="field">
          {{ t("fieldDenyCidrs") }}
          <textarea
            v-model="denyCidrsText"
            rows="2"
            spellcheck="false"
            placeholder="203.0.113.0/24"
          />
        </label>
        <label class="check span-all">
          <input v-model="draft.cors.enabled" type="checkbox" />{{ t("fieldEnableCors") }}
        </label>
        <template v-if="draft.cors.enabled">
          <label class="field">
            {{ t("fieldCorsOrigins") }}
            <input
              v-model="corsOriginsText"
              :placeholder="t('placeholderCorsOrigins')"
              spellcheck="false"
            />
          </label>
          <label class="field">
            {{ t("fieldCorsMethods") }}
            <input
              v-model="corsMethodsText"
              placeholder="GET, POST, PUT, DELETE, OPTIONS"
              spellcheck="false"
            />
          </label>
          <label class="field">
            {{ t("fieldCorsHeaders") }}
            <input
              v-model="corsHeadersText"
              placeholder="Authorization, Content-Type"
              spellcheck="false"
            />
          </label>
          <label class="check self-end">
            <input v-model="draft.cors.allowCredentials" type="checkbox" />{{
              t("fieldCorsCredentials")
            }}
          </label>
        </template>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>{{ t("customReqHeaders") }}</span>
            <button type="button" class="button compact" @click="addHeader('requestHeaders')">
              <AppIcon name="lucide:plus" :size="14" />{{ t("addBtn") }}
            </button>
          </div>
          <div v-for="(header, idx) in draft.requestHeaders" :key="'req-' + idx" class="header-row">
            <input v-model="header.name" placeholder="X-Real-Service" spellcheck="false" />
            <input v-model="header.value" placeholder="mistyberry" spellcheck="false" />
            <button
              type="button"
              class="button icon-only"
              :aria-label="t('removeReqHeader')"
              @click="removeHeader('requestHeaders', idx)"
            >
              <AppIcon name="lucide:trash-2" :size="14" />
            </button>
          </div>
        </div>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>{{ t("customResHeaders") }}</span>
            <button type="button" class="button compact" @click="addHeader('responseHeaders')">
              <AppIcon name="lucide:plus" :size="14" />{{ t("addBtn") }}
            </button>
          </div>
          <div
            v-for="(header, idx) in draft.responseHeaders"
            :key="'res-' + idx"
            class="header-row"
          >
            <input v-model="header.name" placeholder="X-Frame-Options" spellcheck="false" />
            <input v-model="header.value" placeholder="SAMEORIGIN" spellcheck="false" />
            <button
              type="button"
              class="button icon-only"
              :aria-label="t('removeResHeader')"
              @click="removeHeader('responseHeaders', idx)"
            >
              <AppIcon name="lucide:trash-2" :size="14" />
            </button>
          </div>
        </div>
      </template>
    </fieldset>
  </FormModal>
</template>
