<script setup lang="ts">
import { computed, ref } from "vue";
import type { DesktopGatewaySecretOption } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { acmeChallengeTypes, acmeDnsProviders, acmeProviders } from "../definitions/constants";
import { acmeCertInput, pemInput, selfSignedInput } from "../definitions/fields";
import type {
  AcmeChallengeType,
  AcmeDnsProvider,
  AcmeIssueInput,
  AcmeProvider,
  CertificateDialogKind,
} from "../definitions/types";

const props = defineProps<{
  mode: CertificateDialogKind;
  secretOptions: DesktopGatewaySecretOption[];
  busy: boolean;
  error: string;
}>();
const emit = defineEmits<{
  acme: [input: AcmeIssueInput];
  generate: [input: ReturnType<typeof selfSignedInput>];
  importPem: [input: ReturnType<typeof pemInput>];
  close: [];
  reset: [];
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
const validation = ref("");
const title = computed(() => {
  if (props.mode === "acme") return "自动申请 ACME 域名证书";
  if (props.mode === "import") return "导入 PEM 证书";
  return "生成 SAN 自签名证书";
});
const confirmText = computed(() => {
  if (props.mode === "acme") return "立即申请";
  if (props.mode === "import") return "导入";
  return "生成证书";
});

function submit() {
  const d = draft.value;
  validation.value = "";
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
  } catch (error) {
    validation.value = error instanceof Error ? error.message : "请检查输入";
  }
}
function reset() {
  draft.value = { ...initial };
  validation.value = "";
  emit("reset");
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
      <label class="field"
        >证书名称<input v-model="draft.name" maxlength="128" required placeholder="主站泛域名证书"
      /></label>
      <template v-if="mode === 'acme'">
        <label class="field">
          联系邮箱
          <input
            v-model="draft.email"
            type="email"
            maxlength="254"
            required
            placeholder="ops@example.com"
          />
        </label>
        <label class="field span-all">
          域名列表（多个域名用逗号、空格或换行分隔）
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
          CA 环境
          <select v-model="draft.provider">
            <option v-for="item in acmeProviders" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <label class="field">
          验证方式
          <select v-model="draft.challengeType">
            <option v-for="item in acmeChallengeTypes" :key="item.id" :value="item.id">
              {{ item.label }}
            </option>
          </select>
        </label>
        <template v-if="draft.challengeType === 'dns-01'">
          <label class="field">
            DNS 服务商
            <select v-model="draft.dnsProvider">
              <option v-for="item in acmeDnsProviders" :key="item.id" :value="item.id">
                {{ item.label }}
              </option>
            </select>
          </label>
          <label class="field">
            密钥库引用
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
          由系统任务管理自动续期
        </label>
        <label class="field">
          提前续期天数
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
          {{
            draft.challengeType === "dns-01"
              ? "DNS-01 凭据仅在验证期间从密钥库按需内存读取，严禁明文保存。"
              : "HTTP-01 需要公网 80 端口可达 MistyBerry Gateway 并正确响应 /.well-known/acme-challenge/。"
          }}
        </small>
      </template>
      <template v-else-if="mode === 'import'">
        <label class="field"
          >证书 PEM<textarea
            v-model="draft.certificatePem"
            class="pem"
            rows="5"
            required
            spellcheck="false"
            autocomplete="off"
            placeholder="-----BEGIN CERTIFICATE-----"
          />
        </label>
        <label class="field"
          >私钥 PEM<textarea
            v-model="draft.privateKeyPem"
            class="pem"
            rows="5"
            required
            spellcheck="false"
            autocomplete="off"
            placeholder="-----BEGIN PRIVATE KEY-----"
          />
        </label>
        <small>请粘贴匹配的未加密私钥。导入后无法从证书库查看私钥。</small>
      </template>
      <template v-else>
        <label class="field"
          >SAN 域名或 IP 地址<textarea
            v-model="draft.san"
            rows="3"
            required
            spellcheck="false"
            placeholder="app.example.com, localhost, 127.0.0.1"
          />
        </label>
        <small>多个地址用逗号、空格或换行分隔。自签名证书适用于开发或内网环境。</small>
        <label class="field"
          >有效期（天）<input
            v-model.number="draft.validityDays"
            type="number"
            min="1"
            max="3650"
            required
        /></label>
      </template>
    </fieldset>
    <template #footer-actions
      ><p v-if="validation || error" class="error" role="alert">
        {{ validation || error }}
      </p></template
    >
  </FormModal>
</template>
