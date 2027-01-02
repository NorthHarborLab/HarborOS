<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import {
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

const props = defineProps<{
  open: boolean;
  creating: boolean;
  busy: boolean;
  error: string;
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
    :title="creating ? '新建手动任务' : '编辑手动任务'"
    :busy="busy"
    :draft-error="error"
    :confirm-disabled="!valid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <fieldset class="task-form" :disabled="busy">
      <section v-if="hasBasicFields" class="task-form-section">
        <h3>基本信息</h3>
        <div class="form-grid">
          <label v-if="visible('name')">
            <span>任务名称</span>
            <input
              v-model="draft.name"
              required
              maxlength="200"
              placeholder="填写便于识别的任务名称"
            />
          </label>
          <label v-if="visible('enabled')" class="switch-field">
            <span>自动执行</span>
            <span class="switch-control">
              <input v-model="draft.enabled" type="checkbox" role="switch" />
              <span aria-hidden="true"></span>
              <b>{{ draft.enabled ? "启用" : "暂停" }}</b>
            </span>
          </label>
          <label v-if="visible('targetService') && visible('executorKey')" class="wide">
            <span>任务执行器</span>
            <select v-model="executorChoice" aria-label="任务执行器" required>
              <option disabled value="">请选择执行器</option>
              <optgroup v-if="configuredExecutors.length" label="用户可配置执行器">
                <option
                  v-for="item in configuredExecutors"
                  :key="`configured::${item.id}`"
                  :value="`configured::${item.id}`"
                >
                  {{ item.name }} · {{ executorKindLabel(item.kind) }}
                </option>
              </optgroup>
              <optgroup v-if="executors.length" label="允许手动调度的模块执行器">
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
            <span>说明（可选）</span>
            <textarea
              v-model="draft.description"
              maxlength="2000"
              rows="2"
              placeholder="请输入任务的说明信息"
            />
          </label>
        </div>
      </section>

      <section v-if="hasScheduleFields" class="task-form-section">
        <h3>执行计划</h3>
        <div class="form-grid">
          <label v-if="visible('scheduleKind')">
            <span>执行周期</span>
            <select v-model="draft.scheduleKind" aria-label="执行周期">
              <option value="interval">固定间隔</option>
              <option value="cron">Cron 表达式</option>
              <option value="once">单次定点执行</option>
            </select>
          </label>
          <label v-if="draft.scheduleKind === 'interval' && visible('intervalSeconds')">
            <span>间隔（秒）</span>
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
            <label for="task-cron-input">Cron 表达式</label>
            <CronExpressionInput
              v-model="draft.cronExpression"
              input-id="task-cron-input"
              :time-zone="draft.timeZoneId"
              aria-label="Cron 表达式"
              required
            />
            <small>支持 5、6、7 段格式；示例为每天 02:00</small>
          </div>
          <div v-if="draft.scheduleKind === 'once'" class="field-block">
            <span>触发时间（按所选执行时区）</span>
            <DatePicker
              :model-value="runAtLocal"
              mode="datetime"
              aria-label="触发时间"
              :disabled="busy"
              required
              @update:model-value="onRunAtInput"
            />
            <small>执行成功后自动停用并保留历史记录</small>
          </div>
          <div v-if="visible('timeZoneId')" class="wide field-block">
            <label for="task-timezone-input">执行时区</label>
            <TimeZoneSelect
              v-model="draft.timeZoneId"
              input-id="task-timezone-input"
              aria-label="执行时区"
              required
            />
          </div>
        </div>
      </section>

      <details v-if="hasAdvancedFields" class="task-form-section advanced-section" open>
        <summary>高级设置</summary>
        <div class="form-grid advanced-grid">
          <label v-if="visible('timeoutSeconds')">
            <span>单次超时（秒）</span>
            <input v-model.number="draft.timeoutSeconds" type="number" min="1" max="300" required />
          </label>
          <label v-if="visible('maxAttempts')">
            <span>最多尝试次数</span>
            <input v-model.number="draft.maxAttempts" type="number" min="1" max="10" required />
            <small>包含首次调用</small>
          </label>
          <label v-if="visible('retryDelaySeconds')">
            <span>首次重试等待（秒）</span>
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
        <h3>执行参数覆盖（JSON 对象）</h3>
        <label>
          <textarea
            v-model="draft.parametersJson"
            aria-label="执行参数覆盖（JSON 对象）"
            rows="4"
            maxlength="16384"
            spellcheck="false"
            required
          />
          <small>可覆盖执行器中的 url、method、title、body 或业务参数；默认填写 {}</small>
        </label>
      </section>
    </fieldset>
  </FormModal>
</template>
