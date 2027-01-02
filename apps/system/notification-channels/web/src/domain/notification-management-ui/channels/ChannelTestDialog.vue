<script setup lang="ts">
import type {
  AppFeedbackController,
  DesktopNotificationChannel,
  DesktopNotificationsAdmin,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { reactive, ref } from "vue";
import { notifyAdminError } from "../api";
import { t } from "../i18n";
import { channelKind, testTarget } from "./channelSettings";

const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  feedback: AppFeedbackController;
  channel: DesktopNotificationChannel;
}>();

const emit = defineEmits<{ cancel: []; tested: [message: string] }>();
const initial = { target: "", dryRun: true };
const draft = reactive({ ...initial });
const busy = ref(false);

const kind = channelKind(props.channel);
const email = kind === "email";
const webhook = kind === "webhook";

function reset() {
  Object.assign(draft, initial);
}

async function submit() {
  if (busy.value) return;
  const validationError = testTarget(kind || props.channel.id, draft.target);
  if (validationError) {
    await props.feedback.tip.error(validationError).catch(() => undefined);
    return;
  }
  busy.value = true;
  try {
    const result = await props.admin.testChannel(props.channel.id, {
      target: draft.target.trim(),
      dryRun: draft.dryRun,
    });
    if (!result.succeeded) {
      await props.feedback.tip
        .error(result.errorMessage || result.errorCode || t("channelTestFailed"))
        .catch(() => undefined);
      return;
    }
    emit("tested", result.dryRun ? t("channelDryRunPassed") : t("channelTestSent"));
  } catch (caught) {
    await notifyAdminError(props.feedback, caught, t("channelTestFailed")).catch(() => undefined);
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <FormModal
    open
    class="compact"
    :maximizable="false"
    :title="t('testDialogTitle', { name: channel.name ?? channel.id })"
    :busy="busy"
    :busy-text="t('saving')"
    :confirm-text="draft.dryRun ? t('validateConfig') : t('sendTestMessage')"
    @confirm="submit"
    @reset="reset"
    @cancel="emit('cancel')"
  >
    <div class="channel-form-grid">
      <label class="field">
        <span class="field-label">{{
          email
            ? t("fieldRecipientEmail")
            : webhook
              ? t("fieldWebhookTarget")
              : t("fieldTelegramChatId")
        }}</span>
        <input
          v-model="draft.target"
          name="target"
          :type="email ? 'email' : webhook ? 'url' : 'text'"
          :maxlength="email ? 320 : webhook ? 500 : 64"
          required
          :disabled="busy"
        />
      </label>
      <div class="field">
        <span class="field-label">{{ t("fieldTestMode") }}</span>
        <label class="toggle-box">
          <input v-model="draft.dryRun" name="dryRun" type="checkbox" :disabled="busy" />
          <span>{{ t("dryRunToggle") }}</span>
        </label>
      </div>
      <small v-if="!draft.dryRun" class="field-hint field-span-2">
        {{ t("liveTestHint") }}
      </small>
    </div>
  </FormModal>
</template>
