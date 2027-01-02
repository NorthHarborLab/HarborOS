<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import { parseDatetimeLocalToUtcIso } from "@mistyberry/desktop-sdk";
import { kinds } from "../definitions/columns";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { formFromData, serializeSecretForm, type SecretValueNode } from "../definitions/secretForm";
import { parseSecretData } from "../definitions/secretData";
import type { SecretDraft } from "../definitions/types";
import SecretValueNodeEditor from "./SecretValueNode.vue";
const props = defineProps<{
  open: boolean;
  busy: boolean;
  initial: SecretDraft;
  editing: boolean;
}>();
const emit = defineEmits<{
  cancel: [];
  submit: [value: SecretDraft];
  dirtyChange: [value: boolean];
}>();
const path = ref("");
const kind = ref<keyof typeof kinds>("custom");
const generate = ref(false),
  hosts = ref(""),
  days = ref(365),
  expiry = ref("");
const templates = {
  apiKey: { apiKey: "" },
  ssh: { privateKey: "", passphrase: "", publicKey: "" },
  sshPassword: { password: "" },
  tls: { certificate: "", privateKey: "" },
  token: { token: "" },
  signing: { signingKey: "" },
  custom: {},
};
function chooseKind() {
  generate.value = kind.value === "tls";
  root.value = formFromData(templates[kind.value]);
  error.value = "";
}

const root = ref<SecretValueNode>(formFromData({}));
const error = ref("");
let snapshot: SecretDraft = { path: "", json: "{}" };
function currentJson(): string {
  if (root.value.type === "object" && root.value.entries.length === 0) return "{}";
  try {
    return serializeSecretForm(root.value).json;
  } catch {
    return "__invalid__";
  }
}
const dirty = computed(() => path.value !== snapshot.path || currentJson() !== snapshot.json);
watch(dirty, (value) => emit("dirtyChange", value));
watch(
  [path, root],
  () => {
    error.value = "";
  },
  { deep: true },
);
watch(
  () => props.open,
  (open) => {
    if (open) resetFrom(props.initial);
    else clear();
  },
);
function resetFrom(value: SecretDraft) {
  kind.value = "custom";
  generate.value = false;
  hosts.value = "";
  days.value = 365;
  expiry.value = "";
  snapshot = { ...value };
  path.value = value.path;
  root.value = formFromData(parseSecretData(value.json));
  error.value = "";
}
function submit() {
  if (props.busy) return;
  error.value = "";
  if (!path.value.trim() || path.value.startsWith("/") || path.value.endsWith("/")) {
    error.value = "完整密钥路径不能为空，且不能以 / 开头或结尾";
    return;
  }
  try {
    if (
      generate.value &&
      kind.value === "tls" &&
      (!hosts.value.trim() || !Number.isInteger(days.value) || days.value < 1 || days.value > 3650)
    )
      throw new Error("请输入域名或 IP，有效期须为 1 到 3650 天");
    const value = generate.value ? { json: "{}" } : serializeSecretForm(root.value);
    const material = props.editing
      ? undefined
      : {
          kind: kind.value,
          generate: generate.value,
          ...(kind.value === "tls" && generate.value
            ? { hosts: hosts.value.trim(), days: days.value }
            : {}),
          ...(kind.value !== "tls" && expiry.value
            ? {
                expiresAt: (() => {
                  const iso = parseDatetimeLocalToUtcIso(expiry.value);
                  if (!iso) throw new Error("到期时间格式无效");
                  return iso;
                })(),
              }
            : {}),
        };
    emit("submit", {
      path: path.value.trim(),
      json: value.json,
      material,
      version: props.initial.version,
    });
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : "密钥字段格式无效";
  }
}
function clear() {
  snapshot = { path: "", json: "{}" };
  path.value = "";
  root.value = formFromData({});
  error.value = "";
}
onBeforeUnmount(clear);
</script>
<template>
  <FormModal
    :open="open"
    :busy="busy"
    :title="editing ? '编辑密钥' : '新建密钥'"
    :confirm-text="editing ? '保存' : '创建'"
    @cancel="emit('cancel')"
    @reset="resetFrom(snapshot)"
    @confirm="submit"
  >
    <div class="secret-form">
      <label
        >完整密钥路径（相对项目根）<input
          v-model="path"
          :disabled="editing || busy"
          maxlength="512"
          autocomplete="off"
          placeholder="根目录示例 smtp；子目录示例 notification/smtp"
      /></label>
      <div v-if="!editing" class="material-options">
        <label
          >密钥类型<select v-model="kind" :disabled="busy" @change="chooseKind">
            <option v-for="(label, key) in kinds" :key="key" :value="key">{{ label }}</option>
          </select></label
        >
        <label v-if="kind !== 'custom'"
          >创建方式<select v-model="generate" :disabled="busy">
            <option :value="false">导入已有材料</option>
            <option :value="true">
              {{
                kind === "ssh"
                  ? "生成 SSH 密钥对"
                  : kind === "sshPassword"
                    ? "生成随机密码"
                    : kind === "tls"
                      ? "生成自签证书"
                      : "生成随机密钥"
              }}
            </option>
          </select></label
        >
        <template v-if="kind === 'tls' && generate">
          <label
            >域名或 IP<input
              v-model="hosts"
              :disabled="busy"
              placeholder="多个地址用英文逗号分隔"
              maxlength="1024"
          /></label>
          <label
            >有效天数<input v-model.number="days" :disabled="busy" type="number" min="1" max="3650"
          /></label>
        </template>
        <div v-else-if="kind !== 'tls'" class="expiry-field">
          <span>到期时间（可选，按桌面时区）</span>
          <DatePicker v-model="expiry" mode="datetime" aria-label="到期时间" :disabled="busy" />
        </div>
      </div>
      <p v-if="kind === 'ssh'" class="form-help">
        供终端（MistyBerry Terminal）远程 SSH 连接使用：导入模式支持 OpenSSH / PEM 私钥、可选口令 passphrase
        与公钥（无口令时可移除 passphrase 字段）；生成模式创建 ECDSA P-256 密钥对，连接时仅通过匿名 memfd
        内存注入，不落盘。
      </p>
      <p v-if="kind === 'sshPassword'" class="form-help">
        供终端（MistyBerry Terminal）远程 SSH 密码认证使用：在 password 字段中填写登录密码，连接握手时仅在无回显提示态单次注入内存。
      </p>
      <p v-if="kind === 'tls'" class="form-help">
        {{
          generate
            ? "生成含 SAN 的 ECDSA P-256 自签服务器证书，客户端需单独信任。"
            : "请粘贴 PEM 证书与配对私钥。仅保存证书时请移除 privateKey 字段。"
        }}
      </p>
      <section v-if="!generate" class="secret-fields-section" aria-label="密钥字段">
        <header>
          <strong>密钥字段</strong><span>逐项选择值类型；对象和数组可继续添加嵌套内容。</span>
        </header>
        <fieldset class="secret-fields-control" :disabled="busy">
          <SecretValueNodeEditor :node="root" root />
        </fieldset>
      </section>
      <p v-else class="form-help">生成后按当前账号的保护方式加密保存。创建响应不返回明文。</p>
      <p v-if="error" class="form-error" role="alert">{{ error }}</p>
      <p class="form-help">
        路径不能为空，根目录下也必须填写密钥名称，例如 smtp。支持子目录路径，例如
        notification/smtp。字段内容不会写入浏览器存储。
      </p>
    </div>
  </FormModal>
</template>
