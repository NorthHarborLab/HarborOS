<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import type { DesktopRedisSaveKeyInput } from "@harbor/desktop-sdk";
import { ref, watch } from "vue";
import type { REDIS_KEY_TYPES } from "../definitions/constants";

const props = defineProps<{
  open: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopRedisSaveKeyInput];
}>();

const keyName = ref("");
const keyType = ref<(typeof REDIS_KEY_TYPES)[number]>("string");
const ttlText = ref("");
const stringValue = ref("");
const entryField = ref("");
const entryValue = ref("");
const entryScore = ref("0");
const errorText = ref("");

function resetFields(): void {
  keyName.value = "";
  keyType.value = "string";
  ttlText.value = "";
  stringValue.value = "";
  entryField.value = "";
  entryValue.value = "";
  entryScore.value = "0";
  errorText.value = "";
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) resetFields();
    else errorText.value = "";
  },
  { immediate: true },
);

function handleSubmit(): void {
  if (props.busy) return;
  errorText.value = "";
  const cleanKey = keyName.value.trim();
  if (!cleanKey) {
    errorText.value = t("Redis 键名不能为空");
    return;
  }

  let ttlSeconds: number | null = null;
  const rawTtl = String(ttlText.value).trim();
  if (rawTtl !== "") {
    const parsedTtl = Number(rawTtl);
    if (!Number.isSafeInteger(parsedTtl) || parsedTtl < -1 || parsedTtl === 0) {
      errorText.value = t("TTL 秒数必须为正整数，或填 -1 / 留空表示永不过期");
      return;
    }
    ttlSeconds = parsedTtl;
  }

  if (keyType.value === "string") {
    emit("submit", {
      key: cleanKey,
      keyType: "string",
      stringValue: stringValue.value,
      ttlSeconds,
    });
    return;
  }

  if (!entryValue.value.length && keyType.value !== "hash") {
    errorText.value = t(
      `${keyType.value} 类型新建时需至少填写一个初始成员值`,
      `Add at least one member to the ${keyType.value}`,
    );
    return;
  }

  if (keyType.value === "hash" && !entryField.value.trim()) {
    errorText.value = t("hash 类型新建时需填写初始字段名 (Field)");
    return;
  }

  let score: number | null = null;
  if (keyType.value === "zset") {
    const numScore = Number(String(entryScore.value).trim() || "0");
    if (!Number.isFinite(numScore)) {
      errorText.value = t("zset 分值 (Score) 必须为有效数值");
      return;
    }
    score = numScore;
  }

  emit("submit", {
    key: cleanKey,
    keyType: keyType.value,
    entries: [
      {
        field: keyType.value === "hash" ? entryField.value : null,
        value: entryValue.value,
        score,
      },
    ],
    ttlSeconds,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :maximizable="false"
    :title="t('新建 Redis 键')"
    :confirm-text="t('创建并保存')"
    :busy-text="t('保存中…')"
    @cancel="emit('cancel')"
    @reset="resetFields"
    @confirm="handleSubmit"
  >
    <div class="db-compact-modal-stack">
      <label class="db-field">
        <span>{{ t("键名 (Key，推荐使用 : 分隔命名空间)") }}</span>
        <input
          v-model="keyName"
          type="text"
          class="db-mono"
          :disabled="busy"
          autocomplete="off"
          :placeholder="t('例如：app:session:1001')"
        />
      </label>

      <div class="db-two-col-inline">
        <label class="db-field">
          <span>{{ t("数据结构类型") }}</span>
          <select v-model="keyType" :disabled="busy">
            <option value="string">{{ t("string（字符串 / JSON）") }}</option>
            <option value="hash">{{ t("hash（哈希字典）") }}</option>
            <option value="list">{{ t("list（列表）") }}</option>
            <option value="set">{{ t("set（无序集合）") }}</option>
            <option value="zset">{{ t("zset（有序集合）") }}</option>
          </select>
        </label>

        <label class="db-field">
          <span>{{ t("TTL 过期秒数（留空或 -1 永不过期）") }}</span>
          <input
            v-model="ttlText"
            type="number"
            class="db-mono db-tabular"
            :disabled="busy"
            placeholder="-1"
          />
        </label>
      </div>

      <label v-if="keyType === 'string'" class="db-field">
        <span>{{ t("字符串值 (Value)") }}</span>
        <textarea
          v-model="stringValue"
          rows="4"
          class="db-mono"
          :disabled="busy"
          :placeholder="t('输入字符串或 JSON 内容…')"
        />
      </label>

      <template v-else>
        <label v-if="keyType === 'hash'" class="db-field">
          <span>{{ t("初始字段名 (Field)") }}</span>
          <input
            v-model="entryField"
            type="text"
            class="db-mono"
            :disabled="busy"
            :placeholder="t('例如：username')"
          />
        </label>

        <label v-if="keyType === 'zset'" class="db-field">
          <span>{{ t("初始分值 (Score)") }}</span>
          <input
            v-model="entryScore"
            type="number"
            step="any"
            class="db-mono db-tabular"
            :disabled="busy"
            placeholder="0"
          />
        </label>

        <label class="db-field">
          <span>{{ t("初始成员值 (Value / Member)") }}</span>
          <textarea
            v-model="entryValue"
            rows="3"
            class="db-mono"
            :disabled="busy"
            :placeholder="t('输入初始成员内容…')"
          />
        </label>
      </template>

      <p v-if="errorText" class="db-form-error" role="alert">{{ errorText }}</p>
    </div>
  </FormModal>
</template>
