<script setup lang="ts">
import {
  SquareSwitch,
  type ConfiguredTaskExecutorInput,
  type ConfiguredTaskExecutorKind,
  type ConfiguredTaskExecutorRecord,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  busy: boolean;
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
    title: form.title.trim() || t("defaultTitleFallback"),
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
    :title="t(editing ? 'editExecutorTitle' : 'createExecutorTitle')"
    :busy="busy"
    :busy-text="t('workingText')"
    :confirm-text="t('saveText')"
    :confirm-disabled="!isValid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <fieldset class="task-form" :disabled="busy">
      <section class="task-form-section">
        <h3>{{ t("sectionBasicInfo") }}</h3>
        <div class="form-grid">
          <label>
            <span>{{ t("executorCode") }}</span>
            <input
              v-model="form.code"
              :disabled="Boolean(editing)"
              maxlength="100"
              :placeholder="t('executorCodePlaceholder')"
              required
            />
          </label>
          <label>
            <span>{{ t("displayName") }}</span>
            <input
              v-model="form.name"
              maxlength="200"
              :placeholder="t('executorNamePlaceholder')"
              required
            />
          </label>
          <label>
            <span>{{ t("executorKind") }}</span>
            <select
              v-model="form.kind"
              :disabled="Boolean(editing)"
              :aria-label="t('executorKind')"
            >
              <option value="http-webhook">{{ t("kindWebhook") }}</option>
              <option value="host-command">{{ t("kindHostCommandSudo") }}</option>
              <option value="notification-message">{{ t("kindNotification") }}</option>
            </select>
          </label>
          <div class="field-block switch-field">
            <span>{{ t("enableStatus") }}</span>
            <SquareSwitch
              v-model="form.enabled"
              :aria-label="t('enableStatus')"
              :on-label="t('activeShort')"
              :off-label="t('inactiveShort')"
              show-status
            />
          </div>
          <label class="wide">
            <span>{{ t("optionalDescription") }}</span>
            <textarea v-model="form.description" rows="2" maxlength="2000" />
          </label>
        </div>
      </section>

      <section v-if="form.kind === 'http-webhook'" class="task-form-section">
        <h3>{{ t("sectionWebhookParams") }}</h3>
        <div class="form-grid">
          <label class="wide">
            <span>{{ t("targetUrl") }}</span>
            <input v-model="form.url" type="url" placeholder="https://example.com/hook" required />
            <small>{{ t("webhookUrlHint") }}</small>
          </label>
          <label>
            <span>{{ t("httpMethod") }}</span>
            <select v-model="form.method" :aria-label="t('httpMethod')">
              <option value="POST">POST</option>
              <option value="GET">GET</option>
              <option value="PUT">PUT</option>
              <option value="PATCH">PATCH</option>
              <option value="DELETE">DELETE</option>
            </select>
          </label>
          <label>
            <span>{{ t("secretRefOptional") }}</span>
            <input
              v-model="form.secretReference"
              list="task-secret-options"
              :placeholder="t('secretRefPlaceholder')"
            />
            <datalist id="task-secret-options">
              <option v-for="refPath in secretOptions" :key="refPath" :value="refPath" />
            </datalist>
          </label>
          <label v-if="form.secretReference.trim()">
            <span>{{ t("headerName") }}</span>
            <input v-model="form.secretHeaderName" placeholder="Authorization" />
          </label>
          <label v-if="form.secretReference.trim()">
            <span>{{ t("headerPrefix") }}</span>
            <input v-model="form.secretHeaderPrefix" placeholder="Bearer " />
          </label>
          <label v-if="form.secretReference.trim()">
            <span>{{ t("secretFieldName") }}</span>
            <input v-model="form.secretField" placeholder="token" />
          </label>
        </div>
      </section>

      <section v-else-if="form.kind === 'host-command'" class="task-form-section">
        <h3>{{ t("sectionHostCommandParams") }}</h3>
        <div class="form-grid">
          <label class="wide">
            <span>{{ t("executableAbsPath") }}</span>
            <input v-model="form.executablePath" placeholder="/usr/bin/echo" required />
            <small>{{ t("hostCommandHint") }}</small>
          </label>
          <label class="wide">
            <span>{{ t("workingDirOptional") }}</span>
            <input v-model="form.workingDirectory" placeholder="/var/lib/mistyberry" />
          </label>
          <label class="wide">
            <span>{{ t("commandArgsPerLine") }}</span>
            <textarea v-model="form.argsText" rows="3" placeholder="--flag&#10;value" />
          </label>
        </div>
      </section>

      <section v-else class="task-form-section">
        <h3>{{ t("sectionNotificationParams") }}</h3>
        <div class="form-grid">
          <label>
            <span>{{ t("deliveryKind") }}</span>
            <select v-model="form.deliveryKind" :aria-label="t('deliveryKind')">
              <option value="desktop">{{ t("deliveryDesktop") }}</option>
              <option value="business">{{ t("deliveryBusiness") }}</option>
            </select>
          </label>
          <template v-if="form.deliveryKind === 'desktop'">
            <label>
              <span>{{ t("defaultTitle") }}</span>
              <input
                v-model="form.title"
                maxlength="200"
                :placeholder="t('defaultTitleFallback')"
              />
            </label>
            <label class="wide">
              <span>{{ t("defaultBody") }}</span>
              <textarea v-model="form.body" rows="2" maxlength="2000" />
            </label>
            <div class="field-block switch-field">
              <span>{{ t("showPopupToast") }}</span>
              <SquareSwitch
                v-model="form.showToast"
                :aria-label="t('showPopupToast')"
                :on-label="t('yesLabel')"
                :off-label="t('noLabel')"
                show-status
              />
            </div>
            <div class="field-block switch-field">
              <span>{{ t("writeToInbox") }}</span>
              <SquareSwitch
                v-model="form.showInInbox"
                :aria-label="t('writeToInbox')"
                :on-label="t('yesLabel')"
                :off-label="t('noLabel')"
                show-status
              />
            </div>
          </template>
          <template v-else>
            <label>
              <span>{{ t("businessCode") }}</span>
              <input
                v-model="form.businessCode"
                :placeholder="t('businessCodePlaceholder')"
                required
              />
            </label>
            <label>
              <span>{{ t("recipientKind") }}</span>
              <select v-model="form.recipientKind" :aria-label="t('recipientKind')">
                <option value="admin">{{ t("recipientAdmin") }}</option>
                <option value="customer">{{ t("recipientCustomer") }}</option>
              </select>
            </label>
            <label class="wide">
              <span>{{ t("recipientId") }}</span>
              <input v-model="form.recipientId" :placeholder="t('recipientIdPlaceholder')" />
            </label>
          </template>
        </div>
      </section>
    </fieldset>
  </FormModal>
</template>
