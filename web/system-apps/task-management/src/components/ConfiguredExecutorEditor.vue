<script setup lang="ts">
import type {
  ConfiguredTaskExecutorInput,
  ConfiguredTaskExecutorKind,
  ConfiguredTaskExecutorRecord,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  error: string;
  editing?: ConfiguredTaskExecutorRecord;
  secretOptions: string[];
}>();
const emit = defineEmits<{
  cancel: [];
  save: [input: ConfiguredTaskExecutorInput, id?: string];
}>();

const form = reactive({
  code: "",
  name: "",
  description: "",
  kind: "http-webhook" as ConfiguredTaskExecutorKind,
  enabled: true,
  url: "",
  method: "POST",
  secretReference: "",
  secretHeaderName: "Authorization",
  secretHeaderPrefix: "Bearer ",
  secretField: "token",
  executablePath: "",
  argsText: "",
  workingDirectory: "",
  deliveryKind: "desktop",
  title: "",
  body: "",
  businessCode: "",
  recipientKind: "admin",
  recipientId: "",
  showToast: true,
  showInInbox: true,
});

const snapshot = ref<string>("");

function loadFromEditing() {
  const row = props.editing;
  form.code = row?.code ?? "";
  form.name = row?.name ?? "";
  form.description = row?.description ?? "";
  form.kind = row?.kind ?? "http-webhook";
  form.enabled = row?.enabled ?? true;
  let cfg: Record<string, unknown> = {};
  if (row?.configurationJson) {
    try {
      const parsed: unknown = JSON.parse(row.configurationJson);
      if (parsed && typeof parsed === "object" && !Array.isArray(parsed)) {
        cfg = parsed as Record<string, unknown>;
      }
    } catch {
      cfg = {};
    }
  }
  form.url = typeof cfg.url === "string" ? cfg.url : "";
  form.method = typeof cfg.method === "string" ? cfg.method : "POST";
  form.secretReference = typeof cfg.secretReference === "string" ? cfg.secretReference : "";
  form.secretHeaderName =
    typeof cfg.secretHeaderName === "string" ? cfg.secretHeaderName : "Authorization";
  form.secretHeaderPrefix =
    typeof cfg.secretHeaderPrefix === "string" ? cfg.secretHeaderPrefix : "Bearer ";
  form.secretField = typeof cfg.secretField === "string" ? cfg.secretField : "token";
  form.executablePath = typeof cfg.executablePath === "string" ? cfg.executablePath : "";
  form.argsText = Array.isArray(cfg.arguments)
    ? cfg.arguments.map((item) => String(item)).join("\n")
    : "";
  form.workingDirectory = typeof cfg.workingDirectory === "string" ? cfg.workingDirectory : "";
  form.deliveryKind = typeof cfg.deliveryKind === "string" ? cfg.deliveryKind : "desktop";
  form.title = typeof cfg.title === "string" ? cfg.title : "";
  form.body = typeof cfg.body === "string" ? cfg.body : "";
  form.businessCode = typeof cfg.businessCode === "string" ? cfg.businessCode : "";
  form.recipientKind = typeof cfg.recipientKind === "string" ? cfg.recipientKind : "admin";
  form.recipientId = typeof cfg.recipientId === "string" ? cfg.recipientId : "";
  form.showToast = typeof cfg.showToast === "boolean" ? cfg.showToast : true;
  form.showInInbox = typeof cfg.showInInbox === "boolean" ? cfg.showInInbox : true;
  snapshot.value = JSON.stringify(form);
}

watch(
  () => props.open,
  (open) => {
    if (open) loadFromEditing();
  },
  { immediate: true },
);

function reset() {
  if (!snapshot.value) return;
  Object.assign(form, JSON.parse(snapshot.value));
}

const isValid = computed(() => {
  if (!form.code.trim() || !form.name.trim()) return false;
  if (form.kind === "http-webhook") {
    return /^https?:\/\/[^/\s]+/i.test(form.url.trim());
  }
  if (form.kind === "host-command") {
    return form.executablePath.trim().startsWith("/");
  }
  if (form.deliveryKind === "business") {
    return Boolean(form.businessCode.trim());
  }
  return true;
});

function buildConfigJson(): string {
  if (form.kind === "http-webhook") {
    return JSON.stringify({
      url: form.url.trim(),
      method: form.method,
      ...(form.secretReference.trim()
        ? {
            secretReference: form.secretReference.trim(),
            secretHeaderName: form.secretHeaderName.trim() || "Authorization",
            secretHeaderPrefix: form.secretHeaderPrefix,
            secretField: form.secretField.trim() || "token",
          }
        : {}),
    });
  }
  if (form.kind === "host-command") {
    const args = form.argsText
      .split(/\r?\n/)
      .map((line) => line.trim())
      .filter(Boolean);
    return JSON.stringify({
      executablePath: form.executablePath.trim(),
      arguments: args,
      ...(form.workingDirectory.trim() ? { workingDirectory: form.workingDirectory.trim() } : {}),
    });
  }
  if (form.deliveryKind === "business") {
    return JSON.stringify({
      deliveryKind: "business",
      businessCode: form.businessCode.trim(),
      recipientKind: form.recipientKind,
      recipientId: form.recipientId.trim(),
    });
  }
  return JSON.stringify({
    deliveryKind: "desktop",
    title: form.title.trim() || "定时任务提醒",
    body: form.body.trim(),
    showToast: form.showToast,
    showInInbox: form.showInInbox,
    countsTowardBadge: form.showInInbox,
  });
}

function submit() {
  if (!isValid.value || props.busy) return;
  emit(
    "save",
    {
      code: form.code.trim(),
      name: form.name.trim(),
      description: form.description.trim() || null,
      kind: form.kind,
      enabled: form.enabled,
      configurationJson: buildConfigJson(),
      revision: props.editing?.revision,
    },
    props.editing?.id,
  );
}
</script>

<template>
  <FormModal
    class="task-editor-modal"
    :open="open"
    :title="editing ? '编辑执行器配置' : '新建执行器配置'"
    :busy="busy"
    :draft-error="error"
    :confirm-disabled="!isValid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <fieldset class="task-form" :disabled="busy">
      <section class="task-form-section">
        <h3>基本信息</h3>
        <div class="form-grid">
          <label>
            <span>执行器编码</span>
            <input
              v-model="form.code"
              :disabled="Boolean(editing)"
              maxlength="100"
              placeholder="例如：webhook.deploy-hook"
              required
            />
          </label>
          <label>
            <span>显示名称</span>
            <input
              v-model="form.name"
              maxlength="200"
              placeholder="例如：发布通知 Webhook"
              required
            />
          </label>
          <label>
            <span>执行器类型</span>
            <select v-model="form.kind" :disabled="Boolean(editing)" aria-label="执行器类型">
              <option value="http-webhook">HTTP / Webhook</option>
              <option value="host-command">宿主机受控命令（需 Sudo）</option>
              <option value="notification-message">消息通知</option>
            </select>
          </label>
          <label class="switch-field">
            <span>启用状态</span>
            <span class="switch-control">
              <input v-model="form.enabled" type="checkbox" role="switch" />
              <span aria-hidden="true"></span>
              <b>{{ form.enabled ? "启用" : "停用" }}</b>
            </span>
          </label>
          <label class="wide">
            <span>说明（可选）</span>
            <textarea v-model="form.description" rows="2" maxlength="2000" />
          </label>
        </div>
      </section>

      <section v-if="form.kind === 'http-webhook'" class="task-form-section">
        <h3>Webhook 参数</h3>
        <div class="form-grid">
          <label class="wide">
            <span>目标 URL</span>
            <input v-model="form.url" type="url" placeholder="https://example.com/hook" required />
            <small>自动拦截内网元数据与链路本地地址，禁止内嵌口令</small>
          </label>
          <label>
            <span>HTTP 方法</span>
            <select v-model="form.method" aria-label="HTTP 方法">
              <option value="POST">POST</option>
              <option value="GET">GET</option>
              <option value="PUT">PUT</option>
              <option value="PATCH">PATCH</option>
              <option value="DELETE">DELETE</option>
            </select>
          </label>
          <label>
            <span>密钥引用（可选）</span>
            <input
              v-model="form.secretReference"
              list="task-secret-options"
              placeholder="留空则不附带凭据"
            />
            <datalist id="task-secret-options">
              <option v-for="refPath in secretOptions" :key="refPath" :value="refPath" />
            </datalist>
          </label>
          <label v-if="form.secretReference.trim()">
            <span>请求头名称</span>
            <input v-model="form.secretHeaderName" placeholder="Authorization" />
          </label>
          <label v-if="form.secretReference.trim()">
            <span>请求头前缀</span>
            <input v-model="form.secretHeaderPrefix" placeholder="Bearer " />
          </label>
          <label v-if="form.secretReference.trim()">
            <span>密钥字段名</span>
            <input v-model="form.secretField" placeholder="token" />
          </label>
        </div>
      </section>

      <section v-else-if="form.kind === 'host-command'" class="task-form-section">
        <h3>宿主机命令参数</h3>
        <div class="form-grid">
          <label class="wide">
            <span>可执行文件绝对路径</span>
            <input v-model="form.executablePath" placeholder="/usr/bin/echo" required />
            <small>保存时需要完成 Sudo 提权验证，运行时清空敏感环境变量</small>
          </label>
          <label class="wide">
            <span>工作目录（可选）</span>
            <input v-model="form.workingDirectory" placeholder="/var/lib/mistyberry" />
          </label>
          <label class="wide">
            <span>命令行参数（每行一个）</span>
            <textarea v-model="form.argsText" rows="3" placeholder="--flag&#10;value" />
          </label>
        </div>
      </section>

      <section v-else class="task-form-section">
        <h3>消息通知参数</h3>
        <div class="form-grid">
          <label>
            <span>投递类型</span>
            <select v-model="form.deliveryKind" aria-label="投递类型">
              <option value="desktop">桌面通知中心</option>
              <option value="business">业务通知模板</option>
            </select>
          </label>
          <template v-if="form.deliveryKind === 'desktop'">
            <label>
              <span>默认标题</span>
              <input v-model="form.title" maxlength="200" placeholder="定时任务提醒" />
            </label>
            <label class="wide">
              <span>默认正文</span>
              <textarea v-model="form.body" rows="2" maxlength="2000" />
            </label>
            <label class="switch-field">
              <span>弹出提示</span>
              <span class="switch-control">
                <input v-model="form.showToast" type="checkbox" role="switch" />
                <span aria-hidden="true"></span>
                <b>{{ form.showToast ? "是" : "否" }}</b>
              </span>
            </label>
            <label class="switch-field">
              <span>写入收件箱</span>
              <span class="switch-control">
                <input v-model="form.showInInbox" type="checkbox" role="switch" />
                <span aria-hidden="true"></span>
                <b>{{ form.showInInbox ? "是" : "否" }}</b>
              </span>
            </label>
          </template>
          <template v-else>
            <label>
              <span>业务编码</span>
              <input v-model="form.businessCode" placeholder="例如：system.alert" required />
            </label>
            <label>
              <span>接收方类型</span>
              <select v-model="form.recipientKind" aria-label="接收方类型">
                <option value="admin">管理员</option>
                <option value="customer">客户</option>
              </select>
            </label>
            <label class="wide">
              <span>接收方标识</span>
              <input v-model="form.recipientId" placeholder="账号 ID" />
            </label>
          </template>
        </div>
      </section>
    </fieldset>
  </FormModal>
</template>
