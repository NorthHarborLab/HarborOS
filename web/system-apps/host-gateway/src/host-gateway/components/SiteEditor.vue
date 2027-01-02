<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopGatewaySecretOption } from "@mistyberry/desktop-sdk";
import { Plus, Trash2 } from "lucide-vue-next";
import { ref } from "vue";
import {
  acmeChallengeTypes,
  acmeDnsProviders,
  acmeProviders,
  loadBalancingPolicies,
} from "../definitions/constants";
import { acmeCertInput, siteDraft, siteInput, splitList } from "../definitions/fields";
import type {
  Certificate,
  Dialog,
  SaveSitePayload,
  SiteDraft,
  SiteEditorAutoAcme,
} from "../definitions/types";

const props = defineProps<{
  dialog: Extract<Dialog, { kind: "site" }>;
  certificates: Certificate[];
  secretOptions: DesktopGatewaySecretOption[];
  busy: boolean;
  error: string;
}>();
const emit = defineEmits<{ save: [payload: SaveSitePayload]; close: []; reset: [] }>();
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
const validation = ref("");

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
  validation.value = "";
  emit("reset");
}

function submit() {
  validation.value = "";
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
        name: `${validatedSite.name} 自动证书`,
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
  } catch (error) {
    validation.value = error instanceof Error ? error.message : "请检查输入配置";
  }
}
</script>

<template>
  <FormModal
    open
    class="site-editor"
    :title="dialog.site ? '编辑反代站点' : '新建反代站点'"
    :busy="busy"
    @cancel="emit('close')"
    @confirm="submit"
    @reset="reset"
  >
    <nav class="modal-tabs" aria-label="站点配置分组">
      <button
        type="button"
        :aria-current="section === 'basic' ? 'page' : undefined"
        @click="section = 'basic'"
      >
        基础与多域名
      </button>
      <button
        type="button"
        :aria-current="section === 'upstream' ? 'page' : undefined"
        @click="section = 'upstream'"
      >
        上游与子路由
      </button>
      <button
        type="button"
        :aria-current="section === 'tls' ? 'page' : undefined"
        @click="section = 'tls'"
      >
        TLS 与自动证书
      </button>
      <button
        type="button"
        :aria-current="section === 'security' ? 'page' : undefined"
        @click="section = 'security'"
      >
        协议与安全策略
      </button>
    </nav>

    <fieldset class="desktop-form-grid" :disabled="busy">
      <template v-if="section === 'basic'">
        <label class="field"
          >站点名称<input v-model="draft.name" maxlength="128" required placeholder="内部工作台"
        /></label>
        <label class="field"
          >主域名<input
            v-model="draft.domain"
            maxlength="253"
            required
            placeholder="app.example.com"
            spellcheck="false"
        /></label>
        <label class="field span-all"
          >附加域名别名（多个域名用逗号、空格或换行分隔，支持 *.example.com）
          <textarea
            v-model="aliasesText"
            rows="2"
            spellcheck="false"
            placeholder="www.example.com, api.example.com"
          />
        </label>
        <label class="field"
          >监听端口<input
            v-model.number="draft.listenPort"
            type="number"
            min="1"
            max="65535"
            required
        /></label>
        <label class="check self-end"
          ><input v-model="draft.enabled" type="checkbox" />启用站点</label
        >
        <label class="field span-all"
          >说明（可选）<textarea v-model="draft.description" maxlength="1024" rows="2" />
        </label>
      </template>

      <template v-else-if="section === 'upstream'">
        <label class="field"
          >主上游地址<input
            v-model="draft.upstreamUrl"
            maxlength="512"
            type="url"
            required
            placeholder="http://127.0.0.1:3000"
            spellcheck="false"
        /></label>
        <label class="field">
          负载均衡策略
          <select v-model="draft.loadBalancingPolicy">
            <option v-for="item in loadBalancingPolicies" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <label class="field span-all">
          扩展负载均衡上游节点（每行一个无凭据 HTTP/HTTPS 源站）
          <textarea
            v-model="extraUpstreamsText"
            rows="2"
            spellcheck="false"
            placeholder="http://127.0.0.1:3001&#10;http://127.0.0.1:3002"
          />
        </label>
        <label class="field">
          连接超时（秒）
          <input
            v-model.number="draft.connectTimeoutSeconds"
            type="number"
            min="1"
            max="300"
            required
          />
        </label>
        <label class="field">
          读写超时（秒）
          <input
            v-model.number="draft.readWriteTimeoutSeconds"
            type="number"
            min="1"
            max="3600"
            required
          />
        </label>
        <label class="check">
          <input v-model="draft.preserveHostHeader" type="checkbox" />保留原始 Host 请求头
        </label>
        <label class="check">
          <input v-model="draft.tlsSkipVerify" type="checkbox" />跳过上游自签 TLS 校验
        </label>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>路径分流子路由（最长前缀匹配）</span>
            <button type="button" class="button compact" @click="addRoute">
              <Plus :size="14" />添加子路由
            </button>
          </div>
          <p v-if="!draft.routes.length" class="hint">未配置子路由时所有请求转发至主上游。</p>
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
              <input v-model="route.stripPrefix" type="checkbox" />剥离前缀
            </label>
            <label class="check compact-check">
              <input v-model="route.enableWebSocket" type="checkbox" />WS
            </label>
            <label class="check compact-check">
              <input v-model="route.disableBuffering" type="checkbox" />零缓冲
            </label>
            <button
              type="button"
              class="button icon-only"
              aria-label="移除子路由"
              @click="removeRoute(idx)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
        </div>
      </template>

      <template v-else-if="section === 'tls'">
        <label class="check">
          <input v-model="draft.enableTls" type="checkbox" @change="toggleTls" />启用 TLS
        </label>
        <label class="check">
          <input v-model="draft.forceHttps" :disabled="!draft.enableTls" type="checkbox" />强制跳转
          HTTPS
        </label>
        <label class="check">
          <input v-model="draft.enableHttp3" :disabled="!draft.enableTls" type="checkbox" />启用
          HTTP/3 (QUIC)
        </label>
        <label class="check">
          <input v-model="draft.enableHsts" :disabled="!draft.enableTls" type="checkbox" />下发 HSTS
          安全头
        </label>
        <template v-if="draft.enableTls">
          <label class="check span-all">
            <input v-model="autoAcme.enabled" type="checkbox" />
            保存时自动申请 ACME 域名证书并交由系统「任务管理」到期自动续期
          </label>
          <template v-if="autoAcme.enabled">
            <label class="field">
              联系邮箱
              <input
                v-model="autoAcme.email"
                type="email"
                maxlength="254"
                placeholder="ops@example.com"
              />
            </label>
            <label class="field">
              CA 环境
              <select v-model="autoAcme.provider">
                <option v-for="item in acmeProviders" :key="item.id" :value="item.id">
                  {{ item.label }}
                </option>
              </select>
            </label>
            <label class="field">
              验证方式
              <select v-model="autoAcme.challengeType">
                <option v-for="item in acmeChallengeTypes" :key="item.id" :value="item.id">
                  {{ item.label }}
                </option>
              </select>
            </label>
            <label class="field">
              提前续期天数
              <input v-model.number="autoAcme.renewBeforeDays" type="number" min="1" max="89" />
            </label>
            <template v-if="autoAcme.challengeType === 'dns-01'">
              <label class="field">
                DNS 服务商
                <select v-model="autoAcme.dnsProvider">
                  <option v-for="item in acmeDnsProviders" :key="item.id" :value="item.id">
                    {{ item.label }}
                  </option>
                </select>
              </label>
              <label class="field">
                密钥库引用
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
            绑定已有 SSL 证书
            <select v-model="draft.certificateId">
              <option :value="null">未绑定证书</option>
              <option v-for="cert in certificates" :key="cert.id" :value="cert.id">
                {{ cert.name }}{{ cert.sourceKind === "acme" ? "（ACME 自动）" : ""
                }}{{ cert.isExpired ? "（已过期）" : "" }}
              </option>
            </select>
          </label>
        </template>
      </template>

      <template v-else>
        <label class="field">
          请求体上限（MB）
          <input v-model.number="draft.maxBodySizeMb" max="65536" type="number" min="1" required />
        </label>
        <div class="check-group">
          <label class="check">
            <input v-model="draft.enableWebSocket" type="checkbox" />支持 WebSocket
          </label>
          <label class="check">
            <input v-model="draft.disableBuffering" type="checkbox" />SSE/AI 流式零缓冲
          </label>
          <label class="check">
            <input v-model="draft.enableCompression" type="checkbox" />响应压缩 (Zstd/Gzip)
          </label>
        </div>
        <label class="field">
          IP 允许白名单（CIDR，每行一个，留空不限制）
          <textarea
            v-model="allowCidrsText"
            rows="2"
            spellcheck="false"
            placeholder="10.0.0.0/8&#10;192.168.1.0/24"
          />
        </label>
        <label class="field">
          IP 封禁黑名单（CIDR，每行一个）
          <textarea
            v-model="denyCidrsText"
            rows="2"
            spellcheck="false"
            placeholder="203.0.113.0/24"
          />
        </label>
        <label class="check span-all">
          <input v-model="draft.cors.enabled" type="checkbox" />启用 CORS 跨域策略
        </label>
        <template v-if="draft.cors.enabled">
          <label class="field">
            允许源 (Allow-Origin)
            <input
              v-model="corsOriginsText"
              placeholder="* 或 https://app.example.com"
              spellcheck="false"
            />
          </label>
          <label class="field">
            允许方法 (Allow-Methods)
            <input
              v-model="corsMethodsText"
              placeholder="GET, POST, PUT, DELETE, OPTIONS"
              spellcheck="false"
            />
          </label>
          <label class="field">
            允许请求头 (Allow-Headers)
            <input
              v-model="corsHeadersText"
              placeholder="Authorization, Content-Type"
              spellcheck="false"
            />
          </label>
          <label class="check self-end">
            <input v-model="draft.cors.allowCredentials" type="checkbox" />允许携带凭据
            (Credentials)
          </label>
        </template>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>自定义请求头</span>
            <button type="button" class="button compact" @click="addHeader('requestHeaders')">
              <Plus :size="14" />添加
            </button>
          </div>
          <div v-for="(header, idx) in draft.requestHeaders" :key="'req-' + idx" class="header-row">
            <input v-model="header.name" placeholder="X-Real-Service" spellcheck="false" />
            <input v-model="header.value" placeholder="mistyberry" spellcheck="false" />
            <button
              type="button"
              class="button icon-only"
              aria-label="移除请求头"
              @click="removeHeader('requestHeaders', idx)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
        </div>
        <div class="sub-section span-all">
          <div class="sub-section-header">
            <span>自定义响应头</span>
            <button type="button" class="button compact" @click="addHeader('responseHeaders')">
              <Plus :size="14" />添加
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
              aria-label="移除响应头"
              @click="removeHeader('responseHeaders', idx)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
        </div>
      </template>
    </fieldset>
    <template #footer-actions
      ><p v-if="validation || error" class="error" role="alert">
        {{ validation || error }}
      </p></template
    >
  </FormModal>
</template>
