<script setup lang="ts">
import { t } from "../locale";
import {
  Braces,
  Check,
  Copy,
  Globe,
  Image as ImageIcon,
  KeyRound,
  Minimize2,
  Save,
  Send,
  Terminal,
} from "lucide-vue-next";
import { computed, nextTick, ref } from "vue";
import {
  AUTH_TYPES,
  BODY_MODES,
  COMMON_HEADER_PRESETS,
  HTTP_METHODS,
  MAX_TIMEOUT_SECONDS,
  MIN_TIMEOUT_SECONDS,
  REQUEST_SUB_TABS,
  RESPONSE_VIEW_TABS,
} from "../definitions/constants";
import type {
  DesktopApiKeyValue,
  HttpWorkspaceTab,
  PlaceholderTokenOption,
} from "../definitions/types";
import {
  buildUrlWithQueryParams,
  clampTimeoutSeconds,
  classifyHttpMethodTone,
  classifyHttpStatus,
  deriveShortEndpointTitle,
  formatAndValidateJson,
  formatBytes,
  formatDurationMs,
  formatResponseBody,
  formatSecretPlaceholder,
  insertPlaceholderAtCursor,
  isJsonResponse,
  minifyAndValidateJson,
  parseQueryParamsFromUrl,
  resolveHtmlPreviewDocument,
  resolveImageDataUri,
  tokenizeJsonForHighlight,
} from "../helpers";
import KeyValueTableEditor from "./KeyValueTableEditor.vue";

const props = defineProps<{
  tab: HttpWorkspaceTab;
  placeholderOptions: PlaceholderTokenOption[];
  secretReferences: string[];
  pickSecret: () => Promise<string | undefined>;
  saveBusy: boolean;
}>();

const emit = defineEmits<{
  "update-tab": [patch: Partial<HttpWorkspaceTab>];
  send: [];
  "quick-save": [];
  "open-save-modal": [isSaveAs: boolean];
  "copy-text": [text: string, label: string];
  notify: [message: string, kind?: "success" | "error"];
}>();

const urlInputRef = ref<HTMLInputElement>();
const bodyTextareaRef = ref<HTMLTextAreaElement>();
const bodyHighlightRef = ref<HTMLPreElement>();
const curlCopied = ref(false);

const activeQueryCount = computed(
  () => props.tab.queryParams.filter((item) => item.enabled && item.key.trim()).length,
);

const activeHeaderCount = computed(
  () => props.tab.headers.filter((item) => item.enabled && item.key.trim()).length,
);

const statusMeta = computed(() => classifyHttpStatus(props.tab.response?.statusCode));

const imageDataUri = computed(() => resolveImageDataUri(props.tab.response));

const htmlPreviewDoc = computed(() => resolveHtmlPreviewDocument(props.tab.response));

const prettyResponseBody = computed(() => formatResponseBody(props.tab.response, true));

const rawResponseBody = computed(() => formatResponseBody(props.tab.response, false));

const isJsonResp = computed(() => isJsonResponse(props.tab.response));

const responseJsonTokens = computed(() =>
  isJsonResp.value ? tokenizeJsonForHighlight(prettyResponseBody.value) : [],
);

const requestJsonTokens = computed(() =>
  props.tab.bodyMode === "json" ? tokenizeJsonForHighlight(props.tab.bodyText) : [],
);

function syncBodyHighlightScroll(): void {
  const textarea = bodyTextareaRef.value;
  const highlight = bodyHighlightRef.value;
  if (!textarea || !highlight) return;
  highlight.scrollTop = textarea.scrollTop;
  highlight.scrollLeft = textarea.scrollLeft;
}

function markDirtyPatch(patch: Partial<HttpWorkspaceTab>): void {
  const nextTitle =
    !props.tab.savedRequestId && patch.url !== undefined
      ? deriveShortEndpointTitle(patch.url, patch.method ?? props.tab.method)
      : undefined;
  emit("update-tab", {
    ...patch,
    ...(nextTitle ? { title: nextTitle } : {}),
    dirty: props.tab.savedRequestId ? true : props.tab.dirty,
  });
}

function handleUrlInput(event: Event): void {
  const nextUrl = (event.target as HTMLInputElement).value;
  const syncedParams = parseQueryParamsFromUrl(nextUrl, props.tab.queryParams);
  markDirtyPatch({
    url: nextUrl,
    queryParams: syncedParams,
  });
}

function handleQueryRowsUpdate(nextRows: DesktopApiKeyValue[]): void {
  const syncedUrl = buildUrlWithQueryParams(props.tab.url, nextRows);
  markDirtyPatch({
    queryParams: nextRows,
    url: syncedUrl,
  });
}

async function insertTokenIntoUrl(token: string): Promise<void> {
  if (!token) return;
  const input = urlInputRef.value;
  const { nextValue, nextCursor } = insertPlaceholderAtCursor(
    props.tab.url,
    token,
    input?.selectionStart,
    input?.selectionEnd,
  );
  const syncedParams = parseQueryParamsFromUrl(nextValue, props.tab.queryParams);
  markDirtyPatch({
    url: nextValue,
    queryParams: syncedParams,
  });
  await nextTick();
  if (urlInputRef.value) {
    urlInputRef.value.focus();
    urlInputRef.value.setSelectionRange(nextCursor, nextCursor);
  }
}

function handleUrlPlaceholderSelect(event: Event): void {
  const select = event.target as HTMLSelectElement;
  const token = select.value;
  select.value = "";
  void insertTokenIntoUrl(token);
}

async function insertTokenIntoBody(token: string): Promise<void> {
  if (!token) return;
  const el = bodyTextareaRef.value;
  const { nextValue, nextCursor } = insertPlaceholderAtCursor(
    props.tab.bodyText,
    token,
    el?.selectionStart,
    el?.selectionEnd,
  );
  markDirtyPatch({ bodyText: nextValue });
  await nextTick();
  if (bodyTextareaRef.value) {
    bodyTextareaRef.value.focus();
    bodyTextareaRef.value.setSelectionRange(nextCursor, nextCursor);
  }
}

function handleFormatJson(): void {
  const result = formatAndValidateJson(props.tab.bodyText);
  if (result.ok) {
    markDirtyPatch({ bodyText: result.formatted });
    emit("notify", t("JSON 格式校验通过并已完成缩进美化"), "success");
  } else {
    emit("notify", result.error, "error");
  }
}

function handleMinifyJson(): void {
  const result = minifyAndValidateJson(props.tab.bodyText);
  if (result.ok) {
    markDirtyPatch({ bodyText: result.minified });
    emit("notify", t("JSON 已压缩"), "success");
  } else {
    emit("notify", result.error, "error");
  }
}

function insertSecretIntoAuthToken(secretPath: string): void {
  const token = formatSecretPlaceholder(secretPath);
  markDirtyPatch({ authToken: token });
}

function insertSecretIntoAuthPassword(secretPath: string): void {
  const token = formatSecretPlaceholder(secretPath);
  markDirtyPatch({ authPassword: token });
}

function handleCopyCurl(): void {
  const curl = props.tab.response?.curlPreview;
  if (!curl) return;
  emit("copy-text", curl, t("已复制掩码后的 cURL 命令"));
  curlCopied.value = true;
  window.setTimeout(() => {
    curlCopied.value = false;
  }, 1800);
}
async function chooseSecret(): Promise<void> {
  const key = await props.pickSecret();
  if (!key) return;
  if (props.tab.authType === "basic") insertSecretIntoAuthPassword(key);
  else insertSecretIntoAuthToken(key);
}
</script>

<template>
  <section
    class="ac-http-pane"
    :aria-label="t('MistyBerry ApiMan HTTP 工作区')"
    data-testid="http-workspace-pane"
  >
    <!-- Top HTTP Address Bar -->
    <form class="ac-address-row" @submit.prevent="emit('send')">
      <select
        class="ac-method-select ac-mono"
        :data-tone="classifyHttpMethodTone(tab.method)"
        :value="tab.method"
        :aria-label="t('HTTP 请求方法')"
        @change="markDirtyPatch({ method: ($event.target as HTMLSelectElement).value })"
      >
        <option v-for="m in HTTP_METHODS" :key="m" :value="m">{{ m }}</option>
      </select>

      <div class="ac-url-input-box">
        <input
          ref="urlInputRef"
          type="text"
          class="ac-url-input ac-mono"
          :value="tab.url"
          :placeholder="
            t('输入目标地址，例如 https://api.example.com/api/items 或 {{baseUrl}}/users')
          "
          :aria-label="t('请求目标 URL')"
          data-testid="http-url-input"
          @input="handleUrlInput"
        />

        <select
          v-if="placeholderOptions.length > 0"
          class="ac-inline-token-picker ac-mono"
          :aria-label="t('插入变量或密钥库占位符')"
          @change="handleUrlPlaceholderSelect"
        >
          <option value="">{{ t("+ 插入变量 / 密钥") }}</option>
          <option v-for="opt in placeholderOptions" :key="opt.token" :value="opt.token">
            {{ opt.label }} · {{ opt.kind === "secret" ? t("密钥") : t("环境") }}
          </option>
        </select>
      </div>

      <button
        type="submit"
        class="button primary"
        :disabled="tab.sending || !tab.url.trim()"
        :aria-description="t('由宿主机后端代发此 HTTP 请求')"
        data-testid="http-send-btn"
      >
        <Send :size="14" />
        <span>{{ tab.sending ? t("发送中…") : t("发送") }}</span>
      </button>

      <button
        v-if="tab.savedRequestId"
        type="button"
        class="button"
        :disabled="saveBusy"
        :aria-description="t('将修改覆盖保存至原集合请求模板')"
        @click="emit('quick-save')"
      >
        <Save :size="14" />
        <span>{{ tab.dirty ? t("保存修改 *") : t("已保存") }}</span>
      </button>

      <button
        type="button"
        class="button"
        :disabled="saveBusy"
        :aria-description="t('保存请求配置到请求集合')"
        @click="emit('open-save-modal', Boolean(tab.savedRequestId))"
      >
        <Save v-if="!tab.savedRequestId" :size="14" />
        <span>{{ tab.savedRequestId ? t("另存至集合") : t("保存至集合") }}</span>
      </button>
    </form>

    <!-- Quick Variable & Secret Hint Bar -->
    <div v-if="placeholderOptions.length > 0" class="ac-token-strip">
      <span class="ac-muted-caption">{{ t("快捷插入地址栏：") }}</span>
      <button
        v-for="opt in placeholderOptions.slice(0, 8)"
        :key="opt.token"
        type="button"
        class="ac-token-chip ac-mono"
        :data-kind="opt.kind"
        :aria-description="opt.detail"
        @click="insertTokenIntoUrl(opt.token)"
      >
        <KeyRound v-if="opt.kind === 'secret'" :size="14" />
        <span>{{ opt.label }}</span>
      </button>
    </div>

    <!-- Split Request Config / Response Viewer -->
    <div class="ac-http-split">
      <!-- Request Configuration Panel -->
      <section class="ac-request-panel" :aria-label="t('请求参数配置')">
        <nav class="ac-subtab-bar" :aria-label="t('请求配置分类')">
          <button
            v-for="sub in REQUEST_SUB_TABS"
            :key="sub.value"
            type="button"
            class="ac-subtab-btn"
            :class="{ active: tab.activeSubTab === sub.value }"
            @click="emit('update-tab', { activeSubTab: sub.value })"
          >
            <span>{{ t(sub.label) }}</span>
            <span v-if="sub.value === 'query' && activeQueryCount > 0" class="ac-count-pill ac-num">
              {{ activeQueryCount }}
            </span>
            <span
              v-else-if="sub.value === 'headers' && activeHeaderCount > 0"
              class="ac-count-pill ac-num"
            >
              {{ activeHeaderCount }}
            </span>
            <span
              v-else-if="sub.value === 'body' && tab.bodyMode !== 'none'"
              class="ac-count-pill ac-mono"
            >
              {{ tab.bodyMode }}
            </span>
            <span
              v-else-if="sub.value === 'auth' && tab.authType !== 'none'"
              class="ac-count-pill ac-mono"
            >
              {{ tab.authType }}
            </span>
          </button>
        </nav>

        <div class="ac-subtab-body">
          <!-- Query Params -->
          <KeyValueTableEditor
            v-if="tab.activeSubTab === 'query'"
            :rows="tab.queryParams"
            :key-placeholder="t('查询参数名 (自动同步 URL)')"
            :value-placeholder="t('查询参数值')"
            :placeholder-options="placeholderOptions"
            @update:rows="handleQueryRowsUpdate"
          />

          <!-- Headers -->
          <KeyValueTableEditor
            v-else-if="tab.activeSubTab === 'headers'"
            :rows="tab.headers"
            :key-placeholder="t('Header 名称 (如 X-Trace-Id)')"
            :value-placeholder="t('Header 值')"
            :placeholder-options="placeholderOptions"
            :presets="COMMON_HEADER_PRESETS"
            @update:rows="markDirtyPatch({ headers: $event })"
          />

          <!-- Body -->
          <div v-else-if="tab.activeSubTab === 'body'" class="ac-body-config">
            <div class="ac-body-toolbar">
              <div class="ac-seg-group">
                <button
                  v-for="mode in BODY_MODES"
                  :key="mode.value"
                  type="button"
                  class="ac-seg-btn"
                  :class="{ active: tab.bodyMode === mode.value }"
                  @click="markDirtyPatch({ bodyMode: mode.value })"
                >
                  {{ t(mode.label) }}
                </button>
              </div>

              <div v-if="tab.bodyMode === 'json'" class="ac-json-toolbar-actions">
                <button type="button" class="button" @click="handleFormatJson">
                  <Braces :size="14" />
                  <span>{{ t("一键美化与校验 JSON") }}</span>
                </button>
                <button type="button" class="button" @click="handleMinifyJson">
                  <Minimize2 :size="14" />
                  <span>{{ t("压缩") }}</span>
                </button>
              </div>
            </div>

            <div v-if="tab.bodyMode === 'none'" class="ac-kv-empty">
              {{ t("当前请求不携带请求体（Body = none）。") }}
            </div>

            <KeyValueTableEditor
              v-else-if="tab.bodyMode === 'form-urlencoded' || tab.bodyMode === 'multipart'"
              :rows="tab.formFields"
              :key-placeholder="t('表单字段名')"
              :value-placeholder="t('表单字段值')"
              :placeholder-options="placeholderOptions"
              @update:rows="markDirtyPatch({ formFields: $event })"
            />

            <div v-else class="ac-body-editor-wrap">
              <div
                v-if="placeholderOptions.length > 0"
                class="ac-token-strip ac-token-strip-compact"
              >
                <span class="ac-muted-caption">{{ t("向请求体插入占位符：") }}</span>
                <button
                  v-for="opt in placeholderOptions.slice(0, 6)"
                  :key="opt.token"
                  type="button"
                  class="ac-token-chip ac-mono"
                  :data-kind="opt.kind"
                  @click="insertTokenIntoBody(opt.token)"
                >
                  {{ opt.label }}
                </button>
              </div>
              <div v-if="tab.bodyMode === 'json'" class="ac-json-editor-stack">
                <pre
                  ref="bodyHighlightRef"
                  class="ac-json-highlight-layer ac-mono"
                  aria-hidden="true"
                ><template v-for="(tok, idx) in requestJsonTokens" :key="idx"><span :class="tok.kind === 'plain' ? undefined : `ac-json-${tok.kind}`">{{ tok.text }}</span></template>{{ tab.bodyText.endsWith("\n") ? " " : "" }}</pre>
                <textarea
                  ref="bodyTextareaRef"
                  class="ac-code-textarea ac-body-textarea ac-json-editor-textarea ac-mono"
                  spellcheck="false"
                  :value="tab.bodyText"
                  :placeholder="'{\n  &quot;key&quot;: &quot;value&quot;\n}'"
                  @input="
                    markDirtyPatch({ bodyText: ($event.target as HTMLTextAreaElement).value })
                  "
                  @scroll="syncBodyHighlightScroll"
                />
              </div>
              <textarea
                v-else
                ref="bodyTextareaRef"
                class="ac-code-textarea ac-body-textarea ac-mono"
                :value="tab.bodyText"
                :placeholder="
                  tab.bodyMode === 'xml'
                    ? '<request>\n  <item>value</item>\n</request>'
                    : t('输入原始请求文本内容…')
                "
                @input="markDirtyPatch({ bodyText: ($event.target as HTMLTextAreaElement).value })"
              />
            </div>
          </div>

          <!-- Auth -->
          <div v-else-if="tab.activeSubTab === 'auth'" class="ac-auth-config">
            <div class="ac-seg-group">
              <button
                v-for="auth in AUTH_TYPES"
                :key="auth.value"
                type="button"
                class="ac-seg-btn"
                :class="{ active: tab.authType === auth.value }"
                @click="markDirtyPatch({ authType: auth.value })"
              >
                {{ t(auth.label) }}
              </button>
            </div>

            <button
              v-if="tab.authType !== 'none'"
              class="button"
              type="button"
              @click="chooseSecret"
            >
              <KeyRound :size="14" />{{ t("选择密钥") }}
            </button>
            <div v-if="tab.authType === 'none'" class="ac-kv-empty">
              {{ t("当前请求未启用附加认证，如需注入凭据可选择 Bearer、Basic 或 API Key。") }}
            </div>

            <div v-else-if="tab.authType === 'bearer'" class="ac-options-grid">
              <label class="field">
                <span class="ac-field-label">{{ t("Bearer Token（推荐引用密钥库占位符）") }}</span>
                <input
                  type="text"
                  class="ac-mono"
                  :value="tab.authToken"
                  :placeholder="t('例如 {{secret:secrets/dev/api-token}} 或 {{apiToken}}')"
                  @input="markDirtyPatch({ authToken: ($event.target as HTMLInputElement).value })"
                />
              </label>

              <div v-if="secretReferences.length > 0" class="ac-secret-quick-box">
                <span class="ac-muted-caption">{{ t("快速绑定密钥库引用：") }}</span>
                <div class="ac-preset-pills">
                  <button
                    v-for="refPath in secretReferences"
                    :key="refPath"
                    type="button"
                    class="ac-token-chip ac-mono"
                    data-kind="secret"
                    @click="insertSecretIntoAuthToken(refPath)"
                  >
                    <KeyRound :size="14" />
                    <span>{{ formatSecretPlaceholder(refPath) }}</span>
                  </button>
                </div>
              </div>
            </div>

            <div v-else-if="tab.authType === 'basic'" class="ac-options-grid">
              <div class="ac-two-col-fields">
                <label class="field">
                  <span class="ac-field-label">{{ t("Basic 用户名") }}</span>
                  <input
                    type="text"
                    class="ac-mono"
                    :value="tab.authUsername"
                    :placeholder="t('用户名或 {{basicUser}}')"
                    @input="
                      markDirtyPatch({ authUsername: ($event.target as HTMLInputElement).value })
                    "
                  />
                </label>

                <label class="field">
                  <span class="ac-field-label">{{ t("Basic 密码或密钥占位符") }}</span>
                  <input
                    type="text"
                    class="ac-mono"
                    :value="tab.authPassword"
                    :placeholder="t('例如 {{secret:secrets/dev/basic-pwd}}')"
                    @input="
                      markDirtyPatch({ authPassword: ($event.target as HTMLInputElement).value })
                    "
                  />
                </label>
              </div>

              <div v-if="secretReferences.length > 0" class="ac-secret-quick-box">
                <span class="ac-muted-caption">{{ t("快速填入密码密钥引用：") }}</span>
                <div class="ac-preset-pills">
                  <button
                    v-for="refPath in secretReferences"
                    :key="refPath"
                    type="button"
                    class="ac-token-chip ac-mono"
                    data-kind="secret"
                    @click="insertSecretIntoAuthPassword(refPath)"
                  >
                    <KeyRound :size="14" />
                    <span>{{ formatSecretPlaceholder(refPath) }}</span>
                  </button>
                </div>
              </div>
            </div>

            <div v-else-if="tab.authType === 'api-key'" class="ac-options-grid">
              <div class="ac-two-col-fields">
                <label class="field">
                  <span class="ac-field-label">{{ t("API Key 请求头名称") }}</span>
                  <input
                    type="text"
                    class="ac-mono"
                    :value="tab.authHeaderName"
                    placeholder="X-API-Key"
                    @input="
                      markDirtyPatch({ authHeaderName: ($event.target as HTMLInputElement).value })
                    "
                  />
                </label>

                <label class="field">
                  <span class="ac-field-label">{{ t("API Key 值或密钥占位符") }}</span>
                  <input
                    type="text"
                    class="ac-mono"
                    :value="tab.authToken"
                    :placeholder="t('例如 {{secret:secrets/dev/api-key}}')"
                    @input="
                      markDirtyPatch({ authToken: ($event.target as HTMLInputElement).value })
                    "
                  />
                </label>
              </div>

              <div v-if="secretReferences.length > 0" class="ac-secret-quick-box">
                <span class="ac-muted-caption">{{ t("快速填入 API Key 密钥引用：") }}</span>
                <div class="ac-preset-pills">
                  <button
                    v-for="refPath in secretReferences"
                    :key="refPath"
                    type="button"
                    class="ac-token-chip ac-mono"
                    data-kind="secret"
                    @click="insertSecretIntoAuthToken(refPath)"
                  >
                    <KeyRound :size="14" />
                    <span>{{ formatSecretPlaceholder(refPath) }}</span>
                  </button>
                </div>
              </div>
            </div>
          </div>

          <!-- Options -->
          <div v-else-if="tab.activeSubTab === 'options'" class="ac-options-grid">
            <div class="ac-two-col-fields">
              <div class="field">
                <span class="ac-field-label">{{ t("自动跟随 HTTP 3xx 重定向") }}</span>
                <label class="square-switch-row">
                  <input
                    type="checkbox"
                    class="square-switch-input"
                    :checked="tab.followRedirects"
                    @change="
                      markDirtyPatch({
                        followRedirects: ($event.target as HTMLInputElement).checked,
                      })
                    "
                  />
                  <strong>{{ tab.followRedirects ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>

              <div class="field">
                <span class="ac-field-label">{{ t("校验目标服务器 TLS 证书") }}</span>
                <label class="square-switch-row">
                  <input
                    type="checkbox"
                    class="square-switch-input"
                    :checked="tab.verifyTls"
                    @change="
                      markDirtyPatch({ verifyTls: ($event.target as HTMLInputElement).checked })
                    "
                  />
                  <strong>{{ tab.verifyTls ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>

              <label class="field">
                <span class="ac-field-label">{{ t("请求超时上限（1 – 300 秒）") }}</span>
                <input
                  type="number"
                  class="ac-num"
                  :min="MIN_TIMEOUT_SECONDS"
                  :max="MAX_TIMEOUT_SECONDS"
                  :value="tab.timeoutSeconds"
                  @change="
                    markDirtyPatch({
                      timeoutSeconds: clampTimeoutSeconds(
                        Number(($event.target as HTMLInputElement).value),
                      ),
                    })
                  "
                />
              </label>
            </div>
          </div>
        </div>
      </section>

      <!-- Response Panel -->
      <section class="ac-response-panel" :aria-label="t('服务端代发响应详情')">
        <template v-if="tab.response">
          <header class="ac-response-summary">
            <div class="ac-response-metrics">
              <span class="ac-status-pill ac-mono ac-num" :data-tone="statusMeta.tone">
                {{ tab.response.statusCode }}
                <template v-if="tab.response.reasonPhrase">
                  {{ tab.response.reasonPhrase }}
                </template>
              </span>

              <span v-if="tab.response.httpVersion" class="ac-meta-tag ac-mono">
                {{
                  tab.response.httpVersion.toUpperCase().startsWith("HTTP/")
                    ? tab.response.httpVersion
                    : `HTTP/${tab.response.httpVersion}`
                }}
              </span>

              <span class="ac-timing-chip ac-num"
                >{{ t("建连")
                }}<strong class="ac-mono">{{
                  formatDurationMs(tab.response.timings.connectMs)
                }}</strong>
              </span>
              <span class="ac-timing-chip ac-num"
                >{{ t("首字节")
                }}<strong class="ac-mono">{{
                  formatDurationMs(tab.response.timings.ttfbMs)
                }}</strong>
              </span>
              <span class="ac-timing-chip ac-num"
                >{{ t("总耗时")
                }}<strong class="ac-mono">{{
                  formatDurationMs(tab.response.timings.totalMs)
                }}</strong>
              </span>

              <span class="ac-timing-chip ac-num"
                >{{ t("大小")
                }}<strong class="ac-mono">{{ formatBytes(tab.response.sizeBytes) }}</strong>
              </span>

              <span v-if="tab.response.truncated" class="ac-status-pill" data-tone="warning">{{
                t("超过上限已截断")
              }}</span>
            </div>

            <div class="ac-response-actions">
              <button
                type="button"
                class="button"
                :aria-description="t('复制秘密已掩码为 •••• 的等价 cURL 命令')"
                data-testid="copy-curl-btn"
                @click="handleCopyCurl"
              >
                <Check v-if="curlCopied" :size="14" />
                <Terminal v-else :size="14" />
                <span>{{ curlCopied ? t("已复制 cURL") : t("复制为 cURL") }}</span>
              </button>
            </div>
          </header>

          <div class="ac-resolved-url-bar ac-mono">
            <span>{{ t("实际请求地址（秘密已掩码）：") }}</span>
            <code>{{ tab.response.resolvedUrl }}</code>
          </div>

          <nav class="ac-subtab-bar" :aria-label="t('响应视图切换')">
            <button
              v-for="view in RESPONSE_VIEW_TABS"
              :key="view.value"
              type="button"
              class="ac-subtab-btn"
              :class="{ active: tab.responseViewTab === view.value }"
              @click="emit('update-tab', { responseViewTab: view.value })"
            >
              <span>{{ t(view.label) }}</span>
              <span v-if="view.value === 'headers'" class="ac-count-pill ac-num">
                {{ tab.response.headers.length }}
              </span>
              <span v-else-if="view.value === 'preview' && imageDataUri" class="ac-count-pill">{{
                t("图片")
              }}</span>
              <span
                v-else-if="view.value === 'preview' && htmlPreviewDoc"
                class="ac-count-pill ac-mono"
                >HTML</span
              >
            </button>
          </nav>

          <div class="ac-response-body">
            <!-- Pretty View -->
            <div v-if="tab.responseViewTab === 'pretty'" class="ac-code-viewer-wrap">
              <div class="ac-viewer-bar">
                <span class="ac-muted-caption ac-mono">
                  {{ tab.response.contentType || t("无 Content-Type") }}
                </span>
                <button
                  v-if="prettyResponseBody"
                  type="button"
                  class="table-row-action"
                  @click="emit('copy-text', prettyResponseBody, t('已复制格式化响应内容'))"
                >
                  {{ t("复制响应内容") }}
                </button>
              </div>
              <pre
                v-if="isJsonResp && responseJsonTokens.length > 0"
                class="ac-code-pre ac-mono ac-json-code"
              ><template v-for="(tok, idx) in responseJsonTokens" :key="idx"><span :class="tok.kind === 'plain' ? undefined : `ac-json-${tok.kind}`">{{ tok.text }}</span></template></pre>
              <pre v-else class="ac-code-pre ac-mono">{{
                prettyResponseBody || t("（空响应体）")
              }}</pre>
            </div>

            <!-- Raw View -->
            <div v-else-if="tab.responseViewTab === 'raw'" class="ac-code-viewer-wrap">
              <div class="ac-viewer-bar">
                <span class="ac-muted-caption">{{ t("原始文本负载") }}</span>
                <button
                  v-if="rawResponseBody"
                  type="button"
                  class="table-row-action"
                  @click="emit('copy-text', rawResponseBody, t('已复制响应原文'))"
                >
                  {{ t("复制原文") }}
                </button>
              </div>
              <pre class="ac-code-pre ac-mono">{{ rawResponseBody || t("（空响应体）") }}</pre>
            </div>

            <!-- Response Headers -->
            <div v-else-if="tab.responseViewTab === 'headers'" class="ac-kv-table-wrap">
              <table class="ac-kv-table">
                <thead>
                  <tr>
                    <th class="ac-col-key">{{ t("响应头 (Header)") }}</th>
                    <th>{{ t("值 (Value)") }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(hdr, idx) in tab.response.headers" :key="`${hdr.key}-${idx}`">
                    <td class="ac-mono ac-header-name">{{ hdr.key }}</td>
                    <td class="ac-mono">{{ hdr.value }}</td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- Image / HTML / Binary Preview -->
            <div v-else-if="tab.responseViewTab === 'preview'" class="ac-binary-preview">
              <template v-if="imageDataUri">
                <div class="ac-viewer-bar">
                  <span class="ac-muted-caption ac-mono"
                    >{{ t("图片预览 ·") }} {{ tab.response.contentType || "image" }} ·
                    {{ formatBytes(tab.response.sizeBytes) }}
                  </span>
                </div>
                <div class="ac-image-stage">
                  <img :src="imageDataUri" :alt="t('响应二进制图片预览')" class="ac-preview-img" />
                </div>
              </template>
              <template v-else-if="htmlPreviewDoc">
                <div class="ac-viewer-bar">
                  <span class="ac-muted-caption ac-mono"
                    >{{ t("HTML 预览") }} · {{ tab.response.contentType || "text/html" }} ·
                    {{ formatBytes(tab.response.sizeBytes) }}
                  </span>
                  <span class="ac-muted-caption">{{ t("安全沙箱渲染，已禁用脚本") }}</span>
                </div>
                <div class="ac-html-preview-stage">
                  <iframe
                    class="ac-html-preview-frame"
                    sandbox=""
                    referrerpolicy="no-referrer"
                    :title="t('响应 HTML 页面预览')"
                    :srcdoc="htmlPreviewDoc"
                  />
                </div>
              </template>
              <div v-else-if="tab.response.isBinary" class="ac-empty-card ac-preview-empty">
                <ImageIcon :size="36" />
                <strong
                  >{{ t("二进制响应负载（") }}{{ formatBytes(tab.response.sizeBytes) }}）</strong
                >
                <p class="ac-mono">{{ tab.response.contentType || "application/octet-stream" }}</p>
                <button
                  v-if="tab.response.bodyBase64"
                  type="button"
                  class="button"
                  @click="emit('copy-text', tab.response.bodyBase64, t('已复制响应 Base64 编码'))"
                >
                  <Copy :size="14" />
                  <span>{{ t("复制 Base64 编码") }}</span>
                </button>
              </div>
              <div v-else class="ac-empty-card ac-preview-empty">
                <Globe :size="36" />
                <strong>{{ t("当前响应不支持可视化预览") }}</strong>
                <p>
                  {{
                    t(
                      "仅支持图片（PNG/JPEG/GIF/WebP/SVG 等）与 HTML 响应预览，当前内容请在“格式化”或“原文”标签页查看。",
                    )
                  }}
                </p>
              </div>
            </div>

            <!-- cURL Preview -->
            <div v-else-if="tab.responseViewTab === 'curl'" class="ac-code-viewer-wrap">
              <div class="ac-viewer-bar">
                <span class="ac-muted-caption">{{
                  t("等价 cURL 命令（全部秘密已掩码为 ••••）")
                }}</span>
                <button type="button" class="table-row-action" @click="handleCopyCurl">
                  {{ t("复制 cURL") }}
                </button>
              </div>
              <pre class="ac-code-pre ac-mono">{{ tab.response.curlPreview }}</pre>
            </div>
          </div>
        </template>

        <div v-else class="ac-response-placeholder">
          <div class="ac-empty-card">
            <Send :size="36" />
            <h2>{{ t("准备由宿主机后端代发请求") }}</h2>
            <p>
              {{
                t(
                  "支持直通本机回环与内网微服务，环境变量与密钥库引用在服务端内存中注入，响应与历史自动掩码秘密明文。",
                )
              }}
            </p>
          </div>
        </div>
      </section>
    </div>
  </section>
</template>
