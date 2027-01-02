<script setup lang="ts">
import type { AppFeedbackController, DesktopNotificationsAdmin } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref } from "vue";
import { notifyAdminError } from "../api";
import { t } from "../i18n";
import { channelKind, channelUpdate, rules, type ChannelDraft } from "./channelSettings";
import { senderSecretReferenceView } from "./senderSecretReference";

const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  feedback: AppFeedbackController;
  code: string;
  kind?: string;
  initial: ChannelDraft;
  references: string[];
}>();

const emit = defineEmits<{ cancel: []; saved: [] }>();
const draft = reactive({ ...props.initial });
const busy = ref(false);

const resolvedKind = channelKind(props.kind ?? props.code);
const email = resolvedKind === "email";
const webhook = resolvedKind === "webhook";

const title = computed(() =>
  email ? t("editorTitleEmail") : webhook ? t("editorTitleWebhook") : t("editorTitleTelegram"),
);

const options = computed(() =>
  [...new Set([...props.references, props.initial.secretReference])]
    .filter(Boolean)
    .map((value) => ({ value, label: senderSecretReferenceView(value).label })),
);

function reset() {
  Object.assign(draft, props.initial);
}

async function submit() {
  if (busy.value) return;
  busy.value = true;
  try {
    const input = channelUpdate(resolvedKind || props.code, draft);
    await props.admin.updateChannel(props.code, input);
    emit("saved");
  } catch (caught) {
    await notifyAdminError(props.feedback, caught).catch(() => undefined);
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <FormModal
    open
    :class="{ compact: !email }"
    :title="title"
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    :maximizable="email"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="channel-form-grid">
      <label class="field">
        <span class="field-label">{{ t("fieldChannelName") }}</span>
        <input v-model="draft.name" name="name" required maxlength="100" :disabled="busy" />
      </label>
      <div class="field">
        <span class="field-label">{{ t("fieldChannelStatus") }}</span>
        <label class="toggle-box">
          <input v-model="draft.isEnabled" name="isEnabled" type="checkbox" :disabled="busy" />
          <span>{{ t("enableChannelToggle") }}</span>
        </label>
      </div>
      <template v-if="email">
        <label class="field">
          <span class="field-label">{{ t("fieldSmtpHost") }}</span>
          <input
            v-model="draft.host"
            name="host"
            maxlength="500"
            :required="draft.isEnabled"
            :disabled="busy"
          />
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldPort") }}</span>
          <input
            v-model.number="draft.port"
            name="port"
            type="number"
            required
            v-bind="rules.port"
            :disabled="busy"
          />
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldFromAddress") }}</span>
          <input
            v-model="draft.fromAddress"
            type="email"
            name="fromAddress"
            maxlength="500"
            :required="draft.isEnabled"
            :disabled="busy"
          />
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldFromName") }}</span>
          <input v-model="draft.fromName" name="fromName" maxlength="500" :disabled="busy" />
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldSmtpUsername") }}</span>
          <input
            v-model="draft.username"
            name="username"
            maxlength="500"
            autocomplete="off"
            :disabled="busy"
          />
        </label>
        <div class="field">
          <span class="field-label">{{ t("fieldTransportEncryption") }}</span>
          <label class="toggle-box">
            <input v-model="draft.enableSsl" name="enableSsl" type="checkbox" :disabled="busy" />
            <span>{{ t("enableTlsToggle") }}</span>
          </label>
        </div>
      </template>
      <label v-else-if="webhook" class="field field-span-2">
        <span class="field-label">{{ t("fieldWebhookUrl") }}</span>
        <input
          v-model="draft.endpointOrTarget"
          name="endpointOrTarget"
          type="url"
          maxlength="500"
          :required="draft.isEnabled"
          :disabled="busy"
        />
      </label>
      <label v-else class="field">
        <span class="field-label">{{ t("fieldTimeoutSeconds") }}</span>
        <input
          v-model.number="draft.timeoutSeconds"
          type="number"
          name="timeoutSeconds"
          v-bind="rules.timeout"
          required
          :disabled="busy"
        />
      </label>
      <label class="field" :class="{ 'field-span-2': email || webhook }">
        <span class="field-label">{{ t("fieldSecretReference") }}</span>
        <select
          v-model="draft.secretReference"
          :aria-label="t('fieldSecretReference')"
          name="secretReference"
          :disabled="busy"
        >
          <option value="">{{ t("secretNone") }}</option>
          <option v-for="option in options" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
        <small class="field-hint">{{
          email ? t("secretHintEmail") : webhook ? t("secretHintWebhook") : t("secretHintTelegram")
        }}</small>
        <small v-if="!options.length" class="field-hint">{{ t("secretHintEmpty") }}</small>
      </label>
    </div>
  </FormModal>
</template>
