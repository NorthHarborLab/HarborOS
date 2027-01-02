<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import {
  SquareSwitch,
  isValidIanaTimeZone,
  parseDatetimeLocalToUtcIso,
  type ConfiguredTaskExecutorRecord,
  type ScheduledTaskExecutor,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { computed, reactive, ref, watch } from "vue";
import { permittedDraft, validDraft } from "../definitions/fields";
import { executorKindLabel, toDatetimeLocalInput } from "../definitions/format";
import type { TaskDraft } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  creating: boolean;
  busy: boolean;
  initial: TaskDraft;
  editableFields: string[];
  executors: ScheduledTaskExecutor[];
  configuredExecutors: ConfiguredTaskExecutorRecord[];
}>();
const emit = defineEmits<{ cancel: []; save: [draft: TaskDraft] }>();
const draft = reactive<TaskDraft>({});
const openedSnapshot = ref<TaskDraft>({});
const runAtLocal = ref("");
const visible = (field: string) => props.editableFields.includes(field);
const hasBasicFields = computed(() =>
  ["name", "enabled", "targetService", "executorKey", "description"].some(visible),
);
const hasScheduleFields = computed(() =>
  ["scheduleKind", "intervalSeconds", "cronExpression", "timeZoneId"].some(visible),
);
const hasAdvancedFields = computed(() =>
  ["timeoutSeconds", "maxAttempts", "retryDelaySeconds"].some(visible),
);
const executorChoice = computed({
  get: () => {
    if (draft.configuredExecutorId) return `configured::${draft.configuredExecutorId}`;
    return draft.targetService && draft.executorKey
      ? `${draft.targetService}::${draft.executorKey}`
      : "";
  },
  set: (choice: string) => {
    if (choice.startsWith("configured::")) {
      const id = choice.slice("configured::".length);
      draft.configuredExecutorId = id;
      draft.targetService = "mistyberry-tasks";
      draft.executorKey = `configured:${id}`;
      return;
    }
    draft.configuredExecutorId = null;
    const executor = props.executors.find((item) => `${item.serviceId}::${item.key}` === choice);
    if (executor) {
      draft.targetService = executor.serviceId;
      draft.executorKey = executor.key;
    }
  },
});
const selectedConfigured = computed(() =>
  draft.configuredExecutorId
    ? props.configuredExecutors.find((item) => item.id === draft.configuredExecutorId)
    : undefined,
);
const executorDescription = computed(() => {
  if (selectedConfigured.value) {
    return `${executorKindLabel(selectedConfigured.value.kind)}${
      selectedConfigured.value.description ? ` · ${selectedConfigured.value.description}` : ""
    }`;
  }
  return props.executors.find(
    (item) => item.serviceId === draft.targetService && item.key === draft.executorKey,
  )?.description;
});
const valid = computed(() => validDraft(draft, props.editableFields, props.creating));

function onRunAtInput(value: string) {
  runAtLocal.value = value;
  if (!value) {
    draft.runAt = null;
    return;
  }
  draft.runAt = parseDatetimeLocalToUtcIso(value, draft.timeZoneId);
}

function reset() {
  Object.keys(draft).forEach((key) => delete draft[key as keyof TaskDraft]);
  Object.assign(draft, openedSnapshot.value);
  runAtLocal.value = toDatetimeLocalInput(draft.runAt, draft.timeZoneId);
}

watch(
  () => draft.timeZoneId,
  (zone) => {
    if (draft.scheduleKind === "once" && draft.runAt && isValidIanaTimeZone(zone)) {
      runAtLocal.value = toDatetimeLocalInput(draft.runAt, zone);
    }
  },
);

function submit() {
  if (valid.value) emit("save", permittedDraft(draft, props.editableFields));
}

watch(
  () => props.open,
  (open) => {
    if (open) {
      openedSnapshot.value = { ...props.initial };
      reset();
    }
  },
  { immediate: true },
);
</script>

<template>
  <FormModal
    class="task-editor-modal"
    :open="open"
    :title="t(creating ? 'createTask' : 'editTaskTitle')"
    :busy="busy"
    :busy-text="t('workingText')"
    :confirm-text="t('saveText')"
    :confirm-disabled="!valid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <fieldset class="task-form" :disabled="busy">
      <section v-if="hasBasicFields" class="task-form-section">
        <h3>{{ t("sectionBasicInfo") }}</h3>
        <div class="form-grid">
          <label v-if="visible('name')">
            <span>{{ t("taskName") }}</span>
            <input
              v-model="draft.name"
              required
              maxlength="200"
              :placeholder="t('taskNamePlaceholder')"
            />
          </label>
          <div v-if="visible('enabled')" class="field-block switch-field">
            <span>{{ t("colAutoRun") }}</span>
            <SquareSwitch
              :model-value="Boolean(draft.enabled)"
              :aria-label="t('colAutoRun')"
              :on-label="t('actionEnable')"
              :off-label="t('actionPause')"
              show-status
              @update:model-value="draft.enabled = $event"
            />
          </div>
          <label v-if="visible('targetService') && visible('executorKey')" class="wide">
            <span>{{ t("taskExecutor") }}</span>
            <select v-model="executorChoice" :aria-label="t('taskExecutor')" required>
              <option disabled value="">{{ t("selectExecutorPlaceholder") }}</option>
              <optgroup v-if="configuredExecutors.length" :label="t('configuredExecutorsGroup')">
                <option
                  v-for="item in configuredExecutors"
                  :key="`configured::${item.id}`"
                  :value="`configured::${item.id}`"
                >
                  {{ item.name }} · {{ executorKindLabel(item.kind) }}
                </option>
              </optgroup>
              <optgroup v-if="executors.length" :label="t('moduleExecutorsGroup')">
                <option
                  v-for="item in executors"
                  :key="`${item.serviceId}::${item.key}`"
                  :value="`${item.serviceId}::${item.key}`"
                >
                  {{ item.name }} · {{ item.serviceId }}
                </option>
              </optgroup>
            </select>
            <small v-if="executorDescription">{{ executorDescription }}</small>
          </label>
          <label v-if="visible('description')" class="wide">
            <span>{{ t("optionalDescription") }}</span>
            <textarea
              v-model="draft.description"
              maxlength="2000"
              rows="2"
              :placeholder="t('taskDescPlaceholder')"
            />
          </label>
        </div>
      </section>

      <section v-if="hasScheduleFields" class="task-form-section">
        <h3>{{ t("sectionSchedulePlan") }}</h3>
        <div class="form-grid">
          <label v-if="visible('scheduleKind')">
            <span>{{ t("colSchedule") }}</span>
            <select v-model="draft.scheduleKind" :aria-label="t('colSchedule')">
              <option value="interval">{{ t("scheduleKindInterval") }}</option>
              <option value="cron">{{ t("scheduleKindCron") }}</option>
              <option value="once">{{ t("scheduleKindOnce") }}</option>
            </select>
          </label>
          <label v-if="draft.scheduleKind === 'interval' && visible('intervalSeconds')">
            <span>{{ t("intervalSecondsLabel") }}</span>
            <input
              v-model.number="draft.intervalSeconds"
              type="number"
              min="1"
              max="31536000"
              required
            />
          </label>
          <div
            v-if="draft.scheduleKind === 'cron' && visible('cronExpression')"
            class="wide field-block"
          >
            <label for="task-cron-input">{{ t("scheduleKindCron") }}</label>
            <CronExpressionInput
              v-model="draft.cronExpression"
              input-id="task-cron-input"
              :time-zone="draft.timeZoneId"
              :aria-label="t('scheduleKindCron')"
              required
            />
            <small>{{ t("cronHint") }}</small>
          </div>
          <div v-if="draft.scheduleKind === 'once'" class="field-block">
            <span>{{ t("onceTriggerTimeLabel") }}</span>
            <DatePicker
              :model-value="runAtLocal"
              mode="datetime"
              :aria-label="t('onceTriggerTimeAria')"
              :disabled="busy"
              required
              @update:model-value="onRunAtInput"
            />
            <small>{{ t("onceHint") }}</small>
          </div>
          <div v-if="visible('timeZoneId')" class="wide field-block">
            <label for="task-timezone-input">{{ t("executionTimeZone") }}</label>
            <TimeZoneSelect
              v-model="draft.timeZoneId"
              input-id="task-timezone-input"
              :aria-label="t('executionTimeZone')"
              required
            />
          </div>
        </div>
      </section>

      <details v-if="hasAdvancedFields" class="task-form-section advanced-section" open>
        <summary>{{ t("sectionAdvanced") }}</summary>
        <div class="form-grid advanced-grid">
          <label v-if="visible('timeoutSeconds')">
            <span>{{ t("timeoutSecondsLabel") }}</span>
            <input v-model.number="draft.timeoutSeconds" type="number" min="1" max="300" required />
          </label>
          <label v-if="visible('maxAttempts')">
            <span>{{ t("maxAttemptsLabel") }}</span>
            <input v-model.number="draft.maxAttempts" type="number" min="1" max="10" required />
            <small>{{ t("maxAttemptsHint") }}</small>
          </label>
          <label v-if="visible('retryDelaySeconds')">
            <span>{{ t("retryDelaySecondsLabel") }}</span>
            <input
              v-model.number="draft.retryDelaySeconds"
              type="number"
              min="1"
              max="3600"
              required
            />
          </label>
        </div>
      </details>

      <section v-if="visible('parametersJson')" class="task-form-section parameter-section">
        <h3>{{ t("sectionParametersOverride") }}</h3>
        <label>
          <textarea
            v-model="draft.parametersJson"
            :aria-label="t('sectionParametersOverride')"
            rows="4"
            maxlength="16384"
            spellcheck="false"
            required
          />
          <small>{{ t("parametersHint") }}</small>
        </label>
      </section>
    </fieldset>
  </FormModal>
</template>
