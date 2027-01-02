<script setup lang="ts">
import {
  createDesktopClient,
  type DesktopGenerateSelfSignedCertInput,
  type DesktopImportTlsCertInput,
  type DesktopOpenParams,
  type DesktopOpenProxyPortIntent,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import {
  FileCode2,
  Globe,
  PanelLeftClose,
  PanelLeftOpen,
  ServerCog,
  ShieldAlert,
  ShieldCheck,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { applyConfig, confirmChange, gatewayError, saveSite } from "./api";
import GatewayToolbar from "./components/GatewayToolbar.vue";
import SitesGrid from "./components/SitesGrid.vue";
import CertificatesGrid from "./components/CertificatesGrid.vue";
import ConfigPreview from "./components/ConfigPreview.vue";
import SiteEditor from "./components/SiteEditor.vue";
import CertificateEditor from "./components/CertificateEditor.vue";
import RenewalScheduleModal from "./components/RenewalScheduleModal.vue";
import { engines, tabs } from "./definitions/constants";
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

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const api = client.hostGateway;
const { notice, feedback, dismiss } = useToastFeedback();
const success = feedback("success");
const failure = feedback();
const overview = shallowRef<Overview>();
const pageError = ref("");
const tab = ref<Tab>("sites");
const navCollapsed = ref(false);
const previewSiteId = ref<string>();
const selectedEngine = ref<Engine>();
const engine = computed(() => selectedEngine.value ?? overview.value?.preferredEngine ?? "builtin");
const managePermission = ref(false);
const canManage = computed(() => managePermission.value && overview.value?.canManage === true);
const dialog = shallowRef<Dialog>();
const scheduleOpen = ref(false);
const formError = ref("");
const saving = ref(false);
const refreshing = ref(false);
const busy = computed(() => saving.value || refreshing.value);
useWindowSettings(client, {
  enabled: () => Boolean(overview.value),
  open: scheduleOpen,
  label: "证书自动续期与调度设置",
});
let generation = 0;
let initialized = false;
let pending: DesktopOpenProxyPortIntent | undefined;

function open(value: Dialog) {
  if (!canManage.value || busy.value || dialog.value) return;
  formError.value = "";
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
  else failure.value = "当前账号没有新建站点的权限";
  pending = undefined;
}
function close() {
  dialog.value = undefined;
  formError.value = "";
  void nextTick(consumeIntent);
}

async function refresh() {
  const request = ++generation;
  refreshing.value = true;
  pageError.value = "";
  try {
    const rights = await gatewayPermissions(client);
    if (request !== generation) return;
    if (!rights.read) throw new Error("当前账号没有 MistyBerry Gateway 查看权限");
    const data = await api.overview();
    if (request !== generation) return;
    managePermission.value = rights.manage;
    overview.value = data;
    if (!canManage.value) close();
  } catch (error) {
    if (request !== generation) return;
    overview.value = undefined;
    scheduleOpen.value = false;
    close();
    pageError.value = gatewayError(error);
  } finally {
    if (request === generation) {
      refreshing.value = false;
      consumeIntent();
    }
  }
}
function selectTab(next: Tab) {
  if (busy.value) return;
  if (next === "preview") showPreview();
  else tab.value = next;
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
  formError.value = "";
  try {
    const message = await operation();
    close();
    if (destination) tab.value = destination;
    success.value = message;
    await refresh();
  } catch (error) {
    const text = gatewayError(error, importing);
    if (dialog.value) formError.value = text;
    else failure.value = text;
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
    return payload.autoAcme
      ? `ACME 证书已申请并绑定，站点已保存，请应用 ${engines[engine.value]} 生效`
      : `站点已保存，请应用 ${engines[engine.value]} 使更改生效`;
  }, "sites");
}

function issueAcme(input: AcmeIssueInput) {
  void write(async () => {
    await api.issueAcme(input);
    return "ACME 证书已自动签发并登记到证书库";
  }, "certificates");
}

function renewCertificate(cert: Certificate) {
  void write(async () => {
    await api.renewCertificate(cert.id, cert.version);
    return `证书「${cert.name}」已完成续期`;
  }, "certificates");
}

function generate(input: DesktopGenerateSelfSignedCertInput) {
  void write(async () => {
    await api.generateSelfSigned(input);
    return "自签名证书已生成";
  }, "certificates");
}

function importPem(input: DesktopImportTlsCertInput) {
  void write(async () => {
    await api.importCertificate(input);
    return "证书已导入";
  }, "certificates");
}

function apply() {
  void write(() => applyConfig(client, engine.value, () => canManage.value));
}

const confirmation = computed(() => {
  const action = dialog.value;
  if (!action || !("target" in action)) return;
  if (action.kind === "toggleAutoRenew") {
    const verb = action.target.autoRenew ? "关闭续期" : "开启续期";
    return { action, title: `${verb}证书自动续期`, verb };
  }
  const verb = action.kind === "toggle" ? (action.target.enabled ? "停用" : "启用") : "删除";
  const title = verb + (action.kind === "deleteCertificate" ? "证书" : "站点");
  return { action, title, verb };
});
const navItems = computed(() =>
  tabs.map((item) => ({
    ...item,
    icon: item.id === "sites" ? Globe : item.id === "certificates" ? ShieldCheck : FileCode2,
    count:
      item.id === "sites"
        ? overview.value?.sites.length
        : item.id === "certificates"
          ? overview.value?.certificates.length
          : undefined,
  })),
);
function confirm(action: Confirmation) {
  void write(() => confirmChange(api, action));
}

async function packages() {
  try {
    await client.window.open("host-packages");
  } catch (error) {
    failure.value = gatewayError(error);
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
  try {
    const context = await client.ready();
    theme.initialize(context);
    if (!initialized && !pending) handleIntent(context.params);
    initialized = true;
    await refresh();
  } catch (error) {
    pageError.value = gatewayError(error);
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
    <FeedbackToast :notice="notice" @dismiss="dismiss" />
    <template v-if="overview">
      <aside
        class="gateway-nav-rail"
        :class="{ collapsed: navCollapsed }"
        aria-label="MistyBerry Gateway 功能导航"
      >
        <nav
          class="gateway-nav-list"
          role="tablist"
          aria-orientation="vertical"
          aria-label="网关视图"
        >
          <button
            v-for="item in navItems"
            :key="item.id"
            type="button"
            role="tab"
            class="gateway-nav-item"
            :aria-selected="tab === item.id"
            :disabled="busy"
            :aria-description="item.label"
            @click="selectTab(item.id)"
          >
            <span class="gateway-nav-indicator" aria-hidden="true" />
            <component :is="item.icon" :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="gateway-nav-label">{{ item.label }}</span>
            <span v-if="!navCollapsed && item.count !== undefined" class="gateway-nav-count">
              {{ item.count }}
            </span>
          </button>
        </nav>
        <div class="gateway-nav-footer">
          <div v-if="!canManage" class="gateway-readonly-row">
            <ShieldAlert :size="14" aria-hidden="true" />
            <span v-if="!navCollapsed" class="gateway-status-label">只读模式</span>
          </div>
          <div class="gateway-status-row" :data-connected="overview.hostAgentConnected">
            <ServerCog :size="14" aria-hidden="true" />
            <span v-if="!navCollapsed" class="gateway-status-label">
              {{ overview.hostAgentConnected ? "宿主代理已连接" : "宿主代理未连接" }}
            </span>
          </div>
          <button
            type="button"
            class="gateway-rail-toggle"
            :aria-label="navCollapsed ? '展开左侧导航栏' : '收起左侧导航栏'"
            :aria-expanded="!navCollapsed"
            @click="navCollapsed = !navCollapsed"
          >
            <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
            <PanelLeftClose v-else :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed">收起导航</span>
          </button>
        </div>
      </aside>
      <div class="gateway-main">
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
            @copied="success = $event"
            @error="failure = $event"
          />
        </div>
      </div>
      <SiteEditor
        v-if="dialog?.kind === 'site'"
        :dialog="dialog"
        :certificates="overview.certificates"
        :secret-options="overview.secretOptions"
        :busy="busy"
        :error="formError"
        @close="close"
        @reset="formError = ''"
        @save="submitSite"
      />
      <CertificateEditor
        v-else-if="
          dialog?.kind === 'acme' || dialog?.kind === 'generate' || dialog?.kind === 'import'
        "
        :mode="dialog.kind"
        :secret-options="overview.secretOptions"
        :busy="busy"
        :error="formError"
        @close="close"
        @reset="formError = ''"
        @acme="issueAcme"
        @generate="generate"
        @import-pem="importPem"
      />
      <FormModal
        v-else-if="confirmation"
        open
        class="confirmation"
        :class="{ destructive: confirmation.verb === '删除' }"
        :title="confirmation.title"
        :confirm-text="confirmation.verb"
        :busy="busy"
        :show-reset="false"
        :maximizable="false"
        initial-focus="cancel"
        @cancel="close"
        @confirm="confirm(confirmation.action)"
      >
        确定要{{ confirmation.verb }}「{{ confirmation.action.target.name }}」吗？{{
          confirmation.verb === "删除"
            ? "删除后无法恢复。"
            : confirmation.action.kind === "toggleAutoRenew"
              ? "将立即更新系统任务管理的自动续期策略。"
              : "应用配置后生效。"
        }}
        <p v-if="formError" class="error" role="alert">{{ formError }}</p>
      </FormModal>
      <RenewalScheduleModal
        :open="scheduleOpen"
        :api="api"
        :can-manage="canManage"
        @close="scheduleOpen = false"
        @saved="success = $event"
      />
    </template>
    <section v-else class="empty" role="status">
      {{ pageError || "正在加载 MistyBerry Gateway…" }}
      <button v-if="pageError" type="button" class="button" @click="connect">重试</button>
    </section>
  </main>
</template>
