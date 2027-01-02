<script setup lang="ts">
import { ArrowDown, ArrowUp, Plus, Trash2, Download, Upload } from "lucide-vue-next";
import { ref } from "vue";
import { agentFeedback } from "../agentFeedback";
import { tAgent as t } from "../agentLocale";
import { saveDownload } from "../helpers/attachments";
import {
  readPlan,
  stepKinds,
  stepName,
  needsText,
  templateFile,
  type Plan,
  type StepKind,
} from "../helpers/pageVerification";

const plan = defineModel<Plan>({ required: true });
const props = defineProps<{ reviewing: boolean; valid: boolean }>();
const file = ref<HTMLInputElement>();
function change(i: number, event: Event) {
  const kind = (event.target as HTMLSelectElement).value as StepKind;
  const old = plan.value.steps[i]!;
  plan.value.steps.splice(i, 1, {
    kind,
    target: old.target,
    ...(needsText(kind) ? { value: "" } : {}),
  });
}
function shift(i: number, by: number) {
  const list = plan.value.steps;
  list.splice(i + by, 0, ...list.splice(i, 1));
}
async function load() {
  const source = file.value?.files?.[0];
  if (!source || props.reviewing || !file.value) return;
  file.value.value = "";
  try {
    if (source.size > 65536)
      throw Error(t("模板不能超过 64 KiB", "Templates must be at most 64 KiB"));
    const draft = readPlan(await source.text(), "template");
    if (!props.reviewing) plan.value = draft;
  } catch (error) {
    void agentFeedback.notifyError(error, t("无法导入模板", "Cannot import template"));
  }
}
</script>
<template>
  <div class="plan">
    <div v-if="!reviewing" class="address dw-field">
      <label
        >{{ t("开发端口", "Development port")
        }}<input
          v-model.number="plan.port"
          class="dw-input"
          type="number"
          min="1024"
          max="65535"
          data-testid="check-port"
          required
      /></label>
      <label
        >{{ t("页面路径", "Page path")
        }}<input
          v-model="plan.path"
          dir="ltr"
          class="dw-input dw-mono"
          maxlength="2048"
          data-testid="check-path"
          required
      /></label>
    </div>
    <strong v-else class="destination dw-mono" dir="ltr"
      >{{ t("开发服务", "Local development") }} · {{ plan.port }}{{ plan.path }}</strong
    >
    <div class="row">
      <strong>{{ t("操作步骤", "Steps") }} · {{ plan.steps.length }} / 12</strong>
      <template v-if="!reviewing">
        <input type="file" hidden ref="file" accept=".json" @change="load" />
        <button type="button" class="button" @click="file?.click()">
          <Upload :size="14" />{{ t("导入", "Import") }}
        </button>
        <button
          type="button"
          class="button"
          :disabled="!valid"
          :title="t('模板不包含查询参数和填写值', 'Query strings and values are omitted')"
          @click="saveDownload('page-check.json', templateFile(plan))"
        >
          <Download :size="14" />{{ t("导出模板", "Export template") }}
        </button>
      </template>
    </div>
    <div class="sequence">
      <p v-if="!plan.steps.length" class="dw-muted">
        {{
          t(
            "仅打开页面并检查加载情况。添加步骤可验证具体交互。",
            "Checks that the page loads. Add steps to verify interactions.",
          )
        }}
      </p>
      <div class="step dw-field" v-for="(step, i) in plan.steps" :key="i">
        <span class="number">{{ i + 1 }}</span>
        <template v-if="!reviewing">
          <select
            :value="step.kind"
            :aria-label="t('操作', 'Action') + ' ' + (i + 1)"
            @change="change(i, $event)"
          >
            <option v-for="kind in stepKinds" :key="kind" :value="kind">
              {{ stepName(kind) }}
            </option>
          </select>
          <input
            v-model="step.target"
            :aria-label="t('目标', 'Target') + ' ' + (i + 1)"
            class="dw-input dw-mono"
            dir="ltr"
            placeholder="#app"
            maxlength="128"
          />
          <div class="tools">
            <button
              type="button"
              class="hw-icon"
              :disabled="!i"
              :aria-label="t('上移', 'Move up') + ' ' + (i + 1)"
              @click="shift(i, -1)"
            >
              <ArrowUp :size="14" />
            </button>
            <button
              type="button"
              class="hw-icon"
              :disabled="i === plan.steps.length - 1"
              :aria-label="t('下移', 'Move down') + ' ' + (i + 1)"
              @click="shift(i, 1)"
            >
              <ArrowDown :size="14" />
            </button>
            <button
              type="button"
              class="hw-icon"
              :aria-label="t('移除', 'Remove') + ' ' + (i + 1)"
              @click="plan.steps.splice(i, 1)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
          <input
            v-if="needsText(step.kind)"
            v-model="step.value"
            :aria-label="t('文本', 'Text') + ' ' + (i + 1)"
            class="dw-input value"
            autocomplete="off"
            :placeholder="
              step.kind === 'fill'
                ? t('仅填写测试数据', 'Use test data only')
                : t('应包含的可见文本', 'Expected visible text')
            "
            maxlength="512"
          />
        </template>
        <template v-else>
          <span>{{ stepName(step.kind) }}</span
          ><code>{{ step.target }}</code>
          <span v-if="step.value" class="value">{{ step.value }}</span>
        </template>
      </div>
    </div>
    <template v-if="!reviewing">
      <button
        type="button"
        class="button add"
        data-testid="add-step"
        :disabled="plan.steps.length >= 12"
        @click="plan.steps.push({ kind: 'visible', target: '' })"
      >
        <Plus :size="15" />{{ t("添加步骤", "Add step") }}
      </button>
      <label class="capture"
        ><input type="checkbox" v-model="plan.screenshot" />{{
          t("返回本次页面截图", "Capture screenshots for this run")
        }}</label
      >
    </template>
    <span v-else>{{
      plan.screenshot
        ? t("截图只显示在本次报告中。", "Screenshots appear in this report only.")
        : t("本次不截图。", "Screenshots off.")
    }}</span>
    <small class="dw-muted">{{
      t(
        "使用独立临时浏览器，仅允许此端口的 GET 请求。请使用测试数据，勿填写密码或令牌。",
        "A disposable browser allows GET requests to this port only. Use test data and keep passwords and tokens out.",
      )
    }}</small>
  </div>
</template>
<style scoped>
.plan,
.address label,
.sequence {
  display: grid;
  gap: 10px;
  min-width: 0;
}
.address {
  display: grid;
  grid-template-columns: minmax(118px, 1fr) minmax(0, 3fr);
  gap: 12px;
}
.address label {
  gap: 5px;
  font-weight: 500;
  font-size: 13px;
}
.row,
.tools,
.capture,
.button {
  display: flex;
  align-items: center;
  gap: 6px;
}
.row {
  flex-wrap: wrap;
}
.row strong {
  margin-inline-end: auto;
}
.step {
  display: grid;
  grid-template-columns: 24px minmax(114px, auto) minmax(74px, 1fr) auto;
  align-items: center;
  gap: 7px;
  min-width: 0;
}
.step input,
.step select,
.address input {
  max-width: none;
  width: 100%;
  min-width: 0;
}
.step code,
.destination,
.value {
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
.number {
  color: var(--text-muted);
  text-align: center;
  font-variant-numeric: tabular-nums;
}
.tools {
  gap: 2px;
}
.value {
  grid-column: 2/-1;
}
.add {
  justify-self: start;
}
.capture input {
  width: 18px;
  height: 18px;
  accent-color: var(--accent);
}
small {
  font-size: 12px;
  line-height: 1.55;
}
p {
  margin: 0;
}
@media (max-width: 680px) {
  .step {
    grid-template-columns: 20px minmax(0, 1fr) auto;
  }
  .step .tools {
    grid-column: 3;
    grid-row: 1;
  }
  .step input,
  .step code {
    grid-column: 2/-1;
  }
}
</style>
