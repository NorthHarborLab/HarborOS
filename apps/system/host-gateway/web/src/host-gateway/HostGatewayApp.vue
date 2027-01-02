<script setup lang="ts">
import {
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  type AppNavItem,
  type DesktopGenerateSelfSignedCertInput,
  type DesktopImportTlsCertInput,
  type DesktopOpenParams,
  type DesktopOpenProxyPortIntent,
} from "@mistyberry/desktop-sdk";
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import AppLoadingOverlay from "@mistyberry/desktop-sdk/ui/AppLoadingOverlay.vue";
import AppSidebarLayout from "@mistyberry/desktop-sdk/ui/AppSidebarLayout.vue";
import EmptyState from "@mistyberry/desktop-sdk/ui/EmptyState.vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { applyConfig, buildConfirmationPrompt, confirmChange, gatewayError, saveSite } from "./api";
import CertificateEditor from "./components/CertificateEditor.vue";
import CertificatesGrid from "./components/CertificatesGrid.vue";
import ConfigPreview from "./components/ConfigPreview.vue";
import GatewayToolbar from "./components/GatewayToolbar.vue";
import RenewalScheduleModal from "./components/RenewalScheduleModal.vue";
import SiteEditor from "./components/SiteEditor.vue";
import SitesGrid from "./components/SitesGrid.vue";
import { engineLabel } from "./definitions/constants";
import { proxyIntent } from "./definitions/fields";
import { gatewayPermissions } from "./definitions/permissions";
import type {
  AcmeIssueInput,
  Certificate,
  Confirmation,
  Dialog,
  Engine,
  Overview,
  SaveSitePayload,
  Site,
  Tab,
} from "./definitions/types";
import { t } from "./i18n";

type EditorDialog = Exclude<Dialog, Confirmation>;

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const api = client.hostGateway;
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });

const overview = shallowRef<Overview>();
const pageError = ref("");
const tab = ref<Tab>("sites");
const navCollapsed = ref(false);
const previewSiteId = ref<string>();
const selectedEngine = ref<Engine>();
const engine = computed(() => selectedEngine.value ?? overview.value?.preferredEngine ?? "builtin");
const managePermission = ref(false);
const canManage = computed(() => managePermission.value && overview.value?.canManage === true);
const dialog = shallowRef<EditorDialog>();
const scheduleOpen = ref(false);
const saving = ref(false);
const refreshing = ref(false);
const confirming = ref(false);
const busy = computed(() => saving.value || refreshing.value || confirming.value);

useWindowSettings(client, {
  enabled: () => Boolean(overview.value),
  open: scheduleOpen,
  label: () => t("windowSettingsSchedule"),
});

let generation = 0;
let initialized = false;
let pending: DesktopOpenProxyPortIntent | undefined;

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "sites",
    label: t("tabSites"),
    icon: "lucide:globe",
    badge: overview.value?.sites.length,
    disabled: busy.value,
  },
  {
    id: "certificates",
    label: t("tabCertificates"),
    icon: "lucide:shield-check",
    badge: overview.value?.certificates.length,
    disabled: busy.value,
  },
  {
    id: "preview",
    label: t("tabPreview"),
    icon: "lucide:file-code-2",
    disabled: busy.value,
  },
]);

function notifySuccess(message: string) {
  void feedback.tip.success(message);
}

function notifyFailure(message: string) {
  void feedback.tip.error(message);
}

function open(value: Dialog) {
  if (!canManage.value || busy.value || dialog.value) return;
  if ("target" in value) {
    void promptConfirmation(value);
    return;
  }
  dialog.value = value;
}

function handleIntent(params?: DesktopOpenParams | null) {
  const intent = proxyIntent(params);
  if (!intent) return;
  pending = intent;
  consumeIntent();
}

function consumeIntent() {
  if (!pending || !overview.value || busy.value || dialog.value) return;
  if (canManage.value) open({ kind: "site", intent: pending });
  else void feedback.tip.error(t("noCreateSitePermission"));
  pending = undefined;
}

function close() {
  dialog.value = undefined;
  void nextTick(consumeIntent);
}

async function refresh() {
  const request = ++generation;
  refreshing.value = true;
  pageError.value = "";
  const release = loading.start(t("loadingGateway"));
  try {
    const rights = await gatewayPermissions(client);
    if (request !== generation) return;
    if (!rights.read) throw new Error(t("noReadPermission"));
    const data = await api.overview();
    if (request !== generation) return;
    managePermission.value = rights.manage;
    overview.value = data;
    if (!canManage.value) close();
  } catch (cause) {
    if (request !== generation) return;
    const text = gatewayError(cause);
    overview.value = undefined;
    scheduleOpen.value = false;
    close();
    pageError.value = text;
    await feedback.tip.error(text);
  } finally {
    release();
    if (request === generation) {
      refreshing.value = false;
      consumeIntent();
    }
  }
}

function onSelectTab(next: string) {
  if (next === "sites" || next === "certificates" || next === "preview") {
    selectTab(next);
  }
}

function selectTab(next: Tab) {
  if (busy.value) return;
  if (next === "preview") {
    previewSiteId.value = undefined;
    tab.value = "preview";
  } else {
    tab.value = next;
  }
}

function showPreview(site?: Site) {
  previewSiteId.value = site?.id;
  if (tab.value === "preview") void refresh();
  tab.value = "preview";
}

async function write(operation: () => Promise<string>, destination?: Tab) {
  if (!canManage.value || busy.value) return;
  const importing = dialog.value?.kind === "import";
  saving.value = true;
  try {
    const message = await operation();
    close();
    if (destination) tab.value = destination;
    await feedback.tip.success(message);
    await refresh();
  } catch (cause) {
    await feedback.tip.error(gatewayError(cause, importing));
  } finally {
    saving.value = false;
    consumeIntent();
  }
}

function submitSite(payload: SaveSitePayload) {
  const current = dialog.value;
  if (current?.kind !== "site") return;
  void write(async () => {
    let draft = payload.draft;
    if (payload.autoAcme) {
      const issued = await api.issueAcme(payload.autoAcme);
      draft = { ...draft, certificateId: issued.id };
    }
    await saveSite(api, draft, current.site);
    const targetEngine = engineLabel(engine.value);
    return payload.autoAcme
      ? t("siteSavedWithAcme", { engine: targetEngine })
      : t("siteSaved", { engine: targetEngine });
  }, "sites");
}

function issueAcme(input: AcmeIssueInput) {
  void write(async () => {
    await api.issueAcme(input);
    return t("acmeIssued");
  }, "certificates");
}

function renewCertificate(cert: Certificate) {
  void write(async () => {
    await api.renewCertificate(cert.id, cert.version);
    return t("certRenewed", { name: cert.name });
  }, "certificates");
}

function generate(input: DesktopGenerateSelfSignedCertInput) {
  void write(async () => {
    await api.generateSelfSigned(input);
    return t("selfSignedGenerated");
  }, "certificates");
}

function importPem(input: DesktopImportTlsCertInput) {
  void write(async () => {
    await api.importCertificate(input);
    return t("certImported");
  }, "certificates");
}

function apply() {
  void write(() => applyConfig(client, engine.value, () => canManage.value));
}

async function promptConfirmation(action: Confirmation) {
  if (!canManage.value || busy.value || dialog.value) return;
  const spec = buildConfirmationPrompt(action);
  confirming.value = true;
  let approved = false;
  try {
    const result = await feedback.message.confirm({
      type: spec.destructive ? "warning" : "question",
      title: spec.title,
      content: spec.content,
      buttons: [
        { id: "cancel", label: spec.cancelLabel, variant: "secondary", autofocus: true },
        {
          id: "confirm",
          label: spec.confirmLabel,
          variant: spec.destructive ? "danger" : "primary",
        },
      ],
    });
    approved = result.buttonId === "confirm";
  } catch (cause) {
    await feedback.notifyError(cause, gatewayError(cause));
  } finally {
    confirming.value = false;
  }
  if (approved) {
    await write(() => confirmChange(api, action));
  }
}

async function packages() {
  try {
    await client.window.open("host-packages");
  } catch (cause) {
    await feedback.notifyError(cause, gatewayError(cause));
  }
}

const stopPermissions = client.on("permissions-changed", () => {
  managePermission.value = false;
  overview.value = undefined;
  scheduleOpen.value = false;
  close();
  void refresh();
});
const stopIntent = client.onWindowOpened(handleIntent);

async function connect() {
  pageError.value = "";
  const release = loading.start(t("loadingGateway"));
  try {
    const context = await client.ready();
    theme.initialize(context);
    if (!initialized && !pending) handleIntent(context.params);
    initialized = true;
    await refresh();
  } catch (cause) {
    const text = gatewayError(cause);
    pageError.value = text;
    await feedback.notifyError(cause, text);
  } finally {
    release();
  }
}

onMounted(connect);
onBeforeUnmount(() => {
  generation++;
  stopIntent();
  stopPermissions();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="gateway">
    <template v-if="overview">
      <AppSidebarLayout
        :model-value="tab"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :loading="loading.visible.value"
        :loading-text="t('loadingGateway')"
        :aria-label="t('navAriaLabel')"
        :content-padding="false"
        persistence-key="host-gateway.sidebar"
        @update:model-value="onSelectTab"
      >
        <template #sidebar-footer="{ collapsed }">
          <div class="gateway-sidebar-status" :class="{ 'is-collapsed': collapsed }">
            <div
              v-if="!canManage"
              class="gateway-readonly-row"
              :title="t('readOnlyMode')"
              :aria-label="collapsed ? t('readOnlyMode') : undefined"
            >
              <AppIcon name="lucide:shield-alert" :size="14" />
              <span v-if="!collapsed" class="gateway-status-label">{{ t("readOnlyMode") }}</span>
            </div>
            <div
              class="gateway-status-row"
              :data-connected="overview.hostAgentConnected"
              :title="
                overview.hostAgentConnected ? t('hostAgentConnected') : t('hostAgentDisconnected')
              "
              :aria-label="
                collapsed
                  ? overview.hostAgentConnected
                    ? t('hostAgentConnected')
                    : t('hostAgentDisconnected')
                  : undefined
              "
            >
              <AppIcon name="lucide:server-cog" :size="14" />
              <span v-if="!collapsed" class="gateway-status-label">
                {{
                  overview.hostAgentConnected ? t("hostAgentConnected") : t("hostAgentDisconnected")
                }}
              </span>
            </div>
          </div>
        </template>

        <template #toolbar>
          <GatewayToolbar
            :overview="overview"
            :active-tab="tab"
            :busy="busy"
            :can-manage="canManage"
            :engine="engine"
            @select-engine="selectedEngine = $event"
            @packages="packages"
            @open="open"
            @apply="apply"
            @refresh="refresh"
          />
        </template>

        <div class="workspace">
          <SitesGrid
            v-if="tab === 'sites'"
            :sites="overview.sites"
            :can-manage="canManage"
            :busy="busy"
            @open="open"
            @preview="showPreview"
          />
          <CertificatesGrid
            v-else-if="tab === 'certificates'"
            :certificates="overview.certificates"
            :can-manage="canManage"
            :busy="busy"
            @remove="open({ kind: 'deleteCertificate', target: $event })"
            @renew="renewCertificate"
            @toggle-auto-renew="open({ kind: 'toggleAutoRenew', target: $event })"
          />
          <ConfigPreview
            v-else
            :api="api"
            :overview="overview"
            :engine="engine"
            :site-id="previewSiteId"
            :busy="busy"
            @select="selectedEngine = $event"
            @copied="notifySuccess"
            @error="notifyFailure"
          />
        </div>
      </AppSidebarLayout>

      <SiteEditor
        v-if="dialog?.kind === 'site'"
        :dialog="dialog"
        :certificates="overview.certificates"
        :secret-options="overview.secretOptions"
        :busy="busy"
        @close="close"
        @error="notifyFailure"
        @save="submitSite"
      />
      <CertificateEditor
        v-else-if="
          dialog?.kind === 'acme' || dialog?.kind === 'generate' || dialog?.kind === 'import'
        "
        :mode="dialog.kind"
        :secret-options="overview.secretOptions"
        :busy="busy"
        @close="close"
        @error="notifyFailure"
        @acme="issueAcme"
        @generate="generate"
        @import-pem="importPem"
      />
      <RenewalScheduleModal
        :open="scheduleOpen"
        :api="api"
        :can-manage="canManage"
        @close="scheduleOpen = false"
        @saved="notifySuccess"
        @error="notifyFailure"
      />
    </template>

    <div v-else class="gateway-empty-stage">
      <EmptyState
        v-if="pageError"
        icon="lucide:globe"
        :title="t('loadFailedTitle')"
        :description="pageError"
      >
        <button type="button" class="button primary" :disabled="busy" @click="connect">
          {{ t("retry") }}
        </button>
      </EmptyState>
      <AppLoadingOverlay :visible="loading.visible.value" :text="t('loadingGateway')" />
    </div>
  </main>
</template>
